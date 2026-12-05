using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FotoGeotagger;

public class ArchiveEntry
{
    public string P { get; set; } = "";   // Pfad
    public long S { get; set; }           // Dateigröße
    public long T { get; set; }           // Änderungszeit (UTC-Ticks)
    public bool G { get; set; }           // hat GPS
    public double La { get; set; }
    public double Lo { get; set; }
}

public record ScanResult(List<ArchiveEntry> Entries, int Read, bool Changed);

public static class ArchiveIndex
{
    private static string CachePath(string folder)
    {
        string hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(folder.ToLowerInvariant())))[..10];
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FotoGeotagger", $"archive_{hash}.json");
    }

    public static List<ArchiveEntry> LoadCache(string folder)
    {
        try
        {
            string p = CachePath(folder);
            if (File.Exists(p))
                return JsonSerializer.Deserialize<List<ArchiveEntry>>(File.ReadAllText(p)) ?? new();
        }
        catch
        {
            // Defekter Speicher: einfach neu einlesen.
        }
        return new();
    }

    public static void SaveCache(string folder, List<ArchiveEntry> entries)
    {
        try
        {
            string p = CachePath(folder);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, JsonSerializer.Serialize(entries));
        }
        catch
        {
            // Speichern ist Komfort und darf nie zum Fehler führen.
        }
    }

    // Liest nur neue oder geänderte Fotos; alles andere kommt aus dem Speicher.
    public static ScanResult Scan(string folder, List<ArchiveEntry> cached, bool forceFull,
                                  IProgress<int>? progress, CancellationToken ct)
    {
        var old = new Dictionary<string, ArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        if (!forceFull)
            foreach (var e in cached) old[e.P] = e;

        var files = new DirectoryInfo(folder)
            .EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
            .Where(f => ImageFormats.IsSupported(f.FullName))
            .ToList();

        var result = new ConcurrentBag<ArchiveEntry>();
        int read = 0, done = 0;

        Parallel.ForEach(files,
            new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Environment.ProcessorCount },
            f =>
            {
                long size = f.Length, ticks = f.LastWriteTimeUtc.Ticks;
                if (old.TryGetValue(f.FullName, out var hit) && hit.S == size && hit.T == ticks)
                {
                    result.Add(hit);
                }
                else
                {
                    bool g; double la, lo;
                    if (ImageFormats.IsNative(f.FullName))
                    {
                        try
                        {
                            var m = ImageFormats.ReadNative(f.FullName);
                            g = m.Lat.HasValue && m.Lon.HasValue;
                            la = m.Lat ?? 0; lo = m.Lon ?? 0;
                        }
                        catch { g = false; la = lo = 0; }
                    }
                    else g = ExifGps.TryRead(f.FullName, out la, out lo);
                    result.Add(new ArchiveEntry { P = f.FullName, S = size, T = ticks, G = g, La = la, Lo = lo });
                    Interlocked.Increment(ref read);
                }
                int d = Interlocked.Increment(ref done);
                if (d % 250 == 0) progress?.Report(d);
            });

        int matched = files.Count - read;
        int removed = forceFull ? 0 : Math.Max(0, cached.Count - matched);
        return new ScanResult(result.ToList(), read, forceFull || read > 0 || removed > 0);
    }

    // Fotos am (fast) gleichen Ort zu einem Punkt zusammenfassen: [lat, lon, Anzahl, Beispielordner, Beispieldatei, Beispielpfad]
    public static List<object[]> ToPoints(IEnumerable<ArchiveEntry> entries) =>
        entries.Where(e => e.G)
            .GroupBy(e => (Math.Round(e.La, 4), Math.Round(e.Lo, 4)))
            .Select(g => new object[]
            {
                Math.Round(g.Average(x => x.La), 5),
                Math.Round(g.Average(x => x.Lo), 5),
                g.Count(),
                Path.GetFileName(Path.GetDirectoryName(g.First().P)) ?? "",
                Path.GetFileName(g.First().P),
                g.First().P
            })
            .ToList();
}

