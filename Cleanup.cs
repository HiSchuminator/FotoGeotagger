using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FotoGeotagger;

// ---------------------------------------------------------------------------------------------
// Aufräumen: Duplikate und wenig wertvolle Bilder finden. Alles läuft lokal; die KI (Ollama) ist optional.
// ---------------------------------------------------------------------------------------------

public record CleanHit(PhotoItem Photo, string Tag, double Score, string Reason, int Group, int Rank, bool Suggest);

public static class Eta
{
    // „7/40 (18 %) · noch ca. 2 Min 10 s“ – die Schätzung beruht auf dem bisherigen Tempo.
    public static string Format(int done, int total, System.Diagnostics.Stopwatch sw)
    {
        string head = $"{done}/{total} ({(total > 0 ? done * 100 / total : 0)} %)";
        if (done < 2 || sw.Elapsed.TotalSeconds < 3) return head + " · Restzeit wird geschätzt …";
        double perItem = sw.Elapsed.TotalSeconds / done;
        var left = TimeSpan.FromSeconds(Math.Max(0, perItem * (total - done)));
        string t = left.TotalMinutes >= 1 ? $"{(int)left.TotalMinutes} Min {left.Seconds:00} s" : $"{Math.Max(1, (int)Math.Round(left.TotalSeconds))} s";
        return $"{head} · noch ca. {t}";
    }
}

