using System.Globalization;
using System.IO.Compression;
using System.Text;
using MarkText.Revive.Core.Markdown;

namespace MarkText.Revive.Core.Export.Documents;

/// <summary>Writes .docx files with the styles, lists, tables, notes and formulas that Word itself would use.</summary>
internal sealed class WordWriter
{
    private const string Header = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n";
    private const string Spaces = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\" xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"";
    private const string Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const int Step = 420, TaskList = 1, DoneList = 2;

    private readonly DocumentOptions _options;
    private readonly DocumentContent _content;
    private readonly List<(string Type, string Target, bool IsExternal)> _bodyLinks = [], _noteLinks = [];
    private readonly List<PictureFile> _pictures = [];
    private readonly List<string> _lists = [];
    private readonly Dictionary<string, string> _marks = [];
    private readonly HashSet<int> _notesShown = [];
    private readonly double _textWidth, _textHeight;
    private StringBuilder _out = new();
    private List<(string Type, string Target, bool IsExternal)> _links;
    private int _drawings;

    private WordWriter(DocumentContent content, DocumentOptions options)
    {
        (_content, _options, _links) = (content, options, _bodyLinks);
        var settings = options.Settings;
        var (width, height) = settings.PageInMillimetres;
        _textWidth = Math.Max(20, width - settings.PageMarginLeft - settings.PageMarginRight) * 96 / 25.4;
        _textHeight = Math.Max(20, height - settings.PageMarginTop - settings.PageMarginBottom) * 96 / 25.4;
    }

    public static byte[] Write(DocumentContent content, DocumentOptions options) => new WordWriter(content, options).Run();

    // ---- Paragraphs --------------------------------------------------------------------------------------------

    /// <summary>What the blocks around a paragraph ask of it. Lengths are in twentieths of a point.</summary>
    private sealed record Place(int Indent = 0, string? Bar = null, int List = 0, int Level = 0, bool IsTight = false, string? Style = null);

    private void Paragraph(string content, Place place, string? style = null, ColumnAlignment alignment = ColumnAlignment.None, string extra = "")
    {
        style ??= place.Style;
        _out.Append("<w:p><w:pPr>");
        if (style is not null) _out.Append($"<w:pStyle w:val=\"{style}\"/>");
        if (place.List > 0) _out.Append($"<w:numPr><w:ilvl w:val=\"{Math.Min(8, place.Level)}\"/><w:numId w:val=\"{place.List}\"/></w:numPr>");
        if (place.Bar is { } bar && style != "SourceCode") _out.Append($"<w:pBdr><w:left w:val=\"single\" w:sz=\"18\" w:space=\"9\" w:color=\"{bar}\"/></w:pBdr>");
        if (place.IsTight) _out.Append("<w:spacing w:after=\"40\"/>");
        if (place.List > 0) _out.Append($"<w:ind w:left=\"{place.Indent}\" w:hanging=\"{Step - 60}\"/>");
        else if (place.Indent > 0) _out.Append($"<w:ind w:left=\"{place.Indent}\"/>");
        _out.Append(extra);
        if (alignment is ColumnAlignment.Center or ColumnAlignment.Right) _out.Append($"<w:jc w:val=\"{(alignment == ColumnAlignment.Center ? "center" : "right")}\"/>");
        _out.Append("</w:pPr>").Append(content).Append("</w:p>");
    }

    private void Blocks(List<DocBlock> blocks, Place place)
    {
        for (int i = 0; i < blocks.Count; i++)
        {
            Block(blocks[i], place);
            // Only the first paragraph of an item has its mark.
            place = place with { List = 0 };
        }
    }

