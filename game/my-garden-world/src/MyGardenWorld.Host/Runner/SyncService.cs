using MyGardenWorld.Rules.Protocol;
using MyGardenWorld.Rules.Session;
using System.Text.Json;
using System.Net.WebSockets;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Host;

public enum SyncOutcome
{
    Success = 0,
    Cancelled = 1,
    GateFailed = 2,
    UnsupportedSchema = 3,
    TransportFailed = 4,
}

public sealed record SyncReport(
    SyncOutcome Outcome,
    string ProfileId,
    int? ServerIndex,
    long Generation,
    int RequestsSent,
    int WritesSent,
    int UnknownIntents,
    int SnapshotPaths,
    int LazySyncAppliedPaths,
    int LazySyncSkippedPaths,
    IReadOnlyList<string> Warnings,
    string Reason);

/// <summary>Phase 1 read-only sync: fresh gateway login, server-index gate, WebSocket connect,
/// gs.index.login snapshot, then one parameterless gs.usr.lazySync merged per-path. Sends only
/// read interfaces; side effects are limited to the local state directory and redacted log.</summary>
public sealed class SyncService
{
    private readonly ICredentialProvider _credentials;
    private readonly IGatewayLoginClient _gateway;
    private readonly ILoginArgumentFactory _loginArguments;
    private readonly IRunnerLog _log;
    private readonly TimeProvider _timeProvider;
    private readonly Random _random;

    public SyncService(
        ICredentialProvider credentials,
        IGatewayLoginClient gateway,
        ILoginArgumentFactory loginArguments,
        IRunnerLog log,
        TimeProvider? timeProvider = null,
        Random? random = null)
    {
        _credentials = credentials ?? throw new ArgumentNullException(nameof(credentials));
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _loginArguments = loginArguments ?? throw new ArgumentNullException(nameof(loginArguments));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _random = random ?? new Random();
    }

