using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace MoodleMigration.Api;

public sealed record AiProviderField(string Name, string Label, string Kind, bool Required, string? Value, bool IsSet);
public sealed record AiProviderEdit(int Id, string Name, string Provider, string Version, bool WriteEnabled,
    IReadOnlyList<AiProviderField> Fields);
public sealed record AiProviderUpdate(string Name, string Version, Dictionary<string, string?> Values);
public sealed record AiProviderCreate(string Name, string Provider, Dictionary<string, string?> Values);
public sealed record AiProviderType(string Provider, string Label, bool WriteEnabled, IReadOnlyList<AiProviderField> Fields);

public sealed class AiProviderValidationException(string message) : Exception(message);

/// <summary>
/// The field definitions mirror the built-in provider form hooks in Moodle. Unknown providers can
/// still have common rate limits edited, but their plugin-specific configuration is preserved.
/// </summary>
public static class AiProviderSchema {
    private sealed record Definition(string Name, string Label, string Kind, bool Required = false);

    private static readonly Definition[] Common = [
        new("enableglobalratelimit", "Enable global rate limit", "checkbox"),
        new("globalratelimit", "Global requests per hour", "number"),
        new("enableuserratelimit", "Enable user rate limit", "checkbox"),
        new("userratelimit", "User requests per hour", "number"),
    ];

    private static readonly IReadOnlyDictionary<string, Definition[]> Plugins =
        new Dictionary<string, Definition[]>(StringComparer.Ordinal) {
            ["aiprovider_openai"] = [
                new("apikey", "API key", "secret", true),
                new("orgid", "Organization ID", "text"),
            ],
            ["aiprovider_azureai"] = [
                new("apikey", "API key", "secret", true),
                new("endpoint", "Endpoint URL", "url", true),
            ],
            ["aiprovider_anthropic"] = [new("apikey", "API key", "secret", true)],
            ["aiprovider_awsbedrock"] = [
                new("apikey", "API key", "secret", true),
                new("apisecret", "API secret", "secret", true),
            ],
            ["aiprovider_gemini"] = [new("apikey", "API key", "secret", true)],
            ["aiprovider_deepseek"] = [new("apikey", "API key", "secret", true)],
            ["aiprovider_ollama"] = [
                new("endpoint", "Endpoint URL", "url", true),
                new("enablebasicauth", "Enable basic authentication", "checkbox"),
                new("username", "Username", "text"),
                new("password", "Password", "secret"),
            ],
        };

    private static IEnumerable<Definition> Definitions(string provider) {
        var plugin = provider.Split('\\', 2)[0];
        if (Plugins.TryGetValue(plugin, out var definitions)) {
            foreach (var definition in definitions) {
                yield return definition;
            }
        }

        foreach (var definition in Common) {
            yield return definition;
        }
    }

    public static IReadOnlyList<AiProviderType> GetTypes(bool writeEnabled) => Plugins.Keys
        .OrderBy(name => name, StringComparer.Ordinal)
        .Select(name => new AiProviderType(name, name["aiprovider_".Length..], writeEnabled,
            Describe(0, "", name + "\\provider", "{}", writeEnabled).Fields.Select(field =>
                name == "aiprovider_ollama" && field.Name == "endpoint"
                    ? field with {Value = "http://localhost:11434"} : field).ToArray()))
        .ToArray();

    public static bool IsBuiltInProvider(string plugin) => Plugins.ContainsKey(plugin);

    public static AiProviderEdit Describe(int id, string name, string provider, string configJson, bool writeEnabled) {
        var config = ParseConfig(configJson);
        var fields = Definitions(provider).Select(definition => {
            var value = config[definition.Name];
            return new AiProviderField(
                definition.Name,
                definition.Label,
                definition.Kind,
                definition.Required,
                definition.Kind == "secret" ? null : ToFormValue(value),
                !string.IsNullOrEmpty(ToFormValue(value)));
        }).ToArray();
        return new AiProviderEdit(id, name, provider, Version(name, configJson), writeEnabled, fields);
    }

    public static string Apply(string provider, string originalJson, AiProviderUpdate update) {
        var config = ParseConfig(originalJson);
        var definitions = Definitions(provider).ToDictionary(definition => definition.Name, StringComparer.Ordinal);
        if (update.Values is null || update.Values.Keys.Any(key => !definitions.ContainsKey(key))) {
            throw new AiProviderValidationException("The request contains an unsupported configuration field.");
        }

        foreach (var definition in definitions.Values) {
            if (!update.Values.TryGetValue(definition.Name, out var submitted)) {
                continue;
            }

            var value = submitted?.Trim() ?? "";
            if (definition.Kind == "secret" && value.Length == 0) {
                continue; // A blank secret means keep the existing value.
            }

            if (value.Length > 4096) {
                throw new AiProviderValidationException($"{definition.Label} is too long.");
            }

            if (definition.Kind == "checkbox") {
                if (value != "0" && value != "1") {
                    throw new AiProviderValidationException($"{definition.Label} must be on or off.");
                }
                config[definition.Name] = value == "1" ? 1 : 0;
            } else if (definition.Kind == "number") {
                if (value.Length == 0) {
                    config[definition.Name] = "";
                } else if (int.TryParse(value, out var number) && number >= 0) {
                    config[definition.Name] = number;
                } else {
                    throw new AiProviderValidationException($"{definition.Label} must be a non-negative integer.");
                }
            } else if (definition.Kind == "url") {
                if (value.Length != 0 && (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))) {
                    throw new AiProviderValidationException($"{definition.Label} must be an HTTP or HTTPS URL.");
                }
                config[definition.Name] = value;
            } else {
                config[definition.Name] = value;
            }
        }

        foreach (var definition in definitions.Values.Where(definition => definition.Required)) {
            if (string.IsNullOrWhiteSpace(ToFormValue(config[definition.Name]))) {
                throw new AiProviderValidationException($"{definition.Label} is required.");
            }
        }

        ValidateRateLimit(config, "enableglobalratelimit", "globalratelimit", "Global requests per hour");
        ValidateRateLimit(config, "enableuserratelimit", "userratelimit", "User requests per hour");
        return config.ToJsonString();
    }

    public static string Version(string name, string configJson) {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(name + "\n" + configJson));
        return Convert.ToHexString(hash);
    }

    private static void ValidateRateLimit(JsonObject config, string enabledName, string limitName, string label) {
        if (ToFormValue(config[enabledName]) != "1") {
            return;
        }
        if (!int.TryParse(ToFormValue(config[limitName]), out var limit) || limit <= 0) {
            throw new AiProviderValidationException($"{label} must be a positive integer when enabled.");
        }
    }

    private static JsonObject ParseConfig(string configJson) {
        return JsonNode.Parse(configJson) as JsonObject ??
            throw new AiProviderValidationException("The stored provider configuration is not a JSON object.");
    }

    private static string? ToFormValue(JsonNode? node) {
        if (node is null) {
            return null;
        }
        var value = node.ToJsonString();
        if (value == "true") return "1";
        if (value == "false") return "0";
        if (value.StartsWith('"')) return node.GetValue<string>();
        return value;
    }
}
