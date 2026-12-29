using System.Text.RegularExpressions;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Host;

namespace MyGardenWorld.Game.Tests;

/// <summary>
/// Guards the storage dependency inversion: production stores and coordinators may only depend on
/// <see cref="IAtomicLedgerStorage"/>; the concrete <c>FileSystemLedgerStorage</c> adapter and the
/// deleted static engine may appear only in the implementation file and in the two explicitly
/// recorded Host exceptions below. The Host scan is part of the guard because the adapter may be
/// constructed (or the port self-registered) in the Host assembly too.
///
/// Host exceptions (exact, and only these two files may name the adapter):
/// <list>
/// <item><c>HostFileStoreRegistration.cs</c>: the sole self-registration site
/// (<c>AddSingleton&lt;IAtomicLedgerStorage&gt;</c>) and adapter construction.</item>
/// <item><c>Diagnostics/LedgerStatusScanner.cs</c>: a read-only diagnostics probe that constructs
/// the adapter only to call <c>Read()</c>; it must never touch the write surface
/// (<c>TryWriteTextAtomic</c> / <c>TryAcquireExclusiveLock</c>).</item>
/// </list>
/// A new Host file naming the adapter fails this guard until it is reviewed and recorded here.
///
/// Substitute note: in-memory substitutes used by unit tests (for example
/// <c>DirectoryAwareInMemoryLedgerStorage</c> in the contract tests) only pin the
/// <see cref="IAtomicLedgerStorage"/> contract at unit level; they do not replace file
/// integration tests against the real <c>FileSystemLedgerStorage</c>.
/// </summary>
public sealed class StorageDependencyInversionArchitectureTests
{
    internal const string RegistrationFileName = "HostFileStoreRegistration.cs";
    internal const string DiagnosticsProbeFileName = "LedgerStatusScanner.cs";

    private static readonly Regex StorageSelfRegistration = new(
        @"Add(?:Singleton|Scoped|Transient)\s*<\s*IAtomicLedgerStorage\b|Add(?:Singleton|Scoped|Transient)\s*\(\s*typeof\(\s*IAtomicLedgerStorage\s*\)",
        RegexOptions.CultureInvariant);

    private static readonly Regex ConcreteAdapterConstruction = new(
        @"new\s+FileSystemLedgerStorage\s*\(", RegexOptions.CultureInvariant);

    private static readonly Regex WriteSurface = new(
        @"\bTryWriteTextAtomic\b|\bTryAcquireExclusiveLock\b", RegexOptions.CultureInvariant);

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MyGardenWorld.slnx")))
            dir = dir.Parent;
        if (dir is null) throw new InvalidOperationException("Solution root not found.");
        return dir.FullName;
    }

    private static string GameRoot() => Path.GetFileName(RepoRoot()) == "my-garden-world"
        ? Path.Combine(RepoRoot(), "src", "MyGardenWorld.Game")
        : Path.Combine(RepoRoot(), "game", "my-garden-world", "src", "MyGardenWorld.Game");
    private static string HostRoot() => Path.GetFileName(RepoRoot()) == "my-garden-world"
        ? Path.Combine(RepoRoot(), "src", "MyGardenWorld.Host")
        : Path.Combine(RepoRoot(), "game", "my-garden-world", "src", "MyGardenWorld.Host");

    /// <summary>
    /// Pure, testable check of one Host source file. The registration file may self-register and
    /// construct the adapter; the diagnostics probe may construct it but must stay read-only;
    /// every other Host file must not name the adapter or self-register the port.
    /// </summary>
    internal static IReadOnlyList<string> FindHostStorageViolations(string fileName, string source)
    {
        var violations = new List<string>();
        var isRegistration = fileName == RegistrationFileName;
        var isProbe = fileName == DiagnosticsProbeFileName;
        if (!isRegistration && !isProbe && source.Contains("FileSystemLedgerStorage", StringComparison.Ordinal))
            violations.Add($"{fileName} names the concrete FileSystemLedgerStorage adapter");
        if (!isRegistration && StorageSelfRegistration.IsMatch(source))
            violations.Add($"{fileName} self-registers IAtomicLedgerStorage");
        if (isProbe && WriteSurface.IsMatch(source))
            violations.Add($"{fileName} is a read-only diagnostics probe but touches the write surface");
        return violations;
    }

    /// <summary>Pure check of one Game source file: neither the deleted static engine nor the
    /// concrete adapter name may appear outside the implementation file.</summary>
    internal static IReadOnlyList<string> FindGameStorageViolations(string fileName, string source)
    {
        if (fileName == "FileSystemLedgerStorage.cs") return Array.Empty<string>();
        var violations = new List<string>();
        if (source.Contains("LedgerFileStoreEngine", StringComparison.Ordinal))
            violations.Add($"{fileName} references the deleted static engine LedgerFileStoreEngine");
        if (source.Contains("FileSystemLedgerStorage", StringComparison.Ordinal))
            violations.Add($"{fileName} references the concrete FileSystemLedgerStorage adapter");
        return violations;
    }

    [Fact]
    public void Production_sources_never_reference_concrete_storage_adapter_or_static_engine()
    {
        var offenders = new List<string>();
        foreach (var file in Directory.GetFiles(GameRoot(), "*.cs", SearchOption.AllDirectories))
            offenders.AddRange(FindGameStorageViolations(Path.GetFileName(file), File.ReadAllText(file)));
        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void Host_sources_only_use_the_adapter_in_the_recorded_exceptions()
    {
        var offenders = new List<string>();
        var adapterFiles = new List<string>();
        foreach (var file in Directory.GetFiles(HostRoot(), "*.cs", SearchOption.AllDirectories))
        {
            var source = File.ReadAllText(file);
            if (source.Contains("FileSystemLedgerStorage", StringComparison.Ordinal))
                adapterFiles.Add(Path.GetFileName(file));
            offenders.AddRange(FindHostStorageViolations(Path.GetFileName(file), source));
        }
        // The exception set is exact: only the registration file and the read-only probe.
        Assert.Equal(
            new[] { DiagnosticsProbeFileName, RegistrationFileName }.OrderBy(name => name, StringComparer.Ordinal),
            adapterFiles.OrderBy(name => name, StringComparer.Ordinal));
        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void Every_catalog_file_store_takes_injected_storage_in_its_constructor()
    {
        var fileStores = LedgerCatalog.All.Where(entry => entry.Kind == LedgerCatalogKind.FileStore).ToArray();
        Assert.Equal(47, fileStores.Length);
        foreach (var entry in fileStores)
        {
            var ctors = entry.StoreType.GetConstructors();
            Assert.True(ctors.Any(c =>
                c.GetParameters().Length == 2 &&
                c.GetParameters()[0].ParameterType == typeof(string) &&
                c.GetParameters()[1].ParameterType == typeof(IAtomicLedgerStorage)),
                $"{entry.StoreType.Name} must expose a (string, IAtomicLedgerStorage) constructor.");
        }
    }

    [Fact]
    public void Flower_rack_coordinator_never_references_the_concrete_file_store()
    {
        var flowerRack = Path.Combine(GameRoot(), "FlowerRack");
        foreach (var file in Directory.GetFiles(flowerRack, "*.cs"))
        {
            if (Path.GetFileName(file) is "FlowerRackMakeAttemptFileStore.cs" or "FlowerRackMakeAttemptArchiveFileStore.cs") continue;
            Assert.DoesNotContain("FlowerRackMakeAttemptFileStore", File.ReadAllText(file));
        }
    }
}
