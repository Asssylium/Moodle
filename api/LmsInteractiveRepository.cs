using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace MoodleMigration.Api;

public sealed record QuizQuestionRequest(string Type, string Prompt, IReadOnlyList<string> Options,
    IReadOnlyList<int> CorrectOptionIndexes, string? CorrectAnswer, decimal Points);
public sealed record QuizSettingsRequest(int MaxAttempts);
public sealed record QuizQuestionView(int Id, string Type, string Prompt, IReadOnlyList<string> Options,
    IReadOnlyList<int>? CorrectOptionIndexes, string? CorrectAnswer, decimal Points);
public sealed record QuizAttemptSummary(long Id, int AttemptNumber, int UserId, string UserName, decimal? Grade,
    DateTime StartedAt, DateTime? SubmittedAt);
public sealed record QuizAttemptStart(QuizAttemptSummary Attempt, IReadOnlyList<QuizQuestionView> Questions);
public sealed record QuizAnswer(int QuestionId, IReadOnlyList<int> SelectedOptions, string? Text);
public sealed record QuizSubmitRequest(IReadOnlyList<QuizAnswer> Answers);
public sealed record QuizSubmitResult(long AttemptId, int AttemptNumber, decimal Grade, DateTime SubmittedAt);
public sealed record ForumPostView(int Id, int? ParentPostId, int UserId, string Author, string Body,
    DateTime CreatedAt);
public sealed record ForumDiscussionView(int Id, int UserId, string Author, string Title, DateTime CreatedAt,
    IReadOnlyList<ForumPostView> Posts);
public sealed record ForumDiscussionRequest(string Title, string Body);
public sealed record ForumPostRequest(string Body, int? ParentPostId);
public sealed record ChoiceOptionsRequest(IReadOnlyList<string> Options);
public sealed record ChoiceVoteRequest(int OptionId);
public sealed record ChoiceOptionView(int Id, string Text, int? Votes);
public sealed record ChoicePollView(IReadOnlyList<ChoiceOptionView> Options, int? SelectedOptionId,
    bool ResultsVisible, int? TotalVotes);
