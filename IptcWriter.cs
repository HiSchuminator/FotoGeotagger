using System.IO;
using System.Text;

namespace FotoGeotagger;

public record PlaceText(string City, string State, string Country);

// Schreibt Ortsnamen als IPTC-Daten (Stadt, Bundesland, Land, Stichwörter) in JPG-Dateien.
// Windows, Lightroom, Google Fotos u. a. lesen diese Felder und finden Fotos so auch über den Ortsnamen.
// Vorhandene IPTC-Daten (Titel, Urheber, weitere Stichwörter …) bleiben erhalten.
public static class IptcWriter
{
    private static readonly byte[] Photoshop = Encoding.ASCII.GetBytes("Photoshop 3.0\0");

    private sealed record Record(int Rec, int Set, byte[] Data);

    public static bool IsJpeg(string path) =>
        Path.GetExtension(path).Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
        Path.GetExtension(path).Equals(".jpeg", StringComparison.OrdinalIgnoreCase);

    public static void Write(string path, PlaceText place)
    {
        var data = File.ReadAllBytes(path);
        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8) return;

        // Segmente bis zum Bilddatenbeginn (SOS) einlesen
        var segs = new List<(int Marker, int Start, int Len)>();
        int pos = 2;
        while (pos + 4 <= data.Length && data[pos] == 0xFF)
        {
            int marker = data[pos + 1];
            if (marker == 0xDA || marker == 0xD9) break;
            if (marker == 0xFF) { pos++; continue; }
            int len = (data[pos + 2] << 8) | data[pos + 3];
            if (len < 2 || pos + 2 + len > data.Length) return;
            segs.Add((marker, pos, 2 + len));
            pos += 2 + len;
        }
        int bodyStart = pos;

        // Vorhandenes IPTC-Segment (APP13 "Photoshop 3.0") auswerten
        var resources = new List<(int Id, byte[] Name, byte[] Data)>();
        var records = new List<Record>();
        int oldApp13 = -1;
        for (int i = 0; i < segs.Count; i++)
        {
            var s = segs[i];
            if (s.Marker != 0xED || s.Len < 4 + Photoshop.Length) continue;
            if (!data.AsSpan(s.Start + 4, Photoshop.Length).SequenceEqual(Photoshop)) continue;
            oldApp13 = i;
            ParseResources(data, s.Start + 4 + Photoshop.Length, s.Start + s.Len, resources, records);
            break;
        }

        bool oldUtf8 = records.Any(r => r.Rec == 1 && r.Set == 90 && r.Data.SequenceEqual(new byte[] { 0x1B, 0x25, 0x47 }));
        string Decode(byte[] b) => oldUtf8 ? Encoding.UTF8.GetString(b) : Encoding.Latin1.GetString(b);

        var keywords = records.Where(r => r.Rec == 2 && r.Set == 25).Select(r => Decode(r.Data)).ToList();
        records.RemoveAll(r => (r.Rec == 1 && r.Set == 90) || (r.Rec == 2 && r.Set is 90 or 95 or 101 or 25));

        // Bereits vorhandene Texte anderer Felder in UTF-8 umwandeln, damit alles einheitlich kodiert ist
        if (!oldUtf8)
            for (int i = 0; i < records.Count; i++)
                if (records[i].Rec == 2 && IsText(records[i].Set))
                    records[i] = records[i] with { Data = Encoding.UTF8.GetBytes(Encoding.Latin1.GetString(records[i].Data)) };

        void Add(int set, string value)
        {
            value = (value ?? "").Trim();
            if (value.Length == 0) return;
            var b = Encoding.UTF8.GetBytes(value);
            if (b.Length > 32000) return;
            records.Add(new Record(2, set, b));
        }
        Add(90, place.City);
        Add(95, place.State);
        Add(101, place.Country);
        foreach (var k in new[] { place.City, place.State, place.Country })
            if (!string.IsNullOrWhiteSpace(k) && !keywords.Any(x => x.Equals(k.Trim(), StringComparison.OrdinalIgnoreCase)))
                keywords.Add(k.Trim());
        foreach (var k in keywords) Add(25, k);

        records.Insert(0, new Record(1, 90, new byte[] { 0x1B, 0x25, 0x47 })); // Zeichensatz UTF-8

        var iim = new MemoryStream();
        foreach (var r in records.OrderBy(r => r.Rec)) // stabil: Reihenfolge innerhalb eines Records bleibt
        {
            iim.WriteByte(0x1C); iim.WriteByte((byte)r.Rec); iim.WriteByte((byte)r.Set);
            iim.WriteByte((byte)(r.Data.Length >> 8)); iim.WriteByte((byte)r.Data.Length);
            iim.Write(r.Data);
        }

