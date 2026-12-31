using System.Text;
using System.Text.RegularExpressions;
using MarkText.Revive.Core.Markdown;

namespace MarkText.Revive.Core.Export.Documents;

/// <summary>Writes .rst files for Docutils and Sphinx.</summary>
internal sealed partial class RestructuredWriter
{
    private readonly DocumentOptions _options;
    private readonly DocumentContent _content;
    private readonly LinkedPictures _pictures;
    private readonly Dictionary<string, string> _marks = [];
    private readonly HashSet<string> _headings = [], _roles = [];
    private readonly List<int> _levels = [];
    private readonly StringBuilder _definitions = new();
    private int _images;

    private RestructuredWriter(DocumentContent content, DocumentOptions options) => (_content, _options, _pictures) = (content, options, new LinkedPictures(options));

    public static (byte[], List<(string, byte[])>) Write(DocumentContent content, DocumentOptions options)
    {
        var writer = new RestructuredWriter(content, options);
        return (Encoding.UTF8.GetBytes(writer.Run()), writer._pictures.Files);
    }

    [GeneratedRegex(@"^(?:[-+*•‣⁃](?=\s|$)|\(?(?:\d+|#|[A-Za-z]|[ivxlcdmIVXLCDM]+)[.)](?=\s|$)|\.\.(?=\s|$)|__(?=\s|$)|>>>|:[^:\s]|\||--?[\w-]|/\w|([!-/:-@\[-`{-~])\1{2,}$|=+(?=\s|$))")]
    private static partial Regex LooksLikeBlock();

    // ---- Blocks ------------------------------------------------------------------------------------------------

    private string Blocks(List<DocBlock> blocks, bool isTop = false)
    {
        var parts = new List<string>();
        for (int i = 0; i < blocks.Count; i++)
        {
            var before = i > 0 ? blocks[i - 1] : null;
            // Without a comment in between, these would become part of the list or quote before them.
            if (blocks[i] is ListTextBlock or QuoteBlock { Alert: null } && before is ListTextBlock or QuoteBlock { Alert: null } or FormulaBlock or CodeTextBlock or ContentsBlock) parts.Add("..\n");
            bool isAllowed = isTop && before is not (null or HeadingBlock or RuleBlock) && i < blocks.Count - 1 && blocks[i + 1] is not RuleBlock;
            string text = blocks[i] is RuleBlock ? isAllowed ? "--------------\n" : "" : Block(blocks[i], isTop);
            if (text.Length > 0) parts.Add(text);
        }
        return string.Join('\n', parts);
    }

