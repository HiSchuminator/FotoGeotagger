using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace FotoGeotagger;

// Manuelle Update-Prüfung gegen die GitHub-Releases des Projekts. Es wird nichts automatisch geladen oder installiert.
public record UpdateInfo(Version Version, string Tag, string Notes, string DownloadUrl, long Size);

public static class UpdateChecker
{
    private const string Api = "https://api.github.com/repos/HiSchuminator/FotoGeotagger/releases/latest";
    private const string AssetName = "FotoGeotagger-Setup.exe";

    public static Version Current
    {
        get
        {
            var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0);
            return new Version(v.Major, v.Minor);
        }
    }

    private static HttpClient NewClient(TimeSpan timeout)
    {
        var c = new HttpClient { Timeout = timeout };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Foto-Geotagger-Updatepruefung");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    // Liefert null, wenn keine neuere Version existiert. Wirft bei Netzwerk-/Formatfehlern.
    public static async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
    {
        using var http = NewClient(TimeSpan.FromSeconds(20));
        using var resp = await http.GetAsync(Api, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new InvalidOperationException("Es wurde keine veröffentlichte Version gefunden (oder das Projekt ist nicht öffentlich erreichbar).");
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var ver))
            throw new InvalidDataException("Versionsnummer nicht lesbar: " + tag);
        ver = new Version(ver.Major, Math.Max(ver.Minor, 0));
        string notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
        string? url = null; long size = 0;
        foreach (var a in root.GetProperty("assets").EnumerateArray())
            if (string.Equals(a.GetProperty("name").GetString(), AssetName, StringComparison.OrdinalIgnoreCase))
            {
                url = a.GetProperty("browser_download_url").GetString();
                size = a.GetProperty("size").GetInt64();
            }
        if (ver <= Current) return null;
        if (url == null) throw new InvalidDataException($"Die neue Version {tag} enthält keine Installationsdatei.");
        return new UpdateInfo(ver, tag, notes, url, size);
    }

    // Lädt den Installer in den Temp-Ordner.
    public static async Task<string> DownloadAsync(UpdateInfo info, IProgress<double> progress, CancellationToken ct = default)
    {
        string dir = Path.Combine(Path.GetTempPath(), "FotoGeotagger_Update");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, $"FotoGeotagger-Setup-{info.Tag}.exe");
        using var http = NewClient(TimeSpan.FromMinutes(15));
        using var resp = await http.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        long total = resp.Content.Headers.ContentLength ?? info.Size;
        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var dst = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var buf = new byte[81920];
            long done = 0; int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (total > 0) progress.Report((double)done / total);
            }
        }
        if (info.Size > 0 && new FileInfo(file).Length != info.Size)
        {
            File.Delete(file);
            throw new IOException("Der Download ist unvollständig. Bitte erneut versuchen.");
        }
        return file;
    }

    // Startet den Installer; er schließt das laufende Programm und startet es danach neu.
    public static void LaunchInstaller(string file)
    {
        Process.Start(new ProcessStartInfo(file, "/SILENT /NORESTART /CLOSEAPPLICATIONS /RELAUNCH=1") { UseShellExecute = true });
    }
}
