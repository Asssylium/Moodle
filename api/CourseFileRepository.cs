using Microsoft.Data.SqlClient;

namespace MoodleMigration.Api;

public sealed record CourseFileSummary(int Id, string FileName, int SizeBytes, bool IsPublished, DateTime UploadedAt);
public sealed record CourseFileDownload(string FileName, byte[] Content);
public sealed record FilePublicationRequest(bool IsPublished);

public sealed class CourseFileRepository(IConfiguration configuration) {
    public const int MaximumBytes = 10 * 1024 * 1024;
    private SqlConnection Connect() {
        var settings = new SqlConnectionStringBuilder(configuration.GetConnectionString("Moodle")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Moodle."));
        if (string.IsNullOrWhiteSpace(settings.InitialCatalog)) throw new InvalidOperationException("Specify Database.");
        return new SqlConnection(settings.ConnectionString);
    }
    private static void Param(SqlCommand command, string name, object value) => command.Parameters.AddWithValue(name, value);
    private static bool Author(LmsUser user) => user.Role is "admin" or "teacher";

    public async Task<IReadOnlyList<CourseFileSummary>?> ListAsync(int courseId, LmsUser user, CancellationToken ct) {
        if (courseId <= 0) return null;
        await using var db = Connect(); await db.OpenAsync(ct);
        await using (var access = new SqlCommand("""
            SELECT 1 FROM dbo.lms_courses c WHERE c.id = @course AND
                (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = c.id AND e.user_id = @user))
            """, db)) {
            Param(access, "@course", courseId); Param(access, "@admin", user.Role == "admin");
            Param(access, "@user", user.Id);
            if (await access.ExecuteScalarAsync(ct) is null) return null;
        }
        await using var command = new SqlCommand("""
            SELECT f.id, f.file_name, f.size_bytes, f.is_published, f.uploaded_at
            FROM dbo.lms_course_files f WHERE f.course_id = @course AND
                (f.is_published = 1 OR @admin = 1 OR (@teacher = 1 AND EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = f.course_id AND e.user_id = @user AND e.role = N'teacher')))
            ORDER BY f.uploaded_at DESC, f.id DESC
            """, db);
        Param(command, "@course", courseId); Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id); Param(command, "@teacher", user.Role == "teacher");
        await using var reader = await command.ExecuteReaderAsync(ct);
        var files = new List<CourseFileSummary>();
        while (await reader.ReadAsync(ct)) files.Add(new CourseFileSummary(reader.GetInt32(0), reader.GetString(1),
            reader.GetInt32(2), reader.GetBoolean(3), DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc)));
        return files;
    }

    public async Task<CourseFileDownload?> DownloadAsync(int fileId, LmsUser user, CancellationToken ct) {
        if (fileId <= 0) return null;
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            SELECT f.file_name, f.content FROM dbo.lms_course_files f
            WHERE f.id = @file AND (@admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e WHERE e.course_id = f.course_id AND e.user_id = @user
                AND (f.is_published = 1 OR (@teacher = 1 AND e.role = N'teacher'))))
            """, db);
        Param(command, "@file", fileId); Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id); Param(command, "@teacher", user.Role == "teacher");
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? new CourseFileDownload(reader.GetString(0), reader.GetFieldValue<byte[]>(1)) : null;
    }

    public async Task<int?> UploadAsync(int courseId, LmsUser user, IFormFile file,
        bool published, CancellationToken ct) {
        if (!Author(user) || courseId <= 0) return null;
        if (file.Length is < 1 or > MaximumBytes) throw new ArgumentException("File must be between 1 byte and 10 MB.");
        var name = file.FileName.Replace('\\', '/').Split('/').Last().Trim();
        if (name.Length is < 1 or > 255 || name.Any(char.IsControl))
            throw new ArgumentException("File name must be 1–255 printable characters.");
        await using var stream = new MemoryStream();
        await file.CopyToAsync(stream, ct);
        if (stream.Length is < 1 or > MaximumBytes) throw new ArgumentException("File must be between 1 byte and 10 MB.");
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            INSERT INTO dbo.lms_course_files (course_id, uploaded_by, file_name, content, size_bytes, is_published)
            OUTPUT INSERTED.id
            SELECT c.id, @user, @name, @content, @size, @published FROM dbo.lms_courses c
            WHERE c.id = @course AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                WHERE e.course_id = c.id AND e.user_id = @user AND e.role = N'teacher'))
            """, db);
        Param(command, "@course", courseId); Param(command, "@user", user.Id);
        Param(command, "@admin", user.Role == "admin"); Param(command, "@name", name);
        Param(command, "@content", stream.ToArray()); Param(command, "@size", (int)stream.Length);
        Param(command, "@published", published);
        return await command.ExecuteScalarAsync(ct) is int id ? id : null;
    }

    public async Task<bool> SetPublishedAsync(int fileId, LmsUser user, bool published, CancellationToken ct) {
        if (!Author(user) || fileId <= 0) return false;
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            UPDATE f SET is_published = @published FROM dbo.lms_course_files f
            WHERE f.id = @file AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                WHERE e.course_id = f.course_id AND e.user_id = @user AND e.role = N'teacher'))
            """, db);
        Param(command, "@file", fileId); Param(command, "@user", user.Id);
        Param(command, "@admin", user.Role == "admin"); Param(command, "@published", published);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }
}
