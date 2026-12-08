using Microsoft.Data.SqlClient;

namespace MoodleMigration.Api;

public sealed record GradebookAssignment(int Id, string Title);
public sealed record GradebookCell(int AssignmentId, bool Submitted, decimal? Grade);
public sealed record GradebookStudent(int Id, string Name, IReadOnlyList<GradebookCell> Grades,
    int GradedCount, decimal? GradedAverage);
public sealed record CourseGradebook(IReadOnlyList<GradebookAssignment> Assignments,
    IReadOnlyList<GradebookStudent> Students);

public sealed class GradebookRepository(IConfiguration configuration) {
    public async Task<CourseGradebook?> GetAsync(int courseId, LmsUser user, CancellationToken ct) {
        if (courseId <= 0) return null;
        var settings = new SqlConnectionStringBuilder(configuration.GetConnectionString("Moodle")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Moodle."));
        if (string.IsNullOrWhiteSpace(settings.InitialCatalog)) throw new InvalidOperationException("Specify Database.");
        await using var db = new SqlConnection(settings.ConnectionString);
        await db.OpenAsync(ct);
        await using (var access = new SqlCommand("""
            SELECT 1 FROM dbo.lms_courses c WHERE c.id = @course AND
                (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = c.id AND e.user_id = @user))
            """, db)) {
            access.Parameters.AddWithValue("@course", courseId);
            access.Parameters.AddWithValue("@admin", user.Role == "admin");
            access.Parameters.AddWithValue("@user", user.Id);
            if (await access.ExecuteScalarAsync(ct) is null) return null;
        }
        var assignments = new List<GradebookAssignment>();
        await using (var command = new SqlCommand("""
            SELECT a.id, a.title FROM dbo.lms_assignments a
            JOIN dbo.lms_sections s ON s.id = a.section_id
            WHERE s.course_id = @course AND a.is_published = 1 ORDER BY s.position, a.id
            """, db)) {
            command.Parameters.AddWithValue("@course", courseId);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) assignments.Add(new GradebookAssignment(reader.GetInt32(0), reader.GetString(1)));
        }
        var students = new List<GradebookStudent>();
        await using (var command = new SqlCommand("""
            SELECT u.id, u.display_name FROM dbo.lms_enrolments e
            JOIN dbo.lms_users u ON u.id = e.user_id
            WHERE e.course_id = @course AND e.role = N'student' AND (@author = 1 OR u.id = @user)
            ORDER BY u.display_name, u.id
            """, db)) {
            command.Parameters.AddWithValue("@course", courseId);
            command.Parameters.AddWithValue("@author", user.Role == "admin" || user.Role == "teacher" &&
                await IsEnrolledTeacherAsync(db, courseId, user.Id, ct));
            command.Parameters.AddWithValue("@user", user.Id);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) students.Add(new GradebookStudent(reader.GetInt32(0), reader.GetString(1), [], 0, null));
        }
        var populated = new List<GradebookStudent>();
        foreach (var student in students) {
            var grades = new Dictionary<int, GradebookCell>();
            await using var command = new SqlCommand("""
                SELECT sub.assignment_id, sub.grade FROM dbo.lms_submissions sub
                JOIN dbo.lms_assignments a ON a.id = sub.assignment_id
                JOIN dbo.lms_sections s ON s.id = a.section_id
                WHERE s.course_id = @course AND sub.user_id = @user AND a.is_published = 1
                """, db);
            command.Parameters.AddWithValue("@course", courseId);
            command.Parameters.AddWithValue("@user", student.Id);
            await using (var reader = await command.ExecuteReaderAsync(ct)) {
                while (await reader.ReadAsync(ct)) grades[reader.GetInt32(0)] =
                    new GradebookCell(reader.GetInt32(0), true, reader.IsDBNull(1) ? null : reader.GetDecimal(1));
            }
            var cells = assignments.Select(item => grades.GetValueOrDefault(item.Id) ??
                new GradebookCell(item.Id, false, null)).ToList();
            var scored = cells.Where(cell => cell.Grade.HasValue).Select(cell => cell.Grade!.Value).ToList();
            populated.Add(student with { Grades = cells, GradedCount = scored.Count,
                GradedAverage = scored.Count == 0 ? null : Math.Round(scored.Average(), 2) });
        }
        return new CourseGradebook(assignments, populated);
    }

    private static async Task<bool> IsEnrolledTeacherAsync(SqlConnection db, int courseId, int userId, CancellationToken ct) {
        await using var command = new SqlCommand("""
            SELECT 1 FROM dbo.lms_enrolments WHERE course_id = @course AND user_id = @user AND role = N'teacher'
            """, db);
        command.Parameters.AddWithValue("@course", courseId);
        command.Parameters.AddWithValue("@user", userId);
        return await command.ExecuteScalarAsync(ct) is not null;
    }
}
