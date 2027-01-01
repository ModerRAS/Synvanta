using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Host;

/// <summary>Fail-closed configuration for the Phase 1 read-only runner. It never carries a secret:
/// credentials are referenced only by environment-variable name or protected-file path.</summary>
public sealed record RunnerConfig
{
    public required string ProfileId { get; init; }
    public required string StateDirectory { get; init; }
    public Uri? WebSocketEndpoint { get; init; }
    public string? SchemaFilePath { get; init; }
    public int? ExpectedSchemaCount { get; init; }
    public string? ExpectedProtocolVersion { get; init; }
    public string CredentialSource { get; init; } = "environment";
    public string? CredentialEnvVar { get; init; }
    public string? CredentialFilePath { get; init; }
    public int RequestTimeoutMs { get; init; } = 20000;
    public int ConnectTimeoutMs { get; init; } = 15000;
    public int MaxReconnectAttempts { get; init; } = 5;
    public IReadOnlyList<int> ReconnectBackoffMs { get; init; } = new[] { 0, 2000, 5000, 10000, 30000 };
    public double ReconnectJitter { get; init; } = 0.15;
    public IReadOnlyList<string> EnabledActions { get; init; } = Array.Empty<string>();
}

public sealed class RunnerConfigException : Exception
{
    public RunnerConfigException(string message) : base(message) { }
}

public static class RunnerConfigLoader
{
    private const int MaxRequestTimeoutMs = 120000;

    public static RunnerConfig Load(string configPath)
    {
        string text;
        try { text = File.ReadAllText(configPath, System.Text.Encoding.UTF8); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        { throw new RunnerConfigException($"Cannot read runner config '{configPath}': {exception.Message}"); }
        JsonObject root;
        try
        {
            if (JsonNode.Parse(text) is not JsonObject parsed) throw new RunnerConfigException("Runner config root must be a JSON object.");
            root = parsed;
        }
        catch (JsonException exception) { throw new RunnerConfigException("Runner config is not valid JSON: " + exception.Message); }
        string[] KnownKeys =
        [
            "version", "profileId", "stateDirectory", "webSocketEndpoint", "credentialSource",
            "credentialEnvVar", "credentialFilePath", "requestTimeoutMs", "connectTimeoutMs",
            "maxReconnectAttempts", "reconnectBackoffMs", "reconnectJitter", "enabledActions",
            "schemaFilePath", "expectedSchemaCount", "expectedProtocolVersion",
        ];
        foreach (var property in root)
            if (!KnownKeys.Contains(property.Key, StringComparer.Ordinal))
                throw new RunnerConfigException($"Unknown runner config field '{property.Key}'.");
        if (ReadInt(root, "version", 1) != 1) throw new RunnerConfigException("Unsupported runner config version.");
        var profileId = ReadString(root, "profileId");
        if (string.IsNullOrWhiteSpace(profileId) || !IsSafeProfileId(profileId))
            throw new RunnerConfigException("profileId is required and must use only letters, digits, '.', '_' and '-'. Secret values are not allowed in the config.");
        var stateDirectory = ReadString(root, "stateDirectory");
        if (string.IsNullOrWhiteSpace(stateDirectory)) throw new RunnerConfigException("stateDirectory is required.");
        Uri? endpoint = null;
        if (ReadString(root, "webSocketEndpoint") is { } endpointText)
        {
            if (!Uri.TryCreate(endpointText, UriKind.Absolute, out var parsedUri) || parsedUri.Scheme is not ("ws" or "wss"))
                throw new RunnerConfigException("webSocketEndpoint must be an absolute ws:// or wss:// URI.");
            endpoint = parsedUri;
        }
        var source = ReadString(root, "credentialSource") ?? "environment";
        if (source is not ("environment" or "dpapi-file")) throw new RunnerConfigException("credentialSource must be 'environment' or 'dpapi-file'.");
        if (source == "environment" && string.IsNullOrWhiteSpace(ReadString(root, "credentialEnvVar")))
            throw new RunnerConfigException("credentialEnvVar is required when credentialSource is 'environment'.");
        if (source == "dpapi-file" && string.IsNullOrWhiteSpace(ReadString(root, "credentialFilePath")))
            throw new RunnerConfigException("credentialFilePath is required when credentialSource is 'dpapi-file'.");
        var requestTimeout = ReadInt(root, "requestTimeoutMs", 20000);
        if (requestTimeout < 1000 || requestTimeout > MaxRequestTimeoutMs) throw new RunnerConfigException("requestTimeoutMs must be between 1000 and 120000.");
        var connectTimeout = ReadInt(root, "connectTimeoutMs", 15000);
        if (connectTimeout < 1000 || connectTimeout > MaxRequestTimeoutMs) throw new RunnerConfigException("connectTimeoutMs must be between 1000 and 120000.");
        var maxReconnect = ReadInt(root, "maxReconnectAttempts", 5);
        if (maxReconnect < 0 || maxReconnect > 10) throw new RunnerConfigException("maxReconnectAttempts must be between 0 and 10.");
        var backoff = (IReadOnlyList<int>?)ReadIntArray(root, "reconnectBackoffMs") ?? new[] { 0, 2000, 5000, 10000, 30000 };
        if (backoff.Any(value => value < 0 || value > 300000)) throw new RunnerConfigException("reconnectBackoffMs entries must be between 0 and 300000.");
        var jitter = ReadDouble(root, "reconnectJitter", 0.15);
        if (jitter < 0 || jitter > 0.5) throw new RunnerConfigException("reconnectJitter must be between 0 and 0.5.");
        var enabled = (IReadOnlyList<string>?)ReadStringArray(root, "enabledActions") ?? Array.Empty<string>();
        if (enabled.Any(string.IsNullOrWhiteSpace)) throw new RunnerConfigException("enabledActions entries must be non-empty.");
        if (ReadString(root, "expectedProtocolVersion") is { } expectedProtocolVersion && string.IsNullOrWhiteSpace(expectedProtocolVersion))
            throw new RunnerConfigException("expectedProtocolVersion must be non-empty when present.");
        if (ReadNullableInt(root, "expectedSchemaCount") is int expectedSchemaCount && expectedSchemaCount < 1)
            throw new RunnerConfigException("expectedSchemaCount must be at least 1 when present.");
        return new RunnerConfig
        {
            ProfileId = profileId,
            StateDirectory = stateDirectory,
            WebSocketEndpoint = endpoint,
            SchemaFilePath = ReadString(root, "schemaFilePath"),
            ExpectedSchemaCount = ReadNullableInt(root, "expectedSchemaCount"),
            ExpectedProtocolVersion = ReadString(root, "expectedProtocolVersion"),
            CredentialSource = source,
            CredentialEnvVar = ReadString(root, "credentialEnvVar"),
            CredentialFilePath = ReadString(root, "credentialFilePath"),
            RequestTimeoutMs = requestTimeout,
            ConnectTimeoutMs = connectTimeout,
            MaxReconnectAttempts = maxReconnect,
            ReconnectBackoffMs = backoff,
            ReconnectJitter = jitter,
            EnabledActions = enabled,
        };
    }

    public static bool IsSafeProfileId(string value) => value.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or '-');

