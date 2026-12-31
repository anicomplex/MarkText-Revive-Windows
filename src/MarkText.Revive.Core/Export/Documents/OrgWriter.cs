using System.Text;
using System.Text.RegularExpressions;
using MarkText.Revive.Core.Markdown;

namespace MarkText.Revive.Core.Export.Documents;

/// <summary>Writes .org files for the Org mode of Emacs.</summary>
internal sealed partial class OrgWriter
{
    private readonly DocumentOptions _options;
    private readonly DocumentContent _content;
    private readonly LinkedPictures _pictures;
    private readonly HashSet<string> _headings = [];
    private bool _isTable;

    private OrgWriter(DocumentContent content, DocumentOptions options) => (_content, _options, _pictures) = (content, options, new LinkedPictures(options));

    public static (byte[], List<(string, byte[])>) Write(DocumentContent content, DocumentOptions options)
    {
        var writer = new OrgWriter(content, options);
        return (Encoding.UTF8.GetBytes(writer.Run()), writer._pictures.Files);
    }

    [GeneratedRegex(@"^(?:\*+\s|[-+]\s|\d+[.)]\s|#|\||:|\[fn:|-{5,}$|(?:SCHEDULED|DEADLINE|CLOSED):)")]
    private static partial Regex LooksLikeBlock();

    [GeneratedRegex(@"^\\begin\{[A-Za-z]+\*?\}")]
    private static partial Regex Environment();

    // ---- Blocks ------------------------------------------------------------------------------------------------

    private string Blocks(List<DocBlock> blocks, bool isTop = false, bool isQuoted = false)
    {
        var parts = new List<string>();
        DocBlock? before = null;
        foreach (var block in blocks)
        {
            string text = Block(block, isTop, isQuoted);
            if (text.Length == 0) continue;
            // Two empty lines end a list.
            if (before is ListTextBlock && block is ListTextBlock) text = "\n" + text;
            parts.Add(text);
            before = block;
        }
        return string.Join('\n', parts);
    }

    private string Block(DocBlock block, bool isTop, bool isQuoted)
    {
        switch (block)
        {
            case ParagraphBlock paragraph:
                string text = Paragraph(paragraph.Content, paragraph.Content is [ImageInline { File: not null } or ImageInline { Url: ['h', ..] }]);
                return paragraph.Alignment == ColumnAlignment.Center && text.Length > 0 && !isQuoted ? $"#+begin_center\n{text}#+end_center\n" : text;
            case HeadingBlock heading:
                string title = Inlines(heading.Content).ReplaceLineEndings(" ");
                if (!isTop) return title.Length > 0 ? $"*{title}*\n" : "";
                return $"{new string('*', heading.Level)} {title}\n{(heading.Id.Length > 0 ? $":PROPERTIES:\n:CUSTOM_ID: {heading.Id}\n:END:\n" : "")}";
            case CodeTextBlock code:
                string name = code.PlainLanguage.Length > 0 ? "src" : "example";
                return $"#+begin_{name}{(code.PlainLanguage.Length > 0 ? " " + code.PlainLanguage : "")}\n{string.Join('\n', code.Code.Split('\n').Select(static l => l.TrimStart(',') is ['*', ..] or ['#', '+', ..] ? "," + l : l))}\n#+end_{name}\n";
            case QuoteBlock quote:
                string content = (quote.Alert is { } alert ? $"*{alert}*\n\n" : "") + Blocks(quote.Content, isQuoted: true);
                // A quote cannot hold another one.
                return isQuoted ? content : $"#+begin_quote\n{content}#+end_quote\n";
            case ListTextBlock list:
                var w = new StringBuilder();
                for (int i = 0; i < list.Items.Count; i++)
                {
                    var item = list.Items[i];
                    string marker = (list.Ordered ? $"{list.Start + i}{(list.Delimiter == ')' ? ')' : '.')}" : "-") + " ";
                    string start = (list.Ordered && i == 0 && list.Start != 1 ? $"[@{list.Start}] " : "") + item.Task switch { TaskState.Checked => "[X] ", TaskState.Unchecked => "[ ] ", _ => "" };
                    if (i > 0 && list.IsLoose) w.Append('\n');
                    w.Append(Lines.Indent(Blocks(item.Content, isQuoted: isQuoted), marker + start, new string(' ', marker.Length)));
                }
                return w.ToString();
            case TableBlock table:
                return Table(table);
            case RuleBlock:
                return "-----\n";
            case FormulaBlock { Formula: var formula }:
                string source = EmptyLines().Replace(formula.Source.Trim(), "\n");
                return formula.MathMl is null ? $"#+begin_example\n{source}\n#+end_example\n" : Environment().IsMatch(source) ? source + "\n" : $"\\[\n{source}\n\\]\n";
            case ContentsBlock:
                return "#+TOC: headlines\n";
            default:
                return "";
        }
    }

