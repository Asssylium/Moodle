using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace MoodleMigration.Api;

public static class CoreLmsEndpoints {
    public static void MapCoreLms(this WebApplication app) {
        app.MapPost("/api/auth/bootstrap", async (HttpContext context, RegisterUser request,
            CoreLmsRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:FreshInstall") ||
                !configuration.GetValue<bool>("Migration:EnableWrites")) return Results.NotFound();
            var configured = configuration["Migration:AdminApiKey"];
            var supplied = context.Request.Headers.Authorization.ToString();
            if (string.IsNullOrEmpty(configured) || !supplied.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
                !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(configured),
                    Encoding.UTF8.GetBytes(supplied[7..]))) return Results.Unauthorized();
            try {
                var user = await repository.BootstrapAsync(request, ct);
                return user is null ? Results.Conflict(new { message = "Administrator already exists." }) :
                    Results.Created($"/api/users/{user.Id}", user);
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        }).RequireRateLimiting("auth");

        app.MapPost("/api/auth/login", async (LoginRequest request, CoreLmsRepository repository, CancellationToken ct) => {
            if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
                return Results.BadRequest();
            var result = await repository.LoginAsync(request, ct);
            return result is null ? Results.Unauthorized() : Results.Ok(result);
        }).RequireRateLimiting("auth");

