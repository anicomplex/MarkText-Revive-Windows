using System.Globalization;
using System.IO.Compression;
using System.Text;
using MarkText.Revive.Core.Markdown;

namespace MarkText.Revive.Core.Export.Documents;

/// <summary>Writes .odt files, the format of LibreOffice.</summary>
internal sealed class OpenDocumentWriter
{
    private const string Header = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n";
    private const string Spaces = "xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:style=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" xmlns:table=\"urn:oasis:names:tc:opendocument:xmlns:table:1.0\" xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" xmlns:fo=\"urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0\" xmlns:svg=\"urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:meta=\"urn:oasis:names:tc:opendocument:xmlns:meta:1.0\" office:version=\"1.3\"";

    private readonly DocumentOptions _options;
    private readonly DocumentContent _content;
    private readonly StringBuilder _out = new(), _styles = new();
    private readonly Dictionary<string, string> _looks = [], _paragraphs = [];
    private readonly List<PictureFile> _pictures = [];
    private readonly List<string> _formulas = [];
    private readonly HashSet<int> _notesShown = [];
    private readonly double _textWidth, _textHeight;
    private int _lists, _tables, _frames;

    private OpenDocumentWriter(DocumentContent content, DocumentOptions options)
    {
        (_content, _options) = (content, options);
        var settings = options.Settings;
        var (width, height) = settings.PageInMillimetres;
        _textWidth = Math.Max(20, width - settings.PageMarginLeft - settings.PageMarginRight) * 96 / 25.4;
        _textHeight = Math.Max(20, height - settings.PageMarginTop - settings.PageMarginBottom) * 96 / 25.4;
    }

    public static byte[] Write(DocumentContent content, DocumentOptions options) => new OpenDocumentWriter(content, options).Run();

    private static string Millimetres(double pixels) => Markup.Number(pixels * 25.4 / 96) + "mm";

    // ---- Styles ------------------------------------------------------------------------------------------------

    /// <param name="Depth">Number of quotes around the paragraph.</param>
    private sealed record Place(string Style = "Text_20_body", int Depth = 0, string? Bar = null, bool IsTight = false, double Indent = 0);

    private string ParagraphStyle(string parent, ColumnAlignment alignment, Place place)
    {
        var w = new StringBuilder();
        if (alignment is ColumnAlignment.Center or ColumnAlignment.Right) w.Append($" fo:text-align=\"{(alignment == ColumnAlignment.Center ? "center" : "end")}\" style:justify-single-word=\"false\"");
        if (place.Depth > 0 && parent is "Quotations" or "Preformatted_20_Text") w.Append($" fo:margin-left=\"{place.Depth * 5}mm\"");
        if (place.Bar is { } bar && parent == "Quotations") w.Append($" fo:border-left=\"2pt solid #{bar}\" fo:padding-left=\"3mm\"");
        if (place.IsTight) w.Append(" fo:margin-bottom=\"0.7mm\"");
        if (w.Length == 0) return parent;
        string key = parent + w;
        if (!_paragraphs.TryGetValue(key, out string? name))
        {
            _paragraphs[key] = name = $"P{_paragraphs.Count + 1}";
            _styles.Append($"<style:style style:name=\"{name}\" style:family=\"paragraph\" style:parent-style-name=\"{parent}\"><style:paragraph-properties{w}/></style:style>");
        }
        return name;
    }

