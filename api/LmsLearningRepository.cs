using System.Data;
using Microsoft.Data.SqlClient;

namespace MoodleMigration.Api;

public sealed record LmsFileSummary(Guid Id, string FileName, string AreaPath, long FileSize, DateTime CreatedAt);
public sealed record LmsFileDownload(string FileName, byte[] Content);
public sealed record LmsSubmission(int ActivityId, int UserId, string Content, DateTime SubmittedAt);
public sealed record LmsGrade(int ActivityId, int UserId, string StudentName, decimal Grade, string Feedback, DateTime GradedAt);
public sealed record LmsMessage(long Id, int CourseId, int SenderId, string SenderName, int RecipientId,
    string RecipientName, string Body, DateTime SentAt);
public sealed record MoodleGroupHistory(long GroupId, string Name, string Description,
    IReadOnlyList<string> Members);
public sealed record MoodleCompletionHistory(int UserId, string UserName, int? ActivityId, string? ActivityTitle,
    int State, DateTime ModifiedAt, DateTime? CompletedAt);
public sealed record MoodleGradeHistory(long GradeId, int UserId, string UserName, int? ActivityId,
    string ItemType, string? ItemModule, string? ItemName, decimal? RawGrade, decimal RawGradeMin,
    decimal RawGradeMax, decimal? FinalGrade, string Feedback, DateTime ModifiedAt);
public sealed record MoodleMessageHistory(string SourceKey, long MessageId, long ConversationId, int SenderId,
    string SenderName, string Subject, string Body, DateTime SentAt, DateTime? ReadAt);
public sealed record MoodleNotificationHistory(string SourceKey, long NotificationId, int? SenderId,
    string? SenderName, string Subject, string Body, string Component, string EventType, string ContextUrlName,
    DateTime SentAt, DateTime? ReadAt);
public sealed record MoodleCourseHistory(IReadOnlyList<MoodleGroupHistory> Groups,
    IReadOnlyList<MoodleCompletionHistory> Completions, IReadOnlyList<MoodleGradeHistory> Grades);
public sealed record SubmissionRequest(string Content);
public sealed record GradeRequest(int UserId, decimal Grade, string Feedback);
public sealed record MessageRequest(int RecipientId, string Body);

public sealed class LmsLearningRepository(IConfiguration configuration) {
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

