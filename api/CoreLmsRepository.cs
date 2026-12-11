using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;

namespace MoodleMigration.Api;

public sealed record LmsUser(int Id, string Email, string DisplayName, string Role, bool IsActive = true);
public sealed record LmsCourse(int Id, string Title, string Summary, string? EnrolmentRole);
public sealed record LmsActivity(int Id, string Type, string Title, string Content, string? Url, string? SourcePlugin);
public sealed record LmsSection(int Id, int SectionNumber, string Name, string Summary, IReadOnlyList<LmsActivity> Activities);
public sealed record CourseContent(int CourseId, string Title, IReadOnlyList<LmsSection> Sections);
public sealed record RegisterUser(string Email, string DisplayName, string Password, string Role);
public sealed record ResetPasswordRequest(string Password);
public sealed record LoginRequest(string Email, string Password);
public sealed record CourseRequest(string Title, string Summary);
public sealed record EnrolmentRequest(int UserId, string Role);
public sealed record SectionRequest(int SectionNumber, string Name, string Summary);
public sealed record ActivityRequest(string Type, string Title, string Content, string? Url);
public sealed record LoginResult(string Token, LmsUser User);
public sealed record UserUpdateRequest(string DisplayName, string Role, bool IsActive);
public sealed record ProfileUpdateRequest(string DisplayName);
public sealed record PasswordChangeRequest(string CurrentPassword, string NewPassword);
public sealed record PasswordResetRequest(string NewPassword);
public enum UserUpdateStatus { Saved, NotFound, LastAdministrator }

public sealed class CoreLmsRepository(IConfiguration configuration) {
    private readonly PasswordHasher<LmsUser> hasher = new();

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

    private static LmsUser ReadUser(SqlDataReader reader) => new(
        reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetBoolean(4));

    private static void ValidateUser(RegisterUser request) {
        if (string.IsNullOrWhiteSpace(request.Email) || request.Email.Length > 320 ||
            !request.Email.Contains('@') || string.IsNullOrWhiteSpace(request.DisplayName) ||
            request.DisplayName.Length > 200 || request.Password is null || request.Password.Length < 12 ||
            request.Password.Length > 1024 || request.Role is not ("admin" or "teacher" or "student"))
            throw new ArgumentException("Use a valid email, display name, role, and password of at least 12 characters.");
    }

