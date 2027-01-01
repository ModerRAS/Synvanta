using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests.Runner;

public sealed class RunnerConfigTests : IDisposable
{
    private static readonly int[] DefaultBackoff = [0, 2000, 5000, 10000, 30000];
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-config-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    private string WriteConfig(string json)
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "config.json");
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void LoadAcceptsMinimalEnvironmentConfig()
    {
        var path = WriteConfig("""{"version":1,"profileId":"p1","stateDirectory":"state","credentialSource":"environment","credentialEnvVar":"MY_SECRET"}""");
        var config = RunnerConfigLoader.Load(path);
        Assert.Equal("p1", config.ProfileId);
        Assert.Equal(20000, config.RequestTimeoutMs);
        Assert.Equal(DefaultBackoff, config.ReconnectBackoffMs);
    }

    [Fact]
    public void LoadRejectsMissingProfileId()
    {
        var path = WriteConfig("""{"version":1,"stateDirectory":"state"}""");
        Assert.Throws<RunnerConfigException>(() => RunnerConfigLoader.Load(path));
    }

    [Fact]
    public void LoadRejectsInvalidTimeout()
    {
        var path = WriteConfig("""{"version":1,"profileId":"p1","stateDirectory":"state","requestTimeoutMs":10}""");
        Assert.Throws<RunnerConfigException>(() => RunnerConfigLoader.Load(path));
    }

    [Fact]
    public void LoadRejectsNonWebSocketEndpoint()
    {
        var path = WriteConfig("""{"version":1,"profileId":"p1","stateDirectory":"state","webSocketEndpoint":"http://127.0.0.1:9"}""");
        Assert.Throws<RunnerConfigException>(() => RunnerConfigLoader.Load(path));
    }

    [Fact]
    public void LoadRejectsEnvironmentSourceWithoutEnvVar()
    {
        var path = WriteConfig("""{"version":1,"profileId":"p1","stateDirectory":"state","credentialSource":"environment"}""");
        Assert.Throws<RunnerConfigException>(() => RunnerConfigLoader.Load(path));
    }

    [Fact]
    public void LoadRejectsUnknownVersion()
    {
        var path = WriteConfig("""{"version":2,"profileId":"p1","stateDirectory":"state"}""");
        Assert.Throws<RunnerConfigException>(() => RunnerConfigLoader.Load(path));
    }

    [Fact]
    public void LoadRejectsUnknownField()
    {
        var path = WriteConfig("""{"version":1,"profileId":"p1","stateDirectory":"state","surprise":true}""");
        Assert.Throws<RunnerConfigException>(() => RunnerConfigLoader.Load(path));
    }

    [Fact]
    public void LoadRejectsEmptyExpectedProtocolVersion()
    {
        var path = WriteConfig("""{"version":1,"profileId":"p1","stateDirectory":"state","expectedProtocolVersion":""}""");
        Assert.Throws<RunnerConfigException>(() => RunnerConfigLoader.Load(path));
    }

    [Fact]
    public void LoadRejectsNonPositiveExpectedSchemaCount()
    {
        var path = WriteConfig("""{"version":1,"profileId":"p1","stateDirectory":"state","expectedSchemaCount":0}""");
        Assert.Throws<RunnerConfigException>(() => RunnerConfigLoader.Load(path));
    }
}
