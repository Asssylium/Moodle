using Microsoft.Data.SqlClient;

namespace MoodleMigration.Api;

public sealed record CourseCapabilities(bool CanView, bool CanManageContent, bool CanGrade,
    bool CanSubmit, bool CanViewGradebook, bool CanManageEnrolments, bool CanSelfEnrol);

public static class CourseCapabilityPolicy {
    public static CourseCapabilities For(string siteRole, string? courseRole, bool selfEnrolmentEnabled) {
        var admin = siteRole == "admin";
        var teacher = siteRole == "teacher" && courseRole == "teacher";
        var student = siteRole == "student" && courseRole == "student";
        return new CourseCapabilities(
            CanView: admin || teacher || student,
            CanManageContent: admin || teacher,
            CanGrade: admin || teacher,
            CanSubmit: student,
            CanViewGradebook: admin || teacher || student,
            CanManageEnrolments: admin,
            CanSelfEnrol: siteRole == "student" && courseRole is null && selfEnrolmentEnabled);
    }
}

public sealed class CourseCapabilityRepository(IConfiguration configuration) {
    public async Task<CourseCapabilities?> GetAsync(int courseId, LmsUser user, CancellationToken ct) {
        if (courseId <= 0) return null;
        var settings = new SqlConnectionStringBuilder(configuration.GetConnectionString("Moodle")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Moodle."));
        if (string.IsNullOrWhiteSpace(settings.InitialCatalog)) throw new InvalidOperationException("Specify Database.");
        await using var db = new SqlConnection(settings.ConnectionString);
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            SELECT e.role, COALESCE(config.enabled, CAST(0 AS BIT))
            FROM dbo.lms_courses course
            LEFT JOIN dbo.lms_enrolments e ON e.course_id = course.id AND e.user_id = @user
            LEFT JOIN dbo.lms_self_enrolment config ON config.course_id = course.id
            WHERE course.id = @course
            """, db);
        command.Parameters.AddWithValue("@course", courseId);
        command.Parameters.AddWithValue("@user", user.Id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        var capabilities = CourseCapabilityPolicy.For(user.Role,
            reader.IsDBNull(0) ? null : reader.GetString(0), reader.GetBoolean(1));
        return capabilities.CanView || capabilities.CanSelfEnrol ? capabilities : null;
    }
}