    public async ValueTask<SyncReport> SyncAsync(RunnerConfig config, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        var journal = new IntentJournal(config.StateDirectory);
        int unknownIntents;
        try { unknownIntents = journal.CountUnknown(config.ProfileId); }
        catch (InvalidDataException exception)
        {
            _log.Write("error", "sync-intent-journal-invalid", RunnerLogFields.Of(("profileId", config.ProfileId)));
            return new SyncReport(SyncOutcome.GateFailed, config.ProfileId, null, 0, 0, 0, 0, 0, 0, 0, Array.Empty<string>(), "Intent journal is invalid: " + exception.Message);
        }
        if (unknownIntents > 0)
            _log.Write("warn", "sync-unknown-intents-present", RunnerLogFields.Of(("profileId", config.ProfileId), ("unknownIntents", unknownIntents.ToString(System.Globalization.CultureInfo.InvariantCulture))));

        ProtocolSchemaSet schemas;
        try { schemas = LoadSchemas(config); }
        catch (RunnerSchemaException exception)
        {
            _log.Write("error", "sync-schema-gate", RunnerLogFields.Of(("profileId", config.ProfileId), ("reason", exception.Message)));
            return new SyncReport(SyncOutcome.UnsupportedSchema, config.ProfileId, null, 0, 0, 0, unknownIntents, 0, 0, 0, Array.Empty<string>(), exception.Message);
        }

        AccountCredential credential;
        try { credential = await _credentials.LoadAsync(config.ProfileId, cancellationToken).ConfigureAwait(false); }
        catch (CredentialUnavailableException exception)
        {
            _log.Write("error", "sync-credential-unavailable", RunnerLogFields.Of(("profileId", config.ProfileId)));
            return new SyncReport(SyncOutcome.GateFailed, config.ProfileId, null, 0, 0, 0, unknownIntents, 0, 0, 0, Array.Empty<string>(), exception.Message);
        }
        _log.Write("info", "sync-credential-loaded", RunnerLogFields.Of(("profileId", config.ProfileId), ("source", credential.SourceKind), ("fingerprint", credential.Fingerprint)));

        var requestsSent = 0;
        GatewayLoginResult? gateway = null;
        GameSessionService? session = null;
        var generation = 0L;
        var loginOutcome = (GameWsRequestOutcome?)null;
        for (var attempt = 0; attempt <= config.MaxReconnectAttempts; attempt++)
        {
            if (cancellationToken.IsCancellationRequested) break;
            try
            {
                gateway = await _gateway.LoginAsync(credential, config, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (ProtocolGapException) { throw; }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or HttpRequestException)
            {
                if (attempt >= config.MaxReconnectAttempts)
                    return new SyncReport(SyncOutcome.TransportFailed, config.ProfileId, null, 0, 0, 0, unknownIntents, 0, 0, 0, Array.Empty<string>(), "Gateway login failed: " + exception.Message);
                await BackoffAsync(config, attempt, cancellationToken).ConfigureAwait(false);
                continue;
            }
            var gate = SessionServerIndexRules.Evaluate(gateway.LastGsIdx, gateway.KnownServerIndices);
            if (!gate.Allowed)
            {
                _log.Write("error", "sync-server-index-gate", RunnerLogFields.Of(("profileId", config.ProfileId), ("reason", gate.Reason)));
                return new SyncReport(SyncOutcome.GateFailed, config.ProfileId, null, 0, 0, 0, unknownIntents, 0, 0, 0, Array.Empty<string>(), "Server index gate rejected: " + gate.Reason);
            }
            session = new GameSessionService(config, _log, _timeProvider);
            try
            {
                generation = await session.ConnectAsync(gateway.WebSocketEndpoint, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (Exception exception) when (exception is TimeoutException or WebSocketException or IOException or InvalidOperationException)
            {
                await session.StopAsync().ConfigureAwait(false);
                session = null;
                if (attempt >= config.MaxReconnectAttempts)
                    return new SyncReport(SyncOutcome.TransportFailed, config.ProfileId, gateway.LastGsIdx, generation, requestsSent, 0, unknownIntents, 0, 0, 0, Array.Empty<string>(), "WebSocket connect failed: " + exception.Message);
                await BackoffAsync(config, attempt, cancellationToken).ConfigureAwait(false);
                continue;
            }
            var loginArg = _loginArguments.BuildLoginArgument(config.ProfileId, gateway.LastGsIdx!.Value, gateway);
            requestsSent++;
            loginOutcome = await session.RequestAsync("gs.index.login", loginArg, gateway.Token, cancellationToken).ConfigureAwait(false);
            if (loginOutcome.IsCompleted) break;
            if (loginOutcome.Status == GameWsRequestStatus.CancelledBeforeSend) break;
            await session.StopAsync().ConfigureAwait(false);
            session = null;
            if (attempt >= config.MaxReconnectAttempts)
                return new SyncReport(SyncOutcome.TransportFailed, config.ProfileId, gateway.LastGsIdx, generation, requestsSent, 0, unknownIntents, 0, 0, 0, Array.Empty<string>(), "gs.index.login did not complete: " + loginOutcome.Status);
            await BackoffAsync(config, attempt, cancellationToken).ConfigureAwait(false);
        }

        if (cancellationToken.IsCancellationRequested || loginOutcome is not { IsCompleted: true } || session is null || gateway is null)
        {
            if (session is not null) await session.StopAsync().ConfigureAwait(false);
            var reason = cancellationToken.IsCancellationRequested ? "Cancelled." : "gs.index.login did not complete.";
            return new SyncReport(cancellationToken.IsCancellationRequested ? SyncOutcome.Cancelled : SyncOutcome.TransportFailed, config.ProfileId, gateway?.LastGsIdx, generation, requestsSent, 0, unknownIntents, 0, 0, 0, Array.Empty<string>(), reason);
        }

        var decoder = new ProtocolResponseDecoder(schemas);
        var decodedLogin = decoder.DecodeFrame(loginOutcome.Response!.Payload);
        if (IsBusinessError(decodedLogin))
        {
            await session.StopAsync().ConfigureAwait(false);
            return new SyncReport(SyncOutcome.TransportFailed, config.ProfileId, gateway.LastGsIdx, generation, requestsSent, 0, unknownIntents, 0, 0, 0, Array.Empty<string>(), "gs.index.login returned a business error: " + decodedLogin.ErrorMessage);
        }
        if (decodedLogin.Value is not JsonObject snapshotValue)
        {
            await session.StopAsync().ConfigureAwait(false);
            return new SyncReport(SyncOutcome.UnsupportedSchema, config.ProfileId, gateway.LastGsIdx, generation, requestsSent, 0, unknownIntents, 0, 0, 0, Array.Empty<string>(), "gs.index.login decoded value is not an object.");
        }

        var previous = LoadSyncState(config);
        if (previous is not null && !SessionStartupRules.IsSnapshotUsable(previous.ProfileId, previous.ServerIndex, previous.Generation, config.ProfileId, gateway.LastGsIdx!.Value, generation).Allowed)
            _log.Write("warn", "sync-snapshot-binding-mismatch", RunnerLogFields.Of(("profileId", config.ProfileId), ("generation", generation.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        var snapshot = (JsonObject)snapshotValue.DeepClone();
        var snapshotPaths = snapshot.Count;

        requestsSent++;
        var lazyOutcome = await session.RequestAsync("gs.usr.lazySync", new JsonObject(), gateway.Token, cancellationToken).ConfigureAwait(false);
        await session.StopAsync().ConfigureAwait(false);
        if (!lazyOutcome.IsCompleted)
        {
            var lazyState = new SyncState(config.ProfileId, gateway.LastGsIdx!.Value, generation, previous?.Epoch ?? 0, _timeProvider.GetUtcNow());
            WriteSnapshot(config, snapshot, lazyState);
            return new SyncReport(SyncOutcome.TransportFailed, config.ProfileId, gateway.LastGsIdx, generation, requestsSent, 0, unknownIntents, snapshotPaths, 0, 0, Array.Empty<string>(), "gs.usr.lazySync did not complete: " + lazyOutcome.Status);
        }
        var decodedLazy = decoder.DecodeFrame(lazyOutcome.Response!.Payload);
        if (IsBusinessError(decodedLazy))
            return new SyncReport(SyncOutcome.TransportFailed, config.ProfileId, gateway.LastGsIdx, generation, requestsSent, 0, unknownIntents, snapshotPaths, 0, 0, Array.Empty<string>(), "gs.usr.lazySync returned a business error: " + decodedLazy.ErrorMessage);
        var warnings = new List<string>();
        var applied = 0;
        var skipped = 0;
        if (decodedLazy.Value is JsonObject lazyValue)
        {
            var currentEpoch = previous?.Epoch ?? 0;
            var incomingEpoch = currentEpoch + 1;
            var entries = new List<LazySyncEntry>();
            foreach (var pair in lazyValue)
            {
                var known = decodedLazy.SchemaName is not null && schemas.TryGet(decodedLazy.SchemaName, out _);
                entries.Add(new LazySyncEntry(pair.Key, known, pair.Value is not null && pair.Value.GetValueKind() != JsonValueKind.Null));
            }
            var audit = LazySyncMergeRules.Audit(currentEpoch, incomingEpoch, true, true, entries);
            warnings.AddRange(audit.Warnings);
            if (audit.ApplyBatch)
            {
                foreach (var path in audit.AppliedPaths)
                    if (lazyValue.TryGetPropertyValue(path, out var value)) snapshot[path] = value?.DeepClone();
                applied = audit.AppliedPaths.Count;
                skipped = audit.SkippedPaths.Count;
            }
            else warnings.Add("lazy-sync-batch-not-applied:" + audit.Reason);
            var state = new SyncState(config.ProfileId, gateway.LastGsIdx!.Value, generation, incomingEpoch, _timeProvider.GetUtcNow());
            WriteSnapshot(config, snapshot, state);
            _log.Write("info", "sync-complete", RunnerLogFields.Of(("profileId", config.ProfileId), ("serverIndex", gateway.LastGsIdx!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("generation", generation.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("applied", applied.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("skipped", skipped.ToString(System.Globalization.CultureInfo.InvariantCulture))));
            return new SyncReport(SyncOutcome.Success, config.ProfileId, gateway.LastGsIdx, generation, requestsSent, 0, unknownIntents, snapshotPaths, applied, skipped, warnings, audit.Reason);
        }
        warnings.Add("lazy-sync-decoded-not-object");
        var finalState = new SyncState(config.ProfileId, gateway.LastGsIdx!.Value, generation, previous?.Epoch ?? 0, _timeProvider.GetUtcNow());
        WriteSnapshot(config, snapshot, finalState);
        return new SyncReport(SyncOutcome.Success, config.ProfileId, gateway.LastGsIdx, generation, requestsSent, 0, unknownIntents, snapshotPaths, 0, 0, warnings, "lazy-sync-merge-ok");
    }

    private static bool IsBusinessError(DecodedProtocolResponse decoded) => decoded.ErrorMessage is not null && decoded.ErrorMessage != "0";

    private async ValueTask BackoffAsync(RunnerConfig config, int attempt, CancellationToken cancellationToken)
    {
        var backoff = config.ReconnectBackoffMs.Count == 0 ? 0 : config.ReconnectBackoffMs[Math.Min(attempt, config.ReconnectBackoffMs.Count - 1)];
        var factor = 1.0 - config.ReconnectJitter + (2.0 * config.ReconnectJitter * _random.NextDouble());
        var delay = TimeSpan.FromMilliseconds(backoff * factor);
        if (delay > TimeSpan.Zero) await Task.Delay(delay, _timeProvider, cancellationToken).ConfigureAwait(false);
    }

    private static ProtocolSchemaSet LoadSchemas(RunnerConfig config)
    {
        if (config.SchemaFilePath is null)
        {
            if (config.ExpectedProtocolVersion is not null || config.ExpectedSchemaCount is not null)
                throw new RunnerSchemaException("Schema gate requires schemaFilePath when expectedProtocolVersion or expectedSchemaCount is set.");
            return new ProtocolSchemaSet(new Dictionary<string, ProtocolSchema>(StringComparer.Ordinal));
        }
        string text;
        try { text = File.ReadAllText(config.SchemaFilePath, System.Text.Encoding.UTF8); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        { throw new RunnerSchemaException("Schema file cannot be read: " + exception.Message); }
        var schemas = ProtocolSchemaCompiler.Compile(text);
        if (schemas.Count == 0) throw new RunnerSchemaException("Schema file contains no compilable schema declarations.");
        if (config.ExpectedSchemaCount is not null && schemas.Count != config.ExpectedSchemaCount.Value)
            throw new RunnerSchemaException($"Schema count {schemas.Count} does not match expected {config.ExpectedSchemaCount.Value}.");
        return schemas;
    }

    private sealed record SyncState(string ProfileId, int ServerIndex, long Generation, long Epoch, DateTimeOffset LastSyncUtc);

    private static string SnapshotPath(RunnerConfig config) => Path.Combine(config.StateDirectory, "snapshot-" + config.ProfileId + ".json");
    private static string SyncStatePath(RunnerConfig config) => Path.Combine(config.StateDirectory, "sync-state.json");

    private static SyncState? LoadSyncState(RunnerConfig config)
    {
        var path = SyncStatePath(config);
        if (!File.Exists(path)) return null;
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(path, System.Text.Encoding.UTF8)) as JsonObject;
            if (root is null) return null;
            return new SyncState(
                root["profileId"]?.GetValue<string>() ?? string.Empty,
                root["serverIndex"]?.GetValue<int>() ?? 0,
                root["generation"]?.GetValue<long>() ?? 0,
                root["epoch"]?.GetValue<long>() ?? 0,
                root["lastSyncUtc"]?.GetValue<DateTimeOffset>() ?? DateTimeOffset.MinValue);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        { return null; }
    }

    private static void WriteSnapshot(RunnerConfig config, JsonObject snapshot, SyncState state)
    {
        Directory.CreateDirectory(config.StateDirectory);
        var snapshotPath = SnapshotPath(config);
        var tempSnapshot = snapshotPath + ".tmp";
        File.WriteAllText(tempSnapshot, snapshot.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), System.Text.Encoding.UTF8);
        File.Move(tempSnapshot, snapshotPath, overwrite: true);
        var stateObject = new JsonObject
        {
            ["profileId"] = state.ProfileId,
            ["serverIndex"] = state.ServerIndex,
            ["generation"] = state.Generation,
            ["epoch"] = state.Epoch,
            ["lastSyncUtc"] = state.LastSyncUtc,
        };
        var statePath = SyncStatePath(config);
        var tempState = statePath + ".tmp";
        File.WriteAllText(tempState, stateObject.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), System.Text.Encoding.UTF8);
        File.Move(tempState, statePath, overwrite: true);
    }
}

public sealed class RunnerSchemaException : Exception
{
    public RunnerSchemaException(string message) : base(message) { }
}
