using System.Text.Json.Nodes;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.Protocol;
using Xunit;

namespace MyGardenWorld.Game.Tests.Runner;

public sealed class RunnerSyncEndToEndTests : IDisposable
{
    private static readonly string[] ExpectedIfaces = ["gs.index.login", "gs.usr.lazySync"];
    private const string SchemaText = """
        mo.DS.setSingle("G.TestSnapshot", {name:0, count:1});
        mo.DS.setSingle("G.TestSync", {name:0, count:1});
        """;

    private readonly string _stateDirectory = Path.Combine(Path.GetTempPath(), "mgw-runner-tests-" + Guid.NewGuid().ToString("N"));
    private readonly List<FakeGameWebSocketServer> _servers = new();

    public void Dispose()
    {
        foreach (var server in _servers) server.DisposeAsync().AsTask().GetAwaiter().GetResult();
        if (Directory.Exists(_stateDirectory)) Directory.Delete(_stateDirectory, recursive: true);
    }

    private sealed class FakeGateway : IGatewayLoginClient
    {
        public int Logins;
        public int? LastGsIdx { get; set; } = 730;
        public IReadOnlyList<int> KnownServerIndices { get; set; } = new[] { 730, 731 };
        public Uri Endpoint { get; set; } = new Uri("ws://127.0.0.1:1/ws");

        public ValueTask<GatewayLoginResult> LoginAsync(AccountCredential credential, RunnerConfig config, CancellationToken cancellationToken)
        {
            Logins++;
            return ValueTask.FromResult(new GatewayLoginResult("gateway-token", LastGsIdx, KnownServerIndices, Endpoint));
        }
    }

    private sealed class FakeLoginArguments : ILoginArgumentFactory
    {
        public JsonNode BuildLoginArgument(string profileId, int serverIndex, GatewayLoginResult gateway)
            => new JsonObject { ["gsIdx"] = serverIndex, ["aid"] = "test-aid" };
    }

    private RunnerConfig MakeConfig(FakeGameWebSocketServer server, int requestTimeoutMs = 20000, int maxReconnectAttempts = 5, bool useSchemaFile = true, IReadOnlyList<int>? backoff = null)
    {
        var schemaPath = useSchemaFile ? Path.Combine(_stateDirectory, "schemas.js") : null;
        if (schemaPath is not null)
        {
            Directory.CreateDirectory(_stateDirectory);
            File.WriteAllText(schemaPath, SchemaText);
        }
        return new RunnerConfig
        {
            ProfileId = "test-profile",
            StateDirectory = _stateDirectory,
            WebSocketEndpoint = server.Endpoint,
            SchemaFilePath = schemaPath,
            ExpectedSchemaCount = useSchemaFile ? 2 : null,
            ExpectedProtocolVersion = SyncService.SupportedProtocolVersion,
            RequestTimeoutMs = requestTimeoutMs,
            MaxReconnectAttempts = maxReconnectAttempts,
            ReconnectBackoffMs = backoff ?? new[] { 0 },
        };
    }

    private static SyncService MakeService(FakeGateway gateway, IRunnerLog log)
        => new SyncService(
            new EnvironmentCredentialProvider("MGW_TEST_CREDENTIAL", _ => "test-secret"),
            gateway,
            new FakeLoginArguments(),
            log,
            TimeProvider.System,
            new Random(42));

    [Fact]
    public async Task SyncWritesSnapshotAndMergesLazySync()
    {
        var server = new FakeGameWebSocketServer();
        _servers.Add(server);
        var gateway = new FakeGateway { Endpoint = server.Endpoint };
        var log = new CollectingRunnerLog();
        var report = await MakeService(gateway, log).SyncAsync(MakeConfig(server), CancellationToken.None);
        Assert.Equal(SyncOutcome.Success, report.Outcome);
        Assert.Equal(2, report.RequestsSent);
        Assert.Equal(0, report.WritesSent);
        Assert.Equal(2, report.LazySyncAppliedPaths);
        Assert.Equal(730, report.ServerIndex);
        var snapshot = JsonNode.Parse(File.ReadAllText(Path.Combine(_stateDirectory, "snapshot-test-profile.json")))! as JsonObject;
        Assert.NotNull(snapshot);
        Assert.Equal("Garden2", snapshot!["name"]!.GetValue<string>());
        Assert.Equal(4, snapshot["count"]!.GetValue<int>());
        Assert.All(server.Received, received => Assert.True(received.SignValid));
        Assert.Equal(ExpectedIfaces, server.Received.Select(r => r.Iface).ToArray());
        Assert.DoesNotContain("test-secret", log.Text);
        Assert.DoesNotContain("gateway-token", log.Text);
    }

