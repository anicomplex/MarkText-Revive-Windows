using System.Globalization;
using System.Text;
using MarkText.Revive.Core.Html;
using MarkText.Revive.Core.Markdown;
using MarkText.Revive.Core.Mathematics;
using MarkText.Revive.Core.Text;

namespace MarkText.Revive.Core.Export.Documents;

/// <summary>
/// Brings a document into the form that all writers start from. It goes by way of HTML, so that tags in the text mean
/// the same here as everywhere else.
/// </summary>
internal sealed class DocumentReader
{
    private const string FormulaTag = "md-formula", CodeTag = "md-code";
    private readonly DocumentOptions _options;
    private readonly List<FormulaInline> _formulas = [];
    private readonly List<(string Language, string Code)> _codes = [];
    private readonly List<List<DocBlock>> _notes = [];
    private readonly Dictionary<string, int> _noteIds = [];
    private readonly Dictionary<string, PictureFile?> _pictures = [];
    private List<Heading> _outline = [];

    private DocumentReader(DocumentOptions options) => _options = options;

    public static DocumentContent Read(Rope text, DocumentOptions options) => new DocumentReader(options).Run(text);

    private DocumentContent Run(Rope text)
    {
        var blocks = BlockParser.ParseAll(text, _options.Syntax);
        EquationLabels? labels = null;
        int equation = 1;
        string html = HtmlRenderer.Render(text, blocks, _options.Syntax, new HtmlRenderOptions
        {
            HeadingIds = true, Sanitize = true, SoftBreakAsSpace = _options.SoftBreakAsSpace, BreaksEverywhere = true,
            Math = (source, isDisplay) =>
            {
                var formula = Formula.Parse(source, isDisplay);
                if (formula.Error is null && EquationLabels.ReferencesIn(source).Length > 0) formula.Resolve(labels ??= new EquationLabels(text, blocks, _options.Syntax));
                _formulas.Add(new FormulaInline(source.Trim(), isDisplay, formula.Error is null ? formula.ToMathML(equation) : null, equation));
                equation += formula.Error is null ? formula.NumberCount : 0;
                return $"<{FormulaTag} n=\"{_formulas.Count - 1}\"></{FormulaTag}>";
            },
            CodeBlock = (language, code) =>
            {
                _codes.Add((language, code));
                return $"<{CodeTag} n=\"{_codes.Count - 1}\"></{CodeTag}>";
            },
            ImageSource = static url => url, LinkTarget = static url => url,
        });
        _outline = MarkdownDocument.Outline(text, blocks, _options.Syntax);
        var root = HtmlNode.Parse(html);

        // The notes come last, but they are needed for the places that refer to them.
        var section = root.Children.Find(static n => n.Name == "section" && n.HasClass("footnotes"));
        var items = section?.Children.Find(static n => n.Name == "ol")?.Children.FindAll(static n => n.Name == "li") ?? [];
        for (int i = 0; i < items.Count; i++) _noteIds[items[i]["id"] ?? ""] = i;
        if (section is not null) root.Children.Remove(section);
        foreach (var item in items)
        {
            item.Children.RemoveAll(static n => n.HasClass("footnote-backref"));
            _notes.Add(Blocks(item, ColumnAlignment.None));
        }
        return new DocumentContent(Blocks(root, ColumnAlignment.None), _notes);
    }

    // ---- Blocks ------------------------------------------------------------------------------------------------

    /// <summary>Formulas are only drawn large when nothing else is in their paragraph.</summary>
    private bool HoldsBlocks(HtmlNode node) => node.IsBlock || node.Name == CodeTag || FormulaOf(node) is { IsDisplay: true } || node.Children.Exists(HoldsBlocks);

    private FormulaInline? FormulaOf(HtmlNode node) => node.Name == FormulaTag && int.TryParse(node["n"], CultureInfo.InvariantCulture, out int n) && n >= 0 && n < _formulas.Count ? _formulas[n] : null;

