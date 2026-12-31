using System.Globalization;
using System.Text;
using MarkText.Revive.Core.Markdown;

namespace MarkText.Revive.Core.Export.Documents;

/// <summary>Writes .rtf files, which almost every word processor can open. The format has no formulas, so they become pictures.</summary>
internal sealed class RichTextWriter
{
    private readonly DocumentOptions _options;
    private readonly DocumentContent _content;
    private readonly StringBuilder _out = new();
    private readonly List<string> _colors = ["0969DA", "59636E", "D1D9E0", "F6F8FA", "F0F1F2", "FFFF00"];
    private readonly Dictionary<string, string> _marks = [];
    private readonly HashSet<int> _notesShown = [];
    private readonly double _textWidth, _textHeight;

    private RichTextWriter(DocumentContent content, DocumentOptions options)
    {
        (_content, _options) = (content, options);
        var settings = options.Settings;
        var (width, height) = settings.PageInMillimetres;
        _textWidth = Math.Max(20, width - settings.PageMarginLeft - settings.PageMarginRight) * 1440 / 25.4;
        _textHeight = Math.Max(20, height - settings.PageMarginTop - settings.PageMarginBottom) * 1440 / 25.4;
    }

    public static byte[] Write(DocumentContent content, DocumentOptions options) => new RichTextWriter(content, options).Run();

    /// <param name="Indent">In twentieths of a point.</param>
    private sealed record Place(int Indent = 0, string? Bar = null, bool IsTight = false, string Look = "", string Mark = "", string Table = "");

    private int Color(string hex)
    {
        int at = _colors.IndexOf(hex);
        if (at >= 0) return at + 1;
        _colors.Add(hex);
        return _colors.Count;
    }

    private static void Escape(StringBuilder w, string text)
    {
        foreach (char c in text)
        {
            if (c is '\\' or '{' or '}') w.Append('\\').Append(c);
            else if (c == '\t') w.Append("\\tab ");
            else if (c == '\n') w.Append("\\line ");
            else if (c == '\u00A0') w.Append("\\~");
            else if (c is >= ' ' and < '\u0080') w.Append(c);
            else w.Append(CultureInfo.InvariantCulture, $"\\u{(short)c}?");
        }
    }

    private static string Escape(string text)
    {
        var w = new StringBuilder();
        Escape(w, text);
        return w.ToString();
    }

    private void Paragraph(string content, Place place, string style = "", ColumnAlignment alignment = ColumnAlignment.None, int after = 140)
    {
        _out.Append("{\\pard").Append(place.Table).Append(style);
        if (place.Bar is { } bar) _out.Append($"\\brdrl\\brdrs\\brdrw45\\brsp140\\brdrcf{Color(bar)}");
        _out.Append(CultureInfo.InvariantCulture, $"\\li{place.Indent}\\sa{(place.IsTight ? 40 : after)}\\sl288\\slmult1");
        if (place.Mark.Length > 0) _out.Append("\\fi-360\\tx").Append(place.Indent);
        _out.Append(alignment switch { ColumnAlignment.Center => "\\qc", ColumnAlignment.Right => "\\qr", _ => "\\ql" });
        _out.Append(place.Look).Append(' ');
        if (place.Mark.Length > 0) _out.Append(Escape(place.Mark)).Append("\\tab ");
        _out.Append(content).Append("\\par}\n");
    }

    private void Blocks(IEnumerable<DocBlock> blocks, Place place)
    {
        foreach (var block in blocks)
        {
            Block(block, place);
            place = place with { Mark = "" };
        }
    }

