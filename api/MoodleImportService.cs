using System.Security.Cryptography;
using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;

namespace MoodleMigration.Api;

public sealed record MoodleImportUser(long Id, string Email, string DisplayName, bool Suspended = false);
public sealed record MoodleImportEnrolment(long UserId, string Role);
public sealed record MoodleImportActivity(long Id, string Type, string Title, string Content, string? Url,
    string? SourcePlugin = null, bool Visible = true, int GroupMode = 0, bool GroupMembersOnly = false,
    long? GroupingId = null, string? Availability = null);
public sealed record MoodleImportSection(long Id, int Number, string Name, string Summary,
    IReadOnlyList<MoodleImportActivity> Activities, bool Visible = true, string? Availability = null);
public sealed record MoodleImportCourse(long Id, string Title, string Summary,
    IReadOnlyList<MoodleImportEnrolment> Enrolments, IReadOnlyList<MoodleImportSection> Sections,
    bool Visible = true, int GroupMode = 0);
public sealed record MoodleImportPackage(string SourceKey, IReadOnlyList<MoodleImportUser> Users,
    IReadOnlyList<MoodleImportCourse> Courses, IReadOnlyList<string> UnsupportedModules) {
    public IReadOnlyList<MoodleImportGroup> Groups { get; init; } = [];
    public IReadOnlyList<MoodleImportGrouping> Groupings { get; init; } = [];
    public IReadOnlyList<MoodleImportCompletion> Completions { get; init; } = [];
    public IReadOnlyList<MoodleImportGrade> Grades { get; init; } = [];
    public IReadOnlyList<MoodleImportMessage> Messages { get; init; } = [];
    public IReadOnlyList<MoodleImportNotification> Notifications { get; init; } = [];
    public IReadOnlyList<MoodleImportFile> Files { get; init; } = [];
    public IReadOnlyList<MoodleImportQuizAttempt> QuizAttempts { get; init; } = [];
    public IReadOnlyList<MoodleImportForumDiscussion> ForumDiscussions { get; init; } = [];
    public int SkippedFiles { get; init; }
    public int SkippedHistoryRecords { get; init; }
}
public sealed record MoodleImportGroup(long Id, long CourseId, string Name, string Description,
    IReadOnlyList<long> MemberUserIds);
public sealed record MoodleImportGrouping(long Id, long CourseId, string Name, IReadOnlyList<long> GroupIds);
public sealed record MoodleImportCompletion(long CourseId, long UserId, long? ActivityId, int State,
    long TimeModified, long? TimeCompleted);
public sealed record MoodleImportGrade(long Id, long CourseId, long UserId, long? ActivityId, string ItemType,
    string? ItemModule, string? ItemName, decimal? RawGrade, decimal RawGradeMin, decimal RawGradeMax,
    decimal? FinalGrade, string Feedback, long TimeModified, int GradeHidden = 0, int ItemHidden = 0,
    long? SourceItemId = null);
public sealed record MoodleImportParticipant(long UserId, long TimeCreated);
public sealed record MoodleImportMessageRead(long UserId, long TimeCreated);
public sealed record MoodleImportNotification(long Id, long RecipientId, long? SenderId, string Subject,
    string Body, string Component, string EventType, string ContextUrlName, long TimeCreated, long? TimeRead);
public sealed record MoodleImportMessage(long Id, long ConversationId, long SenderId,
    IReadOnlyList<long> ParticipantIds, string Subject, string Body, long TimeCreated,
    IReadOnlyList<MoodleImportParticipant>? Participants = null, IReadOnlyList<long>? DeletedForUserIds = null,
    IReadOnlyList<MoodleImportMessageRead>? ReadByUsers = null);
public sealed record MoodleImportFile(long Id, long? CourseId, long? ActivityId, long? UserId, string Component,
    string FileArea, long ItemId, string FilePath, string FileName, string ContentType,
    string ContentBase64, long TimeCreated, bool IsPrivate = false);
public sealed record MoodleImportQuizResponse(long QuestionId, string Prompt, string Answer,
    decimal MaxPoints, decimal? AwardedPoints);
public sealed record MoodleImportQuizAttempt(long Id, long CourseId, long ActivityId, long UserId,
    int AttemptNumber, string State, long StartedAt, long? FinishedAt, decimal? Grade,
    IReadOnlyList<MoodleImportQuizResponse> Responses);
public sealed record MoodleImportForumPost(long Id, long? ParentPostId, long UserId, string Body, long CreatedAt);
public sealed record MoodleImportForumDiscussion(long Id, long CourseId, long ActivityId, long UserId,
    string Title, long CreatedAt, IReadOnlyList<MoodleImportForumPost> Posts);
public sealed record ImportedAccount(int Id, string Email);
public sealed record MoodleImportResult(int UsersCreated, int CoursesCreated, int SectionsCreated,
    int ActivitiesCreated, int EnrolmentsCreated, IReadOnlyList<string> UnsupportedModules,
    IReadOnlyList<ImportedAccount> AccountsNeedingPasswordReset, int FilesImported = 0, int GradesImported = 0,
    int MessagesImported = 0, int GroupsImported = 0, int CompletionsImported = 0, int FilesSkipped = 0,
    int HistoryRecordsSkipped = 0, int NotificationsImported = 0,
    IReadOnlyList<MoodleImportDifference>? Differences = null, int QuizAttemptsImported = 0,
    int ForumDiscussionsImported = 0);
public sealed record MoodleImportDifference(string Entity, int MissingFromExport);

public sealed class MoodleImportService(IConfiguration configuration) {
    private readonly PasswordHasher<LmsUser> hasher = new();

    public async Task<MoodleImportResult> ImportAsync(MoodleImportPackage package, CancellationToken ct) {
        Validate(package);
        var usersCreated = 0;
        var coursesCreated = 0;
        var sectionsCreated = 0;
        var activitiesCreated = 0;
        var enrolmentsCreated = 0;
        var filesImported = 0;
        var gradesImported = 0;
        var messagesImported = 0;
        var notificationsImported = 0;
        var groupsImported = 0;
        var completionsImported = 0;
        var quizAttemptsImported = 0;
        var forumDiscussionsImported = 0;
        var accountsNeedingPasswordReset = new List<ImportedAccount>();
        var userIds = new Dictionary<long, int>();
        var courseIds = new Dictionary<long, int>();
        var activityIds = new Dictionary<long, int>();

        await using var db = Connect();
        await db.OpenAsync(ct);
        await using var transaction = (SqlTransaction)await db.BeginTransactionAsync(ct);
        var differences = new List<MoodleImportDifference>();
        await AddMappedEntityDifferencesAsync(db, transaction, package, differences, ct);
        await AddEnrolmentDifferencesAsync(db, transaction, package, differences, ct);
        await AddGroupEntityDifferencesAsync(db, transaction, package, differences, ct);
        await AddActivityHistoryDifferencesAsync(db, transaction, package, differences, ct);

        foreach (var sourceUser in package.Users) {
            var mappedId = await FindMappingAsync(db, transaction, package.SourceKey, "user", sourceUser.Id, ct);
            if (mappedId is null) {
                var email = sourceUser.Email.Trim().ToLowerInvariant();
                mappedId = await FindUserByEmailAsync(db, transaction, email, ct);
                if (mappedId is null) {
                    var name = sourceUser.DisplayName.Trim();
                    var user = new LmsUser(0, email, name, "student");
                    var placeholderPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(36));
                    await using var create = new SqlCommand("""
                        INSERT INTO dbo.lms_users (email, display_name, password_hash, role, must_change_password, is_suspended)
                        OUTPUT INSERTED.id VALUES (@email, @name, @hash, N'student', 1, @suspended)
                        """, db, transaction);
                    Param(create, "@email", email);
                    Param(create, "@name", name);
                    Param(create, "@hash", hasher.HashPassword(user, placeholderPassword));
                    Param(create, "@suspended", sourceUser.Suspended);
                    mappedId = (int)(await create.ExecuteScalarAsync(ct)
                        ?? throw new InvalidOperationException("Imported user insert failed."));
                    usersCreated++;
                    accountsNeedingPasswordReset.Add(new ImportedAccount(mappedId.Value, email));
                }
                await SaveMappingAsync(db, transaction, package.SourceKey, "user", sourceUser.Id, mappedId.Value, ct);
            }
            else {
                await using var update = new SqlCommand("""
                    UPDATE dbo.lms_users
                    SET email = @email, display_name = @name, is_suspended = @suspended
                    WHERE id = @id
                    """, db, transaction);
                Param(update, "@email", sourceUser.Email.Trim().ToLowerInvariant());
                Param(update, "@name", sourceUser.DisplayName.Trim());
                Param(update, "@suspended", sourceUser.Suspended);
                Param(update, "@id", mappedId.Value);
                await update.ExecuteNonQueryAsync(ct);
            }
            userIds.Add(sourceUser.Id, mappedId.Value);
            if (await MustChangePasswordAsync(db, transaction, mappedId.Value, ct) &&
                accountsNeedingPasswordReset.All(account => account.Id != mappedId.Value))
                accountsNeedingPasswordReset.Add(new ImportedAccount(mappedId.Value, sourceUser.Email.Trim()));
        }

