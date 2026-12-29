using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace MyGardenWorld.Game.Tests;

/// <summary>Task B guard: coordinator/preflight/evaluator sources must depend only on
/// consumer-owned narrow store ports, never on concrete *Store classes or direct System.IO.
/// Stores are discovered from the Game assembly so a new concrete store is caught automatically.
/// A store may be exempt from implementing a port only when no coordinator consumes it; that
/// exemption is recorded explicitly in <see cref="PortExemptStores"/>.</summary>
public sealed class CoordinatorDependencyInversionArchitectureTests
{
    private static readonly string[] PortExemptStores = Array.Empty<string>();

    private static string GameRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MyGardenWorld.slnx")))
            dir = dir.Parent;
        if (dir is null) throw new InvalidOperationException("Solution root not found.");
        return Path.GetFileName(dir.FullName) == "my-garden-world"
            ? Path.Combine(dir.FullName, "src", "MyGardenWorld.Game")
            : Path.Combine(dir.FullName, "game", "my-garden-world", "src", "MyGardenWorld.Game");
    }

    private static IEnumerable<Type> ConcreteStores() =>
        Assembly.Load("MyGardenWorld.Game").GetTypes()
        .Where(t => t.IsClass && !t.IsAbstract && t.Name.EndsWith("Store", StringComparison.Ordinal) && t.Namespace is not null && t.Namespace.StartsWith("MyGardenWorld.Game", StringComparison.Ordinal) && !t.Namespace.Contains("Tests", StringComparison.Ordinal));

    [Fact]
    public void Coordinators_do_not_reference_concrete_stores_or_direct_io()
    {
        var storeNames = ConcreteStores().Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        var offenders = new StringBuilder();
        foreach (var file in Directory.EnumerateFiles(GameRoot(), "*.cs", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(file);
            if (!(name.Contains("Coordinator", StringComparison.Ordinal) || name.Contains("Preflight", StringComparison.Ordinal) || name.Contains("Evaluator", StringComparison.Ordinal)))
                continue;
            var text = File.ReadAllText(file);
            foreach (var store in storeNames)
            {
                if (Regex.IsMatch(text, $"(?<![A-Za-z0-9_]){Regex.Escape(store)}(?![A-Za-z0-9_])"))
                    offenders.AppendLine(CultureInfo.InvariantCulture, $"{Path.GetRelativePath(GameRoot(), file)} references concrete store {store}");
            }
            if (text.Contains("using System.IO", StringComparison.Ordinal) || text.Contains("File.", StringComparison.Ordinal) || text.Contains("Directory.", StringComparison.Ordinal))
                offenders.AppendLine(CultureInfo.InvariantCulture, $"{Path.GetRelativePath(GameRoot(), file)} uses direct System.IO");
        }
        Assert.True(offenders.Length == 0, offenders.ToString());
    }

    [Fact]
    public void Every_concrete_store_implements_a_consumer_port()
    {
        var missing = ConcreteStores()
            .Where(t => !PortExemptStores.Contains(t.Name, StringComparer.Ordinal))
            .Where(t => !t.GetInterfaces().Any(i => i.IsPublic && i.Name.StartsWith('I') && i.Namespace is not null && i.Namespace.StartsWith("MyGardenWorld.Game", StringComparison.Ordinal)))
            .Select(t => t.FullName)
            .ToArray();
        Assert.True(missing.Length == 0, "Stores without a consumer port: " + string.Join(", ", missing));
    }
}
