using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Synvanta.Automation.Contracts;

namespace Synvanta.Automation.Persistence.Sqlite;

internal static class PersistenceJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize<T>(T value)
    {
        return JsonSerializer.Serialize(value, Options);
    }

    public static T Deserialize<T>(string json)
    {
        return JsonSerializer.Deserialize<T>(json, Options)
            ?? throw new InvalidOperationException($"Persisted JSON for '{typeof(T).Name}' was null.");
    }

    public static string ToDatabase(UtcInstant value) => value.Value.ToString("O", CultureInfo.InvariantCulture);

    public static UtcInstant FromDatabase(string value)
    {
        return new UtcInstant(DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
    }

    public static string FormatInstant(UtcInstant value) => ToDatabase(value);

    public static UtcInstant ParseInstant(string value) => FromDatabase(value);

    public static string ToDatabase<T>(T value) => Serialize(value);

    public static T FromDatabase<T>(string json) => Deserialize<T>(json);

    public static byte[] Utf8(string value) => Encoding.UTF8.GetBytes(value);
}