public sealed record GlossaryEntryRequest(string Concept, string Definition);
public sealed record GlossaryEntryView(int Id, int UserId, string Author, string Concept, string Definition,
    DateTime CreatedAt);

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
        if (activityId <= 0 || maxAttempts is < 1 or > 10)
            throw new ArgumentException("Maximum quiz attempts must be between 1 and 10.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            UPDATE a SET quiz_max_attempts = @attempts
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
        Param(command, "@attempts", maxAttempts);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        return await command.ExecuteScalarAsync(ct) is not null;
    }

    public async Task<QuizSettingsRequest?> QuizSettingsAsync(int activityId, LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        if (await ActivityPermissionsAsync(db, activityId, user, "quiz", ct) is null) return null;
        await using var command = new SqlCommand(
            "SELECT quiz_max_attempts FROM dbo.lms_activities WHERE id = @activity", db);
        Param(command, "@activity", activityId);
        return new QuizSettingsRequest(Convert.ToInt32(await command.ExecuteScalarAsync(ct)));
    }

    public async Task<QuizAttemptStart?> StartQuizAttemptAsync(int activityId, LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var transaction = (SqlTransaction)await db.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        await using (var access = new SqlCommand("""
            SELECT a.quiz_max_attempts, (SELECT COUNT(*) FROM dbo.lms_quiz_questions q WHERE q.activity_id = a.id)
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
            return new QuizAttemptStart(attempt, questions);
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
        await using var command = new SqlCommand("""
            SELECT t.id, t.attempt_number, t.user_id, u.display_name, t.grade, t.started_at, t.submitted_at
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
            reader.GetDateTime(5), reader.IsDBNull(6) ? null : reader.GetDateTime(6)));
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
        await using (var attemptCommand = new SqlCommand("""
            SELECT t.attempt_number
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
            var result = await attemptCommand.ExecuteScalarAsync(ct);
            if (result is null) return null;
            attemptNumber = Convert.ToInt32(result);
        }

        var questions = new List<StoredQuestion>();
        await using (var questionCommand = new SqlCommand("""
            SELECT id, question_type, options_json, correct_option_indexes_json, correct_answer, points
            FROM dbo.lms_quiz_questions WHERE activity_id = @activity ORDER BY position, id
            """, db, transaction)) {
            Param(questionCommand, "@activity", activityId);
            await using var reader = await questionCommand.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) questions.Add(new StoredQuestion(reader.GetInt32(0),
                reader.GetString(1), JsonSerializer.Deserialize<string[]>(reader.GetString(2), JsonOptions) ?? [],
                JsonSerializer.Deserialize<int[]>(reader.GetString(3), JsonOptions) ?? [],
                reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetDecimal(5)));
        }
        if (questions.Count == 0) throw new InvalidOperationException("This quiz has no questions.");
        var gradeQuestions = questions.Select(question => new QuizQuestionView(question.Id, question.Type,
            "", question.Options, question.CorrectOptionIndexes, question.CorrectAnswer, question.Points)).ToArray();
        var grade = CalculateGrade(gradeQuestions, request.Answers);
        var answersByQuestion = request.Answers.ToDictionary(answer => answer.QuestionId);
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
        await using (var update = new SqlCommand("""
            UPDATE dbo.lms_quiz_attempts SET grade = @grade, submitted_at = SYSUTCDATETIME()
            OUTPUT INSERTED.submitted_at
            WHERE id = @attempt AND submitted_at IS NULL
            """, db, transaction)) {
            Param(update, "@grade", grade);
            Param(update, "@attempt", attemptId);
            var savedAt = await update.ExecuteScalarAsync(ct);
            if (savedAt is null)
                throw new InvalidOperationException("This attempt has already been submitted.");
            await transaction.CommitAsync(ct);
            return new QuizSubmitResult(attemptId, attemptNumber, grade, Convert.ToDateTime(savedAt));
        }
    }

    public async Task<IReadOnlyList<ForumDiscussionView>?> ForumDiscussionsAsync(int activityId, LmsUser user,
        CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        if (await ActivityPermissionsAsync(db, activityId, user, "forum", ct) is null) return null;
        await using var command = new SqlCommand("""
            SELECT d.id, d.user_id, author.display_name, d.title, d.created_at,
                   p.id, p.parent_post_id, p.user_id, postauthor.display_name, p.body, p.created_at
            FROM dbo.lms_forum_discussions d
            JOIN dbo.lms_users author ON author.id = d.user_id
            JOIN dbo.lms_activities a ON a.id = d.activity_id
            JOIN dbo.lms_sections s ON s.id = a.section_id
            JOIN dbo.lms_courses c ON c.id = s.course_id
            LEFT JOIN dbo.lms_forum_posts p ON p.discussion_id = d.id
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
        Param(command, "@user", user.Id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var discussions = new Dictionary<int, (int UserId, string Author, string Title, DateTime CreatedAt,
            List<ForumPostView> Posts)>();
        while (await reader.ReadAsync(ct)) {
            var id = reader.GetInt32(0);
            if (!discussions.TryGetValue(id, out var discussion))
                discussion = (reader.GetInt32(1), reader.GetString(2), reader.GetString(3), reader.GetDateTime(4), []);
            if (!reader.IsDBNull(5)) discussion.Posts.Add(new ForumPostView(reader.GetInt32(5),
                reader.IsDBNull(6) ? null : reader.GetInt32(6), reader.GetInt32(7), reader.GetString(8),
                reader.GetString(9), reader.GetDateTime(10)));
            discussions[id] = discussion;
        }
        return discussions.Select(item => new ForumDiscussionView(item.Key, item.Value.UserId, item.Value.Author,
            item.Value.Title, item.Value.CreatedAt, item.Value.Posts)).ToArray();
    }

    public async Task<int?> CreateForumDiscussionAsync(int activityId, ForumDiscussionRequest request, LmsUser user,
        CancellationToken ct) {
        ValidateDiscussion(request);
        await using var db = Connect();
        await db.OpenAsync(ct);
        if (await ActivityPermissionsAsync(db, activityId, user, "forum", ct) is null) return null;
        await using var transaction = (SqlTransaction)await db.BeginTransactionAsync(ct);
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
            INSERT INTO dbo.lms_forum_posts (discussion_id, user_id, body) VALUES (@discussion, @user, @body)
            """, db, transaction);
        Param(createPost, "@discussion", discussionId);
        Param(createPost, "@user", user.Id);
        Param(createPost, "@body", request.Body.Trim());
        await createPost.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        return discussionId;
    }

    public async Task<int?> AddForumPostAsync(int activityId, int discussionId, ForumPostRequest request, LmsUser user,
        CancellationToken ct) {
        ValidatePost(request);
        await using var db = Connect();
        await db.OpenAsync(ct);
        if (await ActivityPermissionsAsync(db, activityId, user, "forum", ct) is null) return null;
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
            """, db);
        Param(command, "@activity", activityId);
        Param(command, "@discussion", discussionId);
        command.Parameters.Add("@parent", SqlDbType.Int).Value = (object?)request.ParentPostId ?? DBNull.Value;
        Param(command, "@user", user.Id);
        Param(command, "@body", request.Body.Trim());
        Param(command, "@admin", user.Role == "admin");
        var result = await command.ExecuteScalarAsync(ct);
        return result is null ? null : Convert.ToInt32(result);
    }

    public async Task<ChoicePollView?> ChoicePollAsync(int activityId, LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        var permissions = await ActivityPermissionsAsync(db, activityId, user, "choice", ct);
        if (permissions is null) return null;
        var options = new List<(int Id, string Text, int Votes, bool Selected)>();
        await using (var command = new SqlCommand("""
            SELECT o.id, o.option_text, COUNT(r.user_id), MAX(CASE WHEN r.user_id = @user THEN 1 ELSE 0 END)
            FROM dbo.lms_choice_options o
            JOIN dbo.lms_activities a ON a.id = o.activity_id
            JOIN dbo.lms_sections s ON s.id = a.section_id
            JOIN dbo.lms_courses c ON c.id = s.course_id
            LEFT JOIN dbo.lms_choice_responses r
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
        var selectedOptionId = options.FirstOrDefault(option => option.Selected).Id;
        int? selected = options.Any(option => option.Selected) ? selectedOptionId : null;
        return new ChoicePollView(options.Select(option =>
            new ChoiceOptionView(option.Id, option.Text, visible ? option.Votes : null)).ToArray(), selected,
            visible, visible ? options.Sum(option => option.Votes) : null);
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
                SELECT 1 FROM dbo.lms_choice_responses r WHERE r.activity_id = a.id)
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

    public async Task<bool> VoteChoiceAsync(int activityId, int optionId, LmsUser user, CancellationToken ct) {
        if (activityId <= 0 || optionId <= 0)
            throw new ArgumentException("Valid poll and option IDs are required.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        if (await ActivityPermissionsAsync(db, activityId, user, "choice", ct) is null) return false;
        await using var transaction = (SqlTransaction)await db.BeginTransactionAsync(ct);
        await using var command = new SqlCommand("""
            IF EXISTS (SELECT 1 FROM dbo.lms_activities a
                JOIN dbo.lms_sections s ON s.id = a.section_id
                JOIN dbo.lms_courses c ON c.id = s.course_id
                JOIN dbo.lms_choice_options o ON o.activity_id = a.id AND o.id = @option
                WHERE a.id = @activity AND a.type = N'choice'
                    AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                        WHERE e.course_id = s.course_id AND e.user_id = @user)))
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
                                        AND gg.source_group_id = g.source_group_id)))))
            BEGIN
                IF EXISTS (SELECT 1 FROM dbo.lms_choice_responses WITH (UPDLOCK, HOLDLOCK)
                    WHERE activity_id = @activity AND user_id = @user)
                    UPDATE dbo.lms_choice_responses SET option_id = @option, submitted_at = SYSUTCDATETIME()
                    WHERE activity_id = @activity AND user_id = @user;
                ELSE INSERT INTO dbo.lms_choice_responses (activity_id, user_id, option_id)
                    VALUES (@activity, @user, @option);
                SELECT 1;
            END ELSE SELECT 0;
            """, db, transaction);
        Param(command, "@activity", activityId);
        Param(command, "@option", optionId);
        Param(command, "@user", user.Id);
        Param(command, "@admin", user.Role == "admin");
        var saved = Convert.ToInt32(await command.ExecuteScalarAsync(ct) ?? 0) == 1;
        await transaction.CommitAsync(ct);
        return saved;
    }

    public async Task<IReadOnlyList<GlossaryEntryView>?> GlossaryEntriesAsync(int activityId, LmsUser user,
        CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        if (await ActivityPermissionsAsync(db, activityId, user, "glossary", ct) is null) return null;
        await using var command = new SqlCommand("""
            SELECT entry.id, entry.user_id, u.display_name, entry.concept, entry.definition, entry.created_at
            FROM dbo.lms_glossary_entries entry JOIN dbo.lms_users u ON u.id = entry.user_id
            WHERE entry.activity_id = @activity
            ORDER BY entry.concept, entry.id
            """, db);
        Param(command, "@activity", activityId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var entries = new List<GlossaryEntryView>();
        while (await reader.ReadAsync(ct)) entries.Add(new GlossaryEntryView(reader.GetInt32(0),
            reader.GetInt32(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetDateTime(5)));
        return entries;
    }

    public async Task<int?> AddGlossaryEntryAsync(int activityId, GlossaryEntryRequest request, LmsUser user,
        CancellationToken ct) {
        ValidateGlossaryEntry(request);
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            INSERT INTO dbo.lms_glossary_entries (activity_id, user_id, concept, definition)
            OUTPUT INSERTED.id
            SELECT a.id, @user, @concept, @definition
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
        var result = await command.ExecuteScalarAsync(ct);
        return result is null ? null : Convert.ToInt32(result);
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
        if (type is not ("single_choice" or "multiple_choice" or "true_false" or "short_answer"))
            throw new ArgumentException("Use single_choice, multiple_choice, true_false, or short_answer questions.");
        if (type == "true_false") {
            if (options.Count != 0 || !string.IsNullOrEmpty(answer) || correct.Count != 1 ||
                correct[0] is < 0 or > 1)
                throw new ArgumentException("True/false questions need one correct answer: True (0) or False (1).");
            return;
        }
        if (type == "short_answer") {
            if (options.Count != 0 || correct.Count != 0 || string.IsNullOrWhiteSpace(answer) || answer.Length > 1000)
                throw new ArgumentException("Short-answer questions need one correct answer up to 1000 characters.");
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

    public static void ValidateGlossaryEntry(GlossaryEntryRequest request) {
        if (request is null || string.IsNullOrWhiteSpace(request.Concept) || request.Concept.Trim().Length > 255 ||
            string.IsNullOrWhiteSpace(request.Definition) || request.Definition.Trim().Length > 10000)
            throw new ArgumentException("Glossary entries need a concept up to 255 characters and a definition up to 10000 characters.");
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
                (question.Type == "short_answer" && answer.SelectedOptions.Count > 0) ||
                (question.Type != "short_answer" && !string.IsNullOrEmpty(answer.Text)) ||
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
        if (question.Type == "short_answer")
            return !string.IsNullOrWhiteSpace(answer.Text) &&
                string.Equals(answer.Text.Trim(), question.CorrectAnswer, StringComparison.OrdinalIgnoreCase);
        var selected = answer.SelectedOptions.Order().ToArray();
        return selected.SequenceEqual((question.CorrectOptionIndexes ?? []).Order());
    }

    private sealed record StoredQuestion(int Id, string Type, string[] Options, int[] CorrectOptionIndexes,
        string? CorrectAnswer, decimal Points);
    private sealed record StoredAnswer(IReadOnlyList<int> SelectedOptions, string? Text);
}
