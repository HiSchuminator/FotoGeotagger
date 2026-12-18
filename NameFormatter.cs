using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace FotoGeotagger;

public static class NameFormatter
{
    // Reihenfolge wichtig: HHMMSS muss vor MM erkannt werden.
    private static readonly Regex Tokens = new("YYYY|HHMMSS|MM|DD|XXX|Bundesland|Ort|Original|Unterordner", RegexOptions.Compiled);

    public static string Format(string pattern, DateTime date, string state, string place, int number, string original = "", string sub = "")
    {
        string result = Tokens.Replace(pattern, m => m.Value switch
        {
            "YYYY" => date.ToString("yyyy"),
            "HHMMSS" => date.ToString("HHmmss"),
            "MM" => date.ToString("MM"),
            "DD" => date.ToString("dd"),
            "XXX" => number < 0 ? "XXX" : number.ToString("000"),
            "Bundesland" => Clean(state),
            "Ort" => Clean(place),
            "Original" => original,
            "Unterordner" => sub.Replace('\\', '-').Replace('/', '-'),
            _ => m.Value
        });

        foreach (char c in Path.GetInvalidFileNameChars())
            result = result.Replace(c.ToString(), "");
        return result;
    }

    // Ordnerstruktur im Zielordner, z. B. "YYYY/MM" oder "Bundesland/Ort". Leer oder "/" = direkt im Zielordner.
    public static string FormatFolder(string pattern, DateTime date, string state, string place, string original = "", string sub = "")
    {
        var parts = new List<string>();
        foreach (var seg in (pattern ?? "").Split('/', '\\'))
        {
            string t = seg.Replace("XXX", "").Replace("HHMMSS", date.ToString("HHmmss")).Trim();
            if (t.Length == 0) continue;
            if (t == "Unterordner")
            {
                foreach (var sp in sub.Split('/', '\\'))
                {
                    string c = sp.Trim().Trim('.');
                    foreach (char ic in Path.GetInvalidFileNameChars()) c = c.Replace(ic.ToString(), "");
                    if (c.Length > 0) parts.Add(c);
                }
                continue;
            }
            string f = Format(t, date, state, place, 0, original, sub).Trim().Trim('.');
            if (f.Length > 0) parts.Add(f);
        }
        return Path.Combine(parts.ToArray());
    }

    public static string Clean(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "Unbekannt";

        var sb = new StringBuilder();
        foreach (char c in value.Trim())
        {
            switch (c)
            {
                case 'ä': sb.Append("ae"); break;
                case 'ö': sb.Append("oe"); break;
                case 'ü': sb.Append("ue"); break;
                case 'Ä': sb.Append("Ae"); break;
                case 'Ö': sb.Append("Oe"); break;
                case 'Ü': sb.Append("Ue"); break;
                case 'ß': sb.Append("ss"); break;
                default:
                    if (char.IsWhiteSpace(c)) sb.Append('-');
                    else if (Array.IndexOf(Path.GetInvalidFileNameChars(), c) < 0 && c != '_') sb.Append(c);
                    break;
            }
        }
        string s = Regex.Replace(sb.ToString(), "-{2,}", "-").Trim('-');
        return s.Length == 0 ? "Unbekannt" : s;
    }
}
