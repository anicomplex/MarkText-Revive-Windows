using System.Text;
using System.Text.RegularExpressions;
using MarkText.Revive.Core.Markdown;

namespace MarkText.Revive.Core.Export.Documents;

/// <summary>Writes .tex files for XeLaTeX and LuaLaTeX.</summary>
internal sealed partial class LatexWriter
{
    private readonly DocumentOptions _options;
    private readonly DocumentContent _content;
    private readonly LinkedPictures _pictures;
    private readonly Dictionary<string, string> _marks = [];
    private readonly HashSet<string> _headings = [];
    private readonly HashSet<int> _notesShown = [];
    private readonly double _textWidth, _textHeight;

    private LatexWriter(DocumentContent content, DocumentOptions options)
    {
        (_content, _options, _pictures) = (content, options, new LinkedPictures(options));
        var settings = options.Settings;
        var (width, height) = settings.PageInMillimetres;
        _textWidth = Math.Max(20, width - settings.PageMarginLeft - settings.PageMarginRight) * 96 / 25.4;
        _textHeight = Math.Max(20, height - settings.PageMarginTop - settings.PageMarginBottom) * 96 / 25.4;
    }

    public static (byte[], List<(string, byte[])>) Write(DocumentContent content, DocumentOptions options)
    {
        var writer = new LatexWriter(content, options);
        return (Encoding.UTF8.GetBytes(writer.Run()), writer._pictures.Files);
    }

    [GeneratedRegex(@"^\\begin\{(equation|align|gather|multline|alignat|flalign|eqnarray)\*?\}")]
    private static partial Regex OwnEnvironment();

    [GeneratedRegex(@"\n\s*\n")]
    private static partial Regex EmptyLines();

    // ---- Blocks ------------------------------------------------------------------------------------------------

    private string Blocks(IEnumerable<DocBlock> blocks, double room)
    {
        var w = new StringBuilder();
        foreach (var block in blocks) w.Append(Block(block, room)).Append('\n');
        return w.ToString();
    }

    private string Block(DocBlock block, double room)
    {
        switch (block)
        {
            case ParagraphBlock paragraph:
                string text = Inlines(Trimmed(paragraph.Content), room);
                return paragraph.Alignment switch { ColumnAlignment.Center => $"\\begin{{center}}\n{text}\n\\end{{center}}\n", ColumnAlignment.Right => $"\\begin{{flushright}}\n{text}\n\\end{{flushright}}\n", _ => text + "\n" };
            case HeadingBlock heading:
                string[] names = ["section", "subsection", "subsubsection", "paragraph", "subparagraph", "subparagraph"];
                return $"\\{names[heading.Level - 1]}{{{Inlines(heading.Content, room, isTitle: true)}}}{(heading.Id.Length > 0 ? $"\\label{{{Mark(heading.Id)}}}" : "")}\n{(heading.Level > 3 ? "\\mbox{}\n\n" : "")}";
            case CodeTextBlock code:
                var lines = Markup.Lines(code).Select(static l => string.Concat(l.Select(static p => p.Color is null ? Verbatim(p.Text) : $"\\textcolor[HTML]{{{p.Color}}}{{{Verbatim(p.Text)}}}")));
                return $"\\begin{{snugshade*}}\n\\begin{{Verbatim}}[commandchars=\\\\\\{{\\}},breaklines,fontsize=\\small]\n{string.Join('\n', lines)}\n\\end{{Verbatim}}\n\\end{{snugshade*}}\n";
            case QuoteBlock quote:
                return $"\\begin{{quote}}\n{(quote.Alert is { } alert ? $"\\textcolor[HTML]{{{DocText.AlertColor(alert)}}}{{\\textbf{{{Escape(alert)}}}}}\n\n" : "")}{Blocks(quote.Content, room - 60).TrimEnd()}\n\\end{{quote}}\n";
            case ListTextBlock list:
                return List(list, room);
            case TableBlock table:
                return Table(table, room);
            case RuleBlock:
                return "\\begin{center}\\rule{0.6\\linewidth}{0.4pt}\\end{center}\n";
            case FormulaBlock { Formula: var formula }:
                return Formula(formula, isAlone: true) + "\n";
            case ContentsBlock:
                return $"{{\\renewcommand{{\\contentsname}}{{{Escape(_options.ContentsTitle)}}}\\tableofcontents}}\n";
            default:
                return "";
        }
    }

    private static List<DocInline> Trimmed(List<DocInline> content) => [.. content.SkipWhile(static i => i is BreakInline)];

