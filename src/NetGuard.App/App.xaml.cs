using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace NetGuard.App;

/// <summary>
/// Клас точки входу WPF-застосунку NetGuard.
/// </summary>
public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("CYBERPRACTICE_SOFTWARE_RENDER"), "1", StringComparison.Ordinal))
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        }

        int packIdx = Array.IndexOf(e.Args, "--export-pack");
        if (packIdx >= 0 && packIdx + 1 < e.Args.Length)
        {
            string docsDir = Path.GetFullPath(e.Args[packIdx + 1]);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
            try
            {
                await window.RunExportPackAsync(docsDir);
                window.Close();
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                Shutdown(1);
            }
            return;
        }

        base.OnStartup(e);
    }
}
