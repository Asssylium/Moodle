using System.Data;
using Microsoft.Data.SqlClient;

namespace MoodleMigration.Api;

public sealed record QuizSummary(int Id, int SectionId, string Title, bool IsPublished, decimal? Score, decimal? MaxScore);
public sealed record QuizOption(int Id, string Label, bool IsCorrect);
public sealed record QuizQuestion(int Id, string Prompt, decimal Points, IReadOnlyList<QuizOption> Options);
public sealed record QuizDetail(int Id, string Title, bool CanAuthor, IReadOnlyList<QuizQuestion> Questions,
    decimal? Score, decimal? MaxScore);
public sealed record QuizCreateRequest(int SectionId, string Title);
public sealed record LegacyQuizQuestionRequest(string Prompt, decimal Points, IReadOnlyList<string> Options, int CorrectIndex);
public sealed record QuizPublicationRequest(bool IsPublished);
public sealed record QuizAttemptRequest(Dictionary<int, int> Answers);
public sealed record QuizAttemptResult(decimal Score, decimal MaxScore);
public enum QuizSubmitStatus { Saved, NotFound, AlreadyAttempted }
public sealed record QuizSubmitOutcome(QuizSubmitStatus Status, QuizAttemptResult? Result);

public sealed class QuizRepository(IConfiguration configuration) {
    private SqlConnection Connect() {
        var settings = new SqlConnectionStringBuilder(configuration.GetConnectionString("Moodle")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Moodle."));
        if (string.IsNullOrWhiteSpace(settings.InitialCatalog)) throw new InvalidOperationException("Specify Database.");
        return new SqlConnection(settings.ConnectionString);
    }
    private static void Param(SqlCommand command, string name, object value) => command.Parameters.AddWithValue(name, value);
    private static bool CanAuthor(LmsUser user) => user.Role is "admin" or "teacher";

    private static async Task<(bool Access, bool Author)> CourseAccessAsync(SqlConnection db, int courseId,
        LmsUser user, CancellationToken ct) {
        await using var command = new SqlCommand("""
            SELECT CASE WHEN @admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                WHERE e.course_id = c.id AND e.user_id = @user) THEN 1 ELSE 0 END,
                CASE WHEN @admin = 1 OR (@teacher = 1 AND EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                WHERE e.course_id = c.id AND e.user_id = @user AND e.role = N'teacher')) THEN 1 ELSE 0 END
            FROM dbo.lms_courses c WHERE c.id = @course
            """, db);
        Param(command, "@admin", user.Role == "admin"); Param(command, "@teacher", user.Role == "teacher");
        Param(command, "@user", user.Id); Param(command, "@course", courseId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return (false, false);
        return (reader.GetInt32(0) == 1, reader.GetInt32(1) == 1);
    }

    public async Task<IReadOnlyList<QuizSummary>?> ListAsync(int courseId, LmsUser user, CancellationToken ct) {
        if (courseId <= 0) return null;
        await using var db = Connect(); await db.OpenAsync(ct);
        var access = await CourseAccessAsync(db, courseId, user, ct);
        if (!access.Access) return null;
        await using var command = new SqlCommand("""
            SELECT q.id, q.section_id, q.title, q.is_published, a.score, a.max_score
            FROM dbo.lms_quizzes q JOIN dbo.lms_sections s ON s.id = q.section_id
            LEFT JOIN dbo.lms_quiz_attempts a ON a.quiz_id = q.id AND a.user_id = @user
            WHERE s.course_id = @course AND (@author = 1 OR q.is_published = 1)
            ORDER BY s.position, q.id
            """, db);
        Param(command, "@course", courseId); Param(command, "@user", user.Id);
        Param(command, "@author", access.Author);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var quizzes = new List<QuizSummary>();
        while (await reader.ReadAsync(ct)) quizzes.Add(new QuizSummary(reader.GetInt32(0), reader.GetInt32(1),
            reader.GetString(2), reader.GetBoolean(3), reader.IsDBNull(4) ? null : reader.GetDecimal(4),
            reader.IsDBNull(5) ? null : reader.GetDecimal(5)));
        return quizzes;
    }

    public async Task<QuizDetail?> GetAsync(int quizId, LmsUser user, CancellationToken ct) {
        if (quizId <= 0) return null;
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var info = new SqlCommand("""
            SELECT q.title, q.is_published, s.course_id, a.score, a.max_score
            FROM dbo.lms_quizzes q JOIN dbo.lms_sections s ON s.id = q.section_id
            LEFT JOIN dbo.lms_quiz_attempts a ON a.quiz_id = q.id AND a.user_id = @user
            WHERE q.id = @quiz
            """, db);
        Param(info, "@quiz", quizId); Param(info, "@user", user.Id);
        string title; bool published; int courseId; decimal? score; decimal? maxScore;
        await using (var reader = await info.ExecuteReaderAsync(ct)) {
            if (!await reader.ReadAsync(ct)) return null;
            title = reader.GetString(0); published = reader.GetBoolean(1); courseId = reader.GetInt32(2);
            score = reader.IsDBNull(3) ? null : reader.GetDecimal(3);
            maxScore = reader.IsDBNull(4) ? null : reader.GetDecimal(4);
        }
        var access = await CourseAccessAsync(db, courseId, user, ct);
        if (!access.Access || !access.Author && !published) return null;
        var questions = new List<(int Id, string Prompt, decimal Points)>();
        await using (var command = new SqlCommand("""
            SELECT id, prompt, points FROM dbo.lms_quiz_questions WHERE quiz_id = @quiz ORDER BY id
            """, db)) {
            Param(command, "@quiz", quizId);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) questions.Add((reader.GetInt32(0), reader.GetString(1), reader.GetDecimal(2)));
        }
        var options = questions.ToDictionary(item => item.Id, _ => new List<QuizOption>());
        await using (var command = new SqlCommand("""
            SELECT o.id, o.question_id, o.label, o.is_correct FROM dbo.lms_quiz_options o
            JOIN dbo.lms_quiz_questions q ON q.id = o.question_id
            WHERE q.quiz_id = @quiz ORDER BY o.id
            """, db)) {
            Param(command, "@quiz", quizId);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) options[reader.GetInt32(1)].Add(new QuizOption(
                reader.GetInt32(0), reader.GetString(2), access.Author && reader.GetBoolean(3)));
        }
        return new QuizDetail(quizId, title, access.Author, questions.Select(item =>
            new QuizQuestion(item.Id, item.Prompt, item.Points, options[item.Id])).ToList(), score, maxScore);
    }

