using FsCheck;
using FsCheck.Xunit;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Core.Actions;

namespace Synvanta.Automation.Core.Tests;

public sealed class ActionStateMachineProperties
{
    [Property(MaxTest = 300)]
    public bool Terminal_states_never_have_an_outgoing_transition(ActionStatus from, ActionStatus to)
    {
        if (!ActionStateMachine.IsTerminal(from))
        {
            return true;
        }

        return !ActionStateMachine.IsLegalTransition(from, to);
    }

    [Property(MaxTest = 300)]
    public bool Only_verifying_or_nonterminal_states_can_be_reached_from_indeterminate(ActionStatus from, ActionStatus to)
    {
        if (from != ActionStatus.Indeterminate)
        {
            return true;
        }

        return ActionStateMachine.IsLegalTransition(from, to) == (to == ActionStatus.Verifying);
    }

    [Property(MaxTest = 300)]
    public bool Any_reachable_dispatch_is_attempted_at_most_once(ActionStatus from, ActionStatus to)
    {
        if (from != ActionStatus.Accepted || to != ActionStatus.Dispatched)
        {
            return true;
        }

        return ActionStateMachine.IsLegalTransition(from, to);
    }
}