    private string Block(DocBlock block, bool isTop)
    {
        switch (block)
        {
            case ParagraphBlock { Content: [ImageInline image] } paragraph when Picture(image, null) is { } picture:
                string side = paragraph.Alignment switch { ColumnAlignment.Center => "   :align: center\n", ColumnAlignment.Right => "   :align: right\n", _ => "" };
                return $".. image:: {picture}{side}";
            case ParagraphBlock paragraph:
                return Paragraph(paragraph.Content);
            case HeadingBlock heading:
                string title = Inlines(heading.Content).ReplaceLineEndings(" ");
                if (title.Length == 0) return "";
                if (Lines.Of(heading.Content).First(static l => l.Count > 0) is [TextInline, ..] && LooksLikeBlock().IsMatch(title)) title = "\\" + title;
                string mark = heading.Id.Length > 0 ? $".. _{Mark(heading.Id)}:\n\n" : "";
                if (!isTop) return $"{mark}.. rubric:: {title}\n";
                // The signs have no fixed meaning. A level may not be left out, so only the depth counts.
                while (_levels.Count > 0 && _levels[^1] >= heading.Level) _levels.RemoveAt(_levels.Count - 1);
                _levels.Add(heading.Level);
                return $"{mark}{title}\n{new string("=-~^\"'"[_levels.Count - 1], Math.Max(4, TextColumns.Of(title)))}\n";
            case CodeTextBlock code:
                if (code.Code.Trim().Length == 0) return "";
                return $".. code-block:: {(code.PlainLanguage is { Length: > 0 } language ? language : "text")}\n\n{Lines.Indent(code.Code.Replace("\t", "    ", StringComparison.Ordinal), "   ", "   ")}";
            case QuoteBlock { Alert: { } alert } quote:
                return $".. {alert.ToLowerInvariant()}::\n\n{Lines.Indent(Blocks(quote.Content), "   ", "   ")}";
            case QuoteBlock quote:
                return Lines.Indent(Blocks(quote.Content), "    ", "    ");
            case ListTextBlock list:
                var w = new StringBuilder();
                for (int i = 0; i < list.Items.Count; i++)
                {
                    var item = list.Items[i];
                    string marker = (list.Ordered ? list.MarkerOf(i) : "-") + " ", text = Blocks(item.Content);
                    if (item.Task != TaskState.None) text = (item.Task == TaskState.Checked ? "☑ " : "☐ ") + (item.Content is [ParagraphBlock, ..] ? text : "\n\n" + text);
                    if (i > 0 && (list.IsLoose || item.Content.Count > 1 || list.Items[i - 1].Content.Count > 1)) w.Append('\n');
                    w.Append(Lines.Indent(text, marker, new string(' ', marker.Length)));
                }
                return w.ToString();
            case TableBlock table:
                return Table(table);
            case FormulaBlock { Formula: { MathMl: not null } formula }:
                string source = formula.Source.Trim();
                // Docutils sets formulas with "&" or "\\" as an aligned block of its own accord.
                source = AlignedBlock().Match(source) is { Success: true } match ? match.Groups[2].Value.Trim() : source;
                return $".. math::\n\n{Lines.Indent(source, "   ", "   ")}";
            case FormulaBlock { Formula: var broken }:
                return $"::\n\n{Lines.Indent(broken.Source, "   ", "   ")}";
            case ContentsBlock:
                return $".. contents:: {Escape(_options.ContentsTitle, '\0', '\0')}\n";
            default:
                return "";
        }
    }

    [GeneratedRegex(@"^\\begin\{(align|gather|equation)\*?\}(.*)\\end\{\1\*?\}$", RegexOptions.Singleline)]
    private static partial Regex AlignedBlock();

    private string Paragraph(List<DocInline> content)
    {
        var lines = Lines.Of(content).Select(l => Inlines(l)).ToList();
        while (lines.Count > 1 && lines[0].Length == 0) lines.RemoveAt(0);
        if (lines.Count > 1) return string.Concat(lines.Select(static l => ("| " + l).TrimEnd() + "\n"));
        string text = lines[0];
        if (text.Length == 0) return "";
        // Signs of markup at the beginning are meant.
        bool isText = Lines.Of(content).First(static l => l.Count > 0) is [TextInline, ..];
        return (isText && LooksLikeBlock().IsMatch(text) ? "\\" + text : text) + "\n";
    }

    private string Table(TableBlock table)
    {
        int columns = table.ColumnCount, rows = table.Rows.Count;
        if (columns == 0) return "";
        var texts = new string[rows, columns][];
        var widths = Enumerable.Repeat(3, columns).ToArray();
        var heights = Enumerable.Repeat(1, rows).ToArray();
        // First the cells of a single column and row, then what spans them.
        foreach (bool isSpanning in (bool[])[false, true])
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < columns; c++)
                {
                    var cell = table.Rows[r][c];
                    if (cell.IsCovered || cell.Columns * cell.Rows > 1 != isSpanning) continue;
                    var lines = Paragraph(cell.Content).TrimEnd('\n').Split('\n');
                    texts[r, c] = lines;
                    int width = lines.Max(TextColumns.Of) + 2, has = widths.AsSpan(c, cell.Columns).ToArray().Sum() + cell.Columns - 1;
                    if (width > has) widths[c + cell.Columns - 1] += width - has;
                    int height = heights.AsSpan(r, cell.Rows).ToArray().Sum() + cell.Rows - 1;
                    if (lines.Length > height) heights[r + cell.Rows - 1] += lines.Length - height;
                }
        // Wide characters take two places, the second one stays empty.
        int[] lefts = [0, .. widths.Select((_, i) => widths.Take(i + 1).Sum() + i + 1)], tops = [0, .. heights.Select((_, i) => heights.Take(i + 1).Sum() + i + 1)];
        var grid = new string[tops[^1] + 1, lefts[^1] + 1];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < columns; c++)
            {
                var cell = table.Rows[r][c];
                if (cell.IsCovered) continue;
                int left = lefts[c], right = lefts[c + cell.Columns], top = tops[r], bottom = tops[r + cell.Rows];
                string line = r + cell.Rows == table.HeaderRows && table.HeaderRows < rows ? "=" : "-";
                for (int x = left; x <= right; x++)
                {
                    if (grid[top, x] is null or " ") grid[top, x] = "-";
                    if (grid[bottom, x] is null or " ") grid[bottom, x] = line;
                }
                for (int y = top; y <= bottom; y++) foreach (int x in (int[])[left, right]) if (grid[y, x] != "+") grid[y, x] = y == top || y == bottom ? "+" : "|";
                for (int y = top + 1; y < bottom; y++)
                {
                    string text = y - top - 1 < texts[r, c].Length ? texts[r, c][y - top - 1] : "";
                    int x = left + 1;
                    grid[y, x++] = " ";
                    foreach (var rune in text.EnumerateRunes())
                    {
                        string sign = rune.ToString();
                        int width = TextColumns.Of(rune);
                        if (width == 0) grid[y, x - 1] += sign;
                        else grid[y, x++] = sign;
                        if (width == 2) grid[y, x++] = "";
                    }
                }
            }
        var w = new StringBuilder();
        for (int y = 0; y < grid.GetLength(0); y++)
        {
            for (int x = 0; x < grid.GetLength(1); x++) w.Append(grid[y, x] ?? " ");
            w.Append('\n');
        }
        return w.ToString();
    }

    // ---- Text --------------------------------------------------------------------------------------------------

    private string Mark(string id)
    {
        if (!_marks.TryGetValue(id, out string? mark)) _marks[id] = mark = $"section-{_marks.Count + 1}";
        return mark;
    }

    private static string Escape(string text, char before, char after)
    {
        var w = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i], next = i + 1 < text.Length ? text[i + 1] : after;
            // An underscore only means something at the end of a word.
            if (c is '\\' or '*' or '`' or '|' || c == '_' && !char.IsLetterOrDigit(next) || c == ':' && before == ':') w.Append('\\');
            w.Append(c is '\t' or '\n' ? ' ' : c);
            before = c;
        }
        return w.ToString();
    }

    private readonly record struct Piece(string Text, bool IsMarkup);

    private string Inlines(List<DocInline> content)
    {
        var pieces = new List<Piece>();
        Collect(pieces, content, TextLook.None, null);
        var w = new StringBuilder();
        for (int i = 0; i < pieces.Count; i++)
        {
            string text = pieces[i].Text;
            if (text.Length == 0) continue;
            // Markup has to stand by itself. This separator disappears again.
            if (w.Length > 0 && (pieces[i].IsMarkup || pieces[i - 1].IsMarkup) && !char.IsWhiteSpace(w[^1]) && !char.IsWhiteSpace(text[0])) w.Append("\\ ");
            w.Append(text);
        }
        return w.ToString().Trim();
    }

    private void Collect(List<Piece> into, List<DocInline> content, TextLook look, string? target)
    {
        foreach (var inline in content)
        {
            switch (inline)
            {
                case TextInline text:
                    Text(into, text.Text, look, target);
                    break;
                case BreakInline:
                    into.Add(new(" ", false));
                    break;
                case SpanInline span:
                    Collect(into, span.Content, look | span.Look, target);
                    break;
                case LinkInline link:
                    string? to = target is not null ? target : link.Url[0] != '#' ? Markup.Address(link.Url) : _headings.Contains(Uri.UnescapeDataString(link.Url[1..])) ? Mark(Uri.UnescapeDataString(link.Url[1..])) + "_" : null;
                    if (to is null || link.Content.Exists(static i => i is ImageInline)) Collect(into, link.Content, look, to);
                    else Text(into, DocText.Of(link.Content), look, to);
                    break;
                case ImageInline image when Picture(image, target) is { } picture:
                    string name = $"image-{++_images}";
                    _definitions.Append($".. |{name}| image:: {picture}");
                    into.Add(new($"|{name}|", true));
                    break;
                case ImageInline image:
                    Text(into, $"[{(image.Alt.Length > 0 ? image.Alt : image.Url.Length > 200 ? "…" : image.Url)}]", look, target);
                    break;
                case FormulaInline { MathMl: not null } formula:
                    string source = formula.Source.ReplaceLineEndings(" ").Trim();
                    // A backslash or a backquote at the end would hide the end of the formula.
                    into.Add(source.Contains('`') || source.EndsWith('\\') ? new(Escape(source, ' ', ' '), false) : new($":math:`{source}`", true));
                    break;
                case FormulaInline formula:
                    Text(into, formula.Source, TextLook.Code, null);
                    break;
                case NoteInline note:
                    into.Add(new($"[{note.Index + 1}]_", true));
                    break;
            }
        }
    }

    /// <summary>Markup cannot be nested, so only the most important one of a text is written.</summary>
    private void Text(List<Piece> into, string text, TextLook look, string? target)
    {
        string inner = text.Trim();
        if (inner.Length == 0 || look == TextLook.None && target is null)
        {
            into.Add(new(Escape(text, ' ', ' '), false));
            return;
        }
        if (inner.Length < text.TrimEnd().Length) into.Add(new(" ", false));
        string escaped = Escape(inner, ' ', ' ');
        if (escaped.EndsWith('_') && !escaped.EndsWith("\\_", StringComparison.Ordinal)) escaped = escaped[..^1] + "\\_";
        if (target is not null) into.Add(new($"`{escaped.Replace("<", "\\<", StringComparison.Ordinal)} <{(target.EndsWith('_') && _marks.ContainsValue(target[..^1]) ? target : target.EndsWith('_') ? target[..^1] + "\\_" : target)}>`__", true));
        else if (look.HasFlag(TextLook.Code) || look.HasFlag(TextLook.Keyboard)) into.Add(inner.Contains('`') || inner.EndsWith('\\') ? new($":literal:`{escaped.Replace("\\_", "_", StringComparison.Ordinal)}`", true) : new($"``{inner}``", true));
        else if (look.HasFlag(TextLook.Super)) into.Add(new($":sup:`{escaped}`", true));
        else if (look.HasFlag(TextLook.Sub)) into.Add(new($":sub:`{escaped}`", true));
        else if (look.HasFlag(TextLook.Bold)) into.Add(new($"**{escaped}**", true));
        else if (look.HasFlag(TextLook.Italic)) into.Add(new($"*{escaped}*", true));
        else if (look.HasFlag(TextLook.Strike)) into.Add(new(Role("strike", escaped), true));
        else if (look.HasFlag(TextLook.Underline)) into.Add(new(Role("underline", escaped), true));
        else if (look.HasFlag(TextLook.Highlight)) into.Add(new(Role("highlight-text", escaped), true));
        else into.Add(new(escaped, false));
        if (char.IsWhiteSpace(text[^1])) into.Add(new(" ", false));
        // A space in front belongs in front.
        if (char.IsWhiteSpace(text[0]) && into.Count > 1 && inner.Length == text.TrimEnd().Length) into.Insert(into.Count - (char.IsWhiteSpace(text[^1]) ? 2 : 1), new(" ", false));
    }

    private string Role(string name, string text)
    {
        _roles.Add(name);
        return $":{name}:`{text}`";
    }

    private string? Picture(ImageInline image, string? target)
    {
        if (_pictures.PathOf(image) is not { } path) return null;
        var w = new StringBuilder(path).Append('\n');
        string alt = image.Alt.ReplaceLineEndings(" ").Trim();
        if (alt.Length > 0) w.Append($"   :alt: {Escape(alt, ' ', ' ')}\n");
        if (image.WidthPercent is { } percent) w.Append($"   :width: {Markup.Number(Math.Round(percent))}%\n");
        else if (image.Width is { } width) w.Append($"   :width: {Markup.Number(Math.Round(width))}px\n");
        else if (image.Height is { } height) w.Append($"   :height: {Markup.Number(Math.Round(height))}px\n");
        if (target is not null) w.Append($"   :target: {target}\n");
        return w.ToString();
    }

    private string Run()
    {
        foreach (var heading in DocText.Headings(_content.Blocks)) if (DocText.Of(heading.Content).Trim().Length > 0) _headings.Add(heading.Id);
        string body = Blocks(_content.Blocks, isTop: true);
        var w = new StringBuilder();
        for (int i = 0; i < _content.Notes.Count; i++) w.Append('\n').Append(Lines.Indent(Blocks(_content.Notes[i]), $".. [{i + 1}] ", "   "));
        var head = string.Concat(_roles.Order(StringComparer.Ordinal).Select(static r => $".. role:: {r}\n"));
        return $"{head}{(head.Length > 0 ? "\n" : "")}{body}{w}{(_definitions.Length > 0 ? "\n" + _definitions : "")}";
    }
}