    public async Task<int?> CreateAsync(int sectionId, LmsUser user, QuizCreateRequest request, CancellationToken ct) {
        if (!CanAuthor(user) || sectionId <= 0 || request.SectionId != sectionId) return null;
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 255)
            throw new ArgumentException("Quiz title must be between 1 and 255 characters.");
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            INSERT INTO dbo.lms_quizzes (section_id, title) OUTPUT INSERTED.id
            SELECT s.id, @title FROM dbo.lms_sections s WHERE s.id = @section AND
                (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e WHERE e.course_id = s.course_id
                AND e.user_id = @user AND e.role = N'teacher'))
            """, db);
        Param(command, "@section", sectionId); Param(command, "@title", request.Title.Trim());
        Param(command, "@admin", user.Role == "admin"); Param(command, "@user", user.Id);
        return await command.ExecuteScalarAsync(ct) is int id ? id : null;
    }

    public async Task<int?> AddQuestionAsync(int quizId, LmsUser user, LegacyQuizQuestionRequest request, CancellationToken ct) {
        if (!CanAuthor(user) || quizId <= 0) return null;
        if (string.IsNullOrWhiteSpace(request.Prompt) || request.Prompt.Length > 2000 ||
            request.Points is <= 0 or > 1000 || request.Options is null || request.Options.Count is < 2 or > 6 ||
            request.CorrectIndex < 0 || request.CorrectIndex >= request.Options.Count ||
            request.Options.Any(option => string.IsNullOrWhiteSpace(option) || option.Length > 1000))
            throw new ArgumentException("Question needs a prompt, 2–6 choices, one correct choice, and 0–1000 points.");
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await using (var access = new SqlCommand("""
            SELECT 1 FROM dbo.lms_quizzes q WITH (UPDLOCK, HOLDLOCK)
            JOIN dbo.lms_sections s ON s.id = q.section_id WHERE q.id = @quiz
            AND NOT EXISTS (SELECT 1 FROM dbo.lms_quiz_attempts a WHERE a.quiz_id = q.id)
            AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher'))
            """, db, tx)) {
            Param(access, "@quiz", quizId); Param(access, "@admin", user.Role == "admin");
            Param(access, "@user", user.Id);
            if (await access.ExecuteScalarAsync(ct) is null) return null;
        }
        await using var insert = new SqlCommand("""
            INSERT INTO dbo.lms_quiz_questions (quiz_id, prompt, points)
            OUTPUT INSERTED.id VALUES (@quiz, @prompt, @points)
            """, db, tx);
        Param(insert, "@quiz", quizId); Param(insert, "@prompt", request.Prompt.Trim());
        Param(insert, "@points", request.Points);
        var questionId = (int)(await insert.ExecuteScalarAsync(ct) ?? throw new InvalidOperationException("Question insert failed."));
        for (var i = 0; i < request.Options.Count; i++) {
            await using var option = new SqlCommand("""
                INSERT INTO dbo.lms_quiz_options (question_id, label, is_correct) VALUES (@question, @label, @correct)
                """, db, tx);
            Param(option, "@question", questionId); Param(option, "@label", request.Options[i].Trim());
            Param(option, "@correct", i == request.CorrectIndex);
            await option.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return questionId;
    }

    public async Task<bool> PublishAsync(int quizId, LmsUser user, bool published, CancellationToken ct) {
        if (!CanAuthor(user) || quizId <= 0) return false;
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            UPDATE q SET is_published = @published FROM dbo.lms_quizzes q
            JOIN dbo.lms_sections s ON s.id = q.section_id WHERE q.id = @quiz
            AND NOT EXISTS (SELECT 1 FROM dbo.lms_quiz_attempts a WHERE a.quiz_id = q.id)
            AND EXISTS (SELECT 1 FROM dbo.lms_quiz_questions x WHERE x.quiz_id = q.id)
            AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher'))
            """, db);
        Param(command, "@quiz", quizId); Param(command, "@published", published);
        Param(command, "@admin", user.Role == "admin"); Param(command, "@user", user.Id);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<QuizSubmitOutcome> SubmitAsync(int quizId, LmsUser user, QuizAttemptRequest request, CancellationToken ct) {
        if (user.Role != "student" || quizId <= 0) return new(QuizSubmitStatus.NotFound, null);
        if (request.Answers is null || request.Answers.Count is < 1 or > 200)
            throw new ArgumentException("Answer every question once.");
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await using (var access = new SqlCommand("""
            SELECT 1 FROM dbo.lms_quizzes q WITH (UPDLOCK, HOLDLOCK)
            JOIN dbo.lms_sections s ON s.id = q.section_id
            JOIN dbo.lms_enrolments e ON e.course_id = s.course_id AND e.user_id = @user AND e.role = N'student'
            WHERE q.id = @quiz AND q.is_published = 1
            """, db, tx)) {
            Param(access, "@quiz", quizId); Param(access, "@user", user.Id);
            if (await access.ExecuteScalarAsync(ct) is null) return new(QuizSubmitStatus.NotFound, null);
        }
        await using (var existing = new SqlCommand("""
            SELECT 1 FROM dbo.lms_quiz_attempts WHERE quiz_id = @quiz AND user_id = @user
            """, db, tx)) {
            Param(existing, "@quiz", quizId); Param(existing, "@user", user.Id);
            if (await existing.ExecuteScalarAsync(ct) is not null) return new(QuizSubmitStatus.AlreadyAttempted, null);
        }
        var questions = new Dictionary<int, decimal>();
        var options = new Dictionary<int, (int QuestionId, bool Correct)>();
        await using (var command = new SqlCommand("""
            SELECT q.id, q.points, o.id, o.is_correct FROM dbo.lms_quiz_questions q
            JOIN dbo.lms_quiz_options o ON o.question_id = q.id WHERE q.quiz_id = @quiz
            """, db, tx)) {
            Param(command, "@quiz", quizId);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) {
                questions[reader.GetInt32(0)] = reader.GetDecimal(1);
                options[reader.GetInt32(2)] = (reader.GetInt32(0), reader.GetBoolean(3));
            }
        }
        if (questions.Count == 0 || request.Answers.Count != questions.Count ||
            request.Answers.Any(answer => !questions.ContainsKey(answer.Key) ||
                !options.TryGetValue(answer.Value, out var option) || option.QuestionId != answer.Key))
            throw new ArgumentException("Submit one valid choice for every question.");
        var maxScore = questions.Values.Sum();
        var score = request.Answers.Sum(answer => options[answer.Value].Correct ? questions[answer.Key] : 0m);
        await using var insert = new SqlCommand("""
            INSERT INTO dbo.lms_quiz_attempts (quiz_id, user_id, score, max_score)
            OUTPUT INSERTED.id VALUES (@quiz, @user, @score, @max)
            """, db, tx);
        Param(insert, "@quiz", quizId); Param(insert, "@user", user.Id);
        Param(insert, "@score", score); Param(insert, "@max", maxScore);
        var attemptId = (int)(await insert.ExecuteScalarAsync(ct) ?? throw new InvalidOperationException("Attempt insert failed."));
        foreach (var answer in request.Answers) {
            await using var command = new SqlCommand("""
                INSERT INTO dbo.lms_quiz_answers (attempt_id, question_id, option_id)
                VALUES (@attempt, @question, @option)
                """, db, tx);
            Param(command, "@attempt", attemptId); Param(command, "@question", answer.Key);
            Param(command, "@option", answer.Value);
            await command.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return new(QuizSubmitStatus.Saved, new QuizAttemptResult(score, maxScore));
    }
}