// Minimaler EXIF-GPS-Leser: liest nur die ersten ~70 KB einer JPG-Datei (dort liegt der EXIF-Block).
// Das ist deutlich schneller als jede Datei komplett zu laden.
public static class ExifGps
{
    public static bool TryRead(string path, out double lat, out double lon)
    {
        lat = lon = 0;
        try
        {
            var buf = new byte[70000];
            int n = 0;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1))
            {
                int r;
                while (n < buf.Length && (r = fs.Read(buf, n, buf.Length - n)) > 0) n += r;
            }

            if (n < 4 || buf[0] != 0xFF || buf[1] != 0xD8) return false;

            int pos = 2;
            while (pos + 4 <= n)
            {
                if (buf[pos] != 0xFF) return false;
                byte marker = buf[pos + 1];
                if (marker == 0xFF) { pos++; continue; }
                if (marker == 0xDA || marker == 0xD9) return false;
                int len = (buf[pos + 2] << 8) | buf[pos + 3];

                if (marker == 0xE1 && pos + 10 <= n &&
                    buf[pos + 4] == 'E' && buf[pos + 5] == 'x' && buf[pos + 6] == 'i' && buf[pos + 7] == 'f' &&
                    buf[pos + 8] == 0 && buf[pos + 9] == 0)
                {
                    return ParseTiff(buf, pos + 10, Math.Min(n, pos + 2 + len), out lat, out lon);
                }
                pos += 2 + len;
            }
        }
        catch
        {
            // Unlesbare Datei: gilt als "ohne GPS".
        }
        return false;
    }

    private static bool ParseTiff(byte[] buf, int t, int end, out double lat, out double lon)
    {
        lat = lon = 0;
        if (t + 8 > end) return false;

        bool le = buf[t] == 'I' && buf[t + 1] == 'I';
        if (!le && !(buf[t] == 'M' && buf[t + 1] == 'M')) return false;

        int U16(int o) => le ? buf[o] | (buf[o + 1] << 8) : (buf[o] << 8) | buf[o + 1];
        long U32(int o) => le
            ? (long)buf[o] | ((long)buf[o + 1] << 8) | ((long)buf[o + 2] << 16) | ((long)buf[o + 3] << 24)
            : ((long)buf[o] << 24) | ((long)buf[o + 1] << 16) | ((long)buf[o + 2] << 8) | buf[o + 3];

        long gpsOffset = -1;
        long ifd0 = t + U32(t + 4);
        if (ifd0 + 2 > end) return false;
        int count0 = U16((int)ifd0);
        for (int i = 0; i < count0; i++)
        {
            int e = (int)ifd0 + 2 + 12 * i;
            if (e + 12 > end) break;
            if (U16(e) == 0x8825) { gpsOffset = U32(e + 8); break; }
        }
        if (gpsOffset < 0) return false;

        long gps = t + gpsOffset;
        if (gps + 2 > end) return false;
        int gpsCount = U16((int)gps);

        char latRef = 'N', lonRef = 'E';
        double? latV = null, lonV = null;

        for (int i = 0; i < gpsCount; i++)
        {
            int e = (int)gps + 2 + 12 * i;
            if (e + 12 > end) break;
            switch (U16(e))
            {
                case 1: latRef = (char)buf[e + 8]; break;
                case 3: lonRef = (char)buf[e + 8]; break;
                case 2: latV = ReadDms(e); break;
                case 4: lonV = ReadDms(e); break;
            }
        }

        if (latV is null || lonV is null) return false;
        lat = latRef == 'S' ? -latV.Value : latV.Value;
        lon = lonRef == 'W' ? -lonV.Value : lonV.Value;
        if (Math.Abs(lat) > 90 || Math.Abs(lon) > 180) return false;
        return !(lat == 0 && lon == 0);

        double? ReadDms(int entry)
        {
            long off = t + U32(entry + 8);
            if (U16(entry + 2) != 5 || U32(entry + 4) < 3 || off + 24 > end) return null;
            double Part(int k)
            {
                double num = U32((int)off + 8 * k), den = U32((int)off + 8 * k + 4);
                return den == 0 ? double.NaN : num / den;
            }
            double v = Part(0) + Part(1) / 60.0 + Part(2) / 3600.0;
            return double.IsNaN(v) ? null : v;
        }
    }
}