        foreach (var sourceCourse in package.Courses) {
            var targetCourseId = await FindMappingAsync(db, transaction, package.SourceKey, "course", sourceCourse.Id, ct);
            if (targetCourseId is null) {
                await using var create = new SqlCommand("""
                    INSERT INTO dbo.lms_courses (title, summary, visible, group_mode)
                    OUTPUT INSERTED.id VALUES (@title, @summary, @visible, @groupMode)
                    """, db, transaction);
                Param(create, "@title", sourceCourse.Title.Trim());
                Param(create, "@summary", sourceCourse.Summary.Trim());
                Param(create, "@visible", sourceCourse.Visible);
                Param(create, "@groupMode", sourceCourse.GroupMode);
                targetCourseId = (int)(await create.ExecuteScalarAsync(ct)
                    ?? throw new InvalidOperationException("Imported course insert failed."));
                await SaveMappingAsync(db, transaction, package.SourceKey, "course", sourceCourse.Id, targetCourseId.Value, ct);
                coursesCreated++;
            }
            else {
                await using var update = new SqlCommand(
                    """
                    UPDATE dbo.lms_courses
                    SET title = @title, summary = @summary, visible = @visible, group_mode = @groupMode
                    WHERE id = @id
                    """,
                    db, transaction);
                Param(update, "@title", sourceCourse.Title.Trim());
                Param(update, "@summary", sourceCourse.Summary.Trim());
                Param(update, "@visible", sourceCourse.Visible);
                Param(update, "@groupMode", sourceCourse.GroupMode);
                Param(update, "@id", targetCourseId.Value);
                await update.ExecuteNonQueryAsync(ct);
            }
            courseIds.Add(sourceCourse.Id, targetCourseId.Value);
            foreach (var sourceSection in sourceCourse.Sections) {
                var targetSectionId = await FindMappingAsync(db, transaction, package.SourceKey, "section", sourceSection.Id, ct);
                if (targetSectionId is null) {
                    await using var create = new SqlCommand("""
                        INSERT INTO dbo.lms_sections
                            (course_id, section_number, name, summary, visible, availability_json)
                        OUTPUT INSERTED.id VALUES (@course, @number, @name, @summary, @visible, @availability)
                        """, db, transaction);
                    Param(create, "@course", targetCourseId.Value);
                    Param(create, "@number", sourceSection.Number);
                    Param(create, "@name", sourceSection.Name.Trim());
                    Param(create, "@summary", sourceSection.Summary.Trim());
                    Param(create, "@visible", sourceSection.Visible);
                    AddAvailabilityParam(create, "@availability", sourceSection.Availability);
                    targetSectionId = (int)(await create.ExecuteScalarAsync(ct)
                        ?? throw new InvalidOperationException("Imported section insert failed."));
                    await SaveMappingAsync(db, transaction, package.SourceKey, "section", sourceSection.Id,
                        targetSectionId.Value, ct);
                    sectionsCreated++;
                }
                else {
                    await using var update = new SqlCommand(
                        """
                        UPDATE dbo.lms_sections
                        SET course_id = @course, section_number = @number, name = @name, summary = @summary,
                            visible = @visible, availability_json = @availability
                        WHERE id = @id
                        """,
                        db, transaction);
                    Param(update, "@course", targetCourseId.Value);
                    Param(update, "@number", sourceSection.Number);
                    Param(update, "@name", sourceSection.Name.Trim());
                    Param(update, "@summary", sourceSection.Summary.Trim());
                    Param(update, "@visible", sourceSection.Visible);
                    AddAvailabilityParam(update, "@availability", sourceSection.Availability);
                    Param(update, "@id", targetSectionId.Value);
                    await update.ExecuteNonQueryAsync(ct);
                }
                foreach (var sourceActivity in sourceSection.Activities) {
                    var targetActivityId = await FindMappingAsync(db, transaction, package.SourceKey, "activity",
                        sourceActivity.Id, ct);
                    if (targetActivityId is not null) {
                        await using var update = new SqlCommand(
                            """
                            UPDATE dbo.lms_activities
                            SET section_id = @section, type = @type, title = @title, content = @content,
                                url = @url, source_plugin = @plugin, visible = @visible,
                                availability_json = @availability, group_mode = @groupMode,
                                group_members_only = @membersOnly,
                                grouping_source_key = CASE WHEN @groupingId IS NULL THEN NULL ELSE @source END,
                                grouping_source_id = @groupingId
                            WHERE id = @id
                            """,
                            db, transaction);
                        Param(update, "@section", targetSectionId.Value);
                        Param(update, "@type", sourceActivity.Type);
                        Param(update, "@title", sourceActivity.Title.Trim());
                        Param(update, "@content", sourceActivity.Content);
                        update.Parameters.Add("@url", SqlDbType.NVarChar, 2048).Value =
                            sourceActivity.Type == "url" ? (object)sourceActivity.Url!.Trim() : DBNull.Value;
                        update.Parameters.Add("@plugin", SqlDbType.NVarChar, 100).Value =
                            (object?)sourceActivity.SourcePlugin ?? DBNull.Value;
                        Param(update, "@visible", sourceActivity.Visible);
                        AddAvailabilityParam(update, "@availability", sourceActivity.Availability);
                        Param(update, "@groupMode", sourceActivity.GroupMode);
                        Param(update, "@membersOnly", sourceActivity.GroupMembersOnly);
                        Param(update, "@source", package.SourceKey.ToLowerInvariant());
                        update.Parameters.Add("@groupingId", System.Data.SqlDbType.BigInt).Value =
                            (object?)sourceActivity.GroupingId ?? DBNull.Value;
                        Param(update, "@id", targetActivityId.Value);
                        await update.ExecuteNonQueryAsync(ct);
                        activityIds.Add(sourceActivity.Id, targetActivityId.Value);
                        continue;
                    }
                    var url = sourceActivity.Type == "url" ? sourceActivity.Url!.Trim() : null;
                    await using var create = new SqlCommand("""
                        INSERT INTO dbo.lms_activities
                            (section_id, type, title, content, url, source_plugin, visible, group_mode,
                             group_members_only, grouping_source_key, grouping_source_id, availability_json)
                        OUTPUT INSERTED.id
                        VALUES (@section, @type, @title, @content, @url, @plugin, @visible, @groupMode,
                                @membersOnly, CASE WHEN @groupingId IS NULL THEN NULL ELSE @source END,
                                @groupingId, @availability)
                        """, db, transaction);
                    Param(create, "@section", targetSectionId.Value);
                    Param(create, "@type", sourceActivity.Type);
                    Param(create, "@title", sourceActivity.Title.Trim());
                    Param(create, "@content", sourceActivity.Content);
                    create.Parameters.Add("@url", System.Data.SqlDbType.NVarChar, 2048).Value =
                        (object?)url ?? DBNull.Value;
                    Param(create, "@plugin", (object?)sourceActivity.SourcePlugin ?? DBNull.Value);
                    Param(create, "@visible", sourceActivity.Visible);
                    AddAvailabilityParam(create, "@availability", sourceActivity.Availability);
                    Param(create, "@groupMode", sourceActivity.GroupMode);
                    Param(create, "@membersOnly", sourceActivity.GroupMembersOnly);
                    Param(create, "@source", package.SourceKey.ToLowerInvariant());
                    create.Parameters.Add("@groupingId", System.Data.SqlDbType.BigInt).Value =
                        (object?)sourceActivity.GroupingId ?? DBNull.Value;
                    var activityId = (int)(await create.ExecuteScalarAsync(ct)
                        ?? throw new InvalidOperationException("Imported activity insert failed."));
                    await SaveMappingAsync(db, transaction, package.SourceKey, "activity", sourceActivity.Id, activityId, ct);
                    activityIds.Add(sourceActivity.Id, activityId);
                    activitiesCreated++;
                }
            }

            foreach (var enrolment in sourceCourse.Enrolments) {
                if (!userIds.TryGetValue(enrolment.UserId, out var userId))
                    throw new ArgumentException("Course enrolment refers to a user absent from the import package.");
                await using var enrol = new SqlCommand("""
                    IF NOT EXISTS (SELECT 1 FROM dbo.lms_enrolments WHERE course_id = @course AND user_id = @user)
                    BEGIN
                        INSERT INTO dbo.lms_enrolments (course_id, user_id, role) VALUES (@course, @user, @role);
                        SELECT 1;
                    END
                    ELSE BEGIN
                        UPDATE dbo.lms_enrolments SET role = @role WHERE course_id = @course AND user_id = @user;
                        SELECT 0;
                    END
                    """, db, transaction);
                Param(enrol, "@course", targetCourseId.Value);
                Param(enrol, "@user", userId);
                Param(enrol, "@role", enrolment.Role);
                enrolmentsCreated += Convert.ToInt32(await enrol.ExecuteScalarAsync(ct));
                await using var enrolmentMap = new SqlCommand("""
                    UPDATE dbo.lms_moodle_enrolment_map
                    SET course_id = @course, user_id = @user
                    WHERE source_key = @source AND source_course_id = @sourceCourse AND source_user_id = @sourceUser;
                    IF @@ROWCOUNT = 0
                        INSERT INTO dbo.lms_moodle_enrolment_map
                            (source_key, source_course_id, source_user_id, course_id, user_id)
                        VALUES (@source, @sourceCourse, @sourceUser, @course, @user);
                    """, db, transaction);
                Param(enrolmentMap, "@source", package.SourceKey.ToLowerInvariant());
                Param(enrolmentMap, "@sourceCourse", sourceCourse.Id);
                Param(enrolmentMap, "@sourceUser", enrolment.UserId);
                Param(enrolmentMap, "@course", targetCourseId.Value);
                Param(enrolmentMap, "@user", userId);
                await enrolmentMap.ExecuteNonQueryAsync(ct);
            }
        }

