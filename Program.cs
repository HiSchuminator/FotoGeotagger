using System.IO;
using System.Text;
using System.Windows;
using Microsoft.Win32;

namespace FotoGeotagger;

// Eigener Einstiegspunkt: Mit "--pick-folder" / "--pick-file" läuft nur ein Auswahldialog (Hilfsprozess), sonst die App.
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length >= 5 && (args[0] == "--pick-folder" || args[0] == "--pick-file"))
            return Picker.Run(args);

        new SplashScreen("splash.png").Show(true);
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}

// Auswahldialoge laufen in einem eigenen Prozess: Stürzt eine Erweiterung des Windows-Kontextmenüs ab
// (z. B. bei Netzlaufwerken), betrifft das nur den Dialog und nicht die App mit ihren Einstellungen.
public static class Picker
{
    // args: Modus, Titel, Startordner, Ausgabedatei, Filter
    // Rückgabe: 0 = gewählt (Pfad steht in der Ausgabedatei), 1 = abgebrochen
    public static int Run(string[] args)
    {
        string title = args[1], start = args[2], outFile = args[3], filter = args[4];
        string? result = null;
        if (args[0] == "--pick-folder")
        {
            var dlg = new OpenFolderDialog { Title = title };
            if (start.Length > 0 && Directory.Exists(start)) dlg.InitialDirectory = start;
            if (dlg.ShowDialog() == true) result = dlg.FolderName;
        }
        else
        {
            var dlg = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
            if (start.Length > 0 && Directory.Exists(start)) dlg.InitialDirectory = start;
            if (dlg.ShowDialog() == true) result = dlg.FileName;
        }
        if (result == null) return 1;
        File.WriteAllText(outFile, result, new UTF8Encoding(false));
        return 0;
    }

    public enum Outcome { Chosen, Cancelled, Failed }

    // Startet den Hilfsprozess und wartet, ohne die Oberfläche einzufrieren.
    public static async Task<(Outcome outcome, string path)> PickAsync(Window owner, bool folder, string title, string start, string filter = "")
    {
        string tmp = Path.Combine(Path.GetTempPath(), "fotogeotagger_pick_" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            psi.ArgumentList.Add(folder ? "--pick-folder" : "--pick-file");
            psi.ArgumentList.Add(title);
            psi.ArgumentList.Add(start ?? "");
            psi.ArgumentList.Add(tmp);
            psi.ArgumentList.Add(filter);
            using var pr = System.Diagnostics.Process.Start(psi);
            if (pr == null) return (Outcome.Failed, "");
            owner.IsEnabled = false;
            await pr.WaitForExitAsync();
            owner.IsEnabled = true;
            owner.Activate();
            if (pr.ExitCode == 1) return (Outcome.Cancelled, "");
            if (pr.ExitCode == 0 && File.Exists(tmp)) return (Outcome.Chosen, File.ReadAllText(tmp).Trim());
            return (Outcome.Failed, "");
        }
        catch { return (Outcome.Failed, ""); }
        finally
        {
            owner.IsEnabled = true;
            try { File.Delete(tmp); } catch { /* Aufräumen ist Komfort */ }
        }
    }
}