    public async Task<IReadOnlyList<LmsFileSummary>?> FilesAsync(int courseId, LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        if (!await CanAccessCourseAsync(db, courseId, user, ct)) return null;
        await using var command = new SqlCommand("""
            SELECT f.id, f.file_name, f.area_path, f.file_size, f.created_at, f.activity_id, a.type
            FROM dbo.lms_files f
            JOIN dbo.lms_courses c ON c.id = f.course_id
            LEFT JOIN dbo.lms_activities a ON a.id = f.activity_id
            LEFT JOIN dbo.lms_sections s ON s.id = a.section_id
            WHERE f.course_id = @course AND (@admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e WHERE e.course_id = f.course_id AND e.user_id = @user))
                AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = f.course_id AND e.user_id = @user AND e.role = N'teacher') OR
                    (c.visible = 1 AND (f.activity_id IS NULL OR (s.visible = 1 AND a.visible = 1
                        AND (a.group_members_only = 0 OR EXISTS (
                            SELECT 1
                            FROM dbo.lms_moodle_groups g
                            JOIN dbo.lms_moodle_group_members gm
                              ON gm.source_key = g.source_key AND gm.source_group_id = g.source_group_id
                            WHERE g.course_id = f.course_id AND gm.user_id = @user
                                AND (a.grouping_source_id IS NULL OR EXISTS (
                                    SELECT 1 FROM dbo.lms_moodle_grouping_groups gg
                                    WHERE gg.source_key = a.grouping_source_key
                                        AND gg.source_grouping_id = a.grouping_source_id
                                        AND gg.source_group_id = g.source_group_id))))))))
            ORDER BY f.created_at, f.id
            """, db);
        Param(command, "@course", courseId);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        var files = new List<(LmsFileSummary File, int? ActivityId, string? ActivityType)>();
        await using (var reader = await command.ExecuteReaderAsync(ct)) {
            while (await reader.ReadAsync(ct)) files.Add((new LmsFileSummary(
                reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3), reader.GetDateTime(4)),
                reader.IsDBNull(5) ? null : reader.GetInt32(5), reader.IsDBNull(6) ? null : reader.GetString(6)));
        }
        var visibleFiles = new List<LmsFileSummary>();
        var activityAccess = new Dictionary<int, bool>();
        foreach (var file in files) {
            if (file.ActivityId is not int activityId) {
                visibleFiles.Add(file.File);
                continue;
            }
            if (!activityAccess.TryGetValue(activityId, out var canAccess)) {
                canAccess = await CanAccessActivityAsync(db, activityId, user, file.ActivityType ?? "", ct);
                activityAccess.Add(activityId, canAccess);
            }
            if (canAccess) visibleFiles.Add(file.File);
        }
        return visibleFiles;
    }

    public async Task<IReadOnlyList<LmsFileSummary>> PrivateFilesAsync(LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            SELECT id, file_name, area_path, file_size, created_at
            FROM dbo.lms_moodle_private_files
            WHERE owner_user_id = @user
            ORDER BY created_at, id
            """, db);
        Param(command, "@user", user.Id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var files = new List<LmsFileSummary>();
        while (await reader.ReadAsync(ct)) files.Add(new LmsFileSummary(
            reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3), reader.GetDateTime(4)));
        return files;
    }

    public async Task<Guid?> SaveFileAsync(int courseId, LmsUser user, string fileName, string contentType,
        byte[] content, CancellationToken ct) {
        fileName = Path.GetFileName(fileName.Replace('\\', '/')).Trim();
        if (courseId <= 0 || string.IsNullOrWhiteSpace(fileName) || fileName.Length > 255 ||
            fileName.Any(char.IsControl) || content.Length is < 1 or > 10 * 1024 * 1024)
            throw new ArgumentException("Choose a file with a name and a size from 1 byte to 10 MB.");

        var id = Guid.NewGuid();
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            INSERT INTO dbo.lms_files (id, course_id, uploader_id, file_name, content_type, file_size, content)
            OUTPUT INSERTED.id
            SELECT @id, c.id, @user, @name, @type, @size, @content
            FROM dbo.lms_courses c
            WHERE c.id = @course AND (@admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e
                WHERE e.course_id = c.id AND e.user_id = @user AND e.role = N'teacher'))
            """, db);
        Param(command, "@id", id);
        Param(command, "@course", courseId);
        Param(command, "@user", user.Id);
        Param(command, "@name", fileName);
        Param(command, "@type", string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType[..Math.Min(contentType.Length, 255)]);
        Param(command, "@size", content.LongLength);
        Param(command, "@content", content);
        Param(command, "@admin", user.Role == "admin");
        var result = await command.ExecuteScalarAsync(ct);
        return result is Guid savedId ? savedId : null;
    }

    public async Task<LmsFileDownload?> FileAsync(Guid id, LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            SELECT f.file_name, f.content, f.activity_id, a.type
            FROM dbo.lms_files f
            JOIN dbo.lms_courses c ON c.id = f.course_id
            LEFT JOIN dbo.lms_activities a ON a.id = f.activity_id
            LEFT JOIN dbo.lms_sections s ON s.id = a.section_id
            WHERE f.id = @id AND (@admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e WHERE e.course_id = f.course_id AND e.user_id = @user))
                AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = f.course_id AND e.user_id = @user AND e.role = N'teacher') OR
                    (c.visible = 1 AND (f.activity_id IS NULL OR (s.visible = 1 AND a.visible = 1
                        AND (a.group_members_only = 0 OR EXISTS (
                            SELECT 1
                            FROM dbo.lms_moodle_groups g
                            JOIN dbo.lms_moodle_group_members gm
                              ON gm.source_key = g.source_key AND gm.source_group_id = g.source_group_id
                            WHERE g.course_id = f.course_id AND gm.user_id = @user
                                AND (a.grouping_source_id IS NULL OR EXISTS (
                                    SELECT 1 FROM dbo.lms_moodle_grouping_groups gg
                                    WHERE gg.source_key = a.grouping_source_key
                                        AND gg.source_grouping_id = a.grouping_source_id
                                        AND gg.source_group_id = g.source_group_id))))))))
            """, db);
        Param(command, "@id", id);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        LmsFileDownload? download = null;
        int? activityId = null;
        string? activityType = null;
        await using (var reader = await command.ExecuteReaderAsync(ct)) {
            if (await reader.ReadAsync(ct)) {
                download = new LmsFileDownload(reader.GetString(0), reader.GetFieldValue<byte[]>(1));
                activityId = reader.IsDBNull(2) ? null : reader.GetInt32(2);
                activityType = reader.IsDBNull(3) ? null : reader.GetString(3);
            }
        }
        if (download is not null && activityId is int activity &&
            !await CanAccessActivityAsync(db, activity, user, activityType ?? "", ct)) return null;
        if (download is not null) return download;

        await using var privateCommand = new SqlCommand("""
            SELECT file_name, content
            FROM dbo.lms_moodle_private_files
            WHERE id = @id AND owner_user_id = @user
            """, db);
        Param(privateCommand, "@id", id);
        Param(privateCommand, "@user", user.Id);
        await using var privateReader = await privateCommand.ExecuteReaderAsync(ct);
        return await privateReader.ReadAsync(ct)
            ? new LmsFileDownload(privateReader.GetString(0), privateReader.GetFieldValue<byte[]>(1))
            : null;
    }

    public async Task<int?> SubmitAssignmentAsync(int activityId, LmsUser user, string content, CancellationToken ct) {
        content = content?.Trim() ?? "";
        if (activityId <= 0 || content.Length is < 1 or > 100_000)
            throw new ArgumentException("Assignment submissions must contain 1 to 100000 characters.");

        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var update = new SqlCommand("""
            UPDATE s SET content = @content, submitted_at = SYSUTCDATETIME()
            OUTPUT INSERTED.id
            FROM dbo.lms_submissions s
            JOIN dbo.lms_activities a ON a.id = s.activity_id AND a.type = N'assignment'
            JOIN dbo.lms_sections cs ON cs.id = a.section_id
            JOIN dbo.lms_courses c ON c.id = cs.course_id AND c.visible = 1
            JOIN dbo.lms_enrolments e ON e.course_id = cs.course_id AND e.user_id = @user AND e.role = N'student'
            WHERE s.activity_id = @activity AND s.user_id = @user
                AND a.visible = 1 AND cs.visible = 1
            """, db);
        Param(update, "@activity", activityId);
        Param(update, "@user", user.Id);
        Param(update, "@content", content);
        var updated = await update.ExecuteScalarAsync(ct);
        if (updated is not null) return (int)updated;

        await using var insert = new SqlCommand("""
            INSERT INTO dbo.lms_submissions (activity_id, user_id, content)
            OUTPUT INSERTED.id
            SELECT a.id, @user, @content
            FROM dbo.lms_activities a
            JOIN dbo.lms_sections cs ON cs.id = a.section_id
            JOIN dbo.lms_courses c ON c.id = cs.course_id AND c.visible = 1
            JOIN dbo.lms_enrolments e ON e.course_id = cs.course_id AND e.user_id = @user AND e.role = N'student'
            WHERE a.id = @activity AND a.type = N'assignment' AND a.visible = 1 AND cs.visible = 1
            """, db);
        Param(insert, "@activity", activityId);
        Param(insert, "@user", user.Id);
        Param(insert, "@content", content);
        var created = await insert.ExecuteScalarAsync(ct);
        return created is null ? null : (int)created;
    }

    public async Task<IReadOnlyList<LmsSubmission>?> SubmissionsAsync(int activityId, LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        if (!await CanAccessActivityAsync(db, activityId, user, "assignment", ct)) return null;
        await using var command = new SqlCommand("""
            SELECT s.activity_id, s.user_id, s.content, s.submitted_at
            FROM dbo.lms_submissions s
            JOIN dbo.lms_activities a ON a.id = s.activity_id AND a.type = N'assignment'
            JOIN dbo.lms_sections cs ON cs.id = a.section_id
            WHERE a.id = @activity AND (
                @admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = cs.course_id AND e.user_id = @user AND e.role = N'teacher') OR
                s.user_id = @user AND EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = cs.course_id AND e.user_id = @user AND e.role = N'student'))
            ORDER BY s.submitted_at
            """, db);
        Param(command, "@activity", activityId);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var submissions = new List<LmsSubmission>();
        while (await reader.ReadAsync(ct)) submissions.Add(new LmsSubmission(
            reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2), reader.GetDateTime(3)));
        return submissions;
    }

    public async Task<bool> GradeAssignmentAsync(int activityId, GradeRequest request, LmsUser grader, CancellationToken ct) {
        var feedback = request.Feedback?.Trim() ?? "";
        if (activityId <= 0 || request.UserId <= 0 || request.Grade is < 0 or > 100 || feedback.Length > 2000)
            throw new ArgumentException("Grade must be between 0 and 100 and feedback no longer than 2000 characters.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var update = new SqlCommand("""
            UPDATE g SET grade = @grade, feedback = @feedback, grader_id = @grader, graded_at = SYSUTCDATETIME()
            FROM dbo.lms_grades g
            WHERE g.activity_id = @activity AND g.user_id = @student AND EXISTS (
                SELECT 1 FROM dbo.lms_activities a
                JOIN dbo.lms_sections cs ON cs.id = a.section_id
                JOIN dbo.lms_enrolments student ON student.course_id = cs.course_id AND student.user_id = @student
                WHERE a.id = @activity AND a.type = N'assignment' AND student.role = N'student'
                    AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments teacher
                        WHERE teacher.course_id = cs.course_id AND teacher.user_id = @grader
                            AND teacher.role = N'teacher')))
            """, db);
        Param(update, "@activity", activityId);
        Param(update, "@student", request.UserId);
        Param(update, "@grader", grader.Id);
        Param(update, "@grade", request.Grade);
        Param(update, "@feedback", feedback);
        Param(update, "@admin", grader.Role == "admin");
        if (await update.ExecuteNonQueryAsync(ct) > 0) return true;

        await using var insert = new SqlCommand("""
            INSERT INTO dbo.lms_grades (activity_id, user_id, grader_id, grade, feedback)
            SELECT a.id, @student, @grader, @grade, @feedback
            FROM dbo.lms_activities a
            JOIN dbo.lms_sections cs ON cs.id = a.section_id
            JOIN dbo.lms_enrolments student ON student.course_id = cs.course_id
                AND student.user_id = @student AND student.role = N'student'
            WHERE a.id = @activity AND a.type = N'assignment'
                AND EXISTS (SELECT 1 FROM dbo.lms_submissions s WHERE s.activity_id = a.id AND s.user_id = @student)
                AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = cs.course_id AND e.user_id = @grader AND e.role = N'teacher'))
            """, db);
        Param(insert, "@activity", activityId);
        Param(insert, "@student", request.UserId);
        Param(insert, "@grader", grader.Id);
        Param(insert, "@grade", request.Grade);
        Param(insert, "@feedback", feedback);
        Param(insert, "@admin", grader.Role == "admin");
        return await insert.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<IReadOnlyList<LmsGrade>?> GradesAsync(int courseId, LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        if (!await CanAccessCourseAsync(db, courseId, user, ct)) return null;
        await using var command = new SqlCommand("""
            SELECT g.activity_id, g.user_id, u.display_name, g.grade, g.feedback, g.graded_at
            FROM dbo.lms_grades g
            JOIN dbo.lms_activities a ON a.id = g.activity_id
            JOIN dbo.lms_sections cs ON cs.id = a.section_id
            JOIN dbo.lms_courses c ON c.id = cs.course_id
            JOIN dbo.lms_users u ON u.id = g.user_id
            WHERE cs.course_id = @course AND (@admin = 1 OR EXISTS (
                SELECT 1 FROM dbo.lms_enrolments e
                WHERE e.course_id = cs.course_id AND e.user_id = @user AND
                    (e.role = N'teacher' OR (g.user_id = @user AND c.visible = 1
                        AND cs.visible = 1 AND a.visible = 1))))
            ORDER BY g.graded_at, g.activity_id
            """, db);
        Param(command, "@course", courseId);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var grades = new List<LmsGrade>();
        while (await reader.ReadAsync(ct)) grades.Add(new LmsGrade(reader.GetInt32(0), reader.GetInt32(1),
            reader.GetString(2), reader.GetDecimal(3), reader.GetString(4), reader.GetDateTime(5)));
        return grades;
    }

    public async Task<IReadOnlyList<LmsUser>?> ParticipantsAsync(int courseId, LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        if (!await CanAccessCourseAsync(db, courseId, user, ct)) return null;
        await using var command = new SqlCommand("""
            SELECT u.id, u.email, u.display_name, e.role
            FROM dbo.lms_enrolments e JOIN dbo.lms_users u ON u.id = e.user_id
            WHERE e.course_id = @course AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments own
                WHERE own.course_id = e.course_id AND own.user_id = @user))
            ORDER BY u.display_name, u.id
            """, db);
        Param(command, "@course", courseId);
        Param(command, "@user", user.Id);
        Param(command, "@admin", user.Role == "admin");
        await using var reader = await command.ExecuteReaderAsync(ct);
        var users = new List<LmsUser>();
        while (await reader.ReadAsync(ct)) users.Add(new LmsUser(reader.GetInt32(0), reader.GetString(1),
            reader.GetString(2), reader.GetString(3)));
        return users;
    }

    public async Task<bool> SendMessageAsync(int courseId, LmsUser sender, MessageRequest request, CancellationToken ct) {
        var body = request.Body?.Trim() ?? "";
        if (courseId <= 0 || request.RecipientId <= 0 || request.RecipientId == sender.Id ||
            body.Length is < 1 or > 4000)
            throw new ArgumentException("Choose another enrolled recipient and enter a message of up to 4000 characters.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            INSERT INTO dbo.lms_messages (course_id, sender_id, recipient_id, body)
            SELECT c.id, @sender, @recipient, @body
            FROM dbo.lms_courses c
            WHERE c.id = @course
                AND (@admin = 1 OR EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = c.id AND e.user_id = @sender))
                AND EXISTS (SELECT 1 FROM dbo.lms_enrolments e
                    WHERE e.course_id = c.id AND e.user_id = @recipient)
            """, db);
        Param(command, "@course", courseId);
        Param(command, "@sender", sender.Id);
        Param(command, "@recipient", request.RecipientId);
        Param(command, "@body", body);
        Param(command, "@admin", sender.Role == "admin");
        return await command.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<IReadOnlyList<LmsMessage>?> MessagesAsync(int courseId, LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        if (!await CanAccessCourseAsync(db, courseId, user, ct)) return null;
        await using var command = new SqlCommand("""
            SELECT m.id, m.course_id, m.sender_id, sender.display_name,
                   m.recipient_id, recipient.display_name, m.body, m.sent_at
            FROM dbo.lms_messages m
            JOIN dbo.lms_users sender ON sender.id = m.sender_id
            JOIN dbo.lms_users recipient ON recipient.id = m.recipient_id
            WHERE m.course_id = @course AND (@admin = 1 OR
                (m.sender_id = @user OR m.recipient_id = @user) AND EXISTS (
                    SELECT 1 FROM dbo.lms_enrolments e WHERE e.course_id = m.course_id AND e.user_id = @user))
            ORDER BY m.sent_at, m.id
            """, db);
        Param(command, "@course", courseId);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var messages = new List<LmsMessage>();
        while (await reader.ReadAsync(ct)) messages.Add(new LmsMessage(reader.GetInt64(0), reader.GetInt32(1),
            reader.GetInt32(2), reader.GetString(3), reader.GetInt32(4), reader.GetString(5),
            reader.GetString(6), reader.GetDateTime(7)));
        return messages;
    }

    public async Task<MoodleCourseHistory?> MoodleHistoryAsync(int courseId, LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        if (!await CanAccessCourseAsync(db, courseId, user, ct)) return null;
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

        var groups = new List<MoodleGroupHistory>();
        await using (var command = new SqlCommand("""
            SELECT g.source_group_id, g.name, g.description, u.display_name
            FROM dbo.lms_moodle_groups g
            LEFT JOIN dbo.lms_moodle_group_members gm
                ON gm.source_key = g.source_key AND gm.source_group_id = g.source_group_id
            LEFT JOIN dbo.lms_users u ON u.id = gm.user_id
            WHERE g.course_id = @course AND (@manage = 1 OR gm.user_id = @user)
            ORDER BY g.name, u.display_name
            """, db)) {
            Param(command, "@course", courseId);
            Param(command, "@manage", canManage);
            Param(command, "@user", user.Id);
            await using var reader = await command.ExecuteReaderAsync(ct);
            long currentId = -1;
            string currentName = "";
            string currentDescription = "";
            var members = new List<string>();
            void SaveGroup() => groups.Add(new MoodleGroupHistory(currentId, currentName, currentDescription, members));
            while (await reader.ReadAsync(ct)) {
                var groupId = reader.GetInt64(0);
                if (groupId != currentId) {
                    if (currentId >= 0) SaveGroup();
                    currentId = groupId;
                    currentName = reader.GetString(1);
                    currentDescription = reader.GetString(2);
                    members = [];
                }
                if (!reader.IsDBNull(3)) members.Add(reader.GetString(3));
            }
            if (currentId >= 0) SaveGroup();
        }

        var completions = new List<MoodleCompletionHistory>();
        await using (var command = new SqlCommand("""
            SELECT h.user_id, u.display_name, h.activity_id, a.title, h.completion_state,
                   h.time_modified, h.time_completed
            FROM dbo.lms_moodle_completions h
            JOIN dbo.lms_users u ON u.id = h.user_id
            LEFT JOIN dbo.lms_activities a ON a.id = h.activity_id
            WHERE h.course_id = @course AND (@manage = 1 OR h.user_id = @user)
            ORDER BY u.display_name, h.activity_id
            """, db)) {
            Param(command, "@course", courseId);
            Param(command, "@manage", canManage);
            Param(command, "@user", user.Id);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) completions.Add(new MoodleCompletionHistory(
                reader.GetInt32(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetInt32(2),
                reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetByte(4), reader.GetDateTime(5),
                reader.IsDBNull(6) ? null : reader.GetDateTime(6)));
        }

        var grades = new List<MoodleGradeHistory>();
        await using (var command = new SqlCommand("""
            SELECT h.source_grade_id, h.user_id, u.display_name, h.activity_id, h.item_type, h.item_module,
                   h.item_name, h.raw_grade, h.raw_grade_min, h.raw_grade_max, h.final_grade, h.feedback, h.time_modified
            FROM dbo.lms_moodle_grades h
            JOIN dbo.lms_users u ON u.id = h.user_id
            WHERE h.course_id = @course AND (@manage = 1 OR (h.user_id = @user
                AND (h.grade_hidden = 0 OR (h.grade_hidden > 1 AND
                    h.grade_hidden <= DATEDIFF_BIG(SECOND, '19700101', SYSUTCDATETIME())))
                AND (h.item_hidden = 0 OR (h.item_hidden > 1 AND
                    h.item_hidden <= DATEDIFF_BIG(SECOND, '19700101', SYSUTCDATETIME())))))
            ORDER BY u.display_name, h.item_name, h.source_grade_id
            """, db)) {
            Param(command, "@course", courseId);
            Param(command, "@manage", canManage);
            Param(command, "@user", user.Id);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) grades.Add(new MoodleGradeHistory(
                reader.GetInt64(0), reader.GetInt32(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetInt32(3), reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5), reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetDecimal(7), reader.GetDecimal(8), reader.GetDecimal(9),
                reader.IsDBNull(10) ? null : reader.GetDecimal(10), reader.GetString(11), reader.GetDateTime(12)));
        }
        return new MoodleCourseHistory(groups, completions, grades);
    }

    public async Task<IReadOnlyList<MoodleMessageHistory>> MoodleMessagesAsync(LmsUser user, CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            SELECT RTRIM(h.source_key), h.source_message_id, h.conversation_source_id, h.sender_id, sender.display_name,
                   h.subject, h.body, h.sent_at, reads.read_at
            FROM dbo.lms_moodle_messages h
            JOIN dbo.lms_users sender ON sender.id = h.sender_id
            JOIN dbo.lms_moodle_message_participants p
                ON p.source_key = h.source_key AND p.conversation_source_id = h.conversation_source_id
            LEFT JOIN dbo.lms_moodle_message_reads reads
                ON reads.source_key = h.source_key AND reads.source_message_id = h.source_message_id
                    AND reads.user_id = @user
            WHERE p.user_id = @user AND p.joined_at <= h.sent_at
                AND NOT EXISTS (SELECT 1 FROM dbo.lms_moodle_message_deletions d
                    WHERE d.source_key = h.source_key AND d.source_message_id = h.source_message_id
                        AND d.user_id = @user)
            ORDER BY h.sent_at, h.source_message_id
            """, db);
        Param(command, "@user", user.Id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var messages = new List<MoodleMessageHistory>();
        while (await reader.ReadAsync(ct)) messages.Add(new MoodleMessageHistory(
            reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt32(3), reader.GetString(4),
            reader.GetString(5), reader.GetString(6), reader.GetDateTime(7),
            reader.IsDBNull(8) ? null : reader.GetDateTime(8)));
        return messages;
    }

    public async Task<bool> MarkMoodleMessageReadAsync(string sourceKey, long messageId, LmsUser user,
        CancellationToken ct) {
        if (string.IsNullOrWhiteSpace(sourceKey) ||
            !System.Text.RegularExpressions.Regex.IsMatch(sourceKey, "^[a-fA-F0-9]{64}$") || messageId <= 0)
            throw new ArgumentException("A valid source key and message ID are required.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var transaction = (SqlTransaction)await db.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, ct);
        await using var command = new SqlCommand("""
            IF NOT EXISTS (
                SELECT 1
                FROM dbo.lms_moodle_messages h
                JOIN dbo.lms_moodle_message_participants p
                    ON p.source_key = h.source_key AND p.conversation_source_id = h.conversation_source_id
                WHERE h.source_key = @source AND h.source_message_id = @message
                    AND h.sender_id <> @user AND p.user_id = @user AND p.joined_at <= h.sent_at
                    AND NOT EXISTS (SELECT 1 FROM dbo.lms_moodle_message_deletions d
                        WHERE d.source_key = h.source_key AND d.source_message_id = h.source_message_id
                            AND d.user_id = @user)
            ) BEGIN
                SELECT 0;
            END ELSE BEGIN
                UPDATE dbo.lms_moodle_message_reads
                SET read_at = SYSUTCDATETIME()
                WHERE source_key = @source AND source_message_id = @message AND user_id = @user;
                IF @@ROWCOUNT = 0
                    INSERT INTO dbo.lms_moodle_message_reads (source_key, source_message_id, user_id, read_at)
                    VALUES (@source, @message, @user, SYSUTCDATETIME());
                SELECT 1;
            END
            """, db, transaction);
        Param(command, "@source", sourceKey.ToLowerInvariant());
        Param(command, "@message", messageId);
        Param(command, "@user", user.Id);
        var marked = Convert.ToInt32(await command.ExecuteScalarAsync(ct)) == 1;
        await transaction.CommitAsync(ct);
        return marked;
    }

    public async Task<IReadOnlyList<MoodleNotificationHistory>> MoodleNotificationsAsync(LmsUser user,
        CancellationToken ct) {
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            SELECT RTRIM(n.source_key), n.source_notification_id, n.sender_id, sender.display_name,
                   n.subject, n.body, n.component, n.event_type, n.context_url_name, n.sent_at, n.read_at
            FROM dbo.lms_moodle_notifications n
            LEFT JOIN dbo.lms_users sender ON sender.id = n.sender_id
            WHERE n.recipient_id = @user
            ORDER BY n.sent_at DESC, n.source_notification_id DESC
            """, db);
        Param(command, "@user", user.Id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var notifications = new List<MoodleNotificationHistory>();
        while (await reader.ReadAsync(ct)) notifications.Add(new MoodleNotificationHistory(
            reader.GetString(0), reader.GetInt64(1), reader.IsDBNull(2) ? null : reader.GetInt32(2),
            reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetString(4), reader.GetString(5),
            reader.GetString(6), reader.GetString(7), reader.GetString(8), reader.GetDateTime(9),
            reader.IsDBNull(10) ? null : reader.GetDateTime(10)));
        return notifications;
    }

    public async Task<bool> MarkMoodleNotificationReadAsync(string sourceKey, long notificationId,
        LmsUser user, CancellationToken ct) {
        if (string.IsNullOrWhiteSpace(sourceKey) ||
            !System.Text.RegularExpressions.Regex.IsMatch(sourceKey, "^[a-fA-F0-9]{64}$") || notificationId <= 0)
            throw new ArgumentException("A valid source key and notification ID are required.");
        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var command = new SqlCommand("""
            UPDATE dbo.lms_moodle_notifications
            SET read_at = COALESCE(read_at, SYSUTCDATETIME())
            OUTPUT INSERTED.source_notification_id
            WHERE source_key = @source AND source_notification_id = @notification AND recipient_id = @user
            """, db);
        Param(command, "@source", sourceKey.ToLowerInvariant());
        Param(command, "@notification", notificationId);
        Param(command, "@user", user.Id);
        return await command.ExecuteScalarAsync(ct) is not null;
    }

    private async Task<bool> CanAccessCourseAsync(SqlConnection db, int courseId, LmsUser user, CancellationToken ct) {
        await using var command = new SqlCommand("""
            SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.lms_courses c
                WHERE c.id = @course AND (@admin = 1 OR EXISTS (
                    SELECT 1 FROM dbo.lms_enrolments e WHERE e.course_id = c.id AND e.user_id = @user
                        AND (c.visible = 1 OR e.role = N'teacher'))))
                THEN 1 ELSE 0 END
            """, db);
        Param(command, "@course", courseId);
        Param(command, "@admin", user.Role == "admin");
        Param(command, "@user", user.Id);
        return Convert.ToInt32(await command.ExecuteScalarAsync(ct)) == 1;
    }

    private async Task<bool> CanAccessActivityAsync(SqlConnection db, int activityId, LmsUser user,
        string type, CancellationToken ct) {
        await using var command = new SqlCommand("""
            SELECT s.course_id, CASE WHEN @admin = 1 OR EXISTS (
                    SELECT 1 FROM dbo.lms_enrolments e WHERE e.course_id = s.course_id
                        AND e.user_id = @user AND e.role = N'teacher') THEN 1 ELSE 0 END,
                s.availability_json, a.availability_json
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
            if (!await reader.ReadAsync(ct)) return false;
            courseId = reader.GetInt32(0);
            canManage = reader.GetInt32(1) == 1;
            sectionAvailability = reader.IsDBNull(2) ? null : reader.GetString(2);
            activityAvailability = reader.IsDBNull(3) ? null : reader.GetString(3);
        }
        if (!canManage &&
            (!string.IsNullOrWhiteSpace(sectionAvailability) || !string.IsNullOrWhiteSpace(activityAvailability))) {
            var context = await MoodleAvailability.LoadContextAsync(db, courseId, user.Id, ct);
            if (!MoodleAvailability.IsAvailable(sectionAvailability, context) ||
                !MoodleAvailability.IsAvailable(activityAvailability, context)) return false;
        }
        return true;
    }
}
