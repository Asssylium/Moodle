using System.Data;
using Microsoft.Data.SqlClient;

namespace MoodleMigration.Api;

public sealed record AssignmentItem(int Id, int SectionId, string Title, string Instructions,
    DateTime? DueAt, bool IsPublished, string? MySubmission, decimal? MyGrade, string? MyFeedback);
public sealed record AssignmentList(bool CanAuthor, IReadOnlyList<AssignmentItem> Items);
public sealed record AssignmentRequest(int SectionId, string Title, string Instructions, DateTime? DueAt, bool IsPublished);
public sealed record AssignmentSubmissionRequest(string Body);
public sealed record AssignmentGradeRequest(decimal Grade, string? Feedback);
public sealed record SubmissionItem(int UserId, string StudentName, string Body, DateTime SubmittedAt,
    decimal? Grade, string? Feedback);
public enum SubmissionSaveStatus { Saved, NotFound, Closed, Graded }

public sealed class AssignmentRepository(IConfiguration configuration) {
    private SqlConnection Connect() {
        var settings = new SqlConnectionStringBuilder(configuration.GetConnectionString("Moodle")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Moodle."));
        if (string.IsNullOrWhiteSpace(settings.InitialCatalog)) throw new InvalidOperationException("Specify Database.");
        return new SqlConnection(settings.ConnectionString);
    }
    private static void Param(SqlCommand command, string key, object value) => command.Parameters.AddWithValue(key, value);
    private static bool Author(LmsUser user) => user.Role is "admin" or "teacher";
    private static void Validate(AssignmentRequest request) {
        if (request.SectionId <= 0 || string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 255 ||
            request.Instructions is null || request.Instructions.Length > 100_000 ||
            (request.DueAt.HasValue && request.DueAt.Value.Kind != DateTimeKind.Utc))
            throw new ArgumentException("Use a section, title (1–255), instructions (up to 100,000), and UTC due date.");
    }

    private static async Task<(bool Access, bool Author)> AccessAsync(SqlConnection db, int courseId,
        LmsUser user, CancellationToken ct) {
        await using var command = new SqlCommand("""
            SELECT CASE WHEN @admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                WHERE e.course_id = c.id AND e.user_id = @user) THEN 1 ELSE 0 END,
                CASE WHEN @admin = 1 OR (@teacher = 1 AND EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                WHERE e.course_id = c.id AND e.user_id = @user AND e.role = N'teacher')) THEN 1 ELSE 0 END
            FROM dbo.lms_courses c WHERE c.id = @course
            """, db);
        Param(command, "@admin", user.Role == "admin"); Param(command, "@teacher", user.Role == "teacher");
        Param(command, "@user", user.Id);
        Param(command, "@course", courseId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return (false, false);
        return (reader.GetInt32(0) == 1, reader.GetInt32(1) == 1);
    }

    public async Task<AssignmentList?> ListAsync(int courseId, LmsUser user, CancellationToken ct) {
        if (courseId <= 0) return null;
        await using var db = Connect(); await db.OpenAsync(ct);
        var access = await AccessAsync(db, courseId, user, ct);
        if (!access.Access) return null;
        await using var command = new SqlCommand("""
            SELECT a.id, a.section_id, a.title, a.instructions, a.due_at, a.is_published,
                mine.body, mine.grade, mine.feedback
            FROM dbo.lms_assignments a JOIN dbo.lms_sections s ON s.id = a.section_id
            LEFT JOIN dbo.lms_submissions mine ON mine.assignment_id = a.id AND mine.user_id = @user
            WHERE s.course_id = @course AND (@author = 1 OR a.is_published = 1)
            ORDER BY s.position, s.id, a.id
            """, db);
        Param(command, "@user", user.Id); Param(command, "@course", courseId);
        Param(command, "@author", access.Author);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var items = new List<AssignmentItem>();
        while (await reader.ReadAsync(ct)) items.Add(new AssignmentItem(
            reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2), reader.GetString(3),
            reader.IsDBNull(4) ? null : DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc), reader.GetBoolean(5),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            reader.IsDBNull(7) ? null : reader.GetDecimal(7),
            reader.IsDBNull(8) ? null : reader.GetString(8)));
        return new AssignmentList(access.Author, items);
    }

