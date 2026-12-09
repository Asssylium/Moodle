using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;

namespace MoodleMigration.Api;

public sealed record LmsUser(int Id, string Email, string DisplayName, string Role, bool IsActive = true);
public sealed record LmsCourse(int Id, string Title, string Summary, string? EnrolmentRole);
public sealed record RegisterUser(string Email, string DisplayName, string Password, string Role);
public sealed record LoginRequest(string Email, string Password);
public sealed record CourseRequest(string Title, string Summary);
public sealed record EnrolmentRequest(int UserId, string Role);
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
            "SELECT id, email, display_name, role, is_active, password_hash FROM dbo.lms_users WHERE email = @email AND is_active = 1", db);
        Param(command, "@email", request.Email.Trim().ToLowerInvariant());
        LmsUser user;
        string hash;
        await using (var reader = await command.ExecuteReaderAsync(ct)) {
            if (!await reader.ReadAsync(ct)) return null;
            user = ReadUser(reader);
            hash = reader.GetString(5);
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

    public async Task<LmsUser?> AuthenticateAsync(string? header, CancellationToken ct) {
        if (header is null || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        var token = header[7..];
        if (token.Length is < 32 or > 100) return null;
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            SELECT u.id, u.email, u.display_name, u.role, u.is_active
            FROM dbo.lms_sessions s JOIN dbo.lms_users u ON u.id = s.user_id
            WHERE s.token_hash = @hash AND s.expires_at > SYSUTCDATETIME() AND u.is_active = 1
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
            WHERE e.user_id = @user ORDER BY c.id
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