    [GeneratedRegex(@"\n\s*\n")]
    private static partial Regex EmptyLines();

    private string Paragraph(List<DocInline> content, bool isPicture = false)
    {
        var lines = Lines.Of(content).Select(l => Inlines(l)).Where(static l => l.Length > 0).Select(static l => LooksLikeBlock().IsMatch(l) ? "\u200B" + l : l).ToList();
        if (lines.Count == 0) return "";
        string size = isPicture && content[0] is ImageInline { Width: { } width } ? $"#+ATTR_HTML: :width {Markup.Number(Math.Round(width))}\n" : isPicture && content[0] is ImageInline { WidthPercent: { } percent } ? $"#+ATTR_HTML: :width {Markup.Number(Math.Round(percent))}%\n" : "";
        return size + string.Join(" \\\\\n", lines) + "\n";
    }

    private string Table(TableBlock table)
    {
        var w = new StringBuilder();
        if (table.Rows.Count == 0) return "";
        if (table.Rows[^1].Any(static c => c.Alignment != ColumnAlignment.None)) w.Append("| ").AppendJoin(" | ", table.Rows[^1].Select(static c => c.Alignment switch { ColumnAlignment.Left => "<l>", ColumnAlignment.Center => "<c>", ColumnAlignment.Right => "<r>", _ => "" })).Append(" |\n");
        _isTable = true;
        for (int r = 0; r < table.Rows.Count; r++)
        {
            w.Append("| ").AppendJoin(" | ", table.Rows[r].Select(c => c.IsCovered ? "" : string.Join(" ", Lines.Of(c.Content).Select(l => Inlines(l))).Trim())).Append(" |\n");
            if (r == table.HeaderRows - 1) w.Append("|-").AppendJoin("+-", table.Rows[r].Select(static _ => "--")).Append("|\n");
        }
        _isTable = false;
        return w.ToString();
    }

    // ---- Text --------------------------------------------------------------------------------------------------

