using System.Reflection;
using System.Runtime.CompilerServices;

namespace Synvanta.Automation.Architecture.Tests;

public sealed class AssemblyRulesTests
{
    private const string Contracts = "Synvanta.Automation.Contracts";
    private const string Core = "Synvanta.Automation.Core";
    private const string Runtime = "Synvanta.Automation.Runtime";

    private static readonly string[] ForbiddenGameTerms = ["AccountBalance", "ItemCount", "PlayerLevel"];

    private static readonly HashSet<string> ForbiddenStorageTypes = new(StringComparer.Ordinal)
    {
        "System.Object",
        "System.Text.Json.JsonElement",
        "System.Text.Json.JsonDocument",
        "System.Text.Json.Nodes.JsonNode",
        "Newtonsoft.Json.Linq.JObject",
        "Newtonsoft.Json.Linq.JToken",
        "System.Dynamic.ExpandoObject",
    };

    private static readonly HashSet<string> ForbiddenSignatureTypes = new(StringComparer.Ordinal)
    {
        "System.Text.Json.JsonElement",
        "System.Text.Json.JsonDocument",
        "System.Text.Json.Nodes.JsonNode",
        "Newtonsoft.Json.Linq.JObject",
        "Newtonsoft.Json.Linq.JToken",
        "System.Dynamic.ExpandoObject",
    };

    [Fact]
    public void Contracts_uses_only_bcl_types()
    {
        AssertAssemblyReferences(Contracts, [], allowMicrosoftExtensions: false);
    }

    [Fact]
    public void Core_uses_only_bcl_and_contracts()
    {
        AssertAssemblyReferences(Core, [Contracts], allowMicrosoftExtensions: false);
    }

    [Fact]
    public void Runtime_does_not_reference_host_infrastructure_or_adapters()
    {
        AssertAssemblyReferences(Runtime, [Contracts, Core], allowMicrosoftExtensions: true);
    }