    private string List(ListTextBlock list, double room)
    {
        var w = new StringBuilder();
        if (list.Ordered)
        {
            string number = list.Style switch { ListStyle.LowerAlpha => "\\alph*", ListStyle.UpperAlpha => "\\Alph*", ListStyle.LowerRoman => "\\roman*", ListStyle.UpperRoman => "\\Roman*", _ => "\\arabic*" };
            string label = list.Delimiter switch { ')' => number + ")", '(' => $"({number})", _ => number + "." };
            w.Append($"\\begin{{enumerate}}[label={{{label}}}{(list.Start != 1 ? $",start={list.Start}" : "")}{(list.IsLoose ? "" : ",nosep")}]\n");
        }
        else w.Append($"\\begin{{itemize}}{(list.IsLoose ? "" : "[nosep]")}\n");
        foreach (var item in list.Items)
            w.Append("\\item").Append(item.Task switch { TaskState.Checked => "[$\\boxtimes$]", TaskState.Unchecked => "[$\\square$]", _ => "" }).Append(item.Content.Count > 0 && item.Content[0] is not ParagraphBlock ? "\\leavevmode\n" : "{} ").Append(Blocks(item.Content, room - 40).Trim('\n')).Append('\n');
        return w.Append(list.Ordered ? "\\end{enumerate}\n" : "\\end{itemize}\n").ToString();
    }

    private string Table(TableBlock table, double room)
    {
        bool isWide = table.IsWide(room / 7.5);
        var shares = table.Shares();
        string Column(int i, ColumnAlignment alignment, int columns = 1) => isWide
            ? $">{{{(alignment switch { ColumnAlignment.Center => "\\centering", ColumnAlignment.Right => "\\raggedleft", _ => "\\raggedright" })}\\arraybackslash}}p{{{Markup.Number(shares.Skip(i).Take(columns).Sum() * (1 - 0.035 * shares.Length))}\\linewidth}}"
            : alignment switch { ColumnAlignment.Center => "c", ColumnAlignment.Right => "r", _ => "l" };
        var w = new StringBuilder("\\begin{longtable}[l]{|");
        for (int i = 0; i < shares.Length; i++) w.Append(Column(i, table.Rows[^1][i].Alignment)).Append('|');
        w.Append("}\n\\hline\n");
        for (int r = 0; r < table.Rows.Count; r++)
        {
            var row = table.Rows[r];
            var cells = new List<string>();
            var goesOn = new bool[shares.Length];
            for (int i = 0; i < row.Length;)
            {
                var (owner, top) = (row[i], r);
                if (owner.IsCovered)
                    for (int up = r - 1; up >= 0; up--)
                        if (!table.Rows[up][i].IsCovered)
                        {
                            if (up + table.Rows[up][i].Rows > r) (owner, top) = (table.Rows[up][i], up);
                            break;
                        }
                int columns = Math.Max(1, owner.IsCovered ? 1 : owner.Columns);
                string text = row[i].IsCovered ? "" : Cell(row[i], isWide, room);
                if (row[i].Rows > 1 && text.Length > 0) text = $"\\multirow{{{row[i].Rows}}}{{*}}{{{text}}}";
                if (columns > 1 || !owner.IsCovered && owner.Alignment != table.Rows[^1][i].Alignment) text = $"\\multicolumn{{{columns}}}{{{(i == 0 ? "|" : "")}{Column(i, owner.Alignment, columns)}|}}{{{text}}}";
                for (int c = i; c < i + columns && c < goesOn.Length; c++) goesOn[c] = !owner.IsCovered && top + owner.Rows - 1 > r;
                cells.Add(text);
                i += columns;
            }
            w.Append(string.Join(" & ", cells)).Append(" \\\\ ");
            if (!Array.Exists(goesOn, static g => g)) w.Append("\\hline");
            else
                for (int i = 0; i < goesOn.Length; i++) if (!goesOn[i]) w.Append($"\\cline{{{i + 1}-{i + 1}}}");
            w.Append(r == table.HeaderRows - 1 && table.Rows.Count > table.HeaderRows ? "\n\\endhead\n" : "\n");
        }
        return w.Append("\\end{longtable}\n").ToString();
    }

    private string Cell(TableCell cell, bool isWide, double room)
    {
        var lines = Lines.Of(cell.Content).Select(l => Inlines(l, room / 3)).ToList();
        if (cell.IsHeader) lines = [.. lines.Select(static l => l.Length > 0 ? $"\\textbf{{{l}}}" : "")];
        if (lines.Count == 1) return lines[0];
        return isWide ? string.Join(" \\newline ", lines) : $"\\makecell[{(cell.Alignment switch { ColumnAlignment.Center => "c", ColumnAlignment.Right => "r", _ => "l" })}]{{{string.Join(" \\\\ ", lines.Select(static l => l.StartsWith('[') ? "{}" + l : l))}}}";
    }