    private void Block(DocBlock block, Place place)
    {
        int room = (int)_textWidth - place.Indent;
        if (place.Mark.Length > 0 && block is QuoteBlock or ListTextBlock or TableBlock or CodeTextBlock or RuleBlock)
        {
            Paragraph("", place);
            place = place with { Mark = "" };
        }
        switch (block)
        {
            case ParagraphBlock paragraph:
                Paragraph(Inlines(paragraph.Content, room), place, alignment: paragraph.Alignment);
                break;
            case HeadingBlock heading:
                int[] sizes = [40, 32, 27, 23, 21, 20];
                Paragraph(Marked(heading.Id, Inlines(heading.Content, room)), place with { IsTight = false, Look = $"\\b\\fs{sizes[heading.Level - 1]}" }, $"\\s{heading.Level}\\outlinelevel{heading.Level - 1}\\keepn\\sb240", heading.Alignment, 120);
                break;
            case CodeTextBlock code:
                var w = new StringBuilder();
                bool isFirst = true;
                foreach (var line in Markup.Lines(code))
                {
                    if (!isFirst) w.Append("\\line ");
                    isFirst = false;
                    foreach (var (text, color) in line)
                    {
                        if (color is null) Escape(w, text);
                        else
                        {
                            w.Append($"{{\\cf{Color(color)} ");
                            Escape(w, text);
                            w.Append('}');
                        }
                    }
                }
                Paragraph(w.ToString(), place with { Bar = null, IsTight = false, Look = "\\f1\\fs18" }, $"\\sb100\\cbpat{Color("F6F8FA")}", after: 200);
                break;
            case QuoteBlock quote:
                var inside = place with { Indent = place.Indent + 260, Bar = quote.Alert is { } alert ? DocText.AlertColor(alert) : "D1D9E0", IsTight = false, Look = $"\\cf{Color("59636E")}" };
                if (quote.Alert is { } title) Paragraph($"{{\\b\\cf{Color(inside.Bar)} {Escape(title)}}}", inside);
                Blocks(quote.Content, inside);
                break;
            case ListTextBlock list:
                for (int i = 0; i < list.Items.Count; i++)
                {
                    var item = list.Items[i];
                    string mark = item.Task switch { TaskState.Checked => "☑", TaskState.Unchecked => "☐", _ => list.MarkerOf(i) };
                    var its = place with { Indent = place.Indent + 420, IsTight = !list.IsLoose && (i < list.Items.Count - 1 || place.Indent > 0), Mark = mark, Bar = null };
                    if (item.Content.Count == 0) Paragraph("", its);
                    else Blocks(item.Content, its);
                }
                break;
            case TableBlock table:
                Table(table, place);
                break;
            case RuleBlock:
                Paragraph("", place with { IsTight = false }, $"\\brdrb\\brdrs\\brdrw15\\brdrcf{Color("D1D9E0")}\\fs8", after: 240);
                break;
            case FormulaBlock { Formula: var formula }:
                Paragraph(Formula(formula, room), place, alignment: ColumnAlignment.Center);
                break;
            case ContentsBlock { Headings: { Count: > 0 } headings }:
                Paragraph(Escape(_options.ContentsTitle), place with { Look = "\\b\\fs24" }, after: 100);
                int top = headings.Min(static h => h.Level);
                foreach (var heading in headings) Paragraph(Field($"HYPERLINK \\\\l \"{Mark(heading.Slug)}\"", Escape(heading.Text)), place with { Indent = place.Indent + (heading.Level - top) * 240, IsTight = !ReferenceEquals(heading, headings[^1]) });
                break;
        }
    }

    private void Table(TableBlock table, Place place)
    {
        double room = _textWidth - place.Indent;
        bool isWide = table.IsWide(room / 110);
        double width = isWide ? room : Math.Min(room, table.Rows.Max(static r => r.Where(static c => c.Columns == 1).Sum(static c => DocText.WidthOf(c.Content) + 3)) * 130);
        var shares = table.Shares();
        string line = $"\\brdrs\\brdrw10\\brdrcf{Color("D1D9E0")}";
        for (int r = 0; r < table.Rows.Count; r++)
        {
            var row = table.Rows[r];
            _out.Append(CultureInfo.InvariantCulture, $"{{\\trowd\\trgaph90\\trleft{place.Indent}\\trkeep{(r < table.HeaderRows ? "\\trhdr" : "")}");
            double right = place.Indent;
            var shown = new List<(TableCell Cell, double Width)>();
            for (int i = 0; i < row.Length;)
            {
                var cell = row[i];
                // A place that is covered from above belongs to a cell of the same width in a row before.
                int columns = cell.Columns;
                bool isBelow = false;
                if (cell.IsCovered)
                    for (int up = r - 1; up >= 0; up--)
                        if (table.Rows[up][i] is { IsCovered: false } owner)
                        {
                            if (up + owner.Rows > r) (isBelow, columns) = (true, owner.Columns);
                            break;
                        }
                double share = shares.Skip(i).Take(columns).Sum() * width;
                right += share;
                _out.Append(isBelow ? "\\clvmrg" : cell.Rows > 1 ? "\\clvmgf" : "").Append($"\\clbrdrt{line}\\clbrdrl{line}\\clbrdrb{line}\\clbrdrr{line}");
                if (cell.IsHeader) _out.Append($"\\clcbpat{Color("F6F8FA")}");
                _out.Append(CultureInfo.InvariantCulture, $"\\cellx{(int)right}");
                shown.Add((cell, share));
                i += columns;
            }
            _out.Append('\n');
            foreach (var (cell, share) in shown)
                _out.Append($"\\pard\\intbl\\sb40\\sa40{(cell.Alignment switch { ColumnAlignment.Center => "\\qc", ColumnAlignment.Right => "\\qr", _ => "\\ql" })}{{{(cell.IsHeader ? "\\b" : "")} {Inlines(cell.Content, share - 180)}}}\\cell\n");
            _out.Append("\\row}\n");
        }
        _out.Append("{\\pard\\sa0\\sl-160\\slmult0\\par}\n");
    }

