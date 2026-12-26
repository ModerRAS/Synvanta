using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.Recovery;
using Synvanta.Automation.Contracts.Replay;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.Scheduling;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using Synvanta.Automation.Core.Actions;
using Synvanta.Automation.Core.Decisions;
using Synvanta.Automation.Core.Replay;
using Synvanta.Automation.Core.Verification;
using Synvanta.Automation.Host;
using Synvanta.Automation.Persistence.Sqlite;
using Synvanta.Automation.TestSupport;

namespace Synvanta.Automation.Integration.Tests;

public sealed class Phase4ReplayAndHostTests
{
    [Fact]
    public async Task Replay_host_composition_root_exposes_no_runtime_or_write_services()
    {
        using var directory = new TestDirectory();
        var databasePath = Path.Combine(directory.Path, "isolation.db");
        new SqliteDatabase(databasePath).EnsureCreated();
        using var provider = ReplayHost.Build(databasePath);

        Type[] forbidden =
        [
            typeof(IActionExecutor),
            typeof(IExternalSystemAdapter),
            typeof(IUnitOfWork),
            typeof(IObservationPipeline),
            typeof(IDecisionPipeline),
            typeof(IActionDispatcher),
            typeof(IScheduler),
            typeof(IRuntimeGate),
            typeof(IObservationSource),
            typeof(IRecoveryManager),
            typeof(IVerificationCoordinator),
            typeof(IActionVerifier),
        ];

        foreach (var serviceType in forbidden)
        {
            Assert.Null(provider.GetService(serviceType));
            var exception = Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService(serviceType));
            Assert.Contains("No service for type", exception.Message, StringComparison.Ordinal);
        }

        Assert.NotNull(provider.GetService<IReplayDataSource>());
        Assert.NotNull(provider.GetService<ReplayEngine>());