public static class CleanupEngine
{
    // ---- Exakte Duplikate (Prüfsumme) ----
    public static List<List<PhotoItem>> FindExact(IList<PhotoItem> photos, IProgress<string>? progress, CancellationToken ct)
    {
        var bySize = photos.Select(p => (p, len: SafeLen(p.Path))).Where(x => x.len > 0).GroupBy(x => x.len).Where(g => g.Count() > 1).ToList();
        var result = new List<List<PhotoItem>>();
        int done = 0, total = bySize.Sum(g => g.Count());
        foreach (var sg in bySize)
        {
            var byHash = new Dictionary<string, List<PhotoItem>>();
            foreach (var (p, _) in sg)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var fi = new FileInfo(p.Path);
                    long ticks = fi.LastWriteTimeUtc.Ticks;
                    string? h = PhotoCache.GetHash(p.Path, fi.Length, ticks);
                    if (h == null)
                    {
                        using var fs = new FileStream(p.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
                        h = Convert.ToHexString(SHA256.HashData(fs));
                        PhotoCache.PutHash(p.Path, fi.Length, ticks, h);
                    }
                    if (!byHash.TryGetValue(h, out var l)) byHash[h] = l = new();
                    l.Add(p);
                }
                catch { /* nicht lesbar: ignorieren */ }
                progress?.Report($"Prüfsummen … {++done}/{total}");
            }
            result.AddRange(byHash.Values.Where(l => l.Count > 1));
        }
        PhotoCache.SaveHashes();
        return result;
    }

    private static long SafeLen(string p) { try { return new FileInfo(p).Length; } catch { return 0; } }

    // ---- Ähnliche Bilder (Wahrnehmungs-Hash dHash 8x8, aus dem vorhandenen Vorschaubild) ----
    public static ulong? DHash(BitmapSource? src)
    {
        if (src == null || src.PixelWidth < 4 || src.PixelHeight < 4) return null;
        try
        {
            var scaled = new TransformedBitmap(src, new ScaleTransform(9.0 / src.PixelWidth, 8.0 / src.PixelHeight));
            var gray = new FormatConvertedBitmap(scaled, PixelFormats.Gray8, null, 0);
            var px = new byte[9 * 8];
            gray.CopyPixels(px, 9, 0);
            ulong h = 0;
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                    h = (h << 1) | (px[y * 9 + x] > px[y * 9 + x + 1] ? 1UL : 0UL);
            return h;
        }
        catch { return null; }
    }

    public static int Hamming(ulong a, ulong b) => System.Numerics.BitOperations.PopCount(a ^ b);

    // Gruppen ähnlicher Bilder. verifyPair (optional) darf Grenzfälle (knapp über der Schwelle) per KI bestätigen.
    public static async Task<List<List<PhotoItem>>> FindSimilarAsync(IList<PhotoItem> photos, int similarPct,
        Func<PhotoItem, PhotoItem, Task<bool>>? verifyPair, IProgress<string>? progress, CancellationToken ct)
    {
        int maxDist = (int)Math.Round((100 - similarPct) / 100.0 * 64);
        var items = new List<(PhotoItem p, ulong h)>();
        foreach (var p in photos)
        {
            if (ImageFormats.GroupOf(p.Path) == "Video") continue;
            if (DHash(p.Thumb) is ulong h) items.Add((p, h));
        }
        int n = items.Count;
        var parent = Enumerable.Range(0, n).ToArray();
        int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
        void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[a] = b; }

        var border = new List<(int a, int b)>();
        for (int i = 0; i < n; i++)
        {
            if (i % 200 == 0) { ct.ThrowIfCancellationRequested(); progress?.Report($"Vergleiche Bilder … {i}/{n}"); await Task.Yield(); }
            for (int j = i + 1; j < n; j++)
            {
                int d = Hamming(items[i].h, items[j].h);
                if (d <= maxDist) Union(i, j);
                else if (verifyPair != null && d <= maxDist + 6 && border.Count < 60) border.Add((i, j));
            }
        }
        if (verifyPair != null)
        {
            int k = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (var (a, b) in border)
            {
                ct.ThrowIfCancellationRequested();
                if (Find(a) == Find(b)) continue;
                progress?.Report("KI prüft Grenzfälle … " + Eta.Format(k++, border.Count, sw));
                try { if (await verifyPair(items[a].p, items[b].p)) Union(a, b); } catch { /* KI nicht erreichbar: Grenzfall bleibt getrennt */ }
            }
        }
        return Enumerable.Range(0, n).GroupBy(Find).Where(g => g.Count() > 1)
            .Select(g => g.Select(i => items[i].p).ToList()).ToList();
    }

    // Besseres Exemplar zuerst: Auflösung, GPS, Aufnahmedatum, Dateigröße, zuletzt kein „Kopie“-Name.
    public static List<PhotoItem> RankGroup(IEnumerable<PhotoItem> group) =>
        group.OrderByDescending(p => { var (w, h) = Dimensions(p.Path); return (long)w * h; })
             .ThenByDescending(p => p.HasGps || p.HasAssigned)
             .ThenByDescending(p => p.HasExifDate)
             .ThenByDescending(p => SafeLen(p.Path))
             .ThenBy(p => CopyName.IsMatch(p.Name) ? 1 : 0)
             .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();

    // ---- Bewertung ähnlicher Bilder: die beste Fassung bleibt, nur eindeutig schlechtere werden vorgeschlagen ----

    public record Quality(long Pixels, int W, int H, double Sharp, long Bytes, bool Gps, bool ExifDate);
    public record Grade(PhotoItem Photo, string Kind, string Reason, bool Suggest);   // Kind: Best | Worse | Equal | GpsNote

    private static readonly Regex CopyName = new(@"(kopie|copy|\(\d+\)|_\d$| - copy)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Schärfe: Varianz des Laplace-Filters bei fester Breite, damit Bilder verschiedener Größe vergleichbar sind.
    public static double Sharpness(BitmapSource? src)
    {
        if (src == null || src.PixelWidth < 8 || src.PixelHeight < 8) return 0;
        try
        {
            double f = 320.0 / src.PixelWidth;
            BitmapSource s = Math.Abs(f - 1) > 0.02 ? new TransformedBitmap(src, new ScaleTransform(f, f)) : src;
            var gray = new FormatConvertedBitmap(s, PixelFormats.Gray8, null, 0);
            int w = gray.PixelWidth, h = gray.PixelHeight;
            var px = new byte[w * h];
            gray.CopyPixels(px, w, 0);
            double sum = 0, sum2 = 0; long n = 0;
            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int i = y * w + x;
                    double l = 4 * px[i] - px[i - 1] - px[i + 1] - px[i - w] - px[i + w];
                    sum += l; sum2 += l * l; n++;
                }
            if (n == 0) return 0;
            double mean = sum / n;
            return sum2 / n - mean * mean;
        }
        catch { return 0; }
    }

    private static Quality Measure(PhotoItem p, Func<string, int, BitmapSource?> load)
    {
        var (w, h) = Dimensions(p.Path);
        return new Quality((long)w * h, w, h, Sharpness(load(p.Path, 640)), SafeLen(p.Path), p.HasGps || p.HasAssigned, p.HasExifDate);
    }

    public static List<Grade> GradeSimilar(IList<PhotoItem> group, Func<string, int, BitmapSource?> load)
    {
        var q = group.ToDictionary(p => p, p => Measure(p, load));
        // 1. höchste Auflösung (bis 2 % Abstand gleichwertig), 2. Schärfe (15 %), 3. Dateigröße (10 %), 4. GPS, 5. Datum, 6. kein Kopie-Name
        IEnumerable<PhotoItem> cand = group;
        long maxPx = cand.Max(p => q[p].Pixels);
        cand = cand.Where(p => q[p].Pixels >= maxPx * 0.98).ToList();
        double maxSh = cand.Max(p => q[p].Sharp);
        cand = cand.Where(p => q[p].Sharp >= maxSh * 0.85).ToList();
        long maxB = cand.Max(p => q[p].Bytes);
        cand = cand.Where(p => q[p].Bytes >= maxB * 0.9).ToList();
        if (cand.Any(p => q[p].Gps)) cand = cand.Where(p => q[p].Gps).ToList();
        if (cand.Any(p => q[p].ExifDate)) cand = cand.Where(p => q[p].ExifDate).ToList();
        var best = cand.OrderBy(p => CopyName.IsMatch(p.Name) ? 1 : 0).ThenByDescending(p => q[p].Pixels).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).First();
        var qb = q[best];

        var res = new List<Grade> { new(best, "Best", $"Beste Fassung: {qb.W}×{qb.H}, {Mb(qb.Bytes)}", false) };
        foreach (var p in group.Where(x => x != best).OrderByDescending(x => q[x].Pixels).ThenByDescending(x => q[x].Sharp))
        {
            var o = q[p];
            var why = new List<string>();
            if (o.Pixels < qb.Pixels * 0.98) why.Add($"geringere Auflösung ({o.W}×{o.H} statt {qb.W}×{qb.H})");
            if (o.Pixels >= qb.Pixels * 0.98 && qb.Sharp > 0 && o.Sharp < qb.Sharp * 0.85) why.Add("unschärfer");
            if (o.Pixels >= qb.Pixels * 0.98 && o.Bytes < qb.Bytes * 0.8) why.Add($"stärker komprimiert ({Mb(o.Bytes)} statt {Mb(qb.Bytes)})");
            if (why.Count == 0)
            {
                res.Add(new(p, "Equal", $"Gleichwertig zu {best.Name} – bitte selbst entscheiden, nichts wird vorgeschlagen.", false));
            }
            else if (o.Gps && !qb.Gps)
            {
                res.Add(new(p, "GpsNote", $"Schlechter ({string.Join(", ", why)}), hat aber GPS-Daten, die {best.Name} nicht hat. Nicht vorgeschlagen.", false));
            }
            else
            {
                res.Add(new(p, "Worse", $"Schlechtere Fassung von {best.Name}: {string.Join(", ", why)}", true));
            }
        }
        return res;
    }

    private static string Mb(long b) => b >= 1048576 ? $"{b / 1048576.0:0.#} MB" : $"{b / 1024.0:0} KB";

    public static (int w, int h) Dimensions(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var f = BitmapFrame.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            return (f.PixelWidth, f.PixelHeight);
        }
        catch { return (0, 0); }
    }

    // ---- Wenig wertvolle Bilder: Regeln ----
    private static readonly Regex ScreenshotName = new(@"^(screenshot|screen[ _-]?shot|bildschirmfoto|bildschirmaufnahme|capture|snip|scr_)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex WhatsAppName = new(@"(^IMG-\d{8}-WA\d+|whatsapp (image|bild)|^VID-\d{8}-WA)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex MessengerName = new(@"^(FB_IMG|received_|Snapchat|signal-|telegram|IMG_\d{8}_\d{6}_\d+\.)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly HashSet<(int, int)> ScreenSizes = new()
    {
        (1080,1920),(1080,2340),(1080,2400),(1080,2220),(1170,2532),(1179,2556),(1284,2778),(1290,2796),(1125,2436),(1242,2688),(828,1792),
        (750,1334),(640,1136),(1440,3040),(1440,3120),(1440,3200),(1220,2712),(1344,2992),(1920,1080),(2560,1440),(3840,2160),(1366,768),(1536,864),(2880,1800)
    };

    public record RuleResult(string Category, double Score, string Reason);

    public static RuleResult Evaluate(PhotoItem p)
    {
        string name = p.Name;
        double s = 0; string cat = "Wenig wertvoll"; var why = new List<string>();
        bool shot = false, chat = false;
        if (ScreenshotName.IsMatch(name)) { s += 0.65; cat = "Screenshot"; shot = true; why.Add("Dateiname Screenshot"); }
        else if (WhatsAppName.IsMatch(name)) { s += 0.4; cat = "Chat-Bild"; chat = true; why.Add("WhatsApp-Dateiname"); }
        else if (MessengerName.IsMatch(name)) { s += 0.3; cat = "Chat-Bild"; chat = true; why.Add("Messenger-Dateiname"); }

        var (w, h) = Dimensions(p.Path);
        if (w > 0 && (ScreenSizes.Contains((w, h)) || ScreenSizes.Contains((h, w))))
        {
            s += ImageFormats.GroupOf(p.Path) == "PNG" ? 0.35 : 0.25;
            why.Add("Bildschirmgröße " + w + "×" + h);
            if (!chat) { cat = "Screenshot"; shot = true; }
        }
        if (ImageFormats.GroupOf(p.Path) == "PNG") { s += 0.12; why.Add("PNG"); }
        if (!p.HasExifDate) { s += 0.12; why.Add("ohne Kamera-Daten"); }
        if (w > 0 && (long)w * h < 800 * 600) { s += 0.12; why.Add("sehr klein"); }

        var (colors, bright) = ThumbStats(p.Thumb);
        if (colors > 0 && colors <= 14) { s += 0.2; why.Add("wenige Farben"); }
        if (bright > 0.82) { s += 0.12; why.Add("heller Hintergrund"); if (!shot && !chat) cat = "Notiz/Dokument"; }
        // Kamerafotos mit echten GPS-Daten sind selten wertlos.
        if (p.HasGps) s -= 0.3;
        return new RuleResult(cat, Math.Clamp(s, 0, 0.98), string.Join(", ", why));
    }

    // Anzahl häufiger Farben (4 Bit je Kanal) und mittlere Helligkeit aus dem Vorschaubild.
    private static (int colors, double bright) ThumbStats(BitmapSource? src)
    {
        if (src == null) return (0, 0);
        try
        {
            double f = Math.Min(1.0, 64.0 / Math.Max(src.PixelWidth, 1));
            var small = f < 1 ? new TransformedBitmap(src, new ScaleTransform(f, f)) : (BitmapSource)src;
            var bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight;
            var px = new byte[w * h * 4];
            bgra.CopyPixels(px, w * 4, 0);
            var bins = new int[4096];
            double sum = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                int b = px[i], g = px[i + 1], r = px[i + 2];
                bins[((r >> 4) << 8) | ((g >> 4) << 4) | (b >> 4)]++;
                sum += (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
            }
            int total = w * h;
            return (bins.Count(c => c > total * 0.005), sum / total);
        }
        catch { return (0, 0); }
    }
}

// ---------------------------------------------------------------------------------------------
// Ollama (lokale KI): Erkennung, Modellwahl, Anfragen
// ---------------------------------------------------------------------------------------------

public record OllamaModel(string Name, long Size, bool Vision, string ParamSize);

public class OllamaClient : IVisionChat
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(4) };
    public string BaseUrl { get; }
    public OllamaClient(string baseUrl) => BaseUrl = (string.IsNullOrWhiteSpace(baseUrl) ? "http://localhost:11434" : baseUrl).TrimEnd('/');

    public async Task<string?> VersionAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            using var r = await Http.GetAsync(BaseUrl + "/api/version", cts.Token);
            if (!r.IsSuccessStatusCode) return null;
            using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
            return d.RootElement.TryGetProperty("version", out var v) ? v.GetString() : "?";
        }
        catch { return null; }
    }

    public async Task<List<OllamaModel>> ListModelsAsync()
    {
        var list = new List<OllamaModel>();
        using var r = await Http.GetAsync(BaseUrl + "/api/tags");
        r.EnsureSuccessStatusCode();
        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        foreach (var m in d.RootElement.GetProperty("models").EnumerateArray())
        {
            string name = m.GetProperty("name").GetString() ?? "";
            long size = m.TryGetProperty("size", out var s) ? s.GetInt64() : 0;
            string ps = m.TryGetProperty("details", out var det) && det.TryGetProperty("parameter_size", out var p) ? p.GetString() ?? "" : "";
            bool vision = false;
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, BaseUrl + "/api/show")
                { Content = new StringContent(JsonSerializer.Serialize(new { model = name }), Encoding.UTF8, "application/json") };
                using var sr = await Http.SendAsync(req);
                using var sd = JsonDocument.Parse(await sr.Content.ReadAsStringAsync());
                if (sd.RootElement.TryGetProperty("capabilities", out var caps))
                    vision = caps.EnumerateArray().Any(c => c.GetString() == "vision");
            }
            catch { /* Fähigkeiten unbekannt: als Text-Modell behandeln */ }
            list.Add(new OllamaModel(name, size, vision, ps));
        }
        return list;
    }

    public async Task<string?> ChatAsync(string model, string prompt, IEnumerable<byte[]> images, CancellationToken ct)
    {
        var body = new
        {
            model,
            stream = false,
            think = false,
            format = "json",
            keep_alive = "10m",
            options = new { temperature = 0 },
            messages = new[] { new { role = "user", content = prompt, images = images.Select(Convert.ToBase64String).ToArray() } }
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, BaseUrl + "/api/chat")
        { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
        using var resp = await Http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        using var d = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        return d.RootElement.GetProperty("message").GetProperty("content").GetString();
    }

    // Grobe Grafikspeicher-Größe (MB) über nvidia-smi, 0 wenn unbekannt.
    public static int DetectVramMb()
    {
        try
        {
            var psi = new ProcessStartInfo("nvidia-smi", "--query-gpu=memory.total --format=csv,noheader,nounits")
            { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using var pr = Process.Start(psi);
            if (pr == null) return 0;
            string o = pr.StandardOutput.ReadToEnd();
            pr.WaitForExit(3000);
            return o.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x.Trim(), out var v) ? v : 0).DefaultIfEmpty(0).Max();
        }
        catch { return 0; }
    }
}

