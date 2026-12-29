using MyGardenWorld.Game.ActivityRewards;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

/// <summary>Mutation self-tests for the DIP guards: deliberately leaky types and source
/// snippets are fed to the guard helpers and the guards must catch them. These prove the
/// guards have teeth; a guard that never fails would also pass the production scans.
/// The mutants live in the test assembly (namespace <c>*.Tests</c>), which the production
/// scans exclude, so they only exercise the helpers directly.</summary>
public sealed class DipGuardMutationTests
{
    private static readonly HashSet<Type> StoreTypes = new()
    {
        typeof(YzCallAttemptFileStore)
    };

    private sealed class MutantLeakyCoordinator
    {
        private readonly List<YzCallAttemptFileStore> _leakedField = new();

        public Dictionary<string, YzCallAttemptFileStore[]> LeakedProperty { get; set; } = new();

        public MutantLeakyCoordinator(YzCallAttemptFileStore store) => _leakedField.Add(store);

        public YzCallAttemptFileStore LeakedReturn() => _leakedField[0];

        public static void LeakedByRef(ref YzCallAttemptFileStore store) { }

        public static void LeakedGeneric(List<Dictionary<string, YzCallAttemptFileStore>> stores) { }
    }

    private interface IMutantReadStore
    {
        void Write(object ledger);
        void TryWrite(object ledger);
        string FullPath { get; }
        string FilePath { get; }
        ILedgerLease? TryAcquireWriteLease(out string? errorMessage);
        string ReadSnapshot(); // legitimate read member; must not be flagged
        ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage); // leased-read; allowed
    }

    [Fact]
    public void Reflection_guard_catches_private_field_generic_property_return_and_byref_leaks()
    {
        var leaks = CoordinatorDependencyInversionArchitectureTests.FindConcreteStoreLeaks(
            typeof(MutantLeakyCoordinator), StoreTypes);
        Assert.Contains(leaks, leak => leak.Contains("_leakedField", StringComparison.Ordinal));
        Assert.Contains(leaks, leak => leak.Contains("LeakedProperty", StringComparison.Ordinal));
        Assert.Contains(leaks, leak => leak.Contains("MutantLeakyCoordinator", StringComparison.Ordinal)); // constructor parameter
        Assert.Contains(leaks, leak => leak.Contains("LeakedReturn", StringComparison.Ordinal));
        Assert.Contains(leaks, leak => leak.Contains("LeakedByRef", StringComparison.Ordinal));
        Assert.Contains(leaks, leak => leak.Contains("LeakedGeneric", StringComparison.Ordinal));
    }

    [Fact]
    public void Reflection_guard_cleans_a_port_only_coordinator()
    {
        var leaks = CoordinatorDependencyInversionArchitectureTests.FindConcreteStoreLeaks(
            typeof(IYzCallAttemptReadStore), StoreTypes);
        Assert.Empty(leaks);
    }

    [Fact]
    public void Read_only_interface_guard_catches_write_members_path_properties_and_write_leases()
    {
        var violations = CoordinatorDependencyInversionArchitectureTests.FindReadOnlyInterfaceViolations(typeof(IMutantReadStore));
        Assert.Contains(violations, v => v.Contains("Write", StringComparison.Ordinal) && v.Contains("write member", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.Contains("TryWrite", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.Contains("FullPath", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.Contains("FilePath", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.Contains("TryAcquireWriteLease", StringComparison.Ordinal));
        Assert.DoesNotContain(violations, v => v.Contains("ReadSnapshot", StringComparison.Ordinal));
        Assert.DoesNotContain(violations, v => v.Contains("TryAcquireExclusiveLease", StringComparison.Ordinal));
    }

    [Fact]
    public void Host_guard_catches_self_registration_and_adapter_construction_outside_exceptions()
    {
        var violations = StorageDependencyInversionArchitectureTests.FindHostStorageViolations(
            "SomeHostComposition.cs",
            "services.AddSingleton<IAtomicLedgerStorage>(_ => new FileSystemLedgerStorage());");
        Assert.Contains(violations, v => v.Contains("self-registers", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.Contains("names the concrete", StringComparison.Ordinal));
    }

    [Fact]
    public void Host_guard_catches_write_surface_in_the_diagnostics_probe()
    {
        var violations = StorageDependencyInversionArchitectureTests.FindHostStorageViolations(
            StorageDependencyInversionArchitectureTests.DiagnosticsProbeFileName,
            "var store = Activator.CreateInstance(entry.StoreType, path, new FileSystemLedgerStorage());"
            + " storage.TryWriteTextAtomic(path, text);");
        Assert.Single(violations);
        Assert.Contains("write surface", violations[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Host_guard_allows_the_recorded_exceptions()
    {
        Assert.Empty(StorageDependencyInversionArchitectureTests.FindHostStorageViolations(
            StorageDependencyInversionArchitectureTests.RegistrationFileName,
            "services.AddSingleton<IAtomicLedgerStorage>(_ => new FileSystemLedgerStorage());"));
        Assert.Empty(StorageDependencyInversionArchitectureTests.FindHostStorageViolations(
            StorageDependencyInversionArchitectureTests.DiagnosticsProbeFileName,
            "var store = Activator.CreateInstance(entry.StoreType, path, new FileSystemLedgerStorage());"));
    }

    [Fact]
    public void Game_guard_catches_adapter_and_deleted_engine_references()
    {
        Assert.NotEmpty(StorageDependencyInversionArchitectureTests.FindGameStorageViolations(
            "SomeStore.cs", "var storage = new FileSystemLedgerStorage();"));
        Assert.NotEmpty(StorageDependencyInversionArchitectureTests.FindGameStorageViolations(
            "SomeStore.cs", "var engine = LedgerFileStoreEngine.Read(path);"));
        Assert.Empty(StorageDependencyInversionArchitectureTests.FindGameStorageViolations(
            "FileSystemLedgerStorage.cs", "public sealed class FileSystemLedgerStorage"));
    }
}