        var missingPath = Path.Combine(directory.Path, "missing-isolation.db");
        using var missingProvider = ReplayHost.Build(missingPath);
        Assert.Throws<FileNotFoundException>(() => missingProvider.GetRequiredService<IReplayDataSource>());
        Assert.False(File.Exists(missingPath));
    }

    [Fact]
    public async Task Replay_of_confirmed_action_history_is_read_only_and_leaves_database_unchanged()
    {
        using var directory = new TestDirectory();
        var databasePath = Path.Combine(directory.Path, "history.db");
        await CreateHistoryDatabaseAsync(databasePath);

        var hashBefore = Sha256Hex(databasePath);
        var rowsBefore = await ReadTableRowCountsAsync(databasePath);
        Assert.Equal(2L, rowsBefore["observations"]);
        Assert.Equal(1L, rowsBefore["actions"]);
        Assert.True(rowsBefore["decisions"] >= 1);

        ReplayReport report;
        await using (var provider = ReplayHost.Build(databasePath))
        {
            var engine = provider.GetRequiredService<ReplayEngine>();
            report = await engine.RunAsync(new ReplayRequest());
        }

        Assert.True(report.ReadOnly);
        Assert.Equal(2, report.ObservationsReplayed);
        Assert.True(report.DecisionsChecked >= 1);
        Assert.Equal(report.DecisionsChecked, report.DecisionsMatched);
        Assert.Equal(1, report.ActionsChecked);
        Assert.Equal(0, report.Mismatches);
        Assert.DoesNotContain(report.Findings, static finding => finding.Severity == "Error");
        Assert.All(report.Decisions, static decision => Assert.True(decision.Valid, decision.Detail));
        Assert.Equal(2, report.Projections.Count);
        Assert.Equal(report.Projections.Count, report.Projections.Select(static p => p.ThroughIngestSequence).Distinct().Count());

        var hashAfter = Sha256Hex(databasePath);
        var rowsAfter = await ReadTableRowCountsAsync(databasePath);
        Assert.Equal(hashBefore, hashAfter);
        Assert.Equal(rowsBefore, rowsAfter);
    }

    [Fact]
    public async Task Replay_cli_writes_json_report_and_honors_from_to_range()
    {
        using var directory = new TestDirectory();
        var databasePath = Path.Combine(directory.Path, "cli-history.db");
        await CreateHistoryDatabaseAsync(databasePath);
        var hashBefore = Sha256Hex(databasePath);
        var reportPath = Path.Combine(directory.Path, "reports", "replay.json");

        var result = await RunHostProcessAsync(
        [
            "replay",
            "--database", databasePath,
            "--output", reportPath,
            "--from", "2026-04-05T06:00:00Z",
            "--to", "2026-04-05T07:00:00Z",
        ],
        TimeSpan.FromSeconds(20));

        Assert.True(result.ExitCode == 0, $"Expected exit code 0 but got {result.ExitCode}. stderr: {result.StdErr}");
        Assert.Equal(string.Empty, result.StdErr);
        Assert.Contains("readOnly=true", result.StdOut, StringComparison.Ordinal);
        Assert.Contains("mismatches=0", result.StdOut, StringComparison.Ordinal);
        Assert.True(File.Exists(reportPath));
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(reportPath));
        var root = document.RootElement;
        Assert.True(root.GetProperty("readOnly").GetBoolean());
        Assert.Equal(0, root.GetProperty("mismatches").GetInt32());
        Assert.Equal(2, root.GetProperty("observationsReplayed").GetInt32());
        Assert.Equal(1, root.GetProperty("actionsChecked").GetInt32());
        Assert.True(root.GetProperty("decisionsChecked").GetInt32() >= 1);
        Assert.Equal(root.GetProperty("decisionsChecked").GetInt32(), root.GetProperty("decisionsMatched").GetInt32());
        Assert.Equal(new DateTimeOffset(2026, 4, 5, 6, 0, 0, TimeSpan.Zero), DateTimeOffset.Parse(root.GetProperty("from").GetString()!, CultureInfo.InvariantCulture));
        Assert.Equal(new DateTimeOffset(2026, 4, 5, 7, 0, 0, TimeSpan.Zero), DateTimeOffset.Parse(root.GetProperty("to").GetString()!, CultureInfo.InvariantCulture));
        Assert.Equal(hashBefore, Sha256Hex(databasePath));
    }

    [Fact]
    public async Task Replay_cli_invalid_inputs_return_nonzero_and_never_create_database()
    {
        using var directory = new TestDirectory();
        var missingDatabase = Path.Combine(directory.Path, "does-not-exist.db");
        var reportPath = Path.Combine(directory.Path, "never-written.json");

        var missingDatabaseResult = await RunHostProcessAsync(
            ["replay", "--database", missingDatabase, "--output", reportPath],
            TimeSpan.FromSeconds(20));
        Assert.Equal(HostCli.ExitRuntimeFailure, missingDatabaseResult.ExitCode);
        Assert.Contains("Replay failed", missingDatabaseResult.StdErr, StringComparison.Ordinal);
        Assert.False(File.Exists(missingDatabase));
        Assert.False(File.Exists(reportPath));

        var missingOptionValue = await RunHostProcessAsync(["replay", "--database"], TimeSpan.FromSeconds(20));
        Assert.Equal(HostCli.ExitUsage, missingOptionValue.ExitCode);
        Assert.Contains("Missing value for replay option", missingOptionValue.StdErr, StringComparison.Ordinal);

        var unknownOption = await RunHostProcessAsync(["replay", "--unknown", "value"], TimeSpan.FromSeconds(20));
        Assert.Equal(HostCli.ExitUsage, unknownOption.ExitCode);
        Assert.Contains("Unknown replay option", unknownOption.StdErr, StringComparison.Ordinal);

        var missingDatabaseOption = await RunHostProcessAsync(["replay", "--output", reportPath], TimeSpan.FromSeconds(20));
        Assert.Equal(HostCli.ExitInvalidConfiguration, missingDatabaseOption.ExitCode);
        Assert.Contains("Replay requires --database", missingDatabaseOption.StdErr, StringComparison.Ordinal);

        var invalidFrom = await RunHostProcessAsync(
            ["replay", "--database", missingDatabase, "--from", "not-a-time"],
            TimeSpan.FromSeconds(20));
        Assert.Equal(HostCli.ExitInvalidConfiguration, invalidFrom.ExitCode);
        Assert.Contains("Invalid --from instant", invalidFrom.StdErr, StringComparison.Ordinal);
        Assert.False(File.Exists(missingDatabase));

        var reversedRange = await RunHostProcessAsync(
            ["replay", "--database", missingDatabase, "--from", "2026-04-05T07:00:00Z", "--to", "2026-04-05T06:00:00Z"],
            TimeSpan.FromSeconds(20));
        Assert.Equal(HostCli.ExitInvalidConfiguration, reversedRange.ExitCode);
        Assert.Contains("--from must not be later than --to", reversedRange.StdErr, StringComparison.Ordinal);
        Assert.False(File.Exists(missingDatabase));
        Assert.False(File.Exists(reportPath));
    }

    private static async Task CreateHistoryDatabaseAsync(string destinationPath)
    {
        using var host = new Phase4TestHost();
        var initial = await host.IngestServerSnapshotAsync();
        Assert.NotNull(initial.Projection);
        var decision = await host.SubmitBuyItemAsync();
        Assert.Equal(DecisionGateOutcome.AcceptedForAction, decision.Outcome);
        var actionId = Assert.NotNull(decision.ActionId);
        Assert.Equal(1, await host.Dispatcher.DispatchPendingAsync());
        var action = await host.GetActionAsync(actionId);
        Assert.NotNull(action);
        Assert.Equal(ActionStatus.Confirmed, action.Status);

        await CheckpointWalAsync(host.DatabasePath);
        SqliteConnection.ClearAllPools();
        File.Copy(host.DatabasePath, destinationPath, overwrite: true);
    }

    private static async Task CheckpointWalAsync(string databasePath)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(0, reader.GetInt64(0));
    }

    private static string Sha256Hex(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static async Task<SortedDictionary<string, long>> ReadTableRowCountsAsync(string databasePath)
    {
        var counts = new SortedDictionary<string, long>(StringComparer.Ordinal);
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync();
        var tables = new List<string>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name;";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        foreach (var table in tables)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT COUNT(*) FROM \"{table.Replace("\"", "\"\"", StringComparison.Ordinal)}\";";
            counts[table] = Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
        }

        return counts;
    }

    private static async Task<ProcessResult> RunHostProcessAsync(string[] arguments, TimeSpan timeout)
    {
        var root = RepositoryRoot.Find();
        var configuration = new DirectoryInfo(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)).Parent?.Name
            ?? throw new InvalidOperationException("Unable to determine the build configuration from the test output path.");
        var hostAssembly = Path.Combine(root, "src", "Synvanta.Automation.Host", "bin", configuration, "net10.0", "Synvanta.Automation.Host.dll");
        Assert.True(File.Exists(hostAssembly), $"Host assembly was not built: {hostAssembly}");

        var startInfo = new ProcessStartInfo
        {
            FileName = "dotnet",
            WorkingDirectory = root,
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

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start the Host process.");
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();
        using var cancellation = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            throw new TimeoutException($"Host process did not exit within {timeout}.");
        }

        return new ProcessResult(process.ExitCode, await standardOutput, await standardError);
    }

    [Fact]
    public async Task Host_process_recovers_runs_four_actions_rejects_second_host_and_replays_with_zero_mismatch()
    {
        using var directory = new TestDirectory();
        var databasePath = Path.Combine(directory.Path, "e2e.db");
        var hostArguments = new[]
        {
            "run",
            "--instance-name", "phase4-e2e",
            "--database", databasePath,
            "--run-for", "00:00:04",
            "--poll-interval", "00:00:00.100",
            "--action-interval", "00:00:00.100",
            "--strategy-interval", "00:00:00.100",
            "--scheduler-interval", "00:00:00.100",
            "--recovery-interval", "00:00:00.100",
            "--health-interval", "00:00:00.100",
        };
        using var host = StartHostProcess(hostArguments);
        ProcessResult result;
        try
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(12);
            var confirmed = 0L;
            string? recoveryOutcome = null;
            while (DateTime.UtcNow < deadline && !host.Process.HasExited)
            {
                (confirmed, recoveryOutcome) = await TryReadHostProgressAsync(databasePath);
                if (confirmed == 4 && recoveryOutcome == "Ready")
                {
                    break;
                }

                await Task.Delay(50);
            }

            Assert.False(host.Process.HasExited, "Host exited before restoring readiness and confirming the four scheduled serial actions.");
            Assert.Equal(4, confirmed);
            Assert.Equal("Ready", recoveryOutcome);
            Assert.True(File.Exists(databasePath + ".host.lock"), "Host should hold its exclusive lease file.");

            var concurrent = await RunHostProcessAsync(
                [
                    "run",
                    "--instance-name", "phase4-e2e-intruder",
                    "--database", databasePath,
                    "--run-for", "00:00:01",
                ],
                TimeSpan.FromSeconds(8));
            Assert.NotEqual(0, concurrent.ExitCode);
            Assert.Contains("exclusive database lease", concurrent.StdErr, StringComparison.Ordinal);
            Assert.DoesNotContain("event=runtime.starting", concurrent.StdOut, StringComparison.Ordinal);
            Assert.False(host.Process.HasExited, "Second host must not disturb the running first host.");

            result = await host.WaitForExitAsync(TimeSpan.FromSeconds(15));
        }
        catch
        {
            host.KillIfRunning();
            throw;
        }

        Assert.True(result.ExitCode == 0, $"Expected graceful host exit 0 but got {result.ExitCode}. stderr: {result.StdErr}");
        Assert.Contains("event=runtime.ready instance=phase4-e2e", result.StdOut, StringComparison.Ordinal);
        Assert.Contains("event=runtime.stopped instance=phase4-e2e", result.StdOut, StringComparison.Ordinal);
        Assert.Equal(string.Empty, result.StdErr);

        Assert.Equal(4, await ReadLongScalarAsync(databasePath, "SELECT COUNT(*) FROM actions WHERE status = 'Confirmed' AND final_status = 'Confirmed' AND dispatch_attempt_count = 1 AND dispatch_time IS NOT NULL;"));
        Assert.Equal(2, await ReadLongScalarAsync(databasePath, "SELECT COUNT(*) FROM actions WHERE action_type = 'BuyItem' AND status = 'Confirmed';"));
        Assert.Equal(2, await ReadLongScalarAsync(databasePath, "SELECT COUNT(*) FROM actions WHERE action_type = 'GainExperience' AND status = 'Confirmed';"));
        Assert.Equal(0, await ReadLongScalarAsync(databasePath, "SELECT COUNT(*) FROM actions WHERE status NOT IN ('Confirmed', 'Rejected', 'Failed', 'Cancelled');"));

        var phasesJson = await ReadTextScalarAsync(databasePath, "SELECT phases_json FROM recovery_runs ORDER BY started_at DESC, rowid DESC LIMIT 1;");
        Assert.NotNull(phasesJson);
        using (var phasesDocument = JsonDocument.Parse(phasesJson))
        {
            var phases = phasesDocument.RootElement.EnumerateArray().ToArray();
            Assert.Equal(8, phases.Length);
            for (var index = 0; index < 8; index++)
            {
                Assert.Equal($"R{index}", phases[index].GetProperty("phase").GetString());
                Assert.Equal("Completed", phases[index].GetProperty("outcome").GetString());
            }
        }

        var reportPath = Path.Combine(directory.Path, "e2e-replay.json");
        var replay = await RunHostProcessAsync(
            ["replay", "--database", databasePath, "--output", reportPath],
            TimeSpan.FromSeconds(15));
        Assert.True(replay.ExitCode == 0, $"Replay process failed with {replay.ExitCode}. stdout: {replay.StdOut} stderr: {replay.StdErr}");
        Assert.Contains("readOnly=true", replay.StdOut, StringComparison.Ordinal);
        Assert.True(File.Exists(reportPath));

        using (var report = JsonDocument.Parse(await File.ReadAllTextAsync(reportPath)))
        {
            var root = report.RootElement;
            Assert.True(root.GetProperty("readOnly").GetBoolean());
            Assert.Equal(0, root.GetProperty("mismatches").GetInt32());
            Assert.True(root.GetProperty("observationsReplayed").GetInt32() >= 1);
            Assert.Equal(4, root.GetProperty("actionsChecked").GetInt32());
            Assert.Equal(4, root.GetProperty("decisionsChecked").GetInt32());
            Assert.Equal(4, root.GetProperty("decisionsMatched").GetInt32());
            Assert.DoesNotContain(root.GetProperty("findings").EnumerateArray(), static finding => finding.GetProperty("severity").GetString() == "Error");
        }
    }

    private static HostProcess StartHostProcess(string[] arguments)
    {
        var assemblyPath = typeof(Phase4ReplayAndHostTests).Assembly.Location;
        var hostDll = Path.Combine(Path.GetDirectoryName(assemblyPath)!, "Synvanta.Automation.Host.dll");
        Assert.True(File.Exists(hostDll), $"Missing host assembly at {hostDll}.");
        var startInfo = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(assemblyPath)!,
        };
        startInfo.ArgumentList.Add(hostDll);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        var process = Process.Start(startInfo);
        Assert.NotNull(process);
        return new HostProcess(process);
    }

    private static async Task<(long Confirmed, string? RecoveryOutcome)> TryReadHostProgressAsync(string databasePath)
    {
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
                DefaultTimeout = 2,
            }.ToString());
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT (SELECT COUNT(*) FROM actions WHERE status = 'Confirmed' AND final_status = 'Confirmed'), (SELECT outcome FROM recovery_runs ORDER BY started_at DESC, rowid DESC LIMIT 1);";
            await using var reader = await command.ExecuteReaderAsync();
            return await reader.ReadAsync() ? (reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetString(1)) : (0, null);
        }
        catch (SqliteException)
        {
            return (0, null);
        }
        catch (IOException)
        {
            return (0, null);
        }
    }

    private static async Task<long> ReadLongScalarAsync(string databasePath, string sql)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync();
        return Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    private static async Task<string?> ReadTextScalarAsync(string databasePath, string sql)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
    }

    private sealed class HostProcess(System.Diagnostics.Process process) : IDisposable
    {
        private Task<ProcessResult>? _exit;
        public System.Diagnostics.Process Process { get; } = process;

        public Task<ProcessResult> WaitForExitAsync(TimeSpan timeout)
        {
            _exit ??= CaptureExitAsync();
            return _exit;
        }

        private async Task<ProcessResult> CaptureExitAsync()
        {
            var standardOutput = Process.StandardOutput.ReadToEndAsync();
            var standardError = Process.StandardError.ReadToEndAsync();
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                await Process.WaitForExitAsync(cancellation.Token);
            }
            catch (OperationCanceledException)
            {
                KillIfRunning();
                throw new TimeoutException("Host process did not exit within the expected timeout.");
            }

            return new ProcessResult(Process.ExitCode, await standardOutput, await standardError);
        }

        public void KillIfRunning()
        {
            try
            {
                if (!Process.HasExited)
                {
                    Process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }
        }

        public void Dispose()
        {
            KillIfRunning();
            Process.Dispose();
        }
    }

    private sealed record ProcessResult(int ExitCode, string StdOut, string StdErr);

    private sealed class TestDirectory : IDisposable
    {
        public TestDirectory()
        {
            var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "synvanta-tests");
            Directory.CreateDirectory(root);
            Path = System.IO.Path.Combine(root, $"phase4-replay-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (Directory.Exists(Path))
                    {
                        Directory.Delete(Path, recursive: true);
                    }

                    return;
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }

                Thread.Sleep(100);
            }
        }
    }
}