// Auswahl des besten installierten Bildmodells und Vorschläge für bessere.
public static class AiAdvisor
{
    // Reihenfolge = Qualität für „Foto bewerten / Bilder vergleichen“ (gut zuerst)
    private static readonly string[] Families = { "qwen3-vl", "qwen2.5vl", "gemma3", "gemma4", "llama3.2-vision", "minicpm-v", "mistral-small3", "llava", "moondream" };

    private static double Score(OllamaModel m, int vramMb)
    {
        string n = m.Name.ToLowerInvariant();
        int fam = Array.FindIndex(Families, f => n.StartsWith(f));
        double famScore = fam < 0 ? 1 : (Families.Length - fam);
        double sizeMb = m.Size / 1048576.0;
        double fit = vramMb > 0 && sizeMb > vramMb * 0.92 ? -4 : 0;   // läuft sonst langsam auf der CPU
        double bigger = Math.Log(Math.Max(sizeMb, 200)) * 0.6;
        return famScore + bigger + fit;
    }

    public static OllamaModel? Best(IEnumerable<OllamaModel> models, int vramMb) =>
        models.Where(m => m.Vision).OrderByDescending(m => Score(m, vramMb)).FirstOrDefault();

    public record Suggestion(string Model, string Why, string Command);

    public static List<Suggestion> Suggest(IEnumerable<OllamaModel> installed, int vramMb)
    {
        var have = installed.Select(m => m.Name.ToLowerInvariant()).ToList();
        bool Has(string prefix) => have.Any(h => h.StartsWith(prefix));
        var s = new List<Suggestion>();
        if (vramMb >= 10000 && !Has("gemma3:12b")) s.Add(new("gemma3:12b", "Sehr gutes Bildverständnis, passt in ca. 10 GB Grafikspeicher", "ollama pull gemma3:12b"));
        if (vramMb >= 6000 && !Has("qwen2.5vl")) s.Add(new("qwen2.5vl:7b", "Starkes Bildmodell, passt in 8 GB Grafikspeicher", "ollama pull qwen2.5vl:7b"));
        if (vramMb >= 5000 && !Has("minicpm-v")) s.Add(new("minicpm-v:8b", "Gut bei Text im Bild (Notizen, Screenshots)", "ollama pull minicpm-v:8b"));
        if (vramMb is > 0 and < 6000 && !Has("gemma3:4b")) s.Add(new("gemma3:4b", "Kompakt, läuft auch mit wenig Grafikspeicher", "ollama pull gemma3:4b"));
        if (vramMb == 0 && !Has("gemma3:4b")) s.Add(new("gemma3:4b", "Kompakt, läuft auch auf der CPU", "ollama pull gemma3:4b"));
        return s.Take(2).ToList();
    }
}