    private static string? ReadString(JsonObject root, string key)
    {
        if (!root.TryGetPropertyValue(key, out var node) || node is null) return null;
        if (node is JsonValue value && value.TryGetValue<string>(out var text)) return text;
        throw new RunnerConfigException($"Config field '{key}' must be a string.");
    }

    private static int ReadInt(JsonObject root, string key, int fallback)
    {
        if (!root.TryGetPropertyValue(key, out var node) || node is null) return fallback;
        if (node is JsonValue value && value.TryGetValue<int>(out var number)) return number;
        throw new RunnerConfigException($"Config field '{key}' must be an integer.");
    }

    private static int? ReadNullableInt(JsonObject root, string key)
    {
        if (!root.TryGetPropertyValue(key, out var node) || node is null) return null;
        if (node is JsonValue value && value.TryGetValue<int>(out var number)) return number;
        throw new RunnerConfigException($"Config field '{key}' must be an integer.");
    }

    private static double ReadDouble(JsonObject root, string key, double fallback)
    {
        if (!root.TryGetPropertyValue(key, out var node) || node is null) return fallback;
        if (node is JsonValue value && value.TryGetValue<double>(out var number)) return number;
        throw new RunnerConfigException($"Config field '{key}' must be a number.");
    }

    private static List<int>? ReadIntArray(JsonObject root, string key)
    {
        if (!root.TryGetPropertyValue(key, out var node) || node is null) return null;
        if (node is not JsonArray array) throw new RunnerConfigException($"Config field '{key}' must be an array of integers.");
        var values = new List<int>();
        foreach (var item in array)
        {
            if (item is not JsonValue value || !value.TryGetValue<int>(out var number))
                throw new RunnerConfigException($"Config field '{key}' must be an array of integers.");
            values.Add(number);
        }
        return values;
    }

    private static List<string>? ReadStringArray(JsonObject root, string key)
    {
        if (!root.TryGetPropertyValue(key, out var node) || node is null) return null;
        if (node is not JsonArray array) throw new RunnerConfigException($"Config field '{key}' must be an array of strings.");
        var values = new List<string>();
        foreach (var item in array)
        {
            if (item is not JsonValue value || !value.TryGetValue<string>(out var text))
                throw new RunnerConfigException($"Config field '{key}' must be an array of strings.");
            values.Add(text);
        }
        return values;
    }
}
