using LiteTelemetryMonitor.Services;

namespace LiteTelemetryMonitor;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        // Ensure PresentMon is available before starting the app
        BootstrapPresentMonSync();

        Application.Run(new MainForm());
    }

    private static void BootstrapPresentMonSync()
    {
        try
        {
            var bootstrap = new PresentMonBootstrapService();
            var result = bootstrap.EnsurePresentMonAsync(null).GetAwaiter().GetResult();
            if (!result.Success)
            {
                // PresentMon download failed, but app can still run (hardware monitoring works without FPS)
                System.Diagnostics.Debug.WriteLine($"PresentMon bootstrap warning: {result.Message}");
            }
        }
        catch (Exception ex)
        {
            // Don't crash the app if bootstrap fails, just log it
            System.Diagnostics.Debug.WriteLine($"PresentMon bootstrap error: {ex.Message}");
        }
    }
}