// Bewertung einzelner Bilder und Bildpaare über das gewählte Ollama-Modell.
public class AiJudge
{
    private readonly IVisionChat _c; private readonly string _model;
    public bool Online { get; }
    public string Label { get; }
    public AiJudge(IVisionChat c, string model, bool online = false, string label = "") { _c = c; _model = model; Online = online; Label = label; }

    public static byte[]? Jpeg(BitmapSource? src, int maxSide = 768)
    {
        if (src == null) return null;
        try
        {
            double f = Math.Min(1.0, maxSide / (double)Math.Max(src.PixelWidth, src.PixelHeight));
            BitmapSource s = f < 1 ? new TransformedBitmap(src, new ScaleTransform(f, f)) : src;
            var enc = new JpegBitmapEncoder { QualityLevel = 85 };
            enc.Frames.Add(BitmapFrame.Create(s));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        }
        catch { return null; }
    }

    // Wert eines Fotos für eine langlebige Sammlung: (Kategorie, Wert 0-100, Grund)
    public async Task<(string cat, int value, string reason)?> ClassifyAsync(byte[] jpeg, CancellationToken ct)
    {
        const string prompt = "Bewerte dieses Bild für eine langlebige private Fotosammlung. Antworte ausschließlich als JSON: " +
            "{\"kategorie\":\"foto|screenshot|notiz|dokument|meme|werbung|sonstiges\",\"wert\":0-100,\"grund\":\"kurz auf Deutsch\"}. " +
            "wert = Erinnerungswert für die Sammlung (0 = wertlos, 100 = sehr wertvoll). Fotos von Menschen, Familie, Orten, Reisen, Ereignissen, Natur und Tieren sind wertvoll. " +
            "Screenshots, Fotos von Zetteln oder Einkaufslisten, Memes, Werbung, Kassenbons und schnelle Notiz-Bilder sind wenig wertvoll.";
        string? txt = await _c.ChatAsync(_model, prompt, new[] { jpeg }, ct);
        if (txt == null) return null;
        try
        {
            using var d = JsonDocument.Parse(ExtractJson(txt));
            var r = d.RootElement;
            string cat = r.TryGetProperty("kategorie", out var k) ? k.GetString() ?? "" : "";
            int val = r.TryGetProperty("wert", out var v) ? (v.ValueKind == JsonValueKind.Number ? v.GetInt32() : int.TryParse(v.GetString(), out var x) ? x : 50) : 50;
            string why = r.TryGetProperty("grund", out var g) ? g.GetString() ?? "" : "";
            return (cat, Math.Clamp(val, 0, 100), why);
        }
        catch { return null; }
    }

