namespace LiteTelemetryMonitor.Models;

public sealed class TelemetrySnapshot
{
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;

    public string? CpuName { get; init; }

    public string? GpuName { get; init; }

    public float? CpuUtilizationPercent { get; init; }

    public float? CpuTemperatureC { get; init; }

    public float? CpuPackagePowerW { get; init; }

    public float? GpuUtilizationPercent { get; init; }

    public float? GpuTemperatureC { get; init; }

    public float? GpuPowerW { get; init; }
}
