using System.Reflection;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Simulation;

namespace Synvanta.Automation.Architecture.Tests;

public sealed class ActionBoundaryTests
{
    private static readonly Type[] ForbiddenStrategyTypes =
    [
        typeof(IActionExecutor),
        typeof(IExternalSystemAdapter),
        typeof(IObservationSource),
        typeof(IObservationPipeline),
        typeof(IUnitOfWork),
        typeof(IActionRepository),
        typeof(IDecisionRepository),
        typeof(IInboundObservationStore),
    ];

    [Fact]
    public void Strategy_uses_only_read_only_proposal_contracts()
    {
        var assembly = typeof(FakeGameStrategy).Assembly;
        var referenced = assembly.GetReferencedAssemblies().Select(static name => name.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var forbiddenAssembly in new[] { "Synvanta.Automation.Core", "Synvanta.Automation.Persistence.Sqlite", "Synvanta.Automation.FakeAdapter", "Synvanta.Automation.Runtime", "Synvanta.Automation.Host" })
        {
            Assert.DoesNotContain(forbiddenAssembly, referenced);
        }

        var strategies = assembly.GetTypes().Where(static type => !type.IsAbstract && typeof(IStrategy).IsAssignableFrom(type)).ToArray();
        var strategy = Assert.Single(strategies);
        Assert.Equal(typeof(FakeGameStrategy), strategy);
        const BindingFlags surfaces = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var referencedTypes = new List<Type>();
        foreach (var field in strategy.GetFields(surfaces))
        {
            referencedTypes.Add(field.FieldType);
        }

        foreach (var property in strategy.GetProperties(surfaces))
        {
            referencedTypes.Add(property.PropertyType);
        }

        foreach (var method in strategy.GetMethods(surfaces))
        {
            referencedTypes.Add(method.ReturnType);
            referencedTypes.AddRange(method.GetParameters().Select(static parameter => parameter.ParameterType));
        }

        var expanded = referencedTypes.SelectMany(Expand).ToArray();
        Assert.DoesNotContain(expanded, static type => ForbiddenStrategyTypes.Contains(type));
    }

    private static IEnumerable<Type> Expand(Type type)
    {
        yield return type;
        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments().SelectMany(Expand))
            {
                yield return argument;
            }
        }
    }
}