    private string LookStyle(TextLook look, string? color, string? background)
    {
        var w = new StringBuilder();
        string parent = look.HasFlag(TextLook.Code) || look.HasFlag(TextLook.Keyboard) ? " style:parent-style-name=\"Source_20_Text\"" : "";
        if (look.HasFlag(TextLook.Bold)) w.Append(" fo:font-weight=\"bold\" style:font-weight-asian=\"bold\"");
        if (look.HasFlag(TextLook.Italic)) w.Append(" fo:font-style=\"italic\" style:font-style-asian=\"italic\"");
        if (look.HasFlag(TextLook.Strike)) w.Append(" style:text-line-through-style=\"solid\" style:text-line-through-type=\"single\"");
        if (look.HasFlag(TextLook.Underline)) w.Append(" style:text-underline-style=\"solid\" style:text-underline-width=\"auto\" style:text-underline-color=\"font-color\"");
        if (look.HasFlag(TextLook.Super)) w.Append(" style:text-position=\"super 58%\"");
        else if (look.HasFlag(TextLook.Sub)) w.Append(" style:text-position=\"sub 58%\"");
        if (look.HasFlag(TextLook.Small)) w.Append(" fo:font-size=\"85%\" style:font-size-asian=\"85%\"");
        if (color is not null) w.Append($" fo:color=\"#{color}\"");
        if (background is not null || look.HasFlag(TextLook.Highlight)) w.Append($" fo:background-color=\"#{background ?? "FFFF00"}\"");
        string key = parent + w;
        if (!_looks.TryGetValue(key, out string? name))
        {
            _looks[key] = name = $"T{_looks.Count + 1}";
            _styles.Append($"<style:style style:name=\"{name}\" style:family=\"text\"{parent}><style:text-properties{w}/></style:style>");
        }
        return name;
    }

    // ---- Blocks ------------------------------------------------------------------------------------------------

    private void Paragraph(string content, Place place, string? style = null, ColumnAlignment alignment = ColumnAlignment.None) =>
        _out.Append($"<text:p text:style-name=\"{ParagraphStyle(style ?? place.Style, alignment, place)}\">").Append(content).Append("</text:p>");

    private void Blocks(IEnumerable<DocBlock> blocks, Place place)
    {
        foreach (var block in blocks) Block(block, place);
    }

    private void Block(DocBlock block, Place place)
    {
        switch (block)
        {
            case ParagraphBlock paragraph:
                Paragraph(Inlines(paragraph.Content, _textWidth - place.Indent), place, alignment: paragraph.Alignment);
                break;
            case HeadingBlock heading:
                _out.Append($"<text:h text:style-name=\"{ParagraphStyle($"Heading_20_{heading.Level}", heading.Alignment, new Place())}\" text:outline-level=\"{heading.Level}\">");
                if (heading.Id.Length > 0) _out.Append($"<text:bookmark text:name=\"{Markup.Xml(heading.Id)}\"/>");
                _out.Append(Inlines(heading.Content, _textWidth)).Append("</text:h>");
                break;
            case CodeTextBlock code:
                var text = new StringBuilder();
                bool isFirst = true;
                foreach (var line in Markup.Lines(code))
                {
                    if (!isFirst) text.Append("<text:line-break/>");
                    isFirst = false;
                    foreach (var (piece, color) in line) text.Append(color is null ? Text(piece) : $"<text:span text:style-name=\"{LookStyle(TextLook.None, color, null)}\">{Text(piece)}</text:span>");
                }
                Paragraph(text.ToString(), place with { IsTight = false }, "Preformatted_20_Text");
                break;
            case QuoteBlock quote:
                var inside = new Place("Quotations", place.Depth + 1, quote.Alert is { } alert ? DocText.AlertColor(alert) : "D1D9E0", Indent: place.Indent + 30);
                if (quote.Alert is { } title) Paragraph($"<text:span text:style-name=\"{LookStyle(TextLook.Bold, inside.Bar, null)}\">{Text(title)}</text:span>", inside);
                Blocks(quote.Content, inside);
                break;
            case ListTextBlock list:
                List(list, place);
                break;
            case TableBlock table:
                Table(table, place);
                break;
            case RuleBlock:
                Paragraph("", new Place(), "Horizontal_20_Line");
                break;
            case FormulaBlock { Formula: var formula }:
                Paragraph(Formula(formula), place, "Formula");
                break;
            case ContentsBlock { Headings: { Count: > 0 } headings }:
                Contents(headings);
                break;
        }
    }

