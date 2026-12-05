using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace FotoGeotagger;

public partial class App : Application
{
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FotoGeotagger", "crash.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherException;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log(a.ExceptionObject as Exception, "AppDomain");
        TaskScheduler.UnobservedTaskException += (_, a) => { Log(a.Exception, "Task"); a.SetObserved(); };
        base.OnStartup(e);
    }

    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log(e.Exception, "UI");
        MessageBox.Show(
            "Es ist ein Fehler aufgetreten:\n\n" + e.Exception.Message +
            "\n\nDetails stehen in:\n" + LogPath,
            "Foto-Geotagger", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }

    private static void Log(Exception? ex, string source)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}\n{ex}\n\n");
        }
        catch
        {
            // Protokollieren darf nie selbst abstürzen.
        }
    }
}