        foreach (var group in package.Groups) {
            var courseId = courseIds[group.CourseId];
            var insertGroup = await ExecuteScalarIntAsync(db, transaction, """
                IF NOT EXISTS (SELECT 1 FROM dbo.lms_moodle_groups
                    WHERE source_key = @source AND source_group_id = @sourceGroup)
                BEGIN
                    INSERT INTO dbo.lms_moodle_groups (source_key, source_group_id, course_id, name, description)
                    VALUES (@source, @sourceGroup, @course, @name, @description);
                    SELECT 1;
                END ELSE BEGIN
                    UPDATE dbo.lms_moodle_groups SET course_id = @course, name = @name, description = @description
                    WHERE source_key = @source AND source_group_id = @sourceGroup;
                    SELECT 1;
                END
                """, command => {
                Param(command, "@source", package.SourceKey.ToLowerInvariant());
                Param(command, "@sourceGroup", group.Id);
                Param(command, "@course", courseId);
                Param(command, "@name", group.Name.Trim());
                Param(command, "@description", group.Description);
            }, ct);
            groupsImported += insertGroup;
            var groupMemberIds = group.MemberUserIds.Select(sourceUserId => userIds[sourceUserId])
                .Distinct().ToArray();
            foreach (var memberUserId in groupMemberIds) {
                await ExecuteScalarIntAsync(db, transaction, """
                    IF NOT EXISTS (SELECT 1 FROM dbo.lms_moodle_group_members
                        WHERE source_key = @source AND source_group_id = @sourceGroup AND user_id = @user)
                    BEGIN
                        INSERT INTO dbo.lms_moodle_group_members (source_key, source_group_id, user_id)
                        VALUES (@source, @sourceGroup, @user);
                        SELECT 1;
                    END ELSE SELECT 0;
                    """, command => {
                    Param(command, "@source", package.SourceKey.ToLowerInvariant());
                    Param(command, "@sourceGroup", group.Id);
                    Param(command, "@user", memberUserId);
                }, ct);
            }
            await AddGroupMembershipDifferenceAsync(db, transaction, package.SourceKey, group.Id,
                groupMemberIds, differences, ct);
        }

        foreach (var grouping in package.Groupings) {
            var courseId = courseIds[grouping.CourseId];
            await using var upsertGrouping = new SqlCommand("""
                UPDATE dbo.lms_moodle_groupings
                SET course_id = @course, name = @name
                WHERE source_key = @source AND source_grouping_id = @grouping;
                IF @@ROWCOUNT = 0
                    INSERT INTO dbo.lms_moodle_groupings (source_key, source_grouping_id, course_id, name)
                    VALUES (@source, @grouping, @course, @name);
                """, db, transaction);
            Param(upsertGrouping, "@source", package.SourceKey.ToLowerInvariant());
            Param(upsertGrouping, "@grouping", grouping.Id);
            Param(upsertGrouping, "@course", courseId);
            Param(upsertGrouping, "@name", grouping.Name.Trim());
            await upsertGrouping.ExecuteNonQueryAsync(ct);

            var groupIds = grouping.GroupIds.ToHashSet();
            foreach (var groupId in groupIds) {
                await using var addGroup = new SqlCommand("""
                    IF NOT EXISTS (SELECT 1 FROM dbo.lms_moodle_grouping_groups
                        WHERE source_key = @source AND source_grouping_id = @grouping AND source_group_id = @group)
                        INSERT INTO dbo.lms_moodle_grouping_groups (source_key, source_grouping_id, source_group_id)
                        VALUES (@source, @grouping, @group)
                    """, db, transaction);
                Param(addGroup, "@source", package.SourceKey.ToLowerInvariant());
                Param(addGroup, "@grouping", grouping.Id);
                Param(addGroup, "@group", groupId);
                await addGroup.ExecuteNonQueryAsync(ct);
            }
            await AddGroupingMembershipDifferenceAsync(db, transaction, package.SourceKey, grouping.Id,
                groupIds, differences, ct);
        }

        foreach (var completion in package.Completions) {
            var courseId = courseIds[completion.CourseId];
            var userId = userIds[completion.UserId];
            var activitySourceId = completion.ActivityId ?? 0;
            int? activityId = completion.ActivityId is null ? null : activityIds[completion.ActivityId.Value];
            completionsImported += await ExecuteScalarIntAsync(db, transaction, """
                UPDATE dbo.lms_moodle_completions
                SET course_id = @course, activity_id = @activity, user_id = @user,
                    completion_state = @state, time_modified = @modified, time_completed = @completed
                WHERE source_key = @source AND source_course_id = @sourceCourse
                    AND source_user_id = @sourceUser AND source_activity_id = @sourceActivity;
                IF @@ROWCOUNT = 0 BEGIN
                    INSERT INTO dbo.lms_moodle_completions
                        (source_key, source_course_id, source_user_id, source_activity_id,
                         course_id, activity_id, user_id, completion_state, time_modified, time_completed)
                    VALUES (@source, @sourceCourse, @sourceUser, @sourceActivity,
                         @course, @activity, @user, @state, @modified, @completed);
                    SELECT 1;
                END ELSE SELECT 1;
                """, command => {
                Param(command, "@source", package.SourceKey.ToLowerInvariant());
                Param(command, "@sourceCourse", completion.CourseId);
                Param(command, "@sourceUser", completion.UserId);
                Param(command, "@sourceActivity", activitySourceId);
                Param(command, "@course", courseId);
                command.Parameters.Add("@activity", SqlDbType.Int).Value = (object?)activityId ?? DBNull.Value;
                Param(command, "@user", userId);
                Param(command, "@state", completion.State);
                Param(command, "@modified", UnixTime(completion.TimeModified));
                command.Parameters.Add("@completed", SqlDbType.DateTime2).Value =
                    completion.TimeCompleted is long completed ? UnixTime(completed) : DBNull.Value;
            }, ct);
        }

        foreach (var grade in package.Grades) {
            var courseId = courseIds[grade.CourseId];
            var userId = userIds[grade.UserId];
            var activityId = grade.ActivityId is long sourceActivityId ? activityIds[sourceActivityId] : (int?)null;
            gradesImported += await ExecuteScalarIntAsync(db, transaction, """
                UPDATE dbo.lms_moodle_grades
                SET source_item_id = @sourceItem, course_id = @course, activity_id = @activity,
                    user_id = @user, item_type = @itemType,
                    item_module = @itemModule, item_name = @itemName, raw_grade = @raw, raw_grade_min = @rawMin,
                    raw_grade_max = @rawMax, final_grade = @final, feedback = @feedback,
                    time_modified = @modified, grade_hidden = @gradeHidden, item_hidden = @itemHidden
                WHERE source_key = @source AND source_grade_id = @grade;
                IF @@ROWCOUNT = 0 BEGIN
                    INSERT INTO dbo.lms_moodle_grades
                        (source_key, source_grade_id, source_item_id, course_id, activity_id, user_id, item_type, item_module,
                         item_name, raw_grade, raw_grade_min, raw_grade_max, final_grade, feedback, time_modified,
                         grade_hidden, item_hidden)
                    VALUES (@source, @grade, @sourceItem, @course, @activity, @user, @itemType, @itemModule,
                         @itemName, @raw, @rawMin, @rawMax, @final, @feedback, @modified, @gradeHidden, @itemHidden);
                    SELECT 1;
                END ELSE SELECT 1;
                """, command => {
                Param(command, "@source", package.SourceKey.ToLowerInvariant());
                Param(command, "@grade", grade.Id);
                command.Parameters.Add("@sourceItem", SqlDbType.BigInt).Value =
                    (object?)grade.SourceItemId ?? DBNull.Value;
                Param(command, "@course", courseId);
                command.Parameters.Add("@activity", SqlDbType.Int).Value = (object?)activityId ?? DBNull.Value;
                Param(command, "@user", userId);
                Param(command, "@itemType", grade.ItemType);
                command.Parameters.Add("@itemModule", SqlDbType.NVarChar, 30).Value =
                    (object?)grade.ItemModule ?? DBNull.Value;
                command.Parameters.Add("@itemName", SqlDbType.NVarChar, 1333).Value =
                    (object?)grade.ItemName ?? DBNull.Value;
                command.Parameters.Add("@raw", SqlDbType.Decimal).Value = (object?)grade.RawGrade ?? DBNull.Value;
                command.Parameters["@raw"].Precision = 18;
                command.Parameters["@raw"].Scale = 5;
                command.Parameters.Add("@rawMin", SqlDbType.Decimal).Value = grade.RawGradeMin;
                command.Parameters["@rawMin"].Precision = 18;
                command.Parameters["@rawMin"].Scale = 5;
                command.Parameters.Add("@rawMax", SqlDbType.Decimal).Value = grade.RawGradeMax;
                command.Parameters["@rawMax"].Precision = 18;
                command.Parameters["@rawMax"].Scale = 5;
                command.Parameters.Add("@final", SqlDbType.Decimal).Value = (object?)grade.FinalGrade ?? DBNull.Value;
                command.Parameters["@final"].Precision = 18;
                command.Parameters["@final"].Scale = 5;
                Param(command, "@feedback", grade.Feedback);
                Param(command, "@modified", UnixTime(grade.TimeModified));
                Param(command, "@gradeHidden", grade.GradeHidden);
                Param(command, "@itemHidden", grade.ItemHidden);
            }, ct);
        }