    [Fact]
    public async Task SyncReconnectsAfterFirstConnectionDropped()
    {
        var server = new FakeGameWebSocketServer(dropFirstLogin: true);
        _servers.Add(server);
        var gateway = new FakeGateway { Endpoint = server.Endpoint };
        var report = await MakeService(gateway, new CollectingRunnerLog()).SyncAsync(MakeConfig(server, maxReconnectAttempts: 1), CancellationToken.None);
        Assert.Equal(SyncOutcome.Success, report.Outcome);
        Assert.Equal(2, gateway.Logins);
        Assert.Equal(2, server.Received.Count(r => r.Iface == "gs.index.login"));
    }

    [Fact]
    public async Task SyncTimesOutWhenLazySyncIsLateAndWritesNoSnapshot()
    {
        var server = new FakeGameWebSocketServer(lazySyncDelay: TimeSpan.FromSeconds(3));
        _servers.Add(server);
        var gateway = new FakeGateway { Endpoint = server.Endpoint };
        var report = await MakeService(gateway, new CollectingRunnerLog()).SyncAsync(MakeConfig(server, requestTimeoutMs: 1000), CancellationToken.None);
        Assert.Equal(SyncOutcome.TransportFailed, report.Outcome);
        // A failed sync must not write a reusable baseline or sync-state.
        Assert.False(File.Exists(Path.Combine(_stateDirectory, "snapshot-test-profile.json")));
        Assert.False(File.Exists(Path.Combine(_stateDirectory, "sync-state-test-profile.json")));
    }

    [Fact]
    public async Task SyncToleratesDuplicateLazySyncResponse()
    {
        var server = new FakeGameWebSocketServer(duplicateLazySync: true);
        _servers.Add(server);
        var gateway = new FakeGateway { Endpoint = server.Endpoint };
        var report = await MakeService(gateway, new CollectingRunnerLog()).SyncAsync(MakeConfig(server), CancellationToken.None);
        Assert.Equal(SyncOutcome.Success, report.Outcome);
    }

    [Fact]
    public async Task SyncRejectsUnsupportedSchemaBeforeAnyNetwork()
    {
        var server = new FakeGameWebSocketServer();
        _servers.Add(server);
        var gateway = new FakeGateway { Endpoint = server.Endpoint };
        Directory.CreateDirectory(_stateDirectory);
        var schemaPath = Path.Combine(_stateDirectory, "empty.js");
        File.WriteAllText(schemaPath, "// no schemas");
        var config = MakeConfig(server, useSchemaFile: false);
        config = config with { SchemaFilePath = schemaPath, ExpectedSchemaCount = null };
        var report = await MakeService(gateway, new CollectingRunnerLog()).SyncAsync(config, CancellationToken.None);
        Assert.Equal(SyncOutcome.UnsupportedSchema, report.Outcome);
        Assert.Equal(0, gateway.Logins);
        Assert.Empty(server.Received);
    }

    [Fact]
    public async Task SyncRejectsUnlistedServerIndexWithoutConnecting()
    {
        var server = new FakeGameWebSocketServer();
        _servers.Add(server);
        var gateway = new FakeGateway { Endpoint = server.Endpoint, LastGsIdx = 999 };
        var report = await MakeService(gateway, new CollectingRunnerLog()).SyncAsync(MakeConfig(server), CancellationToken.None);
        Assert.Equal(SyncOutcome.GateFailed, report.Outcome);
        Assert.Empty(server.Received);
    }

    [Fact]
    public async Task StopPreventsFurtherRequests()
    {
        var server = new FakeGameWebSocketServer();
        _servers.Add(server);
        var log = new CollectingRunnerLog();
        var session = new GameSessionService(new RunnerConfig { ProfileId = "test-profile", StateDirectory = _stateDirectory, RequestTimeoutMs = 5000 }, log);
        await session.ConnectAsync(server.Endpoint, CancellationToken.None);
        var outcome = await session.RequestAsync("gs.index.login", new JsonObject { ["gsIdx"] = 730 }, "gateway-token", CancellationToken.None);
        Assert.True(outcome.IsCompleted);
        await session.StopAsync();
        var afterStop = await session.RequestAsync("gs.index.login", new JsonObject(), "gateway-token", CancellationToken.None);
        Assert.Equal(GameWsRequestStatus.Disconnected, afterStop.Status);
        Assert.Single(server.Received);
        await session.DisposeAsync();
    }

    [Fact]
    public async Task SyncRejectsMissingSchemaFileBeforeAnyNetwork()
    {
        var server = new FakeGameWebSocketServer();
        _servers.Add(server);
        var gateway = new FakeGateway { Endpoint = server.Endpoint };
        var report = await MakeService(gateway, new CollectingRunnerLog()).SyncAsync(MakeConfig(server, useSchemaFile: false), CancellationToken.None);
        Assert.Equal(SyncOutcome.UnsupportedSchema, report.Outcome);
        Assert.Equal(0, gateway.Logins);
        Assert.Empty(server.Received);
    }

