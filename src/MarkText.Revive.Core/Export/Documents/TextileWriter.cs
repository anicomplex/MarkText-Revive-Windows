using System.Text;
using System.Text.RegularExpressions;
using MarkText.Revive.Core.Markdown;

namespace MarkText.Revive.Core.Export.Documents;

/// <summary>Writes Textile, as Redmine and others use it. What Textile has no signs for is written as HTML, which belongs to it.</summary>
internal sealed partial class TextileWriter(DocumentOptions options, LinkedPictures pictures) : HtmlBody(options)
{
    private readonly HashSet<string> _headings = [];
    private readonly DocumentOptions _options = options;

    public static (byte[], List<(string, byte[])>) Write(DocumentContent content, DocumentOptions options)
    {
        var pictures = new LinkedPictures(options);
        var writer = new TextileWriter(options, pictures);
        foreach (var heading in DocText.Headings(content.Blocks)) writer._headings.Add(heading.Id);
        var w = new StringBuilder(writer.Text(content.Blocks));
        for (int i = 0; i < content.Notes.Count; i++)
        {
            // A note is one paragraph.
            var parts = content.Notes[i].OfType<ParagraphBlock>().Select(p => writer.Text(p.Content)).ToList();
            w.Append($"\nfn{i + 1}. {string.Join("<br />\n", parts).ReplaceLineEndings("\n")}\n");
        }
        return (Encoding.UTF8.GetBytes(w.ToString()), pictures.Files);
    }

    /// <summary>Not every program leaves alone what stands between the tags.</summary>
    protected override string Text(string text, bool isCode) => isCode ? Markup.Xml(text) : string.Concat(text.Select(static c => c is '*' or '_' or '@' or '+' or '-' or '^' or '~' or '%' or '|' or '"' or '!' or '=' or '(' or '[' or '?' ? $"&#{(int)c};" : Markup.Xml(c.ToString())));

    protected override string? SourceOf(ImageInline image) => pictures.PathOf(image);
    protected override string? TargetOf(string url) => url[0] == '#' && !_headings.Contains(Uri.UnescapeDataString(url[1..])) ? null : Markup.Address(url);
    protected override string FormulaOf(FormulaInline formula) => formula.MathMl is null ? base.FormulaOf(formula) : formula.IsDisplay ? $"\\[{Markup.Xml(formula.Source)}\\]" : $"\\({Markup.Xml(formula.Source)}\\)";
    protected override string NoteOf(NoteInline note) => $"<sup><a href=\"#fn{note.Index + 1}\">{note.Index + 1}</a></sup>";

    [GeneratedRegex(@"^(?:[*#;:-]+\s|(?:h[1-6]|p|bq|bc|pre|notextile|table|fn\d+|dl)[\w()\[\]{}<>=.#:-]*\.\.?\s|\s)")]
    private static partial Regex LooksLikeBlock();

    private string Text(IEnumerable<DocBlock> blocks)
    {
        var parts = new List<string>();
        foreach (var block in blocks)
        {
            string text = Block(block);
            if (text.Length > 0) parts.Add(text);
        }
        return string.Join('\n', parts);
    }

    [GeneratedRegex("</(?=pre|code)", RegexOptions.IgnoreCase)]
    private static partial Regex EndOfCode();

    private string Html(DocBlock block)
    {
        Blocks([block]);
        // An empty line would end the block.
        return $"notextile. {Take().Replace("\n\n", "\n&#10;", StringComparison.Ordinal)}";
    }