    private void List(ListTextBlock list, Place place)
    {
        // Every item with a box is a list of its own, because the mark belongs to the list.
        for (int from = 0; from < list.Items.Count;)
        {
            var task = list.Items[from].Task;
            int to = from + 1;
            while (to < list.Items.Count && list.Items[to].Task == task) to++;
            string name = $"L{++_lists}";
            _styles.Append($"<text:list-style style:name=\"{name}\">");
            for (int level = 1; level <= 10; level++)
            {
                string space = $"<style:list-level-properties text:list-level-position-and-space-mode=\"label-alignment\"><style:list-level-label-alignment text:label-followed-by=\"listtab\" text:list-tab-stop-position=\"{level * 7}mm\" fo:text-indent=\"-6mm\" fo:margin-left=\"{level * 7 + place.Depth * 5}mm\"/></style:list-level-properties>";
                if (list.Ordered && task == TaskState.None)
                {
                    string format = list.Style switch { ListStyle.LowerAlpha => "a", ListStyle.UpperAlpha => "A", ListStyle.LowerRoman => "i", ListStyle.UpperRoman => "I", _ => "1" };
                    _styles.Append($"<text:list-level-style-number text:level=\"{level}\" style:num-format=\"{format}\" style:num-prefix=\"{(list.Delimiter == '(' ? "(" : "")}\" style:num-suffix=\"{(list.Delimiter is '(' or ')' ? ")" : ".")}\" text:start-value=\"{list.Start + from}\">{space}</text:list-level-style-number>");
                }
                else _styles.Append($"<text:list-level-style-bullet text:level=\"{level}\" text:bullet-char=\"{task switch { TaskState.Checked => "☑", TaskState.Unchecked => "☐", _ => (level % 3) switch { 1 => "•", 2 => "◦", _ => "▪" } }}\">{space}</text:list-level-style-bullet>");
            }
            _styles.Append("</text:list-style>");
            _out.Append($"<text:list text:style-name=\"{name}\">");
            for (; from < to; from++)
            {
                _out.Append("<text:list-item>");
                var inside = place with { Style = place.Depth > 0 ? "Quotations" : "List_20_Contents", IsTight = !list.IsLoose, Bar = null, Indent = place.Indent + 28 };
                var content = list.Items[from].Content;
                int done = 0;
                // Tables cannot stand in a list. In the outermost one, the list is closed before and goes on behind them.
                for (int i = 0; i < content.Count && place.Indent == 0; i++)
                {
                    if (content[i] is not TableBlock table) continue;
                    if (i > done || done == 0) Items(content[done..i], inside);
                    _out.Append(done == 0 ? "</text:list-item></text:list>" : i > done ? "</text:list-header></text:list>" : "");
                    Table(table, place with { Indent = 28 });
                    done = i + 1;
                    if (done < content.Count && content[done] is not TableBlock) _out.Append($"<text:list text:continue-numbering=\"true\" text:style-name=\"{name}\"><text:list-header>");
                }
                if (done == 0)
                {
                    Items(content, inside);
                    _out.Append("</text:list-item>");
                }
                else if (done < content.Count)
                {
                    Items(content[done..], inside);
                    _out.Append("</text:list-header>");
                }
                else _out.Append($"<text:list text:continue-numbering=\"true\" text:style-name=\"{name}\">");
            }
            _out.Append("</text:list>");
        }
    }

    /// <summary>A list item may hold paragraphs, headings and lists. Tables have to stand behind the list.</summary>
    private void Items(List<DocBlock> blocks, Place place)
    {
        if (blocks.Count == 0 || blocks[0] is ListTextBlock or TableBlock) Paragraph("", place);
        foreach (var block in blocks)
        {
            if (block is TableBlock table)
                foreach (var row in table.Rows) Paragraph(string.Join(" | ", row.Where(static c => !c.IsCovered).Select(c => Inlines(c.Content, 200))), place);
            else Block(block, block is ParagraphBlock ? place with { Depth = 0 } : place);
        }
    }