        foreach (var message in package.Messages) {
            messagesImported += await ExecuteScalarIntAsync(db, transaction, """
                UPDATE dbo.lms_moodle_messages
                SET conversation_source_id = @conversation, sender_id = @sender,
                    subject = @subject, body = @body, sent_at = @sent
                WHERE source_key = @source AND source_message_id = @message;
                IF @@ROWCOUNT = 0 BEGIN
                    INSERT INTO dbo.lms_moodle_messages
                        (source_key, source_message_id, conversation_source_id, sender_id, subject, body, sent_at)
                    VALUES (@source, @message, @conversation, @sender, @subject, @body, @sent);
                    SELECT 1;
                END ELSE SELECT 1;
                """, command => {
                Param(command, "@source", package.SourceKey.ToLowerInvariant());
                Param(command, "@message", message.Id);
                Param(command, "@conversation", message.ConversationId);
                Param(command, "@sender", userIds[message.SenderId]);
                Param(command, "@subject", message.Subject);
                Param(command, "@body", message.Body);
                Param(command, "@sent", UnixTime(message.TimeCreated));
            }, ct);
            var messageParticipants = message.Participants?.ToDictionary(participant => participant.UserId) ??
                message.ParticipantIds.Append(message.SenderId).Distinct()
                    .ToDictionary(userId => userId,
                        userId => new MoodleImportParticipant(userId, message.TimeCreated));
            foreach (var participantId in message.ParticipantIds) {
                messageParticipants.TryAdd(participantId, new MoodleImportParticipant(participantId, message.TimeCreated));
            }
            messageParticipants.TryAdd(message.SenderId,
                new MoodleImportParticipant(message.SenderId, message.TimeCreated));
            var hasParticipantJoinTimes = message.Participants is not null;
            foreach (var participant in messageParticipants.Values) {
                await ExecuteScalarIntAsync(db, transaction, """
                    IF NOT EXISTS (SELECT 1 FROM dbo.lms_moodle_message_participants
                        WHERE source_key = @source AND conversation_source_id = @conversation AND user_id = @user)
                    BEGIN
                        INSERT INTO dbo.lms_moodle_message_participants
                            (source_key, conversation_source_id, user_id, joined_at)
                        VALUES (@source, @conversation, @user, @joined);
                        SELECT 1;
                    END ELSE IF @hasJoinTime = 1 BEGIN
                        UPDATE dbo.lms_moodle_message_participants SET joined_at = @joined
                        WHERE source_key = @source AND conversation_source_id = @conversation AND user_id = @user;
                        SELECT 0;
                    END ELSE SELECT 0;
                    """, command => {
                    Param(command, "@source", package.SourceKey.ToLowerInvariant());
                    Param(command, "@conversation", message.ConversationId);
                    Param(command, "@user", userIds[participant.UserId]);
                    Param(command, "@joined", UnixTime(participant.TimeCreated));
                    Param(command, "@hasJoinTime", hasParticipantJoinTimes);
                }, ct);
            }
            if (message.DeletedForUserIds is not null) {
                var deletedUserIds = message.DeletedForUserIds.Select(sourceUserId => userIds[sourceUserId])
                    .Distinct().ToArray();
                foreach (var deletedUserId in deletedUserIds) {
                    await ExecuteScalarIntAsync(db, transaction, """
                        IF NOT EXISTS (SELECT 1 FROM dbo.lms_moodle_message_deletions
                            WHERE source_key = @source AND source_message_id = @message AND user_id = @user)
                        BEGIN
                            INSERT INTO dbo.lms_moodle_message_deletions (source_key, source_message_id, user_id)
                            VALUES (@source, @message, @user);
                            SELECT 1;
                        END ELSE SELECT 0;
                        """, command => {
                        Param(command, "@source", package.SourceKey.ToLowerInvariant());
                        Param(command, "@message", message.Id);
                        Param(command, "@user", deletedUserId);
                    }, ct);
                }
            }
            if (message.ReadByUsers is not null) {
                foreach (var read in message.ReadByUsers) {
                    await ExecuteScalarIntAsync(db, transaction, """
                        UPDATE dbo.lms_moodle_message_reads
                        SET read_at = @readAt
                        WHERE source_key = @source AND source_message_id = @message AND user_id = @user;
                        IF @@ROWCOUNT = 0 BEGIN
                            INSERT INTO dbo.lms_moodle_message_reads
                                (source_key, source_message_id, user_id, read_at)
                            VALUES (@source, @message, @user, @readAt);
                            SELECT 1;
                        END ELSE SELECT 1;
                        """, command => {
                        Param(command, "@source", package.SourceKey.ToLowerInvariant());
                        Param(command, "@message", message.Id);
                        Param(command, "@user", userIds[read.UserId]);
                        Param(command, "@readAt", UnixTime(read.TimeCreated));
                    }, ct);
                }
            }
        }

        foreach (var notification in package.Notifications) {
            notificationsImported += await ExecuteScalarIntAsync(db, transaction, """
                UPDATE dbo.lms_moodle_notifications
                SET recipient_id = @recipient, sender_id = @sender, subject = @subject, body = @body,
                    component = @component, event_type = @eventType, context_url_name = @contextUrlName,
                    sent_at = @sent, read_at = @read
                WHERE source_key = @source AND source_notification_id = @notification;
                IF @@ROWCOUNT = 0 BEGIN
                    INSERT INTO dbo.lms_moodle_notifications
                        (source_key, source_notification_id, recipient_id, sender_id, subject, body,
                         component, event_type, context_url_name, sent_at, read_at)
                    VALUES (@source, @notification, @recipient, @sender, @subject, @body,
                         @component, @eventType, @contextUrlName, @sent, @read);
                    SELECT 1;
                END ELSE SELECT 1;
                """, command => {
                Param(command, "@source", package.SourceKey.ToLowerInvariant());
                Param(command, "@notification", notification.Id);
                Param(command, "@recipient", userIds[notification.RecipientId]);
                command.Parameters.Add("@sender", SqlDbType.Int).Value =
                    notification.SenderId is long senderId ? userIds[senderId] : DBNull.Value;
                Param(command, "@subject", notification.Subject);
                Param(command, "@body", notification.Body);
                Param(command, "@component", notification.Component);
                Param(command, "@eventType", notification.EventType);
                Param(command, "@contextUrlName", notification.ContextUrlName);
                Param(command, "@sent", UnixTime(notification.TimeCreated));
                command.Parameters.Add("@read", SqlDbType.DateTime2).Value =
                    notification.TimeRead is long read ? UnixTime(read) : DBNull.Value;
            }, ct);
        }

        foreach (var attempt in package.QuizAttempts) {
            var responseJson = JsonSerializer.Serialize(attempt.Responses);
            quizAttemptsImported += await ExecuteScalarIntAsync(db, transaction, """
                UPDATE dbo.lms_moodle_quiz_attempt_history
                SET activity_id = @activity, user_id = @user, attempt_number = @attemptNumber,
                    state = @state, grade = @grade, started_at = @started, finished_at = @finished,
                    responses_json = @responses
                WHERE source_key = @source AND source_attempt_id = @attemptId;
                IF @@ROWCOUNT = 0 BEGIN
                    INSERT INTO dbo.lms_moodle_quiz_attempt_history
                        (source_key, source_attempt_id, activity_id, user_id, attempt_number,
                         state, grade, started_at, finished_at, responses_json)
                    VALUES (@source, @attemptId, @activity, @user, @attemptNumber,
                         @state, @grade, @started, @finished, @responses);
                    SELECT 1;
                END ELSE SELECT 1;
                """, command => {
                Param(command, "@source", package.SourceKey.ToLowerInvariant());
                Param(command, "@attemptId", attempt.Id);
                Param(command, "@activity", activityIds[attempt.ActivityId]);
                Param(command, "@user", userIds[attempt.UserId]);
                Param(command, "@attemptNumber", attempt.AttemptNumber);
                Param(command, "@state", attempt.State);
                command.Parameters.Add("@grade", SqlDbType.Decimal).Value =
                    (object?)attempt.Grade ?? DBNull.Value;
                command.Parameters["@grade"].Precision = 5;
                command.Parameters["@grade"].Scale = 2;
                Param(command, "@started", UnixTime(attempt.StartedAt));
                command.Parameters.Add("@finished", SqlDbType.DateTime2).Value =
                    attempt.FinishedAt is long finished ? UnixTime(finished) : DBNull.Value;
                Param(command, "@responses", responseJson);
            }, ct);
        }

