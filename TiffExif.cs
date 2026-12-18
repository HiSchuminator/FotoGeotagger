using System.Globalization;
using System.IO;
using System.Text;

namespace FotoGeotagger;

public record ImageMeta(DateTime? Date, double? Lat, double? Lon);

// Unterstützte Dateiformate und ihre Zuordnung zu den Haken in der Oberfläche.
public static class ImageFormats
{
    public static readonly string[] Names = { "JPG", "TIFF", "PNG", "RAW/HEIC", "Video" };

    public static string? GroupOf(string path)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".jpg": case ".jpeg": return "JPG";
            case ".tif": case ".tiff": return "TIFF";
            case ".png": return "PNG";
        }
        if (RawFormats.IsVideo(path)) return "Video";
        return RawFormats.IsRawOrHeic(path) ? "RAW/HEIC" : null;
    }

    // HEIC/RAW bleiben unverändert; Standort und Datum stehen in einer XMP-Begleitdatei.
    public static bool IsSidecar(string path) => GroupOf(path) is "RAW/HEIC" or "Video";

    public static bool IsSupported(string path) => GroupOf(path) != null;

    public static bool IsNative(string path) => GroupOf(path) is "TIFF" or "PNG" or "RAW/HEIC" or "Video";

    // Liest Datum und GPS aus TIFF oder PNG. Wirft bei unlesbaren Dateien.
    public static ImageMeta ReadNative(string path) =>
        IsSidecar(path) ? RawFormats.Read(path) : GroupOf(path) == "PNG" ? PngExif.Read(path) : TiffExif.ReadFile(path);

    public static void WriteNative(string path, double lat, double lon, DateTime? date)
    {
        if (IsSidecar(path)) XmpSidecar.Write(path, lat, lon, date);
        else if (GroupOf(path) == "PNG") PngExif.Edit(path, lat, lon, date);
        else TiffExif.EditFile(path, lat, lon, date);
    }
}

// Liest und schreibt die EXIF-Felder Aufnahmedatum und GPS direkt in TIFF-Dateien (und TIFF-Blöcke in PNG).
// Geschrieben wird nur durch Anhängen am Dateiende. Die vorhandenen Bilddaten bleiben unberührt,
// alle bisherigen Verweise in der Datei bleiben gültig.
public static class TiffExif
{
    private const ushort Byte = 1, Ascii = 2, Long = 4, Rational = 5;
    private const ushort TagDateTime = 0x0132, TagExifIfd = 0x8769, TagGpsIfd = 0x8825;
    private const ushort TagDateOriginal = 0x9003, TagDateDigitized = 0x9004;

    private sealed class Entry
    {
        public ushort Tag, Type;
        public uint Count;
        public byte[] Raw = new byte[4];   // das 4-Byte-Feld "Wert oder Offset" in Dateireihenfolge
    }

    private sealed class Io
    {
        public required Stream S;
        public bool Le;
        public uint Ifd0;