    public async Task<int?> CreateAsync(int sectionId, LmsUser user, AssignmentRequest request, CancellationToken ct) {
        Validate(request);
        if (request.SectionId != sectionId || !Author(user)) return null;
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            INSERT INTO dbo.lms_assignments (section_id, title, instructions, due_at, is_published)
            OUTPUT INSERTED.id
            SELECT s.id, @title, @instructions, @due, @published
            FROM dbo.lms_sections s WHERE s.id = @section AND (@admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e WHERE e.course_id = s.course_id
                AND e.user_id = @user AND e.role = N'teacher'))
            """, db);
        Param(command, "@section", sectionId); Param(command, "@title", request.Title.Trim());
        Param(command, "@instructions", request.Instructions);
        Param(command, "@due", (object?)request.DueAt ?? DBNull.Value);
        Param(command, "@published", request.IsPublished);
        Param(command, "@admin", user.Role == "admin"); Param(command, "@user", user.Id);
        return await command.ExecuteScalarAsync(ct) is int id ? id : null;
    }

    public async Task<bool> UpdateAsync(int id, LmsUser user, AssignmentRequest request, CancellationToken ct) {
        Validate(request);
        if (id <= 0 || !Author(user)) return false;
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            UPDATE a SET title = @title, instructions = @instructions, due_at = @due,
                is_published = @published, updated_at = SYSUTCDATETIME()
            FROM dbo.lms_assignments a JOIN dbo.lms_sections s ON s.id = a.section_id
            WHERE a.id = @id AND a.section_id = @section AND (@admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e WHERE e.course_id = s.course_id
                AND e.user_id = @user AND e.role = N'teacher'))
            """, db);
        Param(command, "@id", id); Param(command, "@section", request.SectionId);
        Param(command, "@title", request.Title.Trim()); Param(command, "@instructions", request.Instructions);
        Param(command, "@due", (object?)request.DueAt ?? DBNull.Value);
        Param(command, "@published", request.IsPublished);
        Param(command, "@admin", user.Role == "admin"); Param(command, "@user", user.Id);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<SubmissionSaveStatus> SubmitAsync(int assignmentId, LmsUser user,
        AssignmentSubmissionRequest request, CancellationToken ct) {
        if (user.Role != "student" || assignmentId <= 0) return SubmissionSaveStatus.NotFound;
        if (string.IsNullOrWhiteSpace(request.Body) || request.Body.Length > 100_000)
            throw new ArgumentException("Submission must be between 1 and 100,000 characters.");
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await using (var access = new SqlCommand("""
            SELECT a.due_at, sub.grade
            FROM dbo.lms_assignments a JOIN dbo.lms_sections s ON s.id = a.section_id
            JOIN dbo.lms_enrolments e ON e.course_id = s.course_id AND e.user_id = @user AND e.role = N'student'
            LEFT JOIN dbo.lms_submissions sub WITH (UPDLOCK, HOLDLOCK)
                ON sub.assignment_id = a.id AND sub.user_id = @user
            WHERE a.id = @assignment AND a.is_published = 1
            """, db, tx)) {
            Param(access, "@user", user.Id); Param(access, "@assignment", assignmentId);
            await using var reader = await access.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return SubmissionSaveStatus.NotFound;
            if (!reader.IsDBNull(0) && reader.GetDateTime(0) < DateTime.UtcNow) return SubmissionSaveStatus.Closed;
            if (!reader.IsDBNull(1)) return SubmissionSaveStatus.Graded;
        }
        await using var command = new SqlCommand("""
            IF EXISTS (SELECT 1 FROM dbo.lms_submissions WHERE assignment_id = @assignment AND user_id = @user)
                UPDATE dbo.lms_submissions SET body = @body, submitted_at = SYSUTCDATETIME()
                WHERE assignment_id = @assignment AND user_id = @user;
            ELSE INSERT INTO dbo.lms_submissions (assignment_id, user_id, body)
                VALUES (@assignment, @user, @body);
            """, db, tx);
        Param(command, "@assignment", assignmentId); Param(command, "@user", user.Id);
        Param(command, "@body", request.Body.Trim());
        await command.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return SubmissionSaveStatus.Saved;
    }

    public async Task<IReadOnlyList<SubmissionItem>?> SubmissionsAsync(int assignmentId, LmsUser user, CancellationToken ct) {
        if (assignmentId <= 0 || !Author(user)) return null;
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var access = new SqlCommand("""
            SELECT 1 FROM dbo.lms_assignments a JOIN dbo.lms_sections s ON s.id = a.section_id
            WHERE a.id = @assignment AND (@admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e WHERE e.course_id = s.course_id
                AND e.user_id = @user AND e.role = N'teacher'))
            """, db);
        Param(access, "@assignment", assignmentId); Param(access, "@admin", user.Role == "admin");
        Param(access, "@user", user.Id);
        if (await access.ExecuteScalarAsync(ct) is null) return null;
        await using var command = new SqlCommand("""
            SELECT sub.user_id, u.display_name, sub.body, sub.submitted_at, sub.grade, sub.feedback
            FROM dbo.lms_submissions sub JOIN dbo.lms_users u ON u.id = sub.user_id
            WHERE sub.assignment_id = @assignment ORDER BY sub.submitted_at, sub.user_id
            """, db);
        Param(command, "@assignment", assignmentId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var items = new List<SubmissionItem>();
        while (await reader.ReadAsync(ct)) items.Add(new SubmissionItem(reader.GetInt32(0), reader.GetString(1),
            reader.GetString(2), DateTime.SpecifyKind(reader.GetDateTime(3), DateTimeKind.Utc),
            reader.IsDBNull(4) ? null : reader.GetDecimal(4),
            reader.IsDBNull(5) ? null : reader.GetString(5)));
        return items;
    }

    public async Task<bool> GradeAsync(int assignmentId, int studentId, LmsUser user,
        AssignmentGradeRequest request, CancellationToken ct) {
        if (!Author(user) || assignmentId <= 0 || studentId <= 0) return false;
        if (request.Grade is < 0 or > 100 || (request.Feedback?.Length ?? 0) > 4000)
            throw new ArgumentException("Grade must be 0–100 and feedback at most 4,000 characters.");
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            UPDATE sub SET grade = @grade, feedback = @feedback, graded_at = SYSUTCDATETIME()
            FROM dbo.lms_submissions sub JOIN dbo.lms_assignments a ON a.id = sub.assignment_id
            JOIN dbo.lms_sections s ON s.id = a.section_id
            WHERE sub.assignment_id = @assignment AND sub.user_id = @student AND
                (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher'))
            """, db);
        Param(command, "@assignment", assignmentId); Param(command, "@student", studentId);
        Param(command, "@grade", request.Grade); Param(command, "@feedback", (object?)request.Feedback ?? DBNull.Value);
        Param(command, "@admin", user.Role == "admin"); Param(command, "@user", user.Id);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }
}
