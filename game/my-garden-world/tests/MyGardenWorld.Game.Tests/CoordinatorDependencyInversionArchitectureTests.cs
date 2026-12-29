using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace MyGardenWorld.Game.Tests;

/// <summary>Task B guard: every Game production file except concrete *Store implementations,
/// port interface files and the FileSystemLedgerStorage adapter must depend only on
/// consumer-owned narrow store ports. Executable code (comments and string/char literals
/// stripped) must not name a concrete store type, and reflection must find no concrete
/// store type in any constructor/method parameter, field or property. Stores are discovered
/// from the Game assembly so a new concrete store is caught automatically. A store may be
/// exempt from implementing a port only when no consumer uses it; that exemption is recorded
/// explicitly in <see cref="PortExemptStores"/>.</summary>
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

    /// <summary>Removes line/block comments and string/char literals so only executable code remains.</summary>
    private static string StripCommentsAndLiterals(string source)
    {
        var builder = new StringBuilder(source.Length);
        var i = 0;
        while (i < source.Length)
        {
            var c = source[i];
            if (c == '/' && i + 1 < source.Length && source[i + 1] == '/')
            {
                while (i < source.Length && source[i] != '\n') i++;
                continue;
            }
            if (c == '/' && i + 1 < source.Length && source[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                i = Math.Min(i + 2, source.Length);
                builder.Append(' ');
                continue;
            }
            var verbatim = false;
            var quoteIndex = -1;
            if (c == '"') quoteIndex = i;
            else if (c == '@' && i + 1 < source.Length && source[i + 1] == '"') { verbatim = true; quoteIndex = i + 1; }
            else if (c == '$' && i + 1 < source.Length && source[i + 1] == '"') quoteIndex = i + 1;
            else if (c == '$' && i + 2 < source.Length && source[i + 1] == '@' && source[i + 2] == '"') { verbatim = true; quoteIndex = i + 2; }
            else if (c == '\'')
            {
                i++;
                while (i < source.Length && source[i] != '\'') { if (source[i] == '\\') i++; i++; }
                i++;
                builder.Append(' ');
                continue;
            }
            if (quoteIndex >= 0)
            {
                i = quoteIndex + 1;
                while (i < source.Length)
                {
                    if (!verbatim && source[i] == '\\') { i += 2; continue; }
                    if (source[i] == '"')
                    {
                        if (verbatim && i + 1 < source.Length && source[i + 1] == '"') { i += 2; continue; }
                        i++;
                        break;
                    }
                    i++;
                }
                builder.Append(' ');
                continue;
            }
            builder.Append(c);
            i++;
        }
        return builder.ToString();
    }

    [Fact]
    public void Production_sources_do_not_reference_concrete_stores()
    {
        var patterns = ConcreteStores().Select(store => new KeyValuePair<string, Regex>(store.Name,
            new Regex($"(?<![A-Za-z0-9_]){Regex.Escape(store.Name)}(?![A-Za-z0-9_])", RegexOptions.CultureInvariant))).ToArray();
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(GameRoot(), "*.cs", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(file);
            if (name.EndsWith("Store.cs", StringComparison.Ordinal) || name == "FileSystemLedgerStorage.cs")
                continue;
            var code = StripCommentsAndLiterals(File.ReadAllText(file));
            foreach (var (store, pattern) in patterns)
            {
                if (pattern.IsMatch(code))
                    offenders.Add($"{Path.GetRelativePath(GameRoot(), file)} references concrete store {store}");
            }
            if (name.Contains("Coordinator", StringComparison.Ordinal) || name.Contains("Preflight", StringComparison.Ordinal) || name.Contains("Evaluator", StringComparison.Ordinal) || name.Contains("Reservation", StringComparison.Ordinal))
            {
                if (code.Contains("using System.IO", StringComparison.Ordinal) || code.Contains("File.", StringComparison.Ordinal) || code.Contains("Directory.", StringComparison.Ordinal))
                    offenders.Add($"{Path.GetRelativePath(GameRoot(), file)} uses direct System.IO");
            }
        }
        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void No_production_type_exposes_a_concrete_store_in_members()
    {
        var storeTypes = ConcreteStores().ToHashSet();
        var offenders = new List<string>();
        foreach (var type in Assembly.Load("MyGardenWorld.Game").GetTypes())
        {
            if (type.IsAbstract || type.IsInterface || storeTypes.Contains(type) || type.Namespace is null || !type.Namespace.StartsWith("MyGardenWorld.Game", StringComparison.Ordinal) || type.Namespace.Contains("Tests", StringComparison.Ordinal))
                continue;
            var declaring = type.DeclaringType;
            while (declaring is not null && !storeTypes.Contains(declaring))
                declaring = declaring.DeclaringType;
            if (declaring is not null)
                continue; // nested inside a concrete store implementation; its store reference is the store's own wiring.
            foreach (var member in type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                var memberTypes = member switch
                {
                    MethodBase method => method.GetParameters().Select(p => p.ParameterType),
                    FieldInfo field => new[] { field.FieldType },
                    PropertyInfo property => new[] { property.PropertyType },
                    _ => Array.Empty<Type>()
                };
                foreach (var memberType in memberTypes)
                {
                    var unwrapped = memberType.IsByRef ? memberType.GetElementType() : memberType;
                    if (unwrapped is not null && storeTypes.Contains(unwrapped))
                        offenders.Add($"{type.FullName}.{member.Name} exposes concrete store {unwrapped.Name}");
                }
            }
        }
        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders));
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