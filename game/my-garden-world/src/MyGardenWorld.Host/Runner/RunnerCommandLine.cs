namespace MyGardenWorld.Host;

/// <summary>
/// Phase 1 entry points. <c>sync</c> is read-only: gateway login, gs.index.login snapshot and
/// one lazySync, writing only local state. <c>run</c> is fail-closed in Phase 1: it never
/// connects, because no write action executor exists yet and unverified writes stay disabled.
/// Exit codes: 0 success, 1 usage, 2 config/IO, 3 gate refusal, 4 protocol gap,
/// 5 unsupported schema/version, 6 single-instance lock, 7 transport, 130 cancelled.
/// </summary>
public static class RunnerCommandLine
{
    public const int ExitSuccess = 0;
    public const int ExitUsage = 1;
    public const int ExitConfigOrIo = 2;
    public const int ExitGateRefused = 3;
    public const int ExitProtocolGap = 4;
    public const int ExitUnsupportedSchema = 5;
    public const int ExitSingleInstance = 6;
    public const int ExitTransport = 7;
    public const int ExitCancelled = 130;

    public static readonly string HelpText = """
        Usage: MyGardenWorld.Console sync <config.json>
               MyGardenWorld.Console run <config.json>
        sync: read-only login + initial snapshot + lazySync (no game writes). HARNESS ONLY:
              the production gateway/login-argument clients are unverified and always throw
              ProtocolGapException (exit 4), so sync cannot connect to the real game;
              it is exercised only against a fake WebSocket server.
        run:  gated action loop (Phase 1: fail-closed, never connects).
        Exit codes: 0 success, 1 usage, 2 config/IO, 3 gate refusal, 4 protocol gap,
        5 unsupported schema/version, 6 single instance, 7 transport, 130 cancelled.
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args.Length != 2 || (args[0] != "sync" && args[0] != "run"))
        {
            stderr.Write(HelpText);
            return ExitUsage;
        }
        var command = args[0];
        var configPath = args[1];
        RunnerConfig config;
        try { config = RunnerConfigLoader.Load(configPath); }
        catch (RunnerConfigException exception) { stderr.WriteLine("config error: " + exception.Message); return ExitConfigOrIo; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        { stderr.WriteLine("config error: " + exception.Message); return ExitConfigOrIo; }

        if (command == "run") return RunGateRefused(config, stdout);

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        using var instanceLock = SingleInstanceLock.TryAcquire(config.StateDirectory);
        if (instanceLock is null)
        {
            stderr.WriteLine($"single instance: another runner already owns '{config.StateDirectory}'.");
            return ExitSingleInstance;
        }
        var log = new FileRunnerLog(config.StateDirectory);
        ICredentialProvider provider;
        try
        {
            provider = config.CredentialSource switch
            {
                "environment" => new EnvironmentCredentialProvider(config.CredentialEnvVar!),
                "dpapi-file" => new DpapiFileCredentialProvider(config.CredentialFilePath!),
                _ => throw new RunnerConfigException($"Unsupported credentialSource '{config.CredentialSource}'."),
            };
        }
        catch (RunnerConfigException exception) { stderr.WriteLine("config error: " + exception.Message); return ExitConfigOrIo; }
        var service = new SyncService(provider, new UnverifiedGatewayLoginClient(), new UnverifiedLoginArgumentFactory(), log);
        try
        {
            var report = await service.SyncAsync(config, cts.Token).ConfigureAwait(false);
            PrintReport(stdout, report);
            return report.Outcome switch
            {
                SyncOutcome.Success => ExitSuccess,
                SyncOutcome.Cancelled => ExitCancelled,
                SyncOutcome.GateFailed => ExitGateRefused,
                SyncOutcome.UnsupportedSchema => ExitUnsupportedSchema,
                SyncOutcome.TransportFailed => ExitTransport,
                _ => ExitConfigOrIo,
            };
        }
        catch (ProtocolGapException exception)
        {
            log.Write("error", "sync-protocol-gap", RunnerLogFields.Of(("profileId", config.ProfileId), ("reason", exception.Message)));
            stderr.WriteLine("protocol gap: " + exception.Message);
            return ExitProtocolGap;
        }
        catch (Exception exception) when (exception is FormatException or System.Text.Json.JsonException)
        {
            // Defense in depth: SyncService already maps decode failures to UnsupportedSchema;
            // any residual decode-shape exception is a controlled exit 5, never a stack trace.
            stderr.WriteLine("unsupported schema: response could not be decoded.");
            return ExitUnsupportedSchema;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            log.Write("info", "sync-cancelled", RunnerLogFields.Of(("profileId", config.ProfileId)));
            return ExitCancelled;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            stderr.WriteLine("io error: " + exception.Message);
            return ExitConfigOrIo;
        }
    }

    private static int RunGateRefused(RunnerConfig config, TextWriter stdout)
    {
        var journal = new IntentJournal(config.StateDirectory);
        int unknown;
        try { unknown = journal.CountUnknown(config.ProfileId); }
        catch (InvalidDataException exception) { stdout.WriteLine($"run refused: intent journal invalid: {exception.Message}"); return ExitConfigOrIo; }
        if (unknown > 0)
        {
            stdout.WriteLine($"run refused: {unknown} unknown in-flight intent(s) for profile '{config.ProfileId}'; resolve before enabling writes.");
            return ExitGateRefused;
        }
        if (config.EnabledActions.Count == 0)
        {
            stdout.WriteLine("run refused: no enabled actions (Phase 1 read-only host has no write executor).");
            return ExitGateRefused;
        }
        stdout.WriteLine($"run refused: Phase 1 has no verified write executor for {config.EnabledActions.Count} enabled action(s); writes stay disabled.");
        return ExitGateRefused;
    }

    private static void PrintReport(TextWriter stdout, SyncReport report)
    {
        stdout.WriteLine($"sync outcome={report.Outcome} profile={report.ProfileId} serverIndex={report.ServerIndex?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"} generation={report.Generation} requests={report.RequestsSent} writes={report.WritesSent} unknownIntents={report.UnknownIntents} snapshotPaths={report.SnapshotPaths} lazySyncApplied={report.LazySyncAppliedPaths} lazySyncSkipped={report.LazySyncSkippedPaths}");
        foreach (var warning in report.Warnings) stdout.WriteLine("warning: " + warning);
        if (report.Outcome != SyncOutcome.Success) stdout.WriteLine("reason: " + report.Reason);
    }
}
