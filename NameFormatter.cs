using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace FotoGeotagger;

public static class NameFormatter
{
    // Reihenfolge wichtig: HHMMSS muss vor MM erkannt werden.
    private static readonly Regex Tokens = new("YYYY|HHMMSS|MM|DD|XXX|Bundesland|Ort", RegexOptions.Compiled);

    public static string Format(string pattern, DateTime date, string state, string place, int number)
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
            _ => m.Value
        });

        foreach (char c in Path.GetInvalidFileNameChars())
            result = result.Replace(c.ToString(), "");
        return result;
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
