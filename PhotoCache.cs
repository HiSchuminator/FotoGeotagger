using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FotoGeotagger;

// Zwischenspeicher für langsame Laufwerke (NAS, Netzwerk): Metadaten und Vorschaubilder pro Datei.
// Ein Eintrag gilt nur, solange Größe und Änderungszeit (und bei RAW/Video die der .xmp) gleich sind.
// Die Fotos selbst werden nie verändert; der Speicher liegt unter %LOCALAPPDATA%\FotoGeotagger\cache.
public class CacheEntry
{
    public string P { get; set; } = "";    // Pfad
    public long S { get; set; }            // Dateigröße
    public long T { get; set; }            // Änderungszeit (UTC-Ticks)
    public long X { get; set; }            // Änderungszeit der .xmp (RAW/Video), sonst 0
    public long D { get; set; }            // Aufnahmedatum (Ticks, lokal)
    public bool HG { get; set; }           // hat GPS
    public bool HE { get; set; }           // hat Aufnahmedatum im Foto
    public double La { get; set; }
    public double Lo { get; set; }
    public bool NT { get; set; }           // keine Vorschau lesbar
    public bool Png { get; set; }          // Vorschau als PNG (Transparenz)
}

public class CacheFile
{
    public int V { get; set; }
    public List<CacheEntry> E { get; set; } = new();
}

public sealed class PhotoCacheSession
{
    private const int Version = 1;
    private readonly string _root;
    private readonly bool _subs;
    private readonly Dictionary<string, CacheEntry> _old = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CacheEntry> _cur = new(StringComparer.OrdinalIgnoreCase);
    public int Hits, Misses;

    public PhotoCacheSession(string root, bool subfolders)
    {
        _root = root.TrimEnd('\\', '/');
        _subs = subfolders;
        try
        {
            string p = PhotoCache.IndexPath(_root);
            if (File.Exists(p))
            {
                var f = JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(p));
                if (f != null && f.V == Version) foreach (var e in f.E) _old[e.P] = e;
            }
        }
        catch { /* defekter Speicher: neu aufbauen */ }
    }

    public bool TryGet(string path, long size, long ticks, long xmp, out CacheEntry entry, out BitmapSource? thumb)
    {
        thumb = null;
        if (_old.TryGetValue(path, out entry!) && entry.S == size && entry.T == ticks && entry.X == xmp)
        {
            if (!entry.NT)
            {
                thumb = PhotoCache.ReadThumb(entry);
                if (thumb == null) { Interlocked.Increment(ref Misses); return false; }
            }
            _cur[path] = entry;
            Interlocked.Increment(ref Hits);
            return true;
        }
        Interlocked.Increment(ref Misses);
        return false;
    }

    public void Put(CacheEntry e, BitmapSource? thumb)
    {
        e.NT = thumb == null;
        if (thumb != null) e.Png = PhotoCache.WriteThumb(e, thumb);
        _cur[e.P] = e;
    }

    public void Save()
    {
        try
        {
            var all = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in _cur) all[kv.Key] = kv.Value;
            // Wurde ohne Unterordner geladen, bleiben deren Einträge erhalten.
            if (!_subs)
                foreach (var kv in _old)
                {
                    if (all.ContainsKey(kv.Key) || !kv.Key.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                    string rest = kv.Key[(_root.Length + 1)..];
                    if (rest.Contains(Path.DirectorySeparatorChar)) all[kv.Key] = kv.Value;
                }
            string p = PhotoCache.IndexPath(_root);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, JsonSerializer.Serialize(new CacheFile { V = Version, E = all.Values.ToList() }));
        }
        catch { /* Speichern ist Komfort und darf nie zum Fehler führen */ }
        if (Misses > 0) PhotoCache.PruneAsync();
    }
}

public static class PhotoCache
{
    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FotoGeotagger", "cache");
    private static string ThumbDir => Path.Combine(Dir, "thumbs");
    private const long MaxBytes = 400L * 1024 * 1024, KeepBytes = 300L * 1024 * 1024;

