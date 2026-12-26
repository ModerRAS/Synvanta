using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Simulation;

/// <summary>Fictional derived value used only to exercise the derived-state hook.</summary>
public sealed class PortfolioScoreProjector : IDerivedStateProjector
{
    public string ProjectorId => "fake.portfolio";

    public int ProjectorVersion => 1;

    public DerivedState Project(GameState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var balance = ReadField(state, FakeWorldNames.AccountBalance);
        var itemCount = ReadField(state, FakeWorldNames.ItemCount);
        long score;
        try
        {
            score = checked(balance + (itemCount * 10));
        }
        catch (OverflowException exception)
        {
            throw new InvalidOperationException("The fictional portfolio score overflowed.", exception);
        }

        return new DerivedState(ProjectorId, ProjectorVersion, state.Schema, new IntegerValue(score));
    }

    private static long ReadField(GameState state, string name)
    {
        foreach (var field in state.Root.Fields)
        {
            if (string.Equals(field.Name, name, StringComparison.Ordinal) && field.Value is IntegerValue integer)
            {
                return integer.Value;
            }
        }

        throw new InvalidOperationException($"Game state is missing integer field '{name}'.");
    }
}
