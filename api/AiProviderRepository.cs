using System.Data.Common;
using System.Text.Json;
using System.Text.RegularExpressions;
using MySqlConnector;
using Npgsql;

namespace MoodleMigration.Api;

public sealed record AiActionSummary(string Name, bool Enabled);
public sealed record AiProviderSummary(int Id, string Name, string Provider, bool Enabled);
public sealed record AiProviderDetail(
    int Id,
    string Name,
    string Provider,
    bool Enabled,
    IReadOnlyList<string> ConfigurationFields,
    IReadOnlyList<AiActionSummary> Actions);

/// <summary>
/// Read-only adapter over Moodle's ai_providers table. It deliberately never returns config values,
/// which can contain provider credentials. The original Moodle database remains the source of truth.
/// </summary>
public sealed class AiProviderRepository(IConfiguration configuration) {
    private readonly string tableName = GetTableName(configuration["Moodle:TablePrefix"] ?? "mdl_");

    public async Task<IReadOnlyList<AiProviderSummary>> ListAsync(CancellationToken cancellationToken) {
        await using var connection = CreateConnection(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT id, name, provider, enabled FROM {tableName} ORDER BY id";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var providers = new List<AiProviderSummary>();
        while (await reader.ReadAsync(cancellationToken)) {
            providers.Add(new AiProviderSummary(
                Convert.ToInt32(reader.GetValue(0)),
                reader.GetString(1),
                reader.GetString(2),
                Convert.ToInt32(reader.GetValue(3)) != 0));
        }

        return providers;
    }

    public async Task<AiProviderDetail?> GetAsync(int id, CancellationToken cancellationToken) {
        await using var connection = CreateConnection(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT id, name, provider, enabled, config, actionconfig FROM {tableName} WHERE id = @id";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@id";
        parameter.Value = id;
        command.Parameters.Add(parameter);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) {
            return null;
        }

        var fields = new List<string>();
        var actions = new List<AiActionSummary>();
        var configJson = reader.GetString(4);
        if (!string.IsNullOrWhiteSpace(configJson)) {
            using var config = JsonDocument.Parse(configJson);
            if (config.RootElement.ValueKind == JsonValueKind.Object) {
                fields.AddRange(config.RootElement.EnumerateObject().Select(property => property.Name));
            }
        }

        if (!reader.IsDBNull(5) && !string.IsNullOrWhiteSpace(reader.GetString(5))) {
            using var actionConfig = JsonDocument.Parse(reader.GetString(5));
            if (actionConfig.RootElement.ValueKind == JsonValueKind.Object) {
                foreach (var action in actionConfig.RootElement.EnumerateObject()) {
                    var enabled = false;
                    if (action.Value.ValueKind == JsonValueKind.Object &&
                        action.Value.TryGetProperty("enabled", out var value)) {
                        enabled = value.ValueKind switch {
                            JsonValueKind.True => true,
                            JsonValueKind.Number => value.TryGetInt32(out var number) && number != 0,
                            JsonValueKind.String => value.GetString() == "1",
                            _ => false,
                        };
                    }
                    actions.Add(new AiActionSummary(action.Name, enabled));
                }
            }
        }

        return new AiProviderDetail(
            Convert.ToInt32(reader.GetValue(0)),
            reader.GetString(1),
            reader.GetString(2),
            Convert.ToInt32(reader.GetValue(3)) != 0,
            fields,
            actions);
    }

    private static string GetTableName(string prefix) {
        if (!Regex.IsMatch(prefix, "^[a-zA-Z0-9_]*$", RegexOptions.CultureInvariant)) {
            throw new InvalidOperationException("Moodle:TablePrefix must contain only letters, digits, and underscores.");
        }

        return prefix + "ai_providers";
    }

    private static DbConnection CreateConnection(IConfiguration configuration) {
        var connectionString = configuration.GetConnectionString("Moodle");
        if (string.IsNullOrWhiteSpace(connectionString)) {
            throw new InvalidOperationException("Set ConnectionStrings__Moodle to connect to the existing Moodle database.");
        }

        return configuration["Moodle:DatabaseProvider"]?.ToLowerInvariant() switch {
            "mysql" or "mariadb" => new MySqlConnection(connectionString),
            "postgresql" or "pgsql" => new NpgsqlConnection(connectionString),
            _ => throw new InvalidOperationException("Moodle:DatabaseProvider must be mysql, mariadb, or postgresql."),
        };
    }
}
