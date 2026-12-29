using Xunit;

namespace MyGardenWorld.Game.Tests;

/// <summary>Guards the Stage 3 Host layout: compositions live only in Compositions/, diagnostics only in
/// Diagnostics/, one namespace, and compositions never do raw file IO (they go through Game FileStores).</summary>
public sealed class HostLayoutArchitectureTests
{
    private static readonly string[] ExpectedDiagnostics = ["ArtifactInspector.cs", "LedgerStatusScanner.cs", "LedgerStatusWebServer.cs", "OfflineCommandLine.cs"];


    private static string HostRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "game", "my-garden-world", "src", "MyGardenWorld.Host", "MyGardenWorld.Host.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "game", "my-garden-world", "src", "MyGardenWorld.Host");
    }

    [Fact]
    public void Host_root_has_no_source_files_outside_subfolders()
    {
        var root = HostRoot();
        var stray = Directory.GetFiles(root, "*.cs");
        Assert.True(stray.Length == 0, "Host root must stay empty of .cs files; found: " + string.Join(", ", stray.Select(Path.GetFileName)));
    }

    [Fact]
    public void Compositions_contains_only_composition_and_registration_files()
    {
        var dir = Path.Combine(HostRoot(), "Compositions");
        var files = Directory.GetFiles(dir, "*.cs");
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            Assert.True(name.EndsWith("HostComposition.cs", StringComparison.Ordinal) || name is "HostFileStoreRegistration.cs" or "LedgerCatalog.cs", name);
        }
    }

    [Fact]
    public void Diagnostics_contains_only_the_diagnostic_entry_points()
    {
        var dir = Path.Combine(HostRoot(), "Diagnostics");
        var names = Directory.GetFiles(dir, "*.cs").Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(ExpectedDiagnostics, names);
    }

    [Fact]
    public void Every_Host_source_uses_the_single_Host_namespace()
    {
        foreach (var file in Directory.GetFiles(HostRoot(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(file);
            Assert.True(text.Contains("namespace MyGardenWorld.Host;", StringComparison.Ordinal) || text.Contains("namespace MyGardenWorld.Host.Diagnostics;", StringComparison.Ordinal), Path.GetFileName(file));
        }
    }

    [Fact]
    public void Compositions_never_do_raw_file_io()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(HostRoot(), "Compositions"), "*.cs"))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("File.ReadAllText", text);
            Assert.DoesNotContain("File.WriteAllText", text);
            Assert.DoesNotContain("new FileStream", text);
            Assert.DoesNotContain("File.Move", text);
        }
    }
}