        foreach (var discussion in package.ForumDiscussions) {
            var posts = discussion.Posts.Select(post => post with { UserId = userIds[post.UserId] }).ToArray();
            forumDiscussionsImported += await ExecuteScalarIntAsync(db, transaction, """
                UPDATE dbo.lms_moodle_forum_discussion_history
                SET activity_id = @activity, user_id = @user, title = @title,
                    created_at = @created, posts_json = @posts
                WHERE source_key = @source AND source_discussion_id = @discussionId;
                IF @@ROWCOUNT = 0 BEGIN
                    INSERT INTO dbo.lms_moodle_forum_discussion_history
                        (source_key, source_discussion_id, activity_id, user_id, title, created_at, posts_json)
                    VALUES (@source, @discussionId, @activity, @user, @title, @created, @posts);
                    SELECT 1;
                END ELSE SELECT 1;
                """, command => {
                Param(command, "@source", package.SourceKey.ToLowerInvariant());
                Param(command, "@discussionId", discussion.Id);
                Param(command, "@activity", activityIds[discussion.ActivityId]);
                Param(command, "@user", userIds[discussion.UserId]);
                Param(command, "@title", discussion.Title);
                Param(command, "@created", UnixTime(discussion.CreatedAt));
                Param(command, "@posts", JsonSerializer.Serialize(posts));
            }, ct);
        }

        foreach (var file in package.Files) {
            var bytes = Convert.FromBase64String(file.ContentBase64);
            var activityId = file.ActivityId is long sourceActivityId ? activityIds[sourceActivityId] : (int?)null;
            var uploaderId = file.UserId is long sourceUserId ? userIds[sourceUserId] : (int?)null;
            if (file.IsPrivate) {
                if (uploaderId is not int ownerId)
                    throw new InvalidOperationException("Validated private file has no mapped owner.");
                filesImported += await ExecuteScalarIntAsync(db, transaction, """
                    UPDATE dbo.lms_moodle_private_files
                    SET owner_user_id = @owner, file_name = @name, content_type = @type, file_size = @size,
                        content = @content, component = @component, file_area = @fileArea,
                        item_id = @item, area_path = @path, created_at = @created
                    WHERE source_key = @source AND source_file_id = @sourceFile;
                    IF @@ROWCOUNT = 0 BEGIN
                        INSERT INTO dbo.lms_moodle_private_files
                            (id, owner_user_id, file_name, content_type, file_size, content,
                             source_key, source_file_id, component, file_area, item_id, area_path, created_at)
                        VALUES
                            (@id, @owner, @name, @type, @size, @content,
                             @source, @sourceFile, @component, @fileArea, @item, @path, @created);
                        SELECT 1;
                    END ELSE SELECT 1;
                    """, command => {
                    Param(command, "@id", Guid.NewGuid());
                    Param(command, "@owner", ownerId);
                    Param(command, "@name", file.FileName);
                    Param(command, "@type", file.ContentType);
                    Param(command, "@size", bytes.LongLength);
                    command.Parameters.Add("@content", SqlDbType.VarBinary, -1).Value = bytes;
                    Param(command, "@source", package.SourceKey.ToLowerInvariant());
                    Param(command, "@sourceFile", file.Id);
                    Param(command, "@component", file.Component);
                    Param(command, "@fileArea", file.FileArea);
                    Param(command, "@item", file.ItemId);
                    Param(command, "@path", file.FilePath);
                    Param(command, "@created", UnixTime(file.TimeCreated));
                }, ct);
                continue;
            }

            var targetCourseId = courseIds[file.CourseId!.Value];
            filesImported += await ExecuteScalarIntAsync(db, transaction, """
                UPDATE dbo.lms_files
                SET course_id = @course, uploader_id = @uploader, file_name = @name, content_type = @type,
                    file_size = @size, content = @content, component = @component, file_area = @fileArea,
                    item_id = @item, area_path = @path, activity_id = @activity, created_at = @created
                WHERE source_key = @source AND source_file_id = @sourceFile;
                IF @@ROWCOUNT = 0 BEGIN
                    INSERT INTO dbo.lms_files
                        (id, course_id, uploader_id, file_name, content_type, file_size, content,
                         source_key, source_file_id, component, file_area, item_id, area_path, activity_id, created_at)
                    VALUES
                        (@id, @course, @uploader, @name, @type, @size, @content,
                         @source, @sourceFile, @component, @fileArea, @item, @path, @activity, @created);
                    SELECT 1;
                END ELSE SELECT 1;
                """, command => {
                Param(command, "@id", Guid.NewGuid());
                Param(command, "@course", targetCourseId);
                command.Parameters.Add("@uploader", SqlDbType.Int).Value = (object?)uploaderId ?? DBNull.Value;
                Param(command, "@name", file.FileName);
                Param(command, "@type", file.ContentType);
                Param(command, "@size", bytes.LongLength);
                command.Parameters.Add("@content", SqlDbType.VarBinary, -1).Value = bytes;
                Param(command, "@source", package.SourceKey.ToLowerInvariant());
                Param(command, "@sourceFile", file.Id);
                Param(command, "@component", file.Component);
                Param(command, "@fileArea", file.FileArea);
                Param(command, "@item", file.ItemId);
                Param(command, "@path", file.FilePath);
                command.Parameters.Add("@activity", SqlDbType.Int).Value = (object?)activityId ?? DBNull.Value;
                Param(command, "@created", UnixTime(file.TimeCreated));
            }, ct);
        }