    private List<DocBlock> Blocks(HtmlNode parent, ColumnAlignment alignment)
    {
        var result = new List<DocBlock>();
        var line = new List<HtmlNode>();
        foreach (var child in parent.Children)
        {
            if (HoldsBlocks(child))
            {
                Flush();
                Block(child, AlignmentOf(child) ?? alignment, result);
            }
            else line.Add(child);
        }
        Flush();
        return result;

        void Flush()
        {
            if (line.Count > 0) AddText(line, alignment, result);
            line = [];
        }
    }

    private void AddText(List<HtmlNode> nodes, ColumnAlignment alignment, List<DocBlock> into)
    {
        var content = Inlines(nodes);
        if (content.Count == 0) return;
        if (content is [TextInline { Text: var text }] && text.Trim().Equals("[TOC]", StringComparison.OrdinalIgnoreCase)) into.Add(new ContentsBlock(_outline));
        else if (content.TrueForAll(static i => i is FormulaInline { IsDisplay: true } or BreakInline or TextInline { Text: " " })) into.AddRange(content.OfType<FormulaInline>().Select(static f => new FormulaBlock(f)));
        else into.Add(new ParagraphBlock(content, alignment));
    }

    private static ColumnAlignment? AlignmentOf(HtmlNode node) => (node.Style("text-align") ?? node["align"]?.ToLowerInvariant() ?? (node.Name == "center" ? "center" : null)) switch
    {
        "left" or "start" => ColumnAlignment.Left, "center" => ColumnAlignment.Center, "right" or "end" => ColumnAlignment.Right, _ => null,
    };

    private void Block(HtmlNode node, ColumnAlignment alignment, List<DocBlock> into)
    {
        switch (node.Name)
        {
            case ['h', >= '1' and <= '6']:
                var title = Inlines(node.Children);
                title.RemoveAll(static i => i is BreakInline);
                if (title.Count > 0) into.Add(new HeadingBlock(node.Name[1] - '0', title, node["id"] ?? "", alignment));
                break;
            case "p":
                AddText(node.Children, alignment, into);
                break;
            case "hr":
                into.Add(new RuleBlock());
                break;
            case CodeTag when Entry(_codes, node) is { } code:
                if (_options.Diagram?.Invoke(code.Language, code.Code) is { } drawn) into.Add(new ParagraphBlock([new ImageInline("", code.Language, drawn)], ColumnAlignment.Center));
                else into.Add(new CodeTextBlock(Clean(code.Code), code.Language));
                break;
            case FormulaTag when FormulaOf(node) is { } formula:
                into.Add(new FormulaBlock(formula));
                break;
            case "pre":
                into.Add(new CodeTextBlock(Clean(node.InnerText.Trim('\n')), ""));
                break;
            case "blockquote":
                into.Add(new QuoteBlock(Blocks(node, alignment)));
                break;
            case "div" when node.HasClass("markdown-alert") && node.Children.Find(static c => c.HasClass("markdown-alert-title")) is { } name:
                node.Children.Remove(name);
                into.Add(new QuoteBlock(Blocks(node, alignment), name.InnerText));
                break;
            case "ul" or "ol":
                into.Add(List(node));
                break;
            case "table":
                Table(node, into);
                break;
            case "dt" or "summary":
                if (Inlines(node.Children) is { Count: > 0 } term) into.Add(new ParagraphBlock([new SpanInline(TextLook.Bold, term)], alignment));
                break;
            case "dd":
                into.Add(new QuoteBlock(Blocks(node, alignment)));
                break;
            default:
                into.AddRange(Blocks(node, alignment));
                break;
        }
    }

    private static T? Entry<T>(List<T> list, HtmlNode node) where T : struct => int.TryParse(node["n"], CultureInfo.InvariantCulture, out int n) && n >= 0 && n < list.Count ? list[n] : null;

