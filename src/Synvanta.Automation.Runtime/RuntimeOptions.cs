namespace Synvanta.Automation.Runtime;

public sealed class RuntimeOptions
{
    public const string SectionName = "Runtime";

    public string InstanceName { get; set; } = "synvanta-local";

    public TimeSpan ShutdownTimeout { get; set; } = TimeSpan.FromSeconds(15);

    public TimeSpan HealthCheckInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>When set, the host requests a graceful stop after this duration.</summary>
    public TimeSpan? RunDuration { get; set; }
}
