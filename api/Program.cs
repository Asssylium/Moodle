using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using MoodleMigration.Api;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<AiProviderRepository>();
builder.Services.AddSingleton<CoreLmsRepository>();
builder.Services.AddSingleton<CourseContentRepository>();
builder.Services.AddSingleton<AssignmentRepository>();
builder.Services.AddSingleton<GradebookRepository>();
builder.Services.AddSingleton<CourseFileRepository>();
builder.Services.AddSingleton<QuizRepository>();
builder.Services.AddSingleton<SelfEnrolmentRepository>();
builder.Services.AddSingleton<CourseCapabilityRepository>();
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
    options.MultipartBodyLengthLimit = 11 * 1024 * 1024);
builder.Services.AddRateLimiter(options => options.AddPolicy("auth", context =>
    RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        })));

var app = builder.Build();
app.UseRouting();
app.UseRateLimiter();

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));
app.MapCoreLms();

var ai = app.MapGroup("/api/ai");
ai.AddEndpointFilter((context, next) => {
    var configuredKey = app.Configuration["Migration:AdminApiKey"];
    if (string.IsNullOrWhiteSpace(configuredKey)) {
        return ValueTask.FromResult<object?>(Results.Problem(
            "Set Migration__AdminApiKey before accessing AI configuration.", statusCode: 503));
    }

    var header = context.HttpContext.Request.Headers.Authorization.ToString();
    const string prefix = "Bearer ";
    if (!header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
        return ValueTask.FromResult<object?>(Results.Unauthorized());
    }

    var supplied = Encoding.UTF8.GetBytes(header[prefix.Length..]);
    var expected = Encoding.UTF8.GetBytes(configuredKey);
    if (!CryptographicOperations.FixedTimeEquals(supplied, expected)) {
        return ValueTask.FromResult<object?>(Results.Unauthorized());
    }

    if (string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString("Moodle")) ||
        string.IsNullOrWhiteSpace(app.Configuration["Moodle:DatabaseProvider"])) {
        return ValueTask.FromResult<object?>(Results.Problem(
            "Set the Moodle database connection and provider before accessing AI configuration.", statusCode: 503));
    }

    return next(context);
});

ai.MapGet("/providers", async (AiProviderRepository repository, CancellationToken cancellationToken) =>
    Results.Ok(await repository.ListAsync(cancellationToken)));

ai.MapGet("/provider-types", (IConfiguration configuration) =>
    Results.Ok(AiProviderSchema.GetTypes(configuration.GetValue<bool>("Migration:EnableWrites"))));

ai.MapGet("/providers/{id:int}", async (int id, AiProviderRepository repository, CancellationToken cancellationToken) => {
    if (id <= 0) {
        return Results.BadRequest();
    }

    var provider = await repository.GetAsync(id, cancellationToken);
    return provider is null ? Results.NotFound() : Results.Ok(provider);
});

ai.MapGet("/providers/{id:int}/edit", async (int id, AiProviderRepository repository, CancellationToken cancellationToken) => {
    if (id <= 0) return Results.BadRequest();
    var provider = await repository.GetEditAsync(id, cancellationToken);
    return provider is null ? Results.NotFound() : Results.Ok(provider);
});

ai.MapPatch("/providers/{id:int}", async (int id, AiProviderUpdate update, AiProviderRepository repository,
    IConfiguration configuration, CancellationToken cancellationToken) => {
    if (!configuration.GetValue<bool>("Migration:EnableWrites")) {
        return Results.Problem("Writes are disabled. Set Migration__EnableWrites only for a test database.", statusCode: 403);
    }

    try {
        var status = await repository.UpdateAsync(id, update, cancellationToken);
        return status switch {
            ProviderSaveStatus.Saved => Results.NoContent(),
            ProviderSaveStatus.NotFound => Results.NotFound(),
            _ => Results.Conflict(new { message = "This provider changed since it was loaded. Reload and try again." }),
        };
    } catch (AiProviderValidationException exception) {
        return Results.BadRequest(new { message = exception.Message });
    }
});

ai.MapPost("/providers", async (AiProviderCreate request, AiProviderRepository repository,
    IConfiguration configuration, CancellationToken cancellationToken) => {
    if (!configuration.GetValue<bool>("Migration:EnableWrites")) {
        return Results.Problem("Writes are disabled. Set Migration__EnableWrites only for a test database.", statusCode: 403);
    }
    try {
        var id = await repository.CreateAsync(request, cancellationToken);
        return Results.Created($"/api/ai/providers/{id}", new { id });
    } catch (AiProviderValidationException exception) {
        return Results.BadRequest(new { message = exception.Message });
    }
});

app.Run();

public partial class Program;
