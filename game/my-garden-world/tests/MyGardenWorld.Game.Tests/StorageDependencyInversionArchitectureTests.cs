using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Host;

namespace MyGardenWorld.Game.Tests;

/// <summary>
/// Guards the storage dependency inversion: production stores and coordinators may only depend on
/// <see cref="IAtomicLedgerStorage"/>; the concrete <c>FileSystemLedgerStorage</c> adapter and the
/// deleted static engine may appear only in the implementation file and the Host assembly root.
/// </summary>
public sealed class StorageDependencyInversionArchitectureTests
{
    private static string GameRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "game", "my-garden-world", "src", "MyGardenWorld.Game", "MyGardenWorld.Game.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "game", "my-garden-world", "src", "MyGardenWorld.Game");
    }

    [Fact]
    public void Production_sources_never_reference_concrete_storage_adapter_or_static_engine()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Path.Combine(GameRoot(), "Persistence", "FileSystemLedgerStorage.cs"),
        };
        foreach (var file in Directory.GetFiles(GameRoot(), "*.cs", SearchOption.AllDirectories))
        {
            if (allowed.Contains(file)) continue;
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("LedgerFileStoreEngine", text);
            Assert.DoesNotContain("FileSystemLedgerStorage", text);
        }
    }

    [Fact]
    public void Every_catalog_file_store_takes_injected_storage_in_its_constructor()
    {
        var fileStores = LedgerCatalog.All.Where(entry => entry.Kind == LedgerCatalogKind.FileStore).ToArray();
        Assert.Equal(46, fileStores.Length);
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
            if (Path.GetFileName(file) == "FlowerRackMakeAttemptFileStore.cs") continue;
            Assert.DoesNotContain("FlowerRackMakeAttemptFileStore", File.ReadAllText(file));
        }
    }
}
