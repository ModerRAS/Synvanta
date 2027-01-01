using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests.Runner;

public sealed class SingleInstanceLockTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-lock-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void SecondAcquireFailsWhileFirstHeld()
    {
        using var first = SingleInstanceLock.TryAcquire(_directory);
        Assert.NotNull(first);
        Assert.Null(SingleInstanceLock.TryAcquire(_directory));
        first.Dispose();
        using var again = SingleInstanceLock.TryAcquire(_directory);
        Assert.NotNull(again);
    }
}