    public static string IndexPath(string root) =>
        Path.Combine(Dir, "photos_" + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(root.ToLowerInvariant())))[..10] + ".json");

    private static string ThumbPath(CacheEntry e, bool png)
    {
        string h = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{e.P.ToLowerInvariant()}|{e.S}|{e.T}")))[..24];
        return Path.Combine(ThumbDir, h[..2], h + (png ? ".png" : ".jpg"));
    }

    public static long XmpTicks(string path)
    {
        if (!ImageFormats.IsSidecar(path) && ImageFormats.GroupOf(path) != "Video") return 0;
        try { string x = XmpSidecar.PathFor(path); return File.Exists(x) ? File.GetLastWriteTimeUtc(x).Ticks : 0; }
        catch { return 0; }
    }

    public static BitmapSource? ReadThumb(CacheEntry e)
    {
        try
        {
            string p = ThumbPath(e, e.Png);
            if (!File.Exists(p)) return null;
            using var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read);
            var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var f = dec.Frames[0];
            f.Freeze();
            return f;
        }
        catch { return null; }
    }

    // Gibt true zurück, wenn als PNG gespeichert wurde.
    public static bool WriteThumb(CacheEntry e, BitmapSource thumb)
    {
        bool alpha = thumb.Format == PixelFormats.Bgra32 || thumb.Format == PixelFormats.Pbgra32 || thumb.Format.ToString().Contains("rgba", StringComparison.OrdinalIgnoreCase);
        try
        {
            string p = ThumbPath(e, alpha);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            BitmapEncoder enc = alpha ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 88 };
            enc.Frames.Add(BitmapFrame.Create(thumb));
            string tmp = p + "." + Environment.CurrentManagedThreadId + ".tmp";
            using (var fs = File.Create(tmp)) enc.Save(fs);
            File.Move(tmp, p, true);
        }
        catch { /* ohne Vorschau im Speicher geht es trotzdem */ }
        return alpha;
    }

    private static int _pruning;
    public static void PruneAsync()
    {
        if (Interlocked.Exchange(ref _pruning, 1) == 1) return;
        Task.Run(() =>
        {
            try
            {
                if (!Directory.Exists(ThumbDir)) return;
                var files = new DirectoryInfo(ThumbDir).EnumerateFiles("*", SearchOption.AllDirectories).ToList();
                long total = files.Sum(f => f.Length);
                if (total <= MaxBytes) return;
                foreach (var f in files.OrderBy(f => f.LastWriteTimeUtc))
                {
                    if (total <= KeepBytes) break;
                    try { total -= f.Length; f.Delete(); } catch { /* egal */ }
                }
            }
            catch { /* egal */ }
            finally { _pruning = 0; }
        });
    }

    public static long SizeBytes()
    {
        try { return Directory.Exists(Dir) ? new DirectoryInfo(Dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0; }
        catch { return 0; }
    }

    public static void Clear()
    {
        try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); } catch { /* egal */ }
    }

    // ---- Prüfsummen für die Suche nach exakten Duplikaten (SHA-256) ----
    private static Dictionary<string, string>? _hashes;
    private static readonly object HashLock = new();
    private static string HashPath => Path.Combine(Dir, "hashes.json");

    private static Dictionary<string, string> Hashes()
    {
        if (_hashes != null) return _hashes;
        try { if (File.Exists(HashPath)) _hashes = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(HashPath)); }
        catch { /* neu aufbauen */ }
        return _hashes ??= new(StringComparer.OrdinalIgnoreCase);
    }

    private static string HashKey(string path, long size, long ticks) => $"{path}|{size}|{ticks}";

    public static string? GetHash(string path, long size, long ticks)
    {
        lock (HashLock) return Hashes().TryGetValue(HashKey(path, size, ticks), out var h) ? h : null;
    }

    public static void PutHash(string path, long size, long ticks, string hash)
    {
        lock (HashLock) Hashes()[HashKey(path, size, ticks)] = hash;
    }

    public static void SaveHashes()
    {
        try
        {
            lock (HashLock)
            {
                if (_hashes == null) return;
                // Einträge für nicht mehr vorhandene Dateien fallen beim Speichern weg (höchstens 200.000 behalten).
                if (_hashes.Count > 200000) { foreach (var k in _hashes.Keys.Take(_hashes.Count - 150000).ToList()) _hashes.Remove(k); }
                Directory.CreateDirectory(Dir);
                File.WriteAllText(HashPath, JsonSerializer.Serialize(_hashes));
            }
        }
        catch { /* egal */ }
    }
}