    [Fact]
    public async Task SyncRejectsProtocolVersionMismatchBeforeAnyNetwork()
    {
        var server = new FakeGameWebSocketServer();
        _servers.Add(server);
        var gateway = new FakeGateway { Endpoint = server.Endpoint };
        var config = MakeConfig(server) with { ExpectedProtocolVersion = "mygarden.sync.v999" };
        var report = await MakeService(gateway, new CollectingRunnerLog()).SyncAsync(config, CancellationToken.None);
        Assert.Equal(SyncOutcome.UnsupportedSchema, report.Outcome);
        Assert.Equal(0, gateway.Logins);
        Assert.Empty(server.Received);
    }

    [Fact]
    public async Task SyncRejectsUnknownLoginSchemaAndWritesNothing()
    {
        var server = new FakeGameWebSocketServer { LoginSchema = "G.Unknown" };
        _servers.Add(server);
        var gateway = new FakeGateway { Endpoint = server.Endpoint };
        var report = await MakeService(gateway, new CollectingRunnerLog()).SyncAsync(MakeConfig(server), CancellationToken.None);
        Assert.Equal(SyncOutcome.UnsupportedSchema, report.Outcome);
        Assert.False(File.Exists(Path.Combine(_stateDirectory, "snapshot-test-profile.json")));
    }

    [Fact]
    public async Task SyncRejectsNonObjectLazySyncAndWritesNothing()
    {
        var server = new FakeGameWebSocketServer { LazySyncOverride = new JsonArray(1, 2) };
        _servers.Add(server);
        var gateway = new FakeGateway { Endpoint = server.Endpoint };
        var report = await MakeService(gateway, new CollectingRunnerLog()).SyncAsync(MakeConfig(server), CancellationToken.None);
        Assert.Equal(SyncOutcome.UnsupportedSchema, report.Outcome);
        Assert.False(File.Exists(Path.Combine(_stateDirectory, "snapshot-test-profile.json")));
    }

    [Fact]
    public async Task SyncRejectsCorruptSyncStateAsGateFailure()
    {
        var server = new FakeGameWebSocketServer();
        _servers.Add(server);
        var gateway = new FakeGateway { Endpoint = server.Endpoint };
        Directory.CreateDirectory(_stateDirectory);
        File.WriteAllText(Path.Combine(_stateDirectory, "sync-state-test-profile.json"), "{ not json");
        var report = await MakeService(gateway, new CollectingRunnerLog()).SyncAsync(MakeConfig(server), CancellationToken.None);
        Assert.Equal(SyncOutcome.GateFailed, report.Outcome);
    }

    [Fact]
    public async Task StopDuringInFlightRequestBlocksWaitingRequest()
    {
        var server = new FakeGameWebSocketServer(lazySyncDelay: TimeSpan.FromSeconds(5));
        _servers.Add(server);
        var session = new GameSessionService(new RunnerConfig { ProfileId = "test-profile", StateDirectory = _stateDirectory, RequestTimeoutMs = 30000 }, new CollectingRunnerLog());
        await session.ConnectAsync(server.Endpoint, CancellationToken.None);
        var inFlight = session.RequestAsync("gs.usr.lazySync", new JsonObject(), "gateway-token", CancellationToken.None).AsTask();
        await Task.Delay(300);
        var waiting = session.RequestAsync("gs.usr.lazySync", new JsonObject(), "gateway-token", CancellationToken.None).AsTask();
        await Task.Delay(100);
        await session.StopAsync();
        var waitingOutcome = await waiting.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(GameWsRequestStatus.Disconnected, waitingOutcome.Status);
        Assert.True(session.IsStopped);
        await session.DisposeAsync();
    }

    [Fact]
    public async Task BuildLoginArgumentFailureStopsSessionAndWritesNothing()
    {
        var server = new FakeGameWebSocketServer();
        _servers.Add(server);
        var gateway = new FakeGateway { Endpoint = server.Endpoint };
        var service = new SyncService(
            new EnvironmentCredentialProvider("MGW_TEST_CREDENTIAL", _ => "test-secret"),
            gateway,
            new ThrowingLoginArguments(),
            new CollectingRunnerLog(),
            TimeProvider.System,
            new Random(42));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await service.SyncAsync(MakeConfig(server), CancellationToken.None));
        Assert.Equal(1, gateway.Logins);
        Assert.False(File.Exists(Path.Combine(_stateDirectory, "snapshot-test-profile.json")));
    }

    private sealed class ThrowingLoginArguments : ILoginArgumentFactory
    {
        public JsonNode BuildLoginArgument(string profileId, int serverIndex, GatewayLoginResult gateway)
            => throw new InvalidOperationException("login argument factory failed");
    }
}