    private void Block(DocBlock block, Place place)
    {
        switch (block)
        {
            case ParagraphBlock paragraph:
                Paragraph(Inlines(paragraph.Content, place), place, alignment: paragraph.Alignment);
                break;
            case HeadingBlock heading:
                Paragraph(Marked(heading.Id, Inlines(heading.Content, place)), place with { IsTight = false }, "Heading" + heading.Level, heading.Alignment);
                break;
            case CodeTextBlock code:
                Paragraph(Code(code), place with { IsTight = false }, "SourceCode");
                break;
            case QuoteBlock quote:
                if (place.List > 0) Paragraph("", place);
                string bar = quote.Alert is { } alert ? DocText.AlertColor(alert) : "D1D9E0";
                var inside = new Place(place.Indent + 260, bar, Style: "Quote");
                if (quote.Alert is { } title) Paragraph($"<w:r><w:rPr><w:b/><w:color w:val=\"{bar}\"/></w:rPr><w:t>{Markup.Xml(title)}</w:t></w:r>", inside, extra: "");
                Blocks(quote.Content, inside);
                break;
            case ListTextBlock list:
                if (place.List > 0) Paragraph("", place);
                List(list, place);
                break;
            case TableBlock table:
                if (place.List > 0) Paragraph("", place);
                Table(table, place);
                break;
            case RuleBlock:
                Paragraph("", place, "HorizontalLine");
                break;
            case FormulaBlock { Formula: var formula }:
                if (formula.MathMl is null) Paragraph(Text(formula.Source, "<w:rStyle w:val=\"VerbatimChar\"/>"), place, alignment: ColumnAlignment.Center);
                else Paragraph($"<m:oMathPara><m:oMath>{OfficeMath.From(formula.MathMl)}</m:oMath></m:oMathPara>", place);
                break;
            case ContentsBlock contents:
                Contents(contents.Headings, place);
                break;
        }
    }

    private void List(ListTextBlock list, Place place)
    {
        // The level counts from the outermost list, so that every depth gets a mark of its own.
        int level = place.Level, indent = place.Indent + Step, id = NewList(list, level);
        foreach (var item in list.Items)
        {
            bool isEnd = level == 0 && ReferenceEquals(item, list.Items[^1]);
            int marks = item.Task switch { TaskState.Unchecked => TaskList, TaskState.Checked => DoneList, _ => id };
            var inside = new Place(indent, place.Bar, marks, level, !list.IsLoose && !(isEnd && item.Content.Count < 2), place.Style);
            if (item.Content.Count == 0 || item.Content[0] is ListTextBlock or TableBlock or QuoteBlock) Paragraph("", inside);
            else
            {
                Block(item.Content[0], inside);
                Blocks(item.Content[1..], inside with { List = 0, Level = level + 1 });
                continue;
            }
            Blocks(item.Content, inside with { List = 0, Level = level + 1 });
        }
    }

    private int NewList(ListTextBlock list, int level)
    {
        string format = !list.Ordered ? "bullet" : list.Style switch { ListStyle.LowerAlpha => "lowerLetter", ListStyle.UpperAlpha => "upperLetter", ListStyle.LowerRoman => "lowerRoman", ListStyle.UpperRoman => "upperRoman", _ => "decimal" };
        string number = $"%{Math.Min(8, level) + 1}";
        string text = !list.Ordered ? (level % 3) switch { 0 => "•", 1 => "◦", _ => "▪" } : list.Delimiter switch { ')' => number + ")", '(' => $"({number})", _ => number + "." };
        _lists.Add($"<w:lvl w:ilvl=\"{Math.Min(8, level)}\"><w:start w:val=\"{list.Start}\"/><w:numFmt w:val=\"{format}\"/><w:lvlText w:val=\"{text}\"/><w:lvlJc w:val=\"left\"/><w:pPr><w:ind w:left=\"{Step}\" w:hanging=\"{Step - 60}\"/></w:pPr></w:lvl>");
        return DoneList + _lists.Count;
    }

