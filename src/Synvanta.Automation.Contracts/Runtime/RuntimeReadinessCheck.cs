namespace Synvanta.Automation.Contracts.Runtime;

public sealed record RuntimeReadinessCheck(string Name, bool IsReady, string? Detail = null);
