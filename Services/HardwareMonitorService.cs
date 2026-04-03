using System.Diagnostics;
using System.Management;
using LibreHardwareMonitor.Hardware;
using LiteTelemetryMonitor.Models;

namespace LiteTelemetryMonitor.Services;

public sealed class HardwareMonitorService : IDisposable
{
    private readonly Computer _computer;
    private string? _selectedGpuIdentifier;

    public string? SelectedGpuIdentifier => _selectedGpuIdentifier;

    public HardwareMonitorService()
    {
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = false,
            IsMotherboardEnabled = true,
            IsStorageEnabled = false,
            IsNetworkEnabled = false,
            IsControllerEnabled = false,
            IsBatteryEnabled = false
        };

        _computer.Open();
    }

    public void SetSelectedGpu(string? gpuIdentifier)
    {
        _selectedGpuIdentifier = string.IsNullOrWhiteSpace(gpuIdentifier)
            ? null
            : gpuIdentifier;
    }

    public IReadOnlyList<GpuAdapterInfo> GetGpuAdapters()
    {
        var result = new List<GpuAdapterInfo>();

        foreach (var hardware in _computer.Hardware)
        {
            if (!IsGpuHardware(hardware.HardwareType))
            {
                continue;
            }

            UpdateHardwareTree(hardware);

            var typeLabel = GetGpuTypeLabel(hardware.HardwareType);
            var isActive = HasGpuActivity(hardware);
            var state = isActive ? "active" : "idle";

            result.Add(new GpuAdapterInfo
            {
                Id = GetHardwareIdentifier(hardware),
                Name = hardware.Name,
                HardwareType = typeLabel,
                IsActive = isActive,
                DisplayName = $"{hardware.Name} ({typeLabel}, {state})"
            });
        }

        return result;
    }

    public TelemetrySnapshot ReadSnapshot()
    {
        string? cpuName = null;
        string? gpuName = null;

        var gpuHardwares = new List<IHardware>(4);

        float? cpuUtilization = null;
        float? cpuTemperature = null;
        float? cpuPackagePower = null;

        float? gpuUtilization = null;
        float? gpuTemperature = null;
        float? gpuPower = null;

        foreach (var hardware in _computer.Hardware)
        {
            UpdateHardwareTree(hardware);

            switch (hardware.HardwareType)
            {
                case HardwareType.Cpu:
                    if (string.IsNullOrWhiteSpace(cpuName))
                    {
                        cpuName = hardware.Name;
                    }

                    ReadCpuSensors(hardware, ref cpuUtilization, ref cpuTemperature, ref cpuPackagePower);
                    break;
                case HardwareType.Motherboard:
                    // Also try to read CPU sensors from motherboard hardware
                    ReadCpuSensors(hardware, ref cpuUtilization, ref cpuTemperature, ref cpuPackagePower);
                    break;
                case HardwareType.GpuNvidia:
                case HardwareType.GpuAmd:
                case HardwareType.GpuIntel:
                    gpuHardwares.Add(hardware);
                    break;
            }
        }

        var selectedGpu = ResolveSelectedGpuHardware(gpuHardwares);
        if (selectedGpu is not null)
        {
            gpuName = selectedGpu.Name;
            ReadGpuSensors(selectedGpu, ref gpuUtilization, ref gpuTemperature, ref gpuPower);
        }

        // Trigger fallback only if sensors are truly null (not found)
        if (cpuTemperature is null || cpuPackagePower is null)
        {
            ReadCpuFallbackSensors(_computer.Hardware, ref cpuTemperature, ref cpuPackagePower);
        }

        // Final fallback: accept ANY temperature/power sensor from non-GPU hardware
        if (cpuTemperature is null || cpuPackagePower is null)
        {
            ReadCpuFinalFallback(_computer.Hardware, ref cpuTemperature, ref cpuPackagePower);
        }
        // Last resort: try WMI and PerformanceCounter
        if (cpuTemperature is null || cpuPackagePower is null)
        {
            TryReadCpuFromWmi(ref cpuTemperature, ref cpuPackagePower);
        }
        return new TelemetrySnapshot
        {
            Timestamp = DateTime.Now,
            CpuName = cpuName,
            GpuName = gpuName,
            CpuUtilizationPercent = cpuUtilization,
            CpuTemperatureC = cpuTemperature,
            CpuPackagePowerW = cpuPackagePower,
            GpuUtilizationPercent = gpuUtilization,
            GpuTemperatureC = gpuTemperature,
            GpuPowerW = gpuPower
        };
    }

    private IHardware? ResolveSelectedGpuHardware(IReadOnlyList<IHardware> gpuHardwares)
    {
        if (gpuHardwares.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(_selectedGpuIdentifier))
        {
            for (var i = 0; i < gpuHardwares.Count; i++)
            {
                var hardware = gpuHardwares[i];
                if (string.Equals(GetHardwareIdentifier(hardware), _selectedGpuIdentifier, StringComparison.Ordinal))
                {
                    return hardware;
                }
            }
        }

        IHardware? firstAny = null;
        IHardware? firstDiscreteAny = null;
        IHardware? firstActiveAny = null;
        IHardware? firstActiveDiscrete = null;

        for (var i = 0; i < gpuHardwares.Count; i++)
        {
            var hardware = gpuHardwares[i];

            firstAny ??= hardware;

            var isDiscrete = IsDiscreteGpuType(hardware.HardwareType);
            if (isDiscrete && firstDiscreteAny is null)
            {
                firstDiscreteAny = hardware;
            }

            var isActive = HasGpuActivity(hardware);
            if (isActive && firstActiveAny is null)
            {
                firstActiveAny = hardware;
            }

            if (isActive && isDiscrete && firstActiveDiscrete is null)
            {
                firstActiveDiscrete = hardware;
            }
        }

        var selected = firstActiveDiscrete ?? firstActiveAny ?? firstDiscreteAny ?? firstAny;
        if (selected is not null)
        {
            _selectedGpuIdentifier = GetHardwareIdentifier(selected);
        }

        return selected;
    }

    private static void UpdateHardwareTree(IHardware hardware)
    {
        hardware.Update();

        foreach (var subHardware in hardware.SubHardware)
        {
            UpdateHardwareTree(subHardware);
        }
    }

    private static void ReadCpuSensors(
        IHardware hardware,
        ref float? cpuUtilization,
        ref float? cpuTemperature,
        ref float? cpuPackagePower)
    {
        var cpuLoadScore = -1;
        var cpuTempScore = -1;
        var cpuPowerScore = -1;

        foreach (var sensor in EnumerateSensors(hardware))
        {
            if (sensor.Value is null)
            {
                continue;
            }

            var value = sensor.Value.Value;
            var name = sensor.Name;

            switch (sensor.SensorType)
            {
                case SensorType.Load:
                    var loadScore = GetCpuLoadScore(name);
                    if (loadScore > cpuLoadScore)
                    {
                        cpuUtilization = value;
                        cpuLoadScore = loadScore;
                    }

                    break;
                case SensorType.Temperature:
                    var tempScore = GetCpuTemperatureScore(name);
                    if (tempScore > cpuTempScore)
                    {
                        cpuTemperature = value;
                        cpuTempScore = tempScore;
                    }

                    break;
                case SensorType.Power:
                    var powerScore = GetCpuPowerScore(name);
                    if (powerScore > cpuPowerScore)
                    {
                        cpuPackagePower = value;
                        cpuPowerScore = powerScore;
                    }

                    break;
                case SensorType.Voltage:
                case SensorType.Clock:
                    // Ignore other sensor types for CPU
                    break;
            }
        }
    }

    private static void ReadGpuSensors(
        IHardware hardware,
        ref float? gpuUtilization,
        ref float? gpuTemperature,
        ref float? gpuPower)
    {
        var gpuLoadScore = -1;
        var gpuTempScore = -1;
        var gpuPowerScore = -1;

        foreach (var sensor in EnumerateSensors(hardware))
        {
            if (sensor.Value is null)
            {
                continue;
            }

            var value = sensor.Value.Value;
            var name = sensor.Name;

            switch (sensor.SensorType)
            {
                case SensorType.Load:
                    var loadScore = GetGpuLoadScore(name);
                    if (loadScore > gpuLoadScore)
                    {
                        gpuUtilization = value;
                        gpuLoadScore = loadScore;
                    }

                    break;
                case SensorType.Temperature:
                    var tempScore = GetGpuTemperatureScore(name);
                    if (tempScore > gpuTempScore)
                    {
                        gpuTemperature = value;
                        gpuTempScore = tempScore;
                    }

                    break;
                case SensorType.Power:
                    var powerScore = GetGpuPowerScore(name);
                    if (powerScore > gpuPowerScore)
                    {
                        gpuPower = value;
                        gpuPowerScore = powerScore;
                    }

                    break;
                case SensorType.Voltage:
                case SensorType.Clock:
                    // Ignore other sensor types for GPU
                    break;
            }
        }
    }

    private static void ReadCpuFallbackSensors(
        IEnumerable<IHardware> hardwareRoots,
        ref float? cpuTemperature,
        ref float? cpuPackagePower)
    {
        var tempScore = -1;
        var powerScore = -1;

        foreach (var hardware in hardwareRoots)
        {
            if (IsGpuHardware(hardware.HardwareType))
            {
                continue;
            }

            ReadCpuFallbackFromHardware(hardware, ref cpuTemperature, ref tempScore, ref cpuPackagePower, ref powerScore);

            if (cpuTemperature is not null && cpuPackagePower is not null)
            {
                break;
            }
        }
    }

    private static void ReadCpuFallbackFromHardware(
        IHardware hardware,
        ref float? cpuTemperature,
        ref int tempScore,
        ref float? cpuPackagePower,
        ref int powerScore)
    {
        foreach (var sensor in hardware.Sensors)
        {
            if (sensor.Value is null)
            {
                continue;
            }

            var value = sensor.Value.Value;
            var sensorName = sensor.Name;
            var hardwareName = hardware.Name;

            switch (sensor.SensorType)
            {
                case SensorType.Temperature:
                    var fallbackTempScore = GetCpuFallbackTemperatureScore(hardwareName, sensorName);
                    if (fallbackTempScore > tempScore)
                    {
                        cpuTemperature = value;
                        tempScore = fallbackTempScore;
                    }

                    break;
                case SensorType.Power:
                    var fallbackPowerScore = GetCpuFallbackPowerScore(hardwareName, sensorName);
                    if (fallbackPowerScore > powerScore)
                    {
                        cpuPackagePower = value;
                        powerScore = fallbackPowerScore;
                    }

                    break;
            }
        }

        foreach (var subHardware in hardware.SubHardware)
        {
            ReadCpuFallbackFromHardware(subHardware, ref cpuTemperature, ref tempScore, ref cpuPackagePower, ref powerScore);
        }
    }

    private static void ReadCpuFinalFallback(
        IEnumerable<IHardware> hardwareRoots,
        ref float? cpuTemperature,
        ref float? cpuPackagePower)
    {
        // Final fallback: accept ANY sensor without pattern matching
        foreach (var hardware in hardwareRoots)
        {
            if (IsGpuHardware(hardware.HardwareType))
            {
                continue;
            }

            ReadCpuFinalFallbackFromHardware(hardware, ref cpuTemperature, ref cpuPackagePower);

            if (cpuTemperature is not null && cpuPackagePower is not null)
            {
                break;
            }
        }
    }

    private static void ReadCpuFinalFallbackFromHardware(
        IHardware hardware,
        ref float? cpuTemperature,
        ref float? cpuPackagePower)
    {
        // Accept first temperature and first power sensor found
        foreach (var sensor in hardware.Sensors)
        {
            if (sensor.Value is null)
            {
                continue;
            }

            if (cpuTemperature is null && sensor.SensorType == SensorType.Temperature)
            {
                cpuTemperature = sensor.Value.Value;
            }

            if (cpuPackagePower is null && sensor.SensorType == SensorType.Power)
            {
                cpuPackagePower = sensor.Value.Value;
            }

            if (cpuTemperature is not null && cpuPackagePower is not null)
            {
                return;
            }
        }

        foreach (var subHardware in hardware.SubHardware)
        {
            ReadCpuFinalFallbackFromHardware(subHardware, ref cpuTemperature, ref cpuPackagePower);

            if (cpuTemperature is not null && cpuPackagePower is not null)
            {
                return;
            }
        }
    }

    private static IEnumerable<ISensor> EnumerateSensors(IHardware hardware)
    {
        foreach (var sensor in hardware.Sensors)
        {
            yield return sensor;
        }

        foreach (var subHardware in hardware.SubHardware)
        {
            foreach (var sensor in EnumerateSensors(subHardware))
            {
                yield return sensor;
            }
        }
    }

    private static bool IsGpuHardware(HardwareType hardwareType)
        => hardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel;

    private static bool IsDiscreteGpuType(HardwareType hardwareType)
        => hardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd;

    private static string GetGpuTypeLabel(HardwareType hardwareType)
        => hardwareType switch
        {
            HardwareType.GpuNvidia => "NVIDIA",
            HardwareType.GpuAmd => "AMD",
            HardwareType.GpuIntel => "Intel",
            _ => hardwareType.ToString()
        };

    private static string GetHardwareIdentifier(IHardware hardware)
    {
        var identifier = hardware.Identifier.ToString();
        if (!string.IsNullOrWhiteSpace(identifier))
        {
            return identifier;
        }

        return $"{hardware.HardwareType}:{hardware.Name}";
    }

    private static bool HasGpuActivity(IHardware hardware)
    {
        foreach (var sensor in EnumerateSensors(hardware))
        {
            if (sensor.Value is null)
            {
                continue;
            }

            var value = sensor.Value.Value;
            switch (sensor.SensorType)
            {
                case SensorType.Load when value > 0f:
                case SensorType.Power when value > 0f:
                    return true;
                case SensorType.Temperature when value > 1f:
                    return true;
            }
        }

        return false;
    }

    private static int GetCpuLoadScore(string sensorName)
    {
        if (sensorName.Contains("Total", StringComparison.OrdinalIgnoreCase))
        {
            return 100;
        }

        if (sensorName.Contains("Package", StringComparison.OrdinalIgnoreCase))
        {
            return 90;
        }

        if (sensorName.Contains("CPU", StringComparison.OrdinalIgnoreCase))
        {
            return 80;
        }

        if (sensorName.Contains("Core", StringComparison.OrdinalIgnoreCase))
        {
            return 70;
        }

        return 10;
    }

    private static int GetCpuTemperatureScore(string sensorName)
    {
        if (sensorName.Contains("Package", StringComparison.OrdinalIgnoreCase))
        {
            return 100;
        }

        if (sensorName.Contains("Tdie", StringComparison.OrdinalIgnoreCase) ||
            sensorName.Contains("Tctl", StringComparison.OrdinalIgnoreCase))
        {
            return 95;
        }

        if (sensorName.Contains("CPU", StringComparison.OrdinalIgnoreCase))
        {
            return 85;
        }

        if (sensorName.Contains("Core", StringComparison.OrdinalIgnoreCase) &&
            !sensorName.Contains("Clock", StringComparison.OrdinalIgnoreCase))
        {
            return 75;
        }

        if (sensorName.Contains("CCD", StringComparison.OrdinalIgnoreCase))
        {
            return 65;
        }

        if (sensorName.Contains("Socket", StringComparison.OrdinalIgnoreCase))
        {
            return 60;
        }

        // Fallback: accept any temperature sensor as last resort
        return 50;
    }

    private static int GetCpuPowerScore(string sensorName)
    {
        if (sensorName.Contains("Package", StringComparison.OrdinalIgnoreCase))
        {
            return 100;
        }

        if (sensorName.Contains("CPU", StringComparison.OrdinalIgnoreCase) &&
            sensorName.Contains("Power", StringComparison.OrdinalIgnoreCase))
        {
            return 95;
        }

        if (sensorName.Contains("CPU", StringComparison.OrdinalIgnoreCase))
        {
            return 90;
        }

        if (sensorName.Contains("PPT", StringComparison.OrdinalIgnoreCase))
        {
            return 80;
        }

        if (sensorName.Contains("Total", StringComparison.OrdinalIgnoreCase))
        {
            return 70;
        }

        if (sensorName.Contains("Core", StringComparison.OrdinalIgnoreCase) &&
            sensorName.Contains("Power", StringComparison.OrdinalIgnoreCase))
        {
            return 65;
        }

        // Fallback: accept any power sensor as last resort
        return 50;
    }

    private static int GetGpuLoadScore(string sensorName)
    {
        if (sensorName.Contains("Core", StringComparison.OrdinalIgnoreCase))
        {
            return 100;
        }

        if (sensorName.Contains("GPU", StringComparison.OrdinalIgnoreCase))
        {
            return 90;
        }

        if (sensorName.Contains("D3D", StringComparison.OrdinalIgnoreCase))
        {
            return 80;
        }

        if (sensorName.Contains("3D", StringComparison.OrdinalIgnoreCase))
        {
            return 75;
        }

        return 5;
    }

    private static int GetGpuTemperatureScore(string sensorName)
    {
        if (sensorName.Contains("Core", StringComparison.OrdinalIgnoreCase))
        {
            return 100;
        }

        if (sensorName.Contains("Edge", StringComparison.OrdinalIgnoreCase))
        {
            return 95;
        }

        if (sensorName.Contains("Package", StringComparison.OrdinalIgnoreCase))
        {
            return 90;
        }

        if (sensorName.Contains("GPU", StringComparison.OrdinalIgnoreCase))
        {
            return 80;
        }

        if (sensorName.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase))
        {
            return 60;
        }

        // Fallback: accept any temperature sensor as last resort
        return 50;
    }

    private static int GetGpuPowerScore(string sensorName)
    {
        if (sensorName.Contains("Total", StringComparison.OrdinalIgnoreCase))
        {
            return 100;
        }

        if (sensorName.Contains("Board", StringComparison.OrdinalIgnoreCase))
        {
            return 95;
        }

        if (sensorName.Contains("Package", StringComparison.OrdinalIgnoreCase))
        {
            return 90;
        }

        if (sensorName.Contains("Core", StringComparison.OrdinalIgnoreCase))
        {
            return 80;
        }

        if (sensorName.Contains("GPU", StringComparison.OrdinalIgnoreCase))
        {
            return 70;
        }

        // Fallback: accept any power sensor as last resort
        return 50;
    }

    private static int GetCpuFallbackTemperatureScore(string hardwareName, string sensorName)
    {
        if (sensorName.Contains("CPU", StringComparison.OrdinalIgnoreCase) &&
            sensorName.Contains("Package", StringComparison.OrdinalIgnoreCase))
        {
            return 110;
        }

        if (sensorName.Contains("Tdie", StringComparison.OrdinalIgnoreCase) ||
            sensorName.Contains("Tctl", StringComparison.OrdinalIgnoreCase))
        {
            return 105;
        }

        if (sensorName.Contains("CPU", StringComparison.OrdinalIgnoreCase))
        {
            return 95;
        }

        if (hardwareName.Contains("CPU", StringComparison.OrdinalIgnoreCase) &&
            sensorName.Contains("Temp", StringComparison.OrdinalIgnoreCase))
        {
            return 80;
        }

        // Ryzen: accept Core temperature if nothing else found
        if (sensorName.Contains("Core", StringComparison.OrdinalIgnoreCase) &&
            !sensorName.Contains("Clock", StringComparison.OrdinalIgnoreCase))
        {
            return 70;
        }

        // Fallback: accept any temperature sensor from non-GPU hardware
        return 50;
    }

    private static int GetCpuFallbackPowerScore(string hardwareName, string sensorName)
    {
        if (sensorName.Contains("CPU", StringComparison.OrdinalIgnoreCase) &&
            sensorName.Contains("Package", StringComparison.OrdinalIgnoreCase))
        {
            return 110;
        }

        if (sensorName.Contains("CPU", StringComparison.OrdinalIgnoreCase) &&
            sensorName.Contains("Power", StringComparison.OrdinalIgnoreCase))
        {
            return 100;
        }

        if (sensorName.Contains("PPT", StringComparison.OrdinalIgnoreCase))
        {
            return 90;
        }

        if (sensorName.Contains("CPU", StringComparison.OrdinalIgnoreCase))
        {
            return 85;
        }

        if (hardwareName.Contains("CPU", StringComparison.OrdinalIgnoreCase) &&
            sensorName.Contains("Power", StringComparison.OrdinalIgnoreCase))
        {
            return 75;
        }

        // Ryzen: accept Core or Core Power 
        if (sensorName.Contains("Core", StringComparison.OrdinalIgnoreCase) &&
            sensorName.Contains("Power", StringComparison.OrdinalIgnoreCase))
        {
            return 65;
        }

        // Fallback: accept any power sensor from non-GPU hardware
        return 50;
    }

    private static void TryReadCpuFromWmi(ref float? cpuTemperature, ref float? cpuPackagePower)
    {
        // Try to read CPU temperature from WMI
        if (cpuTemperature is null)
        {
            try
            {
                var searcher = new ManagementObjectSearcher("SELECT * FROM MSAcpi_ThermalZoneTemperature");
                var collection = searcher.Get();
                foreach (var obj in collection)
                {
                    if (obj["CurrentTemperature"] is not null)
                    {
                        var tempKelvin = (uint)(obj["CurrentTemperature"] ?? 0);
                        if (tempKelvin > 0)
                        {
                            var tempCelsius = (float)(tempKelvin / 10.0 - 273.15);
                            if (tempCelsius > 0 && tempCelsius < 200)
                            {
                                cpuTemperature = tempCelsius;
                                break;
                            }
                        }
                    }
                }
                searcher.Dispose();
            }
            catch
            {
                // WMI not available or access denied
            }
        }

        // Try to read CPU power from PerformanceCounter (Power meter if available)
        if (cpuPackagePower is null)
        {
            try
            {
                var pc = new PerformanceCounter("Processor", "% Processor Time", "_Total", true);
                pc.NextValue(); // First call initializes the counter
                var cpuLoad = pc.NextValue();
                
                // Rough estimate: assume max TDP ~105W for Ryzen 5600H at 100% load
                // This is very approximate and depends on actual hardware
                var estimatedPower = (cpuLoad / 100f) * 105f;
                if (estimatedPower > 0)
                {
                    cpuPackagePower = estimatedPower;
                }
                pc.Dispose();
            }
            catch
            {
                // PerformanceCounter not available
            }
        }
    }

    public void Dispose()
    {
        _computer.Close();
    }
}