    private void Table(TableBlock table, Place place)
    {
        double room = _textWidth * 15 - place.Indent;
        bool isWide = table.IsWide(room / 110);
        var shares = table.Shares();
        var widths = shares.Select(s => (int)(s * (isWide ? room : Math.Min(room, table.Rows.Max(static r => r.Where(static c => c.Columns == 1).Sum(static c => DocText.WidthOf(c.Content) + 3)) * 130)))).Select(static w => Math.Max(300, w)).ToArray();
        _out.Append($"<w:tbl><w:tblPr><w:tblStyle w:val=\"MarkdownTable\"/><w:tblW w:w=\"{(isWide ? 5000 : 0)}\" w:type=\"{(isWide ? "pct" : "auto")}\"/>{(place.Indent > 0 ? $"<w:tblInd w:w=\"{place.Indent}\" w:type=\"dxa\"/>" : "")}<w:tblLook w:val=\"0020\" w:firstRow=\"{(table.HeaderRows > 0 ? 1 : 0)}\" w:lastRow=\"0\" w:firstColumn=\"0\" w:lastColumn=\"0\" w:noHBand=\"1\" w:noVBand=\"1\"/></w:tblPr><w:tblGrid>");
        foreach (int width in widths) _out.Append($"<w:gridCol w:w=\"{width}\"/>");
        _out.Append("</w:tblGrid>");
        for (int r = 0; r < table.Rows.Count; r++)
        {
            _out.Append("<w:tr><w:trPr><w:cantSplit/>").Append(r < table.HeaderRows ? "<w:tblHeader/>" : "").Append("</w:trPr>");
            var row = table.Rows[r];
            for (int i = 0; i < row.Length; i++)
            {
                var cell = row[i];
                // A cell that is covered from the left does not exist, one that is covered from above goes on.
                var (owner, isFirstColumn) = Owner(table, r, i);
                if (!isFirstColumn) continue;
                _out.Append($"<w:tc><w:tcPr><w:tcW w:w=\"{widths.Skip(i).Take(owner.Columns).Sum()}\" w:type=\"dxa\"/>");
                if (owner.Columns > 1) _out.Append($"<w:gridSpan w:val=\"{owner.Columns}\"/>");
                if (owner.Rows > 1) _out.Append(cell.IsCovered ? "<w:vMerge/>" : "<w:vMerge w:val=\"restart\"/>");
                _out.Append("</w:tcPr>");
                var inside = new Place(IsTight: true);
                string content = Inlines(cell.Content, inside, widths[i] / 15.0 * owner.Columns, cell.IsHeader ? "<w:b/>" : "");
                Paragraph(content, new Place(Style: "TableText"), alignment: cell.Alignment);
                _out.Append("</w:tc>");
            }
            _out.Append("</w:tr>");
        }
        _out.Append("</w:tbl>");
        // Without a paragraph between them, Word makes one table of two.
        _out.Append("<w:p><w:pPr><w:spacing w:after=\"0\" w:line=\"160\" w:lineRule=\"exact\"/></w:pPr></w:p>");
    }

    /// <summary>The cell that a place belongs to, and whether the place is in its first column.</summary>
    private static (TableCell Cell, bool IsFirstColumn) Owner(TableBlock table, int row, int column)
    {
        if (!table.Rows[row][column].IsCovered) return (table.Rows[row][column], true);
        for (int r = row; r >= 0; r--)
            for (int c = column; c >= 0; c--)
                if (table.Rows[r][c] is { IsCovered: false } cell && r + cell.Rows > row && c + cell.Columns > column) return (cell, c == column);
        return (table.Rows[row][column], true);
    }

    private string Code(CodeTextBlock code)
    {
        var w = new StringBuilder();
        bool isFirst = true;
        foreach (var line in Markup.Lines(code))
        {
            if (!isFirst) w.Append("<w:r><w:br/></w:r>");
            isFirst = false;
            foreach (var (text, color) in line) w.Append(Text(text, color is null ? "" : $"<w:color w:val=\"{color}\"/>"));
        }
        return w.ToString();
    }

    private void Contents(List<Heading> headings, Place place)
    {
        if (headings.Count == 0) return;
        Paragraph(Text(_options.ContentsTitle, ""), place, "TOCHeading");
        int top = headings.Min(static h => h.Level);
        for (int i = 0; i < headings.Count; i++)
        {
            var w = new StringBuilder();
            // Word fills in the page numbers when the field is updated.
            if (i == 0) w.Append("<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText xml:space=\"preserve\"> TOC \\o \"1-6\" \\h \\z \\u </w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r>");
            w.Append($"<w:hyperlink w:anchor=\"{Mark(headings[i].Slug)}\" w:history=\"1\">{Text(headings[i].Text, "")}</w:hyperlink>");
            if (i == headings.Count - 1) w.Append("<w:r><w:fldChar w:fldCharType=\"end\"/></w:r>");
            Paragraph(w.ToString(), place, $"TOC{headings[i].Level - top + 1}", extra: i == headings.Count - 1 ? "<w:spacing w:after=\"200\"/>" : "");
        }
    }

    // ---- Text --------------------------------------------------------------------------------------------------

    /// <summary>Names of places may only have 40 letters and digits in Word.</summary>
    private string Mark(string id)
    {
        if (!_marks.TryGetValue(id, out string? mark)) _marks[id] = mark = $"section_{_marks.Count + 1}";
        return mark;
    }

    private string Marked(string id, string content)
    {
        if (id.Length == 0) return content;
        string name = Mark(id);
        int number = int.Parse(name.AsSpan(8), CultureInfo.InvariantCulture);
        return $"<w:bookmarkStart w:id=\"{number}\" w:name=\"{name}\"/>{content}<w:bookmarkEnd w:id=\"{number}\"/>";
    }

    private static string Text(string text, string look)
    {
        var w = new StringBuilder();
        foreach (var part in text.Split('\t').Select(static (t, i) => (Text: t, HasTab: i > 0)))
        {
            if (part.Text.Length == 0 && !part.HasTab) continue;
            w.Append("<w:r>").Append(look.Length > 0 ? $"<w:rPr>{look}</w:rPr>" : "").Append(part.HasTab ? "<w:tab/>" : "");
            if (part.Text.Length > 0) w.Append("<w:t xml:space=\"preserve\">").Append(Markup.Xml(part.Text)).Append("</w:t>");
            w.Append("</w:r>");
        }
        return w.ToString();
    }

    private string Inlines(List<DocInline> content, Place place, double? room = null, string look = "")
    {
        var w = new StringBuilder();
        Inlines(w, content, default, null, null, look, room ?? _textWidth - place.Indent / 15.0, isLink: false);
        return w.ToString();
    }

    /// <summary>The elements have to stand in the order of the schema.</summary>
    private static string LookOf(TextLook look, string? color, string? background, string extra, bool isLink)
    {
        var w = new StringBuilder();
        if (look.HasFlag(TextLook.Code) || look.HasFlag(TextLook.Keyboard)) w.Append("<w:rStyle w:val=\"VerbatimChar\"/>");
        else if (isLink) w.Append("<w:rStyle w:val=\"Hyperlink\"/>");
        if (look.HasFlag(TextLook.Bold) || extra.Length > 0) w.Append("<w:b/>");
        if (look.HasFlag(TextLook.Italic)) w.Append("<w:i/>");
        if (look.HasFlag(TextLook.Strike)) w.Append("<w:strike/>");
        if (color is not null) w.Append($"<w:color w:val=\"{color}\"/>");
        if (look.HasFlag(TextLook.Small)) w.Append("<w:sz w:val=\"17\"/>");
        if (look.HasFlag(TextLook.Highlight)) w.Append("<w:highlight w:val=\"yellow\"/>");
        if (look.HasFlag(TextLook.Underline)) w.Append("<w:u w:val=\"single\"/>");
        if (background is not null) w.Append($"<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{background}\"/>");
        if (look.HasFlag(TextLook.Super)) w.Append("<w:vertAlign w:val=\"superscript\"/>");
        else if (look.HasFlag(TextLook.Sub)) w.Append("<w:vertAlign w:val=\"subscript\"/>");
        return w.ToString();
    }

    private void Inlines(StringBuilder w, List<DocInline> content, TextLook look, string? color, string? background, string extra, double room, bool isLink)
    {
        foreach (var inline in content)
        {
            switch (inline)
            {
                case TextInline text:
                    w.Append(Text(text.Text, LookOf(look, color, background, extra, isLink)));
                    break;
                case BreakInline:
                    w.Append("<w:r><w:br/></w:r>");
                    break;
                case SpanInline span:
                    Inlines(w, span.Content, look | span.Look, span.Color ?? color, span.Background ?? background, extra, room, isLink);
                    break;
                case LinkInline link:
                    string? target = isLink ? null : link.Url[0] == '#' ? $"w:anchor=\"{Mark(Uri.UnescapeDataString(link.Url[1..]))}\"" : Markup.Address(link.Url) is { } address ? $"r:id=\"{Relation("hyperlink", address, true)}\"" : null;
                    if (target is not null) w.Append($"<w:hyperlink {target} w:history=\"1\">");
                    Inlines(w, link.Content, look, color, background, extra, room, isLink: true);
                    if (target is not null) w.Append("</w:hyperlink>");
                    break;
                case ImageInline { File: { } file } image:
                    var (width, height) = image.SizeIn(room, _textHeight * 0.9);
                    w.Append(Drawing(file, image.Alt, width, height));
                    break;
                case ImageInline image:
                    w.Append(Text($"[{(image.Alt.Length > 0 ? image.Alt : image.Url.Length > 200 ? "…" : image.Url)}]", LookOf(look, "6A737D", null, extra, false)));
                    break;
                case FormulaInline { MathMl: { } math }:
                    w.Append("<m:oMath>").Append(OfficeMath.From(math)).Append("</m:oMath>");
                    break;
                case FormulaInline formula:
                    w.Append(Text(formula.Source, "<w:rStyle w:val=\"VerbatimChar\"/>"));
                    break;
                case NoteInline note:
                    // Word cannot refer to the same note twice.
                    if (ReferenceEquals(_links, _bodyLinks) && _notesShown.Add(note.Index)) w.Append($"<w:r><w:rPr><w:rStyle w:val=\"FootnoteReference\"/></w:rPr><w:footnoteReference w:id=\"{note.Index + 1}\"/></w:r>");
                    else w.Append(Text((note.Index + 1).ToString(CultureInfo.InvariantCulture), "<w:rStyle w:val=\"FootnoteReference\"/>"));
                    break;
            }
        }
    }

    private string Relation(string type, string target, bool isExternal)
    {
        int at = _links.IndexOf((type, target, isExternal));
        if (at < 0)
        {
            at = _links.Count;
            _links.Add((type, target, isExternal));
        }
        return $"rLink{at + 1}";
    }

    private string Drawing(PictureFile file, string alt, double width, double height)
    {
        int at = _pictures.IndexOf(file);
        if (at < 0)
        {
            at = _pictures.Count;
            _pictures.Add(file);
        }
        string id = Relation("image", $"media/image{at + 1}{file.Extension}", false), size = $"cx=\"{(long)(width * 9525)}\" cy=\"{(long)(height * 9525)}\"";
        int number = ++_drawings;
        return $"<w:r><w:drawing><wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\"><wp:extent {size}/><wp:docPr id=\"{number}\" name=\"Picture {number}\" descr=\"{Markup.Xml(alt)}\"/><wp:cNvGraphicFramePr><a:graphicFrameLocks noChangeAspect=\"1\"/></wp:cNvGraphicFramePr><a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><pic:pic><pic:nvPicPr><pic:cNvPr id=\"{number}\" name=\"Picture {number}\"/><pic:cNvPicPr/></pic:nvPicPr><pic:blipFill><a:blip r:embed=\"{id}\"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill><pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext {size}/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></pic:spPr></pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r>";
    }

    // ---- Package -----------------------------------------------------------------------------------------------

    private byte[] Run()
    {
        Blocks(_content.Blocks, new Place());
        string body = _out.ToString();
        _out = new StringBuilder();
        _links = _noteLinks;
        for (int i = 0; i < _content.Notes.Count; i++)
        {
            _out.Append($"<w:footnote w:id=\"{i + 1}\">");
            const string Number = "<w:r><w:rPr><w:rStyle w:val=\"FootnoteReference\"/></w:rPr><w:footnoteRef/></w:r><w:r><w:t xml:space=\"preserve\"> </w:t></w:r>";
            var place = new Place(Style: "FootnoteText");
            if (_content.Notes[i] is [ParagraphBlock first, .. var rest])
            {
                Paragraph(Number + Inlines(first.Content, place), place);
                Blocks(rest, place);
            }
            else
            {
                Paragraph(Number, place);
                Blocks(_content.Notes[i], place);
            }
            _out.Append("</w:footnote>");
        }
        string notes = _out.ToString();
        var settings = _options.Settings;
        var (width, height) = settings.PageInMillimetres;
        static int Twips(double millimetres) => (int)Math.Round(Math.Max(0, millimetres) * 1440 / 25.4);
        string section = $"<w:sectPr><w:pgSz w:w=\"{Twips(width)}\" w:h=\"{Twips(height)}\"{(settings.IsLandscape ? " w:orient=\"landscape\"" : "")}/><w:pgMar w:top=\"{Twips(settings.PageMarginTop)}\" w:right=\"{Twips(settings.PageMarginRight)}\" w:bottom=\"{Twips(settings.PageMarginBottom)}\" w:left=\"{Twips(settings.PageMarginLeft)}\" w:header=\"400\" w:footer=\"400\" w:gutter=\"0\"/></w:sectPr>";
        string now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            const string Word = "application/vnd.openxmlformats-officedocument.wordprocessingml.";
            zip.Add("[Content_Types].xml", $"{Header}<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"png\" ContentType=\"image/png\"/><Default Extension=\"jpg\" ContentType=\"image/jpeg\"/><Default Extension=\"gif\" ContentType=\"image/gif\"/><Override PartName=\"/word/document.xml\" ContentType=\"{Word}document.main+xml\"/><Override PartName=\"/word/styles.xml\" ContentType=\"{Word}styles+xml\"/><Override PartName=\"/word/settings.xml\" ContentType=\"{Word}settings+xml\"/><Override PartName=\"/word/numbering.xml\" ContentType=\"{Word}numbering+xml\"/><Override PartName=\"/word/footnotes.xml\" ContentType=\"{Word}footnotes+xml\"/><Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/></Types>");
            zip.Add("_rels/.rels", $"{Header}<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"{Relations}/officeDocument\" Target=\"word/document.xml\"/><Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/></Relationships>");
            zip.Add("docProps/core.xml", $"{Header}<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"><dc:title>{Markup.Xml(_options.Title)}</dc:title><dcterms:created xsi:type=\"dcterms:W3CDTF\">{now}</dcterms:created><dcterms:modified xsi:type=\"dcterms:W3CDTF\">{now}</dcterms:modified></cp:coreProperties>");
            zip.Add("word/document.xml", $"{Header}<w:document {Spaces}><w:body>{body}{section}</w:body></w:document>");
            zip.Add("word/footnotes.xml", $"{Header}<w:footnotes {Spaces}><w:footnote w:type=\"separator\" w:id=\"-1\"><w:p><w:r><w:separator/></w:r></w:p></w:footnote><w:footnote w:type=\"continuationSeparator\" w:id=\"0\"><w:p><w:r><w:continuationSeparator/></w:r></w:p></w:footnote>{notes}</w:footnotes>");
            zip.Add("word/settings.xml", $"{Header}<w:settings {Spaces}><w:defaultTabStop w:val=\"420\"/><w:footnotePr><w:footnote w:id=\"-1\"/><w:footnote w:id=\"0\"/></w:footnotePr><w:compat><w:compatSetting w:name=\"compatibilityMode\" w:uri=\"http://schemas.microsoft.com/office/word\" w:val=\"15\"/></w:compat><m:mathPr><m:mathFont m:val=\"Cambria Math\"/><m:defJc m:val=\"center\"/></m:mathPr></w:settings>");
            zip.Add("word/styles.xml", Styles());
            zip.Add("word/numbering.xml", Numbering());
            zip.Add("word/_rels/document.xml.rels", Links(_bodyLinks, "styles", "settings", "numbering", "footnotes"));
            zip.Add("word/_rels/footnotes.xml.rels", Links(_noteLinks));
            for (int i = 0; i < _pictures.Count; i++) zip.Add($"word/media/image{i + 1}{_pictures[i].Extension}", _pictures[i].Bytes, isStored: true);
        }
        return stream.ToArray();
    }

    private static string Links(List<(string Type, string Target, bool IsExternal)> links, params ReadOnlySpan<string> parts)
    {
        var w = new StringBuilder(Header + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
        foreach (string part in parts) w.Append($"<Relationship Id=\"rPart_{part}\" Type=\"{Relations}/{part}\" Target=\"{part}.xml\"/>");
        for (int i = 0; i < links.Count; i++) w.Append($"<Relationship Id=\"rLink{i + 1}\" Type=\"{Relations}/{links[i].Type}\" Target=\"{Markup.Xml(links[i].Target)}\"{(links[i].IsExternal ? " TargetMode=\"External\"" : "")}/>");
        return w.Append("</Relationships>").ToString();
    }

    private string Numbering()
    {
        var w = new StringBuilder($"{Header}<w:numbering {Spaces}>");
        var kinds = new List<string>();
        foreach (string mark in (string[])["☐", "☑"])
            kinds.Add(string.Concat(Enumerable.Range(0, 9).Select(i => $"<w:lvl w:ilvl=\"{i}\"><w:start w:val=\"1\"/><w:numFmt w:val=\"bullet\"/><w:lvlText w:val=\"{mark}\"/><w:lvlJc w:val=\"left\"/><w:pPr><w:ind w:left=\"{Step}\" w:hanging=\"{Step - 60}\"/></w:pPr><w:rPr><w:rFonts w:ascii=\"Segoe UI Symbol\" w:hAnsi=\"Segoe UI Symbol\" w:eastAsia=\"Segoe UI Symbol\"/></w:rPr></w:lvl>")));
        kinds.AddRange(_lists);
        for (int i = 0; i < kinds.Count; i++) w.Append($"<w:abstractNum w:abstractNumId=\"{i + 1}\"><w:multiLevelType w:val=\"multilevel\"/>{kinds[i]}</w:abstractNum>");
        for (int i = 0; i < kinds.Count; i++) w.Append($"<w:num w:numId=\"{i + 1}\"><w:abstractNumId w:val=\"{i + 1}\"/></w:num>");
        return w.Append("</w:numbering>").ToString();
    }

    private string Styles()
    {
        string language = _options.Language is { Length: > 0 } l ? l : "en-US", east = language.StartsWith("zh", StringComparison.Ordinal) || language.StartsWith("ja", StringComparison.Ordinal) || language.StartsWith("ko", StringComparison.Ordinal) ? language : "zh-CN";
        // Latin text that is marked as Chinese would be broken in the middle of words.
        if (east == language) language = "en-US";
        const string Code = "<w:rFonts w:ascii=\"Consolas\" w:hAnsi=\"Consolas\" w:eastAsia=\"Microsoft YaHei\" w:cs=\"Consolas\"/>";
        var w = new StringBuilder($"{Header}<w:styles {Spaces}><w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"Segoe UI\" w:hAnsi=\"Segoe UI\" w:eastAsia=\"Microsoft YaHei\" w:cs=\"Segoe UI\"/><w:sz w:val=\"21\"/><w:szCs w:val=\"21\"/><w:lang w:val=\"{Markup.Xml(language)}\" w:eastAsia=\"{Markup.Xml(east)}\"/></w:rPr></w:rPrDefault><w:pPrDefault><w:pPr><w:spacing w:after=\"140\" w:line=\"300\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault></w:docDefaults>");
        w.Append("<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/><w:qFormat/></w:style><w:style w:type=\"character\" w:default=\"1\" w:styleId=\"DefaultParagraphFont\"><w:name w:val=\"Default Paragraph Font\"/></w:style><w:style w:type=\"table\" w:default=\"1\" w:styleId=\"TableNormal\"><w:name w:val=\"Normal Table\"/><w:tblPr><w:tblInd w:w=\"0\" w:type=\"dxa\"/><w:tblCellMar><w:top w:w=\"0\" w:type=\"dxa\"/><w:left w:w=\"108\" w:type=\"dxa\"/><w:bottom w:w=\"0\" w:type=\"dxa\"/><w:right w:w=\"108\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr></w:style>");
        int[] sizes = [40, 32, 27, 23, 21, 20];
        for (int i = 0; i < 6; i++)
            w.Append($"<w:style w:type=\"paragraph\" w:styleId=\"Heading{i + 1}\"><w:name w:val=\"heading {i + 1}\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:qFormat/><w:pPr><w:keepNext/><w:keepLines/><w:spacing w:before=\"{(i == 0 ? 240 : 280)}\" w:after=\"120\"/><w:outlineLvl w:val=\"{i}\"/></w:pPr><w:rPr><w:b/><w:bCs/>{(i == 5 ? "<w:color w:val=\"59636E\"/>" : "")}<w:sz w:val=\"{sizes[i]}\"/><w:szCs w:val=\"{sizes[i]}\"/></w:rPr></w:style>");
        Style("Quote", "Quote", "", "<w:color w:val=\"59636E\"/>");
        Style("SourceCode", "Source Code", "<w:pBdr><w:top w:val=\"single\" w:sz=\"4\" w:space=\"5\" w:color=\"F6F8FA\"/><w:left w:val=\"single\" w:sz=\"4\" w:space=\"6\" w:color=\"F6F8FA\"/><w:bottom w:val=\"single\" w:sz=\"4\" w:space=\"5\" w:color=\"F6F8FA\"/><w:right w:val=\"single\" w:sz=\"4\" w:space=\"6\" w:color=\"F6F8FA\"/></w:pBdr><w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"F6F8FA\"/><w:wordWrap w:val=\"0\"/><w:spacing w:before=\"120\" w:after=\"220\" w:line=\"264\" w:lineRule=\"auto\"/><w:jc w:val=\"left\"/>", Code + "<w:noProof/><w:sz w:val=\"18\"/><w:szCs w:val=\"18\"/>");
        Style("TableText", "Table Text", "<w:spacing w:before=\"40\" w:after=\"40\" w:line=\"264\" w:lineRule=\"auto\"/>", "");
        Style("HorizontalLine", "Horizontal Line", "<w:pBdr><w:bottom w:val=\"single\" w:sz=\"8\" w:space=\"1\" w:color=\"D1D9E0\"/></w:pBdr><w:spacing w:after=\"240\" w:line=\"160\" w:lineRule=\"exact\"/>", "");
        Style("FootnoteText", "footnote text", "<w:spacing w:after=\"40\" w:line=\"240\" w:lineRule=\"auto\"/>", "<w:sz w:val=\"18\"/><w:szCs w:val=\"18\"/>");
        Style("TOCHeading", "TOC Heading", "<w:keepNext/><w:spacing w:after=\"100\"/>", "<w:b/><w:sz w:val=\"24\"/>");
        for (int i = 0; i < 6; i++) Style($"TOC{i + 1}", $"toc {i + 1}", $"<w:tabs><w:tab w:val=\"right\" w:leader=\"dot\" w:pos=\"{(int)(_textWidth * 15)}\"/></w:tabs><w:spacing w:after=\"40\"/><w:ind w:left=\"{i * 240}\"/>", "");
        w.Append($"<w:style w:type=\"character\" w:styleId=\"VerbatimChar\"><w:name w:val=\"Verbatim Char\"/><w:rPr>{Code}<w:sz w:val=\"19\"/><w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"F0F1F2\"/></w:rPr></w:style>");
        w.Append("<w:style w:type=\"character\" w:styleId=\"Hyperlink\"><w:name w:val=\"Hyperlink\"/><w:rPr><w:color w:val=\"0969DA\"/><w:u w:val=\"single\"/></w:rPr></w:style><w:style w:type=\"character\" w:styleId=\"FootnoteReference\"><w:name w:val=\"footnote reference\"/><w:rPr><w:vertAlign w:val=\"superscript\"/></w:rPr></w:style>");
        const string Line = "w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"D1D9E0\"";
        w.Append($"<w:style w:type=\"table\" w:styleId=\"MarkdownTable\"><w:name w:val=\"Markdown Table\"/><w:basedOn w:val=\"TableNormal\"/><w:tblPr><w:tblBorders><w:top {Line}/><w:left {Line}/><w:bottom {Line}/><w:right {Line}/><w:insideH {Line}/><w:insideV {Line}/></w:tblBorders></w:tblPr><w:tblStylePr w:type=\"firstRow\"><w:tcPr><w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"F6F8FA\"/></w:tcPr></w:tblStylePr></w:style>");
        return w.Append("</w:styles>").ToString();

        void Style(string id, string name, string paragraph, string run) =>
            w.Append($"<w:style w:type=\"paragraph\" w:styleId=\"{id}\"><w:name w:val=\"{name}\"/><w:basedOn w:val=\"Normal\"/>{(paragraph.Length > 0 ? $"<w:pPr>{paragraph}</w:pPr>" : "")}{(run.Length > 0 ? $"<w:rPr>{run}</w:rPr>" : "")}</w:style>");
    }
}
