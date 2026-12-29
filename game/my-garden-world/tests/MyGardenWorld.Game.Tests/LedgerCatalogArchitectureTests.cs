using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

/// <summary>Guards the single-source ledger catalog: Host registrations and LedgerStatusScanner both
/// consume LedgerCatalog, so a store cannot be registered in one place and probed from another list.</summary>
public sealed class LedgerCatalogArchitectureTests
{
    private static string HostRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "game", "my-garden-world", "src", "MyGardenWorld.Host", "MyGardenWorld.Host.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "game", "my-garden-world", "src", "MyGardenWorld.Host");
    }

    [Fact]
    public void Catalog_covers_all_file_stores_and_the_single_state_source_adapter()
    {
        Assert.Equal(47, LedgerCatalog.All.Count);
        Assert.Equal(46, LedgerCatalog.All.Count(entry => entry.Kind == LedgerCatalogKind.FileStore));
        Assert.Equal(1, LedgerCatalog.All.Count(entry => entry.Kind == LedgerCatalogKind.FileStateSource));
        Assert.Equal(LedgerCatalog.All.Count, LedgerCatalog.All.Select(entry => entry.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(LedgerCatalog.All.Count, LedgerCatalog.All.Select(entry => entry.StoreType).Distinct().Count());
        foreach (var entry in LedgerCatalog.All.Where(entry => entry.Probeable))
        {
            Assert.Equal(LedgerCatalogKind.FileStore, entry.Kind);
            Assert.NotNull(entry.FileName);
            Assert.EndsWith(".json", entry.FileName!);
            Assert.Equal(entry.StoreType.Name, entry.Key);
        }
        foreach (var entry in LedgerCatalog.All.Where(entry => !entry.Probeable))
        {
            Assert.Null(entry.FileName);
            Assert.False(string.IsNullOrWhiteSpace(entry.NonProbeableReason));
        }
    }

    [Fact]
    public void Scanner_catalog_is_the_probeable_projection_of_the_single_catalog()
    {
        var expected = LedgerCatalog.Probeable
            .Select(entry => new LedgerCatalogEntry(entry.Key, entry.DisplayName, entry.FileName!, entry.StoreType))
            .ToArray();
        Assert.Equal(expected, LedgerStatusScanner.Catalog);
    }

    [Fact]
    public void Compositions_register_file_stores_only_through_the_catalog_checked_helper()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(HostRoot(), "Compositions"), "*.cs"))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("AddSingleton(_ => new", text);
        }
    }

    [Fact]
    public void Every_catalog_file_store_is_registered_by_a_composition()
    {
        var source = string.Concat(Directory.GetFiles(Path.Combine(HostRoot(), "Compositions"), "*.cs").Select(File.ReadAllText));
        foreach (var entry in LedgerCatalog.All.Where(entry => entry.Kind == LedgerCatalogKind.FileStore))
            Assert.Contains($"RegisterFileStoreOnce(() => new {entry.Key}(", source);
    }
}