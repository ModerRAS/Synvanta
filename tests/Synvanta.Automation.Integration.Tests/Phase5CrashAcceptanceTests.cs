using System.Diagnostics;
using System.Text.Json;
using Synvanta.Automation.TestSupport;
using Xunit;

namespace Synvanta.Automation.Integration.Tests;

public sealed class Phase5CrashAcceptanceTests
{
    [Fact]
    public async Task Hard_killed_crash_after_durable_apply_recovers_without_redispatch_then_confirms_on_polled_evidence()
    {
        var root = RepositoryRoot.Find();
        var configuration = new DirectoryInfo(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)).Parent?.Name
            ?? throw new InvalidOperationException("Unable to determine build configuration.");
        var tool = Path.Combine(root, "tests", "Tools", "CrashTestHost", "bin", configuration, "net10.0", "CrashTestHost.dll");
        Assert.True(File.Exists(tool), $"Crash harness is missing at {tool}.");

        var directory = Path.Combine(Path.GetTempPath(), "synvanta-tests", $"phase5-crash-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var database = Path.Combine(directory, "crash.db");
        var world = Path.Combine(directory, "world.json");
        var signal = Path.Combine(directory, "applied.signal");
        var crashResult = Path.Combine(directory, "crash-result.json");
        var recoverResult = Path.Combine(directory, "recover-result.json");
        try
        {
            using (var crash = StartHarness(tool, root, ["crash-after-apply", "--database", database, "--world", world, "--signal", signal, "--result", crashResult]))
            {
                var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
                while (!File.Exists(signal) && !crash.HasExited && DateTime.UtcNow < deadline)
                {
                    await Task.Delay(25);
                }

                if (!File.Exists(signal))
                {
                    crash.Kill(entireProcessTree: true);
                    await crash.WaitForExitAsync();
                    Assert.Fail($"Crash harness did not reach the durable post-apply barrier. stderr: {await crash.StandardError.ReadToEndAsync()}");
                }

                Assert.False(crash.HasExited, "Harness should be blocked at the deliberate post-apply barrier.");
                crash.Kill(entireProcessTree: true);
                using var crashExitTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await crash.WaitForExitAsync(crashExitTimeout.Token);
                Assert.True(crash.HasExited);
            }

            // The fictional world effect is already durable even though the receipt transaction never committed.
            using (var applied = JsonDocument.Parse(await File.ReadAllTextAsync(world)))
            {
                var appliedRoot = applied.RootElement;
                Assert.Equal(990, appliedRoot.GetProperty("accountBalance").GetInt64());
                Assert.Equal(4, appliedRoot.GetProperty("itemCount").GetInt64());
                Assert.Equal(1, appliedRoot.GetProperty("position").GetInt64());
                var appliedEvent = appliedRoot.GetProperty("lastEvent");
                Assert.Equal("BuyItem", appliedEvent.GetProperty("operation").GetString());
                Assert.Equal(1, appliedEvent.GetProperty("position").GetInt64());
                Assert.Equal(990, appliedEvent.GetProperty("accountBalance").GetInt64());
                Assert.Equal(4, appliedEvent.GetProperty("itemCount").GetInt64());
            }

            var recover = await RunHarnessAsync(tool, root, ["recover", "--database", database, "--world", world, "--result", recoverResult]);
            Assert.True(recover.ExitCode == 0, $"Recovery child failed ({recover.ExitCode}). stdout: {recover.StdOut} stderr: {recover.StdErr}");
            Assert.Contains("recovery=True", recover.StdOut, StringComparison.Ordinal);
            using var recoverDocument = JsonDocument.Parse(await File.ReadAllTextAsync(recoverResult));
            var summary = recoverDocument.RootElement;
            Assert.True(summary.GetProperty("recoveryReady").GetBoolean());
            Assert.Equal("Ready", summary.GetProperty("runOutcome").GetString());
            Assert.Equal(["R0", "R1", "R2", "R3", "R4", "R5", "R6", "R7"], summary.GetProperty("completedPhases").EnumerateArray().Select(static item => item.GetString()).ToArray());
            Assert.Equal("Indeterminate", summary.GetProperty("statusBeforePoll").GetString());
            Assert.Equal("Confirmed", summary.GetProperty("statusAfterPoll").GetString());
            Assert.Equal(0, summary.GetProperty("dispatchesAfterRecovery").GetInt64());
            Assert.True(summary.GetProperty("slotFree").GetBoolean());
            Assert.Equal(990, summary.GetProperty("accountBalance").GetInt64());
            Assert.Equal(4, summary.GetProperty("itemCount").GetInt64());
            Assert.Equal(1, summary.GetProperty("playerLevel").GetInt64());
            Assert.Equal(1, summary.GetProperty("polledEvents").GetInt32());

            using var finalWorld = JsonDocument.Parse(await File.ReadAllTextAsync(world));
            Assert.Equal(1, finalWorld.RootElement.GetProperty("position").GetInt64());
            Assert.Equal(1, finalWorld.RootElement.GetProperty("lastEvent").GetProperty("position").GetInt64());

            // A second clean recovery/poll must remain idempotent and never dispatch again.
            var repeat = await RunHarnessAsync(tool, root, ["recover", "--database", database, "--world", world, "--result", Path.Combine(directory, "recover-again.json")]);
            Assert.True(repeat.ExitCode == 0, repeat.StdErr);
            using var repeatDocument = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(directory, "recover-again.json")));
            Assert.Equal("Confirmed", repeatDocument.RootElement.GetProperty("statusAfterPoll").GetString());
            Assert.Equal(0, repeatDocument.RootElement.GetProperty("dispatchesAfterRecovery").GetInt64());
            using var finalWorldAgain = JsonDocument.Parse(await File.ReadAllTextAsync(world));
            Assert.Equal(1, finalWorldAgain.RootElement.GetProperty("position").GetInt64());
            Assert.Equal(1, finalWorldAgain.RootElement.GetProperty("lastEvent").GetProperty("position").GetInt64());
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static Process StartHarness(string tool, string workingDirectory, string[] arguments)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        info.ArgumentList.Add(tool);
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        return Process.Start(info) ?? throw new InvalidOperationException("Could not start crash harness.");
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunHarnessAsync(string tool, string workingDirectory, string[] arguments)
    {
        using var process = StartHarness(tool, workingDirectory, arguments);
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Crash harness did not exit within 30 seconds.");
        }

        return (process.ExitCode, await stdout, await stderr);
    }
}