    // ---- Text --------------------------------------------------------------------------------------------------

    private string Mark(string id)
    {
        if (!_marks.TryGetValue(id, out string? mark)) _marks[id] = mark = $"section_{_marks.Count + 1}";
        return mark;
    }

    private string Marked(string id, string content) => id.Length == 0 ? content : $"{{\\*\\bkmkstart {Mark(id)}}}{content}{{\\*\\bkmkend {Mark(id)}}}";

    private string Field(string instruction, string shown) => $"{{\\field{{\\*\\fldinst{{{instruction}}}}}{{\\fldrslt{{\\ul\\cf{Color("0969DA")} {shown}}}}}}}";

    private string Inlines(List<DocInline> content, double room)
    {
        var w = new StringBuilder();
        Inlines(w, content, Math.Max(300, room), false);
        return w.ToString();
    }

    private void Inlines(StringBuilder w, List<DocInline> content, double room, bool isLink)
    {
        foreach (var inline in content)
        {
            switch (inline)
            {
                case TextInline text:
                    Escape(w, text.Text);
                    break;
                case BreakInline:
                    w.Append("\\line ");
                    break;
                case SpanInline span:
                    w.Append('{');
                    if (span.Look.HasFlag(TextLook.Bold)) w.Append("\\b");
                    if (span.Look.HasFlag(TextLook.Italic)) w.Append("\\i");
                    if (span.Look.HasFlag(TextLook.Strike)) w.Append("\\strike");
                    if (span.Look.HasFlag(TextLook.Underline)) w.Append("\\ul");
                    if (span.Look.HasFlag(TextLook.Super)) w.Append("\\super");
                    if (span.Look.HasFlag(TextLook.Sub)) w.Append("\\sub");
                    if (span.Look.HasFlag(TextLook.Small)) w.Append("\\fs17");
                    if (span.Look.HasFlag(TextLook.Code) || span.Look.HasFlag(TextLook.Keyboard)) w.Append($"\\f1\\fs19\\chshdng0\\chcbpat{Color("F0F1F2")}");
                    if (span.Color is { } color) w.Append($"\\cf{Color(color)}");
                    if (span.Background is not null || span.Look.HasFlag(TextLook.Highlight)) w.Append($"\\chshdng0\\chcbpat{Color(span.Background ?? "FFFF00")}\\highlight{Color(span.Background ?? "FFFF00")}");
                    w.Append(' ');
                    Inlines(w, span.Content, room, isLink);
                    w.Append('}');
                    break;
                case LinkInline link:
                    var inner = new StringBuilder();
                    Inlines(inner, link.Content, room, true);
                    string? target = isLink ? null : link.Url[0] == '#' ? $"HYPERLINK \\\\l \"{Mark(Uri.UnescapeDataString(link.Url[1..]))}\"" : Markup.Address(link.Url) is { } address ? $"HYPERLINK \"{Escape(address)}\"" : null;
                    w.Append(target is null ? inner.ToString() : Field(target, inner.ToString()));
                    break;
                case ImageInline { File: { } file } image:
                    var (width, height) = image.SizeIn(room / 15, _textHeight * 0.9 / 15);
                    w.Append(Picture(file, width, height));
                    break;
                case ImageInline image:
                    w.Append($"{{\\cf{Color("59636E")} ");
                    Escape(w, $"[{(image.Alt.Length > 0 ? image.Alt : image.Url.Length > 200 ? "…" : image.Url)}]");
                    w.Append('}');
                    break;
                case FormulaInline formula:
                    w.Append(Formula(formula, room));
                    break;
                case NoteInline note when _notesShown.Add(note.Index):
                    w.Append("{\\super\\chftn}{\\footnote\\pard\\plain\\f0\\fs18 {\\super\\chftn} ");
                    int start = _out.Length;
                    Blocks(_content.Notes[note.Index], new Place(IsTight: true, Look: "\\fs18"));
                    w.Append(_out, start, _out.Length - start).Append('}');
                    _out.Length = start;
                    break;
                case NoteInline note:
                    w.Append(CultureInfo.InvariantCulture, $"{{\\super {note.Index + 1}}}");
                    break;
            }
        }
    }