    private ListTextBlock List(HtmlNode node)
    {
        var items = new List<ListItemBlock>();
        bool isLoose = false;
        foreach (var child in node.Children)
        {
            if (child.Name != "li")
            {
                // Lists directly inside of lists are wrong, but common.
                if (child.IsBlock && items.Count > 0) Block(child, ColumnAlignment.None, items[^1].Content);
                continue;
            }
            isLoose |= child.Children.Exists(static c => c.Name == "p");
            var box = child.Children.Find(static c => c.Name == "input") ?? child.Children.Find(static c => c.Name == "p")?.Children.Find(static c => c.Name == "input");
            var task = box is null || box["type"] != "checkbox" ? TaskState.None : box["checked"] is null ? TaskState.Unchecked : TaskState.Checked;
            items.Add(new ListItemBlock(Blocks(child, ColumnAlignment.None), task));
        }
        var style = node["type"] switch { "a" => ListStyle.LowerAlpha, "A" => ListStyle.UpperAlpha, "i" => ListStyle.LowerRoman, "I" => ListStyle.UpperRoman, _ => ListStyle.Decimal };
        string classes = node["class"] ?? "";
        char delimiter = classes.EndsWith("-parens", StringComparison.Ordinal) ? '(' : classes.EndsWith("-paren", StringComparison.Ordinal) ? ')' : '.';
        return new ListTextBlock(node.Name == "ol", int.TryParse(node["start"], CultureInfo.InvariantCulture, out int start) ? Math.Clamp(start, 0, 999_999_999) : 1, style, delimiter, isLoose, items);
    }

    private void Table(HtmlNode node, List<DocBlock> into)
    {
        const int MostColumns = 63, MostRows = 100_000;
        var rows = new List<HtmlNode>();
        Collect(node);
        if (node.Children.Find(static c => c.Name == "caption") is { } caption) AddText(caption.Children, ColumnAlignment.Center, into);
        var grid = new List<Dictionary<int, TableCell>>();
        for (int r = 0; r < rows.Count; r++)
        {
            while (grid.Count <= r) grid.Add([]);
            int at = 0;
            foreach (var cell in rows[r].Children)
            {
                if (cell.Name is not ("td" or "th")) continue;
                while (grid[r].ContainsKey(at)) at++;
                if (at >= MostColumns) break;
                int columns = Math.Clamp(Span(cell["colspan"]), 1, MostColumns - at), down = Math.Clamp(Span(cell["rowspan"]), 1, rows.Count - r);
                for (int i = 1; i < columns; i++) if (grid[r].ContainsKey(at + i)) columns = i;
                bool isHeader = cell.Name == "th";
                var alignment = AlignmentOf(cell) ?? AlignmentOf(rows[r]) ?? ColumnAlignment.None;
                grid[r][at] = new TableCell(CellContent(cell), alignment, isHeader, columns, down);
                for (int y = 0; y < down; y++)
                {
                    while (grid.Count <= r + y) grid.Add([]);
                    for (int x = 0; x < columns; x++) if (x + y > 0) grid[r + y][at + x] = new TableCell([], alignment, isHeader, IsCovered: true);
                }
                at += columns;
            }
        }
        int width = grid.Count == 0 ? 0 : grid.Max(static r => r.Count == 0 ? 0 : r.Keys.Max() + 1);
        if (width == 0) return;
        var filled = grid.ConvertAll(row => Enumerable.Range(0, width).Select(i => row.GetValueOrDefault(i) ?? new TableCell([], ColumnAlignment.None)).ToArray());
        int header = 0;
        while (header < filled.Count && filled[header].All(static c => c.IsHeader)) header++;
        into.Add(new TableBlock(filled, header));

        void Collect(HtmlNode parent)
        {
            foreach (var child in parent.Children)
            {
                if (child.Name == "tr" && rows.Count < MostRows) rows.Add(child);
                else if (child.Name is "thead" or "tbody" or "tfoot") Collect(child);
            }
        }

        static int Span(string? value) => int.TryParse(value, CultureInfo.InvariantCulture, out int n) ? n : 1;
    }