        var payload = new MemoryStream();
        payload.Write(Photoshop);
        bool wroteIptc = false;
        foreach (var r in resources)
        {
            if (r.Id == 0x0404) { WriteResource(payload, 0x0404, r.Name, iim.ToArray()); wroteIptc = true; }
            else WriteResource(payload, r.Id, r.Name, r.Data);
        }
        if (!wroteIptc) WriteResource(payload, 0x0404, Array.Empty<byte>(), iim.ToArray());

        if (payload.Length + 2 > 65535) return; // passt nicht in ein Segment: Datei unverändert lassen

        var app13 = new MemoryStream();
        app13.WriteByte(0xFF); app13.WriteByte(0xED);
        int total = (int)payload.Length + 2;
        app13.WriteByte((byte)(total >> 8)); app13.WriteByte((byte)total);
        payload.Position = 0; payload.CopyTo(app13);

        // Neu zusammensetzen: SOI, APP0/APP1 (JFIF, EXIF, XMP), neues APP13, übrige Segmente, Bilddaten
        var outp = new MemoryStream(data.Length + 4096);
        outp.Write(data, 0, 2);
        bool inserted = false;
        for (int i = 0; i < segs.Count; i++)
        {
            if (i == oldApp13) continue;
            var s = segs[i];
            if (!inserted && s.Marker != 0xE0 && s.Marker != 0xE1) { app13.Position = 0; app13.CopyTo(outp); inserted = true; }
            outp.Write(data, s.Start, s.Len);
        }
        if (!inserted) { app13.Position = 0; app13.CopyTo(outp); }
        outp.Write(data, bodyStart, data.Length - bodyStart);

        File.WriteAllBytes(path, outp.ToArray());
    }

    private static bool IsText(int set) => set is 5 or 7 or 10 or 15 or 20 or 25 or 40 or 55 or 60 or 62 or 80 or 85 or 90 or 92 or 95 or 100 or 101 or 105 or 110 or 115 or 116 or 118 or 120 or 122;

    private static void ParseResources(byte[] d, int pos, int end,
        List<(int, byte[], byte[])> resources, List<Record> records)
    {
        while (pos + 12 <= end && d[pos] == '8' && d[pos + 1] == 'B' && d[pos + 2] == 'I' && d[pos + 3] == 'M')
        {
            int id = (d[pos + 4] << 8) | d[pos + 5];
            int nameLen = d[pos + 6];
            int nameTotal = 1 + nameLen; if (nameTotal % 2 != 0) nameTotal++;
            var name = d.AsSpan(pos + 6, 1 + nameLen).ToArray();
            int sizePos = pos + 6 + nameTotal;
            if (sizePos + 4 > end) return;
            int size = (d[sizePos] << 24) | (d[sizePos + 1] << 16) | (d[sizePos + 2] << 8) | d[sizePos + 3];
            int dataPos = sizePos + 4;
            if (size < 0 || dataPos + size > end) return;
            var res = d.AsSpan(dataPos, size).ToArray();
            if (id == 0x0404)
            {
                resources.Add((id, name.Length > 1 ? name[1..] : Array.Empty<byte>(), res));
                ParseIim(res, records);
            }
            else resources.Add((id, name.Length > 1 ? name[1..] : Array.Empty<byte>(), res));
            pos = dataPos + size + (size % 2);
        }
    }

    private static void ParseIim(byte[] b, List<Record> records)
    {
        int p = 0;
        while (p + 5 <= b.Length && b[p] == 0x1C)
        {
            int rec = b[p + 1], set = b[p + 2];
            int len = (b[p + 3] << 8) | b[p + 4];
            if ((len & 0x8000) != 0) return; // erweiterte Länge: nicht unterstützt, restliche Daten ignorieren
            if (p + 5 + len > b.Length) return;
            records.Add(new Record(rec, set, b.AsSpan(p + 5, len).ToArray()));
            p += 5 + len;
        }
    }

    private static void WriteResource(Stream s, int id, byte[] nameBytes, byte[] data)
    {
        s.Write(Encoding.ASCII.GetBytes("8BIM"));
        s.WriteByte((byte)(id >> 8)); s.WriteByte((byte)id);
        s.WriteByte((byte)nameBytes.Length);
        s.Write(nameBytes);
        if ((1 + nameBytes.Length) % 2 != 0) s.WriteByte(0);
        s.WriteByte((byte)(data.Length >> 24)); s.WriteByte((byte)(data.Length >> 16));
        s.WriteByte((byte)(data.Length >> 8)); s.WriteByte((byte)data.Length);
        s.Write(data);
        if (data.Length % 2 != 0) s.WriteByte(0);
    }
}