    private string Formula(FormulaInline formula, double room)
    {
        if (formula.MathMl is null || _options.Formula?.Invoke(formula.Source, formula.IsDisplay, formula.Number) is not { } drawn) return $"{{\\f1\\fs19 {Escape(formula.Source)}}}";
        double scale = Math.Min(1, room / 15 / drawn.Width);
        // LibreOffice would make a picture small that is moved down to the line, so it stands on it.
        return Picture(drawn, drawn.Width * scale, drawn.Height * scale);
    }

    private static string Picture(PictureFile file, double width, double height)
    {
        var w = new StringBuilder(file.Bytes.Length * 2 + 100);
        w.Append(CultureInfo.InvariantCulture, $"{{\\pict{(file.Extension == ".jpg" ? "\\jpegblip" : "\\pngblip")}\\picw{(int)Math.Round(file.Width * 26.46)}\\pich{(int)Math.Round(file.Height * 26.46)}\\picwgoal{(int)(width * 15)}\\pichgoal{(int)(height * 15)}\n");
        for (int at = 0; at < file.Bytes.Length; at += 64) w.Append(Convert.ToHexStringLower(file.Bytes, at, Math.Min(64, file.Bytes.Length - at))).Append('\n');
        return w.Append('}').ToString();
    }

    private byte[] Run()
    {
        Blocks(_content.Blocks, new Place());
        var settings = _options.Settings;
        var (width, height) = settings.PageInMillimetres;
        static int Twips(double millimetres) => (int)Math.Round(Math.Max(0, millimetres) * 1440 / 25.4);
        var w = new StringBuilder("{\\rtf1\\ansi\\ansicpg1252\\deff0\\uc1{\\fonttbl{\\f0\\fswiss\\fcharset0 Segoe UI;}{\\f1\\fmodern\\fcharset0 Consolas;}{\\f2\\fnil\\fcharset134 Microsoft YaHei;}}\n{\\colortbl;");
        foreach (string color in _colors) w.Append(CultureInfo.InvariantCulture, $"\\red{Convert.ToInt32(color[..2], 16)}\\green{Convert.ToInt32(color[2..4], 16)}\\blue{Convert.ToInt32(color[4..], 16)};");
        w.Append("}\n{\\stylesheet{\\s0\\f0\\fs21 Normal;}");
        for (int i = 1; i <= 6; i++) w.Append(CultureInfo.InvariantCulture, $"{{\\s{i}\\sbasedon0\\snext0\\outlinelevel{i - 1}\\b heading {i};}}");
        w.Append($"}}\n{{\\info{{\\title {Escape(_options.Title)}}}}}\n");
        w.Append(CultureInfo.InvariantCulture, $"\\paperw{Twips(width)}\\paperh{Twips(height)}\\margl{Twips(settings.PageMarginLeft)}\\margr{Twips(settings.PageMarginRight)}\\margt{Twips(settings.PageMarginTop)}\\margb{Twips(settings.PageMarginBottom)}{(settings.IsLandscape ? "\\landscape" : "")}\\deflang{(_options.Language.StartsWith("zh", StringComparison.Ordinal) ? 2052 : 1033)}\\f0\\fs21\n");
        return Encoding.ASCII.GetBytes(w.Append(_out).Append('}').ToString());
    }
}
