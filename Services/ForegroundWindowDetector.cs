using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace LiteTelemetryMonitor.Services;

public sealed class ForegroundWindowDetector
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    /// <summary>
    /// Get the process name of the currently focused/foreground window.
    /// Returns the process name with .exe extension (e.g., "game.exe")
    /// Returns null if unable to detect.
    /// </summary>
    public static string? GetForegroundProcessName()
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

            var process = Process.GetProcessById((int)processId);
            var processName = process.ProcessName;
            process.Dispose();

            // Return with .exe extension if not already present
            if (!processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                processName += ".exe";
            }

            return processName;
        }
        catch
        {
            // Insufficient permissions or process no longer exists
            return null;
        }
    }
}
