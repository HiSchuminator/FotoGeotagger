using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace FotoGeotagger;

public record PlaceInfo(string State, string City, string Country = "");

// Ermittelt Bundesland und Ort zu Koordinaten (Nominatim/OpenStreetMap), mit Zwischenspeicher
// und höchstens einer Anfrage pro Sekunde (Nutzungsbedingungen des Dienstes).
public static class Geocoder
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly HttpClient Http = CreateClient();
    private static readonly Dictionary<string, PlaceInfo> Cache = new();
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTime _last = DateTime.MinValue;

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("FotoGeotagger/1.0");
        c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("de");
        return c;
    }

    public static async Task<PlaceInfo?> ReverseAsync(double lat, double lon)
    {
        string key = Math.Round(lat, 3).ToString(Inv) + "," + Math.Round(lon, 3).ToString(Inv);
        lock (Cache) { if (Cache.TryGetValue(key, out var hit)) return hit; }

        await Gate.WaitAsync();
        try
        {
            lock (Cache) { if (Cache.TryGetValue(key, out var hit2)) return hit2; }

            var wait = _last.AddMilliseconds(1100) - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait);

            string url = "https://nominatim.openstreetmap.org/reverse?format=jsonv2&accept-language=de&zoom=14&lat=" +
                         lat.ToString("R", Inv) + "&lon=" + lon.ToString("R", Inv);
            using var resp = await Http.GetAsync(url);
            _last = DateTime.UtcNow;
            resp.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            if (!doc.RootElement.TryGetProperty("address", out var a)) return null;

            string Get(string name) =>
                a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

            string city = "";
            foreach (var n in new[] { "city", "town", "village", "municipality", "hamlet", "suburb", "county" })
            {
                city = Get(n);
                if (city.Length > 0) break;
            }
            string state = Get("state");
            if (state.Length == 0) state = Get("region");
            // Stadtstaaten (Berlin, Hamburg, Bremen) haben kein Bundesland-Feld: dann gilt der Ortsname.
            if (state.Length == 0 && Get("ISO3166-2-lvl4").Length > 0) state = city;
            if (state.Length == 0) state = Get("country");

            var info = new PlaceInfo(state, city, Get("country"));
            lock (Cache) { Cache[key] = info; }
            return info;
        }
        catch
        {
            return null;
        }
        finally
        {
            Gate.Release();
        }
    }
}