        public byte[] Read(long off, int len)
        {
            if (off < 0 || len < 0 || off + len > S.Length) throw new InvalidDataException("TIFF-Struktur ungültig.");
            var b = new byte[len];
            S.Position = off;
            S.ReadExactly(b, 0, len);
            return b;
        }
        public ushort U16(byte[] b, int o) => Le ? (ushort)(b[o] | (b[o + 1] << 8)) : (ushort)((b[o] << 8) | b[o + 1]);
        public uint U32(byte[] b, int o) => Le
            ? (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24))
            : (uint)((b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3]);
        public byte[] B16(ushort v) => Le ? new[] { (byte)v, (byte)(v >> 8) } : new[] { (byte)(v >> 8), (byte)v };
        public byte[] B32(uint v) => Le
            ? new[] { (byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24) }
            : new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
    }

    private static Io Open(Stream s)
    {
        if (s.Length < 8) throw new InvalidDataException("Keine TIFF-Datei.");
        var h = new byte[8];
        s.Position = 0;
        s.ReadExactly(h, 0, 8);
        bool le = h[0] == 'I' && h[1] == 'I';
        if (!le && !(h[0] == 'M' && h[1] == 'M')) throw new InvalidDataException("Keine TIFF-Datei.");
        var io = new Io { S = s, Le = le };
        ushort magic = io.U16(h, 2);
        if (magic == 43) throw new NotSupportedException("BigTIFF wird nicht unterstützt.");
        if (magic != 42) throw new InvalidDataException("Keine TIFF-Datei.");
        io.Ifd0 = io.U32(h, 4);
        return io;
    }

    private static (List<Entry> Entries, uint Next) ReadIfd(Io io, uint offset)
    {
        var count = io.U16(io.Read(offset, 2), 0);
        var buf = io.Read(offset + 2, count * 12 + 4);
        var list = new List<Entry>(count);
        for (int i = 0; i < count; i++)
        {
            int o = i * 12;
            var e = new Entry { Tag = io.U16(buf, o), Type = io.U16(buf, o + 2), Count = io.U32(buf, o + 4) };
            Array.Copy(buf, o + 8, e.Raw, 0, 4);
            list.Add(e);
        }
        return (list, io.U32(buf, count * 12));
    }

    private static string? AsciiOf(Io io, List<Entry> list, ushort tag)
    {
        var e = list.FirstOrDefault(x => x.Tag == tag && x.Type == Ascii);
        if (e is null || e.Count == 0 || e.Count > 4096) return null;
        byte[] data = e.Count <= 4 ? e.Raw[..(int)e.Count] : io.Read(io.U32(e.Raw, 0), (int)e.Count);
        return Encoding.ASCII.GetString(data).TrimEnd('\0', ' ');
    }

    private static double? DmsOf(Io io, List<Entry> list, ushort tag)
    {
        var e = list.FirstOrDefault(x => x.Tag == tag && x.Type == Rational && x.Count >= 3);
        if (e is null) return null;
        var d = io.Read(io.U32(e.Raw, 0), 24);
        double Part(int k)
        {
            double num = io.U32(d, k * 8), den = io.U32(d, k * 8 + 4);
            return den == 0 ? double.NaN : num / den;
        }
        double v = Part(0) + Part(1) / 60.0 + Part(2) / 3600.0;
        return double.IsNaN(v) ? null : v;
    }

    private static DateTime? ParseDate(string? s) =>
        s != null && DateTime.TryParseExact(s, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : null;

    public static ImageMeta ReadFile(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Read(fs);
    }

    public static ImageMeta Read(Stream s)
    {
        var io = Open(s);
        var (ifd0, _) = ReadIfd(io, io.Ifd0);

        DateTime? date = null;
        var exifPtr = ifd0.FirstOrDefault(e => e.Tag == TagExifIfd);
        if (exifPtr != null)
        {
            var (ex, _) = ReadIfd(io, io.U32(exifPtr.Raw, 0));
            date = ParseDate(AsciiOf(io, ex, TagDateOriginal)) ?? ParseDate(AsciiOf(io, ex, TagDateDigitized));
        }
        date ??= ParseDate(AsciiOf(io, ifd0, TagDateTime));

        double? lat = null, lon = null;
        var gpsPtr = ifd0.FirstOrDefault(e => e.Tag == TagGpsIfd);
        if (gpsPtr != null)
        {
            var (gps, _) = ReadIfd(io, io.U32(gpsPtr.Raw, 0));
            char latRef = (AsciiOf(io, gps, 1) ?? "N").FirstOrDefault('N');
            char lonRef = (AsciiOf(io, gps, 3) ?? "E").FirstOrDefault('E');
            var la = DmsOf(io, gps, 2);
            var lo = DmsOf(io, gps, 4);
            if (la != null && lo != null)
            {
                lat = latRef == 'S' ? -la : la;
                lon = lonRef == 'W' ? -lo : lo;
                if (Math.Abs(lat.Value) > 90 || Math.Abs(lon.Value) > 180 || (lat == 0 && lon == 0)) lat = lon = null;
            }
        }
        return new ImageMeta(date, lat, lon);
    }

    public static void EditFile(string path, double lat, double lon, DateTime? date)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Edit(fs, lat, lon, date);
    }

    // Setzt GPS (und, falls angegeben, Aufnahmedatum). Neue Teile werden ans Ende angehängt.
    public static void Edit(Stream s, double lat, double lon, DateTime? date)
    {
        var io = Open(s);
        var (ifd0, next0) = ReadIfd(io, io.Ifd0);

        var exifOld = ifd0.FirstOrDefault(e => e.Tag == TagExifIfd);
        var gpsOld = ifd0.FirstOrDefault(e => e.Tag == TagGpsIfd);
        var exifEntries = exifOld != null ? ReadIfd(io, io.U32(exifOld.Raw, 0)).Entries : new List<Entry>();
        var gpsEntries = gpsOld != null ? ReadIfd(io, io.U32(gpsOld.Raw, 0)).Entries : new List<Entry>();

        long baseOff = s.Length;
        if (baseOff % 2 == 1) baseOff++;
        var ms = new MemoryStream();

        uint Here() => (uint)(baseOff + ms.Length);
        void Align() { if (ms.Length % 2 == 1) ms.WriteByte(0); }

        uint AddBlob(byte[] data)
        {
            Align();
            uint off = Here();
            ms.Write(data, 0, data.Length);
            return off;
        }

        Entry AsciiEntry(ushort tag, string text)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(text + "\0");
            var e = new Entry { Tag = tag, Type = Ascii, Count = (uint)bytes.Length };
            if (bytes.Length <= 4) Array.Copy(bytes, e.Raw, bytes.Length);
            else e.Raw = io.B32(AddBlob(bytes));
            return e;
        }

        Entry LongEntry(ushort tag, uint value) => new() { Tag = tag, Type = Long, Count = 1, Raw = io.B32(value) };

        Entry DmsEntry(ushort tag, double degrees)
        {
            double abs = Math.Abs(degrees);
            uint d = (uint)Math.Floor(abs);
            double rest = (abs - d) * 60.0;
            uint m = (uint)Math.Floor(rest);
            uint sec = (uint)Math.Round((rest - m) * 60.0 * 10000.0);
            var blob = new List<byte>();
            foreach (var (num, den) in new[] { (d, 1u), (m, 1u), (sec, 10000u) })
            {
                blob.AddRange(io.B32(num));
                blob.AddRange(io.B32(den));
            }
            return new Entry { Tag = tag, Type = Rational, Count = 3, Raw = io.B32(AddBlob(blob.ToArray())) };
        }

        uint WriteIfd(IEnumerable<Entry> entries, uint next)
        {
            var sorted = entries.OrderBy(e => e.Tag).ToList();
            Align();
            uint off = Here();
            var b = new List<byte>();
            b.AddRange(io.B16((ushort)sorted.Count));
            foreach (var e in sorted)
            {
                b.AddRange(io.B16(e.Tag));
                b.AddRange(io.B16(e.Type));
                b.AddRange(io.B32(e.Count));
                b.AddRange(e.Raw);
            }
            b.AddRange(io.B32(next));
            ms.Write(b.ToArray(), 0, b.Count);
            return off;
        }

        // Aufnahmedatum: Exif-Unterverzeichnis und Datum im Hauptverzeichnis
        var replaceInIfd0 = new HashSet<ushort> { TagGpsIfd };
        var newIfd0 = new List<Entry>();
        uint? exifOffset = null;
        if (date.HasValue)
        {
            string text = date.Value.ToString("yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture);
            var exif = exifEntries.Where(e => e.Tag != TagDateOriginal && e.Tag != TagDateDigitized).ToList();
            exif.Add(AsciiEntry(TagDateOriginal, text));
            exif.Add(AsciiEntry(TagDateDigitized, text));
            exifOffset = WriteIfd(exif, 0);
            newIfd0.Add(LongEntry(TagExifIfd, exifOffset.Value));
            newIfd0.Add(AsciiEntry(TagDateTime, text));
            replaceInIfd0.Add(TagExifIfd);
            replaceInIfd0.Add(TagDateTime);
        }

        // GPS (lat = NaN: Standort entfernen, es bleibt kein GPS-Verzeichnis)
        if (!double.IsNaN(lat))
        {
            var gps = gpsEntries.Where(e => e.Tag > 4).ToList();
            gps.Add(new Entry { Tag = 0, Type = Byte, Count = 4, Raw = new byte[] { 2, 3, 0, 0 } });
            gps.Add(AsciiEntry(1, lat >= 0 ? "N" : "S"));
            gps.Add(DmsEntry(2, lat));
            gps.Add(AsciiEntry(3, lon >= 0 ? "E" : "W"));
            gps.Add(DmsEntry(4, lon));
            uint gpsOffset = WriteIfd(gps, 0);
            newIfd0.Add(LongEntry(TagGpsIfd, gpsOffset));
        }

        // neues Hauptverzeichnis: alte Einträge bleiben (mit gültigen Verweisen auf die alten Daten)
        var ifd0Final = ifd0.Where(e => !replaceInIfd0.Contains(e.Tag)).Concat(newIfd0);
        uint newIfd0Offset = WriteIfd(ifd0Final, next0);

        if (s.Length < baseOff) s.SetLength(baseOff);   // Füllbyte, falls die Datei ungerade endet
        s.Position = baseOff;
        var all = ms.ToArray();
        s.Write(all, 0, all.Length);

        s.Position = 4;
        s.Write(io.B32(newIfd0Offset), 0, 4);
        s.Flush();
    }
}

