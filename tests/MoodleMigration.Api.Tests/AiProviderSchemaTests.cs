using System.Text.Json.Nodes;

namespace MoodleMigration.Api.Tests;

public class AiProviderSchemaTests {
    private const string OpenAi = "aiprovider_openai\\provider";

    [Fact]
    public void DescribeNeverReturnsSecretValues() {
        var result = AiProviderSchema.Describe(7, "OpenAI", OpenAi,
            """{"apikey":"top-secret","orgid":"public-org","customsetting":"keep"}""", false);

        var secret = Assert.Single(result.Fields, field => field.Name == "apikey");
        Assert.Null(secret.Value);
        Assert.True(secret.IsSet);
        Assert.Equal("public-org", Assert.Single(result.Fields, field => field.Name == "orgid").Value);
        Assert.DoesNotContain("top-secret", System.Text.Json.JsonSerializer.Serialize(result));
    }

    [Fact]
    public void ApplyPreservesUnrelatedConfigurationAndBlankSecrets() {
        var updated = AiProviderSchema.Apply(OpenAi,
            """{"apikey":"old-secret","orgid":"old","customsetting":{"nested":12}}""",
            new AiProviderUpdate("Renamed", "unused", new Dictionary<string, string?> {
                ["apikey"] = "",
                ["orgid"] = "new",
                ["enableglobalratelimit"] = "1",
                ["globalratelimit"] = "10",
            }));

        var config = JsonNode.Parse(updated)!.AsObject();
        Assert.Equal("old-secret", config["apikey"]!.GetValue<string>());
        Assert.Equal("new", config["orgid"]!.GetValue<string>());
        Assert.Equal(12, config["customsetting"]!["nested"]!.GetValue<int>());
        Assert.Equal(10, config["globalratelimit"]!.GetValue<int>());
    }

    [Fact]
    public void ApplyRejectsUnsupportedFields() {
        Assert.Throws<AiProviderValidationException>(() => AiProviderSchema.Apply(OpenAi,
            """{"apikey":"old-secret"}""",
            new AiProviderUpdate("Name", "unused", new Dictionary<string, string?> { ["unexpected"] = "value" })));
    }

    [Fact]
    public void ApplyRequiresPositiveEnabledRateLimit() {
        Assert.Throws<AiProviderValidationException>(() => AiProviderSchema.Apply(OpenAi,
            """{"apikey":"old-secret"}""",
            new AiProviderUpdate("Name", "unused", new Dictionary<string, string?> {
                ["enableglobalratelimit"] = "1", ["globalratelimit"] = "0",
            })));
    }

    [Fact]
    public void BuiltInTypesIncludeOllamaDefaultEndpoint() {
        var types = AiProviderSchema.GetTypes(false);
        Assert.Equal(7, types.Count);
        var ollama = Assert.Single(types, type => type.Provider == "aiprovider_ollama");
        Assert.Equal("http://localhost:11434", Assert.Single(ollama.Fields, field => field.Name == "endpoint").Value);
    }

    [Fact]
    public void NewAzureProviderRequiresEndpoint() {
        Assert.Throws<AiProviderValidationException>(() => AiProviderSchema.Apply("aiprovider_azureai\\provider", "{}",
            new AiProviderUpdate("Azure", "unused", new Dictionary<string, string?> { ["apikey"] = "test-key" })));
    }
}
