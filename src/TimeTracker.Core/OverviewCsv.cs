using System.Globalization;
using System.Text;

namespace TimeTracker.Core;

public static class OverviewCsv
{
    public static void Write(string path, WorkOverview overview, bool includeNotes)
    {
        using var output = new StreamWriter(path, false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        output.WriteLine("Datum;Start;Ende;Industriestunden" + (includeNotes ? ";Notiz;Alte Tagesnotiz" : ""));
        foreach (var day in overview.Days)
        {
            var date = day.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var legacy = day.LegacyNote;
            foreach (var block in day.Blocks)
            {
                output.Write($"{date};{block.Start};{block.End};{block.IndustrialHours}");
                if (includeNotes)
                    output.Write($";{QuoteNote(block.Note)};{QuoteNote(legacy)}");
                output.WriteLine();
                legacy = "";
            }
            if (includeNotes && day.Blocks.Count == 0 && !string.IsNullOrWhiteSpace(legacy))
                output.WriteLine($"{date};;;;\"\";{QuoteNote(legacy)}");
        }
    }

    private static string QuoteNote(string text)
    {
        // Quoting alone doesn't stop spreadsheets from interpreting notes as formulas.
        var trimmed = text.TrimStart();
        if (text.StartsWith('\t') || text.StartsWith('\r') || text.StartsWith('\n') ||
            (trimmed.Length != 0 && "=+-@".Contains(trimmed[0])))
            text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
