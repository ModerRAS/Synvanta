using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests.Runner;

public sealed class CredentialProviderTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-cred-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public async Task EnvironmentProviderRejectsMissingVariable()
    {
        var provider = new EnvironmentCredentialProvider("MGW_MISSING_VAR", _ => null);
        await Assert.ThrowsAsync<CredentialUnavailableException>(() => provider.LoadAsync("p1", CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task EnvironmentProviderRedactsSecretInToString()
    {
        var provider = new EnvironmentCredentialProvider("MGW_TEST", _ => "super-secret-value");
        var credential = await provider.LoadAsync("p1", CancellationToken.None);
        Assert.Equal(12, credential.Fingerprint.Length);
        Assert.DoesNotContain("super-secret-value", credential.ToString());
        Assert.Contains(credential.Fingerprint, credential.ToString());
    }

    [Fact]
    public async Task DpapiFileProviderRoundTripsOnWindows()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("DPAPI is Windows-only.");
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "credential.bin");
        var provider = new DpapiFileCredentialProvider(path);
        provider.Store("p1", "round-trip-secret");
        var loaded = await provider.LoadAsync("p1", CancellationToken.None);
        Assert.Equal("round-trip-secret", loaded.Secret);
        Assert.Equal("dpapi-file", loaded.SourceKind);
    }

    [Fact]
    public async Task DpapiFileProviderRejectsMissingFile()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("DPAPI is Windows-only.");
        var provider = new DpapiFileCredentialProvider(Path.Combine(_directory, "missing.bin"));
        await Assert.ThrowsAsync<CredentialUnavailableException>(() => provider.LoadAsync("p1", CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task DpapiFileProviderRejectsCorruptPayload()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("DPAPI is Windows-only.");
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "corrupt.bin");
        File.WriteAllBytes(path, "MGW1not-a-real-protected-blob"u8.ToArray());
        var provider = new DpapiFileCredentialProvider(path);
        await Assert.ThrowsAsync<CredentialUnavailableException>(() => provider.LoadAsync("p1", CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task DpapiFileProviderConcurrentStoresLeaveOneLoadableSecret()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("DPAPI is Windows-only.");
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "concurrent.bin");
        var provider = new DpapiFileCredentialProvider(path);
        var secrets = Enumerable.Range(0, 8).Select(i => "secret-" + i).ToArray();
        Parallel.ForEach(secrets, secret => provider.Store("p1", secret));
        var loaded = await provider.LoadAsync("p1", CancellationToken.None);
        Assert.Contains(loaded.Secret, secrets);
    }
}
