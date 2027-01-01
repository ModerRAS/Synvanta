using System.Text;
using System.Text.Json;

namespace MyGardenWorld.Host;

/// <summary>Redacted structured log sink. Events carry only identifiers, interfaces, keys and
/// statuses; callers must never pass secrets, tokens, raw arguments or raw sync payloads.</summary>
public interface IRunnerLog
{
    void Write(string level, string eventName, IReadOnlyDictionary<string, string?> fields);
}

public sealed class FileRunnerLog : IRunnerLog
{
    private readonly string _path;
    private readonly object _gate = new();

    public FileRunnerLog(string stateDirectory)
    {
        Directory.CreateDirectory(stateDirectory);
        _path = Path.Combine(stateDirectory, "runner.log");
    }

    public void Write(string level, string eventName, IReadOnlyDictionary<string, string?> fields)
    {
        var record = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ts"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture),
            ["level"] = level,
            ["event"] = eventName,
        };
        foreach (var pair in fields) record[pair.Key] = pair.Value;
        var line = JsonSerializer.Serialize(record);
        lock (_gate)
        {
            using var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read);
            var bytes = new UTF8Encoding(false).GetBytes(line + "\n");
            stream.Write(bytes, 0, bytes.Length);
        }
    }
}

public sealed class CollectingRunnerLog : IRunnerLog
{
    private readonly List<string> _lines = new();
    private readonly object _gate = new();

    public IReadOnlyList<string> Lines { get { lock (_gate) return _lines.ToArray(); } }
    public string Text { get { lock (_gate) return string.Join("\n", _lines); } }

    public void Write(string level, string eventName, IReadOnlyDictionary<string, string?> fields)
    {
        var record = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["level"] = level,
            ["event"] = eventName,
        };
        foreach (var pair in fields) record[pair.Key] = pair.Value;
        lock (_gate) _lines.Add(JsonSerializer.Serialize(record));
    }
}

public static class RunnerLogFields
{
    public static IReadOnlyDictionary<string, string?> Of(params (string Key, string? Value)[] fields)
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (key, value) in fields) result[key] = value;
        return result;
    }
}
