using MyGardenWorld.Host;

const string Usage = """
    Usage: MyGardenWorld.Console status <state-directory>
           MyGardenWorld.Console serve <state-directory> [--port N]
           MyGardenWorld.Console sync <config.json>
           MyGardenWorld.Console run <config.json>
           MyGardenWorld.Console --help
    status/serve are read-only; sync is a read-only login+snapshot+lazySync;
    run is fail-closed in Phase 1 (no game writes). See RunnerCommandLine for exit codes.
    """;

if (args.Length >= 1 && (args[0] == "sync" || args[0] == "run"))
{
    return await RunnerCommandLine.RunAsync(args, Console.Out, Console.Error);
}

if (args.Length == 1 && (args[0] == "--help" || args[0] == "-h"))
{
    Console.Out.Write(Usage);
    return 0;
}

if (args.Length >= 1 && args[0] == "serve")
{
    var port = 43722;
    if (args.Length == 2 && !string.IsNullOrWhiteSpace(args[1]))
    {
        // Default port 43722 (console-and-runtime.md C-01).
    }
    else if (args.Length == 4 && !string.IsNullOrWhiteSpace(args[1]) && args[2] == "--port"
        && int.TryParse(args[3], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsedPort)
        && parsedPort is >= 1 and <= 65535)
    {
        port = parsedPort;
    }
    else
    {
        Console.Error.Write(Usage);
        return 1;
    }
    if (await LedgerStatusWebServer.IsOurServerRunningAsync(port))
    {
        Console.Error.WriteLine($"already running at http://127.0.0.1:{port}/ (single instance)");
        return 1;
    }
    using var server = new LedgerStatusWebServer(args[1], port);
    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
    try
    {
        Console.Out.WriteLine($"listening {server.Url} (read-only, loopback only)");
        server.Run(cts.Token);
        return 0;
    }
    catch (Exception ex) when (ex is System.Net.HttpListenerException or InvalidOperationException or ArgumentException)
    {
        // Port busy or invalid binding: no silent fallback to another address (C-01).
        Console.Error.WriteLine($"serve failed: {ex.Message}");
        return 1;
    }
}

if (args.Length != 2 || args[0] != "status" || string.IsNullOrWhiteSpace(args[1]))
{
    Console.Error.Write(Usage);
    return 1;
}

var entries = LedgerStatusScanner.Scan(args[1]);
var valid = 0;
var missing = 0;
var invalid = 0;
var error = 0;
foreach (var entry in entries)
{
    var line = $"{entry.Name} {entry.FileName} {entry.Status} {(entry.EntryCount?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-")}";
    if (!string.IsNullOrEmpty(entry.Error)) line += $" error={entry.Error}";
    Console.Out.WriteLine(line);
    switch (entry.Status)
    {
        case "Valid": valid++; break;
        case "Missing": missing++; break;
        case "Invalid": invalid++; break;
        case "Error": error++; break;
    }
}
Console.Out.WriteLine($"summary ledgers={entries.Count} valid={valid} missing={missing} invalid={invalid} error={error}");
return invalid > 0 || error > 0 ? 2 : 0;
