using System.Globalization;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace TimeTracker.Core;

public static class OverviewPdf
{
    public static void Write(string path, WorkOverview overview, bool includeNotes)
    {
        // TimeTracker runs on Windows, where Arial is available for embedding.
        GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        using var document = new PdfDocument();
        document.Info.Title = "TimeTracker – Arbeitszeitübersicht";
        using (var layout = new Layout(document, overview, includeNotes))
            layout.Write();
        document.Save(path);
    }

    private sealed class Layout(PdfDocument document, WorkOverview overview, bool includeNotes) : IDisposable
    {
        private const double Margin = 38;
        private const double Start = Margin + 7;
        private const double End = Margin + 85;
        private const double Hours = Margin + 208;
        private const double Notes = Margin + 305;
        private const double LineHeight = 14;
        private readonly XFont _body = new("Arial", 10);
        private readonly XFont _bold = new("Arial", 10, XFontStyleEx.Bold);
        private readonly XFont _title = new("Arial", 18, XFontStyleEx.Bold);
        private readonly XBrush _ink = new XSolidBrush(XColor.FromArgb(31, 42, 55));
        private readonly XBrush _band = new XSolidBrush(XColor.FromArgb(232, 239, 247));
        private readonly XPen _rule = new(XColor.FromArgb(210, 219, 230), 0.5);
        private readonly bool _hasRunningBlock = overview.HasRunningBlock;
        private XGraphics _graphics = null!;
        private double _right, _bottom, _y;

        public void Write()
        {
            NewPage();
            var any = false;
            foreach (var day in overview.Days)
            {
                var hasLegacy = includeNotes && !string.IsNullOrWhiteSpace(day.LegacyNote);
                if (day.Blocks.Count == 0 && !hasLegacy)
                    continue;
                any = true;
                if (_y + 40 > _bottom)
                    NewPage();
                DayHeader(day.Heading);

                foreach (var block in day.Blocks)
                    Block(day, block);
                if (hasLegacy)
                {
                    foreach (var line in Wrap("Alte Tagesnotiz: " + day.LegacyNote, _right - Start - 6))
                    {
                        EnsureLine(day);
                        Text(line, _body, Start);
                        _y += LineHeight;
                    }
                }
                _y += 9;
            }
            if (!any)
                Text("Keine Arbeitsblöcke in diesem Zeitraum.", _body, Start);
        }

        private void NewPage()
        {
            _graphics?.Dispose();
            var page = document.AddPage();
            page.Size = PageSize.A4;
            _graphics = XGraphics.FromPdfPage(page);
            _right = page.Width.Point - Margin;
            _bottom = page.Height.Point - Margin - 11;
            _y = Margin;
            Text("Arbeitszeitübersicht", _title, Margin);
            _y += 25;
            Text(overview.DateRange, _body, Margin);
            _y += 16;
            if (_hasRunningBlock)
            {
                Text($"Laufende Erfassung: Stand {overview.CapturedAt:dd.MM.yyyy HH:mm:ss}", _body, Margin);
                _y += 16;
            }
            _y += 8;
            Text("Start", _bold, Start);
            Text("Ende", _bold, End);
            Text("Industriestunden", _bold, Hours);
            if (includeNotes)
                Text("Notiz", _bold, Notes);
            _y += 16;
            _graphics.DrawLine(_rule, Margin, _y, _right, _y);
            _y += 7;
            _graphics.DrawString($"Seite {document.PageCount}", _body, _ink, new XPoint(Margin, page.Height.Point - Margin + 7));
        }

        private void DayHeader(string heading)
        {
            _graphics.DrawRectangle(_band, Margin, _y, _right - Margin, 21);
            Text(heading, _bold, Start, topPadding: 2);
            _y += 24;
        }

        private void EnsureLine(OverviewDay day)
        {
            if (_y + LineHeight + 3 <= _bottom)
                return;
            NewPage();
            DayHeader(day.Heading + " (Fortsetzung)");
        }

        private void Block(OverviewDay day, OverviewBlock block)
        {
            EnsureLine(day);
            Text(block.Start, _body, Start);
            Text(block.End, _body, End);
            Text(block.IndustrialHours, _body, Hours);
            if (includeNotes)
            {
                foreach (var line in Wrap(block.Note, _right - Notes - 6))
                {
                    EnsureLine(day);
                    Text(line, _body, Notes);
                    _y += LineHeight;
                }
            }
            else
                _y += LineHeight;
            _graphics.DrawLine(_rule, Margin, _y, _right, _y);
            _y += 3;
        }

        private void Text(string value, XFont font, double x, double topPadding = 0) =>
            _graphics.DrawString(value, font, _ink, new XPoint(x, _y + font.Size + topPadding));

        // Wrap on grapheme boundaries, including long unbroken text, and preserve explicit newlines.
        private IEnumerable<string> Wrap(string value, double width)
        {
            foreach (var paragraph in value.ReplaceLineEndings("\n").Split('\n'))
            {
                var text = string.Concat(paragraph.Replace("\t", "    ").Select(c => char.IsControl(c) ? ' ' : c));
                var offsets = StringInfo.ParseCombiningCharacters(text);
                if (offsets.Length == 0)
                    yield return "";
                for (var first = 0; first < offsets.Length;)
                {
                    var last = first + 1;
                    var space = -1;
                    while (last < offsets.Length && _graphics.MeasureString(text[offsets[first]..Offset(last + 1)], _body).Width <= width)
                    {
                        if (last > first && char.IsWhiteSpace(text[offsets[last]]))
                            space = last;
                        last++;
                    }
                    if (last < offsets.Length && space > first)
                        last = space;
                    yield return text[offsets[first]..Offset(last)].TrimEnd();
                    first = last;
                    while (first < offsets.Length && char.IsWhiteSpace(text[offsets[first]]))
                        first++;
                }

                int Offset(int index) => index < offsets.Length ? offsets[index] : text.Length;
            }
        }

        public void Dispose() => _graphics?.Dispose();
    }
}
