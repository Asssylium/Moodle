using Microsoft.Data.SqlClient;

namespace MoodleMigration.Api;

public sealed record CoursePage(int Id, int SectionId, string Title, string Body, bool IsPublished);
public sealed record CourseSection(int Id, string Title, IReadOnlyList<CoursePage> Pages);
public sealed record LegacyCourseContent(int CourseId, bool CanAuthor, IReadOnlyList<CourseSection> Sections);
public sealed record LegacySectionRequest(string Title);
public sealed record PageRequest(string Title, string Body, bool IsPublished);

public sealed class CourseContentRepository(IConfiguration configuration) {
    private SqlConnection Connect() {
        var settings = new SqlConnectionStringBuilder(configuration.GetConnectionString("Moodle")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Moodle."));
        if (string.IsNullOrWhiteSpace(settings.InitialCatalog))
            throw new InvalidOperationException("SQL Server connection must specify Database.");
        return new SqlConnection(settings.ConnectionString);
    }

    private static void Param(SqlCommand command, string key, object value) => command.Parameters.AddWithValue(key, value);
    private static bool CanAuthor(LmsUser user) => user.Role is "admin" or "teacher";

    public async Task<LegacyCourseContent?> GetAsync(int courseId, LmsUser user, CancellationToken ct) {
        if (courseId <= 0) return null;
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var access = new SqlCommand("""
            SELECT CASE WHEN @admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e WHERE e.course_id = c.id AND e.user_id = @user
            ) THEN 1 ELSE 0 END,
            CASE WHEN @admin = 1 OR (@teacher = 1 AND EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e WHERE e.course_id = c.id AND e.user_id = @user AND e.role = N'teacher'
            )) THEN 1 ELSE 0 END
            FROM dbo.lms_courses c WHERE c.id = @course
            """, db);
        Param(access, "@admin", user.Role == "admin");
        Param(access, "@teacher", user.Role == "teacher");
        Param(access, "@user", user.Id);
        Param(access, "@course", courseId);
        bool author;
        await using (var reader = await access.ExecuteReaderAsync(ct)) {
            if (!await reader.ReadAsync(ct) || reader.GetInt32(0) == 0) return null;
            author = reader.GetInt32(1) == 1;
        }
        var sectionRows = new List<(int Id, string Title)>();
        await using (var sections = new SqlCommand(
            "SELECT id, title FROM dbo.lms_sections WHERE course_id = @course ORDER BY position, id", db)) {
            Param(sections, "@course", courseId);
            await using var reader = await sections.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) sectionRows.Add((reader.GetInt32(0), reader.GetString(1)));
        }
        var pagesBySection = sectionRows.ToDictionary(row => row.Id, _ => new List<CoursePage>());
        await using (var pages = new SqlCommand("""
            SELECT p.id, p.section_id, p.title, p.body, p.is_published
            FROM dbo.lms_pages p JOIN dbo.lms_sections s ON s.id = p.section_id
            WHERE s.course_id = @course AND (@author = 1 OR p.is_published = 1)
            ORDER BY p.position, p.id
            """, db)) {
            Param(pages, "@course", courseId);
            Param(pages, "@author", author);
            await using var reader = await pages.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) {
                var page = new CoursePage(reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2),
                    reader.GetString(3), reader.GetBoolean(4));
                pagesBySection[page.SectionId].Add(page);
            }
        }
        return new LegacyCourseContent(courseId, author, sectionRows.Select(row =>
            new CourseSection(row.Id, row.Title, pagesBySection[row.Id])).ToList());
    }

    private static string Title(string? title) {
        var value = title?.Trim() ?? "";
        if (value.Length is < 1 or > 255) throw new ArgumentException("Title must be between 1 and 255 characters.");
        return value;
    }

    public async Task<int?> CreateSectionAsync(int courseId, LmsUser user, LegacySectionRequest request, CancellationToken ct) {
        var title = Title(request.Title);
        if (!CanAuthor(user) || courseId <= 0) return null;
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            INSERT INTO dbo.lms_sections (course_id, title, position)
            OUTPUT INSERTED.id
            SELECT c.id, @title, COALESCE((SELECT MAX(position) + 1 FROM dbo.lms_sections WHERE course_id = c.id), 0)
            FROM dbo.lms_courses c
            WHERE c.id = @course AND (@admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e WHERE e.course_id = c.id AND e.user_id = @user AND e.role = N'teacher'
            ))
            """, db);
        Param(command, "@course", courseId);
        Param(command, "@title", title);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        return await command.ExecuteScalarAsync(ct) is int id ? id : null;
    }

    public async Task<int?> CreatePageAsync(int sectionId, LmsUser user, PageRequest request, CancellationToken ct) {
        var title = Title(request.Title);
        if (!CanAuthor(user) || sectionId <= 0) return null;
        if (request.Body is null || request.Body.Length > 100_000)
            throw new ArgumentException("Page body is required and must be at most 100,000 characters.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            INSERT INTO dbo.lms_pages (section_id, title, body, is_published, position)
            OUTPUT INSERTED.id
            SELECT s.id, @title, @body, @published,
                COALESCE((SELECT MAX(position) + 1 FROM dbo.lms_pages WHERE section_id = s.id), 0)
            FROM dbo.lms_sections s
            WHERE s.id = @section AND (@admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher'
            ))
            """, db);
        Param(command, "@section", sectionId);
        Param(command, "@title", title);
        Param(command, "@body", request.Body);
        Param(command, "@published", request.IsPublished);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        return await command.ExecuteScalarAsync(ct) is int id ? id : null;
    }

    public async Task<bool> UpdatePageAsync(int pageId, LmsUser user, PageRequest request, CancellationToken ct) {
        var title = Title(request.Title);
        if (!CanAuthor(user) || pageId <= 0) return false;
        if (request.Body is null || request.Body.Length > 100_000)
            throw new ArgumentException("Page body is required and must be at most 100,000 characters.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            UPDATE p SET title = @title, body = @body, is_published = @published, updated_at = SYSUTCDATETIME()
            FROM dbo.lms_pages p JOIN dbo.lms_sections s ON s.id = p.section_id
            WHERE p.id = @page AND (@admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher'
            ))
            """, db);
        Param(command, "@page", pageId);
        Param(command, "@title", title);
        Param(command, "@body", request.Body);
        Param(command, "@published", request.IsPublished);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }
}
