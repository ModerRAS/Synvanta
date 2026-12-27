using System.Text.Json;
using MyGardenWorld.Host.Diagnostics;

namespace MyGardenWorld.Game.Tests;

public sealed class OfflineCommandLineTests
{
    private const string SchemaScript = """
        mo.DS.setSingle("G.ISign", {uid:0,doneCount:4,lTime:"6:Date"});
        mo.DS.setSingle("G.ISignExt", {signMap:0});
        """;

    private static string CreateTempFile(string content)
    {
        var path = Path.Combine(Path.GetTempPath(), $"mygarden-cli-{Guid.NewGuid():N}.txt");
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void Inspect_config_reports_the_resolved_sign_summary_as_json()
    {
        var path = CreateTempFile(SignTestStaticConfig.Valid);
        try
        {
            var stdout = new StringWriter();
            var stderr = new StringWriter();

            var exitCode = OfflineCommandLine.Run(["inspect-config", path], stdout, stderr);

            Assert.Equal(0, exitCode);
            Assert.Equal(string.Empty, stderr.ToString());
            using var document = JsonDocument.Parse(stdout.ToString());
            var root = document.RootElement;
            Assert.True(root.GetProperty("available").GetBoolean());
            Assert.True(root.GetProperty("gradeConfigValid").GetBoolean());
            Assert.True(root.GetProperty("plannerConfigValid").GetBoolean());
            Assert.Equal([7, 14, 28], root.GetProperty("gradeDays").EnumerateArray().Select(element => element.GetInt32()));
            Assert.Equal(0, root.GetProperty("dailyTierCount").GetInt32());
            Assert.Equal(3, root.GetProperty("gradeTierCount").GetInt32());
            Assert.Equal(1, root.GetProperty("patchCostItemId").GetInt32());
            Assert.False(root.GetProperty("patchEnables").GetBoolean());
        }
        finally
        {
            TryDelete(path);
        }
    }

    [Fact]
    public void Inspect_config_returns_exit_three_for_invalid_grades_and_exit_two_for_unreadable_input()
    {
        var invalidPath = CreateTempFile(SignTestStaticConfig.InvalidGrades);
        var malformedPath = CreateTempFile("{not-json");
        try
        {
            var invalidOut = new StringWriter();
            var invalidErr = new StringWriter();
            var invalidExit = OfflineCommandLine.Run(["inspect-config", invalidPath], invalidOut, invalidErr);
            using var invalidDocument = JsonDocument.Parse(invalidOut.ToString());
            Assert.Equal(3, invalidExit);
            Assert.Equal(string.Empty, invalidErr.ToString());
            Assert.True(invalidDocument.RootElement.GetProperty("available").GetBoolean());
            Assert.False(invalidDocument.RootElement.GetProperty("gradeConfigValid").GetBoolean());
            Assert.False(invalidDocument.RootElement.GetProperty("plannerConfigValid").GetBoolean());

            var missingOut = new StringWriter();
            var missingErr = new StringWriter();
            Assert.Equal(2, OfflineCommandLine.Run(
                ["inspect-config", Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.json")], missingOut, missingErr));
            Assert.Equal(string.Empty, missingOut.ToString());
            Assert.Contains("Unable to read", missingErr.ToString(), StringComparison.Ordinal);

            var malformedOut = new StringWriter();
            var malformedErr = new StringWriter();
            Assert.Equal(2, OfflineCommandLine.Run(["inspect-config", malformedPath], malformedOut, malformedErr));
            Assert.Equal(string.Empty, malformedOut.ToString());
            Assert.Contains("Unable to read", malformedErr.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(invalidPath);
            TryDelete(malformedPath);
        }
    }

    [Fact]
    public void Inspect_schema_reports_requested_fields_and_missing_names_with_documented_exit_codes()
    {
        var path = CreateTempFile(SchemaScript);
        try
        {
            var missingOut = new StringWriter();
            var missingErr = new StringWriter();
            var missingExit = OfflineCommandLine.Run(
                ["inspect-schema", path, "G.ISign", "G.Missing"], missingOut, missingErr);
            using var missingDocument = JsonDocument.Parse(missingOut.ToString());
            var missingRoot = missingDocument.RootElement;
            Assert.Equal(3, missingExit);
            Assert.Equal(string.Empty, missingErr.ToString());
            Assert.Equal(2, missingRoot.GetProperty("schemaCount").GetInt32());
            var requested = Assert.Single(missingRoot.GetProperty("requested").EnumerateArray());
            Assert.Equal("G.ISign", requested.GetProperty("name").GetString());
            Assert.Equal(["uid", "doneCount", "lTime"], requested.GetProperty("fields").EnumerateArray().Select(field => field.GetProperty("name").GetString()!));
            Assert.Equal("Date", requested.GetProperty("fields")[2].GetProperty("type").GetString());
            Assert.Equal(["G.Missing"], missingRoot.GetProperty("missing").EnumerateArray().Select(name => name.GetString()!));

            var validOut = new StringWriter();
            var validErr = new StringWriter();
            var validExit = OfflineCommandLine.Run(["inspect-schema", path, "G.ISign"], validOut, validErr);
            using var validDocument = JsonDocument.Parse(validOut.ToString());
            Assert.Equal(0, validExit);
            Assert.Equal(string.Empty, validErr.ToString());
            Assert.Empty(validDocument.RootElement.GetProperty("missing").EnumerateArray());
        }
        finally
        {
            TryDelete(path);
        }
    }

    [Fact]
    public void Help_is_success_while_empty_or_unknown_commands_fail_with_usage()
    {
        var helpOut = new StringWriter();
        Assert.Equal(0, OfflineCommandLine.Run(["--help"], helpOut, new StringWriter()));
        Assert.Contains("inspect-config", helpOut.ToString(), StringComparison.Ordinal);

        var noArgsOut = new StringWriter();
        var noArgsErr = new StringWriter();
        Assert.Equal(2, OfflineCommandLine.Run([], noArgsOut, noArgsErr));
        Assert.Equal(string.Empty, noArgsOut.ToString());
        Assert.Contains("Usage:", noArgsErr.ToString(), StringComparison.Ordinal);

        var unknownErr = new StringWriter();
        Assert.Equal(2, OfflineCommandLine.Run(["does-not-exist"], new StringWriter(), unknownErr));
        Assert.Contains("Unknown command", unknownErr.ToString(), StringComparison.Ordinal);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
