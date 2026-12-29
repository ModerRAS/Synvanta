using System.Collections;
using System.Reflection;
using MyGardenWorld.Game.ActivityRewards;
using MyGardenWorld.Game.BenefitBox;
using MyGardenWorld.Game.Cultivation;
using MyGardenWorld.Game.CustomerOrders;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Game.FlowerUpgrade;
using MyGardenWorld.Game.GardenLand;
using MyGardenWorld.Game.GardenWater;
using MyGardenWorld.Game.Mail;
using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Game.PalaceOrders;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.Pearl;
using MyGardenWorld.Game.ResidentOrders;
using MyGardenWorld.Game.ShareRewards;
using MyGardenWorld.Game.SpecialOrders;
using MyGardenWorld.Game.TeamOrders;
using MyGardenWorld.Game.VideoRewards;
using MyGardenWorld.Game.VipTiming;
using MyGardenWorld.Game.Waterwheel;
using MyGardenWorld.Game.WeeklyRewards;

namespace MyGardenWorld.Host;

/// <summary>One ledger probe result. <see cref="Status"/> is the store's Status enum name, or "Error" when
/// construction or the reflective read failed. <see cref="EntryCount"/> is null when the read result has no
/// <c>Ledger</c> property or its <c>Entries</c> length cannot be obtained.</summary>
public sealed record LedgerStatusEntry(string Name, string FileName, string Status, int? EntryCount, string? Error);

/// <summary>Catalog row: the store type, its display name (type name without the FileStore suffix) and the
/// state-directory file name (kebab-case of the display name plus .json).</summary>
public sealed record LedgerCatalogEntry(string TypeName, string Name, string FileName, Type StoreType);

/// <summary>
/// Read-only probe of every ledger FileStore in a state directory. Stores are instantiated directly by type
/// (no dependency injection) and only their parameterless <c>Read()</c> is invoked, through reflection.
/// It never calls Write, never creates directories or files, and never sends requests.
/// </summary>
public static class LedgerStatusScanner
{
    public static IReadOnlyList<LedgerCatalogEntry> Catalog { get; } = LedgerCatalog.Probeable
        .Select(entry => new LedgerCatalogEntry(entry.Key, entry.DisplayName, entry.FileName!, entry.StoreType))
        .ToArray();


    public static IReadOnlyList<LedgerStatusEntry> Scan(string stateDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateDirectory, nameof(stateDirectory));
        var results = new List<LedgerStatusEntry>(Catalog.Count);
        foreach (var entry in Catalog)
        {
            try
            {
                var store = Activator.CreateInstance(entry.StoreType, Path.Combine(stateDirectory, entry.FileName), new FileSystemLedgerStorage())
                    ?? throw new InvalidOperationException($"{entry.TypeName} construction returned null.");
                var readMethod = entry.StoreType.GetMethod("Read", Type.EmptyTypes);
                if (readMethod is not null)
                {
                    var read = readMethod.Invoke(store, null)
                        ?? throw new InvalidOperationException($"{entry.TypeName}.Read() returned null.");
                    var statusProperty = read.GetType().GetProperty("Status")
                        ?? throw new InvalidOperationException($"{entry.TypeName}.Read() result has no Status property.");
                    var status = statusProperty.GetValue(read)?.ToString()
                        ?? throw new InvalidOperationException($"{entry.TypeName}.Read() Status is null.");
                    var errorProperty = read.GetType().GetProperty("Error");
                    var error = errorProperty is null ? null : errorProperty.GetValue(read)?.ToString();
                    results.Add(new LedgerStatusEntry(entry.Name, entry.FileName, status, GetEntryCount(read), error));
                }
                else
                {
                    // Stores without a parameterless Read() expose TryRead(out ledger) instead.
                    var tryRead = entry.StoreType.GetMethods()
                        .FirstOrDefault(method => method.Name == "TryRead" && method.GetParameters().Length == 1)
                        ?? throw new MissingMethodException(entry.TypeName, "Read/TryRead");
                    var invokeArgs = new object?[] { null };
                    var rawStatus = tryRead.Invoke(store, invokeArgs)?.ToString()
                        ?? throw new InvalidOperationException($"{entry.TypeName}.TryRead() returned null.");
                    var status = rawStatus == "Ok" ? "Valid" : rawStatus;
                    var ledgerArg = invokeArgs[0];
                    results.Add(new LedgerStatusEntry(entry.Name, entry.FileName, status,
                        ledgerArg is null ? null : GetEntryCountFromLedger(ledgerArg), null));
                }
            }
            catch (Exception ex)
            {
                var inner = ex is TargetInvocationException { InnerException: not null } invocation ? invocation.InnerException : ex;
                results.Add(new LedgerStatusEntry(entry.Name, entry.FileName, "Error", null, inner?.Message ?? ex.Message));
            }
        }
        return results;
    }

    private static int? GetEntryCount(object read)
    {
        try
        {
            var ledger = read.GetType().GetProperty("Ledger")?.GetValue(read);
            if (ledger is not null) return GetEntryCountFromLedger(ledger);
            // Some stores expose the payload directly on the read result instead of a Ledger wrapper:
            // WaterwheelBucketFailureFileRead carries Entries, and the single-value stores carry Cooldown/State.
            var entries = read.GetType().GetProperty("Entries")?.GetValue(read);
            if (entries is not null) return CountOf(entries);
            var single = read.GetType().GetProperty("Cooldown")?.GetValue(read)
                ?? read.GetType().GetProperty("State")?.GetValue(read);
            return single is null ? null : 1;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static int? GetEntryCountFromLedger(object ledger)
    {
        try
        {
            var entries = ledger.GetType().GetProperty("Entries")?.GetValue(ledger);
            return entries is null ? null : CountOf(entries);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static int? CountOf(object value)
    {
        try
        {
            if (value is ICollection collection) return collection.Count;
            var countProperty = value.GetType().GetProperty("Count");
            if (countProperty is not null && countProperty.GetValue(value) is int count) return count;
            var lengthProperty = value.GetType().GetProperty("Length");
            if (lengthProperty is not null && lengthProperty.GetValue(value) is int length) return length;
            if (value is IEnumerable enumerable)
            {
                var total = 0;
                foreach (var _ in enumerable) total++;
                return total;
            }
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
