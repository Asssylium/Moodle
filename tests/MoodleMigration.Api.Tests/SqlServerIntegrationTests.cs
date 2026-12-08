using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace MoodleMigration.Api.Tests;

public class SqlServerIntegrationTests {
    [Fact]
    public async Task ProviderFlowWorksAgainstIsolatedSqlServerTables() {
        var connectionString = Environment.GetEnvironmentVariable("MOODLE_SQLSERVER_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString)) return; // Opt-in integration test.

        var connectionOptions = new SqlConnectionStringBuilder(connectionString);
        Assert.Equal("tempdb", connectionOptions.InitialCatalog, ignoreCase: true);
        var prefix = "mt" + Guid.NewGuid().ToString("N")[..12] + "_";
        var providerTable = prefix + "ai_providers";
        var configTable = prefix + "config_plugins";

        await using var setup = new SqlConnection(connectionString);
        await setup.OpenAsync();
        try {
            await ExecuteAsync(setup, $"""
                CREATE TABLE {providerTable} (
                    id INT IDENTITY(1,1) PRIMARY KEY,
                    name NVARCHAR(255) NOT NULL,
                    provider NVARCHAR(255) NOT NULL,
                    enabled INT NOT NULL,
                    config NVARCHAR(MAX) NOT NULL,
                    actionconfig NVARCHAR(MAX) NULL
                )
                """);
            await ExecuteAsync(setup, $"""
                CREATE TABLE {configTable} (
                    plugin NVARCHAR(100) NOT NULL,
                    name NVARCHAR(100) NOT NULL,
                    value NVARCHAR(MAX) NULL
                )
                """);
            await ExecuteAsync(setup, $"INSERT INTO {configTable} (plugin, name, value) " +
                "VALUES ('aiprovider_openai', 'version', '2026120800')");

            var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
                ["ConnectionStrings:Moodle"] = connectionString,
                ["Moodle:DatabaseProvider"] = "sqlserver",
                ["Moodle:TablePrefix"] = prefix,
                ["Migration:EnableWrites"] = "true",
            }).Build();
            var repository = new AiProviderRepository(settings);
            var id = await repository.CreateAsync(new AiProviderCreate("Test OpenAI", "aiprovider_openai",
                new Dictionary<string, string?> { ["apikey"] = "secret-value", ["orgid"] = "org-1" }),
                CancellationToken.None);

            var detail = await repository.GetAsync(id, CancellationToken.None);
            Assert.NotNull(detail);
            Assert.Contains("apikey", detail.ConfigurationFields);
            Assert.DoesNotContain("secret-value", System.Text.Json.JsonSerializer.Serialize(detail));

            var edit = await repository.GetEditAsync(id, CancellationToken.None);
            Assert.NotNull(edit);
            Assert.Null(Assert.Single(edit.Fields, field => field.Name == "apikey").Value);
            Assert.Equal(ProviderSaveStatus.Saved, await repository.UpdateAsync(id,
                new AiProviderUpdate("Renamed", edit.Version, new Dictionary<string, string?> {
                    ["apikey"] = "", ["orgid"] = "org-2",
                }), CancellationToken.None));
            Assert.Equal(ProviderSaveStatus.Conflict, await repository.UpdateAsync(id,
                new AiProviderUpdate("Stale", edit.Version, new Dictionary<string, string?>()),
                CancellationToken.None));
            Assert.Equal("Renamed", Assert.Single(await repository.ListAsync(CancellationToken.None)).Name);
        } finally {
            await ExecuteAsync(setup, $"DROP TABLE IF EXISTS {providerTable}");
            await ExecuteAsync(setup, $"DROP TABLE IF EXISTS {configTable}");
        }
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql) {
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
