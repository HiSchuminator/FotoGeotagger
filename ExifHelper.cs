using System.IO;
using ExifLibrary;

namespace FotoGeotagger;

public static class ExifHelper
{
    public static (DateTime Date, bool HasGps, bool HasExifDate) Read(string path)
    {
        DateTime date = new[] { File.GetCreationTime(path), File.GetLastWriteTime(path) }.Min();
        bool hasGps = false, hasExifDate = false;
        try
        {
            if (ImageFormats.IsNative(path))
            {
                var m = ImageFormats.ReadNative(path);
                if (m.Date.HasValue) { date = m.Date.Value; hasExifDate = true; }
                return (date, m.Lat.HasValue && m.Lon.HasValue, hasExifDate);
            }
            var file = ImageFile.FromFile(path);
            var dt = file.Properties.Get<ExifDateTime>(ExifTag.DateTimeOriginal)
                     ?? file.Properties.Get<ExifDateTime>(ExifTag.DateTime);
            if (dt != null) { date = dt.Value; hasExifDate = true; }
            hasGps = file.Properties.Get(ExifTag.GPSLatitude) != null;
        }
        catch
        {
            // Datei ohne lesbare EXIF-Daten: Dateidatum bleibt.
        }
        return (date, hasGps, hasExifDate);
    }

    // Liest die GPS-Koordinaten eines Fotos (JPG, TIFF, PNG).
    public static bool TryGetCoords(string path, out double lat, out double lon)
    {
        lat = lon = 0;
        try
        {
            if (ImageFormats.IsNative(path))
            {
                var m = ImageFormats.ReadNative(path);
                if (m.Lat is double a && m.Lon is double o) { lat = a; lon = o; return true; }
                return false;
            }
            return ExifGps.TryRead(path, out lat, out lon);
        }
        catch { return false; }
    }

    // Schreibt GPS und, falls angegeben, das Aufnahmedatum in die EXIF-Daten.
    public static void WriteGps(string path, double lat, double lon, DateTime? date = null, PlaceText? place = null)
    {
        if (ImageFormats.IsNative(path))
        {
            ImageFormats.WriteNative(path, lat, lon, date);
            return;
        }
        WriteGpsExif(path, lat, lon, date);
        // Ortsnamen als IPTC (nur JPG). Scheitert das, bleibt das Foto trotzdem mit GPS getaggt.
        if (place != null && IptcWriter.IsJpeg(path))
        {
            try { IptcWriter.Write(path, place); }
            catch { /* Ortstext ist Zugabe */ }
        }
    }

    // Entfernt den Standort (GPS) aus dem Foto; Datum und übrige Daten bleiben.
    public static void RemoveGps(string path)
    {
        if (ImageFormats.IsNative(path))
        {
            ImageFormats.WriteNative(path, double.NaN, double.NaN, null);
            return;
        }
        var file = ImageFile.FromFile(path);
        foreach (var tag in new[] { ExifTag.GPSLatitudeRef, ExifTag.GPSLatitude, ExifTag.GPSLongitudeRef, ExifTag.GPSLongitude,
                                    ExifTag.GPSAltitudeRef, ExifTag.GPSAltitude, ExifTag.GPSVersionID })
            file.Properties.Remove(tag);
        file.Save(path);
    }

    private static void WriteGpsExif(string path, double lat, double lon, DateTime? date)
    {
        var file = ImageFile.FromFile(path);

        if (date.HasValue)
        {
            file.Properties.Set(ExifTag.DateTimeOriginal, date.Value);
            file.Properties.Set(ExifTag.DateTimeDigitized, date.Value);
            file.Properties.Set(ExifTag.DateTime, date.Value);
        }

        file.Properties.Set(ExifTag.GPSLatitudeRef, lat >= 0 ? GPSLatitudeRef.North : GPSLatitudeRef.South);
        file.Properties.Set(ExifTag.GPSLongitudeRef, lon >= 0 ? GPSLongitudeRef.East : GPSLongitudeRef.West);

        var (latD, latM, latS) = ToDms(Math.Abs(lat));
        var (lonD, lonM, lonS) = ToDms(Math.Abs(lon));
        file.Properties.Set(ExifTag.GPSLatitude, latD, latM, latS);
        file.Properties.Set(ExifTag.GPSLongitude, lonD, lonM, lonS);

        file.Save(path);
    }

    private static (float D, float M, float S) ToDms(double value)
    {
        float d = (float)Math.Floor(value);
        double rest = (value - d) * 60.0;
        float m = (float)Math.Floor(rest);
        float s = (float)((rest - m) * 60.0);
        return (d, m, s);
    }
}