    private void Table(TableBlock table, Place place)
    {
        string name = $"Table{++_tables}";
        double room = _textWidth - place.Indent;
        bool isWide = table.IsWide(room / 7.3);
        double width = isWide ? room : Math.Min(room, table.Rows.Max(static r => r.Where(static c => c.Columns == 1).Sum(static c => DocText.WidthOf(c.Content) + 3)) * 8.6);
        _styles.Append($"<style:style style:name=\"{name}\" style:family=\"table\"><style:table-properties style:width=\"{Millimetres(width)}\" table:align=\"left\" fo:margin-left=\"{Markup.Number(place.Depth * 5 + (place.Indent == 28 ? 7 : 0))}mm\" fo:margin-bottom=\"4mm\"/></style:style>");
        var shares = table.Shares();
        for (int i = 0; i < shares.Length; i++) _styles.Append($"<style:style style:name=\"{name}.{i + 1}\" style:family=\"table-column\"><style:table-column-properties style:column-width=\"{Millimetres(width * shares[i])}\"/></style:style>");
        _out.Append($"<table:table table:name=\"{name}\" table:style-name=\"{name}\">");
        for (int i = 0; i < shares.Length; i++) _out.Append($"<table:table-column table:style-name=\"{name}.{i + 1}\"/>");
        for (int r = 0; r < table.Rows.Count; r++)
        {
            if (r == 0 && table.HeaderRows > 0) _out.Append("<table:table-header-rows>");
            _out.Append("<table:table-row>");
            for (int i = 0; i < shares.Length; i++)
            {
                var cell = table.Rows[r][i];
                if (cell.IsCovered)
                {
                    _out.Append("<table:covered-table-cell/>");
                    continue;
                }
                _out.Append($"<table:table-cell table:style-name=\"{(cell.IsHeader ? "HeaderCell" : "Cell")}\" office:value-type=\"string\"{(cell.Columns > 1 ? $" table:number-columns-spanned=\"{cell.Columns}\"" : "")}{(cell.Rows > 1 ? $" table:number-rows-spanned=\"{cell.Rows}\"" : "")}>");
                Paragraph(Inlines(cell.Content, width * shares.Skip(i).Take(cell.Columns).Sum() - 16), new Place(), cell.IsHeader ? "Table_20_Heading" : "Table_20_Contents", cell.Alignment);
                _out.Append("</table:table-cell>");
            }
            _out.Append("</table:table-row>");
            if (r == table.HeaderRows - 1) _out.Append("</table:table-header-rows>");
        }
        _out.Append("</table:table>");
    }

    private void Contents(List<Heading> headings)
    {
        Paragraph(Text(_options.ContentsTitle), new Place(), "Contents_20_Heading");
        int top = headings.Min(static h => h.Level);
        foreach (var heading in headings) Paragraph($"<text:a xlink:type=\"simple\" xlink:href=\"#{Markup.Xml(heading.Slug)}\">{Text(heading.Text)}</text:a>", new Place(), $"Contents_20_{heading.Level - top + 1}");
    }

    // ---- Text --------------------------------------------------------------------------------------------------

    /// <summary>More than one blank, tabs and line breaks are elements of their own.</summary>
    private static string Text(string text)
    {
        var w = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\t') w.Append("<text:tab/>");
            else if (text[i] == ' ' && (i == 0 || text[i - 1] == ' ' || i == text.Length - 1))
            {
                int count = 1;
                while (i + 1 < text.Length && text[i + 1] == ' ') (count, i) = (count + 1, i + 1);
                w.Append(count == 1 ? "<text:s/>" : $"<text:s text:c=\"{count}\"/>");
            }
            else w.Append(text[i] switch { '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", var c => c });
        }
        return w.ToString();
    }

    private string Inlines(List<DocInline> content, double room)
    {
        var w = new StringBuilder();
        Inlines(w, content, TextLook.None, null, null, Math.Max(20, room), false);
        return w.ToString();
    }

    private void Inlines(StringBuilder w, List<DocInline> content, TextLook look, string? color, string? background, double room, bool isLink)
    {
        foreach (var inline in content)
        {
            switch (inline)
            {
                case TextInline text:
                    w.Append(look == TextLook.None && color is null && background is null ? Text(text.Text) : $"<text:span text:style-name=\"{LookStyle(look, color, background)}\">{Text(text.Text)}</text:span>");
                    break;
                case BreakInline:
                    w.Append("<text:line-break/>");
                    break;
                case SpanInline span:
                    Inlines(w, span.Content, look | span.Look, span.Color ?? color, span.Background ?? background, room, isLink);
                    break;
                case LinkInline link:
                    string? target = isLink ? null : link.Url[0] == '#' ? "#" + Uri.UnescapeDataString(link.Url[1..]) : Markup.Address(link.Url) is { } address ? Markup.IsAbsolute(address) ? address : "../" + address : null;
                    if (target is not null) w.Append($"<text:a xlink:type=\"simple\" xlink:href=\"{Markup.Xml(target)}\">");
                    Inlines(w, link.Content, look, color, background, room, true);
                    if (target is not null) w.Append("</text:a>");
                    break;
                case ImageInline { File: { } file } image:
                    int at = _pictures.IndexOf(file);
                    if (at < 0)
                    {
                        at = _pictures.Count;
                        _pictures.Add(file);
                    }
                    var (width, height) = image.SizeIn(room, _textHeight * 0.9);
                    w.Append($"<draw:frame draw:name=\"Picture{++_frames}\" text:anchor-type=\"as-char\" svg:width=\"{Millimetres(width)}\" svg:height=\"{Millimetres(height)}\"><draw:image xlink:href=\"Pictures/{at + 1}{file.Extension}\" xlink:type=\"simple\" xlink:show=\"embed\" xlink:actuate=\"onLoad\"/><svg:title>{Markup.Xml(image.Alt)}</svg:title></draw:frame>");
                    break;
                case ImageInline image:
                    w.Append($"<text:span text:style-name=\"{LookStyle(look, "6A737D", null)}\">{Text($"[{(image.Alt.Length > 0 ? image.Alt : image.Url.Length > 200 ? "…" : image.Url)}]")}</text:span>");
                    break;
                case FormulaInline formula:
                    w.Append(Formula(formula));
                    break;
                case NoteInline note when _notesShown.Add(note.Index):
                    w.Append($"<text:note text:id=\"ftn{note.Index + 1}\" text:note-class=\"footnote\"><text:note-citation>{note.Index + 1}</text:note-citation><text:note-body>");
                    int start = _out.Length;
                    Blocks(_content.Notes[note.Index], new Place("Footnote"));
                    w.Append(_out, start, _out.Length - start).Append("</text:note-body></text:note>");
                    _out.Length = start;
                    break;
                case NoteInline note:
                    w.Append($"<text:span text:style-name=\"{LookStyle(TextLook.Super, null, null)}\"><text:note-ref text:note-class=\"footnote\" text:reference-format=\"text\" text:ref-name=\"ftn{note.Index + 1}\">{note.Index + 1}</text:note-ref></text:span>");
                    break;
            }
        }
    }

    private string Formula(FormulaInline formula)
    {
        if (formula.MathMl is null) return $"<text:span text:style-name=\"{LookStyle(TextLook.Code, null, null)}\">{Text(formula.Source)}</text:span>";
        _formulas.Add(StarMath.Annotate(formula.MathMl));
        return $"<draw:frame draw:style-name=\"FormulaFrame\" draw:name=\"Formula{_formulas.Count}\" text:anchor-type=\"as-char\"><draw:object xlink:href=\"./Formula-{_formulas.Count}\" xlink:type=\"simple\" xlink:show=\"embed\" xlink:actuate=\"onLoad\"/></draw:frame>";
    }

    // ---- Package -----------------------------------------------------------------------------------------------

    private byte[] Run()
    {
        Blocks(_content.Blocks, new Place());
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            const string Type = "application/vnd.oasis.opendocument.text";
            // Programs recognize the file by this entry, which has to be the first one and not compressed.
            zip.Add("mimetype", Encoding.ASCII.GetBytes(Type), isStored: true);
            var manifest = new StringBuilder($"{Header}<manifest:manifest xmlns:manifest=\"urn:oasis:names:tc:opendocument:xmlns:manifest:1.0\" manifest:version=\"1.3\"><manifest:file-entry manifest:full-path=\"/\" manifest:version=\"1.3\" manifest:media-type=\"{Type}\"/>");
            void Entry(string path, string type) => manifest.Append($"<manifest:file-entry manifest:full-path=\"{path}\" manifest:media-type=\"{type}\"/>");
            foreach (var (name, content) in new[]
            {
                ("content.xml", $"{Header}<office:document-content {Spaces}><office:automatic-styles>{_styles}{Fixed}</office:automatic-styles><office:body><office:text>{_out}</office:text></office:body></office:document-content>"),
                ("styles.xml", Styles()),
                ("meta.xml", $"{Header}<office:document-meta {Spaces}><office:meta><dc:title>{Markup.Xml(_options.Title)}</dc:title><meta:creation-date>{DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)}</meta:creation-date></office:meta></office:document-meta>"),
            })
            {
                zip.Add(name, content);
                Entry(name, "text/xml");
            }
            for (int i = 0; i < _pictures.Count; i++)
            {
                zip.Add($"Pictures/{i + 1}{_pictures[i].Extension}", _pictures[i].Bytes, isStored: true);
                Entry($"Pictures/{i + 1}{_pictures[i].Extension}", _pictures[i].MediaType);
            }
            for (int i = 0; i < _formulas.Count; i++)
            {
                zip.Add($"Formula-{i + 1}/content.xml", Header + _formulas[i]);
                Entry($"Formula-{i + 1}/content.xml", "text/xml");
                Entry($"Formula-{i + 1}/", "application/vnd.oasis.opendocument.formula");
            }
            zip.Add("META-INF/manifest.xml", manifest.Append("</manifest:manifest>").ToString());
        }
        return stream.ToArray();
    }

    private const string Fixed = "<style:style style:name=\"Cell\" style:family=\"table-cell\"><style:table-cell-properties fo:padding=\"1.4mm\" fo:border=\"0.5pt solid #D1D9E0\"/></style:style><style:style style:name=\"HeaderCell\" style:family=\"table-cell\"><style:table-cell-properties fo:padding=\"1.4mm\" fo:border=\"0.5pt solid #D1D9E0\" fo:background-color=\"#F6F8FA\"/></style:style><style:style style:name=\"FormulaFrame\" style:family=\"graphic\"><style:graphic-properties style:vertical-pos=\"middle\" style:vertical-rel=\"text\"/></style:style>";

    private string Styles()
    {
        var settings = _options.Settings;
        var (width, height) = settings.PageInMillimetres;
        string[] language = _options.Language.Split('-', 2);
        bool isAsian = language[0] is "zh" or "ja" or "ko";
        const string Fonts = " style:font-name=\"Segoe UI\" fo:font-family=\"'Segoe UI'\" style:font-family-asian=\"'Microsoft YaHei'\"", Code = " fo:font-family=\"Consolas\" style:font-family-asian=\"'Microsoft YaHei'\"";
        var w = new StringBuilder($"{Header}<office:document-styles {Spaces}><office:font-face-decls><style:font-face style:name=\"Segoe UI\" svg:font-family=\"'Segoe UI'\"/></office:font-face-decls><office:styles><style:default-style style:family=\"paragraph\"><style:paragraph-properties fo:line-height=\"125%\" style:tab-stop-distance=\"7.5mm\"/><style:text-properties{Fonts} fo:font-size=\"10.5pt\" style:font-size-asian=\"10.5pt\" fo:language=\"{(isAsian ? "en" : Markup.Xml(language[0]))}\" fo:country=\"{(isAsian ? "US" : language.Length > 1 ? Markup.Xml(language[1]) : "none")}\" style:language-asian=\"{(isAsian ? language[0] : "zh")}\" style:country-asian=\"{(isAsian && language.Length > 1 ? Markup.Xml(language[1]) : "CN")}\"/></style:default-style><style:style style:name=\"Standard\" style:family=\"paragraph\" style:class=\"text\"/>");
        Style("Text body", "fo:margin-bottom=\"2.5mm\" fo:margin-top=\"0mm\"", "");
        Style("List Contents", "fo:margin-bottom=\"2.5mm\"", "");
        double[] sizes = [20, 16, 13.5, 11.5, 10.5, 10];
        for (int i = 0; i < 6; i++)
            w.Append($"<style:style style:name=\"Heading_20_{i + 1}\" style:display-name=\"Heading {i + 1}\" style:family=\"paragraph\" style:parent-style-name=\"Standard\" style:next-style-name=\"Text_20_body\" style:default-outline-level=\"{i + 1}\" style:class=\"text\"><style:paragraph-properties fo:margin-top=\"5mm\" fo:margin-bottom=\"2mm\" fo:keep-with-next=\"always\"/><style:text-properties fo:font-size=\"{Markup.Number(sizes[i])}pt\" style:font-size-asian=\"{Markup.Number(sizes[i])}pt\" fo:font-weight=\"bold\" style:font-weight-asian=\"bold\"/></style:style>");
        Style("Quotations", "fo:margin-bottom=\"0mm\" fo:padding-bottom=\"1.2mm\" fo:padding-top=\"0.6mm\"", "fo:color=\"#59636E\"");
        Style("Preformatted Text", "fo:margin-top=\"2mm\" fo:margin-bottom=\"4mm\" fo:background-color=\"#F6F8FA\" fo:padding=\"2.5mm\" fo:border=\"0.5pt solid #F6F8FA\" fo:text-align=\"start\"", Code.Trim() + " fo:font-size=\"9pt\" style:font-size-asian=\"9pt\"");
        Style("Table Contents", "", "");
        Style("Table Heading", "", "fo:font-weight=\"bold\" style:font-weight-asian=\"bold\"");
        Style("Formula", "fo:text-align=\"center\" style:justify-single-word=\"false\" fo:margin-top=\"2mm\" fo:margin-bottom=\"3mm\"", "");
        Style("Horizontal Line", "fo:margin-top=\"2mm\" fo:margin-bottom=\"5mm\" fo:border-bottom=\"1pt solid #D1D9E0\"", "fo:font-size=\"4pt\"");
        Style("Footnote", "fo:margin-left=\"4mm\" fo:text-indent=\"-4mm\"", "fo:font-size=\"9pt\" style:font-size-asian=\"9pt\"");
        Style("Contents Heading", "fo:margin-bottom=\"2mm\"", "fo:font-size=\"12pt\" style:font-size-asian=\"12pt\" fo:font-weight=\"bold\" style:font-weight-asian=\"bold\"");
        for (int i = 0; i < 6; i++) Style($"Contents {i + 1}", $"fo:margin-left=\"{i * 4}mm\" fo:margin-bottom=\"0.7mm\"", "");
        w.Append($"<style:style style:name=\"Source_20_Text\" style:display-name=\"Source Text\" style:family=\"text\"><style:text-properties{Code} fo:font-size=\"90%\" style:font-size-asian=\"90%\" fo:background-color=\"#F0F1F2\"/></style:style><style:style style:name=\"Internet_20_link\" style:display-name=\"Internet link\" style:family=\"text\"><style:text-properties fo:color=\"#0969DA\" style:text-underline-style=\"solid\"/></style:style>");
        w.Append("<text:notes-configuration text:note-class=\"footnote\" style:num-format=\"1\" text:start-value=\"0\" text:footnotes-position=\"page\"/></office:styles><office:automatic-styles>");
        w.Append($"<style:page-layout style:name=\"Page\"><style:page-layout-properties fo:page-width=\"{Markup.Number(width)}mm\" fo:page-height=\"{Markup.Number(height)}mm\" style:print-orientation=\"{(settings.IsLandscape ? "landscape" : "portrait")}\" fo:margin-top=\"{Markup.Number(settings.PageMarginTop)}mm\" fo:margin-bottom=\"{Markup.Number(settings.PageMarginBottom)}mm\" fo:margin-left=\"{Markup.Number(settings.PageMarginLeft)}mm\" fo:margin-right=\"{Markup.Number(settings.PageMarginRight)}mm\"/></style:page-layout></office:automatic-styles><office:master-styles><style:master-page style:name=\"Standard\" style:page-layout-name=\"Page\"/></office:master-styles></office:document-styles>");
        return w.ToString();

        void Style(string name, string paragraph, string text) =>
            w.Append($"<style:style style:name=\"{name.Replace(" ", "_20_", StringComparison.Ordinal)}\" style:display-name=\"{name}\" style:family=\"paragraph\" style:parent-style-name=\"Standard\"><style:paragraph-properties {paragraph}/><style:text-properties {text}/></style:style>");
    }
}
