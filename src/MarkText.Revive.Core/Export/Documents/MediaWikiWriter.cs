using System.Text;
using MarkText.Revive.Core.Markdown;

namespace MarkText.Revive.Core.Export.Documents;

/// <summary>Writes pages for wikis that run on MediaWiki, as Wikipedia does.</summary>
internal sealed class MediaWikiWriter
{
    private readonly DocumentContent _content;
    private readonly LinkedPictures _pictures;
    private readonly Dictionary<string, string> _titles = [];
    private readonly HashSet<int> _notesShown = [];
    private bool _isHeading;

    private MediaWikiWriter(DocumentContent content, DocumentOptions options) => (_content, _pictures) = (content, new LinkedPictures(options));

    public static (byte[], List<(string, byte[])>) Write(DocumentContent content, DocumentOptions options)
    {
        var writer = new MediaWikiWriter(content, options);
        foreach (var heading in DocText.Headings(content.Blocks)) writer._titles.TryAdd(heading.Id, DocText.Of(heading.Content).Trim());
        string text = writer.Blocks(content.Blocks);
        if (content.Notes.Count > 0) text += "\n<references />\n";
        return (Encoding.UTF8.GetBytes(text), writer._pictures.Files);
    }

    private string Blocks(IEnumerable<DocBlock> blocks)
    {
        var parts = new List<string>();
        DocBlock? before = null;
        foreach (var block in blocks)
        {
            string text = Block(block);
            if (text.Length == 0) continue;
            // Two lists of the same kind would become one.
            if (before is ListTextBlock && block is ListTextBlock) text = "<!-- -->\n" + text;
            parts.Add(text);
            before = block;
        }
        return string.Join('\n', parts);
    }

    private static string Aligned(ColumnAlignment alignment) => alignment switch { ColumnAlignment.Left => "text-align:left;", ColumnAlignment.Center => "text-align:center;", ColumnAlignment.Right => "text-align:right;", _ => "" };

