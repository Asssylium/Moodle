using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace MoodleMigration.Api;

public sealed record QuizQuestionRequest(string Type, string Prompt, IReadOnlyList<string> Options,
    IReadOnlyList<int> CorrectOptionIndexes, string? CorrectAnswer, decimal Points);
public sealed record QuizSettingsRequest(int MaxAttempts, int? TimeLimitSeconds = null, DateTime? OpenAt = null,
    DateTime? CloseAt = null, bool? ShuffleQuestions = null, bool? ShuffleAnswers = null,
    decimal? PenaltyFraction = null);
public sealed record QuizQuestionView(int Id, string Type, string Prompt, IReadOnlyList<string> Options,
    IReadOnlyList<int>? CorrectOptionIndexes, string? CorrectAnswer, decimal Points);
public sealed record QuizAttemptSummary(long Id, int AttemptNumber, int UserId, string UserName, decimal? Grade,
    DateTime StartedAt, DateTime? SubmittedAt, bool IsTimedOut = false);
public sealed record QuizAttemptStart(QuizAttemptSummary Attempt, IReadOnlyList<QuizQuestionView> Questions,
    DateTime? DeadlineAt = null);
public sealed record QuizAnswer(int QuestionId, IReadOnlyList<int> SelectedOptions, string? Text);
public sealed record QuizSubmitRequest(IReadOnlyList<QuizAnswer> Answers);
public sealed record QuizSubmitResult(long AttemptId, int AttemptNumber, decimal? Grade, DateTime SubmittedAt,
    bool IsTimedOut = false);
public sealed record QuizManualGradeRequest(IReadOnlyList<QuizManualGradeItem> Grades);
public sealed record QuizManualGradeItem(int QuestionId, decimal AwardedPoints, string Feedback);
public sealed record QuizReviewQuestion(int QuestionId, string Prompt, string Type, string? Answer,
    decimal MaxPoints, decimal? AwardedPoints, string? Feedback);
public sealed record QuizAttemptReview(long AttemptId, int AttemptNumber, string StudentName, DateTime StartedAt,
    DateTime? SubmittedAt, bool IsTimedOut, decimal? Grade, IReadOnlyList<QuizReviewQuestion> Questions);
public sealed record ForumAttachmentUpload(string FileName, string ContentType, byte[] Content);
public sealed record ForumAttachmentView(int Id, string FileName, string ContentType, long FileSize);
public sealed record ForumAttachmentDownload(string FileName, byte[] Content);
public sealed record ForumPostView(int Id, int? ParentPostId, int UserId, string Author, string Body,
    DateTime CreatedAt, bool IsHidden = false, string? ModerationReason = null,
    IReadOnlyList<ForumAttachmentView>? Attachments = null);
public sealed record ForumDiscussionView(int Id, int UserId, string Author, string Title, DateTime CreatedAt,
    IReadOnlyList<ForumPostView> Posts, bool IsLocked = false);
public sealed record ForumDiscussionRequest(string Title, string Body);
public sealed record ForumPostRequest(string Body, int? ParentPostId);
public sealed record ForumDiscussionLockRequest(bool IsLocked);
public sealed record ForumPostModerationRequest(bool IsHidden, string? Reason);
public sealed record ChoiceOptionsRequest(IReadOnlyList<string> Options);
public sealed record ChoiceSettingsRequest(DateTime? OpensAt, DateTime? ClosesAt, bool AllowMultiple,
    int MaximumSelections);
public sealed record ChoiceVoteRequest(int OptionId, IReadOnlyList<int>? OptionIds = null);
public sealed record ChoiceOptionView(int Id, string Text, int? Votes);
public sealed record ChoicePollView(IReadOnlyList<ChoiceOptionView> Options, int? SelectedOptionId,
    bool ResultsVisible, int? TotalVotes, IReadOnlyList<int>? SelectedOptionIds = null,
    bool AllowMultiple = false, int MaximumSelections = 1, DateTime? OpensAt = null, DateTime? ClosesAt = null);
public sealed record GlossaryEntryRequest(string Concept, string Definition, IReadOnlyList<string>? Aliases = null);
public sealed record GlossaryEntryView(int Id, int UserId, string Author, string Concept, string Definition,
    DateTime CreatedAt, bool IsApproved = true, IReadOnlyList<string>? Aliases = null,
    decimal? AverageRating = null, int RatingCount = 0, int? MyRating = null);
public sealed record GlossaryApprovalRequest(bool IsApproved);
public sealed record GlossaryRatingRequest(int Rating);
public sealed record GlossarySettingsRequest(bool RequireApproval);
public sealed record GlossarySettingsView(bool RequireApproval);
public sealed record MoodleQuizHistoryView(long AttemptId, int AttemptNumber, int UserId, string UserName,
    string State, decimal? Grade, DateTime StartedAt, DateTime? FinishedAt,
    IReadOnlyList<MoodleImportQuizResponse> Responses);
public sealed record MoodleForumHistoryPost(long Id, long? ParentPostId, int UserId, string Author,
    string Body, DateTime CreatedAt);
public sealed record MoodleForumHistoryView(long DiscussionId, int UserId, string Author, string Title,
    DateTime CreatedAt, IReadOnlyList<MoodleForumHistoryPost> Posts);

public sealed class LmsInteractiveRepository(IConfiguration configuration) {
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private SqlConnection Connect() {
        var value = configuration.GetConnectionString("Moodle")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Moodle.");
        var settings = new SqlConnectionStringBuilder(value);
        if (string.IsNullOrWhiteSpace(settings.InitialCatalog))
            throw new InvalidOperationException("SQL Server connection must specify Database.");
        return new SqlConnection(settings.ConnectionString);
    }

    private static void Param(SqlCommand command, string name, object value) =>
        command.Parameters.AddWithValue(name, value);

