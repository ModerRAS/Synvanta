using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests.Runner;

public sealed class RunnerCommandLineTests : IDisposable
{
    private static readonly string[] ShopBuyActions = ["gs.shop.buy"];
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-cli-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    private string WriteConfig(string[]? enabledActions = null)
    {
        Directory.CreateDirectory(_directory);
        var fields = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["version"] = 1,
            ["profileId"] = "p1",
            ["stateDirectory"] = _directory,
            ["credentialSource"] = "environment",
            ["credentialEnvVar"] = "MGW_CLI_TEST",
        };
        if (enabledActions is not null) fields["enabledActions"] = enabledActions;
        var path = Path.Combine(_directory, "config.json");
        File.WriteAllText(path, JsonSerializer.Serialize(fields));
        return path;
    }

    private static async Task<int> Run(params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        return await RunnerCommandLine.RunAsync(args, stdout, stderr);
    }

    [Fact]
    public async Task UnknownCommandIsUsageError()
    {
        Assert.Equal(1, await Run("bogus"));
    }

    [Fact]
    public async Task MissingConfigFileIsConfigError()
    {
        Assert.Equal(2, await Run("sync", Path.Combine(_directory, "nope.json")));
    }

    [Fact]
    public async Task RunWithNoEnabledActionsIsRefused()
    {
        Assert.Equal(3, await Run("run", WriteConfig()));
    }

    [Fact]
    public async Task RunWithEnabledActionsStillRefusedInPhase1()
    {
        Assert.Equal(3, await Run("run", WriteConfig(ShopBuyActions)));
    }

    [Fact]
    public async Task RunWithUnknownIntentIsRefused()
    {
        var path = WriteConfig(ShopBuyActions);
        new IntentJournal(_directory).Append(new WriteIntent("i-1", "p1", "gs.shop.buy", IntentState.Unknown, "fp"));
        Assert.Equal(3, await Run("run", path));
    }

    [Fact]
    public async Task SyncWithUnverifiedGatewayReportsProtocolGap()
    {
        var schemaPath = Path.Combine(_directory, "schemas.js");
        Directory.CreateDirectory(_directory);
        File.WriteAllText(schemaPath, "mo.DS.setSingle(\"G.TestSnapshot\", {name:0});");
        var path = WriteConfig();
        var config = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        config["schemaFilePath"] = schemaPath;
        config["expectedSchemaCount"] = 1;
        config["expectedProtocolVersion"] = SyncService.SupportedProtocolVersion;
        File.WriteAllText(path, config.ToJsonString());
        Environment.SetEnvironmentVariable("MGW_CLI_TEST", "cli-test-secret");
        try
        {
            Assert.Equal(4, await Run("sync", path));
        }
        finally
        {
            Environment.SetEnvironmentVariable("MGW_CLI_TEST", null);
        }
    }

    [Fact]
    public async Task SyncFailureIsControlledExitWithoutStackTraceOrSecret()
    {
        var schemaPath = Path.Combine(_directory, "schemas.js");
        Directory.CreateDirectory(_directory);
        File.WriteAllText(schemaPath, "mo.DS.setSingle(\"G.TestSnapshot\", {name:0});");
        var path = WriteConfig();
        var config = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        config["schemaFilePath"] = schemaPath;
        config["expectedSchemaCount"] = 1;
        config["expectedProtocolVersion"] = SyncService.SupportedProtocolVersion;
        File.WriteAllText(path, config.ToJsonString());
        Environment.SetEnvironmentVariable("MGW_CLI_TEST", "cli-test-secret");
        try
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            var exitCode = await RunnerCommandLine.RunAsync(new[] { "sync", path }, stdout, stderr);
            Assert.Equal(4, exitCode);
            Assert.Contains("protocol gap", stderr.ToString(), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("StackTrace", stderr.ToString());
            Assert.DoesNotContain(" at MyGardenWorld", stderr.ToString());
            Assert.DoesNotContain("cli-test-secret", stderr.ToString());
            Assert.DoesNotContain("cli-test-secret", stdout.ToString());
        }
        finally
        {
            Environment.SetEnvironmentVariable("MGW_CLI_TEST", null);
        }
    }
}
