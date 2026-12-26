using System.Diagnostics;
using System.Text;
using Synvanta.Automation.TestSupport;

namespace Synvanta.Automation.Integration.Tests;

public sealed class HostCliProcessTests
{
    [Fact]
    public async Task Run_for_smoke_exits_zero_and_logs_ordered_lifecycle_events()
    {
        var result = await RunHostAsync(
            ["run", "--run-for", "00:00:00.400", "--health-interval", "00:00:00.100", "--instance-name", "cli-smoke"],
            provideDatabase: true);

        Assert.True(result.ExitCode == 0, $"Expected exit code 0 but got {result.ExitCode}. stderr: {result.StdErr}");
        Assert.Equal(string.Empty, result.StdErr);
        var events = new[]
        {
            "event=runtime.starting",
            "event=runtime.ready",
            "event=runtime.auto-stop",
            "event=runtime.stopping",
            "event=runtime.stopped",
        };
        var previousIndex = -1;
        foreach (var eventName in events)
        {
            var index = result.StdOut.IndexOf(eventName, StringComparison.Ordinal);
            Assert.True(index > previousIndex, $"Expected '{eventName}' after index {previousIndex}. Output:{Environment.NewLine}{result.StdOut}");
            previousIndex = index;
        }

        Assert.Contains("instance=cli-smoke", result.StdOut, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Invalid_configuration_exits_with_code_two_before_runtime_starts()
    {
        var result = await RunHostAsync(["--health-interval", "00:00:00.050"]);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("Runtime.HealthCheckInterval", result.StdErr, StringComparison.Ordinal);
        Assert.DoesNotContain("event=runtime.starting", result.StdOut, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Help_version_and_unknown_command_have_stable_exit_codes()
    {
        var help = await RunHostAsync(["--help"]);
        Assert.Equal(0, help.ExitCode);
        Assert.Contains("用法:", help.StdOut, StringComparison.Ordinal);
        Assert.Contains("--run-for", help.StdOut, StringComparison.Ordinal);

        var version = await RunHostAsync(["--version"]);
        Assert.Equal(0, version.ExitCode);
        Assert.Equal("Synvanta.Automation.Host 0.1.0", version.StdOut.Trim());

        var runVersion = await RunHostAsync(["run", "--version"]);
        Assert.Equal(0, runVersion.ExitCode);
        Assert.Equal("Synvanta.Automation.Host 0.1.0", runVersion.StdOut.Trim());

        var unknown = await RunHostAsync(["explode"]);
        Assert.Equal(64, unknown.ExitCode);
        Assert.Contains("Unknown command: explode", unknown.StdErr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Environment_overrides_apply_and_host_is_independent_of_working_directory()
    {
        var result = await RunHostAsync(
            [],
            new Dictionary<string, string?>
            {
                ["Runtime__RunDuration"] = "00:00:00.350",
                ["Runtime__HealthCheckInterval"] = "00:00:00.100",
                ["Runtime__InstanceName"] = "env-smoke",
            },
            Path.GetTempPath(),
            provideDatabase: true);

        Assert.True(result.ExitCode == 0, $"Expected exit code 0 but got {result.ExitCode}. stderr: {result.StdErr}");
        Assert.Equal(string.Empty, result.StdErr);
        Assert.Contains("instance=env-smoke", result.StdOut, StringComparison.Ordinal);
        Assert.Contains("event=runtime.auto-stop", result.StdOut, StringComparison.Ordinal);
        Assert.Contains("event=runtime.stopped", result.StdOut, StringComparison.Ordinal);
    }

    private static async Task<ProcessResult> RunHostAsync(
        string[] arguments,
        IReadOnlyDictionary<string, string?>? environment = null,
        string? workingDirectory = null,
        bool provideDatabase = false)
    {
        using var database = provideDatabase ? new TemporaryDatabase() : null;
        var root = RepositoryRoot.Find();
        var configuration = new DirectoryInfo(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)).Parent?.Name
            ?? throw new InvalidOperationException("Unable to determine the build configuration from the test output path.");
        var hostAssembly = Path.Combine(root, "src", "Synvanta.Automation.Host", "bin", configuration, "net10.0", "Synvanta.Automation.Host.dll");
        Assert.True(File.Exists(hostAssembly), $"Host assembly was not built: {hostAssembly}");

        var startInfo = new ProcessStartInfo
        {
            FileName = "dotnet",
            WorkingDirectory = workingDirectory ?? root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        startInfo.ArgumentList.Add(hostAssembly);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (database is not null)
        {
            startInfo.ArgumentList.Add("--database");
            startInfo.ArgumentList.Add(database.Path);
        }

        if (environment is not null)
        {
            foreach (var pair in environment)
            {
                startInfo.Environment[pair.Key] = pair.Value;
            }
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start the host process.");
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"Host process did not exit within 20 seconds. Arguments: {string.Join(' ', arguments)}");
        }

        return new ProcessResult(process.ExitCode, await standardOutput, await standardError);
    }

    private sealed record ProcessResult(int ExitCode, string StdOut, string StdErr);
}