    [Fact]
    public void Contracts_and_core_contain_no_game_fields_loose_json_or_dynamic_members()
    {
        var violations = new List<string>();
        foreach (var assemblyName in new[] { Contracts, Core })
        {
            foreach (var type in GetLoadableTypes(LoadAssembly(assemblyName)))
            {
                // Compiler-generated helpers (for example collection-expression cache types) are not authored domain surface.
                if (IsCompilerGeneratedType(type))
                {
                    continue;
                }

                CheckName(type.Name, $"type {type.FullName}", violations);

                foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    CheckName(field.Name, $"field {type.FullName}.{field.Name}", violations);
                    CheckType(field.FieldType, ForbiddenStorageTypes, $"field {type.FullName}.{field.Name}", violations);
                    CheckDynamicAttribute(field, $"field {type.FullName}.{field.Name}", violations);
                }

                foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    CheckName(property.Name, $"property {type.FullName}.{property.Name}", violations);
                    CheckType(property.PropertyType, ForbiddenStorageTypes, $"property {type.FullName}.{property.Name}", violations);
                    CheckDynamicAttribute(property, $"property {type.FullName}.{property.Name}", violations);
                }

                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    if (method.IsSpecialName)
                    {
                        continue;
                    }

                    CheckName(method.Name, $"method {type.FullName}.{method.Name}", violations);
                    CheckType(method.ReturnType, ForbiddenSignatureTypes, $"return type of {type.FullName}.{method.Name}", violations);
                    CheckDynamicAttribute(method, $"method {type.FullName}.{method.Name}", violations);
                    foreach (var parameter in method.GetParameters())
                    {
                        CheckType(parameter.ParameterType, ForbiddenSignatureTypes, $"parameter {parameter.Name} of {type.FullName}.{method.Name}", violations);
                        if (parameter.GetCustomAttributesData().Any(IsDynamicAttribute))
                        {
                            violations.Add($"parameter {parameter.Name} of {type.FullName}.{method.Name} uses dynamic.");
                        }
                    }
                }
            }
        }

        Assert.True(violations.Count == 0, $"Contracts/Core boundary violations:{Environment.NewLine}- {string.Join(Environment.NewLine + "- ", violations)}");
    }

    [Fact]
    public void Contracts_core_and_runtime_have_no_mutable_static_fields()
    {
        var violations = new List<string>();
        foreach (var assemblyName in new[] { Contracts, Core, Runtime })
        {
            foreach (var type in GetLoadableTypes(LoadAssembly(assemblyName)))
            {
                // Static lambdas and other compiler-generated caches are not authored mutable state.
                if (IsCompilerGeneratedType(type))
                {
                    continue;
                }

                foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    if (field.IsLiteral)
                    {
                        continue;
                    }

                    if (!field.IsInitOnly)
                    {
                        violations.Add($"static mutable field {type.FullName}.{field.Name} ({field.FieldType.FullName})");
                        continue;
                    }

                    if (IsMutableCollection(field.FieldType))
                    {
                        violations.Add($"static readonly mutable collection {type.FullName}.{field.Name} ({field.FieldType.FullName})");
                    }
                }
            }
        }

        Assert.True(violations.Count == 0, $"Static mutable state is forbidden:{Environment.NewLine}- {string.Join(Environment.NewLine + "- ", violations)}");
    }

    private static void AssertAssemblyReferences(string assemblyName, string[] allowedSynvantaAssemblies, bool allowMicrosoftExtensions)
    {
        var assembly = LoadAssembly(assemblyName);
        var violations = new List<string>();
        foreach (var reference in assembly.GetReferencedAssemblies())
        {
            var name = reference.Name ?? string.Empty;
            if (IsForbiddenInfrastructure(name, allowMicrosoftExtensions))
            {
                violations.Add(name);
                continue;
            }

            if (allowMicrosoftExtensions && name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal))
            {
                continue;
            }

            if (name.StartsWith("System", StringComparison.Ordinal) || name is "netstandard" or "mscorlib" || allowedSynvantaAssemblies.Contains(name, StringComparer.Ordinal))
            {
                continue;
            }

            violations.Add(name);
        }

        Assert.True(violations.Count == 0, $"{assemblyName} has forbidden assembly references: {string.Join(", ", violations)}");
    }

    private static bool IsForbiddenInfrastructure(string name, bool allowMicrosoftExtensions)
    {
        if (name is "System.Net.Http" or "Newtonsoft.Json" || name.StartsWith("System.Net.Http.", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.Data.Sqlite", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal))
        {
            return true;
        }

        if (name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal))
        {
            return !allowMicrosoftExtensions;
        }

        return name.StartsWith("Synvanta.Automation.", StringComparison.Ordinal) && name is not (Contracts or Core);
    }

    private static Assembly LoadAssembly(string name)
    {
        try
        {
            return Assembly.Load(new AssemblyName(name));
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException($"Unable to load production assembly '{name}'. Is it built and copied to the test output?", exception);
        }
    }

    private static bool IsCompilerGeneratedType(Type type)
    {
        for (var current = type; current is not null; current = current.DeclaringType)
        {
            if (current.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
                || current.Name.Contains('<', StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.Where(static type => type is not null)!;
        }
    }

    private static void CheckName(string name, string location, List<string> violations)
    {
        foreach (var term in ForbiddenGameTerms)
        {
            if (name.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                violations.Add($"{location} leaks fictional game term '{term}'.");
            }
        }
    }

    private static void CheckType(Type type, HashSet<string> forbiddenTypes, string location, List<string> violations)
    {
        if (type.IsArray)
        {
            CheckType(type.GetElementType()!, forbiddenTypes, location, violations);
            return;
        }

        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments())
            {
                CheckType(argument, forbiddenTypes, location, violations);
            }
        }

        var fullName = type.FullName is null ? null : type.IsGenericType ? type.GetGenericTypeDefinition().FullName : type.FullName;
        if (fullName is not null && forbiddenTypes.Contains(fullName))
        {
            violations.Add($"{location} uses forbidden type '{fullName}'.");
        }
    }

    private static void CheckDynamicAttribute(MemberInfo member, string location, List<string> violations)
    {
        if (member.GetCustomAttributesData().Any(IsDynamicAttribute))
        {
            violations.Add($"{location} uses dynamic.");
        }
    }

    private static bool IsDynamicAttribute(CustomAttributeData attribute)
    {
        return attribute.AttributeType.FullName == "System.Runtime.CompilerServices.DynamicAttribute";
    }

    private static bool IsMutableCollection(Type type)
    {
        if (type.IsArray)
        {
            return true;
        }

        if (!type.IsGenericType)
        {
            return false;
        }

        var definition = type.GetGenericTypeDefinition();
        return definition == typeof(List<>)
            || definition == typeof(Dictionary<,>)
            || definition == typeof(HashSet<>)
            || definition == typeof(Queue<>)
            || definition == typeof(Stack<>)
            || definition == typeof(LinkedList<>);
    }
}
