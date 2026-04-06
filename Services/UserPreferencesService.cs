using System.Text.Json;

namespace LiteTelemetryMonitor.Services;

public sealed class OverlayNamePreferences
{
    public string? CpuOverlayName { get; set; }

    public string? GpuOverlayName { get; set; }
}

public sealed class UserPreferencesService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _preferencesPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LiteTelemetryMonitor",
        "preferences.json");

    public OverlayNamePreferences LoadOverlayNamePreferences()
    {
        try
        {
            if (!File.Exists(_preferencesPath))
            {
                return new OverlayNamePreferences();
            }

            var json = File.ReadAllText(_preferencesPath);
            var preferences = JsonSerializer.Deserialize<OverlayNamePreferences>(json);
            if (preferences is null)
            {
                return new OverlayNamePreferences();
            }

            preferences.CpuOverlayName = NormalizeName(preferences.CpuOverlayName);
            preferences.GpuOverlayName = NormalizeName(preferences.GpuOverlayName);
            return preferences;
        }
        catch
        {
            return new OverlayNamePreferences();
        }
    }

    public void SaveOverlayNamePreferences(OverlayNamePreferences preferences)
    {
        try
        {
            preferences.CpuOverlayName = NormalizeName(preferences.CpuOverlayName);
            preferences.GpuOverlayName = NormalizeName(preferences.GpuOverlayName);

            var directory = Path.GetDirectoryName(_preferencesPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(preferences, JsonOptions);
            File.WriteAllText(_preferencesPath, json);
        }
        catch
        {
            // Ignore persistence failures to keep UI interaction smooth.
        }
    }

    private static string? NormalizeName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }
}