    public async Task<bool> SameMotifAsync(byte[] a, byte[] b, CancellationToken ct)
    {
        const string prompt = "Zeigen diese beiden Bilder dieselbe Aufnahme bzw. dasselbe Motiv (z. B. Serienbild, verkleinerte Kopie, leicht anderer Ausschnitt oder Helligkeit)? " +
            "Antworte ausschließlich als JSON: {\"gleich\":true|false,\"grund\":\"kurz\"}. Verschiedene Aufnahmen derselben Szene mit klar anderem Bildinhalt sind NICHT gleich.";
        string? txt = await _c.ChatAsync(_model, prompt, new[] { a, b }, ct);
        if (txt == null) return false;
        try
        {
            using var d = JsonDocument.Parse(ExtractJson(txt));
            return d.RootElement.TryGetProperty("gleich", out var g) && (g.ValueKind == JsonValueKind.True || (g.ValueKind == JsonValueKind.String && g.GetString()!.ToLower() is "true" or "ja"));
        }
        catch { return false; }
    }

    private static string ExtractJson(string s)
    {
        int a = s.IndexOf('{'), b = s.LastIndexOf('}');
        return a >= 0 && b > a ? s[a..(b + 1)] : s;
    }
}

// ---------------------------------------------------------------------------------------------
// Online-KI (nur auf ausdrücklichen Wunsch): Gemini, OpenRouter, eigener OpenAI-kompatibler Endpunkt
// ---------------------------------------------------------------------------------------------

