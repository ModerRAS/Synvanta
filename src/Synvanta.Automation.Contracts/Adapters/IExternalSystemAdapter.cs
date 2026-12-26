using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Observation;

namespace Synvanta.Automation.Contracts.Adapters;

public interface IExternalSystemAdapter : IObservationSource, IActionExecutor
{
}