    public async Task<LmsUser?> BootstrapAsync(RegisterUser request, CancellationToken ct) {
        ValidateUser(request);
        if (request.Role != "admin") throw new ArgumentException("First account must be an administrator.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync(ct);
        await using (var count = new SqlCommand("SELECT COUNT(*) FROM dbo.lms_users WITH (TABLOCKX, HOLDLOCK)", db, tx)) {
            if ((int)(await count.ExecuteScalarAsync(ct) ?? 0) != 0) return null;
        }
        var user = await InsertUserAsync(db, tx, request, ct);
        await tx.CommitAsync(ct);
        return user;
    }

    private async Task<LmsUser> InsertUserAsync(SqlConnection db, SqlTransaction tx, RegisterUser request, CancellationToken ct) {
        var email = request.Email.Trim().ToLowerInvariant();
        var name = request.DisplayName.Trim();
        await using var command = new SqlCommand("""
            INSERT INTO dbo.lms_users (email, display_name, password_hash, role)
            OUTPUT INSERTED.id VALUES (@email, @name, @hash, @role)
            """, db, tx);
        Param(command, "@email", email);
        Param(command, "@name", name);
        Param(command, "@hash", hasher.HashPassword(new LmsUser(0, email, name, request.Role), request.Password));
        Param(command, "@role", request.Role);
        var id = (int)(await command.ExecuteScalarAsync(ct) ?? throw new InvalidOperationException("User insert failed."));
        return new LmsUser(id, email, name, request.Role);
    }

    public async Task<LmsUser> CreateUserAsync(RegisterUser request, CancellationToken ct) {
        ValidateUser(request);
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync(ct);
        var user = await InsertUserAsync(db, tx, request, ct);
        await tx.CommitAsync(ct);
        return user;
    }

    public async Task<LoginResult?> LoginAsync(LoginRequest request, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand(
            """
            SELECT id, email, display_name, role, is_active, password_hash, must_change_password, is_suspended
            FROM dbo.lms_users
            WHERE email = @email AND is_active = 1 AND is_suspended = 0
            """, db);
        Param(command, "@email", request.Email.Trim().ToLowerInvariant());
        LmsUser user;
        string hash;
        await using (var reader = await command.ExecuteReaderAsync(ct)) {
            if (!await reader.ReadAsync(ct)) return null;
            user = ReadUser(reader);
            hash = reader.GetString(5);
            if (reader.GetBoolean(6)) return null;
        }
        if (hasher.VerifyHashedPassword(user, hash, request.Password) == PasswordVerificationResult.Failed)
            return null;
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await using var session = new SqlCommand(
            "INSERT INTO dbo.lms_sessions (token_hash, user_id, expires_at) VALUES (@hash, @user, @expiry)", db);
        Param(session, "@hash", SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        Param(session, "@user", user.Id);
        Param(session, "@expiry", DateTime.UtcNow.AddHours(12));
        await session.ExecuteNonQueryAsync(ct);
        return new LoginResult(token, user);
    }

    public async Task<bool> ResetPasswordAsync(int userId, string password, CancellationToken ct) {
        if (userId <= 0 || string.IsNullOrEmpty(password) || password.Length < 12 || password.Length > 1024)
            throw new ArgumentException("Password must be between 12 and 1024 characters.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var read = new SqlCommand(
            "SELECT id, email, display_name, role, is_active FROM dbo.lms_users WHERE id = @id", db);
        Param(read, "@id", userId);
        LmsUser user;
        await using (var reader = await read.ExecuteReaderAsync(ct)) {
            if (!await reader.ReadAsync(ct)) return false;
            user = ReadUser(reader);
        }
        await using var update = new SqlCommand("""
            UPDATE dbo.lms_users SET password_hash = @hash, must_change_password = 0 WHERE id = @id
            """, db);
        Param(update, "@hash", hasher.HashPassword(user, password));
        Param(update, "@id", userId);
        return await update.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<LmsUser?> AuthenticateAsync(string? header, CancellationToken ct) {
        if (header is null || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        var token = header[7..];
        if (token.Length is < 32 or > 100) return null;
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            SELECT u.id, u.email, u.display_name, u.role, u.is_active
            FROM dbo.lms_sessions s JOIN dbo.lms_users u ON u.id = s.user_id
            WHERE s.token_hash = @hash AND s.expires_at > SYSUTCDATETIME()
                AND u.is_active = 1 AND u.is_suspended = 0
            """, db);
        Param(command, "@hash", SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadUser(reader) : null;
    }

    public async Task LogoutAsync(string header, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("DELETE FROM dbo.lms_sessions WHERE token_hash = @hash", db);
        Param(command, "@hash", SHA256.HashData(Encoding.UTF8.GetBytes(header[7..])));
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<LmsUser>> UsersAsync(CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("SELECT id, email, display_name, role, is_active FROM dbo.lms_users ORDER BY id", db);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var users = new List<LmsUser>();
        while (await reader.ReadAsync(ct)) users.Add(ReadUser(reader));
        return users;
    }

    private static string ValidName(string? name) {
        var value = name?.Trim() ?? "";
        if (value.Length is < 1 or > 200)
            throw new ArgumentException("Display name must be between 1 and 200 characters.");
        return value;
    }

    private static void ValidPassword(string? password) {
        if (password is null || password.Length is < 12 or > 1024)
            throw new ArgumentException("Password must be between 12 and 1024 characters.");
    }

    public async Task<UserUpdateStatus> UpdateUserAsync(int actorId, int userId,
        UserUpdateRequest request, CancellationToken ct) {
        var name = ValidName(request.DisplayName);
        if (request.Role is not ("admin" or "teacher" or "student"))
            throw new ArgumentException("Role must be admin, teacher, or student.");
        if (userId <= 0) return UserUpdateStatus.NotFound;
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        string oldRole; bool oldActive;
        await using (var read = new SqlCommand("""
            SELECT role, is_active FROM dbo.lms_users WITH (UPDLOCK, HOLDLOCK) WHERE id = @user
            """, db, tx)) {
            Param(read, "@user", userId);
            await using var reader = await read.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return UserUpdateStatus.NotFound;
            oldRole = reader.GetString(0); oldActive = reader.GetBoolean(1);
        }
        if (userId == actorId && (request.Role != "admin" || !request.IsActive))
            return UserUpdateStatus.LastAdministrator;
        if (oldRole == "admin" && oldActive && (request.Role != "admin" || !request.IsActive)) {
            await using var count = new SqlCommand("""
                SELECT COUNT(*) FROM dbo.lms_users WITH (UPDLOCK, HOLDLOCK)
                WHERE role = N'admin' AND is_active = 1
                """, db, tx);
            if ((int)(await count.ExecuteScalarAsync(ct) ?? 0) <= 1)
                return UserUpdateStatus.LastAdministrator;
        }
        await using (var update = new SqlCommand("""
            UPDATE dbo.lms_users SET display_name = @name, role = @role, is_active = @active WHERE id = @user
            """, db, tx)) {
            Param(update, "@name", name); Param(update, "@role", request.Role);
            Param(update, "@active", request.IsActive); Param(update, "@user", userId);
            await update.ExecuteNonQueryAsync(ct);
        }
        if (oldRole != request.Role && request.Role is "teacher" or "student") {
            await using var enrolments = new SqlCommand("""
                UPDATE dbo.lms_enrolments SET role = @role WHERE user_id = @user
                """, db, tx);
            Param(enrolments, "@role", request.Role); Param(enrolments, "@user", userId);
            await enrolments.ExecuteNonQueryAsync(ct);
        }
        if (oldRole != request.Role || oldActive != request.IsActive) {
            await using var revoke = new SqlCommand("DELETE FROM dbo.lms_sessions WHERE user_id = @user", db, tx);
            Param(revoke, "@user", userId);
            await revoke.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return UserUpdateStatus.Saved;
    }

    public async Task<bool> UpdateProfileAsync(int userId, ProfileUpdateRequest request, CancellationToken ct) {
        var name = ValidName(request.DisplayName);
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            UPDATE dbo.lms_users SET display_name = @name WHERE id = @user AND is_active = 1
            """, db);
        Param(command, "@name", name); Param(command, "@user", userId);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<bool> ChangePasswordAsync(LmsUser user, PasswordChangeRequest request, CancellationToken ct) {
        ValidPassword(request.NewPassword);
        if (string.IsNullOrEmpty(request.CurrentPassword)) return false;
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync(ct);
        string stored;
        await using (var read = new SqlCommand("""
            SELECT password_hash FROM dbo.lms_users WITH (UPDLOCK, ROWLOCK) WHERE id = @user AND is_active = 1
            """, db, tx)) {
            Param(read, "@user", user.Id);
            stored = (string?)await read.ExecuteScalarAsync(ct) ?? "";
        }
        if (stored.Length == 0 || hasher.VerifyHashedPassword(user, stored, request.CurrentPassword)
            == PasswordVerificationResult.Failed) return false;
        await SetPasswordAsync(db, tx, user.Id, request.NewPassword, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<bool> ResetPasswordAsync(int userId, PasswordResetRequest request, CancellationToken ct) {
        ValidPassword(request.NewPassword);
        if (userId <= 0) return false;
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync(ct);
        await using (var exists = new SqlCommand("SELECT 1 FROM dbo.lms_users WHERE id = @user", db, tx)) {
            Param(exists, "@user", userId);
            if (await exists.ExecuteScalarAsync(ct) is null) return false;
        }
        await SetPasswordAsync(db, tx, userId, request.NewPassword, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private async Task SetPasswordAsync(SqlConnection db, SqlTransaction tx, int userId,
        string password, CancellationToken ct) {
        await using (var update = new SqlCommand("UPDATE dbo.lms_users SET password_hash = @hash WHERE id = @user", db, tx)) {
            Param(update, "@hash", hasher.HashPassword(new LmsUser(userId, "", "", "student"), password));
            Param(update, "@user", userId);
            await update.ExecuteNonQueryAsync(ct);
        }
        await using var revoke = new SqlCommand("DELETE FROM dbo.lms_sessions WHERE user_id = @user", db, tx);
        Param(revoke, "@user", userId);
        await revoke.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<LmsCourse>> CoursesAsync(LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        var sql = user.Role == "admin" ? """
            SELECT c.id, c.title, c.summary, CAST(NULL AS NVARCHAR(20)) AS enrolment_role
            FROM dbo.lms_courses c ORDER BY c.id
            """ : """
            SELECT c.id, c.title, c.summary, e.role
            FROM dbo.lms_courses c JOIN dbo.lms_enrolments e ON e.course_id = c.id
            WHERE e.user_id = @user AND (c.visible = 1 OR e.role = N'teacher') ORDER BY c.id
            """;
        await using var command = new SqlCommand(sql, db);
        if (user.Role != "admin") Param(command, "@user", user.Id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var courses = new List<LmsCourse>();
        while (await reader.ReadAsync(ct)) courses.Add(new LmsCourse(reader.GetInt32(0), reader.GetString(1),
            reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3)));
        return courses;
    }

    public async Task<int> CreateCourseAsync(CourseRequest request, CancellationToken ct) {
        var title = request.Title?.Trim() ?? "";
        if (title.Length is < 1 or > 255 || (request.Summary?.Length ?? 0) > 2000)
            throw new ArgumentException("Course title is required (maximum 255 characters); summary maximum is 2000.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            INSERT INTO dbo.lms_courses (title, summary) OUTPUT INSERTED.id VALUES (@title, @summary)
            """, db);
        Param(command, "@title", title);
        Param(command, "@summary", request.Summary?.Trim() ?? "");
        return (int)(await command.ExecuteScalarAsync(ct) ?? throw new InvalidOperationException("Course insert failed."));
    }

    public async Task<CourseContent?> CourseContentAsync(int courseId, LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var course = new SqlCommand("""
            SELECT c.title FROM dbo.lms_courses c
            WHERE c.id = @course AND (@role = N'admin' OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e WHERE e.course_id = c.id AND e.user_id = @user
                    AND (c.visible = 1 OR e.role = N'teacher')))
            """, db);
        Param(course, "@course", courseId);
        Param(course, "@role", user.Role);
        Param(course, "@user", user.Id);
        var title = await course.ExecuteScalarAsync(ct) as string;
        if (title is null) return null;
        var canManage = user.Role == "admin";
        if (!canManage) {
            await using var manage = new SqlCommand("""
                SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.lms_enrolments
                    WHERE course_id = @course AND user_id = @user AND role = N'teacher') THEN 1 ELSE 0 END
                """, db);
            Param(manage, "@course", courseId);
            Param(manage, "@user", user.Id);
            canManage = Convert.ToInt32(await manage.ExecuteScalarAsync(ct)) == 1;
        }

        var availabilityContext = canManage
            ? new MoodleAvailabilityContext([], [])
            : await MoodleAvailability.LoadContextAsync(db, courseId, user.Id, ct);
        await using var command = new SqlCommand("""
            SELECT s.id, s.section_number, s.name, s.summary,
                   a.id, a.type, a.title, a.content, a.url, a.source_plugin,
                   s.availability_json, a.availability_json
            FROM dbo.lms_sections s
            LEFT JOIN dbo.lms_activities a ON a.section_id = s.id AND (@manage = 1 OR a.visible = 1)
                AND (@manage = 1 OR a.group_members_only = 0 OR EXISTS (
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
            WHERE s.course_id = @course AND (@manage = 1 OR s.visible = 1)
            ORDER BY s.section_number, a.id
            """, db);
        Param(command, "@course", courseId);
        Param(command, "@manage", canManage);
        Param(command, "@user", user.Id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var sections = new List<LmsSection>();
        var activities = new List<LmsActivity>();
        var sectionId = -1;
        var sectionNumber = 0;
        var sectionName = "";
        var sectionSummary = "";
        var sectionAvailable = false;

        void AddSection() => sections.Add(new LmsSection(sectionId, sectionNumber, sectionName, sectionSummary, activities));

        while (await reader.ReadAsync(ct)) {
            var nextSectionId = reader.GetInt32(0);
            if (nextSectionId != sectionId) {
                if (sectionId >= 0 && sectionAvailable) AddSection();
                sectionId = nextSectionId;
                sectionNumber = reader.GetInt32(1);
                sectionName = reader.GetString(2);
                sectionSummary = reader.GetString(3);
                activities = [];
                sectionAvailable = canManage ||
                    MoodleAvailability.IsAvailable(reader.IsDBNull(10) ? null : reader.GetString(10),
                        availabilityContext);
            }
            if (sectionAvailable && !reader.IsDBNull(4) &&
                (canManage || MoodleAvailability.IsAvailable(reader.IsDBNull(11) ? null : reader.GetString(11),
                    availabilityContext))) {
                activities.Add(new LmsActivity(reader.GetInt32(4), reader.GetString(5), reader.GetString(6),
                    reader.GetString(7), reader.IsDBNull(8) ? null : reader.GetString(8),
                    reader.IsDBNull(9) ? null : reader.GetString(9)));
            }
        }
        if (sectionId >= 0 && sectionAvailable) AddSection();
        return new CourseContent(courseId, title, sections);
    }

    public async Task<int?> CreateSectionAsync(int courseId, SectionRequest request, LmsUser user, CancellationToken ct) {
        var name = request.Name?.Trim() ?? "";
        var summary = request.Summary?.Trim() ?? "";
        if (courseId <= 0 || request.SectionNumber is < 0 or > 999 ||
            name.Length is < 1 or > 255 || summary.Length > 2000)
            throw new ArgumentException("Use a valid course, section number (0-999), name, and summary (maximum 2000 characters).");

        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            INSERT INTO dbo.lms_sections (course_id, section_number, name, summary)
            OUTPUT INSERTED.id
            SELECT c.id, @number, @name, @summary
            FROM dbo.lms_courses c
            WHERE c.id = @course AND (@admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e
                WHERE e.course_id = c.id AND e.user_id = @user AND e.role = N'teacher'))
            """, db);
        Param(command, "@course", courseId);
        Param(command, "@number", request.SectionNumber);
        Param(command, "@name", name);
        Param(command, "@summary", summary);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        var result = await command.ExecuteScalarAsync(ct);
        return result is null or DBNull ? null : (int)result;
    }

    public async Task<bool> UpdateSectionAsync(int sectionId, SectionRequest request, LmsUser user, CancellationToken ct) {
        var name = request.Name?.Trim() ?? "";
        var summary = request.Summary?.Trim() ?? "";
        if (sectionId <= 0 || request.SectionNumber is < 0 or > 999 ||
            name.Length is < 1 or > 255 || summary.Length > 2000)
            throw new ArgumentException("Use a valid section number (0-999), name, and summary (maximum 2000 characters).");

        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            UPDATE s SET section_number = @number, name = @name, summary = @summary
            OUTPUT INSERTED.id
            FROM dbo.lms_sections s
            WHERE s.id = @section AND (@admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e
                WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher'))
            """, db);
        Param(command, "@section", sectionId);
        Param(command, "@number", request.SectionNumber);
        Param(command, "@name", name);
        Param(command, "@summary", summary);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        var result = await command.ExecuteScalarAsync(ct);
        return result is not null and not DBNull;
    }

    public async Task<bool> DeleteSectionAsync(int sectionId, LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            DELETE s
            OUTPUT DELETED.id
            FROM dbo.lms_sections s
            WHERE s.id = @section AND (@admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e
                WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher'))
            """, db);
        Param(command, "@section", sectionId);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        return await command.ExecuteScalarAsync(ct) is not null;
    }

    public async Task<int?> CreateActivityAsync(int sectionId, ActivityRequest request, LmsUser user, CancellationToken ct) {
        ValidateActivity(sectionId, request, out var type, out var title, out var content, out var url);
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            INSERT INTO dbo.lms_activities (section_id, type, title, content, url)
            OUTPUT INSERTED.id
            SELECT s.id, @type, @title, @content, @url
            FROM dbo.lms_sections s
            WHERE s.id = @section AND (@admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e
                WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher'))
            """, db);
        Param(command, "@section", sectionId);
        Param(command, "@type", type);
        Param(command, "@title", title);
        Param(command, "@content", content);
        command.Parameters.Add("@url", SqlDbType.NVarChar, 2048).Value = (object?)url ?? DBNull.Value;
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        var result = await command.ExecuteScalarAsync(ct);
        return result is null or DBNull ? null : (int)result;
    }

    public async Task<bool> UpdateActivityAsync(int activityId, ActivityRequest request, LmsUser user, CancellationToken ct) {
        ValidateActivity(activityId, request, out var type, out var title, out var content, out var url);
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            UPDATE a SET type = @type, title = @title, content = @content, url = @url, source_plugin = NULL
            OUTPUT INSERTED.id
            FROM dbo.lms_activities a
            JOIN dbo.lms_sections s ON s.id = a.section_id
            WHERE a.id = @activity AND (@admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e
                WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher'))
                AND (@type = N'quiz' OR (
                    NOT EXISTS (SELECT 1 FROM dbo.lms_quiz_questions q WHERE q.activity_id = a.id) AND
                    NOT EXISTS (SELECT 1 FROM dbo.lms_quiz_attempts t WHERE t.activity_id = a.id)))
                AND (@type = N'forum' OR NOT EXISTS (
                    SELECT 1 FROM dbo.lms_forum_discussions d WHERE d.activity_id = a.id))
                AND (@type = N'choice' OR (
                    NOT EXISTS (SELECT 1 FROM dbo.lms_choice_options o WHERE o.activity_id = a.id) AND
                    NOT EXISTS (SELECT 1 FROM dbo.lms_choice_responses r WHERE r.activity_id = a.id)))
                AND (@type = N'glossary' OR NOT EXISTS (
                    SELECT 1 FROM dbo.lms_glossary_entries g WHERE g.activity_id = a.id))
            """, db);
        Param(command, "@activity", activityId);
        Param(command, "@type", type);
        Param(command, "@title", title);
        Param(command, "@content", content);
        command.Parameters.Add("@url", SqlDbType.NVarChar, 2048).Value = (object?)url ?? DBNull.Value;
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        return await command.ExecuteScalarAsync(ct) is not null;
    }

    public async Task<bool> DeleteActivityAsync(int activityId, LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            DELETE a
            OUTPUT DELETED.id
            FROM dbo.lms_activities a
            JOIN dbo.lms_sections s ON s.id = a.section_id
            WHERE a.id = @activity AND (@admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e
                WHERE e.course_id = s.course_id AND e.user_id = @user AND e.role = N'teacher'))
            """, db);
        Param(command, "@activity", activityId);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        return await command.ExecuteScalarAsync(ct) is not null;
    }

    private static void ValidateActivity(int sectionId, ActivityRequest request,
        out string type, out string title, out string content, out string? url) {
        title = request.Title?.Trim() ?? "";
        content = request.Content ?? "";
        type = request.Type?.Trim().ToLowerInvariant() ?? "";
        url = request.Url?.Trim();
        if (sectionId <= 0 || title.Length is < 1 or > 255 || content.Length > 100_000 ||
            type is not ("page" or "url" or "assignment" or "quiz" or "forum" or "choice" or "glossary"))
            throw new ArgumentException("Use a valid activity type (page, url, assignment, quiz, forum, choice, or glossary), title, and content (maximum 100000 characters).");
        if (type == "url" && (!Uri.TryCreate(url, UriKind.Absolute, out var parsedUrl) ||
            parsedUrl.Scheme is not ("http" or "https") || url!.Length > 2048))
            throw new ArgumentException("URL activities require an absolute HTTP or HTTPS address (maximum 2048 characters).");
        if (type != "url") url = null;
    }

    public async Task<bool> EnrolAsync(int courseId, EnrolmentRequest request, CancellationToken ct) {
        if (courseId <= 0 || request.UserId <= 0 || request.Role is not ("teacher" or "student"))
            throw new ArgumentException("Valid course, user and enrolment role are required.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var transaction = (SqlTransaction)await db.BeginTransactionAsync(ct);
        await using (var target = new SqlCommand("SELECT role FROM dbo.lms_users WHERE id = @user", db, transaction)) {
            Param(target, "@user", request.UserId);
            var siteRole = (string?)await target.ExecuteScalarAsync(ct);
            if (siteRole is null) return false;
            if (siteRole != request.Role)
                throw new ArgumentException("Course role must match the user's site role.");
        }
        await using var command = new SqlCommand("""
            IF EXISTS (SELECT 1 FROM dbo.lms_courses WHERE id = @course)
               AND EXISTS (SELECT 1 FROM dbo.lms_users WHERE id = @user)
            BEGIN
                IF EXISTS (SELECT 1 FROM dbo.lms_enrolments WITH (UPDLOCK, HOLDLOCK)
                           WHERE course_id = @course AND user_id = @user)
                    UPDATE dbo.lms_enrolments SET role = @role WHERE course_id = @course AND user_id = @user;
                ELSE INSERT INTO dbo.lms_enrolments (course_id, user_id, role)
                    VALUES (@course, @user, @role);
                SELECT 1;
            END
            ELSE SELECT 0;
            """, db, transaction);
        Param(command, "@course", courseId);
        Param(command, "@user", request.UserId);
        Param(command, "@role", request.Role);
        var saved = (int)(await command.ExecuteScalarAsync(ct) ?? 0) == 1;
        await transaction.CommitAsync(ct);
        return saved;
    }
}