public interface IVisionChat
{
    Task<string?> ChatAsync(string model, string prompt, IEnumerable<byte[]> images, CancellationToken ct);
}

public static class Secrets
{
    // Windows-Benutzerschlüssel (DPAPI): nur dein Windows-Konto kann den Wert wieder lesen.
    public static string Protect(string plain) =>
        Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null,
            System.Security.Cryptography.DataProtectionScope.CurrentUser));

    public static string Unprotect(string enc)
    {
        try
        {
            return Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(Convert.FromBase64String(enc), null,
                System.Security.Cryptography.DataProtectionScope.CurrentUser));
        }
        catch { return ""; }
    }
}

public static class OnlineProviders
{
    public static readonly string[] Ids = { "local", "gemini", "openrouter", "custom" };
    public static string Title(string id) => id switch
    {
        "gemini" => "Google Gemini (online)",
        "openrouter" => "OpenRouter (online)",
        "custom" => "Eigener Endpunkt (online)",
        _ => "Lokal (Ollama)"
    };
    public static string DefaultModel(string id) => id switch
    {
        "gemini" => "gemini-2.5-flash",
        "openrouter" => "google/gemma-4-31b-it:free",
        _ => ""
    };
    public static string KeyPage(string id) => id switch
    {
        "gemini" => "https://aistudio.google.com/apikey",
        "openrouter" => "https://openrouter.ai/keys",
        _ => ""
    };
    public static string Hint(string id) => id switch
    {
        "gemini" => "Kostenloses Kontingent mit Tageslimit. Bei kostenlosen Tarifen darf Google die Bilder zur Produktverbesserung nutzen.",
        "openrouter" => "Modelle mit „:free“ im Namen sind kostenlos (Limits pro Minute und Tag). Anbieter hinter kostenlosen Modellen können Eingaben mitlesen oder speichern.",
        "custom" => "Beliebiger OpenAI-kompatibler Dienst (z. B. Groq, Together, LM Studio im Netzwerk). Adresse bis einschließlich /v1 eintragen.",
        _ => ""
    };
}