        var lms = app.MapGroup("/api/lms");
        lms.AddEndpointFilter(async (context, next) => {
            var repository = context.HttpContext.RequestServices.GetRequiredService<CoreLmsRepository>();
            var user = await repository.AuthenticateAsync(
                context.HttpContext.Request.Headers.Authorization.ToString(), context.HttpContext.RequestAborted);
            if (user is null) return Results.Unauthorized();
            context.HttpContext.Items["lmsUser"] = user;
            return await next(context);
        });
        lms.MapGet("/me", (HttpContext context) => Results.Ok(User(context)));
        lms.MapPost("/logout", async (HttpContext context, CoreLmsRepository repository, CancellationToken ct) => {
            await repository.LogoutAsync(context.Request.Headers.Authorization.ToString(), ct);
            return Results.NoContent();
        });
        lms.MapPatch("/me/profile", async (HttpContext context, ProfileUpdateRequest request,
            CoreLmsRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return await repository.UpdateProfileAsync(User(context).Id, request, ct)
                    ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapPost("/me/password", async (HttpContext context, PasswordChangeRequest request,
            CoreLmsRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return await repository.ChangePasswordAsync(User(context), request, ct)
                    ? Results.NoContent() : Results.BadRequest(new { message = "Current password is incorrect." });
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        }).RequireRateLimiting("auth");
        lms.MapGet("/users", async (HttpContext context, CoreLmsRepository repository, CancellationToken ct) =>
            IsAdmin(context) ? Results.Ok(await repository.UsersAsync(ct)) : Results.StatusCode(403));
        lms.MapPost("/users", async (HttpContext context, RegisterUser request,
            CoreLmsRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!IsAdmin(context)) return Results.StatusCode(403);
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                var user = await repository.CreateUserAsync(request, ct);
                return Results.Created($"/api/lms/users/{user.Id}", user);
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
            catch (SqlException error) when (error.Number is 2601 or 2627) {
                return Results.Conflict(new { message = "Email already exists." });
            }
        });
        lms.MapPut("/users/{id:int}/password", async (int id, HttpContext context, ResetPasswordRequest request,
            CoreLmsRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!IsAdmin(context)) return Results.StatusCode(403);
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return await repository.ResetPasswordAsync(id, request.Password, ct)
                    ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapPatch("/users/{id:int}", async (int id, HttpContext context, UserUpdateRequest request,
            CoreLmsRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!IsAdmin(context) || !configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return await repository.UpdateUserAsync(User(context).Id, id, request, ct) switch {
                    UserUpdateStatus.Saved => Results.NoContent(),
                    UserUpdateStatus.NotFound => Results.NotFound(),
                    _ => Results.Conflict(new { message = "Cannot deactivate or demote the current or last active administrator." }),
                };
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapPost("/users/{id:int}/reset-password", async (int id, HttpContext context,
            PasswordResetRequest request, CoreLmsRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!IsAdmin(context) || !configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return await repository.ResetPasswordAsync(id, request, ct)
                    ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        }).RequireRateLimiting("auth");
        lms.MapGet("/courses", async (HttpContext context, CoreLmsRepository repository, CancellationToken ct) =>
            Results.Ok(await repository.CoursesAsync(User(context), ct)));
        lms.MapGet("/courses/{id:int}/capabilities", async (int id, HttpContext context,
            CourseCapabilityRepository repository, CancellationToken ct) => {
            var capabilities = await repository.GetAsync(id, User(context), ct);
            return capabilities is null ? Results.NotFound() : Results.Ok(capabilities);
        });
        var importEndpoint = lms.MapPost("/import", async (HttpContext context, MoodleImportPackage package,
            MoodleImportService importer, IConfiguration configuration, CancellationToken ct) => {
            if (!IsAdmin(context)) return Results.StatusCode(403);
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return Results.Ok(await importer.ImportAsync(package, ct));
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
            catch (SqlException error) when (error.Number is 2601 or 2627) {
                return Results.Conflict(new { message = "Import conflicts with an existing email or source record." });
            }
        });
        importEndpoint.WithMetadata(new RequestSizeLimitAttribute(80 * 1024 * 1024));
        lms.MapGet("/activity-types", () => Results.Ok(new[] {
            new { type = "page", moodleModule = "page", interactions = "read" },
            new { type = "url", moodleModule = "url", interactions = "read" },
            new { type = "assignment", moodleModule = "assign", interactions = "submit-and-grade" },
            new { type = "quiz", moodleModule = "quiz", interactions = "questions-attempts-and-auto-grading" },
            new { type = "forum", moodleModule = "forum", interactions = "discussions-and-replies" },
            new { type = "choice", moodleModule = "choice", interactions = "poll-and-results" },
            new { type = "glossary", moodleModule = "glossary", interactions = "shared-entries" },
            new { type = "legacy", moodleModule = "bigbluebuttonbn", interactions = "preserved-description-only" },
            new { type = "legacy", moodleModule = "book", interactions = "preserved-description-only" },
            new { type = "legacy", moodleModule = "data", interactions = "preserved-description-only" },
            new { type = "legacy", moodleModule = "feedback", interactions = "preserved-description-only" },
            new { type = "legacy", moodleModule = "folder", interactions = "preserved-description-only" },
            new { type = "legacy", moodleModule = "h5pactivity", interactions = "preserved-description-only" },
            new { type = "legacy", moodleModule = "imscp", interactions = "preserved-description-only" },
            new { type = "legacy", moodleModule = "label", interactions = "preserved-description-only" },
            new { type = "legacy", moodleModule = "lesson", interactions = "preserved-description-only" },
            new { type = "legacy", moodleModule = "lti", interactions = "preserved-description-only" },
            new { type = "legacy", moodleModule = "resource", interactions = "preserved-description-only" },
            new { type = "legacy", moodleModule = "scorm", interactions = "preserved-description-only" },
            new { type = "legacy", moodleModule = "subsection", interactions = "preserved-description-only" },
            new { type = "legacy", moodleModule = "wiki", interactions = "preserved-description-only" },
            new { type = "legacy", moodleModule = "workshop", interactions = "preserved-description-only" },
            new { type = "legacy", moodleModule = "*", interactions = "preserved-description-only" },
        }));
        lms.MapPost("/courses", async (HttpContext context, CourseRequest request,
            CoreLmsRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!IsAdmin(context)) return Results.StatusCode(403);
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                var id = await repository.CreateCourseAsync(request, ct);
                return Results.Created($"/api/lms/courses/{id}", new { id });
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapGet("/courses/{id:int}/content", async (int id, HttpContext context,
            CoreLmsRepository repository, CancellationToken ct) => {
            if (id <= 0) return Results.BadRequest();
            var content = await repository.CourseContentAsync(id, User(context), ct);
            return content is null ? Results.NotFound() : Results.Ok(content);
        });
        lms.MapPost("/courses/{id:int}/sections", async (int id, HttpContext context, SectionRequest request,
            CoreLmsRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                var sectionId = await repository.CreateSectionAsync(id, request, User(context), ct);
                return sectionId is null ? Results.NotFound() : Results.Created($"/api/lms/courses/{id}/content", new { id = sectionId });
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
            catch (SqlException error) when (error.Number is 2601 or 2627) {
                return Results.Conflict(new { message = "That section number already exists in this course." });
            }
        });
        lms.MapPut("/sections/{id:int}", async (int id, HttpContext context, SectionRequest request,
            CoreLmsRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                if (!await repository.UpdateSectionAsync(id, request, User(context), ct)) return Results.NotFound();
                return Results.NoContent();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
            catch (SqlException error) when (error.Number is 2601 or 2627) {
                return Results.Conflict(new { message = "That section number already exists in this course." });
            }
        });
        lms.MapDelete("/sections/{id:int}", async (int id, HttpContext context,
            CoreLmsRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            return await repository.DeleteSectionAsync(id, User(context), ct) ? Results.NoContent() : Results.NotFound();
        });
        lms.MapPost("/sections/{id:int}/activities", async (int id, HttpContext context, ActivityRequest request,
            CoreLmsRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                var activityId = await repository.CreateActivityAsync(id, request, User(context), ct);
                return activityId is null ? Results.NotFound() : Results.Created($"/api/lms/sections/{id}/activities", new { id = activityId });
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapPut("/activities/{id:int}", async (int id, HttpContext context, ActivityRequest request,
            CoreLmsRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return await repository.UpdateActivityAsync(id, request, User(context), ct)
                    ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapDelete("/activities/{id:int}", async (int id, HttpContext context,
            CoreLmsRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            return await repository.DeleteActivityAsync(id, User(context), ct) ? Results.NoContent() : Results.NotFound();
        });
        lms.MapGet("/private-files", async (HttpContext context, LmsLearningRepository repository,
            CancellationToken ct) => Results.Ok(await repository.PrivateFilesAsync(User(context), ct)));
        lms.MapGet("/courses/{id:int}/files", async (int id, HttpContext context,
            LmsLearningRepository repository, CancellationToken ct) => {
            var files = await repository.FilesAsync(id, User(context), ct);
            return files is null ? Results.NotFound() : Results.Ok(files);
        });
        lms.MapPost("/courses/{id:int}/files", async (int id, HttpContext context,
            LmsLearningRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            var requestLimit = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (requestLimit is { IsReadOnly: false }) requestLimit.MaxRequestBodySize = 11 * 1024 * 1024;
            if (!context.Request.HasFormContentType) return Results.BadRequest(new { message = "Use multipart form data with a file field." });
            var form = await context.Request.ReadFormAsync(ct);
            var file = form.Files.GetFile("file");
            if (file is null) return Results.BadRequest(new { message = "Select a file to upload." });
            if (file.Length is < 1 or > 10 * 1024 * 1024)
                return Results.BadRequest(new { message = "Files must be between 1 byte and 10 MB." });
            await using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, ct);
            try {
                var fileId = await repository.SaveFileAsync(id, User(context), file.FileName,
                    file.ContentType, buffer.ToArray(), ct);
                return fileId is null ? Results.NotFound() : Results.Created($"/api/lms/files/{fileId}", new { id = fileId });
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapGet("/files/{id:guid}", async (Guid id, HttpContext context,
            LmsLearningRepository repository, CancellationToken ct) => {
            var file = await repository.FileAsync(id, User(context), ct);
            return file is null ? Results.NotFound() :
                Results.File(file.Content, "application/octet-stream", file.FileName);
        });
        lms.MapPost("/activities/{id:int}/submissions", async (int id, HttpContext context,
            SubmissionRequest request, LmsLearningRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                var submissionId = await repository.SubmitAssignmentAsync(id, User(context), request.Content, ct);
                return submissionId is null ? Results.NotFound() : Results.Ok(new { id = submissionId });
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
            catch (SqlException error) when (error.Number is 2601 or 2627) {
                return Results.Conflict(new { message = "Your submission changed concurrently. Reload and retry." });
            }
        });
        lms.MapGet("/activities/{id:int}/submissions", async (int id, HttpContext context,
            LmsLearningRepository repository, CancellationToken ct) => {
            var submissions = await repository.SubmissionsAsync(id, User(context), ct);
            return submissions is null ? Results.NotFound() : Results.Ok(submissions);
        });
        lms.MapPut("/activities/{id:int}/grades", async (int id, HttpContext context, GradeRequest request,
            LmsLearningRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return await repository.GradeAssignmentAsync(id, request, User(context), ct)
                    ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
            catch (SqlException error) when (error.Number is 2601 or 2627) {
                return Results.Conflict(new { message = "This submission was graded concurrently. Reload and retry." });
            }
        });
        lms.MapGet("/activities/{id:int}/quiz/questions", async (int id, HttpContext context,
            LmsInteractiveRepository repository, CancellationToken ct) => {
            var questions = await repository.QuizQuestionsAsync(id, User(context), ct);
            return questions is null ? Results.NotFound() : Results.Ok(questions);
        });
        lms.MapGet("/activities/{id:int}/quiz/settings", async (int id, HttpContext context,
            LmsInteractiveRepository repository, CancellationToken ct) => {
            var settings = await repository.QuizSettingsAsync(id, User(context), ct);
            return settings is null ? Results.NotFound() : Results.Ok(settings);
        });
        lms.MapGet("/activities/{id:int}/quiz/history", async (int id, HttpContext context,
            LmsInteractiveRepository repository, CancellationToken ct) => {
            var history = await repository.MoodleQuizHistoryAsync(id, User(context), ct);
            return history is null ? Results.NotFound() : Results.Ok(history);
        });
        lms.MapPost("/activities/{id:int}/quiz/questions", async (int id, HttpContext context,
            QuizQuestionRequest request, LmsInteractiveRepository repository, IConfiguration configuration,
            CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                var questionId = await repository.AddQuizQuestionAsync(id, request, User(context), ct);
                return questionId is null ? Results.NotFound() :
                    Results.Created($"/api/lms/activities/{id}/quiz/questions", new { id = questionId });
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapDelete("/activities/{id:int}/quiz/questions/{questionId:int}", async (int id, int questionId,
            HttpContext context, LmsInteractiveRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            return await repository.DeleteQuizQuestionAsync(id, questionId, User(context), ct)
                ? Results.NoContent() : Results.NotFound();
        });
        lms.MapPut("/activities/{id:int}/quiz/settings", async (int id, HttpContext context,
            QuizSettingsRequest request, LmsInteractiveRepository repository, IConfiguration configuration,
            CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return await repository.SetQuizSettingsAsync(id, request, User(context), ct)
                    ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapGet("/activities/{id:int}/quiz/attempts", async (int id, HttpContext context,
            LmsInteractiveRepository repository, CancellationToken ct) => {
            var attempts = await repository.QuizAttemptsAsync(id, User(context), ct);
            return attempts is null ? Results.NotFound() : Results.Ok(attempts);
        });
        lms.MapPost("/activities/{id:int}/quiz/attempts", async (int id, HttpContext context,
            LmsInteractiveRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                var attempt = await repository.StartQuizAttemptAsync(id, User(context), ct);
                return attempt is null ? Results.NotFound() : Results.Created(
                    $"/api/lms/activities/{id}/quiz/attempts/{attempt.Attempt.Id}", attempt);
            } catch (InvalidOperationException error) { return Results.Conflict(new { message = error.Message }); }
            catch (SqlException error) when (error.Number is 2601 or 2627) {
                return Results.Conflict(new { message = "A quiz attempt was started concurrently. Reload and retry." });
            }
        });
        lms.MapPost("/activities/{id:int}/quiz/attempts/{attemptId:long}/submit", async (int id, long attemptId,
            HttpContext context, QuizSubmitRequest request, LmsInteractiveRepository repository,
            IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                var result = await repository.SubmitQuizAttemptAsync(id, attemptId, request, User(context), ct);
                return result is null ? Results.NotFound() : Results.Ok(result);
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
            catch (InvalidOperationException error) { return Results.Conflict(new { message = error.Message }); }
        });
        lms.MapGet("/activities/{id:int}/quiz/attempts/{attemptId:long}/review", async (int id, long attemptId,
            HttpContext context, LmsInteractiveRepository repository, CancellationToken ct) => {
            var review = await repository.QuizAttemptReviewAsync(id, attemptId, User(context), ct);
            return review is null ? Results.NotFound() : Results.Ok(review);
        });
        lms.MapPut("/activities/{id:int}/quiz/attempts/{attemptId:long}/grade", async (int id, long attemptId,
            HttpContext context, QuizManualGradeRequest request, LmsInteractiveRepository repository,
            IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return await repository.GradeQuizAttemptAsync(id, attemptId, request, User(context), ct)
                    ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapGet("/activities/{id:int}/forum/discussions", async (int id, HttpContext context,
            LmsInteractiveRepository repository, CancellationToken ct) => {
            var discussions = await repository.ForumDiscussionsAsync(id, User(context), ct);
            return discussions is null ? Results.NotFound() : Results.Ok(discussions);
        });
        lms.MapGet("/activities/{id:int}/forum/history", async (int id, HttpContext context,
            LmsInteractiveRepository repository, CancellationToken ct) => {
            var history = await repository.MoodleForumHistoryAsync(id, User(context), ct);
            return history is null ? Results.NotFound() : Results.Ok(history);
        });
        lms.MapPost("/activities/{id:int}/forum/discussions", async (int id, HttpContext context,
            LmsInteractiveRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                var input = await ReadForumSubmissionAsync(context, includeTitle: true, ct);
                var discussionId = await repository.CreateForumDiscussionAsync(id,
                    new ForumDiscussionRequest(input.Title, input.Body), User(context), ct, input.Attachments);
                return discussionId is null ? Results.NotFound() :
                    Results.Created($"/api/lms/activities/{id}/forum/discussions/{discussionId}", new { id = discussionId });
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
            catch (InvalidDataException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapPost("/activities/{id:int}/forum/discussions/{discussionId:int}/posts", async (int id,
            int discussionId, HttpContext context, LmsInteractiveRepository repository,
            IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                var input = await ReadForumSubmissionAsync(context, includeTitle: false, ct);
                var postId = await repository.AddForumPostAsync(id, discussionId,
                    new ForumPostRequest(input.Body, input.ParentPostId), User(context), ct, input.Attachments);
                return postId is null ? Results.NotFound() : Results.Created(
                    $"/api/lms/activities/{id}/forum/discussions/{discussionId}/posts/{postId}", new { id = postId });
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
            catch (InvalidDataException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapGet("/activities/{id:int}/forum/posts/{postId:int}/attachments/{attachmentId:int}",
            async (int id, int postId, int attachmentId, HttpContext context,
                LmsInteractiveRepository repository, CancellationToken ct) => {
                var file = await repository.ForumAttachmentAsync(id, postId, attachmentId, User(context), ct);
                return file is null ? Results.NotFound() :
                    Results.File(file.Content, "application/octet-stream", file.FileName);
            });
        lms.MapPatch("/activities/{id:int}/forum/discussions/{discussionId:int}/lock",
            async (int id, int discussionId, HttpContext context, ForumDiscussionLockRequest request,
                LmsInteractiveRepository repository, IConfiguration configuration, CancellationToken ct) => {
                if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
                return await repository.SetForumDiscussionLockAsync(id, discussionId, request.IsLocked, User(context), ct)
                    ? Results.NoContent() : Results.NotFound();
            });
        lms.MapPatch("/activities/{id:int}/forum/posts/{postId:int}/moderation",
            async (int id, int postId, HttpContext context, ForumPostModerationRequest request,
                LmsInteractiveRepository repository, IConfiguration configuration, CancellationToken ct) => {
                if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
                try {
                    return await repository.ModerateForumPostAsync(id, postId, request, User(context), ct)
                        ? Results.NoContent() : Results.NotFound();
                } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
            });
        lms.MapGet("/activities/{id:int}/choice", async (int id, HttpContext context,
            LmsInteractiveRepository repository, CancellationToken ct) => {
            var poll = await repository.ChoicePollAsync(id, User(context), ct);
            return poll is null ? Results.NotFound() : Results.Ok(poll);
        });
        lms.MapPut("/activities/{id:int}/choice/settings", async (int id, HttpContext context,
            ChoiceSettingsRequest request, LmsInteractiveRepository repository, IConfiguration configuration,
            CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return await repository.SetChoiceSettingsAsync(id, request, User(context), ct)
                    ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapPut("/activities/{id:int}/choice/options", async (int id, HttpContext context,
            ChoiceOptionsRequest request, LmsInteractiveRepository repository, IConfiguration configuration,
            CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
            return await repository.SetChoiceOptionsAsync(id, request, User(context), ct)
                ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapPut("/activities/{id:int}/choice/response", async (int id, HttpContext context,
            ChoiceVoteRequest request, LmsInteractiveRepository repository, IConfiguration configuration,
            CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
            return await repository.VoteChoiceAsync(id, request, User(context), ct)
                ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapGet("/activities/{id:int}/glossary/entries", async (int id, HttpContext context,
            LmsInteractiveRepository repository, CancellationToken ct) => {
            var entries = await repository.GlossaryEntriesAsync(id, User(context), ct);
            return entries is null ? Results.NotFound() : Results.Ok(entries);
        });
        lms.MapGet("/activities/{id:int}/glossary/settings", async (int id, HttpContext context,
            LmsInteractiveRepository repository, CancellationToken ct) => {
            var settings = await repository.GlossarySettingsAsync(id, User(context), ct);
            return settings is null ? Results.NotFound() : Results.Ok(settings);
        });
        lms.MapPut("/activities/{id:int}/glossary/settings", async (int id, HttpContext context,
            GlossarySettingsRequest request, LmsInteractiveRepository repository, IConfiguration configuration,
            CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            return await repository.SetGlossarySettingsAsync(id, request, User(context), ct)
                ? Results.NoContent() : Results.NotFound();
        });
        lms.MapPost("/activities/{id:int}/glossary/entries", async (int id, HttpContext context,
            GlossaryEntryRequest request, LmsInteractiveRepository repository, IConfiguration configuration,
            CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
            var entryId = await repository.AddGlossaryEntryAsync(id, request, User(context), ct);
            return entryId is null ? Results.NotFound() : Results.Created(
                $"/api/lms/activities/{id}/glossary/entries/{entryId}", new { id = entryId });
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapPatch("/activities/{id:int}/glossary/entries/{entryId:int}/approval",
            async (int id, int entryId, HttpContext context, GlossaryApprovalRequest request,
                LmsInteractiveRepository repository, IConfiguration configuration, CancellationToken ct) => {
                if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
                return await repository.ApproveGlossaryEntryAsync(id, entryId, request, User(context), ct)
                    ? Results.NoContent() : Results.NotFound();
            });
        lms.MapPut("/activities/{id:int}/glossary/entries/{entryId:int}/rating",
            async (int id, int entryId, HttpContext context, GlossaryRatingRequest request,
                LmsInteractiveRepository repository, IConfiguration configuration, CancellationToken ct) => {
                if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
                try {
                    return await repository.RateGlossaryEntryAsync(id, entryId, request, User(context), ct)
                        ? Results.NoContent() : Results.NotFound();
                } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
            });
        lms.MapDelete("/activities/{id:int}/glossary/entries/{entryId:int}", async (int id, int entryId,
            HttpContext context, LmsInteractiveRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
            return await repository.DeleteGlossaryEntryAsync(id, entryId, User(context), ct)
                ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapGet("/courses/{id:int}/grades", async (int id, HttpContext context,
            LmsLearningRepository repository, CancellationToken ct) => {
            var grades = await repository.GradesAsync(id, User(context), ct);
            return grades is null ? Results.NotFound() : Results.Ok(grades);
        });
        lms.MapGet("/courses/{id:int}/participants", async (int id, HttpContext context,
            LmsLearningRepository repository, CancellationToken ct) => {
            var participants = await repository.ParticipantsAsync(id, User(context), ct);
            return participants is null ? Results.NotFound() : Results.Ok(participants);
        });
        lms.MapGet("/courses/{id:int}/messages", async (int id, HttpContext context,
            LmsLearningRepository repository, CancellationToken ct) => {
            var messages = await repository.MessagesAsync(id, User(context), ct);
            return messages is null ? Results.NotFound() : Results.Ok(messages);
        });
        lms.MapGet("/courses/{id:int}/moodle-history", async (int id, HttpContext context,
            LmsLearningRepository repository, CancellationToken ct) => {
            var history = await repository.MoodleHistoryAsync(id, User(context), ct);
            return history is null ? Results.NotFound() : Results.Ok(history);
        });
        lms.MapGet("/moodle-history/messages", async (HttpContext context,
            LmsLearningRepository repository, CancellationToken ct) =>
            Results.Ok(await repository.MoodleMessagesAsync(User(context), ct)));
        lms.MapPut("/moodle-history/messages/{sourceKey}/{messageId:long}/read", async (string sourceKey,
            long messageId, HttpContext context, LmsLearningRepository repository,
            IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return await repository.MarkMoodleMessageReadAsync(sourceKey, messageId, User(context), ct)
                    ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapGet("/moodle-history/notifications", async (HttpContext context,
            LmsLearningRepository repository, CancellationToken ct) =>
            Results.Ok(await repository.MoodleNotificationsAsync(User(context), ct)));
        lms.MapPut("/moodle-history/notifications/{sourceKey}/{notificationId:long}/read", async (string sourceKey,
            long notificationId, HttpContext context, LmsLearningRepository repository,
            IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return await repository.MarkMoodleNotificationReadAsync(sourceKey, notificationId, User(context), ct)
                    ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapPost("/courses/{id:int}/messages", async (int id, HttpContext context, MessageRequest request,
            LmsLearningRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return await repository.SendMessageAsync(id, User(context), request, ct)
                    ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapPost("/courses/{id:int}/enrolments", async (int id, HttpContext context,
            EnrolmentRequest request, CoreLmsRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!IsAdmin(context)) return Results.StatusCode(403);
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return await repository.EnrolAsync(id, request, ct) ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapGet("/enrolment-options", async (SelfEnrolmentRepository repository, CancellationToken ct) =>
            Results.Ok(await repository.OptionsAsync(ct)));
        lms.MapGet("/courses/{id:int}/self-enrolment", async (int id, HttpContext context,
            SelfEnrolmentRepository repository, CancellationToken ct) => {
            if (!IsAdmin(context)) return Results.StatusCode(403);
            var config = await repository.ConfigAsync(id, ct);
            return config is null ? Results.NotFound() : Results.Ok(config);
        });
        lms.MapPut("/courses/{id:int}/self-enrolment", async (int id, HttpContext context,
            ConfigureSelfEnrolmentRequest request, SelfEnrolmentRepository repository,
            IConfiguration configuration, CancellationToken ct) => {
            if (!IsAdmin(context) || !configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return await repository.ConfigureAsync(id, request, ct) ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapPost("/courses/{id:int}/self-enrol", async (int id, HttpContext context,
            SelfEnrolmentRequest request, SelfEnrolmentRepository repository,
            IConfiguration configuration, CancellationToken ct) => {
            if (User(context).Role != "student" || !configuration.GetValue<bool>("Migration:EnableWrites"))
                return Results.StatusCode(403);
            return await repository.EnrolAsync(id, User(context), request, ct) switch {
                SelfEnrolStatus.Enrolled => Results.NoContent(),
                SelfEnrolStatus.AlreadyEnrolled => Results.Conflict(new { message = "Already enrolled." }),
                SelfEnrolStatus.InvalidKey => Results.BadRequest(new { message = "Incorrect enrolment key." }),
                _ => Results.NotFound(),
            };
        }).RequireRateLimiting("auth");
    }

    private sealed record ForumSubmissionInput(string Title, string Body, int? ParentPostId,
        IReadOnlyList<ForumAttachmentUpload> Attachments);

    private static async Task<ForumSubmissionInput> ReadForumSubmissionAsync(HttpContext context, bool includeTitle,
        CancellationToken ct) {
        if (!context.Request.HasFormContentType) {
            if (includeTitle) {
                var request = await context.Request.ReadFromJsonAsync<ForumDiscussionRequest>(ct)
                    ?? throw new ArgumentException("A forum title and post are required.");
                return new ForumSubmissionInput(request.Title, request.Body, null, []);
            }
            var post = await context.Request.ReadFromJsonAsync<ForumPostRequest>(ct)
                ?? throw new ArgumentException("A forum post is required.");
            return new ForumSubmissionInput("", post.Body, post.ParentPostId, []);
        }

        var sizeLimit = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (sizeLimit is { IsReadOnly: false }) sizeLimit.MaxRequestBodySize = 26 * 1024 * 1024;
        var form = await context.Request.ReadFormAsync(ct);
        var files = new List<ForumAttachmentUpload>();
        long totalBytes = 0;
        foreach (var file in form.Files.GetFiles("attachments")) {
            if (files.Count >= 5 || file.Length is < 1 or > 10 * 1024 * 1024 ||
                totalBytes + file.Length > 25 * 1024 * 1024)
                throw new InvalidDataException("Forum posts allow up to five files, 10 MB each and 25 MB total.");
            await using var buffer = new MemoryStream((int)file.Length);
            await file.CopyToAsync(buffer, ct);
            totalBytes += file.Length;
            files.Add(new ForumAttachmentUpload(Path.GetFileName(file.FileName), file.ContentType,
                buffer.ToArray()));
        }
        int? parentPostId = null;
        var rawParentId = form["parentPostId"].ToString();
        if (rawParentId.Length > 0) {
            if (!int.TryParse(rawParentId, out var parsedParentId) || parsedParentId <= 0)
                throw new ArgumentException("A forum reply needs a valid parent post ID.");
            parentPostId = parsedParentId;
        }
        return new ForumSubmissionInput(form["title"].ToString(), form["body"].ToString(), parentPostId, files);
    }

    private static LmsUser User(HttpContext context) => (LmsUser)context.Items["lmsUser"]!;
    private static bool IsAdmin(HttpContext context) => User(context).Role == "admin";
    private static bool CanAuthor(HttpContext context) => User(context).Role is "admin" or "teacher";
}
