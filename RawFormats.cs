using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace FotoGeotagger;

// HEIC/HEIF und Kamera-RAW (DNG, CR2, CR3, NEF, ARW, ORF, RW2, RAF, PEF, SRW).
// Diese Dateien werden NIE verändert. Standort und Datum landen in einer XMP-Begleitdatei (Name.xmp neben dem Foto),
// die Lightroom, Camera Raw, darktable, digiKam und die meisten Archivprogramme lesen.
public static class RawFormats
{
    public static readonly string[] Extensions =
        { ".heic", ".heif", ".hif", ".dng", ".cr2", ".cr3", ".nef", ".nrw", ".arw", ".orf", ".rw2", ".raf", ".pef", ".srw" };

    public static readonly string[] VideoExtensions =
        { ".mp4", ".mov", ".m4v", ".avi", ".mkv", ".wmv", ".mts", ".m2ts", ".3gp", ".mpg", ".webm" };

    // Vom Benutzer eingetragene weitere Endungen (z. B. ".ts", ".flv"): werden wie Videos behandelt (unverändert kopiert, Standort per .xmp).
    public static HashSet<string> Custom { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsVideo(string path)
    {
        string e = Path.GetExtension(path).ToLowerInvariant();
        return VideoExtensions.Contains(e) || Custom.Contains(e);
    }

    public static bool IsRawOrHeic(string path) =>
        Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    // ---- Metadaten lesen: erst die Begleitdatei, dann die in der Datei eingebetteten EXIF-Daten ----
    public static ImageMeta Read(string path)
    {
        var side = XmpSidecar.Read(path);
        ImageMeta emb = ReadEmbedded(path);
        return new ImageMeta(side.Date ?? emb.Date, side.Lat ?? emb.Lat, side.Lon ?? emb.Lon);
    }

    private static ImageMeta ReadEmbedded(string path)
    {
        if (IsVideo(path)) return ReadVideo(path);
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            // 1) TIFF-basierte RAWs (DNG, CR2, NEF, ARW, PEF, SRW …)
            try { var m = TiffExif.Read(fs); if (m.Date.HasValue || m.Lat.HasValue) return m; } catch { /* kein normales TIFF */ }

            // 2) HEIC, CR3, ORF, RW2 …: den eingebetteten EXIF-Block (TIFF-Kopf) suchen
            int max = (int)Math.Min(fs.Length, 3_000_000);
            var buf = new byte[max];
            fs.Position = 0;
            fs.ReadExactly(buf, 0, max);
            ImageMeta? best = null;
            int tries = 0;
            for (int i = 0; i + 8 < max && tries < 8; i++)
            {
                bool le = buf[i] == 'I' && buf[i + 1] == 'I' && buf[i + 2] == 0x2A && buf[i + 3] == 0;
                bool be = buf[i] == 'M' && buf[i + 1] == 'M' && buf[i + 2] == 0 && buf[i + 3] == 0x2A;
                if (!le && !be) continue;
                tries++;
                try
                {
                    int len = Math.Min(max - i, 1_500_000);
                    using var ms = new MemoryStream(buf, i, len, false);
                    var m = TiffExif.Read(ms);
                    if (m.Date.HasValue || m.Lat.HasValue)
                    {
                        best = new ImageMeta(best?.Date ?? m.Date, best?.Lat ?? m.Lat, best?.Lon ?? m.Lon);
                        if (best.Date.HasValue && best.Lat.HasValue) break;
                    }
                }
                catch { /* kein gültiger Block, weitersuchen */ }
            }
            return best ?? new ImageMeta(null, null, null);
        }
        catch { return new ImageMeta(null, null, null); }
    }

