using System.Collections.Concurrent;
using System.IO;

namespace FotoGeotagger;

// Erkennt mögliche Duplikate: Ein Foto gilt als schon vorhanden, wenn im Zielordner oder Archiv ein Foto mit
// gleicher Aufnahmezeit (auf die Sekunde) und fast gleicher Dateigröße liegt. Die getaggte Kopie ist nur um die
// zusätzlichen EXIF-Daten größer als das Original, deshalb gilt ein kleiner Größenunterschied als gleich.
public static class DuplicateFinder
{
    private const long SizeTolerance = 32 * 1024;

    private sealed record Known(string Path, long Size, long TakenTicks);

    private static readonly ConcurrentDictionary<string, (long Size, long Ticks, long Taken)> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    // Liest die Aufnahmezeiten aller Fotos der Ordner (nur Neues oder Geändertes wird neu gelesen).
    public static Task<Dictionary<long, List<(string Path, long Size)>>> IndexAsync(IEnumerable<string> folders, CancellationToken ct = default) =>
        Task.Run(() =>
        {
            var result = new ConcurrentBag<Known>();
            foreach (var folder in folders.Where(f => !string.IsNullOrWhiteSpace(f) && Directory.Exists(f)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var files = new DirectoryInfo(folder)
                    .EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                    .Where(f => ImageFormats.IsSupported(f.FullName))
                    .ToList();
                Parallel.ForEach(files, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Environment.ProcessorCount }, f =>
                {
                    long ticks = f.LastWriteTimeUtc.Ticks;
                    if (!Cache.TryGetValue(f.FullName, out var hit) || hit.Size != f.Length || hit.Ticks != ticks)
                    {
                        hit = (f.Length, ticks, ReadTaken(f.FullName));
                        Cache[f.FullName] = hit;
                    }
                    if (hit.Taken > 0) result.Add(new Known(f.FullName, f.Length, hit.Taken));
                });
            }
            return result.GroupBy(k => k.TakenTicks).ToDictionary(g => g.Key, g => g.Select(k => (k.Path, k.Size)).ToList());
        }, ct);

    // Pfad des möglichen Duplikats oder null.
    public static string? Find(Dictionary<long, List<(string Path, long Size)>> index, PhotoItem photo)
    {
        // Fehlt das Aufnahmedatum im Foto, wird es beim Schreiben aus dem Dateidatum eingetragen: Der Vergleich gilt dann ebenso.
        long taken = Trunc(photo.DateTaken);
        if (!index.TryGetValue(taken, out var list)) return null;
        long size;
        try { size = new FileInfo(photo.Path).Length; } catch { return null; }
        foreach (var (path, s) in list)
        {
            if (string.Equals(path, photo.Path, StringComparison.OrdinalIgnoreCase)) continue;
            if (Math.Abs(s - size) <= SizeTolerance) return path;
        }
        return null;
    }

    private static long Trunc(DateTime d) => new DateTime(d.Year, d.Month, d.Day, d.Hour, d.Minute, d.Second).Ticks;

    // Aufnahmezeit eines Fotos in Ticks (0 = unbekannt).
    private static long ReadTaken(string path)
    {
        try
        {
            if (ImageFormats.IsNative(path))
            {
                var m = ImageFormats.ReadNative(path);
                return m.Date.HasValue ? Trunc(m.Date.Value) : 0;
            }
            return TryReadJpegTaken(path, out var d) ? Trunc(d) : 0;
        }
        catch { return 0; }
    }

    // Liest DateTimeOriginal (Tag 0x9003) aus den ersten ~70 KB einer JPG-Datei.
    private static bool TryReadJpegTaken(string path, out DateTime date)
    {
        date = default;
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
            if (marker == 0xE1 && pos + 10 <= n && buf[pos + 4] == 'E' && buf[pos + 5] == 'x' && buf[pos + 6] == 'i' &&
                buf[pos + 7] == 'f' && buf[pos + 8] == 0 && buf[pos + 9] == 0)
                return ParseDate(buf, pos + 10, Math.Min(n, pos + 2 + len), out date);
            pos += 2 + len;
        }
        return false;
    }

    private static bool ParseDate(byte[] buf, int t, int end, out DateTime date)
    {
        date = default;
        if (t + 8 > end) return false;
        bool le = buf[t] == 'I' && buf[t + 1] == 'I';
        if (!le && !(buf[t] == 'M' && buf[t + 1] == 'M')) return false;
        int U16(int o) => le ? buf[o] | (buf[o + 1] << 8) : (buf[o] << 8) | buf[o + 1];
        long U32(int o) => le
            ? (long)buf[o] | ((long)buf[o + 1] << 8) | ((long)buf[o + 2] << 16) | ((long)buf[o + 3] << 24)
            : ((long)buf[o] << 24) | ((long)buf[o + 1] << 16) | ((long)buf[o + 2] << 8) | buf[o + 3];

        // Tag in einem IFD suchen; liefert den Wert-Eintrag (Offset auf den 12-Byte-Eintrag) oder -1
        int Find(long ifd, int tag)
        {
            if (ifd < 0 || ifd + 2 > end) return -1;
            int count = U16((int)ifd);
            for (int i = 0; i < count; i++)
            {
                int e = (int)ifd + 2 + 12 * i;
                if (e + 12 > end) return -1;
                if (U16(e) == tag) return e;
            }
            return -1;
        }

        int exifPtr = Find(t + U32(t + 4), 0x8769);
        if (exifPtr < 0) return false;
        int dt = Find(t + U32(exifPtr + 8), 0x9003);
        if (dt < 0)
        {
            dt = Find(t + U32(t + 4), 0x0132); // ersatzweise Änderungsdatum
            if (dt < 0) return false;
        }
        long off = t + U32(dt + 8);
        if (off + 19 > end) return false;
        string s = System.Text.Encoding.ASCII.GetString(buf, (int)off, 19); // yyyy:MM:dd HH:mm:ss
        return DateTime.TryParseExact(s, "yyyy:MM:dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out date);
    }
}
