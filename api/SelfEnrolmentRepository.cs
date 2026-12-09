using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;

namespace MoodleMigration.Api;

public sealed record SelfEnrolmentConfig(bool Enabled, bool HasKey);
public sealed record ConfigureSelfEnrolmentRequest(bool Enabled, string? Key);
public sealed record SelfEnrolmentRequest(string Key);
public sealed record EnrolmentOption(int Id, string Title, string Summary);
public enum SelfEnrolStatus { Enrolled, AlreadyEnrolled, NotFound, InvalidKey }

public sealed class SelfEnrolmentRepository(IConfiguration configuration) {
    private readonly PasswordHasher<string> hasher = new();
    private SqlConnection Connect() {
        var settings = new SqlConnectionStringBuilder(configuration.GetConnectionString("Moodle")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Moodle."));
        if (string.IsNullOrWhiteSpace(settings.InitialCatalog)) throw new InvalidOperationException("Specify Database.");
        return new SqlConnection(settings.ConnectionString);
    }
    private static void Param(SqlCommand command, string key, object value) => command.Parameters.AddWithValue(key, value);

    public async Task<SelfEnrolmentConfig?> ConfigAsync(int courseId, CancellationToken ct) {
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            SELECT config.enabled, CASE WHEN config.key_hash IS NULL THEN 0 ELSE 1 END
            FROM dbo.lms_courses course LEFT JOIN dbo.lms_self_enrolment config ON config.course_id = course.id
            WHERE course.id = @course
            """, db);
        Param(command, "@course", courseId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? new SelfEnrolmentConfig(
            !reader.IsDBNull(0) && reader.GetBoolean(0), reader.GetInt32(1) == 1) : null;
    }

    public async Task<bool> ConfigureAsync(int courseId, ConfigureSelfEnrolmentRequest request, CancellationToken ct) {
        var key = request.Key?.Trim();
        if (key is not null && key.Length > 0 && key.Length is < 12 or > 256)
            throw new ArgumentException("Enrolment key must be between 12 and 256 characters.");
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await using (var course = new SqlCommand("SELECT 1 FROM dbo.lms_courses WHERE id = @course", db, tx)) {
            Param(course, "@course", courseId);
            if (await course.ExecuteScalarAsync(ct) is null) return false;
        }
        string? oldHash;
        await using (var read = new SqlCommand("""
            SELECT key_hash FROM dbo.lms_self_enrolment WITH (UPDLOCK, HOLDLOCK) WHERE course_id = @course
            """, db, tx)) {
            Param(read, "@course", courseId);
            oldHash = (string?)await read.ExecuteScalarAsync(ct);
        }
        var hash = string.IsNullOrWhiteSpace(key) ? oldHash : hasher.HashPassword("course-enrolment", key);
        if (request.Enabled && hash is null)
            throw new ArgumentException("Set an enrolment key before enabling self-enrolment.");
        if (hash is null) return true; // Disabled and not previously configured.
        await using (var command = new SqlCommand("""
            IF EXISTS (SELECT 1 FROM dbo.lms_self_enrolment WHERE course_id = @course)
                UPDATE dbo.lms_self_enrolment SET enabled = @enabled, key_hash = @hash WHERE course_id = @course;
            ELSE INSERT INTO dbo.lms_self_enrolment (course_id, enabled, key_hash)
                VALUES (@course, @enabled, @hash);
            """, db, tx)) {
            Param(command, "@course", courseId); Param(command, "@enabled", request.Enabled);
            Param(command, "@hash", hash);
            await command.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<EnrolmentOption>> OptionsAsync(CancellationToken ct) {
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            SELECT c.id, c.title, c.summary FROM dbo.lms_courses c
            JOIN dbo.lms_self_enrolment config ON config.course_id = c.id
            WHERE config.enabled = 1 ORDER BY c.title, c.id
            """, db);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var options = new List<EnrolmentOption>();
        while (await reader.ReadAsync(ct)) options.Add(new EnrolmentOption(
            reader.GetInt32(0), reader.GetString(1), reader.GetString(2)));
        return options;
    }

    public async Task<SelfEnrolStatus> EnrolAsync(int courseId, LmsUser user,
        SelfEnrolmentRequest request, CancellationToken ct) {
        if (user.Role != "student" || courseId <= 0) return SelfEnrolStatus.NotFound;
        if (string.IsNullOrWhiteSpace(request.Key) || request.Key.Length > 256) return SelfEnrolStatus.InvalidKey;
        await using var db = Connect(); await db.OpenAsync(ct);
        await using var tx = (SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        string? hash;
        await using (var read = new SqlCommand("""
            SELECT key_hash FROM dbo.lms_self_enrolment WITH (UPDLOCK, HOLDLOCK)
            WHERE course_id = @course AND enabled = 1
            """, db, tx)) {
            Param(read, "@course", courseId);
            hash = (string?)await read.ExecuteScalarAsync(ct);
        }
        if (hash is null) return SelfEnrolStatus.NotFound;
        if (hasher.VerifyHashedPassword("course-enrolment", hash, request.Key.Trim()) ==
            PasswordVerificationResult.Failed) return SelfEnrolStatus.InvalidKey;
        await using (var existing = new SqlCommand("""
            SELECT 1 FROM dbo.lms_enrolments WITH (UPDLOCK, HOLDLOCK)
            WHERE course_id = @course AND user_id = @user
            """, db, tx)) {
            Param(existing, "@course", courseId); Param(existing, "@user", user.Id);
            if (await existing.ExecuteScalarAsync(ct) is not null) return SelfEnrolStatus.AlreadyEnrolled;
        }
        await using (var insert = new SqlCommand("""
            INSERT INTO dbo.lms_enrolments (course_id, user_id, role) VALUES (@course, @user, N'student')
            """, db, tx)) {
            Param(insert, "@course", courseId); Param(insert, "@user", user.Id);
            await insert.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return SelfEnrolStatus.Enrolled;
    }
}