    /// <summary>A cell holds one paragraph in most of the formats. Blocks in it become lines.</summary>
    private List<DocInline> CellContent(HtmlNode cell)
    {
        if (!cell.Children.Exists(HoldsBlocks)) return Inlines(cell.Children);
        var result = new List<DocInline>();
        Add(Blocks(cell, ColumnAlignment.None), "");
        return result;

        void Add(List<DocBlock> blocks, string mark)
        {
            foreach (var block in blocks)
            {
                if (block is ListTextBlock list)
                {
                    for (int i = 0; i < list.Items.Count; i++) Add(list.Items[i].Content, list.MarkerOf(i) + " ");
                    continue;
                }
                List<DocInline> content = block switch
                {
                    ParagraphBlock p => p.Content,
                    HeadingBlock h => [new SpanInline(TextLook.Bold, h.Content)],
                    FormulaBlock f => [f.Formula with { IsDisplay = false }],
                    CodeTextBlock c => [.. c.Code.Split('\n').SelectMany(static l => new DocInline[] { new BreakInline(), new SpanInline(TextLook.Code, [new TextInline(l)]) }).Skip(1)],
                    TableBlock t => [.. t.Rows.SelectMany(static r => r.SelectMany(static c => c.Content.Append(new TextInline(" "))).Prepend(new BreakInline())).Skip(1)],
                    _ => [],
                };
                if (block is QuoteBlock quote) Add(quote.Content, mark);
                if (content.Count == 0) continue;
                if (result.Count > 0) result.Add(new BreakInline());
                if (mark.Length > 0) result.Add(new TextInline(mark));
                result.AddRange(content);
                mark = "";
            }
        }
    }

    // ---- Inlines -----------------------------------------------------------------------------------------------

    private List<DocInline> Inlines(List<HtmlNode> nodes)
    {
        var collector = new Collector();
        foreach (var node in nodes) Inline(node, collector);
        return collector.Finish();
    }

    /// <summary>Puts white space together the way browsers do, across the borders of tags.</summary>
    private sealed class Collector
    {
        private readonly Stack<(List<DocInline> Content, Func<List<DocInline>, DocInline?> Close)> _open = new([([], static _ => null)]);
        private readonly StringBuilder _text = new();
        private bool _needsSpace, _hasText;

        public void Text(string text)
        {
            foreach (char c in text)
            {
                if (c is ' ' or '\t' or '\n' or '\r' or '\f')
                {
                    _needsSpace = _hasText;
                    continue;
                }
                if (_needsSpace) _text.Append(' ');
                _needsSpace = false;
                _hasText = true;
                _text.Append(c);
            }
        }

        private void EndText()
        {
            if (_text.Length == 0) return;
            _open.Peek().Content.Add(new TextInline(_text.ToString()));
            _text.Clear();
        }

        public void Add(DocInline inline)
        {
            if (inline is BreakInline) _needsSpace = false;
            if (_needsSpace) _text.Append(' ');
            _needsSpace = false;
            EndText();
            _open.Peek().Content.Add(inline);
            _hasText = inline is not BreakInline;
        }

        public void Open(Func<List<DocInline>, DocInline?> close)
        {
            // A blank in front of a word in bold is not bold itself.
            if (_needsSpace) _text.Append(' ');
            _needsSpace = false;
            EndText();
            _open.Push(([], close));
        }

        public void Close()
        {
            EndText();
            var (content, close) = _open.Pop();
            if (content.Count > 0 && close(content) is { } inline) _open.Peek().Content.Add(inline);
        }

        public List<DocInline> Finish()
        {
            EndText();
            var content = _open.Peek().Content;
            while (content.Count > 0 && content[^1] is BreakInline) content.RemoveAt(content.Count - 1);
            while (content.Count > 0 && content[0] is BreakInline) content.RemoveAt(0);
            return content;
        }
    }