    // ---- Video (MP4/MOV/M4V/3GP): "Medium erstellt" aus mvhd, Standort aus ©xyz bzw. ISO6709 ----
    private static ImageMeta ReadVideo(string path)
    {
        try
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is not (".mp4" or ".mov" or ".m4v" or ".3gp")) return new ImageMeta(null, null, null);
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long pos = 0;
            var hdr = new byte[16];
            while (pos + 8 <= fs.Length)
            {
                fs.Position = pos;
                fs.ReadExactly(hdr, 0, 8);
                long size = (hdr[0] << 24) | (hdr[1] << 16) | (hdr[2] << 8) | hdr[3];
                string type = System.Text.Encoding.ASCII.GetString(hdr, 4, 4);
                long head = 8;
                if (size == 1) { fs.ReadExactly(hdr, 8, 8); size = 0; for (int i = 8; i < 16; i++) size = (size << 8) | hdr[i]; head = 16; }
                else if (size == 0) size = fs.Length - pos;
                if (size < head) break;
                if (type == "moov" && size < 64L * 1024 * 1024)
                {
                    var buf = new byte[size - head];
                    fs.Position = pos + head;
                    fs.ReadExactly(buf, 0, buf.Length);
                    return ParseMoov(buf);
                }
                pos += size;
            }
        }
        catch { /* nicht lesbar: Dateidatum */ }
        return new ImageMeta(null, null, null);
    }

    private static ImageMeta ParseMoov(byte[] b)
    {
        DateTime? date = null;
        int mv = IndexOf(b, "mvhd");
        if (mv >= 0 && mv + 4 + 12 < b.Length)
        {
            int o = mv + 4;
            byte ver = b[o];
            long secs;
            if (ver == 1) { secs = 0; for (int i = 0; i < 8; i++) secs = (secs << 8) | b[o + 4 + i]; }
            else secs = ((long)b[o + 4] << 24) | ((long)b[o + 5] << 16) | ((long)b[o + 6] << 8) | b[o + 7];
            if (secs > 0)
            {
                var d = new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(secs).ToLocalTime();
                if (d.Year >= 1990 && d < DateTime.Now.AddDays(2)) date = d;
            }
        }
        double? lat = null, lon = null;
        string text = System.Text.Encoding.Latin1.GetString(b);
        var m = System.Text.RegularExpressions.Regex.Match(text,
            @"(?:xyz|ISO6709)[^+\-]{0,40}([+-]\d{1,2}\.\d+)([+-]\d{1,3}\.\d+)", System.Text.RegularExpressions.RegexOptions.Singleline);
        if (m.Success &&
            double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var la) &&
            double.TryParse(m.Groups[2].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lo) &&
            Math.Abs(la) <= 90 && Math.Abs(lo) <= 180 && !(la == 0 && lo == 0)) { lat = la; lon = lo; }
        return new ImageMeta(date, lat, lon);
    }

    private static int IndexOf(byte[] b, string tag)
    {
        var t = System.Text.Encoding.ASCII.GetBytes(tag);
        for (int i = 0; i + t.Length <= b.Length; i++)
        {
            bool ok = true;
            for (int j = 0; j < t.Length && ok; j++) ok = b[i + j] == t[j];
            if (ok) return i;
        }
        return -1;
    }

    // ---- Vorschaubild: Windows-Codec (HEIF-/RAW-Erweiterung) oder in der Datei eingebettetes JPEG ----
    public static BitmapSource? LoadPreview(string path, int decodeWidth)
    {
        // Windows-Shell wie im Explorer (Videos, HEIC/RAW mit Codec)
        var shell = ShellThumb.Get(path, Math.Max(decodeWidth, 96));
        if (shell != null) return shell;
        if (IsVideo(path)) return null;
        try
        {
            var bmp = new BitmapImage();
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                bmp.BeginInit();
                bmp.StreamSource = fs;
                bmp.DecodePixelWidth = decodeWidth;
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
            }
            bmp.Freeze();
            return bmp;
        }
        catch { /* kein Codec installiert */ }
        return LoadEmbeddedJpeg(path, decodeWidth);
    }

    private static BitmapSource? LoadEmbeddedJpeg(string path, int decodeWidth)
    {
        try
        {
            if (new FileInfo(path).Length > 200L * 1024 * 1024) return null;
            byte[] data = File.ReadAllBytes(path);
            var starts = new List<int>();
            for (int i = 0; i + 3 < data.Length && starts.Count < 24; i++)
                if (data[i] == 0xFF && data[i + 1] == 0xD8 && data[i + 2] == 0xFF) starts.Add(i);

            int bestPos = -1, bestW = 0;
            foreach (int pos in starts)
            {
                try
                {
                    using var ms = new MemoryStream(data, pos, data.Length - pos, false);
                    var frame = BitmapFrame.Create(ms, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                    if (frame.PixelWidth > bestW) { bestW = frame.PixelWidth; bestPos = pos; }
                }
                catch { /* Fragment ist kein vollständiges JPEG */ }
            }
            if (bestPos < 0) return null;

            var bmp = new BitmapImage();
            using (var ms = new MemoryStream(data, bestPos, data.Length - bestPos, false))
            {
                bmp.BeginInit();
                bmp.StreamSource = ms;
                bmp.DecodePixelWidth = Math.Min(decodeWidth, bestW);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
            }
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }
}

// XMP-Begleitdatei: Name.xmp neben dem Foto. Bestehende Inhalte (z. B. von Lightroom) bleiben erhalten.
public static class XmpSidecar
{
    private static readonly XNamespace X = "adobe:ns:meta/";
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace Exif = "http://ns.adobe.com/exif/1.0/";
    private static readonly XNamespace Photoshop = "http://ns.adobe.com/photoshop/1.0/";
    private static readonly XNamespace Xmp = "http://ns.adobe.com/xap/1.0/";

    public static string PathFor(string photo) => System.IO.Path.ChangeExtension(photo, ".xmp");

    public static ImageMeta Read(string photo)
    {
        try
        {
            string xp = PathFor(photo);
            if (!File.Exists(xp)) return new ImageMeta(null, null, null);
            var doc = XDocument.Load(xp);
            string? Get(XName n)
            {
                foreach (var d in doc.Descendants(Rdf + "Description"))
                {
                    var a = d.Attribute(n)?.Value ?? d.Element(n)?.Value;
                    if (!string.IsNullOrWhiteSpace(a)) return a;
                }
                return null;
            }
            double? lat = ParseGps(Get(Exif + "GPSLatitude")), lon = ParseGps(Get(Exif + "GPSLongitude"));
            if (lat == null || lon == null) lat = lon = null;
            DateTime? date = null;
            var ds = Get(Exif + "DateTimeOriginal") ?? Get(Photoshop + "DateCreated");
            if (ds != null && DateTime.TryParse(ds, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dt)) date = dt;
            return new ImageMeta(date, lat, lon);
        }
        catch { return new ImageMeta(null, null, null); }
    }

    // "52,30.1234N" oder "52,30,12N" oder "52.5N"
    private static double? ParseGps(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        char hemi = char.ToUpperInvariant(s[^1]);
        bool neg = hemi is 'S' or 'W';
        if (char.IsLetter(s[^1])) s = s[..^1];
        var parts = s.Split(',');
        double v = 0, div = 1;
        foreach (var p in parts)
        {
            if (!double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return null;
            v += n / div; div *= 60;
        }
        return neg ? -v : v;
    }

    private static string FormatGps(double v, char pos, char neg)
    {
        char h = v >= 0 ? pos : neg;
        v = Math.Abs(v);
        int d = (int)Math.Floor(v);
        double m = (v - d) * 60.0;
        return $"{d},{m.ToString("0.#####", CultureInfo.InvariantCulture)}{h}";
    }

    private static readonly XName[] GpsNames =
    {
        Exif + "GPSLatitude", Exif + "GPSLongitude", Exif + "GPSVersionID", Exif + "GPSAltitude", Exif + "GPSAltitudeRef"
    };

    // lat/lon = NaN: GPS-Angaben aus der Begleitdatei entfernen.
    public static void Write(string photo, double lat, double lon, DateTime? date)
    {
        string xp = PathFor(photo);
        XDocument doc;
        if (File.Exists(xp)) doc = XDocument.Load(xp);
        else
        {
            doc = new XDocument(new XElement(X + "xmpmeta",
                new XAttribute(XNamespace.Xmlns + "x", X.NamespaceName),
                new XElement(Rdf + "RDF",
                    new XAttribute(XNamespace.Xmlns + "rdf", Rdf.NamespaceName),
                    new XElement(Rdf + "Description", new XAttribute(Rdf + "about", "")))));
        }
        var rdf = doc.Descendants(Rdf + "RDF").FirstOrDefault()
                  ?? throw new InvalidDataException("Begleitdatei (XMP) ist ungültig.");
        var desc = rdf.Elements(Rdf + "Description").FirstOrDefault();
        if (desc == null) { desc = new XElement(Rdf + "Description", new XAttribute(Rdf + "about", "")); rdf.Add(desc); }

        void Remove(XName n) { desc.Attribute(n)?.Remove(); desc.Elements(n).Remove(); }
        void Set(XName n, string v) { Remove(n); desc.SetAttributeValue(n, v); }

        foreach (var n in GpsNames) Remove(n);
        if (!double.IsNaN(lat))
        {
            Set(Exif + "GPSVersionID", "2.3.0.0");
            Set(Exif + "GPSLatitude", FormatGps(lat, 'N', 'S'));
            Set(Exif + "GPSLongitude", FormatGps(lon, 'E', 'W'));
        }
        if (date.HasValue)
        {
            string iso = date.Value.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
            Set(Exif + "DateTimeOriginal", iso);
            Set(Photoshop + "DateCreated", iso);
            Set(Xmp + "CreateDate", iso);
        }
        // Namespace-Präfixe lesbar halten
        desc.SetAttributeValue(XNamespace.Xmlns + "exif", Exif.NamespaceName);
        desc.SetAttributeValue(XNamespace.Xmlns + "photoshop", Photoshop.NamespaceName);
        desc.SetAttributeValue(XNamespace.Xmlns + "xmp", Xmp.NamespaceName);
        doc.Save(xp);
    }

    // Begleitdatei zusammen mit dem Foto verschieben/löschen.
    public static void MoveWith(string fromPhoto, string toPhoto)
    {
        string a = PathFor(fromPhoto), b = PathFor(toPhoto);
        if (!File.Exists(a) || string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return;
        File.Move(a, b, true);
    }

    public static void DeleteFor(string photo)
    {
        try { var xp = PathFor(photo); if (File.Exists(xp)) File.Delete(xp); } catch { /* egal */ }
    }
}
