using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Synvanta.Automation.Contracts.Recovery;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Host;
using Synvanta.Automation.Persistence.Sqlite;
using Synvanta.Automation.Runtime;
using Synvanta.Automation.TestSupport;
using Xunit;

namespace Synvanta.Automation.Integration.Tests;

public sealed class Phase4HostTests
{
    [Fact]
    public void Exclusive_host_lease_blocks_second_build_and_is_released_by_dispose()
    {
        using var database = new TemporaryDatabase();
        var lockPath = Path.GetFullPath(database.Path) + ".host.lock";
        var first = HostApplication.Build(["--database", database.Path]);
        try
        {
            Assert.True(File.Exists(lockPath));
            var unavailable = Assert.Throws<HostLeaseUnavailableException>(() => HostApplication.Build(["--database", database.Path]));
            Assert.Equal(lockPath, unavailable.LockPath);
            var direct = Assert.Throws<HostLeaseUnavailableException>(() => SqliteHostLease.Acquire(database.Path));
            Assert.Equal(lockPath, direct.LockPath);
        }
        finally
        {
            first.Dispose();
        }

        // The lock file may remain, but the exclusive handle is gone and a new host can own it.
        using (var second = HostApplication.Build(["--database", database.Path]))
        {
            Assert.NotNull(second);
            Assert.Throws<HostLeaseUnavailableException>(() => SqliteHostLease.Acquire(database.Path));
        }

        try
        {
            File.Delete(lockPath);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task Supervisor_stays_gated_in_recovering_until_retry_succeeds()
    {
        using var database = new TemporaryDatabase();
        var attempts = 0;
        var flaky = new DelegateRecoveryManager(() => Interlocked.Increment(ref attempts) >= 2);
        using var host = HostApplication.Build(
        [
            "--instance-name", "lead-recovery-retry",
            "--database", database.Path,
            "--recovery-interval", "00:00:00.100",
            "--health-interval", "00:00:00.100",
            "--shutdown-timeout", "00:00:02",
            "--action-interval", "00:00:00.100",
            "--strategy-interval", "00:00:00.100",
            "--scheduler-interval", "00:00:00.100",
        ], builder =>
        {
            builder.Services.RemoveAll<IRecoveryManager>();
            builder.Services.AddSingleton<IRecoveryManager>(flaky);
        });
        var gate = host.Services.GetRequiredService<IRuntimeGate>();
        var health = host.Services.GetRequiredService<IRuntimeHealth>();

        await host.StartAsync();
        try
        {
            Assert.False(gate.IsReady);
            Assert.True(gate.IsRecovering);
            Assert.Equal(1, Volatile.Read(ref attempts));
            Assert.Equal(RuntimeLifecycleState.Recovering, health.Current.State);
            Assert.NotEqual(RuntimeHealthStatus.Healthy, health.Current.Status);

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (!gate.IsReady)
            {
                await Task.Delay(20, timeout.Token);
            }

            Assert.True(Volatile.Read(ref attempts) >= 2);
            Assert.False(gate.IsRecovering);
            Assert.Equal(RuntimeLifecycleState.Ready, health.Current.State);
            Assert.Equal(RuntimeHealthStatus.Healthy, health.Current.Status);
        }
        finally
        {
            await host.StopAsync();
        }

        Assert.False(gate.IsReady);
        Assert.Equal(RuntimeLifecycleState.Stopped, health.Current.State);
    }

    private sealed class DelegateRecoveryManager(Func<bool> attempt) : IRecoveryManager
    {
        public ValueTask<bool> TryRecoverAsync(CancellationToken cancellationToken = default)
            => ValueTask.FromResult(attempt());

        public ValueTask<RecoveryRun?> GetLatestRunAsync(CancellationToken cancellationToken = default)
            => ValueTask.FromResult<RecoveryRun?>(null);
    }
}
