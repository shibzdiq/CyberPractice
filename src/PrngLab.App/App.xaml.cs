using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace PrngLab.App;

/// <summary>
/// Клас точки входу WPF-застосунку PrngLab із підтримкою перемикання світлої та темної графітової тем.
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
            var window = new MainWindow(autoRunOnLoad: false);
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

    /// <summary>
    /// Застосовує світлу або темну графітову палітру до ресурсів застосунку без перезапуску вікна.
    /// </summary>
    public static void ApplyTheme(bool isDark)
    {
        if (Current is null)
            return;

        string sourceUri = isDark
            ? "Themes/DarkGraphiteTheme.xaml"
            : "Themes/LightTheme.xaml";

        var merged = Current.Resources.MergedDictionaries;
        var themeDict = new ResourceDictionary { Source = new Uri(sourceUri, UriKind.Relative) };

        merged.Clear();
        merged.Add(themeDict);
    }
}