    private string Escape(string text, char before)
    {
        var w = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i], next = i + 1 < text.Length ? text[i + 1] : '\0';
            bool opens = (before is '\0' or '-' or '(' or '\'' or '"' or '{' or '\u200B' || char.IsWhiteSpace(before)) && next != '\0' && !char.IsWhiteSpace(next);
            w.Append(c switch
            {
                // An invisible space behind the sign keeps it from being markup.
                '*' or '/' or '+' or '~' or '=' when opens => c + "\u200B",
                '_' when opens || next is '{' or '*' => "\\under{}",
                '^' when next is '{' or '*' => "\\asciicirc{}",
                '|' when _isTable => "\\vert{}",
                '$' when text.IndexOf('$') != text.LastIndexOf('$') => "\\dollar{}",
                '\\' when char.IsLetter(next) || next is '(' or '[' or ')' or ']' or '_' or '\\' or '\0' => "\\\u200B",
                // An invisible space keeps these apart.
                // In a list, two colons would make a term of what stands before them.
                '[' or '<' or '{' or '@' or ':' when next == c => c + "\u200B",
                '[' when text.AsSpan(i).StartsWith("[fn:") => "[\u200B",
                '\t' or '\n' => " ",
                _ => c.ToString(),
            });
            before = w[^1];
        }
        return w.ToString();
    }

    private string Inlines(List<DocInline> content)
    {
        var w = new StringBuilder();
        bool wasMarked = false;
        Inlines(w, content, ref wasMarked, false);
        return w.ToString().Trim(' ');
    }

    private void Inlines(StringBuilder w, List<DocInline> content, ref bool wasMarked, bool isLink)
    {
        foreach (var inline in content)
        {
            char last = w.Length > 0 ? w[^1] : '\0';
            switch (inline)
            {
                case TextInline { Text: { Length: > 0 } text }:
                    // Markup has to end at a space or a mark, so an invisible space is put there.
                    if (wasMarked && !char.IsWhiteSpace(text[0]) && text[0] is not ('-' or '.' or ',' or ';' or ':' or '!' or '?' or '\'' or '"' or ')' or '}' or '[' or '\\')) w.Append('\u200B');
                    wasMarked = false;
                    w.Append(Escape(text, w.Length > 0 ? w[^1] : '\0'));
                    break;
                case BreakInline:
                    w.Append(' ');
                    wasMarked = false;
                    break;
                case SpanInline span:
                    Span(w, span, ref wasMarked, isLink);
                    break;
                case LinkInline link:
                    var inner = new StringBuilder();
                    bool marked = false;
                    Inlines(inner, link.Content, ref marked, true);
                    string? target = isLink ? null : link.Url[0] == '#' ? _headings.Contains(Uri.UnescapeDataString(link.Url[1..])) ? "#" + Uri.UnescapeDataString(link.Url[1..]) : null : Markup.Address(link.Url) is { } address ? Markup.IsAbsolute(address) ? address : "file:" + Uri.UnescapeDataString(address) : null;
                    string shown = inner.ToString();
                    if (target is not null) shown = $"[[{Bracketed(target)}][{shown.Replace("]]", "]\u200B]", StringComparison.Ordinal)}{(shown.EndsWith(']') && link.Content[^1] is not ImageInline ? "\u200B" : "")}]]";
                    w.Append(shown);
                    wasMarked = false;
                    break;
                case ImageInline image when _pictures.PathOf(image) is { } path:
                    w.Append(isLink ? (image.File is null ? path : "file:" + path) : $"[[{Bracketed(image.File is null ? path : "file:" + path)}]]");
                    wasMarked = false;
                    break;
                case ImageInline image:
                    w.Append(Escape($"[{(image.Alt.Length > 0 ? image.Alt : image.Url.Length > 200 ? "…" : image.Url)}]", last));
                    break;
                case FormulaInline formula:
                    string source = formula.Source.ReplaceLineEndings(" ").Trim();
                    if (formula.MathMl is null) Verbatim(w, source, ref wasMarked);
                    else w.Append($"\\({source}\\)");
                    break;
                case NoteInline note:
                    w.Append($"[fn:{note.Index + 1}]");
                    wasMarked = false;
                    break;
            }
        }
    }

    private static string Bracketed(string target) => target.Replace("[", "\\[", StringComparison.Ordinal).Replace("]", "\\]", StringComparison.Ordinal);

    private static void Before(StringBuilder w)
    {
        if (w.Length > 0 && !char.IsWhiteSpace(w[^1]) && w[^1] is not ('-' or '(' or '\'' or '"' or '{' or '\u200B')) w.Append('\u200B');
    }

    private void Verbatim(StringBuilder w, string text, ref bool wasMarked)
    {
        // Nothing can be escaped in there, so the sign has to be one that the text does not have.
        text = text.Trim();
        if (text.Length == 0) return;
        char sign = text.Contains('~') ? '=' : '~';
        if (text.Contains(sign) || _isTable && text.Contains('|'))
        {
            w.Append(Escape(text, w.Length > 0 ? w[^1] : '\0'));
            return;
        }
        Before(w);
        w.Append(sign).Append(text).Append(sign);
        wasMarked = true;
    }

    private void Span(StringBuilder w, SpanInline span, ref bool wasMarked, bool isLink)
    {
        if (span.Look.HasFlag(TextLook.Code) || span.Look.HasFlag(TextLook.Keyboard))
        {
            if (wasMarked) w.Append('\u200B');
            wasMarked = false;
            Verbatim(w, DocText.Of(span.Content), ref wasMarked);
            return;
        }
        var inner = new StringBuilder();
        bool marked = false;
        Inlines(inner, span.Content, ref marked, isLink);
        string text = inner.ToString(), core = text.Trim();
        string signs = (span.Look.HasFlag(TextLook.Bold) ? "*" : "") + (span.Look.HasFlag(TextLook.Italic) ? "/" : "") + (span.Look.HasFlag(TextLook.Underline) ? "_" : "") + (span.Look.HasFlag(TextLook.Strike) ? "+" : "");
        bool isLow = span.Look.HasFlag(TextLook.Sub), isHigh = span.Look.HasFlag(TextLook.Super);
        if (core.Length == 0 || signs.Length == 0 && !isLow && !isHigh)
        {
            w.Append(text);
            wasMarked = marked;
            return;
        }
        if (wasMarked) w.Append('\u200B');
        if (char.IsWhiteSpace(text[0])) w.Append(' ');
        if (isLow || isHigh)
        {
            if (w.Length == 0) w.Append('\u200B');
            core = $"{(isLow ? '_' : '^')}{{{core}}}";
            wasMarked = false;
        }
        if (signs.Length > 0)
        {
            Before(w);
            foreach (char sign in signs) core = sign + core + sign;
            wasMarked = true;
        }
        w.Append(core);
        if (char.IsWhiteSpace(text[^1]))
        {
            w.Append(' ');
            wasMarked = false;
        }
    }

    private string Run()
    {
        foreach (var block in _content.Blocks) if (block is HeadingBlock { Id.Length: > 0 } heading) _headings.Add(heading.Id);
        string body = Blocks(_content.Blocks, isTop: true);
        var w = new StringBuilder($"#+TITLE: {_options.Title.ReplaceLineEndings(" ")}\n#+OPTIONS: toc:nil num:nil ^:{{}}\n\n{body}");
        for (int i = 0; i < _content.Notes.Count; i++) w.Append($"\n[fn:{i + 1}] {Blocks(_content.Notes[i])}");
        return w.ToString();
    }
}
