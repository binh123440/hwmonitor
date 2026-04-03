using System.Net.Http;

namespace LiteTelemetryMonitor.Services;

public sealed class PresentMonBootstrapService
{
    // Pin to a known release URL for stable behavior across app updates.
    private const string DownloadUrl =
        "https://github.com/GameTechDev/PresentMon/releases/download/v2.3.1/PresentMon-2.3.1-x64.exe";

    private static readonly HttpClient HttpClient = new();

    private readonly string _defaultInstallPath =
        Path.Combine(AppContext.BaseDirectory, "tools", "PresentMon.exe");

    public string DetectBestPath(string? preferredPath)
    {
        if (TryFindInstalledPath(preferredPath, out var path))
        {
            return path;
        }

        return _defaultInstallPath;
    }

    public async Task<(bool Success, string Path, string Message)> EnsurePresentMonAsync(
        string? preferredPath,
        CancellationToken cancellationToken = default)
    {
        if (TryFindInstalledPath(preferredPath, out var foundPath))
        {
            return (true, foundPath, "PresentMon is ready.");
        }

        var targetPath = _defaultInstallPath;

        try
        {
            var targetDirectory = Path.GetDirectoryName(targetPath);
            if (string.IsNullOrWhiteSpace(targetDirectory))
            {
                return (false, targetPath, "Invalid PresentMon target directory.");
            }

            Directory.CreateDirectory(targetDirectory);

            var tempPath = targetPath + ".download";

            using var response = await HttpClient.GetAsync(
                DownloadUrl,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return (false, targetPath, $"Download failed: {(int)response.StatusCode} {response.ReasonPhrase}");
            }

            await using (var networkStream = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var fileStream = new FileStream(
                             tempPath,
                             FileMode.Create,
                             FileAccess.Write,
                             FileShare.None,
                             81920,
                             useAsync: true))
            {
                await networkStream.CopyToAsync(fileStream, cancellationToken);
            }

            if (!File.Exists(tempPath) || new FileInfo(tempPath).Length == 0)
            {
                return (false, targetPath, "Downloaded PresentMon file is empty.");
            }

            if (File.Exists(targetPath))
            {
                File.Delete(targetPath);
            }

            File.Move(tempPath, targetPath);
            return (true, targetPath, "PresentMon downloaded successfully.");
        }
        catch (OperationCanceledException)
        {
            return (false, targetPath, "PresentMon download canceled.");
        }
        catch (Exception ex)
        {
            return (false, targetPath, $"Unable to prepare PresentMon: {ex.Message}");
        }
    }

    private bool TryFindInstalledPath(string? preferredPath, out string path)
    {
        path = string.Empty;

        if (TrySetPathIfExists(preferredPath, ref path))
        {
            return true;
        }

        if (TrySetPathIfExists(_defaultInstallPath, ref path))
        {
            return true;
        }

        var localDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LiteTelemetryMonitor",
            "tools",
            "PresentMon.exe");

        if (TrySetPathIfExists(localDataPath, ref path))
        {
            return true;
        }

        foreach (var pathEntry in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var candidate = Path.Combine(pathEntry, "PresentMon.exe");
            if (TrySetPathIfExists(candidate, ref path))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TrySetPathIfExists(string? candidate, ref string path)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        if (!File.Exists(candidate))
        {
            return false;
        }

        path = candidate;
        return true;
    }
}
