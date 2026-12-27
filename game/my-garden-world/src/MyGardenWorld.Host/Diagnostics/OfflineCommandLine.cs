using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Host.Diagnostics;

/// <summary>Offline-only command runner. It never opens sockets, reads credentials, or dispatches game actions.</summary>
public static class OfflineCommandLine
{
    public const string Help = "MyGardenWorld offline artifact inspection (no network, no game writes).\n" +
        "Usage:\n" +
        "  inspect-config <static-config-json-path>\n" +
        "  inspect-schema <game-js-text-path> [schema-name ...]\n" +
        "  --help\n" +
        "Exit codes: 0 valid/reported, 2 usage or unreadable input, 3 config/schema unavailable or invalid.";

    private static readonly JsonSerializerOptions OutputOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        if (args.Length == 0)
        {
            stderr.WriteLine(Help);
            return 2;
        }

        if (args[0] is "--help" or "-h" or "help")
        {
            stdout.WriteLine(Help);
            return 0;
        }

        return args[0] switch
        {
            "inspect-config" => InspectConfig(args, stdout, stderr),
            "inspect-schema" => InspectSchema(args, stdout, stderr),
            _ => UnknownCommand(args[0], stderr),
        };
    }

    private static int InspectConfig(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args.Length != 2)
        {
            stderr.WriteLine("Usage: inspect-config <static-config-json-path>");
            return 2;
        }

        JsonNode? raw;
        try
        {
            raw = JsonNode.Parse(File.ReadAllText(args[1], Encoding.UTF8));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            stderr.WriteLine("Unable to read static config JSON: " + exception.Message);
            return 2;
        }

        var summary = ArtifactInspector.InspectSignConfig(raw);
        WriteJson(stdout, summary);
        return summary.Available && summary.GradeConfigValid && summary.PlannerConfigValid ? 0 : 3;
    }

    private static int InspectSchema(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args.Length < 2)
        {
            stderr.WriteLine("Usage: inspect-schema <game-js-text-path> [schema-name ...]");
            return 2;
        }

        string text;
        try
        {
            text = File.ReadAllText(args[1], Encoding.UTF8);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            stderr.WriteLine("Unable to read game script text: " + exception.Message);
            return 2;
        }

        var inspection = ArtifactInspector.InspectSchemas(text, args.Skip(2).ToArray());
        WriteJson(stdout, inspection);
        return inspection.SchemaCount > 0 && inspection.Missing.Count == 0 ? 0 : 3;
    }

    private static int UnknownCommand(string command, TextWriter stderr)
    {
        stderr.WriteLine($"Unknown command '{command}'.");
        stderr.WriteLine(Help);
        return 2;
    }

    private static void WriteJson<T>(TextWriter writer, T value)
    {
        writer.WriteLine(JsonSerializer.Serialize(value, OutputOptions));
    }
}
