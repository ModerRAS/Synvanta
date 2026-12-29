using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace MyGardenWorld.Game.Tests;

/// <summary>Task B guard: every Game production file except concrete *Store implementations,
/// port interface files and the FileSystemLedgerStorage adapter must depend only on
/// consumer-owned narrow store ports. Executable code (comments and string/char literals
/// stripped) must not name a concrete store type, and reflection must find no concrete
/// store type in any constructor/method parameter or return type, field, property or
/// event of any non-store production type, unwrapping by-ref, arrays, pointers and
/// generic arguments recursively. Concrete stores are discovered both by name and by
/// implementing a consumer <c>I*Store*</c> port, so a store whose name does not end in
/// "Store" is still caught. Read-only role interfaces (names containing "Read") must
/// expose no write member, no write lease and no file path property; a leased-read port
/// (<c>TryAcquireExclusiveLease</c>) is allowed because it only coordinates reads.
/// A store may be exempt from implementing a port only when no consumer uses it;
/// that exemption is recorded explicitly in <see cref="PortExemptStores"/>.</summary>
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

    /// <summary>Concrete stores discovered by name suffix <em>or</em> by implementing a
    /// consumer <c>I*Store*</c> port, so a store with an unusual name is still caught.</summary>
    private static IEnumerable<Type> ConcreteStores() =>
        Assembly.Load("MyGardenWorld.Game").GetTypes()
        .Where(t => t.IsClass && !t.IsAbstract && t.Namespace is not null
            && t.Namespace.StartsWith("MyGardenWorld.Game", StringComparison.Ordinal)
            && !t.Namespace.Contains("Tests", StringComparison.Ordinal))
        .Where(t => t.Name.EndsWith("Store", StringComparison.Ordinal)
            || t.GetInterfaces().Any(i => i.IsPublic && i.Name.StartsWith('I')
                && i.Name.Contains("Store", StringComparison.Ordinal) && i.Namespace is not null
                && i.Namespace.StartsWith("MyGardenWorld.Game", StringComparison.Ordinal)));

    /// <summary>True when <paramref name="type"/> is, or recursively contains through
    /// by-ref/array/pointer unwrapping and generic arguments, a concrete store type.</summary>
    internal static bool ContainsConcreteStore(Type type, IReadOnlySet<Type> storeTypes)
    {
        if (type.IsByRef || type.IsPointer || type.IsArray)
            return ContainsConcreteStore(type.GetElementType()!, storeTypes);
        if (storeTypes.Contains(type)) return true;
        if (type.IsGenericType)
            return type.GetGenericArguments().Any(argument => ContainsConcreteStore(argument, storeTypes));
        return false;
    }

    /// <summary>Every member (public and non-public, declared only) of <paramref name="type"/>
    /// that exposes a concrete store in a parameter, return type, field, property or event.</summary>
    internal static IReadOnlyList<string> FindConcreteStoreLeaks(Type type, IReadOnlySet<Type> storeTypes)
    {
        var leaks = new List<string>();
        foreach (var member in type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            var memberTypes = member switch
            {
                MethodInfo method => method.GetParameters().Select(p => p.ParameterType)
                    .Append(method.ReturnType),
                FieldInfo field => new[] { field.FieldType! },
                PropertyInfo property => new[] { property.PropertyType },
                EventInfo eventInfo => new[] { eventInfo.EventHandlerType! },
                _ => Array.Empty<Type>()
            };
            foreach (var memberType in memberTypes)
            {
                if (ContainsConcreteStore(memberType, storeTypes))
                    leaks.Add($"{type.FullName}.{member.Name} exposes concrete store via {memberType}");
            }
        }
        return leaks;
    }

    /// <summary>Read-only role interfaces (names containing "Read") must not expose
    /// <c>Write*</c>/<c>TryWrite*</c> members, a lease whose name mentions "Write", or
    /// <c>FullPath</c>/<c>Path</c>/<c>FilePath</c> properties. Checked over the whole
    /// inheritance chain, not only declared members.</summary>
    internal static IReadOnlyList<string> FindReadOnlyInterfaceViolations(Type interfaceType)
    {
        var violations = new List<string>();
        foreach (var chain in new[] { interfaceType }.Concat(interfaceType.GetInterfaces()))
        {
            foreach (var method in chain.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (method.Name.StartsWith("Write", StringComparison.Ordinal)
                    || method.Name.StartsWith("TryWrite", StringComparison.Ordinal))
                    violations.Add($"{interfaceType.FullName} exposes write member {method.Name}");
                if (method.Name.Contains("Lease", StringComparison.Ordinal)
                    && method.Name.Contains("Write", StringComparison.Ordinal))
                    violations.Add($"{interfaceType.FullName} exposes write lease member {method.Name}");
            }
            foreach (var property in chain.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (property.Name is "FullPath" or "Path" or "FilePath")
                    violations.Add($"{interfaceType.FullName} exposes path property {property.Name}");
            }
        }
        return violations;
    }

    private static bool IsReadOnlyRoleInterface(Type type) =>
        type.IsInterface && type.IsPublic && type.Namespace is not null
        && type.Namespace.StartsWith("MyGardenWorld.Game", StringComparison.Ordinal)
        && !type.Namespace.Contains("Tests", StringComparison.Ordinal)
        && type.Name.Contains("Read", StringComparison.Ordinal);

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
            offenders.AddRange(FindConcreteStoreLeaks(type, storeTypes));
        }
        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void Read_only_role_interfaces_expose_no_write_lease_or_path_surface()
    {
        var offenders = new List<string>();
        foreach (var type in Assembly.Load("MyGardenWorld.Game").GetTypes())
        {
            if (IsReadOnlyRoleInterface(type))
                offenders.AddRange(FindReadOnlyInterfaceViolations(type));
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