    /// <summary>Control characters are not allowed in any of the formats that are XML.</summary>
    private static string Clean(string text)
    {
        for (int i = 0; i < text.Length; i++)
            if (!IsFine(text, i)) return string.Concat(text.Select((c, at) => IsFine(text, at) ? c.ToString() : c < ' ' ? "" : "\uFFFD"));
        return text;

        static bool IsFine(string text, int i) => text[i] switch
        {
            '\n' or '\t' => true, < ' ' or '\uFFFE' or '\uFFFF' => false,
            >= '\uD800' and < '\uDC00' => i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]),
            >= '\uDC00' and < '\uE000' => i > 0 && char.IsHighSurrogate(text[i - 1]),
            _ => true,
        };
    }

    private void Inline(HtmlNode node, Collector into)
    {
        if (node.IsText)
        {
            into.Text(Clean(node.Text));
            return;
        }
        switch (node.Name)
        {
            case "br":
                into.Add(new BreakInline());
                return;
            case "img":
                into.Add(Image(node));
                return;
            case "input" or "video" or "audio" or "source" or "col" or "colgroup" or "rp":
                return;
            case FormulaTag when FormulaOf(node) is { } formula:
                into.Add(formula);
                return;
            case "sup" when node.HasClass("footnote-ref") && node.Children is [{ Name: "a" } link] && _noteIds.TryGetValue(link["href"]?.TrimStart('#') ?? "", out int note):
                into.Add(new NoteInline(note));
                return;
            case "a" when node["href"] is { Length: > 0 } url:
                into.Open(content => new LinkInline(Clean(url), content));
                break;
            case "q":
                into.Text("“");
                foreach (var child in node.Children) Inline(child, into);
                into.Text("”");
                return;
            default:
                var look = LookOf(node);
                string? color = ColorOf(node.Style("color") ?? node["color"]), background = ColorOf(node.Style("background-color") ?? node.Style("background"));
                into.Open(content => look == TextLook.None && color is null && background is null ? content is [var single] ? single : new SpanInline(TextLook.None, content) : new SpanInline(look, content, color, background));
                break;
        }
        // The text of code keeps its blanks.
        if (node.Name is "code" && node.Children is [{ IsText: true } code]) into.Add(new TextInline(Clean(code.Text.Replace('\n', ' '))));
        else foreach (var child in node.Children) Inline(child, into);
        into.Close();
    }

    private static TextLook LookOf(HtmlNode node)
    {
        var look = node.Name switch
        {
            "b" or "strong" => TextLook.Bold, "i" or "em" or "cite" or "dfn" or "var" => TextLook.Italic, "del" or "s" or "strike" => TextLook.Strike, "u" or "ins" => TextLook.Underline,
            "code" or "samp" or "tt" => TextLook.Code, "kbd" => TextLook.Keyboard, "mark" => TextLook.Highlight, "sup" or "rt" => TextLook.Super, "sub" => TextLook.Sub, "small" => TextLook.Small, _ => TextLook.None,
        };
        if (node.Style("font-weight") is "bold" or "bolder" or "600" or "700" or "800" or "900") look |= TextLook.Bold;
        if (node.Style("font-style") is "italic" or "oblique") look |= TextLook.Italic;
        if (node.Style("text-decoration") is { } line)
        {
            if (line.Contains("underline", StringComparison.Ordinal)) look |= TextLook.Underline;
            if (line.Contains("line-through", StringComparison.Ordinal)) look |= TextLook.Strike;
        }
        return look;
    }

    private static string? ColorOf(string? value) => value is not null && Theming.Rgba.Parse(value) is { A: > 0 } color ? color.Hex6.TrimStart('#').ToUpperInvariant() : null;

    private ImageInline Image(HtmlNode node)
    {
        string url = node["src"] ?? "";
        if (!_pictures.TryGetValue(url, out var file)) _pictures[url] = file = url.Length == 0 ? null : _options.Picture?.Invoke(url);
        string? width = node.Style("width") ?? node["width"], height = node.Style("height") ?? node["height"];
        double? percent = width is [.., '%'] && Number(width[..^1]) is { } p ? Math.Clamp(p, 1, 100) : null;
        return new ImageInline(Clean(url), Clean(node["alt"] ?? "").Replace('\n', ' '), file, percent is null ? Number(width) : null, Number(height), percent);

        static double? Number(string? value) => value is not null && double.TryParse(value.EndsWith("px", StringComparison.Ordinal) ? value[..^2] : value, CultureInfo.InvariantCulture, out double number) && number is > 0 and < 20_000 ? number : null;
    }
}
