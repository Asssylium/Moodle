using System.Security.Cryptography;
using System.Text;
using MoodleMigration.Api;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<AiProviderRepository>();

var app = builder.Build();

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));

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

ai.MapGet("/providers/{id:int}", async (int id, AiProviderRepository repository, CancellationToken cancellationToken) => {
    if (id <= 0) {
        return Results.BadRequest();
    }

    var provider = await repository.GetAsync(id, cancellationToken);
    return provider is null ? Results.NotFound() : Results.Ok(provider);
});

app.Run();

public partial class Program;
