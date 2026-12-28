using MyGardenWorld.Host;

const string Usage = """
    Usage: MyGardenWorld.Console status <state-directory>
           MyGardenWorld.Console --help
    Read-only: prints each ledger FileStore status; writes no files and sends no requests.
    """;

if (args.Length == 1 && (args[0] == "--help" || args[0] == "-h"))
{
    Console.Out.Write(Usage);
    return 0;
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