    private string Block(DocBlock block)
    {
        switch (block)
        {
            case ParagraphBlock paragraph:
                string text = Line(Inlines(paragraph.Content));
                return text.Length == 0 ? "" : paragraph.Alignment is ColumnAlignment.Center or ColumnAlignment.Right ? $"<div style=\"{Aligned(paragraph.Alignment)}\">\n{text}\n</div>\n" : text + "\n";
            case HeadingBlock heading:
                string signs = new('=', heading.Level), title = Heading(heading.Content);
                return title.Length == 0 ? "" : $"{signs} {title} {signs}\n";
            case CodeTextBlock code:
                return code.PlainLanguage.Length > 0 && !code.Code.Contains("</syntaxhighlight", StringComparison.OrdinalIgnoreCase)
                    ? $"<syntaxhighlight lang=\"{code.PlainLanguage}\">\n{code.Code}\n</syntaxhighlight>\n"
                    : $"<pre>\n{Markup.Xml(code.Code)}\n</pre>\n";
            case QuoteBlock quote:
                return $"<blockquote>\n{(quote.Alert is { } alert ? $"<span style=\"color:#{DocText.AlertColor(alert)}\">'''{alert}'''</span>\n\n" : "")}{Blocks(quote.Content)}</blockquote>\n";
            case ListTextBlock list:
                var w = new StringBuilder();
                if (IsPlain(list)) Plain(w, list, "");
                else Tagged(w, list);
                return w.ToString();
            case TableBlock table:
                return Table(table);
            case RuleBlock:
                return "----\n";
            case FormulaBlock { Formula: var formula }:
                return Formula(formula, isAlone: true) + "\n";
            case ContentsBlock:
                return "__TOC__\n";
            default:
                return "";
        }
    }

    private string Heading(List<DocInline> content)
    {
        _isHeading = true;
        string title = Inlines(content).ReplaceLineEndings(" ").Trim();
        _isHeading = false;
        return title;
    }

    /// <summary>Lists of the wiki can only have lines and lists in them, and start with one.</summary>
    private static bool IsPlain(ListTextBlock list) => (!list.Ordered || list.Start == 1 && list.Style == ListStyle.Decimal) && list.Items.TrueForAll(static i => i.Content.Count == 0 || i.Content[0] is ParagraphBlock && i.Content.Skip(1).All(static b => b is ListTextBlock inner && IsPlain(inner)));

    private void Plain(StringBuilder w, ListTextBlock list, string before)
    {
        string mark = before + (list.Ordered ? '#' : '*');
        foreach (var item in list.Items)
        {
            string box = item.Task switch { TaskState.Checked => "☑ ", TaskState.Unchecked => "☐ ", _ => "" };
            w.Append($"{mark} {box}{(item.Content is [ParagraphBlock first, ..] ? Inlines(first.Content).ReplaceLineEndings("").Trim() : "")}\n");
            foreach (var inner in item.Content.OfType<ListTextBlock>()) Plain(w, inner, mark);
        }
    }

    private void Tagged(StringBuilder w, ListTextBlock list)
    {
        string tag = list.Ordered ? "ol" : "ul", type = list.Style switch { ListStyle.LowerAlpha => "a", ListStyle.UpperAlpha => "A", ListStyle.LowerRoman => "i", ListStyle.UpperRoman => "I", _ => "" };
        w.Append($"<{tag}{(list.Ordered && type.Length > 0 ? $" type=\"{type}\"" : "")}{(list.Ordered && list.Start != 1 ? $" start=\"{list.Start}\"" : "")}>\n");
        foreach (var item in list.Items)
        {
            string box = item.Task switch { TaskState.Checked => "☑ ", TaskState.Unchecked => "☐ ", _ => "" };
            var rest = item.Content;
            w.Append("<li>").Append(box);
            if (rest is [ParagraphBlock first, ..])
            {
                w.Append(Inlines(first.Content).Trim());
                rest = rest[1..];
            }
            if (rest.Count > 0) w.Append("\n\n").Append(Blocks(rest));
            w.Append("</li>\n");
        }
        w.Append($"</{tag}>\n");
    }

    private string Table(TableBlock table)
    {
        var w = new StringBuilder("{| class=\"wikitable\"\n");
        foreach (var row in table.Rows)
        {
            w.Append("|-\n");
            foreach (var cell in row)
            {
                if (cell.IsCovered) continue;
                string looks = (cell.Columns > 1 ? $" colspan=\"{cell.Columns}\"" : "") + (cell.Rows > 1 ? $" rowspan=\"{cell.Rows}\"" : "") + (Aligned(cell.Alignment) is { Length: > 0 } style ? $" style=\"{style}\"" : "");
                w.Append(cell.IsHeader ? '!' : '|').Append(looks.Length > 0 ? looks + " |" : "").Append(' ').Append(Inlines(cell.Content).ReplaceLineEndings("").Replace("!!", "&#33;!", StringComparison.Ordinal).Trim()).Append('\n');
            }
        }
        return w.Append("|}\n").ToString();
    }

    // ---- Text --------------------------------------------------------------------------------------------------

    /// <summary>The first sign of a line can make a list or a heading of it.</summary>
    private static string Line(string text)
    {
        text = text.Trim();
        return string.Join('\n', text.Split('\n').Select(static l => l.TrimStart() is [var c, ..] line ? c is '*' or '#' or ';' or ':' or '=' or '!' || line.StartsWith("----", StringComparison.Ordinal) ? $"&#{(int)c};{line[1..]}" : line : ""));
    }

    private string Escape(string text)
    {
        var w = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i], next = i + 1 < text.Length ? text[i + 1] : '\0', last = i > 0 ? text[i - 1] : '\0';
            bool isPair = next == c || last == c;
            w.Append(c switch
            {
                '<' => "&lt;",
                '>' => "&gt;",
                '&' => "&amp;",
                '=' when _isHeading => "&#61;",
                '|' or '[' or ']' => $"&#{(int)c};",
                '{' or '}' or '_' or '~' when isPair => $"&#{(int)c};",
                '\'' when isPair || next == '\0' || last == '\0' => "&#39;",
                '\t' or '\n' => " ",
                _ => c.ToString(),
            });
        }
        return w.ToString();
    }

    private string Formula(FormulaInline formula, bool isAlone)
    {
        string source = formula.Source.Trim();
        return formula.MathMl is null || source.Contains("</", StringComparison.Ordinal) ? $"<code>{Escape(source)}</code>" : $"<math{(isAlone ? " display=\"block\"" : "")}>{source}</math>";
    }

    private string Inlines(List<DocInline> content, bool isLink = false)
    {
        var w = new StringBuilder();
        foreach (var inline in content)
        {
            switch (inline)
            {
                case TextInline text:
                    w.Append(Escape(text.Text));
                    break;
                case BreakInline:
                    w.Append("<br />\n");
                    break;
                case SpanInline span:
                    string inner = Inlines(span.Content, isLink);
                    if (inner.Trim().Length == 0)
                    {
                        w.Append(inner);
                        break;
                    }
                    foreach (var (look, tag) in Tags) if (span.Look.HasFlag(look)) inner = $"<{tag}>{inner}</{tag}>";
                    if (span.Look.HasFlag(TextLook.Italic)) inner = $"''{inner}''";
                    if (span.Look.HasFlag(TextLook.Bold)) inner = $"'''{inner}'''";
                    if (span.Color is not null || span.Background is not null) inner = $"<span style=\"{(span.Color is { } color ? $"color:#{color};" : "")}{(span.Background is { } back ? $"background-color:#{back};" : "")}\">{inner}</span>";
                    w.Append(inner);
                    break;
                case LinkInline link:
                    string shown = Inlines(link.Content, true);
                    // Files next to the document are not in the wiki.
                    string? target = isLink ? null : link.Url[0] == '#' ? _titles.TryGetValue(Uri.UnescapeDataString(link.Url[1..]), out string? title) ? $"[[#{Escape(title)}|{shown}]]" : null : Markup.Address(link.Url) is { } address && Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto" or "ftp" ? $"[{address.Replace("[", "%5B", StringComparison.Ordinal).Replace("]", "%5D", StringComparison.Ordinal)} {shown}]" : null;
                    w.Append(target ?? shown);
                    break;
                case ImageInline { File: not null } image when _pictures.PathOf(image) is { } path:
                    string size = image.WidthPercent is not null || image.Width is null && image.Height is null ? "" : image.Width is { } width ? $"|{Markup.Number(Math.Round(width))}px" : $"|x{Markup.Number(Math.Round(image.Height!.Value))}px";
                    string alt = Escape(image.Alt).Trim();
                    w.Append($"[[File:{path[(path.LastIndexOf('/') + 1)..]}{size}{(alt.Length > 0 ? $"|alt={alt}" : "")}]]");
                    break;
                case ImageInline image:
                    string name = Escape(image.Alt.Length > 0 ? image.Alt : image.Url.Length > 200 ? "…" : image.Url);
                    w.Append(!isLink && _pictures.PathOf(image) is { } remote ? $"[{remote} {name}]" : $"&#91;{name}&#93;");
                    break;
                case FormulaInline formula:
                    w.Append(Formula(formula, isAlone: false));
                    break;
                case NoteInline note:
                    w.Append(_notesShown.Add(note.Index) ? $"<ref name=\"note-{note.Index + 1}\">{Blocks(_content.Notes[note.Index]).Trim()}</ref>" : $"<ref name=\"note-{note.Index + 1}\" />");
                    break;
            }
        }
        return w.ToString();
    }

    private static readonly (TextLook Look, string Tag)[] Tags = [(TextLook.Code, "code"), (TextLook.Keyboard, "kbd"), (TextLook.Sub, "sub"), (TextLook.Super, "sup"), (TextLook.Small, "small"), (TextLook.Highlight, "mark"), (TextLook.Underline, "u"), (TextLook.Strike, "s")];
}
