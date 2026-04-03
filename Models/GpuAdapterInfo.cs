namespace LiteTelemetryMonitor.Models;

public sealed class GpuAdapterInfo
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required string HardwareType { get; init; }

    public required string DisplayName { get; init; }

    public bool IsActive { get; init; }
}