    public async Task<IReadOnlyList<QuizQuestionView>?> QuizQuestionsAsync(int activityId, LmsUser user,
        CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        var permissions = await ActivityPermissionsAsync(db, activityId, user, "quiz", ct);
        if (permissions is null) return null;
        await using var command = new SqlCommand("""
            SELECT id, question_type, prompt, options_json, correct_option_indexes_json, correct_answer, points
            FROM dbo.lms_quiz_questions WHERE activity_id = @activity ORDER BY position, id
            """, db);
        Param(command, "@activity", activityId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var questions = new List<QuizQuestionView>();
        while (await reader.ReadAsync(ct)) {
            var indexes = JsonSerializer.Deserialize<int[]>(reader.GetString(4), JsonOptions) ?? [];
            questions.Add(new QuizQuestionView(reader.GetInt32(0), reader.GetString(1), reader.GetString(2),
                JsonSerializer.Deserialize<string[]>(reader.GetString(3), JsonOptions) ?? [],
                permissions.Value.CanManage ? indexes : null,
                permissions.Value.CanManage && !reader.IsDBNull(5) ? reader.GetString(5) : null,
                reader.GetDecimal(6)));
        }
        return questions;
    }

    public async Task<int?> AddQuizQuestionAsync(int activityId, QuizQuestionRequest request, LmsUser user,
        CancellationToken ct) {
        ValidateQuestion(request);
        var type = request.Type.Trim().ToLowerInvariant();
        var options = type == "true_false" ? new[] { "True", "False" } :
            request.Options.Select(option => option.Trim()).ToArray();
        var correctIndexes = (request.CorrectOptionIndexes ?? []).Order().ToArray();
        var correctAnswer = type == "short_answer" ? request.CorrectAnswer!.Trim() : null;
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var transaction = (SqlTransaction)await db.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        await using var command = new SqlCommand("""
            INSERT INTO dbo.lms_quiz_questions
                (activity_id, prompt, question_type, options_json, correct_option_indexes_json, correct_answer, points, position)
            OUTPUT INSERTED.id
            SELECT a.id, @prompt, @type, @options, @correctIndexes, @correctAnswer, @points,
                   ISNULL((SELECT MAX(q.position) + 1 FROM dbo.lms_quiz_questions q WHERE q.activity_id = a.id), 0)
            FROM dbo.lms_activities a
            JOIN dbo.lms_sections s ON s.id = a.section_id
            WHERE a.id = @activity AND a.type = N'quiz'
                AND NOT EXISTS (SELECT 1 FROM dbo.lms_quiz_attempts t WHERE t.activity_id = a.id)
                AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher'))
            """, db, transaction);
        Param(command, "@activity", activityId);
        Param(command, "@prompt", request.Prompt.Trim());
        Param(command, "@type", type);
        Param(command, "@options", JsonSerializer.Serialize(options, JsonOptions));
        Param(command, "@correctIndexes", JsonSerializer.Serialize(correctIndexes, JsonOptions));
        Param(command, "@correctAnswer", (object?)correctAnswer ?? DBNull.Value);
        Param(command, "@points", request.Points);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        var result = await command.ExecuteScalarAsync(ct);
        if (result is null or DBNull) return null;
        await transaction.CommitAsync(ct);
        return Convert.ToInt32(result);
    }

    public async Task<bool> DeleteQuizQuestionAsync(int activityId, int questionId, LmsUser user, CancellationToken ct) {
        if (activityId <= 0 || questionId <= 0) throw new ArgumentException("Valid quiz and question IDs are required.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var transaction = (SqlTransaction)await db.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        await using var command = new SqlCommand("""
            DELETE q
            OUTPUT DELETED.id
            FROM dbo.lms_quiz_questions q
            JOIN dbo.lms_activities a ON a.id = q.activity_id AND a.type = N'quiz'
            JOIN dbo.lms_sections s ON s.id = a.section_id
            WHERE q.id = @question AND q.activity_id = @activity
                AND NOT EXISTS (SELECT 1 FROM dbo.lms_quiz_attempts t WHERE t.activity_id = a.id)
                AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher'))
            """, db, transaction);
        Param(command, "@activity", activityId);
        Param(command, "@question", questionId);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        var result = await command.ExecuteScalarAsync(ct);
        if (result is null) return false;
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<bool> SetQuizMaxAttemptsAsync(int activityId, int maxAttempts, LmsUser user, CancellationToken ct) {
        var current = await QuizSettingsAsync(activityId, user, ct);
        if (current is null) return false;
        return await SetQuizSettingsAsync(activityId, current with { MaxAttempts = maxAttempts }, user, ct);
    }

    public async Task<bool> SetQuizSettingsAsync(int activityId, QuizSettingsRequest request, LmsUser user,
        CancellationToken ct) {
        if (activityId <= 0 || request.MaxAttempts is < 1 or > 10 ||
            request.TimeLimitSeconds is < 1 or > 86400 ||
            request.PenaltyFraction is < 0 or > 1 ||
            request.OpenAt is { Kind: not DateTimeKind.Utc } || request.CloseAt is { Kind: not DateTimeKind.Utc } ||
            request.OpenAt is not null && request.CloseAt is not null && request.OpenAt >= request.CloseAt)
            throw new ArgumentException("Quiz settings require 1-10 attempts, a valid time limit and UTC window, and a penalty from 0 to 1.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            UPDATE a SET quiz_max_attempts = @attempts,
                quiz_time_limit_seconds = @timeLimit,
                quiz_open_at = @openAt,
                quiz_close_at = @closeAt,
                quiz_shuffle_questions = @shuffleQuestions,
                quiz_shuffle_answers = @shuffleAnswers,
                quiz_penalty_fraction = @penalty
            OUTPUT INSERTED.id
            FROM dbo.lms_activities a
            JOIN dbo.lms_sections s ON s.id = a.section_id
            WHERE a.id = @activity AND a.type = N'quiz'
                AND NOT EXISTS (SELECT 1 FROM dbo.lms_quiz_attempts t
                    WHERE t.activity_id = a.id AND t.attempt_number > @attempts)
                AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher'))
            """, db);
        Param(command, "@activity", activityId);
        Param(command, "@attempts", request.MaxAttempts);
        command.Parameters.Add("@timeLimit", SqlDbType.Int).Value = (object?)request.TimeLimitSeconds ?? DBNull.Value;
        command.Parameters.Add("@openAt", SqlDbType.DateTime2).Value = (object?)request.OpenAt ?? DBNull.Value;
        command.Parameters.Add("@closeAt", SqlDbType.DateTime2).Value = (object?)request.CloseAt ?? DBNull.Value;
        command.Parameters.Add("@shuffleQuestions", SqlDbType.Bit).Value = request.ShuffleQuestions ?? false;
        command.Parameters.Add("@shuffleAnswers", SqlDbType.Bit).Value = request.ShuffleAnswers ?? false;
        command.Parameters.Add("@penalty", SqlDbType.Decimal).Value = request.PenaltyFraction ?? 0;
        command.Parameters["@penalty"].Precision = 4;
        command.Parameters["@penalty"].Scale = 3;
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        return await command.ExecuteScalarAsync(ct) is not null;
    }

    public async Task<QuizSettingsRequest?> QuizSettingsAsync(int activityId, LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        if (await ActivityPermissionsAsync(db, activityId, user, "quiz", ct) is null) return null;
        await using var command = new SqlCommand("""
            SELECT quiz_max_attempts, quiz_time_limit_seconds, quiz_open_at, quiz_close_at,
                quiz_shuffle_questions, quiz_shuffle_answers, quiz_penalty_fraction
            FROM dbo.lms_activities WHERE id = @activity
            """, db);
        Param(command, "@activity", activityId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        return new QuizSettingsRequest(reader.GetByte(0), reader.IsDBNull(1) ? null : reader.GetInt32(1),
            reader.IsDBNull(2) ? null : DateTime.SpecifyKind(reader.GetDateTime(2), DateTimeKind.Utc),
            reader.IsDBNull(3) ? null : DateTime.SpecifyKind(reader.GetDateTime(3), DateTimeKind.Utc),
            reader.GetBoolean(4), reader.GetBoolean(5), reader.GetDecimal(6));
    }

    public async Task<QuizAttemptStart?> StartQuizAttemptAsync(int activityId, LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var transaction = (SqlTransaction)await db.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        await using (var access = new SqlCommand("""
            SELECT a.quiz_max_attempts, (SELECT COUNT(*) FROM dbo.lms_quiz_questions q WHERE q.activity_id = a.id),
                a.quiz_time_limit_seconds, a.quiz_open_at, a.quiz_close_at, a.quiz_shuffle_questions,
                a.quiz_shuffle_answers, SYSUTCDATETIME()
            FROM dbo.lms_activities a
            JOIN dbo.lms_sections s ON s.id = a.section_id
            JOIN dbo.lms_enrolments e ON e.course_id = s.course_id AND e.user_id = @user AND e.role = N'student'
            WHERE a.id = @activity AND a.type = N'quiz'
            """, db, transaction)) {
            Param(access, "@activity", activityId);
            Param(access, "@user", user.Id);
            await using var reader = await access.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return null;
            if (reader.GetInt32(1) == 0) throw new InvalidOperationException("Add at least one question before starting this quiz.");
            var maxAttempts = reader.GetByte(0);
            var timeLimitSeconds = reader.IsDBNull(2) ? (int?)null : reader.GetInt32(2);
            var opensAt = reader.IsDBNull(3) ? (DateTime?)null : DateTime.SpecifyKind(reader.GetDateTime(3), DateTimeKind.Utc);
            var closesAt = reader.IsDBNull(4) ? (DateTime?)null : DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc);
            var shuffleQuestions = reader.GetBoolean(5);
            var shuffleAnswers = reader.GetBoolean(6);
            var now = DateTime.SpecifyKind(reader.GetDateTime(7), DateTimeKind.Utc);
            if (opensAt is DateTime opens && now < opens)
                throw new InvalidOperationException($"This quiz opens at {opens:O}.");
            if (closesAt is DateTime closes && now >= closes)
                throw new InvalidOperationException("This quiz is closed.");
            await reader.DisposeAsync();
            QuizAttemptSummary attempt;
            await using (var previous = new SqlCommand("""
                SELECT TOP (1) id, attempt_number, grade, started_at, submitted_at
                FROM dbo.lms_quiz_attempts WITH (UPDLOCK, HOLDLOCK)
                WHERE activity_id = @activity AND user_id = @user
                ORDER BY attempt_number DESC
                """, db, transaction)) {
                Param(previous, "@activity", activityId);
                Param(previous, "@user", user.Id);
                await using var previousReader = await previous.ExecuteReaderAsync(ct);
                if (await previousReader.ReadAsync(ct)) {
                    var last = new QuizAttemptSummary(previousReader.GetInt64(0), previousReader.GetByte(1), user.Id,
                        user.DisplayName,
                        previousReader.IsDBNull(2) ? null : previousReader.GetDecimal(2), previousReader.GetDateTime(3),
                        previousReader.IsDBNull(4) ? null : previousReader.GetDateTime(4));
                    if (last.SubmittedAt is null) attempt = last;
                    else if (last.AttemptNumber < maxAttempts) {
                        await previousReader.DisposeAsync();
                        attempt = await InsertQuizAttemptAsync(db, transaction, activityId, user.Id,
                            user.DisplayName, last.AttemptNumber + 1, ct);
                    } else throw new InvalidOperationException("You have used all allowed attempts for this quiz.");
                } else {
                    await previousReader.DisposeAsync();
                    attempt = await InsertQuizAttemptAsync(db, transaction, activityId, user.Id, user.DisplayName, 1, ct);
                }
            }
            await transaction.CommitAsync(ct);
            var questions = await QuizQuestionsAsync(activityId, user, ct)
                ?? throw new InvalidOperationException("Quiz access changed while the attempt was being created.");
            var order = questions.Select(question => question.Id).ToArray();
            if (shuffleQuestions) Shuffle(order);
            var optionOrders = new Dictionary<int, int[]>();
            foreach (var question in questions) {
                var options = Enumerable.Range(0, question.Options.Count).ToArray();
                if (shuffleAnswers) Shuffle(options);
                optionOrders[question.Id] = options;
            }
            await using (var saveOrder = new SqlCommand("""
                UPDATE dbo.lms_quiz_attempts
                SET question_order_json = COALESCE(question_order_json, @questionOrder),
                    option_orders_json = COALESCE(option_orders_json, @optionOrders)
                WHERE id = @attempt
                """, db)) {
                Param(saveOrder, "@attempt", attempt.Id);
                Param(saveOrder, "@questionOrder", JsonSerializer.Serialize(order, JsonOptions));
                Param(saveOrder, "@optionOrders", JsonSerializer.Serialize(optionOrders, JsonOptions));
                await saveOrder.ExecuteNonQueryAsync(ct);
            }
            await using (var loadOrder = new SqlCommand("""
                SELECT question_order_json, option_orders_json
                FROM dbo.lms_quiz_attempts WHERE id = @attempt
                """, db)) {
                Param(loadOrder, "@attempt", attempt.Id);
                await using var orderReader = await loadOrder.ExecuteReaderAsync(ct);
                if (!await orderReader.ReadAsync(ct))
                    throw new InvalidOperationException("Quiz attempt disappeared while preparing its question order.");
                order = JsonSerializer.Deserialize<int[]>(orderReader.GetString(0), JsonOptions) ?? order;
                optionOrders = JsonSerializer.Deserialize<Dictionary<int, int[]>>(orderReader.GetString(1), JsonOptions)
                    ?? optionOrders;
            }
            var questionsById = questions.ToDictionary(question => question.Id);
            var presented = order.Where(questionsById.ContainsKey).Select(id => {
                var question = questionsById[id];
                var indices = optionOrders.TryGetValue(id, out var saved) ? saved : [];
                return question with {
                    Options = indices.Where(index => index >= 0 && index < question.Options.Count)
                        .Select(index => question.Options[index]).ToArray(),
                    CorrectOptionIndexes = null,
                    CorrectAnswer = null,
                };
            }).ToArray();
            var deadline = timeLimitSeconds is int limit ? attempt.StartedAt.AddSeconds(limit) : (DateTime?)null;
            if (closesAt is DateTime close && (deadline is null || close < deadline)) deadline = close;
            return new QuizAttemptStart(attempt, presented, deadline);
        }
    }

    private static void Shuffle<T>(T[] values) {
        for (var index = values.Length - 1; index > 0; index--) {
            var swap = Random.Shared.Next(index + 1);
            (values[index], values[swap]) = (values[swap], values[index]);
        }
    }

    private static async Task<QuizAttemptSummary> InsertQuizAttemptAsync(SqlConnection db, SqlTransaction transaction,
        int activityId, int userId, string userName, int attemptNumber, CancellationToken ct) {
        await using var create = new SqlCommand("""
            INSERT INTO dbo.lms_quiz_attempts (activity_id, user_id, attempt_number)
            OUTPUT INSERTED.id, INSERTED.attempt_number, INSERTED.started_at
            VALUES (@activity, @user, @number)
            """, db, transaction);
        Param(create, "@activity", activityId);
        Param(create, "@user", userId);
        Param(create, "@number", attemptNumber);
        await using var reader = await create.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return new QuizAttemptSummary(reader.GetInt64(0), reader.GetByte(1), userId, userName, null,
            reader.GetDateTime(2), null);
    }

    public async Task<IReadOnlyList<QuizAttemptSummary>?> QuizAttemptsAsync(int activityId, LmsUser user,
        CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        var permissions = await ActivityPermissionsAsync(db, activityId, user, "quiz", ct);
        if (permissions is null) return null;
        await using (var expire = new SqlCommand("""
            UPDATE t SET
                submitted_at = CASE WHEN a.quiz_close_at IS NOT NULL AND
                    (a.quiz_time_limit_seconds IS NULL OR a.quiz_close_at < DATEADD(second, a.quiz_time_limit_seconds, t.started_at))
                    THEN a.quiz_close_at
                    WHEN a.quiz_time_limit_seconds IS NOT NULL
                    THEN DATEADD(second, a.quiz_time_limit_seconds, t.started_at)
                    ELSE SYSUTCDATETIME() END,
                raw_grade = 0,
                grade = CASE WHEN EXISTS (SELECT 1 FROM dbo.lms_quiz_questions q
                    WHERE q.activity_id = a.id AND q.question_type = N'essay') THEN NULL ELSE 0 END,
                is_timed_out = 1
            FROM dbo.lms_quiz_attempts t
            JOIN dbo.lms_activities a ON a.id = t.activity_id
            WHERE t.activity_id = @activity AND t.submitted_at IS NULL
                AND ((a.quiz_close_at IS NOT NULL AND a.quiz_close_at <= SYSUTCDATETIME()) OR
                     (a.quiz_time_limit_seconds IS NOT NULL AND
                      DATEADD(second, a.quiz_time_limit_seconds, t.started_at) <= SYSUTCDATETIME()))
            """, db)) {
            Param(expire, "@activity", activityId);
            await expire.ExecuteNonQueryAsync(ct);
        }
        await using var command = new SqlCommand("""
            SELECT t.id, t.attempt_number, t.user_id, u.display_name, t.grade, t.started_at, t.submitted_at,
                t.is_timed_out
            FROM dbo.lms_quiz_attempts t JOIN dbo.lms_users u ON u.id = t.user_id
            WHERE t.activity_id = @activity AND (@manager = 1 OR t.user_id = @user)
            ORDER BY t.user_id, t.attempt_number
            """, db);
        Param(command, "@activity", activityId);
        Param(command, "@manager", permissions.Value.CanManage);
        Param(command, "@user", user.Id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var attempts = new List<QuizAttemptSummary>();
        while (await reader.ReadAsync(ct)) attempts.Add(new QuizAttemptSummary(reader.GetInt64(0), reader.GetByte(1),
            reader.GetInt32(2), reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetDecimal(4),
            reader.GetDateTime(5), reader.IsDBNull(6) ? null : reader.GetDateTime(6), reader.GetBoolean(7)));
        return attempts;
    }

    public async Task<QuizSubmitResult?> SubmitQuizAttemptAsync(int activityId, long attemptId,
        QuizSubmitRequest request, LmsUser user, CancellationToken ct) {
        ValidateAnswers(request);
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var transaction = (SqlTransaction)await db.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        int attemptNumber;
        DateTime startedAt;
        int? timeLimitSeconds;
        DateTime? closesAt;
        decimal penaltyFraction;
        Dictionary<int, int[]> optionOrders;
        await using (var attemptCommand = new SqlCommand("""
            SELECT t.attempt_number, t.started_at, a.quiz_time_limit_seconds, a.quiz_close_at,
                a.quiz_penalty_fraction, t.option_orders_json, SYSUTCDATETIME()
            FROM dbo.lms_quiz_attempts t WITH (UPDLOCK, HOLDLOCK)
            JOIN dbo.lms_activities a ON a.id = t.activity_id AND a.type = N'quiz'
            JOIN dbo.lms_sections s ON s.id = a.section_id
            JOIN dbo.lms_enrolments e ON e.course_id = s.course_id AND e.user_id = @user AND e.role = N'student'
            WHERE t.id = @attempt AND t.activity_id = @activity AND t.user_id = @user
                AND t.submitted_at IS NULL
            """, db, transaction)) {
            Param(attemptCommand, "@attempt", attemptId);
            Param(attemptCommand, "@activity", activityId);
            Param(attemptCommand, "@user", user.Id);
            await using var reader = await attemptCommand.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return null;
            attemptNumber = reader.GetByte(0);
            startedAt = DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc);
            timeLimitSeconds = reader.IsDBNull(2) ? null : reader.GetInt32(2);
            closesAt = reader.IsDBNull(3) ? null : DateTime.SpecifyKind(reader.GetDateTime(3), DateTimeKind.Utc);
            penaltyFraction = reader.GetDecimal(4);
            optionOrders = reader.IsDBNull(5)
                ? new Dictionary<int, int[]>()
                : JsonSerializer.Deserialize<Dictionary<int, int[]>>(reader.GetString(5), JsonOptions)
                    ?? new Dictionary<int, int[]>();
            var now = DateTime.SpecifyKind(reader.GetDateTime(6), DateTimeKind.Utc);
            var timedOut = (timeLimitSeconds is int seconds && now >= startedAt.AddSeconds(seconds)) ||
                (closesAt is DateTime close && now >= close);
            await reader.DisposeAsync();

            var questions = await LoadStoredQuestionsAsync(db, transaction, activityId, ct);
            if (questions.Count == 0) throw new InvalidOperationException("This quiz has no questions.");
            var inputAnswers = timedOut ? Array.Empty<QuizAnswer>() : request.Answers.ToArray();
            var answersByQuestion = inputAnswers.ToDictionary(answer => answer.QuestionId);
            foreach (var answer in inputAnswers) {
                if (!questions.Any(question => question.Id == answer.QuestionId))
                    throw new ArgumentException("Answers contain a question that does not belong to this quiz.");
                var order = optionOrders.TryGetValue(answer.QuestionId, out var savedOrder)
                    ? savedOrder : Enumerable.Range(0, questions.First(question => question.Id == answer.QuestionId).Options.Length).ToArray();
                if (answer.SelectedOptions.Any(index => index >= order.Length))
                    throw new ArgumentException("An answer contains an option that does not belong to this question.");
                answersByQuestion[answer.QuestionId] = answer with {
                    SelectedOptions = answer.SelectedOptions.Select(index => order[index]).ToArray(),
                };
            }
            decimal totalPoints = questions.Sum(question => question.Points);
            decimal earnedPoints = 0;
            foreach (var question in questions.Where(question => question.Type != "essay")) {
                answersByQuestion.TryGetValue(question.Id, out var answer);
                answer ??= new QuizAnswer(question.Id, [], null);
                var view = ToQuestionView(question);
                if (IsCorrect(view, answer)) earnedPoints += question.Points;
            }
            var rawGrade = Math.Round(earnedPoints * 100m / totalPoints, 2, MidpointRounding.AwayFromZero);
            var hasEssays = questions.Any(question => question.Type == "essay");
            decimal? grade = hasEssays ? null : ApplyPenalty(rawGrade, penaltyFraction, attemptNumber);

            foreach (var question in questions) {
                answersByQuestion.TryGetValue(question.Id, out var answer);
                answer ??= new QuizAnswer(question.Id, [], null);
                var answerJson = JsonSerializer.Serialize(new StoredAnswer(answer.SelectedOptions, answer.Text), JsonOptions);
                await using var save = new SqlCommand("""
                    INSERT INTO dbo.lms_quiz_responses (attempt_id, question_id, answer_json)
                    VALUES (@attempt, @question, @answer)
                    """, db, transaction);
                Param(save, "@attempt", attemptId);
                Param(save, "@question", question.Id);
                Param(save, "@answer", answerJson);
                await save.ExecuteNonQueryAsync(ct);
            }
            await using var update = new SqlCommand("""
                UPDATE dbo.lms_quiz_attempts
                SET raw_grade = @rawGrade, grade = @grade, submitted_at = SYSUTCDATETIME(), is_timed_out = @timedOut
                OUTPUT INSERTED.submitted_at
                WHERE id = @attempt AND submitted_at IS NULL
                """, db, transaction);
            Param(update, "@rawGrade", rawGrade);
            update.Parameters.Add("@grade", SqlDbType.Decimal).Value = (object?)grade ?? DBNull.Value;
            update.Parameters["@grade"].Precision = 5;
            update.Parameters["@grade"].Scale = 2;
            Param(update, "@timedOut", timedOut);
            Param(update, "@attempt", attemptId);
            var savedAt = await update.ExecuteScalarAsync(ct);
            if (savedAt is null)
                throw new InvalidOperationException("This attempt has already been submitted.");
            await transaction.CommitAsync(ct);
            return new QuizSubmitResult(attemptId, attemptNumber, grade,
                DateTime.SpecifyKind(Convert.ToDateTime(savedAt), DateTimeKind.Utc), timedOut);
        }
    }

    private async Task<List<StoredQuestion>> LoadStoredQuestionsAsync(SqlConnection db, SqlTransaction transaction,
        int activityId, CancellationToken ct) {
        await using var command = new SqlCommand("""
            SELECT id, question_type, prompt, options_json, correct_option_indexes_json, correct_answer, points
            FROM dbo.lms_quiz_questions WHERE activity_id = @activity ORDER BY position, id
            """, db, transaction);
        Param(command, "@activity", activityId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var questions = new List<StoredQuestion>();
        while (await reader.ReadAsync(ct)) questions.Add(new StoredQuestion(reader.GetInt32(0),
            reader.GetString(1), reader.GetString(2),
            JsonSerializer.Deserialize<string[]>(reader.GetString(3), JsonOptions) ?? [],
            JsonSerializer.Deserialize<int[]>(reader.GetString(4), JsonOptions) ?? [],
            reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetDecimal(6)));
        return questions;
    }

    private static QuizQuestionView ToQuestionView(StoredQuestion question) => new(question.Id, question.Type,
        question.Prompt, question.Options, question.CorrectOptionIndexes, question.CorrectAnswer, question.Points);

    private static decimal ApplyPenalty(decimal rawGrade, decimal penaltyFraction, int attemptNumber) =>
        Math.Max(0, rawGrade - penaltyFraction * 100m * (attemptNumber - 1));

    public async Task<QuizAttemptReview?> QuizAttemptReviewAsync(int activityId, long attemptId, LmsUser user,
        CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        var permissions = await ActivityPermissionsAsync(db, activityId, user, "quiz", ct);
        if (permissions is null || !permissions.Value.CanManage) return null;
        await using var command = new SqlCommand("""
            SELECT t.attempt_number, u.display_name, t.started_at, t.submitted_at, t.is_timed_out, t.grade,
                q.id, q.prompt, q.question_type, q.options_json, r.answer_json, m.awarded_points, m.feedback,
                q.correct_option_indexes_json, q.correct_answer, q.points
            FROM dbo.lms_quiz_attempts t
            JOIN dbo.lms_users u ON u.id = t.user_id
            JOIN dbo.lms_quiz_responses r ON r.attempt_id = t.id
            JOIN dbo.lms_quiz_questions q ON q.id = r.question_id AND q.activity_id = t.activity_id
            LEFT JOIN dbo.lms_quiz_manual_grades m ON m.attempt_id = t.id AND m.question_id = q.id
            WHERE t.id = @attempt AND t.activity_id = @activity
            ORDER BY q.position, q.id
            """, db);
        Param(command, "@attempt", attemptId);
        Param(command, "@activity", activityId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var questions = new List<QuizReviewQuestion>();
        int attemptNumber = 0;
        string studentName = "";
        DateTime startedAt = default;
        DateTime? submittedAt = null;
        bool timedOut = false;
        decimal? grade = null;
        while (await reader.ReadAsync(ct)) {
            if (attemptNumber == 0) {
                attemptNumber = reader.GetByte(0);
                studentName = reader.GetString(1);
                startedAt = DateTime.SpecifyKind(reader.GetDateTime(2), DateTimeKind.Utc);
                submittedAt = reader.IsDBNull(3) ? null : DateTime.SpecifyKind(reader.GetDateTime(3), DateTimeKind.Utc);
                timedOut = reader.GetBoolean(4);
                grade = reader.IsDBNull(5) ? null : reader.GetDecimal(5);
            }
            var type = reader.GetString(8);
            var options = JsonSerializer.Deserialize<string[]>(reader.GetString(9), JsonOptions) ?? [];
            var answer = JsonSerializer.Deserialize<StoredAnswer>(reader.GetString(10), JsonOptions)
                ?? new StoredAnswer([], null);
            var responseText = answer.Text;
            if (responseText is null && answer.SelectedOptions.Count > 0) {
                responseText = string.Join(", ", answer.SelectedOptions
                    .Where(index => index >= 0 && index < options.Length).Select(index => options[index]));
            }
            decimal? awarded = reader.IsDBNull(11) ? null : reader.GetDecimal(11);
            var correctIndexes = JsonSerializer.Deserialize<int[]>(reader.GetString(13), JsonOptions) ?? [];
            var correctAnswer = reader.IsDBNull(14) ? null : reader.GetString(14);
            var maxPoints = reader.GetDecimal(15);
            if (type != "essay") {
                var question = new StoredQuestion(reader.GetInt32(6), type, reader.GetString(7), options,
                    correctIndexes, correctAnswer, maxPoints);
                awarded = IsCorrect(ToQuestionView(question), new QuizAnswer(question.Id,
                    answer.SelectedOptions, answer.Text)) ? question.Points : 0;
            }
            questions.Add(new QuizReviewQuestion(reader.GetInt32(6), reader.GetString(7), type, responseText,
                maxPoints, awarded,
                reader.IsDBNull(12) ? null : reader.GetString(12)));
        }
        return attemptNumber == 0 ? null : new QuizAttemptReview(attemptId, attemptNumber, studentName, startedAt,
            submittedAt, timedOut, grade, questions);
    }

    public async Task<IReadOnlyList<MoodleQuizHistoryView>?> MoodleQuizHistoryAsync(int activityId,
        LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        var permissions = await ActivityPermissionsAsync(db, activityId, user, "quiz", ct);
        if (permissions is null) return null;
        await using var command = new SqlCommand("""
            SELECT history.source_attempt_id, history.attempt_number, history.user_id, student.display_name,
                history.state, history.grade, history.started_at, history.finished_at, history.responses_json
            FROM dbo.lms_moodle_quiz_attempt_history history
            JOIN dbo.lms_users student ON student.id = history.user_id
            WHERE history.activity_id = @activity AND (@manager = 1 OR history.user_id = @user)
            ORDER BY history.user_id, history.attempt_number, history.started_at
            """, db);
        Param(command, "@activity", activityId);
        Param(command, "@manager", permissions.Value.CanManage);
        Param(command, "@user", user.Id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var history = new List<MoodleQuizHistoryView>();
        while (await reader.ReadAsync(ct)) {
            var responses = JsonSerializer.Deserialize<MoodleImportQuizResponse[]>(reader.GetString(8), JsonOptions)
                ?? [];
            history.Add(new MoodleQuizHistoryView(reader.GetInt64(0), reader.GetInt16(1), reader.GetInt32(2),
                reader.GetString(3), reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetDecimal(5),
                reader.GetDateTime(6), reader.IsDBNull(7) ? null : reader.GetDateTime(7), responses));
        }
        return history;
    }

    public async Task<IReadOnlyList<MoodleForumHistoryView>?> MoodleForumHistoryAsync(int activityId,
        LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        var permissions = await ActivityPermissionsAsync(db, activityId, user, "forum", ct);
        if (permissions is null) return null;
        await using var command = new SqlCommand("""
            SELECT history.source_discussion_id, history.user_id, author.display_name, history.title,
                history.created_at, post.id, post.parent_post_id, post.user_id, postAuthor.display_name,
                post.body, post.created_at
            FROM dbo.lms_moodle_forum_discussion_history history
            JOIN dbo.lms_users author ON author.id = history.user_id
            JOIN dbo.lms_activities a ON a.id = history.activity_id
            JOIN dbo.lms_sections s ON s.id = a.section_id
            JOIN dbo.lms_courses c ON c.id = s.course_id
            CROSS APPLY OPENJSON(history.posts_json) WITH (
                id BIGINT '$.Id', parent_post_id BIGINT '$.ParentPostId', user_id INT '$.UserId',
                body NVARCHAR(MAX) '$.Body', created_at BIGINT '$.CreatedAt') post
            JOIN dbo.lms_users postAuthor ON postAuthor.id = post.user_id
            WHERE history.activity_id = @activity
                AND (@manager = 1 OR COALESCE(NULLIF(a.group_mode, 0), c.group_mode) <> 1
                    OR EXISTS (
                        SELECT 1 FROM dbo.lms_moodle_groups g
                        JOIN dbo.lms_moodle_group_members authorGroup
                          ON authorGroup.source_key = g.source_key AND authorGroup.source_group_id = g.source_group_id
                            AND authorGroup.user_id = history.user_id
                        JOIN dbo.lms_moodle_group_members viewerGroup
                          ON viewerGroup.source_key = g.source_key AND viewerGroup.source_group_id = g.source_group_id
                            AND viewerGroup.user_id = @user
                        WHERE g.course_id = s.course_id
                            AND (a.grouping_source_id IS NULL OR EXISTS (
                                SELECT 1 FROM dbo.lms_moodle_grouping_groups groupingGroup
                                WHERE groupingGroup.source_key = a.grouping_source_key
                                    AND groupingGroup.source_grouping_id = a.grouping_source_id
                                    AND groupingGroup.source_group_id = g.source_group_id))))
                AND (@manager = 1 OR COALESCE(NULLIF(a.group_mode, 0), c.group_mode) <> 1
                    OR EXISTS (
                        SELECT 1 FROM dbo.lms_moodle_groups g
                        JOIN dbo.lms_moodle_group_members postGroup
                          ON postGroup.source_key = g.source_key AND postGroup.source_group_id = g.source_group_id
                            AND postGroup.user_id = post.user_id
                        JOIN dbo.lms_moodle_group_members viewerGroup
                          ON viewerGroup.source_key = g.source_key AND viewerGroup.source_group_id = g.source_group_id
                            AND viewerGroup.user_id = @user
                        WHERE g.course_id = s.course_id
                            AND (a.grouping_source_id IS NULL OR EXISTS (
                                SELECT 1 FROM dbo.lms_moodle_grouping_groups groupingGroup
                                WHERE groupingGroup.source_key = a.grouping_source_key
                                    AND groupingGroup.source_grouping_id = a.grouping_source_id
                                    AND groupingGroup.source_group_id = g.source_group_id))))
            ORDER BY history.created_at DESC, history.source_discussion_id, post.created_at, post.id
            """, db);
        Param(command, "@activity", activityId);
        Param(command, "@manager", permissions.Value.CanManage);
        Param(command, "@user", user.Id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var discussions = new Dictionary<long, (int UserId, string Author, string Title, DateTime CreatedAt,
            List<MoodleForumHistoryPost> Posts)>();
        while (await reader.ReadAsync(ct)) {
            var discussionId = reader.GetInt64(0);
            if (!discussions.TryGetValue(discussionId, out var discussion))
                discussion = (reader.GetInt32(1), reader.GetString(2), reader.GetString(3),
                    reader.GetDateTime(4), []);
            discussion.Posts.Add(new MoodleForumHistoryPost(reader.GetInt64(5),
                reader.IsDBNull(6) ? null : reader.GetInt64(6), reader.GetInt32(7), reader.GetString(8),
                reader.GetString(9), DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(10)).UtcDateTime));
            discussions[discussionId] = discussion;
        }
        return discussions.Select(item => new MoodleForumHistoryView(item.Key, item.Value.UserId,
            item.Value.Author, item.Value.Title, item.Value.CreatedAt, item.Value.Posts)).ToArray();
    }

    public async Task<bool> GradeQuizAttemptAsync(int activityId, long attemptId, QuizManualGradeRequest request,
        LmsUser user, CancellationToken ct) {
        if (request?.Grades is null || request.Grades.Count is < 1 or > 100 ||
            request.Grades.Any(item => item is null || item.QuestionId <= 0 ||
                item.AwardedPoints is < 0 or > 100 || item.Feedback is null || item.Feedback.Length > 4000) ||
            request.Grades.Select(item => item.QuestionId).Distinct().Count() != request.Grades.Count)
            throw new ArgumentException("Manual grades need unique question IDs, 0-100 points, and feedback up to 4000 characters.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        var permissions = await ActivityPermissionsAsync(db, activityId, user, "quiz", ct);
        if (permissions is null || !permissions.Value.CanManage) return false;
        await using var transaction = (SqlTransaction)await db.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        var questions = await LoadStoredQuestionsAsync(db, transaction, activityId, ct);
        int attemptNumber;
        decimal penaltyFraction;
        await using (var attempt = new SqlCommand("""
            SELECT t.attempt_number, a.quiz_penalty_fraction
            FROM dbo.lms_quiz_attempts t JOIN dbo.lms_activities a ON a.id = t.activity_id
            WHERE t.id = @attempt AND t.activity_id = @activity AND t.submitted_at IS NOT NULL
            """, db, transaction)) {
            Param(attempt, "@attempt", attemptId);
            Param(attempt, "@activity", activityId);
            await using var reader = await attempt.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return false;
            attemptNumber = reader.GetByte(0);
            penaltyFraction = reader.GetDecimal(1);
        }
        var essays = questions.Where(question => question.Type == "essay").ToDictionary(question => question.Id);
        if (essays.Count == 0 || request.Grades.Any(item => !essays.TryGetValue(item.QuestionId, out var question) ||
                item.AwardedPoints > question.Points))
            throw new ArgumentException("Manual grades must reference essay questions and not exceed their point value.");
        foreach (var item in request.Grades) {
            await using var save = new SqlCommand("""
                UPDATE dbo.lms_quiz_manual_grades
                SET grader_id = @grader, awarded_points = @points, feedback = @feedback, graded_at = SYSUTCDATETIME()
                WHERE attempt_id = @attempt AND question_id = @question;
                IF @@ROWCOUNT = 0
                    INSERT INTO dbo.lms_quiz_manual_grades (attempt_id, question_id, grader_id, awarded_points, feedback)
                    VALUES (@attempt, @question, @grader, @points, @feedback);
                """, db, transaction);
            Param(save, "@grader", user.Id);
            Param(save, "@points", item.AwardedPoints);
            Param(save, "@feedback", item.Feedback.Trim());
            Param(save, "@attempt", attemptId);
            Param(save, "@question", item.QuestionId);
            await save.ExecuteNonQueryAsync(ct);
        }
        var manualPoints = new Dictionary<int, decimal>();
        await using (var readGrades = new SqlCommand(
            "SELECT question_id, awarded_points FROM dbo.lms_quiz_manual_grades WHERE attempt_id = @attempt", db, transaction)) {
            Param(readGrades, "@attempt", attemptId);
            await using var reader = await readGrades.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) manualPoints.Add(reader.GetInt32(0), reader.GetDecimal(1));
        }
        decimal automaticPoints = 0;
        await using (var readAnswers = new SqlCommand("""
            SELECT q.id, q.question_type, q.prompt, q.options_json, q.correct_option_indexes_json,
                q.correct_answer, q.points, r.answer_json
            FROM dbo.lms_quiz_questions q
            JOIN dbo.lms_quiz_responses r ON r.question_id = q.id AND r.attempt_id = @attempt
            WHERE q.activity_id = @activity
            """, db, transaction)) {
            Param(readAnswers, "@attempt", attemptId);
            Param(readAnswers, "@activity", activityId);
            await using var reader = await readAnswers.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) {
                var type = reader.GetString(1);
                if (type == "essay") continue;
                var question = new StoredQuestion(reader.GetInt32(0), type, reader.GetString(2),
                    JsonSerializer.Deserialize<string[]>(reader.GetString(3), JsonOptions) ?? [],
                    JsonSerializer.Deserialize<int[]>(reader.GetString(4), JsonOptions) ?? [],
                    reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetDecimal(6));
                var answer = JsonSerializer.Deserialize<StoredAnswer>(reader.GetString(7), JsonOptions)
                    ?? new StoredAnswer([], null);
                if (IsCorrect(ToQuestionView(question), new QuizAnswer(question.Id, answer.SelectedOptions, answer.Text)))
                    automaticPoints += question.Points;
            }
        }
        var totalPoints = questions.Sum(question => question.Points);
        var allEssaysGraded = essays.Keys.All(manualPoints.ContainsKey);
        var rawGrade = Math.Round((automaticPoints + manualPoints.Values.Sum()) * 100m / totalPoints, 2,
            MidpointRounding.AwayFromZero);
        await using (var update = new SqlCommand("""
            UPDATE dbo.lms_quiz_attempts
            SET raw_grade = @rawGrade, grade = @grade
            WHERE id = @attempt AND activity_id = @activity
            """, db, transaction)) {
            Param(update, "@rawGrade", rawGrade);
            update.Parameters.Add("@grade", SqlDbType.Decimal).Value = allEssaysGraded
                ? (object)ApplyPenalty(rawGrade, penaltyFraction, attemptNumber) : DBNull.Value;
            update.Parameters["@grade"].Precision = 5;
            update.Parameters["@grade"].Scale = 2;
            Param(update, "@attempt", attemptId);
            Param(update, "@activity", activityId);
            await update.ExecuteNonQueryAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<ForumDiscussionView>?> ForumDiscussionsAsync(int activityId, LmsUser user,
        CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        var permissions = await ActivityPermissionsAsync(db, activityId, user, "forum", ct);
        if (permissions is null) return null;
        await using var command = new SqlCommand("""
            SELECT d.id, d.user_id, author.display_name, d.title, d.created_at, d.is_locked,
                   p.id, p.parent_post_id, p.user_id, postauthor.display_name, p.body, p.created_at,
                   p.is_hidden, p.moderation_reason
            FROM dbo.lms_forum_discussions d
            JOIN dbo.lms_users author ON author.id = d.user_id
            JOIN dbo.lms_activities a ON a.id = d.activity_id
            JOIN dbo.lms_sections s ON s.id = a.section_id
            JOIN dbo.lms_courses c ON c.id = s.course_id
            LEFT JOIN dbo.lms_forum_posts p ON p.discussion_id = d.id
                AND (@manager = 1 OR p.is_hidden = 0)
                AND (@admin = 1 OR COALESCE(NULLIF(a.group_mode, 0), c.group_mode) <> 1
                    OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                        WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher')
                    OR EXISTS (
                        SELECT 1 FROM dbo.lms_moodle_groups g
                        JOIN dbo.lms_moodle_group_members authorGroup
                          ON authorGroup.source_key = g.source_key AND authorGroup.source_group_id = g.source_group_id
                            AND authorGroup.user_id = p.user_id
                        JOIN dbo.lms_moodle_group_members viewerGroup
                          ON viewerGroup.source_key = g.source_key AND viewerGroup.source_group_id = g.source_group_id
                            AND viewerGroup.user_id = @user
                        WHERE g.course_id = s.course_id
                            AND (a.grouping_source_id IS NULL OR EXISTS (
                                SELECT 1 FROM dbo.lms_moodle_grouping_groups gg
                                WHERE gg.source_key = a.grouping_source_key
                                    AND gg.source_grouping_id = a.grouping_source_id
                                    AND gg.source_group_id = g.source_group_id))))
            LEFT JOIN dbo.lms_users postauthor ON postauthor.id = p.user_id
            WHERE d.activity_id = @activity AND (@admin = 1 OR
                COALESCE(NULLIF(a.group_mode, 0), c.group_mode) <> 1 OR
                EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher') OR
                EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = s.course_id AND e.user_id = d.user_id AND e.role = N'teacher') OR
                EXISTS (
                    SELECT 1 FROM dbo.lms_moodle_groups g
                    JOIN dbo.lms_moodle_group_members authorGroup
                      ON authorGroup.source_key = g.source_key AND authorGroup.source_group_id = g.source_group_id
                        AND authorGroup.user_id = d.user_id
                    JOIN dbo.lms_moodle_group_members viewerGroup
                      ON viewerGroup.source_key = g.source_key AND viewerGroup.source_group_id = g.source_group_id
                        AND viewerGroup.user_id = @user
                    WHERE g.course_id = s.course_id
                        AND (a.grouping_source_id IS NULL OR EXISTS (
                            SELECT 1 FROM dbo.lms_moodle_grouping_groups gg
                            WHERE gg.source_key = a.grouping_source_key
                                AND gg.source_grouping_id = a.grouping_source_id
                                AND gg.source_group_id = g.source_group_id))))
            ORDER BY d.created_at DESC, d.id DESC, p.created_at, p.id
            """, db);
        Param(command, "@activity", activityId);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@manager", permissions.Value.CanManage);
        Param(command, "@user", user.Id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var discussions = new Dictionary<int, (int UserId, string Author, string Title, DateTime CreatedAt,
            bool IsLocked, List<ForumPostView> Posts)>();
        while (await reader.ReadAsync(ct)) {
            var id = reader.GetInt32(0);
            if (!discussions.TryGetValue(id, out var discussion))
                discussion = (reader.GetInt32(1), reader.GetString(2), reader.GetString(3), reader.GetDateTime(4),
                    reader.GetBoolean(5), []);
            if (!reader.IsDBNull(6)) discussion.Posts.Add(new ForumPostView(reader.GetInt32(6),
                reader.IsDBNull(7) ? null : reader.GetInt32(7), reader.GetInt32(8), reader.GetString(9),
                reader.GetString(10), reader.GetDateTime(11), reader.GetBoolean(12),
                reader.IsDBNull(13) ? null : reader.GetString(13)));
            discussions[id] = discussion;
        }
        await reader.DisposeAsync();
        var postIds = discussions.Values.SelectMany(discussion => discussion.Posts).Select(post => post.Id)
            .Distinct().ToArray();
        var attachmentsByPost = new Dictionary<int, List<ForumAttachmentView>>();
        if (postIds.Length > 0) {
            await using var attachments = new SqlCommand("""
                SELECT id, post_id, file_name, content_type, file_size
                FROM dbo.lms_forum_attachments
                WHERE post_id IN (SELECT TRY_CONVERT(INT, [value]) FROM OPENJSON(@postIds))
                ORDER BY post_id, id
                """, db);
            Param(attachments, "@postIds", JsonSerializer.Serialize(postIds));
            await using var attachmentReader = await attachments.ExecuteReaderAsync(ct);
            while (await attachmentReader.ReadAsync(ct)) {
                var postId = attachmentReader.GetInt32(1);
                if (!attachmentsByPost.TryGetValue(postId, out var list))
                    attachmentsByPost[postId] = list = [];
                list.Add(new ForumAttachmentView(attachmentReader.GetInt32(0), attachmentReader.GetString(2),
                    attachmentReader.GetString(3), attachmentReader.GetInt64(4)));
            }
        }
        return discussions.Select(item => new ForumDiscussionView(item.Key, item.Value.UserId, item.Value.Author,
            item.Value.Title, item.Value.CreatedAt, item.Value.Posts.Select(post => post with {
                Attachments = attachmentsByPost.GetValueOrDefault(post.Id) ?? [],
            }).ToArray(), item.Value.IsLocked)).ToArray();
    }

    public async Task<int?> CreateForumDiscussionAsync(int activityId, ForumDiscussionRequest request, LmsUser user,
        CancellationToken ct, IReadOnlyList<ForumAttachmentUpload>? attachments = null) {
        ValidateDiscussion(request);
        ValidateForumAttachments(attachments ?? []);
        await using var db = Connect();
        await db.OpenAsync(ct);
        if (await ActivityPermissionsAsync(db, activityId, user, "forum", ct) is null) return null;
        await using var transaction = (SqlTransaction)await db.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        await using var createDiscussion = new SqlCommand("""
            INSERT INTO dbo.lms_forum_discussions (activity_id, user_id, title)
            OUTPUT INSERTED.id
            SELECT a.id, @user, @title
            FROM dbo.lms_activities a
            JOIN dbo.lms_sections s ON s.id = a.section_id
            JOIN dbo.lms_courses c ON c.id = s.course_id
            WHERE a.id = @activity AND a.type = N'forum'
                AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = s.course_id AND e.user_id = @user))
                AND (@admin = 1 OR COALESCE(NULLIF(a.group_mode, 0), c.group_mode) <> 1
                    OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                        WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher')
                    OR EXISTS (
                        SELECT 1 FROM dbo.lms_moodle_groups g
                        JOIN dbo.lms_moodle_group_members gm
                          ON gm.source_key = g.source_key AND gm.source_group_id = g.source_group_id
                        WHERE g.course_id = s.course_id AND gm.user_id = @user
                            AND (a.grouping_source_id IS NULL OR EXISTS (
                                SELECT 1 FROM dbo.lms_moodle_grouping_groups gg
                                WHERE gg.source_key = a.grouping_source_key
                                    AND gg.source_grouping_id = a.grouping_source_id
                                    AND gg.source_group_id = g.source_group_id))))
            """, db, transaction);
        Param(createDiscussion, "@activity", activityId);
        Param(createDiscussion, "@user", user.Id);
        Param(createDiscussion, "@title", request.Title.Trim());
        Param(createDiscussion, "@admin", user.Role == "admin");
        var result = await createDiscussion.ExecuteScalarAsync(ct);
        if (result is null) return null;
        var discussionId = Convert.ToInt32(result);
        await using var createPost = new SqlCommand("""
            INSERT INTO dbo.lms_forum_posts (discussion_id, user_id, body)
            OUTPUT INSERTED.id VALUES (@discussion, @user, @body)
            """, db, transaction);
        Param(createPost, "@discussion", discussionId);
        Param(createPost, "@user", user.Id);
        Param(createPost, "@body", request.Body.Trim());
        var postId = Convert.ToInt32(await createPost.ExecuteScalarAsync(ct));
        await SaveForumAttachmentsAsync(db, transaction, postId, attachments ?? [], ct);
        await transaction.CommitAsync(ct);
        return discussionId;
    }

    public async Task<int?> AddForumPostAsync(int activityId, int discussionId, ForumPostRequest request, LmsUser user,
        CancellationToken ct, IReadOnlyList<ForumAttachmentUpload>? attachments = null) {
        ValidatePost(request);
        ValidateForumAttachments(attachments ?? []);
        await using var db = Connect();
        await db.OpenAsync(ct);
        var permissions = await ActivityPermissionsAsync(db, activityId, user, "forum", ct);
        if (permissions is null) return null;
        await using var transaction = (SqlTransaction)await db.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        await using var command = new SqlCommand("""
            INSERT INTO dbo.lms_forum_posts (discussion_id, parent_post_id, user_id, body)
            OUTPUT INSERTED.id
            SELECT d.id, @parent, @user, @body
            FROM dbo.lms_forum_discussions d
            JOIN dbo.lms_activities a ON a.id = d.activity_id AND a.type = N'forum'
            JOIN dbo.lms_sections s ON s.id = a.section_id
            JOIN dbo.lms_courses c ON c.id = s.course_id
            WHERE d.id = @discussion AND d.activity_id = @activity
                AND (@parent IS NULL OR EXISTS (SELECT 1 FROM dbo.lms_forum_posts p
                    WHERE p.id = @parent AND p.discussion_id = d.id))
                AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = s.course_id AND e.user_id = @user))
                AND (@admin = 1 OR COALESCE(NULLIF(a.group_mode, 0), c.group_mode) <> 1
                    OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                        WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher')
                    OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                        WHERE e.course_id = s.course_id AND e.user_id = d.user_id AND e.role = N'teacher')
                    OR EXISTS (
                        SELECT 1 FROM dbo.lms_moodle_groups g
                        JOIN dbo.lms_moodle_group_members authorGroup
                          ON authorGroup.source_key = g.source_key AND authorGroup.source_group_id = g.source_group_id
                            AND authorGroup.user_id = d.user_id
                        JOIN dbo.lms_moodle_group_members viewerGroup
                          ON viewerGroup.source_key = g.source_key AND viewerGroup.source_group_id = g.source_group_id
                            AND viewerGroup.user_id = @user
                        WHERE g.course_id = s.course_id
                            AND (a.grouping_source_id IS NULL OR EXISTS (
                                SELECT 1 FROM dbo.lms_moodle_grouping_groups gg
                                WHERE gg.source_key = a.grouping_source_key
                                    AND gg.source_grouping_id = a.grouping_source_id
                                    AND gg.source_group_id = g.source_group_id))))
                AND (@manager = 1 OR d.is_locked = 0)
            """, db, transaction);
        Param(command, "@activity", activityId);
        Param(command, "@discussion", discussionId);
        command.Parameters.Add("@parent", SqlDbType.Int).Value = (object?)request.ParentPostId ?? DBNull.Value;
        Param(command, "@user", user.Id);
        Param(command, "@body", request.Body.Trim());
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@manager", permissions.Value.CanManage);
        var result = await command.ExecuteScalarAsync(ct);
        if (result is null) return null;
        var postId = Convert.ToInt32(result);
        await SaveForumAttachmentsAsync(db, transaction, postId, attachments ?? [], ct);
        await transaction.CommitAsync(ct);
        return postId;
    }

    private static void ValidateForumAttachments(IReadOnlyList<ForumAttachmentUpload> attachments) {
        if (attachments.Count > 5 || attachments.Any(file => file is null ||
                string.IsNullOrWhiteSpace(file.FileName) || file.FileName.Length > 255 ||
                file.FileName.Contains('/') || file.FileName.Contains('\\') || file.FileName.Any(char.IsControl) ||
                string.IsNullOrWhiteSpace(file.ContentType) || file.ContentType.Length > 100 ||
                file.Content is null || file.Content.Length is < 1 or > 10 * 1024 * 1024) ||
            attachments.Sum(file => (long)file.Content.Length) > 25 * 1024 * 1024)
            throw new ArgumentException("Forum posts allow up to five files, 10 MB each and 25 MB total.");
    }

    private static async Task SaveForumAttachmentsAsync(SqlConnection db, SqlTransaction transaction, int postId,
        IReadOnlyList<ForumAttachmentUpload> attachments, CancellationToken ct) {
        foreach (var file in attachments) {
            await using var command = new SqlCommand("""
                INSERT INTO dbo.lms_forum_attachments (post_id, file_name, content_type, file_size, content)
                VALUES (@post, @name, @type, @size, @content)
                """, db, transaction);
            Param(command, "@post", postId);
            Param(command, "@name", file.FileName.Trim());
            Param(command, "@type", file.ContentType);
            Param(command, "@size", file.Content.LongLength);
            command.Parameters.Add("@content", SqlDbType.VarBinary, -1).Value = file.Content;
            await command.ExecuteNonQueryAsync(ct);
        }
    }

    public async Task<ForumAttachmentDownload?> ForumAttachmentAsync(int activityId, int postId, int attachmentId,
        LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        var permissions = await ActivityPermissionsAsync(db, activityId, user, "forum", ct);
        if (permissions is null) return null;
        await using var command = new SqlCommand("""
            SELECT attachment.file_name, attachment.content
            FROM dbo.lms_forum_attachments attachment
            JOIN dbo.lms_forum_posts post ON post.id = attachment.post_id
            JOIN dbo.lms_forum_discussions discussion ON discussion.id = post.discussion_id
            JOIN dbo.lms_activities a ON a.id = discussion.activity_id
            JOIN dbo.lms_sections s ON s.id = a.section_id
            JOIN dbo.lms_courses c ON c.id = s.course_id
            WHERE a.id = @activity AND post.id = @post AND attachment.id = @attachment
                AND (@manager = 1 OR post.is_hidden = 0)
                AND (@manager = 1 OR COALESCE(NULLIF(a.group_mode, 0), c.group_mode) <> 1
                    OR EXISTS (
                        SELECT 1 FROM dbo.lms_moodle_groups g
                        JOIN dbo.lms_moodle_group_members authorGroup
                          ON authorGroup.source_key = g.source_key AND authorGroup.source_group_id = g.source_group_id
                            AND authorGroup.user_id = discussion.user_id
                        JOIN dbo.lms_moodle_group_members viewerGroup
                          ON viewerGroup.source_key = g.source_key AND viewerGroup.source_group_id = g.source_group_id
                            AND viewerGroup.user_id = @user
                        WHERE g.course_id = s.course_id
                            AND (a.grouping_source_id IS NULL OR EXISTS (
                                SELECT 1 FROM dbo.lms_moodle_grouping_groups gg
                                WHERE gg.source_key = a.grouping_source_key
                                    AND gg.source_grouping_id = a.grouping_source_id
                                    AND gg.source_group_id = g.source_group_id)))
                )
            """, db);
        Param(command, "@activity", activityId);
        Param(command, "@post", postId);
        Param(command, "@attachment", attachmentId);
        Param(command, "@manager", permissions.Value.CanManage);
        Param(command, "@user", user.Id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct)
            ? new ForumAttachmentDownload(reader.GetString(0), (byte[])reader["content"])
            : null;
    }

    public async Task<bool> SetForumDiscussionLockAsync(int activityId, int discussionId, bool isLocked,
        LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        var permissions = await ActivityPermissionsAsync(db, activityId, user, "forum", ct);
        if (permissions is null || !permissions.Value.CanManage) return false;
        await using var command = new SqlCommand("""
            UPDATE dbo.lms_forum_discussions SET is_locked = @locked
            WHERE id = @discussion AND activity_id = @activity
            """, db);
        Param(command, "@locked", isLocked);
        Param(command, "@discussion", discussionId);
        Param(command, "@activity", activityId);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<bool> ModerateForumPostAsync(int activityId, int postId,
        ForumPostModerationRequest request, LmsUser user, CancellationToken ct) {
        if (request is null || request.Reason?.Length > 1000)
            throw new ArgumentException("Moderation reason must be no longer than 1000 characters.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        var permissions = await ActivityPermissionsAsync(db, activityId, user, "forum", ct);
        if (permissions is null || !permissions.Value.CanManage) return false;
        await using var command = new SqlCommand("""
            UPDATE post SET is_hidden = @hidden, moderation_reason = @reason,
                moderated_by = @moderator, moderated_at = SYSUTCDATETIME()
            FROM dbo.lms_forum_posts post
            JOIN dbo.lms_forum_discussions discussion ON discussion.id = post.discussion_id
            WHERE discussion.activity_id = @activity AND post.id = @post
            """, db);
        Param(command, "@hidden", request.IsHidden);
        Param(command, "@reason", request.IsHidden ? (object)(request.Reason?.Trim() ?? "") : DBNull.Value);
        Param(command, "@moderator", user.Id);
        Param(command, "@activity", activityId);
        Param(command, "@post", postId);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<ChoicePollView?> ChoicePollAsync(int activityId, LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        var permissions = await ActivityPermissionsAsync(db, activityId, user, "choice", ct);
        if (permissions is null) return null;
        DateTime? opensAt;
        DateTime? closesAt;
        bool allowMultiple;
        int maximumSelections;
        DateTime now;
        await using (var settings = new SqlCommand("""
            SELECT choice_open_at, choice_close_at, choice_allow_multiple, choice_max_selections, SYSUTCDATETIME()
            FROM dbo.lms_activities WHERE id = @activity
            """, db)) {
            Param(settings, "@activity", activityId);
            await using var reader = await settings.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return null;
            opensAt = reader.IsDBNull(0) ? null : DateTime.SpecifyKind(reader.GetDateTime(0), DateTimeKind.Utc);
            closesAt = reader.IsDBNull(1) ? null : DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc);
            allowMultiple = reader.GetBoolean(2);
            maximumSelections = reader.GetByte(3);
            now = DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc);
        }
        var options = new List<(int Id, string Text, int Votes, bool Selected)>();
        await using (var command = new SqlCommand("""
            SELECT o.id, o.option_text, COUNT(r.user_id), MAX(CASE WHEN r.user_id = @user THEN 1 ELSE 0 END)
            FROM dbo.lms_choice_options o
            JOIN dbo.lms_activities a ON a.id = o.activity_id
            JOIN dbo.lms_sections s ON s.id = a.section_id
            JOIN dbo.lms_courses c ON c.id = s.course_id
            LEFT JOIN dbo.lms_choice_response_options r
                ON r.activity_id = o.activity_id AND r.option_id = o.id
                    AND (@manage = 1 OR COALESCE(NULLIF(a.group_mode, 0), c.group_mode) <> 1
                        OR EXISTS (
                            SELECT 1 FROM dbo.lms_moodle_groups g
                            JOIN dbo.lms_moodle_group_members responseGroup
                              ON responseGroup.source_key = g.source_key
                                AND responseGroup.source_group_id = g.source_group_id
                                AND responseGroup.user_id = r.user_id
                            JOIN dbo.lms_moodle_group_members viewerGroup
                              ON viewerGroup.source_key = g.source_key
                                AND viewerGroup.source_group_id = g.source_group_id
                                AND viewerGroup.user_id = @user
                            WHERE g.course_id = s.course_id
                                AND (a.grouping_source_id IS NULL OR EXISTS (
                                    SELECT 1 FROM dbo.lms_moodle_grouping_groups gg
                                    WHERE gg.source_key = a.grouping_source_key
                                        AND gg.source_grouping_id = a.grouping_source_id
                                        AND gg.source_group_id = g.source_group_id))))
            WHERE o.activity_id = @activity
            GROUP BY o.id, o.option_text, o.position
            ORDER BY o.position, o.id
            """, db)) {
            Param(command, "@activity", activityId);
            Param(command, "@user", user.Id);
            Param(command, "@manage", permissions.Value.CanManage);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                options.Add((reader.GetInt32(0), reader.GetString(1), reader.GetInt32(2), reader.GetInt32(3) == 1));
        }
        var visible = permissions.Value.CanManage || options.Any(option => option.Selected);
        if (closesAt is DateTime close && now >= close) visible = true;
        var selected = options.Where(option => option.Selected).Select(option => option.Id).ToArray();
        int? selectedOptionId = selected.Length > 0 ? selected[0] : null;
        int? totalVotes = null;
        if (visible) {
            await using var count = new SqlCommand("""
                SELECT COUNT(DISTINCT r.user_id)
                FROM dbo.lms_choice_response_options r
                JOIN dbo.lms_activities a ON a.id = r.activity_id
                JOIN dbo.lms_sections s ON s.id = a.section_id
                JOIN dbo.lms_courses c ON c.id = s.course_id
                WHERE r.activity_id = @activity AND (@manage = 1 OR COALESCE(NULLIF(a.group_mode, 0), c.group_mode) <> 1
                    OR EXISTS (
                        SELECT 1 FROM dbo.lms_moodle_groups g
                        JOIN dbo.lms_moodle_group_members responseGroup
                          ON responseGroup.source_key = g.source_key
                            AND responseGroup.source_group_id = g.source_group_id
                            AND responseGroup.user_id = r.user_id
                        JOIN dbo.lms_moodle_group_members viewerGroup
                          ON viewerGroup.source_key = g.source_key
                            AND viewerGroup.source_group_id = g.source_group_id
                            AND viewerGroup.user_id = @user
                        WHERE g.course_id = s.course_id
                            AND (a.grouping_source_id IS NULL OR EXISTS (
                                SELECT 1 FROM dbo.lms_moodle_grouping_groups gg
                                WHERE gg.source_key = a.grouping_source_key
                                    AND gg.source_grouping_id = a.grouping_source_id
                                    AND gg.source_group_id = g.source_group_id)))
                )
                """, db);
            Param(count, "@activity", activityId);
            Param(count, "@user", user.Id);
            Param(count, "@manage", permissions.Value.CanManage);
            totalVotes = Convert.ToInt32(await count.ExecuteScalarAsync(ct));
        }
        return new ChoicePollView(options.Select(option =>
            new ChoiceOptionView(option.Id, option.Text, visible ? option.Votes : null)).ToArray(), selectedOptionId,
            visible, totalVotes, selected, allowMultiple, maximumSelections, opensAt, closesAt);
    }

    public async Task<bool> SetChoiceSettingsAsync(int activityId, ChoiceSettingsRequest request, LmsUser user,
        CancellationToken ct) {
        ValidateChoiceSettings(request);
        if (activityId <= 0) throw new ArgumentException("A valid poll ID is required.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            UPDATE a SET choice_open_at = @opensAt, choice_close_at = @closesAt,
                choice_allow_multiple = @allowMultiple, choice_max_selections = @maxSelections
            OUTPUT INSERTED.id
            FROM dbo.lms_activities a
            JOIN dbo.lms_sections s ON s.id = a.section_id
            WHERE a.id = @activity AND a.type = N'choice'
                AND NOT EXISTS (
                    SELECT r.user_id FROM dbo.lms_choice_response_options r
                    WHERE r.activity_id = a.id GROUP BY r.user_id
                    HAVING COUNT(*) > @maxSelections OR (@allowMultiple = 0 AND COUNT(*) > 1))
                AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher'))
            """, db);
        Param(command, "@activity", activityId);
        command.Parameters.Add("@opensAt", SqlDbType.DateTime2).Value = (object?)request.OpensAt ?? DBNull.Value;
        command.Parameters.Add("@closesAt", SqlDbType.DateTime2).Value = (object?)request.ClosesAt ?? DBNull.Value;
        Param(command, "@allowMultiple", request.AllowMultiple);
        Param(command, "@maxSelections", request.MaximumSelections);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        return await command.ExecuteScalarAsync(ct) is not null;
    }

    public async Task<bool> SetChoiceOptionsAsync(int activityId, ChoiceOptionsRequest request, LmsUser user,
        CancellationToken ct) {
        ValidateChoiceOptions(request);
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var transaction = (SqlTransaction)await db.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        await using var permission = new SqlCommand("""
            SELECT CASE WHEN a.id IS NOT NULL AND NOT EXISTS (
                SELECT 1 FROM dbo.lms_choice_response_options r WHERE r.activity_id = a.id)
                AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher'))
                THEN 1 ELSE 0 END
            FROM dbo.lms_activities a
            JOIN dbo.lms_sections s ON s.id = a.section_id
            WHERE a.id = @activity AND a.type = N'choice'
            """, db, transaction);
        Param(permission, "@activity", activityId);
        Param(permission, "@admin", user.Role == "admin");
        Param(permission, "@user", user.Id);
        if (Convert.ToInt32(await permission.ExecuteScalarAsync(ct) ?? 0) != 1) return false;
        await using (var delete = new SqlCommand(
            "DELETE FROM dbo.lms_choice_options WHERE activity_id = @activity", db, transaction)) {
            Param(delete, "@activity", activityId);
            await delete.ExecuteNonQueryAsync(ct);
        }
        for (var index = 0; index < request.Options.Count; index++) {
            await using var insert = new SqlCommand("""
                INSERT INTO dbo.lms_choice_options (activity_id, option_text, position)
                VALUES (@activity, @text, @position)
                """, db, transaction);
            Param(insert, "@activity", activityId);
            Param(insert, "@text", request.Options[index].Trim());
            Param(insert, "@position", index);
            await insert.ExecuteNonQueryAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<bool> VoteChoiceAsync(int activityId, ChoiceVoteRequest request, LmsUser user,
        CancellationToken ct) {
        var optionIds = request.OptionIds?.ToArray() ??
            (request.OptionId > 0 ? [request.OptionId] : []);
        if (activityId <= 0 || optionIds.Length is < 1 or > 20 || optionIds.Any(id => id <= 0) ||
            optionIds.Distinct().Count() != optionIds.Length)
            throw new ArgumentException("Select one or more distinct poll options.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        var permissions = await ActivityPermissionsAsync(db, activityId, user, "choice", ct);
        if (permissions is null) return false;
        await using var transaction = (SqlTransaction)await db.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        await using var settings = new SqlCommand("""
            SELECT a.choice_allow_multiple, a.choice_max_selections, a.choice_open_at, a.choice_close_at,
                SYSUTCDATETIME(),
                (SELECT COUNT(*) FROM dbo.lms_choice_options o
                 WHERE o.activity_id = a.id AND o.id IN
                    (SELECT TRY_CONVERT(INT, [value]) FROM OPENJSON(@optionIds)))
            FROM dbo.lms_activities a
            JOIN dbo.lms_sections s ON s.id = a.section_id
            JOIN dbo.lms_courses c ON c.id = s.course_id
            WHERE a.id = @activity AND a.type = N'choice'
                AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = s.course_id AND e.user_id = @user))
                AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher')
                    OR COALESCE(NULLIF(a.group_mode, 0), c.group_mode) <> 1
                    OR EXISTS (SELECT 1 FROM dbo.lms_moodle_groups memberGroup
                        JOIN dbo.lms_moodle_group_members member
                          ON member.source_key = memberGroup.source_key
                            AND member.source_group_id = memberGroup.source_group_id
                        WHERE memberGroup.course_id = s.course_id AND member.user_id = @user
                            AND (a.grouping_source_id IS NULL OR EXISTS (
                                SELECT 1 FROM dbo.lms_moodle_grouping_groups groupingGroup
                                WHERE groupingGroup.source_key = a.grouping_source_key
                                    AND groupingGroup.source_grouping_id = a.grouping_source_id
                                    AND groupingGroup.source_group_id = memberGroup.source_group_id))))
            """, db, transaction);
        Param(settings, "@activity", activityId);
        Param(settings, "@user", user.Id);
        Param(settings, "@admin", user.Role == "admin");
        Param(settings, "@optionIds", JsonSerializer.Serialize(optionIds));
        await using var reader = await settings.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return false;
        var allowMultiple = reader.GetBoolean(0);
        var maximumSelections = reader.GetByte(1);
        var opensAt = reader.IsDBNull(2) ? (DateTime?)null : reader.GetDateTime(2);
        var closesAt = reader.IsDBNull(3) ? (DateTime?)null : reader.GetDateTime(3);
        var now = reader.GetDateTime(4);
        var validOptions = reader.GetInt32(5);
        await reader.DisposeAsync();
        if (!allowMultiple && optionIds.Length != 1 || optionIds.Length > maximumSelections ||
            validOptions != optionIds.Length || opensAt is DateTime opens && now < opens ||
            closesAt is DateTime closes && now >= closes) return false;
        await using (var delete = new SqlCommand("""
            DELETE FROM dbo.lms_choice_response_options
            WHERE activity_id = @activity AND user_id = @user
            """, db, transaction)) {
            Param(delete, "@activity", activityId);
            Param(delete, "@user", user.Id);
            await delete.ExecuteNonQueryAsync(ct);
        }
        foreach (var optionId in optionIds) {
            await using var insert = new SqlCommand("""
                INSERT INTO dbo.lms_choice_response_options (activity_id, user_id, option_id)
                VALUES (@activity, @user, @option)
                """, db, transaction);
            Param(insert, "@activity", activityId);
            Param(insert, "@user", user.Id);
            Param(insert, "@option", optionId);
            await insert.ExecuteNonQueryAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<GlossaryEntryView>?> GlossaryEntriesAsync(int activityId, LmsUser user,
        CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        var permissions = await ActivityPermissionsAsync(db, activityId, user, "glossary", ct);
        if (permissions is null) return null;
        await using var command = new SqlCommand("""
            SELECT entry.id, entry.user_id, u.display_name, entry.concept, entry.definition, entry.created_at,
                entry.is_approved,
                (SELECT alias FROM dbo.lms_glossary_aliases alias
                 WHERE alias.entry_id = entry.id ORDER BY alias.alias FOR JSON PATH),
                (SELECT AVG(CONVERT(DECIMAL(5,2), rating.rating))
                 FROM dbo.lms_glossary_ratings rating WHERE rating.entry_id = entry.id),
                (SELECT COUNT(*) FROM dbo.lms_glossary_ratings rating WHERE rating.entry_id = entry.id),
                (SELECT rating FROM dbo.lms_glossary_ratings rating
                 WHERE rating.entry_id = entry.id AND rating.user_id = @user)
            FROM dbo.lms_glossary_entries entry JOIN dbo.lms_users u ON u.id = entry.user_id
            WHERE entry.activity_id = @activity
                AND (entry.is_approved = 1 OR @manage = 1 OR entry.user_id = @user)
            ORDER BY entry.concept, entry.id
            """, db);
        Param(command, "@activity", activityId);
        Param(command, "@user", user.Id);
        Param(command, "@manage", permissions.Value.CanManage);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var entries = new List<GlossaryEntryView>();
        while (await reader.ReadAsync(ct)) {
            var aliases = reader.IsDBNull(7) ? Array.Empty<string>() :
                (JsonSerializer.Deserialize<GlossaryAlias[]>(reader.GetString(7), JsonOptions) ?? [])
                    .Select(alias => alias.Alias).ToArray();
            entries.Add(new GlossaryEntryView(reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2),
                reader.GetString(3), reader.GetString(4), reader.GetDateTime(5), reader.GetBoolean(6), aliases,
                reader.IsDBNull(8) ? null : reader.GetDecimal(8), reader.GetInt32(9),
                reader.IsDBNull(10) ? null : reader.GetByte(10)));
        }
        return entries;
    }

    public async Task<int?> AddGlossaryEntryAsync(int activityId, GlossaryEntryRequest request, LmsUser user,
        CancellationToken ct) {
        ValidateGlossaryEntry(request);
        var aliases = NormalizeGlossaryAliases(request.Aliases);
        await using var db = Connect();
        await db.OpenAsync(ct);
        var permissions = await ActivityPermissionsAsync(db, activityId, user, "glossary", ct);
        if (permissions is null) return null;
        await using var transaction = (SqlTransaction)await db.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        await using var command = new SqlCommand("""
            INSERT INTO dbo.lms_glossary_entries (activity_id, user_id, concept, definition, is_approved)
            OUTPUT INSERTED.id
            SELECT a.id, @user, @concept, @definition,
                CASE WHEN a.glossary_requires_approval = 1 AND @manager = 0 THEN 0 ELSE 1 END
            FROM dbo.lms_activities a JOIN dbo.lms_sections s ON s.id = a.section_id
            WHERE a.id = @activity AND a.type = N'glossary'
                AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = s.course_id AND e.user_id = @user))
            """, db);
        Param(command, "@activity", activityId);
        Param(command, "@user", user.Id);
        Param(command, "@concept", request.Concept.Trim());
        Param(command, "@definition", request.Definition.Trim());
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@manager", permissions.Value.CanManage);
        var result = await command.ExecuteScalarAsync(ct);
        if (result is null) return null;
        var entryId = Convert.ToInt32(result);
        foreach (var alias in aliases) {
            await using var saveAlias = new SqlCommand("""
                INSERT INTO dbo.lms_glossary_aliases (entry_id, alias) VALUES (@entry, @alias)
                """, db, transaction);
            Param(saveAlias, "@entry", entryId);
            Param(saveAlias, "@alias", alias);
            await saveAlias.ExecuteNonQueryAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return entryId;
    }

    public async Task<GlossarySettingsView?> GlossarySettingsAsync(int activityId, LmsUser user,
        CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        var permissions = await ActivityPermissionsAsync(db, activityId, user, "glossary", ct);
        if (permissions is null || !permissions.Value.CanManage) return null;
        await using var command = new SqlCommand("""
            SELECT glossary_requires_approval FROM dbo.lms_activities
            WHERE id = @activity AND type = N'glossary'
            """, db);
        Param(command, "@activity", activityId);
        var result = await command.ExecuteScalarAsync(ct);
        return result is null ? null : new GlossarySettingsView(Convert.ToBoolean(result));
    }

    public async Task<bool> SetGlossarySettingsAsync(int activityId, GlossarySettingsRequest request,
        LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            UPDATE a SET glossary_requires_approval = @required
            FROM dbo.lms_activities a
            JOIN dbo.lms_sections s ON s.id = a.section_id
            WHERE a.id = @activity AND a.type = N'glossary'
                AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher'))
            """, db);
        Param(command, "@activity", activityId);
        Param(command, "@required", request.RequireApproval);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<bool> ApproveGlossaryEntryAsync(int activityId, int entryId,
        GlossaryApprovalRequest request, LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        var permissions = await ActivityPermissionsAsync(db, activityId, user, "glossary", ct);
        if (permissions is null || !permissions.Value.CanManage) return false;
        await using var command = new SqlCommand("""
            UPDATE dbo.lms_glossary_entries
            SET is_approved = @approved,
                approved_by = CASE WHEN @approved = 1 THEN @user ELSE NULL END,
                approved_at = CASE WHEN @approved = 1 THEN SYSUTCDATETIME() ELSE NULL END
            WHERE id = @entry AND activity_id = @activity
            """, db);
        Param(command, "@approved", request.IsApproved);
        Param(command, "@user", user.Id);
        Param(command, "@entry", entryId);
        Param(command, "@activity", activityId);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<bool> RateGlossaryEntryAsync(int activityId, int entryId, GlossaryRatingRequest request,
        LmsUser user, CancellationToken ct) {
        if (request.Rating is < 1 or > 5)
            throw new ArgumentException("Glossary ratings must be between 1 and 5.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        if (await ActivityPermissionsAsync(db, activityId, user, "glossary", ct) is null) return false;
        await using var transaction = (SqlTransaction)await db.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        await using var command = new SqlCommand("""
            IF EXISTS (
                SELECT 1 FROM dbo.lms_glossary_entries entry WITH (UPDLOCK, HOLDLOCK)
                JOIN dbo.lms_activities a ON a.id = entry.activity_id AND a.type = N'glossary'
                JOIN dbo.lms_sections s ON s.id = a.section_id
                WHERE entry.id = @entry AND entry.activity_id = @activity AND entry.is_approved = 1
                    AND entry.user_id <> @user
                    AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                        WHERE e.course_id = s.course_id AND e.user_id = @user)))
            BEGIN
                UPDATE dbo.lms_glossary_ratings SET rating = @rating, rated_at = SYSUTCDATETIME()
                WHERE entry_id = @entry AND user_id = @user;
                IF @@ROWCOUNT = 0
                    INSERT INTO dbo.lms_glossary_ratings (entry_id, user_id, rating)
                    VALUES (@entry, @user, @rating);
                SELECT 1;
            END ELSE SELECT 0;
            """, db, transaction);
        Param(command, "@rating", request.Rating);
        Param(command, "@entry", entryId);
        Param(command, "@activity", activityId);
        Param(command, "@user", user.Id);
        Param(command, "@admin", user.Role == "admin");
        var saved = Convert.ToInt32(await command.ExecuteScalarAsync(ct) ?? 0) == 1;
        if (saved) await transaction.CommitAsync(ct);
        else await transaction.RollbackAsync(ct);
        return saved;
    }

    public async Task<bool> DeleteGlossaryEntryAsync(int activityId, int entryId, LmsUser user, CancellationToken ct) {
        if (activityId <= 0 || entryId <= 0) throw new ArgumentException("Valid glossary and entry IDs are required.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            DELETE entry
            OUTPUT DELETED.id
            FROM dbo.lms_glossary_entries entry
            JOIN dbo.lms_activities a ON a.id = entry.activity_id AND a.type = N'glossary'
            JOIN dbo.lms_sections s ON s.id = a.section_id
            WHERE entry.id = @entry AND entry.activity_id = @activity
                AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = s.course_id AND e.user_id = @user
                        AND (e.role = N'teacher' OR entry.user_id = @user)))
            """, db);
        Param(command, "@activity", activityId);
        Param(command, "@entry", entryId);
        Param(command, "@user", user.Id);
        Param(command, "@admin", user.Role == "admin");
        return await command.ExecuteScalarAsync(ct) is not null;
    }

    public static void ValidateQuestion(QuizQuestionRequest request) {
        if (request is null) throw new ArgumentException("A quiz question is required.");
        var type = request.Type?.Trim().ToLowerInvariant();
        var prompt = request.Prompt?.Trim() ?? "";
        var options = request.Options ?? [];
        var correct = request.CorrectOptionIndexes ?? [];
        var answer = request.CorrectAnswer?.Trim();
        if (prompt.Length is < 1 or > 2000 || request.Points is < 0.01m or > 100m)
            throw new ArgumentException("Quiz prompts must be 1-2000 characters and points must be from 0.01 to 100.");
        if (type is not ("single_choice" or "multiple_choice" or "true_false" or "short_answer" or "essay"))
            throw new ArgumentException("Use single_choice, multiple_choice, true_false, short_answer, or essay questions.");
        if (type == "true_false") {
            if (options.Count != 0 || !string.IsNullOrEmpty(answer) || correct.Count != 1 ||
                correct[0] is < 0 or > 1)
                throw new ArgumentException("True/false questions need one correct answer: True (0) or False (1).");
            return;
        }
        if (type is "short_answer" or "essay") {
            if (options.Count != 0 || correct.Count != 0 ||
                type == "short_answer" && (string.IsNullOrWhiteSpace(answer) || answer.Length > 1000) ||
                type == "essay" && !string.IsNullOrEmpty(answer))
                throw new ArgumentException("Short-answer questions need a correct answer; essay questions are graded by a teacher.");
            return;
        }
        if (!string.IsNullOrEmpty(answer) || options.Count is < 2 or > 10 || options.Any(option =>
                string.IsNullOrWhiteSpace(option) || option.Trim().Length > 200) ||
            options.Select(option => option.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Count ||
            correct.Count == 0 || correct.Any(index => index < 0 || index >= options.Count) ||
            correct.Distinct().Count() != correct.Count ||
            (type == "single_choice" && correct.Count != 1))
            throw new ArgumentException("Choice questions need 2-10 options and valid, unique correct option indexes.");
    }

    public static void ValidateAnswers(QuizSubmitRequest request) {
        if (request is null || request.Answers is null || request.Answers.Count > 100 ||
            request.Answers.Any(answer => answer is null || answer.QuestionId <= 0 ||
                answer.SelectedOptions is null || answer.SelectedOptions.Count > 10 ||
                answer.SelectedOptions.Any(index => index < 0) ||
                answer.SelectedOptions.Distinct().Count() != answer.SelectedOptions.Count ||
                answer.Text?.Length > 1000) ||
            request.Answers.Select(answer => answer.QuestionId).Distinct().Count() != request.Answers.Count)
            throw new ArgumentException("Quiz answers must have unique question IDs and valid option selections.");
    }

    public static void ValidateDiscussion(ForumDiscussionRequest request) {
        if (request is null || string.IsNullOrWhiteSpace(request.Title) ||
            request.Title.Trim().Length > 255 || string.IsNullOrWhiteSpace(request.Body) ||
            request.Body.Trim().Length > 10000)
            throw new ArgumentException("Forum discussions need a title up to 255 characters and a post up to 10000 characters.");
    }

    public static void ValidatePost(ForumPostRequest request) {
        if (request is null || string.IsNullOrWhiteSpace(request.Body) ||
            request.Body.Trim().Length > 10000 || request.ParentPostId is <= 0)
            throw new ArgumentException("Forum replies must contain 1-10000 characters and use a valid parent post.");
    }

    public static void ValidateChoiceOptions(ChoiceOptionsRequest request) {
        if (request is null || request.Options is null || request.Options.Count is < 2 or > 20 ||
            request.Options.Any(option => string.IsNullOrWhiteSpace(option) || option.Trim().Length > 255) ||
            request.Options.Select(option => option.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != request.Options.Count)
            throw new ArgumentException("Choice polls need 2-20 unique options, each no longer than 255 characters.");
    }

    public static void ValidateChoiceSettings(ChoiceSettingsRequest request) {
        if (request is null || request.MaximumSelections is < 1 or > 20 ||
            !request.AllowMultiple && request.MaximumSelections != 1 ||
            request.OpensAt is { Kind: not DateTimeKind.Utc } || request.ClosesAt is { Kind: not DateTimeKind.Utc } ||
            request.OpensAt is not null && request.ClosesAt is not null && request.OpensAt >= request.ClosesAt)
            throw new ArgumentException("Poll settings require a valid UTC schedule and 1-20 selections.");
    }

    public static void ValidateGlossaryEntry(GlossaryEntryRequest request) {
        if (request is null || string.IsNullOrWhiteSpace(request.Concept) || request.Concept.Trim().Length > 255 ||
            string.IsNullOrWhiteSpace(request.Definition) || request.Definition.Trim().Length > 10000)
            throw new ArgumentException("Glossary entries need a concept up to 255 characters and a definition up to 10000 characters.");
        _ = NormalizeGlossaryAliases(request.Aliases);
    }

    private static string[] NormalizeGlossaryAliases(IReadOnlyList<string>? aliases) {
        aliases ??= [];
        var normalized = aliases.Select(alias => alias?.Trim() ?? "").Where(alias => alias.Length > 0).ToArray();
        if (normalized.Length > 20 || normalized.Any(alias => alias.Length > 255) ||
            normalized.Distinct(StringComparer.OrdinalIgnoreCase).Count() != normalized.Length)
            throw new ArgumentException("Glossary aliases must be unique, with no more than 20 aliases of 255 characters each.");
        return normalized;
    }

    public static decimal CalculateGrade(IReadOnlyList<QuizQuestionView> questions, IReadOnlyList<QuizAnswer> answers) {
        if (questions is null || questions.Count == 0)
            throw new ArgumentException("A quiz needs at least one question to be graded.");
        ValidateAnswers(new QuizSubmitRequest(answers));
        var answersByQuestion = answers.ToDictionary(answer => answer.QuestionId);
        if (answersByQuestion.Keys.Any(id => questions.All(question => question.Id != id)))
            throw new ArgumentException("Answers contain a question that does not belong to this quiz.");
        var totalPoints = questions.Sum(question => question.Points);
        if (totalPoints <= 0) throw new ArgumentException("Quiz questions must have positive points.");
        decimal earnedPoints = 0;
        foreach (var question in questions) {
            answersByQuestion.TryGetValue(question.Id, out var answer);
            answer ??= new QuizAnswer(question.Id, [], null);
            if (answer.SelectedOptions.Any(index => index >= question.Options.Count) ||
                (question.Type is "short_answer" or "essay" && answer.SelectedOptions.Count > 0) ||
                (question.Type is not ("short_answer" or "essay") && !string.IsNullOrEmpty(answer.Text)) ||
                (question.Type is "single_choice" or "true_false" && answer.SelectedOptions.Count > 1))
                throw new ArgumentException("An answer contains an option or text not valid for its question type.");
            if (IsCorrect(question, answer)) earnedPoints += question.Points;
        }
        return Math.Round(earnedPoints * 100m / totalPoints, 2, MidpointRounding.AwayFromZero);
    }

    private async Task<(bool CanManage, int CourseId)?> ActivityPermissionsAsync(SqlConnection db, int activityId,
        LmsUser user, string type, CancellationToken ct) {
        await using var command = new SqlCommand("""
            SELECT s.course_id, CASE WHEN @admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e
                WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher')
                THEN 1 ELSE 0 END, s.availability_json, a.availability_json
            FROM dbo.lms_activities a
            JOIN dbo.lms_sections s ON s.id = a.section_id
            JOIN dbo.lms_courses c ON c.id = s.course_id
            WHERE a.id = @activity AND a.type = @type AND (@admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e WHERE e.course_id = s.course_id AND e.user_id = @user
                    AND (e.role = N'teacher' OR (c.visible = 1 AND s.visible = 1 AND a.visible = 1))))
                AND (@admin = 1 OR a.group_members_only = 0 OR EXISTS (
                    SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher')
                    OR EXISTS (
                        SELECT 1
                        FROM dbo.lms_moodle_groups g
                        JOIN dbo.lms_moodle_group_members gm
                          ON gm.source_key = g.source_key AND gm.source_group_id = g.source_group_id
                        WHERE g.course_id = s.course_id AND gm.user_id = @user
                            AND (a.grouping_source_id IS NULL OR EXISTS (
                                SELECT 1 FROM dbo.lms_moodle_grouping_groups gg
                                WHERE gg.source_key = a.grouping_source_key
                                    AND gg.source_grouping_id = a.grouping_source_id
                                    AND gg.source_group_id = g.source_group_id))))
            """, db);
        Param(command, "@activity", activityId);
        Param(command, "@type", type);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        int courseId;
        bool canManage;
        string? sectionAvailability;
        string? activityAvailability;
        await using (var reader = await command.ExecuteReaderAsync(ct)) {
            if (!await reader.ReadAsync(ct)) return null;
            courseId = reader.GetInt32(0);
            canManage = reader.GetInt32(1) == 1;
            sectionAvailability = reader.IsDBNull(2) ? null : reader.GetString(2);
            activityAvailability = reader.IsDBNull(3) ? null : reader.GetString(3);
        }
        if (!canManage &&
            (!string.IsNullOrWhiteSpace(sectionAvailability) || !string.IsNullOrWhiteSpace(activityAvailability))) {
            var context = await MoodleAvailability.LoadContextAsync(db, courseId, user.Id, ct);
            if (!MoodleAvailability.IsAvailable(sectionAvailability, context) ||
                !MoodleAvailability.IsAvailable(activityAvailability, context)) return null;
        }
        return (canManage, courseId);
    }

    private static bool IsCorrect(QuizQuestionView question, QuizAnswer answer) {
        if (question.Type == "essay") return false;
        if (question.Type == "short_answer")
            return !string.IsNullOrWhiteSpace(answer.Text) &&
                string.Equals(answer.Text.Trim(), question.CorrectAnswer, StringComparison.OrdinalIgnoreCase);
        var selected = answer.SelectedOptions.Order().ToArray();
        return selected.SequenceEqual((question.CorrectOptionIndexes ?? []).Order());
    }

    private sealed record StoredQuestion(int Id, string Type, string Prompt, string[] Options,
        int[] CorrectOptionIndexes, string? CorrectAnswer, decimal Points);
    private sealed record StoredAnswer(IReadOnlyList<int> SelectedOptions, string? Text);
    private sealed record GlossaryAlias(string Alias);
}
