using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace LiteTelemetryMonitor.Services;

public sealed class ForegroundWindowDetector
{
    public sealed record ForegroundProcessInfo(int ProcessId, string ProcessName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    /// <summary>
    /// Get process info of the currently focused/foreground window.
    /// Returns null if unable to detect.
    /// </summary>
    public static ForegroundProcessInfo? GetForegroundProcessInfo()
    {
        try
        {
            var foregroundWindowHandle = GetForegroundWindow();
            if (foregroundWindowHandle == IntPtr.Zero)
            {
                return null;
            }

            GetWindowThreadProcessId(foregroundWindowHandle, out var processId);
            if (processId == 0)
            {
                return null;
            }

            using var process = Process.GetProcessById((int)processId);
            var processName = process.ProcessName;

            // Return with .exe extension if not already present
            if (!processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                processName += ".exe";
            }

            return new ForegroundProcessInfo((int)processId, processName);
        }
        catch
        {
            // Insufficient permissions or process no longer exists
            return null;
        }
    }

    /// <summary>
    /// Backward-compatible helper for callers that only need process name.
    /// </summary>
    public static string? GetForegroundProcessName()
    {
        return GetForegroundProcessInfo()?.ProcessName;
    }
}
