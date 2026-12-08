using System.Data.Common;
using System.Text.Json;
using System.Text.RegularExpressions;
using MySqlConnector;
using Npgsql;
using Microsoft.Data.SqlClient;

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
public enum ProviderSaveStatus { Saved, NotFound, Conflict }

/// <summary>
/// Read-only adapter over Moodle's ai_providers table. It deliberately never returns config values,
/// which can contain provider credentials. The original Moodle database remains the source of truth.
/// </summary>
public sealed class AiProviderRepository(IConfiguration configuration) {
    private readonly string tableName = GetTableName(configuration["Moodle:TablePrefix"] ?? "mdl_");
    private readonly string configPluginsTable = GetConfigPluginsTable(configuration["Moodle:TablePrefix"] ?? "mdl_");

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

    public async Task<AiProviderEdit?> GetEditAsync(int id, CancellationToken cancellationToken) {
        await using var connection = CreateConnection(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT id, name, provider, config FROM {tableName} WHERE id = @id";
        AddParameter(command, "@id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) {
            return null;
        }

        return AiProviderSchema.Describe(
            Convert.ToInt32(reader.GetValue(0)), reader.GetString(1), reader.GetString(2), reader.GetString(3),
            configuration.GetValue<bool>("Migration:EnableWrites"));
    }

    public async Task<ProviderSaveStatus> UpdateAsync(int id, AiProviderUpdate update, CancellationToken cancellationToken) {
        if (id <= 0) {
            throw new AiProviderValidationException("Invalid provider ID.");
        }
        var name = update.Name?.Trim() ?? "";
        if (name.Length == 0 || name.Length > 255) {
            throw new AiProviderValidationException("Provider name must be between 1 and 255 characters.");
        }

        await using var connection = CreateConnection(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        string oldName;
        string provider;
        string oldConfig;
        await using (var read = connection.CreateCommand()) {
            read.Transaction = transaction;
            read.CommandText = configuration["Moodle:DatabaseProvider"]?.ToLowerInvariant() is "sqlserver" or "sqlsrv"
                ? $"SELECT name, provider, config FROM {tableName} WITH (UPDLOCK, ROWLOCK) WHERE id = @id"
                : $"SELECT name, provider, config FROM {tableName} WHERE id = @id FOR UPDATE";
            AddParameter(read, "@id", id);
            await using var reader = await read.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) {
                return ProviderSaveStatus.NotFound;
            }
            oldName = reader.GetString(0);
            provider = reader.GetString(1);
            oldConfig = reader.GetString(2);
        }

        if (!string.Equals(AiProviderSchema.Version(oldName, oldConfig), update.Version, StringComparison.Ordinal)) {
            return ProviderSaveStatus.Conflict;
        }

        var newConfig = AiProviderSchema.Apply(provider, oldConfig, update);
        await using var write = connection.CreateCommand();
        write.Transaction = transaction;
        write.CommandText = $"UPDATE {tableName} SET name = @name, config = @config " +
            "WHERE id = @id AND name = @oldname AND config = @oldconfig";
        AddParameter(write, "@name", name);
        AddParameter(write, "@config", newConfig);
        AddParameter(write, "@id", id);
        AddParameter(write, "@oldname", oldName);
        AddParameter(write, "@oldconfig", oldConfig);
        if (await write.ExecuteNonQueryAsync(cancellationToken) != 1) {
            return ProviderSaveStatus.Conflict;
        }

        await transaction.CommitAsync(cancellationToken);
        return ProviderSaveStatus.Saved;
    }

    public async Task<int> CreateAsync(AiProviderCreate request, CancellationToken cancellationToken) {
        var name = request.Name?.Trim() ?? "";
        if (name.Length == 0 || name.Length > 255) {
            throw new AiProviderValidationException("Provider name must be between 1 and 255 characters.");
        }
        if (!AiProviderSchema.IsBuiltInProvider(request.Provider)) {
            throw new AiProviderValidationException("This provider type is not supported by the migration form.");
        }

        var config = AiProviderSchema.Apply(request.Provider + "\\provider", "{}",
            new AiProviderUpdate(name, "", request.Values));
        await using var connection = CreateConnection(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        if (!configuration.GetValue<bool>("Migration:FreshInstall")) {
            var installed = false;
            var disabled = false;
            await using (var check = connection.CreateCommand()) {
                check.Transaction = transaction;
                check.CommandText = $"SELECT name, value FROM {configPluginsTable} " +
                    "WHERE plugin = @plugin AND name IN ('version', 'disabled')";
                AddParameter(check, "@plugin", request.Provider);
                await using var reader = await check.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken)) {
                    if (reader.GetString(0) == "version") installed = true;
                    if (reader.GetString(0) == "disabled" && reader.GetString(1) != "0") disabled = true;
                }
            }
            if (!installed || disabled) {
                throw new AiProviderValidationException("The provider plugin is not installed and enabled in Moodle.");
            }
        }

        await using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        var providerClass = request.Provider + "\\provider";
        var databaseProvider = configuration["Moodle:DatabaseProvider"]?.ToLowerInvariant();
        insert.CommandText = databaseProvider switch {
            "postgresql" or "pgsql" => $"INSERT INTO {tableName} (name, provider, enabled, config, actionconfig) " +
                "VALUES (@name, @provider, 0, @config, '') RETURNING id",
            "sqlserver" or "sqlsrv" => $"INSERT INTO {tableName} (name, provider, enabled, config, actionconfig) " +
                "OUTPUT INSERTED.id VALUES (@name, @provider, 0, @config, '')",
            _ => $"INSERT INTO {tableName} (name, provider, enabled, config, actionconfig) " +
                "VALUES (@name, @provider, 0, @config, '')",
        };
        AddParameter(insert, "@name", name);
        AddParameter(insert, "@provider", providerClass);
        AddParameter(insert, "@config", config);
        int id;
        if (databaseProvider is "mysql" or "mariadb") {
            await insert.ExecuteNonQueryAsync(cancellationToken);
            await using var identity = connection.CreateCommand();
            identity.Transaction = transaction;
            identity.CommandText = "SELECT LAST_INSERT_ID()";
            id = Convert.ToInt32(await identity.ExecuteScalarAsync(cancellationToken));
        } else {
            id = Convert.ToInt32(await insert.ExecuteScalarAsync(cancellationToken));
        }
        await transaction.CommitAsync(cancellationToken);
        return id;
    }