    private string Block(DocBlock block)
    {
        switch (block)
        {
            case ParagraphBlock paragraph:
                string text = Text(paragraph.Content).Trim();
                if (text.Length == 0) return "";
                if (paragraph.Alignment is ColumnAlignment.Center or ColumnAlignment.Right) return $"p{(paragraph.Alignment == ColumnAlignment.Center ? "=" : ">")}. {text}\n";
                return (LooksLikeBlock().IsMatch(text) ? "p. " : "") + text + "\n";
            case HeadingBlock heading:
                string title = Text(heading.Content).ReplaceLineEndings(" ").Trim(), id = PlainId().IsMatch(heading.Id) ? $"(#{heading.Id})" : "";
                return title.Length == 0 ? "" : id.Length > 0 || heading.Id.Length == 0 ? $"h{heading.Level}{id}. {title}\n" : $"<h{heading.Level} id=\"{Markup.Xml(heading.Id)}\">{title}</h{heading.Level}>\n";
            case CodeTextBlock code:
                // Every program for Textile escapes what is in there itself.
                return $"<pre><code{(code.PlainLanguage.Length > 0 ? $" class=\"{code.PlainLanguage}\"" : "")}>{EndOfCode().Replace(code.Code, "&lt;/")}</code></pre>\n";
            case QuoteBlock { Alert: null, Content: [ParagraphBlock only] }:
                return $"bq. {Text(only.Content).Trim()}\n";
            case ListTextBlock list when IsPlain(list):
                var w = new StringBuilder();
                List(w, list, "");
                return w.ToString();
            case TableBlock table:
                return Table(table);
            case RuleBlock:
                return "<hr />\n";
            case ContentsBlock { Headings: { Count: > 0 } headings }:
                int top = headings.Min(static h => h.Level), last = 1;
                var c = new StringBuilder($"*{Escape(_options.ContentsTitle, '\0')}*\n\n");
                foreach (var heading in headings)
                {
                    // Every level needs one above it.
                    last = Math.Min(last + 1, heading.Level - top + 1);
                    if (ReferenceEquals(heading, headings[0])) last = 1;
                    c.Append($"{new string('*', last)} \"{Escape(heading.Text, '"')}\":#{Uri.EscapeDataString(heading.Slug)}\n");
                }
                return c.ToString();
            case ContentsBlock:
                return "";
            default:
                return Html(block);
        }
    }

    [GeneratedRegex(@"^[A-Za-z][\w-]*$", RegexOptions.ECMAScript)]
    private static partial Regex PlainId();

    private static bool IsPlain(ListTextBlock list) => (!list.Ordered || list.Start == 1 && list.Style == ListStyle.Decimal) && list.Items.TrueForAll(static i => i.Content.Count > 0 && i.Content[0] is ParagraphBlock && i.Content.Skip(1).All(static b => b is ListTextBlock inner && IsPlain(inner)));

    private void List(StringBuilder w, ListTextBlock list, string before)
    {
        string mark = before + (list.Ordered ? '#' : '*');
        foreach (var item in list.Items)
        {
            string box = item.Task switch { TaskState.Checked => "☑ ", TaskState.Unchecked => "☐ ", _ => "" };
            w.Append($"{mark} {box}{Text(((ParagraphBlock)item.Content[0]).Content).Trim()}\n");
            foreach (var inner in item.Content.OfType<ListTextBlock>()) List(w, inner, mark);
        }
    }

    private string Table(TableBlock table)
    {
        var w = new StringBuilder();
        foreach (var row in table.Rows)
        {
            foreach (var cell in row)
            {
                if (cell.IsCovered) continue;
                string looks = (cell.IsHeader ? "_" : "") + (cell.Columns > 1 ? $"\\{cell.Columns}" : "") + (cell.Rows > 1 ? $"/{cell.Rows}" : "") + cell.Alignment switch { ColumnAlignment.Left => "<", ColumnAlignment.Center => "=", ColumnAlignment.Right => ">", _ => "" };
                w.Append('|').Append(looks.Length > 0 ? looks + ". " : " ").Append(Text(cell.Content).Trim()).Append(looks.Length > 0 ? "" : " ");
            }
            w.Append("|\n");
        }
        return w.ToString();
    }

    // ---- Text --------------------------------------------------------------------------------------------------

    private static string Escape(string text, char before)
    {
        var w = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i], next = i + 1 < text.Length ? text[i + 1] : '\0';
            bool isEdge = !char.IsLetterOrDigit(before) || !char.IsLetterOrDigit(next);
            w.Append(c switch
            {
                '<' => "&lt;",
                '>' => "&gt;",
                '&' => "&amp;",
                '|' or '"' => $"&#{(int)c};",
                '*' or '_' or '@' or '+' or '^' or '~' or '%' or '=' or '?' or '-' when isEdge && !(char.IsWhiteSpace(before) && (char.IsWhiteSpace(next) || next == '\0')) && !(c is '?' or '%' && char.IsLetterOrDigit(before)) => $"&#{(int)c};",
                '!' when !char.IsWhiteSpace(next) && next != '\0' => "&#33;",
                '[' or '(' => $"&#{(int)c};",
                '\t' or '\n' => " ",
                _ => c.ToString(),
            });
            before = c;
        }
        return w.ToString();
    }

    private string Text(List<DocInline> content, bool isLink = false)
    {
        var w = new StringBuilder();
        for (int i = 0; i < content.Count; i++)
        {
            char last = w.Length > 0 ? w[^1] : '\0';
            switch (content[i])
            {
                case TextInline text:
                    w.Append(Escape(text.Text, last));
                    break;
                case BreakInline:
                    w.Append("<br />");
                    break;
                case SpanInline span when !span.Look.HasFlag(TextLook.Code) && !span.Look.HasFlag(TextLook.Keyboard) && span.Color is null && span.Background is null && Sign(span.Look) is { } sign:
                    string inner = Text(span.Content, isLink), core = inner.Trim();
                    if (core.Length == 0 || core.Contains("<br />", StringComparison.Ordinal))
                    {
                        w.Append(core.Length == 0 ? inner : $"<notextile>{Inlines([span], isLink)}</notextile>");
                        break;
                    }
                    // Inside of a word the signs need brackets.
                    bool isFree = (last == '\0' || char.IsWhiteSpace(last) || inner[0] == ' ') && (i == content.Count - 1 || inner[^1] == ' ' || content[i + 1] is TextInline { Text: [var next, ..] } && (char.IsWhiteSpace(next) || next is '.' or ',' or ';' or ':'));
                    w.Append(inner[0] == ' ' ? " " : "").Append(isFree ? $"{sign}{core}{sign}" : $"[{sign}{core}{sign}]").Append(inner[^1] == ' ' ? " " : "");
                    break;
                case LinkInline link when !isLink && TargetOf(link.Url) is { } target && !link.Content.Exists(static l => l is ImageInline):
                    string shown = Text(link.Content, true).Trim();
                    // With brackets around it, the address ends where it should.
                    w.Append(shown.Length == 0 ? "" : $"[\"{shown}\":{target.Replace("]", "%5D", StringComparison.Ordinal).Replace("[", "%5B", StringComparison.Ordinal)}]");
                    break;
                case NoteInline note when !isLink:
                    w.Append($"[{note.Index + 1}]");
                    break;
                case FormulaInline or SpanInline or LinkInline:
                    w.Append($"<notextile>{Inlines([content[i]], isLink)}</notextile>");
                    break;
                default:
                    w.Append(Inlines([content[i]], isLink));
                    break;
            }
        }
        return w.ToString();
    }

    private static string? Sign(TextLook look) => look switch { TextLook.Bold => "*", TextLook.Italic => "_", TextLook.Strike => "-", TextLook.Underline => "+", TextLook.Super => "^", TextLook.Sub => "~", _ => null };
}
