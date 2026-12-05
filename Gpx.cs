using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace FotoGeotagger;

public record GpxPoint(DateTime Utc, double Lat, double Lon);

// Liest eine GPX-Datei (Track-, Routen- und Wegpunkte mit Zeitstempel) und liefert zu einer Uhrzeit den Ort.
public class GpxTrack
{
    public List<GpxPoint> Points { get; } = new();
    public string Name { get; private set; } = "";
    public DateTime? FirstUtc => Points.Count > 0 ? Points[0].Utc : null;
    public DateTime? LastUtc => Points.Count > 0 ? Points[^1].Utc : null;

    public static GpxTrack Load(string path)
    {
        var track = new GpxTrack { Name = Path.GetFileName(path) };
        var doc = XDocument.Load(path);
        foreach (var e in doc.Descendants().Where(x => x.Name.LocalName is "trkpt" or "rtept" or "wpt"))
        {
            var timeEl = e.Elements().FirstOrDefault(x => x.Name.LocalName == "time");
            if (timeEl == null) continue;
            if (!double.TryParse((string?)e.Attribute("lat"), NumberStyles.Float, CultureInfo.InvariantCulture, out double lat)) continue;
            if (!double.TryParse((string?)e.Attribute("lon"), NumberStyles.Float, CultureInfo.InvariantCulture, out double lon)) continue;
            if (!DateTime.TryParse(timeEl.Value, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc)) continue;
            track.Points.Add(new GpxPoint(utc, lat, lon));
        }
        track.Points.Sort((a, b) => a.Utc.CompareTo(b.Utc));
        return track;
    }

    // Ort zur Zeit utc: zwischen zwei Punkten wird linear interpoliert. Liegt die Zeit außerhalb des Tracks
    // oder weiter als maxGap von den nächsten Punkten weg, gibt es keinen Treffer. gap = Abstand zum nächsten Punkt.
    public bool TryGetPosition(DateTime utc, TimeSpan maxGap, out double lat, out double lon, out TimeSpan gap)
    {
        lat = lon = 0; gap = TimeSpan.MaxValue;
        if (Points.Count == 0) return false;

        int lo = 0, hi = Points.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (Points[mid].Utc < utc) lo = mid + 1; else hi = mid;
        }
        // lo = erster Punkt mit Zeit >= utc
        var next = Points[lo];
        var prev = lo > 0 ? Points[lo - 1] : null;

        if (prev == null || next.Utc <= utc)
        {
            gap = (next.Utc - utc).Duration();
            if (gap > maxGap) return false;
            lat = next.Lat; lon = next.Lon;
            return true;
        }

        var dPrev = utc - prev.Utc;
        var dNext = next.Utc - utc;
        gap = dPrev < dNext ? dPrev : dNext;
        var span = next.Utc - prev.Utc;
        // Lücke im Track (z. B. Pause): dann nur der nächste Punkt, falls nah genug
        if (span > maxGap + maxGap)
        {
            if (gap > maxGap) return false;
            var near = dPrev < dNext ? prev : next;
            lat = near.Lat; lon = near.Lon;
            return true;
        }
        double f = span.TotalSeconds <= 0 ? 0 : dPrev.TotalSeconds / span.TotalSeconds;
        lat = prev.Lat + (next.Lat - prev.Lat) * f;
        lon = prev.Lon + (next.Lon - prev.Lon) * f;
        return true;
    }
}