// PNG: Die EXIF-Daten liegen im Block "eXIf" als TIFF-Daten.
public static class PngExif
{
    private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }

    private static uint Crc(byte[] type, byte[] data)
    {
        uint c = 0xFFFFFFFFu;
        foreach (var b in type) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        foreach (var b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    private static uint BigEndian32(byte[] b, int o) => (uint)((b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3]);

    public static ImageMeta Read(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var sig = new byte[8];
        fs.ReadExactly(sig, 0, 8);
        if (!sig.SequenceEqual(Signature)) throw new InvalidDataException("Keine PNG-Datei.");

        var head = new byte[8];
        while (fs.Position + 12 <= fs.Length)
        {
            fs.ReadExactly(head, 0, 8);
            uint len = BigEndian32(head, 0);
            string type = Encoding.ASCII.GetString(head, 4, 4);
            if (type == "eXIf")
            {
                if (len > 16 * 1024 * 1024) throw new InvalidDataException("eXIf-Block zu groß.");
                var data = new byte[len];
                fs.ReadExactly(data, 0, (int)len);
                return TiffExif.Read(new MemoryStream(data));
            }
            if (type == "IEND") break;
            fs.Seek(len + 4L, SeekOrigin.Current);   // Daten und Prüfsumme überspringen
        }
        return new ImageMeta(null, null, null);
    }

    public static void Edit(string path, double lat, double lon, DateTime? date)
    {
        byte[] file = File.ReadAllBytes(path);
        if (file.Length < 20 || !file.AsSpan(0, 8).SequenceEqual(Signature)) throw new InvalidDataException("Keine PNG-Datei.");

        int exifStart = -1, exifEnd = -1, firstIdat = -1, iend = -1;
        int pos = 8;
        while (pos + 12 <= file.Length)
        {
            uint len = BigEndian32(file, pos);
            string type = Encoding.ASCII.GetString(file, pos + 4, 4);
            long end = pos + 12L + len;
            if (end > file.Length) throw new InvalidDataException("PNG-Struktur ungültig.");
            if (type == "eXIf" && exifStart < 0) { exifStart = pos; exifEnd = (int)end; }
            if (type == "IDAT" && firstIdat < 0) firstIdat = pos;
            if (type == "IEND") { iend = pos; break; }
            pos = (int)end;
        }
        if (iend < 0) throw new InvalidDataException("PNG ohne Abschluss.");

        var tiff = new MemoryStream();
        if (exifStart >= 0)
        {
            uint len = BigEndian32(file, exifStart);
            tiff.Write(file, exifStart + 8, (int)len);
        }
        else
        {
            // leerer TIFF-Block: Kopf und ein leeres Hauptverzeichnis
            tiff.Write(new byte[] { (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, 0, 0, 0, 0, 0, 0 });
        }
        TiffExif.Edit(tiff, lat, lon, date);

        byte[] data = tiff.ToArray();
        byte[] type4 = Encoding.ASCII.GetBytes("eXIf");
        var chunk = new MemoryStream();
        chunk.Write(new[] { (byte)(data.Length >> 24), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length });
        chunk.Write(type4);
        chunk.Write(data);
        uint crc = Crc(type4, data);
        chunk.Write(new[] { (byte)(crc >> 24), (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc });

        using var result = new MemoryStream();
        if (exifStart >= 0)
        {
            result.Write(file, 0, exifStart);
            chunk.WriteTo(result);
            result.Write(file, exifEnd, file.Length - exifEnd);
        }
        else
        {
            int insertAt = firstIdat >= 0 ? firstIdat : iend;
            result.Write(file, 0, insertAt);
            chunk.WriteTo(result);
            result.Write(file, insertAt, file.Length - insertAt);
        }
        File.WriteAllBytes(path, result.ToArray());
    }
}
