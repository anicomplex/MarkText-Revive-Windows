using System.Text;
using MarkText.Revive.Core.Markdown;

namespace MarkText.Revive.Core.Export.Documents;

/// <summary>Writes the content of a document as strict XHTML.</summary>
internal class HtmlBody(DocumentOptions options)
{
    protected StringBuilder Out { get; } = new();

    protected virtual string? SourceOf(ImageInline image) => image.Url;
    protected virtual string? TargetOf(string url) => Markup.Address(url);
    protected virtual string FormulaOf(FormulaInline formula) => $"<code>{Markup.Xml(formula.Source)}</code>";
    protected virtual string NoteOf(NoteInline note) => $"<sup>{note.Index + 1}</sup>";

    protected virtual string Text(string text, bool isCode) => Markup.Xml(text);

    private static string Aligned(ColumnAlignment alignment) => alignment switch { ColumnAlignment.Left => " style=\"text-align:left\"", ColumnAlignment.Center => " style=\"text-align:center\"", ColumnAlignment.Right => " style=\"text-align:right\"", _ => "" };

    public void Blocks(IEnumerable<DocBlock> blocks)
    {
        foreach (var block in blocks) Block(block);
    }

    private void Block(DocBlock block)
    {
        switch (block)
        {
            case ParagraphBlock paragraph:
                Out.Append($"<p{Aligned(paragraph.Alignment)}>{Inlines(paragraph.Content)}</p>\n");
                break;
            case HeadingBlock heading:
                Out.Append($"<h{heading.Level}{(heading.Id.Length > 0 ? $" id=\"{Markup.Xml(heading.Id)}\"" : "")}{Aligned(heading.Alignment)}>{Inlines(heading.Content)}</h{heading.Level}>\n");
                break;
            case CodeTextBlock code:
                Out.Append($"<pre><code{(code.Language.Length > 0 ? $" class=\"language-{Markup.Xml(code.Language)}\"" : "")}>");
                Out.AppendJoin('\n', Markup.Lines(code).Select(l => string.Concat(l.Select(p => p.Color is null ? Text(p.Text, true) : $"<span style=\"color:#{p.Color}\">{Text(p.Text, true)}</span>"))));
                Out.Append("</code></pre>\n");
                break;
            case QuoteBlock quote:
                string color = quote.Alert is { } alert ? DocText.AlertColor(alert) : "";
                Out.Append($"<blockquote{(color.Length > 0 ? $" style=\"border-left-color:#{color}\"" : "")}>\n{(quote.Alert is { } title ? $"<p style=\"color:#{color}\"><strong>{Markup.Xml(title)}</strong></p>\n" : "")}");
                Blocks(quote.Content);
                Out.Append("</blockquote>\n");
                break;
            case ListTextBlock list:
                string tag = list.Ordered ? "ol" : "ul";
                string type = !list.Ordered ? "" : list.Style switch { ListStyle.LowerAlpha => " type=\"a\"", ListStyle.UpperAlpha => " type=\"A\"", ListStyle.LowerRoman => " type=\"i\"", ListStyle.UpperRoman => " type=\"I\"", _ => "" };
                Out.Append($"<{tag}{type}{(list.Ordered && list.Start != 1 ? $" start=\"{list.Start}\"" : "")}>\n");
                foreach (var item in list.Items)
                {
                    Out.Append(item.Task == TaskState.None ? "<li>" : "<li style=\"list-style-type:none\">");
                    string box = item.Task switch { TaskState.Checked => "☑ ", TaskState.Unchecked => "☐ ", _ => "" };
                    int from = 0;
                    if (item.Content is [ParagraphBlock first, ..])
                    {
                        Out.Append(list.IsLoose ? $"<p>{box}{Inlines(first.Content)}</p>" : box + Inlines(first.Content));
                        from = 1;
                    }
                    else Out.Append(box);
                    if (item.Content.Count > from) Out.Append('\n');
                    foreach (var inner in item.Content.Skip(from)) Block(inner);
                    Out.Append("</li>\n");
                }
                Out.Append($"</{tag}>\n");
                break;
            case TableBlock table:
                Out.Append("<table>\n");
                for (int r = 0; r < table.Rows.Count; r++)
                {
                    if (r == 0) Out.Append(table.HeaderRows > 0 ? "<thead>\n" : "<tbody>\n");
                    else if (r == table.HeaderRows) Out.Append("</thead>\n<tbody>\n");
                    Out.Append("<tr>");
                    foreach (var cell in table.Rows[r])
                        if (!cell.IsCovered) Out.Append($"<{(cell.IsHeader ? "th" : "td")}{(cell.Columns > 1 ? $" colspan=\"{cell.Columns}\"" : "")}{(cell.Rows > 1 ? $" rowspan=\"{cell.Rows}\"" : "")}{Aligned(cell.Alignment)}>{Inlines(cell.Content)}</{(cell.IsHeader ? "th" : "td")}>");
                    Out.Append("</tr>\n");
                }
                Out.Append(table.Rows.Count > 0 ? table.HeaderRows >= table.Rows.Count ? "</thead>\n" : "</tbody>\n" : "").Append("</table>\n");
                break;
            case RuleBlock:
                Out.Append("<hr />\n");
                break;
            case FormulaBlock { Formula: var formula }:
                Out.Append($"<div class=\"formula\">{FormulaOf(formula)}</div>\n");
                break;
            case ContentsBlock { Headings: { Count: > 0 } headings }:
                int top = headings.Min(static h => h.Level);
                Out.Append($"<p class=\"contents-title\"><strong>{Markup.Xml(options.ContentsTitle)}</strong></p>\n");
                foreach (var heading in headings) Out.Append($"<p class=\"contents\" style=\"margin-left:{Markup.Number((heading.Level - top) * 1.2)}em\"><a href=\"{Markup.Xml(TargetOf("#" + heading.Slug) ?? "")}\">{Markup.Xml(heading.Text)}</a></p>\n");
                break;
        }
    }

    public string Inlines(List<DocInline> content, bool isLink = false, bool isCode = false)
    {
        var w = new StringBuilder();
        foreach (var inline in content)
        {
            switch (inline)
            {
                case TextInline text:
                    w.Append(Text(text.Text, isCode));
                    break;
                case BreakInline:
                    w.Append("<br />\n");
                    break;
                case SpanInline span:
                    Span(w, span, Inlines(span.Content, isLink, isCode || span.Look.HasFlag(TextLook.Code) || span.Look.HasFlag(TextLook.Keyboard)));
                    break;
                case LinkInline link:
                    string inner = Inlines(link.Content, true);
                    w.Append(!isLink && TargetOf(link.Url) is { } target ? $"<a href=\"{Markup.Xml(target)}\">{inner}</a>" : inner);
                    break;
                case ImageInline image when SourceOf(image) is { } source:
                    string size = image.WidthPercent is { } percent ? $"width:{Markup.Number(percent)}%" : image.Width is { } width ? $"width:{Markup.Number(width)}px" : image.Height is { } height ? $"height:{Markup.Number(height)}px" : "";
                    w.Append($"<img src=\"{Markup.Xml(source)}\" alt=\"{Markup.Xml(image.Alt)}\"{(size.Length > 0 ? $" style=\"{size}\"" : "")} />");
                    break;
                case ImageInline image:
                    w.Append(Markup.Xml($"[{(image.Alt.Length > 0 ? image.Alt : image.Url.Length > 200 ? "…" : image.Url)}]"));
                    break;
                case FormulaInline formula:
                    w.Append(FormulaOf(formula));
                    break;
                case NoteInline note:
                    w.Append(isLink ? $"<sup>{note.Index + 1}</sup>" : NoteOf(note));
                    break;
            }
        }
        return w.ToString();
    }

    private static readonly (TextLook Look, string Tag)[] Tags = [(TextLook.Bold, "strong"), (TextLook.Italic, "em"), (TextLook.Strike, "del"), (TextLook.Underline, "u"), (TextLook.Highlight, "mark"), (TextLook.Super, "sup"), (TextLook.Sub, "sub"), (TextLook.Small, "small"), (TextLook.Keyboard, "kbd"), (TextLook.Code, "code")];

    private static void Span(StringBuilder w, SpanInline span, string inner)
    {
        foreach (var (look, tag) in Tags) if (span.Look.HasFlag(look)) inner = $"<{tag}>{inner}</{tag}>";
        if (span.Color is not null || span.Background is not null) inner = $"<span style=\"{(span.Color is { } color ? $"color:#{color}" : "")}{(span.Color is not null && span.Background is not null ? ";" : "")}{(span.Background is { } back ? $"background-color:#{back}" : "")}\">{inner}</span>";
        w.Append(inner);
    }

    public string Take()
    {
        string text = Out.ToString();
        Out.Clear();
        return text;
    }
}