    private static void AddParameter(DbCommand command, string name, object value) {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private static string GetTableName(string prefix) {
        if (!Regex.IsMatch(prefix, "^[a-zA-Z0-9_]*$", RegexOptions.CultureInvariant)) {
            throw new InvalidOperationException("Moodle:TablePrefix must contain only letters, digits, and underscores.");
        }

        return prefix + "ai_providers";
    }

    private static string GetConfigPluginsTable(string prefix) =>
        GetTableName(prefix)[..^"ai_providers".Length] + "config_plugins";

    private static DbConnection CreateConnection(IConfiguration configuration) {
        var connectionString = configuration.GetConnectionString("Moodle");
        if (string.IsNullOrWhiteSpace(connectionString)) {
            throw new InvalidOperationException("Set ConnectionStrings__Moodle to connect to the existing Moodle database.");
        }

        return configuration["Moodle:DatabaseProvider"]?.ToLowerInvariant() switch {
            "mysql" or "mariadb" => new MySqlConnection(connectionString),
            "postgresql" or "pgsql" => new NpgsqlConnection(connectionString),
            "sqlserver" or "sqlsrv" => CreateSqlServerConnection(connectionString),
            _ => throw new InvalidOperationException("Moodle:DatabaseProvider must be mysql, mariadb, postgresql, or sqlserver."),
        };
    }

    private static SqlConnection CreateSqlServerConnection(string connectionString) {
        var options = new SqlConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(options.InitialCatalog)) {
            throw new InvalidOperationException(
                "ConnectionStrings__Moodle must specify Database or Initial Catalog for SQL Server.");
        }

        return new SqlConnection(options.ConnectionString);
    }
}