    // ---- Text --------------------------------------------------------------------------------------------------

    private string Mark(string id)
    {
        if (!_marks.TryGetValue(id, out string? mark)) _marks[id] = mark = $"section-{_marks.Count + 1}";
        return mark;
    }

    private static string Escape(string text)
    {
        var w = new StringBuilder();
        char last = '\0';
        foreach (char c in text)
        {
            switch (c)
            {
                case '\\': w.Append("\\textbackslash{}"); break;
                case '{' or '}' or '$' or '&' or '#' or '_' or '%': w.Append('\\').Append(c); break;
                case '^': w.Append("\\textasciicircum{}"); break;
                case '~': w.Append("\\textasciitilde{}"); break;
                case '\'': w.Append(last == '\'' ? "{}'" : "'"); break;
                case '`': w.Append("\\textasciigrave{}"); break;
                case '"': w.Append("\\textquotedbl{}"); break;
                // Two hyphens would become a dash.
                case '-' when last == '-': w.Append("{}-"); break;
                case '[' or ']': w.Append('{').Append(c).Append('}'); break;
                case '\t': w.Append(' '); break;
                case '\u00A0': w.Append('~'); break;
                case '\u200B': break;
                default: w.Append(c); break;
            }
            last = c;
        }
        return w.ToString();
    }

    private static string Verbatim(string text) => text.Replace("\\", "\u0001", StringComparison.Ordinal).Replace("{", "\\{", StringComparison.Ordinal).Replace("}", "\\}", StringComparison.Ordinal).Replace("\u0001", "\\textbackslash{}", StringComparison.Ordinal).Replace("\t", "    ", StringComparison.Ordinal);