        await transaction.CommitAsync(ct);
        return new MoodleImportResult(usersCreated, coursesCreated, sectionsCreated, activitiesCreated, enrolmentsCreated,
            package.UnsupportedModules.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            accountsNeedingPasswordReset.DistinctBy(account => account.Id).ToArray(), filesImported, gradesImported,
            messagesImported, groupsImported, completionsImported, package.SkippedFiles,
            package.SkippedHistoryRecords, notificationsImported, differences, quizAttemptsImported,
            forumDiscussionsImported);
    }

    private static async Task AddMappedEntityDifferencesAsync(SqlConnection db, SqlTransaction transaction,
        MoodleImportPackage package, List<MoodleImportDifference> differences, CancellationToken ct) {
        var sourceKey = package.SourceKey.ToLowerInvariant();
        var entityIds = new (string Name, string Type, long[] Ids)[] {
            ("users", "user", package.Users.Select(item => item.Id).ToArray()),
            ("courses", "course", package.Courses.Select(item => item.Id).ToArray()),
            ("sections", "section", package.Courses.SelectMany(course => course.Sections)
                .Select(item => item.Id).ToArray()),
            ("activities", "activity", package.Courses.SelectMany(course => course.Sections)
                .SelectMany(section => section.Activities).Select(item => item.Id).ToArray()),
        };
        foreach (var (name, type, ids) in entityIds) {
            await using var command = new SqlCommand("""
                SELECT COUNT(*) FROM dbo.lms_moodle_import_map mapped
                WHERE mapped.source_key = @source AND mapped.entity_type = @type
                    AND NOT EXISTS (SELECT 1 FROM OPENJSON(@ids) sourceId
                        WHERE TRY_CONVERT(BIGINT, sourceId.[value]) = mapped.source_id)
                """, db, transaction);
            Param(command, "@source", sourceKey);
            Param(command, "@type", type);
            Param(command, "@ids", JsonSerializer.Serialize(ids));
            var missing = Convert.ToInt32(await command.ExecuteScalarAsync(ct));
            if (missing > 0) differences.Add(new MoodleImportDifference(name, missing));
        }
    }

    private static async Task AddGroupEntityDifferencesAsync(SqlConnection db, SqlTransaction transaction,
        MoodleImportPackage package, List<MoodleImportDifference> differences, CancellationToken ct) {
        var source = package.SourceKey.ToLowerInvariant();
        var groupIds = package.Groups.Select(group => group.Id).ToArray();
        var groupingIds = package.Groupings.Select(grouping => grouping.Id).ToArray();
        await AddMissingDifferenceAsync(db, transaction, """
            SELECT COUNT(*) FROM dbo.lms_moodle_groups item
            WHERE item.source_key = @source AND NOT EXISTS (
                SELECT 1 FROM OPENJSON(@ids) sourceId
                WHERE TRY_CONVERT(BIGINT, sourceId.[value]) = item.source_group_id)
            """, "groups", source, groupIds, differences, ct);
        await AddMissingDifferenceAsync(db, transaction, """
            SELECT COUNT(*) FROM dbo.lms_moodle_groupings item
            WHERE item.source_key = @source AND NOT EXISTS (
                SELECT 1 FROM OPENJSON(@ids) sourceId
                WHERE TRY_CONVERT(BIGINT, sourceId.[value]) = item.source_grouping_id)
            """, "groupings", source, groupingIds, differences, ct);
    }

    private static async Task AddEnrolmentDifferencesAsync(SqlConnection db, SqlTransaction transaction,
        MoodleImportPackage package, List<MoodleImportDifference> differences, CancellationToken ct) {
        var currentEnrolments = package.Courses.SelectMany(course => course.Enrolments.Select(enrolment =>
            new { CourseId = course.Id, UserId = enrolment.UserId })).ToArray();
        await using var command = new SqlCommand("""
            SELECT COUNT(*) FROM dbo.lms_moodle_enrolment_map existing
            WHERE existing.source_key = @source AND NOT EXISTS (
                SELECT 1 FROM OPENJSON(@enrolments) WITH (
                    courseId BIGINT '$.CourseId', userId BIGINT '$.UserId') currentEnrolment
                WHERE currentEnrolment.courseId = existing.source_course_id
                    AND currentEnrolment.userId = existing.source_user_id)
            """, db, transaction);
        Param(command, "@source", package.SourceKey.ToLowerInvariant());
        Param(command, "@enrolments", JsonSerializer.Serialize(currentEnrolments));
        var missing = Convert.ToInt32(await command.ExecuteScalarAsync(ct));
        if (missing > 0) differences.Add(new MoodleImportDifference("enrolments", missing));
    }

    private static async Task AddActivityHistoryDifferencesAsync(SqlConnection db, SqlTransaction transaction,
        MoodleImportPackage package, List<MoodleImportDifference> differences, CancellationToken ct) {
        var source = package.SourceKey.ToLowerInvariant();
        await AddMissingDifferenceAsync(db, transaction, """
            SELECT COUNT(*) FROM dbo.lms_moodle_grades item
            WHERE item.source_key = @source AND NOT EXISTS (
                SELECT 1 FROM OPENJSON(@ids) sourceId
                WHERE TRY_CONVERT(BIGINT, sourceId.[value]) = item.source_grade_id)
            """, "grades", source, package.Grades.Select(item => item.Id).ToArray(), differences, ct);
        await AddMissingDifferenceAsync(db, transaction, """
            SELECT COUNT(*) FROM dbo.lms_moodle_messages item
            WHERE item.source_key = @source AND NOT EXISTS (
                SELECT 1 FROM OPENJSON(@ids) sourceId
                WHERE TRY_CONVERT(BIGINT, sourceId.[value]) = item.source_message_id)
            """, "messages", source, package.Messages.Select(item => item.Id).ToArray(), differences, ct);
        await AddMissingDifferenceAsync(db, transaction, """
            SELECT COUNT(*) FROM dbo.lms_moodle_notifications item
            WHERE item.source_key = @source AND NOT EXISTS (
                SELECT 1 FROM OPENJSON(@ids) sourceId
                WHERE TRY_CONVERT(BIGINT, sourceId.[value]) = item.source_notification_id)
            """, "notifications", source, package.Notifications.Select(item => item.Id).ToArray(),
            differences, ct);
        await AddMissingDifferenceAsync(db, transaction, """
            SELECT COUNT(*) FROM dbo.lms_moodle_quiz_attempt_history item
            WHERE item.source_key = @source AND NOT EXISTS (
                SELECT 1 FROM OPENJSON(@ids) sourceId
                WHERE TRY_CONVERT(BIGINT, sourceId.[value]) = item.source_attempt_id)
            """, "quiz-attempts", source, package.QuizAttempts.Select(item => item.Id).ToArray(),
            differences, ct);
        await AddMissingDifferenceAsync(db, transaction, """
            SELECT COUNT(*) FROM dbo.lms_moodle_forum_discussion_history item
            WHERE item.source_key = @source AND NOT EXISTS (
                SELECT 1 FROM OPENJSON(@ids) sourceId
                WHERE TRY_CONVERT(BIGINT, sourceId.[value]) = item.source_discussion_id)
            """, "forum-discussions", source, package.ForumDiscussions.Select(item => item.Id).ToArray(),
            differences, ct);
        var completions = package.Completions.Select(item => new {
            CourseId = item.CourseId, UserId = item.UserId, ActivityId = item.ActivityId ?? 0,
        }).ToArray();
        await using (var command = new SqlCommand("""
            SELECT COUNT(*) FROM dbo.lms_moodle_completions existing
            WHERE existing.source_key = @source AND NOT EXISTS (
                SELECT 1 FROM OPENJSON(@items) WITH (
                    courseId BIGINT '$.CourseId', userId BIGINT '$.UserId', activityId BIGINT '$.ActivityId') currentItem
                WHERE currentItem.courseId = existing.source_course_id
                    AND currentItem.userId = existing.source_user_id
                    AND currentItem.activityId = existing.source_activity_id)
            """, db, transaction)) {
            Param(command, "@source", source);
            Param(command, "@items", JsonSerializer.Serialize(completions));
            var missing = Convert.ToInt32(await command.ExecuteScalarAsync(ct));
            if (missing > 0) differences.Add(new MoodleImportDifference("completions", missing));
        }
        await using (var command = new SqlCommand("""
            SELECT COUNT(*) FROM (
                SELECT storedFile.source_file_id
                FROM dbo.lms_files storedFile
                WHERE storedFile.source_key = @source AND storedFile.source_file_id IS NOT NULL
                UNION ALL
                SELECT storedFile.source_file_id
                FROM dbo.lms_moodle_private_files storedFile
                WHERE storedFile.source_key = @source
            ) existing
            WHERE NOT EXISTS (SELECT 1 FROM OPENJSON(@ids) sourceId
                WHERE TRY_CONVERT(BIGINT, sourceId.[value]) = existing.source_file_id)
            """, db, transaction)) {
            Param(command, "@source", source);
            Param(command, "@ids", JsonSerializer.Serialize(package.Files.Select(item => item.Id).ToArray()));
            var missing = Convert.ToInt32(await command.ExecuteScalarAsync(ct));
            if (missing > 0) differences.Add(new MoodleImportDifference("files", missing));
        }
    }

    private static async Task AddGroupMembershipDifferenceAsync(SqlConnection db, SqlTransaction transaction,
        string sourceKey, long sourceGroupId, int[] memberIds, List<MoodleImportDifference> differences,
        CancellationToken ct) {
        await using var command = new SqlCommand("""
            SELECT COUNT(*) FROM dbo.lms_moodle_group_members member
            WHERE member.source_key = @source AND member.source_group_id = @group
                AND NOT EXISTS (SELECT 1 FROM OPENJSON(@members) currentMember
                    WHERE TRY_CONVERT(INT, currentMember.[value]) = member.user_id)
            """, db, transaction);
        Param(command, "@source", sourceKey.ToLowerInvariant());
        Param(command, "@group", sourceGroupId);
        Param(command, "@members", JsonSerializer.Serialize(memberIds));
        var missing = Convert.ToInt32(await command.ExecuteScalarAsync(ct));
        if (missing > 0) differences.Add(new MoodleImportDifference($"group-members:{sourceGroupId}", missing));
    }

    private static async Task AddGroupingMembershipDifferenceAsync(SqlConnection db, SqlTransaction transaction,
        string sourceKey, long sourceGroupingId, HashSet<long> groupIds,
        List<MoodleImportDifference> differences, CancellationToken ct) {
        await using var command = new SqlCommand("""
            SELECT COUNT(*) FROM dbo.lms_moodle_grouping_groups member
            WHERE member.source_key = @source AND member.source_grouping_id = @grouping
                AND NOT EXISTS (SELECT 1 FROM OPENJSON(@groups) currentGroup
                    WHERE TRY_CONVERT(BIGINT, currentGroup.[value]) = member.source_group_id)
            """, db, transaction);
        Param(command, "@source", sourceKey.ToLowerInvariant());
        Param(command, "@grouping", sourceGroupingId);
        Param(command, "@groups", JsonSerializer.Serialize(groupIds));
        var missing = Convert.ToInt32(await command.ExecuteScalarAsync(ct));
        if (missing > 0) differences.Add(new MoodleImportDifference($"grouping-members:{sourceGroupingId}", missing));
    }

    private static async Task AddMissingDifferenceAsync(SqlConnection db, SqlTransaction transaction, string sql,
        string entity, string sourceKey, long[] ids, List<MoodleImportDifference> differences, CancellationToken ct) {
        await using var command = new SqlCommand(sql, db, transaction);
        Param(command, "@source", sourceKey);
        Param(command, "@ids", JsonSerializer.Serialize(ids));
        var missing = Convert.ToInt32(await command.ExecuteScalarAsync(ct));
        if (missing > 0) differences.Add(new MoodleImportDifference(entity, missing));
    }

    private SqlConnection Connect() {
        var value = configuration.GetConnectionString("Moodle")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Moodle.");
        var settings = new SqlConnectionStringBuilder(value);
        if (string.IsNullOrWhiteSpace(settings.InitialCatalog))
            throw new InvalidOperationException("SQL Server connection must specify Database.");
        return new SqlConnection(settings.ConnectionString);
    }

    private static void Validate(MoodleImportPackage package) {
        if (package is null || !Regex.IsMatch(package.SourceKey ?? "", "^[a-fA-F0-9]{64}$") ||
            package.Users is null || package.Courses is null || package.UnsupportedModules is null ||
            package.Groups is null || package.Groupings is null || package.Completions is null || package.Grades is null ||
            package.Messages is null || package.Notifications is null || package.Files is null ||
            package.QuizAttempts is null || package.ForumDiscussions is null ||
            package.SkippedFiles < 0 ||
            package.SkippedHistoryRecords < 0 ||
            package.Users.Count > 100_000 || package.Courses.Count > 10_000 || package.Groups.Count > 100_000 ||
            package.Groupings.Count > 100_000 ||
            package.Completions.Count > 1_000_000 || package.Grades.Count > 1_000_000 ||
            package.Messages.Count > 500_000 || package.Notifications.Count > 50_000 || package.Files.Count > 100_000 ||
            package.QuizAttempts.Count > 500_000 || package.ForumDiscussions.Count > 500_000)
            throw new ArgumentException("Import package must contain a SHA-256 source key and supported user/course counts.");
        if (package.Users.Any(user => user is null || user.Id <= 0 || !IsEmail(user.Email) ||
            string.IsNullOrWhiteSpace(user.DisplayName) || user.DisplayName.Length > 200))
            throw new ArgumentException("Import users need positive source IDs, valid email addresses, and display names.");
        if (package.Users.Select(user => user.Id).Distinct().Count() != package.Users.Count)
            throw new ArgumentException("Import user source IDs must be unique.");
        if (package.Users.Select(user => user.Email.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() !=
            package.Users.Count)
            throw new ArgumentException("Import user email addresses must be unique.");
        if (package.Courses.Any(course => course is null || course.Id <= 0 || string.IsNullOrWhiteSpace(course.Title) ||
            course.Title.Length > 255 || course.Summary is null || course.Summary.Length > 2000 ||
            course.Enrolments is null || course.Sections is null || course.GroupMode is < 0 or > 2))
            throw new ArgumentException("Import courses need positive source IDs, titles, enrolments, and sections.");
        if (package.Courses.Select(course => course.Id).Distinct().Count() != package.Courses.Count)
            throw new ArgumentException("Import course source IDs must be unique.");
        foreach (var course in package.Courses) {
            if (course.Enrolments.Any(enrolment => enrolment is null || enrolment.UserId <= 0 ||
                enrolment.Role is not ("teacher" or "student")))
                throw new ArgumentException("Course enrolments must reference users with teacher or student roles.");
            if (course.Sections.Any(section => section is null || section.Id <= 0 || section.Number is < 0 or > 999 ||
                    string.IsNullOrWhiteSpace(section.Name) || section.Name.Length > 255 ||
                    section.Summary is null || section.Summary.Length > 2000 || section.Activities is null ||
                    !ValidAvailability(section.Availability)))
                throw new ArgumentException("Import sections need unique positive IDs, valid numbers, names, and activities.");
            foreach (var activity in course.Sections.SelectMany(section => section.Activities)) {
                if (activity is null || activity.Id <= 0 || string.IsNullOrWhiteSpace(activity.Title) ||
                    activity.Title.Length > 255 || activity.Content is null || activity.Content.Length > 100_000 ||
                    activity.GroupMode is < 0 or > 2 || activity.GroupingId is <= 0 ||
                    !ValidAvailability(activity.Availability) ||
                    activity.Type is not ("page" or "url" or "assignment" or "quiz" or "forum" or "choice" or "glossary" or "legacy"))
                    throw new ArgumentException("Imported activity type, title, or content is invalid.");
                if (activity.Type == "legacy" && (string.IsNullOrWhiteSpace(activity.SourcePlugin) ||
                    activity.SourcePlugin.Length > 100 || !Regex.IsMatch(activity.SourcePlugin, "^[a-z][a-z0-9_]*$")))
                    throw new ArgumentException("Legacy activities must include a valid Moodle module name.");
                if (activity.Type == "url" && (!Uri.TryCreate(activity.Url, UriKind.Absolute, out var uri) ||
                    uri.Scheme is not ("http" or "https") || activity.Url!.Length > 2048))
                    throw new ArgumentException("Imported URLs must use HTTP or HTTPS and be no longer than 2048 characters.");
            }
        }
        var allSections = package.Courses.SelectMany(course => course.Sections).ToArray();
        if (allSections.Select(section => section.Id).Distinct().Count() != allSections.Length)
            throw new ArgumentException("Import section source IDs must be unique across the package.");
        var allActivities = allSections.SelectMany(section => section.Activities).ToArray();
        if (allActivities.Select(activity => activity.Id).Distinct().Count() != allActivities.Length)
            throw new ArgumentException("Import activity source IDs must be unique across the package.");
        var activitiesById = package.Courses.SelectMany(course => course.Sections.SelectMany(section =>
            section.Activities.Select(activity => (Activity: activity, CourseId: course.Id))))
            .ToDictionary(item => item.Activity.Id);
        var users = package.Users.Select(user => user.Id).ToHashSet();
        var courses = package.Courses.Select(course => course.Id).ToHashSet();
        var activitiesByCourse = package.Courses.SelectMany(course => course.Sections
            .SelectMany(section => section.Activities.Select(activity => (CourseId: course.Id, ActivityId: activity.Id))))
            .ToHashSet();
        if (package.QuizAttempts.Any(attempt => attempt is null || attempt.Id <= 0 ||
            !users.Contains(attempt.UserId) || !activitiesById.TryGetValue(attempt.ActivityId, out var quiz) ||
            quiz.CourseId != attempt.CourseId || quiz.Activity.Type != "quiz" ||
            attempt.AttemptNumber is < 0 or > 255 || string.IsNullOrWhiteSpace(attempt.State) ||
            attempt.State.Length > 30 || attempt.StartedAt is < 0 or > 253402300799 ||
            attempt.FinishedAt is < 0 or > 253402300799 || attempt.Grade is < 0 or > 100 ||
            attempt.Responses is null || attempt.Responses.Count > 100 ||
            attempt.Responses.Any(response => response is null || response.QuestionId <= 0 ||
                response.Prompt is null || response.Prompt.Length > 2000 ||
                response.Answer is null || response.Answer.Length > 10000 ||
                response.MaxPoints is < 0 or > 1_000_000 ||
                response.AwardedPoints is < -1_000_000 or > 1_000_000)))
            throw new ArgumentException("Quiz history must reference valid package users and quiz activities.");
        if (package.QuizAttempts.Select(attempt => attempt.Id).Distinct().Count() != package.QuizAttempts.Count)
            throw new ArgumentException("Quiz attempt source IDs must be unique.");
        if (package.ForumDiscussions.Any(discussion => discussion is null || discussion.Id <= 0 ||
            !users.Contains(discussion.UserId) || !activitiesById.TryGetValue(discussion.ActivityId, out var forum) ||
            forum.CourseId != discussion.CourseId || forum.Activity.Type != "forum" ||
            string.IsNullOrWhiteSpace(discussion.Title) || discussion.Title.Length > 255 ||
            discussion.CreatedAt is < 0 or > 253402300799 || discussion.Posts is null ||
            discussion.Posts.Count is < 1 or > 1000 ||
            discussion.Posts.Any(post => post is null || post.Id <= 0 || !users.Contains(post.UserId) ||
                post.ParentPostId is <= 0 || post.Body is null || post.Body.Length > 10000 ||
                post.CreatedAt is < 0 or > 253402300799)))
            throw new ArgumentException("Forum history must reference valid package users and forum activities.");
        if (package.ForumDiscussions.Select(discussion => discussion.Id).Distinct().Count() !=
            package.ForumDiscussions.Count ||
            package.ForumDiscussions.SelectMany(discussion => discussion.Posts).Select(post => post.Id)
                .Distinct().Count() != package.ForumDiscussions.Sum(discussion => discussion.Posts.Count))
            throw new ArgumentException("Forum discussion and post source IDs must be unique.");
        foreach (var discussion in package.ForumDiscussions) {
            var postIds = discussion.Posts.Select(post => post.Id).ToHashSet();
            if (discussion.Posts.Any(post => post.ParentPostId is long parentId && !postIds.Contains(parentId)))
                throw new ArgumentException("Forum replies must reference a post in their imported discussion.");
        }
        if (package.Groups.Any(group => group is null || group.Id <= 0 || !courses.Contains(group.CourseId) ||
            string.IsNullOrWhiteSpace(group.Name) || group.Name.Length > 254 || group.Description is null ||
            group.Description.Length > 10000 || group.MemberUserIds is null || group.MemberUserIds.Count > 10000 ||
            group.MemberUserIds.Any(id => !users.Contains(id))))
            throw new ArgumentException("Imported groups must refer to package courses and users.");
        if (package.Groups.Select(group => group.Id).Distinct().Count() != package.Groups.Count)
            throw new ArgumentException("Import group source IDs must be unique.");
        var groupsById = package.Groups.ToDictionary(group => group.Id);
        if (package.Groupings.Any(grouping => grouping is null || grouping.Id <= 0 ||
            !courses.Contains(grouping.CourseId) || string.IsNullOrWhiteSpace(grouping.Name) ||
            grouping.Name.Length > 254 || grouping.GroupIds is null || grouping.GroupIds.Count > 10000 ||
            grouping.GroupIds.Any(groupId => !groupsById.TryGetValue(groupId, out var group) ||
                group.CourseId != grouping.CourseId)))
            throw new ArgumentException("Imported groupings must refer to groups in their course.");
        if (package.Groupings.Select(grouping => grouping.Id).Distinct().Count() != package.Groupings.Count)
            throw new ArgumentException("Import grouping source IDs must be unique.");
        var groupingsById = package.Groupings.ToDictionary(grouping => grouping.Id);
        foreach (var course in package.Courses) {
            foreach (var activity in course.Sections.SelectMany(section => section.Activities)) {
                if (activity.GroupingId is long groupingId &&
                    (!groupingsById.TryGetValue(groupingId, out var grouping) || grouping.CourseId != course.Id))
                    throw new ArgumentException("Activity grouping must refer to a grouping in its course.");
            }
        }
        if (package.Completions.Any(completion => completion is null || !courses.Contains(completion.CourseId) ||
            !users.Contains(completion.UserId) || completion.State is < 0 or > 3 || completion.TimeModified < 0 ||
            completion.TimeCompleted is < 0 ||
            (completion.ActivityId is long activityId &&
                (!activitiesByCourse.Contains((completion.CourseId, activityId)) || activityId <= 0))))
            throw new ArgumentException("Completion records must refer to package users, courses, and activities.");
        if (package.Completions.Select(completion =>
                (completion.CourseId, completion.UserId, ActivityId: completion.ActivityId ?? 0))
            .Distinct().Count() != package.Completions.Count)
            throw new ArgumentException("Completion records must be unique per course, user, and activity.");
        if (package.Grades.Any(grade => grade is null || grade.Id <= 0 || !courses.Contains(grade.CourseId) ||
            !users.Contains(grade.UserId) || string.IsNullOrWhiteSpace(grade.ItemType) || grade.ItemType.Length > 30 ||
            grade.ItemModule?.Length > 30 || grade.ItemName?.Length > 1333 || grade.Feedback is null ||
            grade.Feedback.Length > 10000 || grade.TimeModified < 0 || grade.RawGradeMin is < -1_000_000_000 or > 1_000_000_000 ||
            grade.RawGradeMax is < -1_000_000_000 or > 1_000_000_000 ||
            grade.RawGrade is < -1_000_000_000 or > 1_000_000_000 ||
            grade.FinalGrade is < -1_000_000_000 or > 1_000_000_000 ||
            grade.GradeHidden < 0 || grade.ItemHidden < 0 ||
            grade.SourceItemId is <= 0 ||
            (grade.ActivityId is long activityId &&
                (!activitiesByCourse.Contains((grade.CourseId, activityId)) || activityId <= 0))))
            throw new ArgumentException("Historical grades must refer to package users, courses, and valid grade values.");
        if (package.Grades.Select(grade => grade.Id).Distinct().Count() != package.Grades.Count)
            throw new ArgumentException("Historical grade source IDs must be unique.");
        if (package.Messages.Any(message => message is null || message.Id <= 0 || message.ConversationId <= 0 ||
            !users.Contains(message.SenderId) || message.ParticipantIds is null || message.ParticipantIds.Count > 1000 ||
            message.ParticipantIds.Any(id => !users.Contains(id)) || message.Body is null ||
            message.Subject is null || message.Subject.Length > 1000 || message.Body.Length > 10000 ||
            message.TimeCreated < 0 || message.Participants is { Count: > 1000 } ||
            message.DeletedForUserIds is { Count: > 1000 } ||
            message.ReadByUsers is { Count: > 1000 } ||
            message.DeletedForUserIds?.Any(id => !users.Contains(id)) == true ||
            message.ReadByUsers?.Any(read => read is null || !users.Contains(read.UserId) ||
                read.TimeCreated < 0) == true ||
            message.Participants?.Any(participant => participant is null || !users.Contains(participant.UserId) ||
                participant.TimeCreated < 0) == true ||
            message.Participants?.Select(participant => participant.UserId).Distinct().Count() !=
                message.Participants?.Count ||
            message.ReadByUsers?.Select(read => read.UserId).Distinct().Count() != message.ReadByUsers?.Count))
            throw new ArgumentException("Historical messages must refer to package users and valid timestamps/content.");
        if (package.Messages.Select(message => message.Id).Distinct().Count() != package.Messages.Count)
            throw new ArgumentException("Historical message source IDs must be unique.");
        if (package.Notifications.Any(notification => notification is null || notification.Id <= 0 ||
            !users.Contains(notification.RecipientId) ||
            (notification.SenderId is long senderId && !users.Contains(senderId)) ||
            notification.Subject is null || notification.Subject.Length > 1000 ||
            notification.Body is null || notification.Body.Length > 10000 ||
            string.IsNullOrWhiteSpace(notification.Component) || notification.Component.Length > 100 ||
            string.IsNullOrWhiteSpace(notification.EventType) || notification.EventType.Length > 100 ||
            notification.ContextUrlName is null || notification.ContextUrlName.Length > 255 ||
            notification.TimeCreated < 0 || notification.TimeRead is < 0))
            throw new ArgumentException("Historical notifications must refer to package users and valid content/timestamps.");
        if (package.Notifications.Select(notification => notification.Id).Distinct().Count() !=
            package.Notifications.Count)
            throw new ArgumentException("Notification source IDs must be unique.");
        long encodedFileBytes = 0;
        foreach (var file in package.Files) {
            if (file is null || file.Id <= 0 ||
                (file.IsPrivate
                    ? file.CourseId is not null || file.UserId is null ||
                        file.Component != "user" || file.FileArea != "private" || file.ActivityId is not null
                    : file.CourseId is not long courseId || !courses.Contains(courseId)) ||
                (file.ActivityId is long activityId &&
                    (!activitiesByCourse.Contains((file.CourseId!.Value, activityId)) || activityId <= 0)) ||
                (file.UserId is long userId && !users.Contains(userId)) ||
                string.IsNullOrWhiteSpace(file.Component) || file.Component.Length > 100 ||
                string.IsNullOrWhiteSpace(file.FileArea) || file.FileArea.Length > 50 ||
                file.ItemId < 0 || file.FilePath is null || file.FilePath.Length > 255 ||
                file.FilePath.Split('/').Any(segment => segment is "." or "..") ||
                string.IsNullOrWhiteSpace(file.FileName) || file.FileName.Length > 255 ||
                file.FileName.Contains('/') || file.FileName.Contains('\\') || file.FileName.Any(char.IsControl) ||
                string.IsNullOrWhiteSpace(file.ContentType) || file.ContentType.Length > 100 ||
                file.ContentBase64 is null || file.ContentBase64.Length > 14_000_000 || file.TimeCreated < 0)
                throw new ArgumentException("Imported Moodle files must have valid course/activity references and metadata.");
            encodedFileBytes += file.ContentBase64.Length;
        }
        if (package.Files.Select(file => file.Id).Distinct().Count() != package.Files.Count ||
            encodedFileBytes > 70_000_000)
            throw new ArgumentException("Imported files must have unique source IDs and no more than 50 MB total content.");
        if (package.Messages.Select(message => (message.ConversationId, message.Id)).Distinct().Count() !=
            package.Messages.Count)
            throw new ArgumentException("Imported message IDs must be unique within their conversation.");
        if (package.UnsupportedModules.Count > 1000 ||
            package.UnsupportedModules.Any(module => string.IsNullOrWhiteSpace(module) || module.Length > 100))
            throw new ArgumentException("Unsupported module names must be non-empty and no longer than 100 characters.");
    }

    private static bool IsEmail(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 320 && value.Contains('@');

    private static async Task<int?> FindMappingAsync(SqlConnection db, SqlTransaction transaction,
        string sourceKey, string entityType, long sourceId, CancellationToken ct) {
        await using var command = new SqlCommand("""
            SELECT target_id FROM dbo.lms_moodle_import_map
            WHERE source_key = @source AND entity_type = @type AND source_id = @id
            """, db, transaction);
        Param(command, "@source", sourceKey.ToLowerInvariant());
        Param(command, "@type", entityType);
        Param(command, "@id", sourceId);
        var value = await command.ExecuteScalarAsync(ct);
        return value is null ? null : Convert.ToInt32(value);
    }

    private static async Task<int?> FindUserByEmailAsync(SqlConnection db, SqlTransaction transaction,
        string email, CancellationToken ct) {
        await using var command = new SqlCommand("SELECT id FROM dbo.lms_users WHERE email = @email", db, transaction);
        Param(command, "@email", email);
        var value = await command.ExecuteScalarAsync(ct);
        return value is null ? null : Convert.ToInt32(value);
    }

    private static async Task<bool> MustChangePasswordAsync(SqlConnection db, SqlTransaction transaction,
        int userId, CancellationToken ct) {
        await using var command = new SqlCommand(
            "SELECT must_change_password FROM dbo.lms_users WHERE id = @id", db, transaction);
        Param(command, "@id", userId);
        return Convert.ToBoolean(await command.ExecuteScalarAsync(ct));
    }

    private static async Task SaveMappingAsync(SqlConnection db, SqlTransaction transaction,
        string sourceKey, string entityType, long sourceId, int targetId, CancellationToken ct) {
        await using var command = new SqlCommand("""
            INSERT INTO dbo.lms_moodle_import_map (source_key, entity_type, source_id, target_id)
            VALUES (@source, @type, @id, @target)
            """, db, transaction);
        Param(command, "@source", sourceKey.ToLowerInvariant());
        Param(command, "@type", entityType);
        Param(command, "@id", sourceId);
        Param(command, "@target", targetId);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task<int> ExecuteScalarIntAsync(SqlConnection db, SqlTransaction transaction, string sql,
        Action<SqlCommand> configure, CancellationToken ct) {
        await using var command = new SqlCommand(sql, db, transaction);
        configure(command);
        return Convert.ToInt32(await command.ExecuteScalarAsync(ct));
    }

    private static DateTime UnixTime(long timestamp) {
        try {
            return DateTimeOffset.FromUnixTimeSeconds(timestamp).UtcDateTime;
        } catch (ArgumentOutOfRangeException error) {
            throw new ArgumentException("Imported timestamps must be valid Unix seconds.", error);
        }
    }

    private static void Param(SqlCommand command, string name, object value) =>
        command.Parameters.AddWithValue(name, value);

    private static void AddAvailabilityParam(SqlCommand command, string name, string? value) =>
        command.Parameters.Add(name, System.Data.SqlDbType.NVarChar, -1).Value =
            (object?)value ?? DBNull.Value;

    private static bool ValidAvailability(string? value) {
        if (value is null) return true;
        if (value.Length > 20_000) return false;
        try {
            using var document = JsonDocument.Parse(value, new JsonDocumentOptions { MaxDepth = 16 });
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException) {
            return false;
        }
    }
}