public class OnlineVisionClient : IVisionChat
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(2) };
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTime _last = DateTime.MinValue;
    private readonly string _provider, _key, _baseUrl;
    public OnlineVisionClient(string provider, string apiKey, string customUrl)
    {
        _provider = provider; _key = apiKey;
        _baseUrl = provider switch
        {
            "openrouter" => "https://openrouter.ai/api/v1",
            "custom" => customUrl.Trim().TrimEnd('/'),
            _ => "https://generativelanguage.googleapis.com/v1beta"
        };
    }

    public async Task<string?> ChatAsync(string model, string prompt, IEnumerable<byte[]> images, CancellationToken ct)
    {
        var imgs = images.ToList();
        for (int attempt = 1; ; attempt++)
        {
            // Freundlich zu kostenlosen Tarifen: höchstens ein Aufruf alle 4 Sekunden
            await Gate.WaitAsync(ct);
            try
            {
                var wait = TimeSpan.FromSeconds(4) - (DateTime.UtcNow - _last);
                if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
                using var req = Build(model, prompt, imgs);
                using var resp = await Http.SendAsync(req, ct);
                _last = DateTime.UtcNow;
                string body = await resp.Content.ReadAsStringAsync(ct);
                if ((int)resp.StatusCode is 429 or 503 && attempt < 4)
                {
                    var ra = resp.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(10 * attempt);
                    await Task.Delay(ra > TimeSpan.FromSeconds(60) ? TimeSpan.FromSeconds(60) : ra, ct);
                    continue;
                }
                if (!resp.IsSuccessStatusCode) throw new HttpRequestException(Describe((int)resp.StatusCode, body));
                return Extract(body);
            }
            finally { Gate.Release(); }
        }
    }

    private HttpRequestMessage Build(string model, string prompt, List<byte[]> imgs)
    {
        if (_provider == "gemini")
        {
            var parts = new List<object> { new { text = prompt } };
            parts.AddRange(imgs.Select(i => (object)new { inline_data = new { mime_type = "image/jpeg", data = Convert.ToBase64String(i) } }));
            var body = new { contents = new[] { new { parts } }, generationConfig = new { temperature = 0, responseMimeType = "application/json" } };
            var req = new HttpRequestMessage(HttpMethod.Post, $"{_baseUrl}/models/{Uri.EscapeDataString(model)}:generateContent")
            { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
            req.Headers.Add("x-goog-api-key", _key);   // Schlüssel im Header, nie in der Adresse
            return req;
        }
        var content = new List<object> { new { type = "text", text = prompt } };
        content.AddRange(imgs.Select(i => (object)new { type = "image_url", image_url = new { url = "data:image/jpeg;base64," + Convert.ToBase64String(i) } }));
        var oa = new { model, temperature = 0, messages = new[] { new { role = "user", content } } };
        var r = new HttpRequestMessage(HttpMethod.Post, _baseUrl + "/chat/completions")
        { Content = new StringContent(JsonSerializer.Serialize(oa), Encoding.UTF8, "application/json") };
        if (_key.Length > 0) r.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _key);
        return r;
    }

    private string? Extract(string body)
    {
        using var d = JsonDocument.Parse(body);
        var root = d.RootElement;
        if (_provider == "gemini")
        {
            if (!root.TryGetProperty("candidates", out var c) || c.GetArrayLength() == 0) return null;
            var sb = new StringBuilder();
            if (c[0].TryGetProperty("content", out var cc) && cc.TryGetProperty("parts", out var ps))
                foreach (var p in ps.EnumerateArray()) if (p.TryGetProperty("text", out var t)) sb.Append(t.GetString());
            return sb.ToString();
        }
        if (!root.TryGetProperty("choices", out var ch) || ch.GetArrayLength() == 0) return null;
        var m = ch[0].GetProperty("message").GetProperty("content");
        return m.ValueKind == JsonValueKind.String ? m.GetString() : m.ToString();
    }

    private static string Describe(int status, string body)
    {
        string msg = "";
        try
        {
            using var d = JsonDocument.Parse(body);
            if (d.RootElement.TryGetProperty("error", out var e))
                msg = e.ValueKind == JsonValueKind.Object && e.TryGetProperty("message", out var m) ? m.GetString() ?? "" : e.ToString();
        }
        catch { /* kein JSON */ }
        string hint = status switch
        {
            400 => "Anfrage abgelehnt (Modellname oder Bildformat prüfen)",
            401 or 403 => "Schlüssel ungültig oder ohne Berechtigung",
            404 => "Modell oder Adresse nicht gefunden",
            429 => "Tageslimit oder Minutenlimit erreicht – später erneut versuchen",
            _ => "Fehler des Dienstes"
        };
        if (msg.Length > 160) msg = msg[..160] + " …";
        return $"{hint} (HTTP {status}){(msg.Length > 0 ? ": " + msg : "")}";
    }

    // Modelle mit Bildverständnis, die der Dienst anbietet
    public async Task<List<string>> ListModelsAsync(CancellationToken ct)
    {
        var res = new List<string>();
        string url = _provider == "gemini" ? _baseUrl + "/models?pageSize=200" : _baseUrl + "/models";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (_provider == "gemini") req.Headers.Add("x-goog-api-key", _key);
        else if (_key.Length > 0) req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _key);
        using var resp = await Http.SendAsync(req, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException(Describe((int)resp.StatusCode, body));
        using var d = JsonDocument.Parse(body);
        if (_provider == "gemini")
        {
            foreach (var m in d.RootElement.GetProperty("models").EnumerateArray())
            {
                string n = (m.GetProperty("name").GetString() ?? "").Replace("models/", "");
                bool gen = m.TryGetProperty("supportedGenerationMethods", out var sg) && sg.EnumerateArray().Any(x => x.GetString() == "generateContent");
                if (gen && n.StartsWith("gemini") && !n.Contains("embedding") && !n.Contains("tts") && !n.Contains("image")) res.Add(n);
            }
        }
        else
        {
            foreach (var m in d.RootElement.GetProperty("data").EnumerateArray())
            {
                string id = m.GetProperty("id").GetString() ?? "";
                if (_provider == "openrouter")
                {
                    bool vision = m.TryGetProperty("architecture", out var a) && a.TryGetProperty("input_modalities", out var im) && im.EnumerateArray().Any(x => x.GetString() == "image");
                    bool free = id.EndsWith(":free");
                    if (vision && free) res.Add(id);
                }
                else res.Add(id);
            }
        }
        res.Sort(StringComparer.OrdinalIgnoreCase);
        return res;
    }
}