    private static string Url(string address) => address.Replace("\\", "/", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("#", "\\#", StringComparison.Ordinal).Replace("&", "\\&", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal).Replace("~", "\\~{}", StringComparison.Ordinal).Replace("$", "\\$", StringComparison.Ordinal).Replace("{", "\\%7B", StringComparison.Ordinal).Replace("}", "\\%7D", StringComparison.Ordinal).Replace("^", "\\%5E", StringComparison.Ordinal);

    private static string Formula(FormulaInline formula, bool isAlone)
    {
        string source = EmptyLines().Replace(formula.Source.Trim(), "\n");
        if (formula.MathMl is null) return $"\\texttt{{{Escape(source.ReplaceLineEndings(" "))}}}";
        if (!isAlone) return $"\\({source}\\)";
        return OwnEnvironment().IsMatch(source) ? source : $"\\[\n{source}\n\\]";
    }

    private string Inlines(List<DocInline> content, double room, bool isTitle = false, bool isLink = false)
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
                    w.Append(isTitle ? " " : "\\\\{}\n");
                    break;
                case SpanInline span:
                    string inner = Inlines(span.Content, room, isTitle, isLink);
                    if (span.Look.HasFlag(TextLook.Code) || span.Look.HasFlag(TextLook.Keyboard)) inner = $"\\texttt{{{inner}}}";
                    if (span.Look.HasFlag(TextLook.Bold)) inner = $"\\textbf{{{inner}}}";
                    if (span.Look.HasFlag(TextLook.Italic)) inner = $"\\emph{{{inner}}}";
                    if (span.Look.HasFlag(TextLook.Super)) inner = $"\\textsuperscript{{{inner}}}";
                    if (span.Look.HasFlag(TextLook.Sub)) inner = $"\\textsubscript{{{inner}}}";
                    if (span.Look.HasFlag(TextLook.Small)) inner = $"{{\\small {inner}}}";
                    if (span.Color is { } color) inner = $"\\textcolor[HTML]{{{color}}}{{{inner}}}";
                    // These three cannot look into other commands, so what is inside has to be simple.
                    bool isSimple = span.Content.TrueForAll(static i => i is TextInline);
                    if (span.Look.HasFlag(TextLook.Strike)) inner = isTitle ? inner : isSimple ? $"\\sout{{{inner}}}" : $"\\sout{{\\mbox{{{inner}}}}}";
                    if (span.Look.HasFlag(TextLook.Underline)) inner = isTitle ? inner : isSimple ? $"\\uline{{{inner}}}" : $"\\underline{{{inner}}}";
                    if (span.Look.HasFlag(TextLook.Highlight) || span.Background is not null) inner = $"\\colorbox[HTML]{{{span.Background ?? "FFFF00"}}}{{{inner}}}";
                    w.Append(inner);
                    break;
                case LinkInline link:
                    string shown = Inlines(link.Content, room, isTitle, true);
                    string? target = isLink ? null : link.Url[0] == '#' ? _headings.Contains(Uri.UnescapeDataString(link.Url[1..])) ? $"\\hyperref[{Mark(Uri.UnescapeDataString(link.Url[1..]))}]" : null : Markup.Address(link.Url) is { } address ? $"\\href{{{Url(address)}}}" : null;
                    w.Append(target is null ? shown : $"{target}{{{shown}}}");
                    break;
                case ImageInline { File: { Extension: not ".gif" } } image when _pictures.PathOf(image, static p => p.All(static c => char.IsLetterOrDigit(c) || c is ' ' or '.' or '/' or '-')) is { } path:
                    var (width, height) = image.SizeIn(room, _textHeight * 0.85);
                    w.Append($"\\includegraphics[width={Markup.Number(width * 0.75)}bp,height={Markup.Number(height * 0.75)}bp]{{{path}}}");
                    break;
                case ImageInline image:
                    w.Append(Escape($"[{(image.Alt.Length > 0 ? image.Alt : image.Url.Length > 200 ? "…" : image.Url)}]"));
                    break;
                case FormulaInline formula:
                    w.Append(Formula(formula, isAlone: false));
                    break;
                case NoteInline note when _notesShown.Add(note.Index):
                    w.Append(isTitle ? "\\protect" : "").Append($"\\footnote{{\\label{{note-{note.Index + 1}}}{Note(_content.Notes[note.Index], room)}}}");
                    break;
                case NoteInline note:
                    w.Append($"\\textsuperscript{{\\ref{{note-{note.Index + 1}}}}}");
                    break;
            }
        }
        return w.ToString();
    }

    /// <summary>A note is often the argument of another command, where neither empty lines nor blocks of code are allowed.</summary>
    private string Note(List<DocBlock> blocks, double room) => string.Join("\\endgraf\n", blocks.Select(b => EmptyLines().Replace(b is CodeTextBlock code ? string.Join("\\\\{}\n", code.Code.Split('\n').Select(static l => $"\\texttt{{{Escape(l).Replace(" ", "~", StringComparison.Ordinal)}}}")) : Block(b, room).Trim(), "\n\\endgraf\n")));

    private string Run()
    {
        foreach (var heading in DocText.Headings(_content.Blocks)) _headings.Add(heading.Id);
        string body = Blocks(_content.Blocks, _textWidth);
        bool isAsian = body.Any(static c => c is >= '\u2E80' and < '\uD800' or >= '\uF900' and < '\uFB00');
        var settings = _options.Settings;
        var (width, height) = settings.PageInMillimetres;
        return $$"""
            % Written by MarkText Revive. Compile with XeLaTeX (or LuaLaTeX).
            \documentclass[11pt]{{(isAsian ? "{ctexart}" : "{article}")}}
            {{(isAsian ? "\\ctexset{section={format=\\Large\\bfseries\\raggedright}}" : "\\usepackage{fontspec}\n\\setlength{\\parindent}{0pt}\n\\setlength{\\parskip}{6pt plus 2pt minus 1pt}")}}
            \usepackage[paperwidth={{Markup.Number(width)}}mm,paperheight={{Markup.Number(height)}}mm,top={{Markup.Number(settings.PageMarginTop)}}mm,right={{Markup.Number(settings.PageMarginRight)}}mm,bottom={{Markup.Number(settings.PageMarginBottom)}}mm,left={{Markup.Number(settings.PageMarginLeft)}}mm]{geometry}
            \usepackage{amsmath,amssymb,mathtools}
            \usepackage[version=4]{mhchem}
            \usepackage{cancel}
            \usepackage{xcolor}
            \usepackage{graphicx}
            \usepackage{array,longtable,multirow,makecell}
            \usepackage{fvextra,framed}
            \usepackage[normalem]{ulem}
            \usepackage{enumitem}
            \usepackage[hidelinks]{hyperref}
            \hypersetup{pdftitle={{{Escape(_options.Title)}}},colorlinks=true,linkcolor=link,urlcolor=link}
            \definecolor{link}{HTML}{0969DA}
            \definecolor{shadecolor}{HTML}{F6F8FA}
            \pagestyle{plain}
            \setcounter{secnumdepth}{-1}
            \setcounter{tocdepth}{5}
            \setlistdepth{20}
            \renewlist{itemize}{itemize}{20}
            \setlist[itemize]{label=\textbullet}
            \renewlist{enumerate}{enumerate}{20}
            \setlist[enumerate]{label=\arabic*.}
            \setlength{\fboxsep}{2pt}
            \emergencystretch=3em

            \begin{document}

            {{body.TrimEnd()}}

            \end{document}

            """.ReplaceLineEndings("\n");
    }
}
