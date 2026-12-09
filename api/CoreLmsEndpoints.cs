using System.Security.Cryptography;
using System.Text;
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
        lms.MapPost("/courses", async (HttpContext context, CourseRequest request,
            CoreLmsRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!IsAdmin(context)) return Results.StatusCode(403);
            if (!configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                var id = await repository.CreateCourseAsync(request, ct);
                return Results.Created($"/api/lms/courses/{id}", new { id });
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
        lms.MapGet("/courses/{id:int}/content", async (int id, HttpContext context,
            CourseContentRepository repository, CancellationToken ct) => {
            var content = await repository.GetAsync(id, User(context), ct);
            return content is null ? Results.NotFound() : Results.Ok(content);
        });
        lms.MapPost("/courses/{id:int}/sections", async (int id, HttpContext context,
            SectionRequest request, CourseContentRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!CanAuthor(context) || !configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                var sectionId = await repository.CreateSectionAsync(id, User(context), request, ct);
                return sectionId is int created ? Results.Created($"/api/lms/courses/{id}/content", new { id = created }) : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapPost("/sections/{id:int}/pages", async (int id, HttpContext context,
            PageRequest request, CourseContentRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!CanAuthor(context) || !configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                var pageId = await repository.CreatePageAsync(id, User(context), request, ct);
                return pageId is int created ? Results.Json(new { id = created }, statusCode: 201) : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapPatch("/pages/{id:int}", async (int id, HttpContext context,
            PageRequest request, CourseContentRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!CanAuthor(context) || !configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return await repository.UpdatePageAsync(id, User(context), request, ct) ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapGet("/courses/{id:int}/assignments", async (int id, HttpContext context,
            AssignmentRepository repository, CancellationToken ct) => {
            var assignments = await repository.ListAsync(id, User(context), ct);
            return assignments is null ? Results.NotFound() : Results.Ok(assignments);
        });
        lms.MapPost("/sections/{id:int}/assignments", async (int id, HttpContext context,
            AssignmentRequest request, AssignmentRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!CanAuthor(context) || !configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                var assignmentId = await repository.CreateAsync(id, User(context), request, ct);
                return assignmentId is int created ? Results.Json(new { id = created }, statusCode: 201) : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapPatch("/assignments/{id:int}", async (int id, HttpContext context,
            AssignmentRequest request, AssignmentRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!CanAuthor(context) || !configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return await repository.UpdateAsync(id, User(context), request, ct) ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapPut("/assignments/{id:int}/submission", async (int id, HttpContext context,
            SubmissionRequest request, AssignmentRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (User(context).Role != "student" || !configuration.GetValue<bool>("Migration:EnableWrites"))
                return Results.StatusCode(403);
            try {
                return await repository.SubmitAsync(id, User(context), request, ct) switch {
                    SubmissionSaveStatus.Saved => Results.NoContent(),
                    SubmissionSaveStatus.NotFound => Results.NotFound(),
                    SubmissionSaveStatus.Closed => Results.Conflict(new { message = "Assignment due date has passed." }),
                    _ => Results.Conflict(new { message = "Graded submissions cannot be changed." }),
                };
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapGet("/assignments/{id:int}/submissions", async (int id, HttpContext context,
            AssignmentRepository repository, CancellationToken ct) => {
            if (!CanAuthor(context)) return Results.StatusCode(403);
            var submissions = await repository.SubmissionsAsync(id, User(context), ct);
            return submissions is null ? Results.NotFound() : Results.Ok(submissions);
        });
        lms.MapPatch("/assignments/{id:int}/submissions/{studentId:int}/grade", async (int id, int studentId,
            HttpContext context, GradeRequest request, AssignmentRepository repository,
            IConfiguration configuration, CancellationToken ct) => {
            if (!CanAuthor(context) || !configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                return await repository.GradeAsync(id, studentId, User(context), request, ct)
                    ? Results.NoContent() : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapGet("/courses/{id:int}/gradebook", async (int id, HttpContext context,
            GradebookRepository repository, CancellationToken ct) => {
            var gradebook = await repository.GetAsync(id, User(context), ct);
            return gradebook is null ? Results.NotFound() : Results.Ok(gradebook);
        });
        lms.MapGet("/courses/{id:int}/files", async (int id, HttpContext context,
            CourseFileRepository repository, CancellationToken ct) => {
            var files = await repository.ListAsync(id, User(context), ct);
            return files is null ? Results.NotFound() : Results.Ok(files);
        });
        lms.MapGet("/files/{id:int}/download", async (int id, HttpContext context,
            CourseFileRepository repository, CancellationToken ct) => {
            var file = await repository.DownloadAsync(id, User(context), ct);
            if (file is null) return Results.NotFound();
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(file.Content, "application/octet-stream", file.FileName);
        });
        lms.MapPost("/courses/{id:int}/files", async (int id, HttpContext context,
            CourseFileRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!CanAuthor(context) || !configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            if (!context.Request.HasFormContentType || context.Request.ContentLength > 11 * 1024 * 1024)
                return Results.BadRequest(new { message = "Upload a multipart file of at most 10 MB." });
            try {
                var form = await context.Request.ReadFormAsync(ct);
                var file = form.Files.GetFile("file");
                if (file is null) return Results.BadRequest(new { message = "Choose a file." });
                var published = bool.TryParse(form["isPublished"], out var value) && value;
                var fileId = await repository.UploadAsync(id, User(context), file, published, ct);
                return fileId is int created ? Results.Json(new { id = created }, statusCode: 201) : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
              catch (InvalidDataException) { return Results.BadRequest(new { message = "Multipart upload is too large or invalid." }); }
        });
        lms.MapPatch("/files/{id:int}/publication", async (int id, HttpContext context,
            FilePublicationRequest request, CourseFileRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!CanAuthor(context) || !configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            return await repository.SetPublishedAsync(id, User(context), request.IsPublished, ct)
                ? Results.NoContent() : Results.NotFound();
        });
        lms.MapGet("/courses/{id:int}/quizzes", async (int id, HttpContext context,
            QuizRepository repository, CancellationToken ct) => {
            var quizzes = await repository.ListAsync(id, User(context), ct);
            return quizzes is null ? Results.NotFound() : Results.Ok(quizzes);
        });
        lms.MapGet("/quizzes/{id:int}", async (int id, HttpContext context,
            QuizRepository repository, CancellationToken ct) => {
            var quiz = await repository.GetAsync(id, User(context), ct);
            return quiz is null ? Results.NotFound() : Results.Ok(quiz);
        });
        lms.MapPost("/sections/{id:int}/quizzes", async (int id, HttpContext context,
            QuizCreateRequest request, QuizRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!CanAuthor(context) || !configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                var quizId = await repository.CreateAsync(id, User(context), request, ct);
                return quizId is int created ? Results.Json(new { id = created }, statusCode: 201) : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapPost("/quizzes/{id:int}/questions", async (int id, HttpContext context,
            QuizQuestionRequest request, QuizRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!CanAuthor(context) || !configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            try {
                var questionId = await repository.AddQuestionAsync(id, User(context), request, ct);
                return questionId is int created ? Results.Json(new { id = created }, statusCode: 201) : Results.NotFound();
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
        lms.MapPatch("/quizzes/{id:int}/publication", async (int id, HttpContext context,
            QuizPublicationRequest request, QuizRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (!CanAuthor(context) || !configuration.GetValue<bool>("Migration:EnableWrites")) return Results.StatusCode(403);
            return await repository.PublishAsync(id, User(context), request.IsPublished, ct)
                ? Results.NoContent() : Results.Conflict(new { message = "Quiz needs a question, must have no attempts, and requires course-author access." });
        });
        lms.MapPost("/quizzes/{id:int}/attempt", async (int id, HttpContext context,
            QuizAttemptRequest request, QuizRepository repository, IConfiguration configuration, CancellationToken ct) => {
            if (User(context).Role != "student" || !configuration.GetValue<bool>("Migration:EnableWrites"))
                return Results.StatusCode(403);
            try {
                var result = await repository.SubmitAsync(id, User(context), request, ct);
                return result.Status switch {
                    QuizSubmitStatus.Saved => Results.Ok(result.Result),
                    QuizSubmitStatus.AlreadyAttempted => Results.Conflict(new { message = "This quiz was already submitted." }),
                    _ => Results.NotFound(),
                };
            } catch (ArgumentException error) { return Results.BadRequest(new { message = error.Message }); }
        });
    }

    private static LmsUser User(HttpContext context) => (LmsUser)context.Items["lmsUser"]!;
    private static bool IsAdmin(HttpContext context) => User(context).Role == "admin";
    private static bool CanAuthor(HttpContext context) => User(context).Role is "admin" or "teacher";
}
