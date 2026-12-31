using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using MarkText.Revive.Core.Markdown;

namespace MarkText.Revive.Core.Export.Documents;

/// <summary>Writes e-books (EPUB 3, with a table of contents that older readers understand as well).</summary>
internal sealed class EpubWriter : HtmlBody
{
    private const string Header = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n";
    private const string NotesFile = "notes.xhtml";

    private readonly DocumentOptions _options;
    private readonly DocumentContent _content;
    private readonly List<PictureFile> _pictures = [];
    private readonly Dictionary<string, string> _files = [];
    private readonly Dictionary<int, string> _notes = [];
    private string _file = "";

    private EpubWriter(DocumentContent content, DocumentOptions options) : base(options) => (_content, _options) = (content, options);

    public static byte[] Write(DocumentContent content, DocumentOptions options) => new EpubWriter(content, options).Run();

    protected override string? SourceOf(ImageInline image)
    {
        if (image.File is not { } file) return null;
        int at = _pictures.IndexOf(file);
        if (at < 0)
        {
            at = _pictures.Count;
            _pictures.Add(file);
        }
        return $"images/{at + 1}{file.Extension}";
    }

    protected override string? TargetOf(string url)
    {
        if (url[0] == '#') return _files.TryGetValue(Uri.UnescapeDataString(url[1..]), out string? file) ? $"{file}#{Uri.EscapeDataString(Uri.UnescapeDataString(url[1..]))}" : null;
        // Files next to the document are not in the book.
        return Markup.Address(url) is { } address && Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto" ? address : null;
    }

    protected override string FormulaOf(FormulaInline formula) => formula.MathMl ?? base.FormulaOf(formula);

    protected override string NoteOf(NoteInline note)
    {
        string number = (note.Index + 1).ToString(CultureInfo.InvariantCulture);
        bool isFirst = _notes.TryAdd(note.Index, _file);
        return $"<sup><a epub:type=\"noteref\" href=\"{NotesFile}#note-{number}\"{(isFirst ? $" id=\"ref-{number}\"" : "")}>{number}</a></sup>";
    }

    private byte[] Run()
    {
        // A file for each chapter. A single title at the top is not a chapter.
        var headings = _content.Blocks.OfType<HeadingBlock>().ToList();
        int level = headings.Count(static h => h.Level == 1) > 1 ? 1 : 2;
        var chapters = new List<List<DocBlock>> { new() };
        foreach (var block in _content.Blocks)
        {
            if (block is HeadingBlock heading && heading.Level <= level && chapters[^1].Exists(static b => b is not HeadingBlock)) chapters.Add([]);
            chapters[^1].Add(block);
            if (block is HeadingBlock { Id: { Length: > 0 } mark }) _files[mark] = $"chapter-{chapters.Count}.xhtml";
        }
        // Headings inside of quotes and lists can be linked to as well.
        for (int i = 0; i < chapters.Count; i++) foreach (var inner in DocText.Headings(chapters[i])) _files.TryAdd(inner.Id, $"chapter-{i + 1}.xhtml");

        var pages = new List<(string Name, string Body)>();
        for (int i = 0; i < chapters.Count; i++)
        {
            _file = $"chapter-{i + 1}.xhtml";
            Blocks(chapters[i]);
            if (Out.Length == 0) Out.Append("<p></p>\n");
            pages.Add((_file, Page(Take())));
        }
        if (_content.Notes.Count > 0)
        {
            _file = NotesFile;
            var w = new StringBuilder("<section epub:type=\"endnotes\">\n<ol>\n");
            for (int i = 0; i < _content.Notes.Count; i++)
            {
                Blocks(_content.Notes[i]);
                w.Append($"<li id=\"note-{i + 1}\">\n{Take()}");
                if (_notes.TryGetValue(i, out string? file)) w.Append($"<p><a href=\"{file}#ref-{i + 1}\">↩</a></p>\n");
                w.Append("</li>\n");
            }
            pages.Add((NotesFile, Page(w.Append("</ol>\n</section>\n").ToString())));
        }

        var shown = headings.Where(static h => h.Level <= 3 && h.Id.Length > 0 && DocText.Of(h.Content).Trim().Length > 0).ToList();
        string title = _options.Title.Trim() is { Length: > 0 } given ? given : "Document", language = _options.Language is { Length: > 0 } l ? l : "en";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(title + string.Concat(pages.Select(static p => p.Body)))).AsSpan(0, 16);
        string id = "urn:uuid:" + new Guid(hash);
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.Add("mimetype", Encoding.ASCII.GetBytes("application/epub+zip"), isStored: true);
            zip.Add("META-INF/container.xml", $"{Header}<container version=\"1.0\" xmlns=\"urn:oasis:names:tc:opendocument:xmlns:container\"><rootfiles><rootfile full-path=\"book/book.opf\" media-type=\"application/oebps-package+xml\"/></rootfiles></container>");
            var opf = new StringBuilder($"{Header}<package xmlns=\"http://www.idpf.org/2007/opf\" version=\"3.0\" unique-identifier=\"id\" xml:lang=\"{Markup.Xml(language)}\">\n<metadata xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:identifier id=\"id\">{id}</dc:identifier><dc:title>{Markup.Xml(title)}</dc:title><dc:language>{Markup.Xml(language)}</dc:language><meta property=\"dcterms:modified\">{DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)}</meta></metadata>\n<manifest>\n<item id=\"nav\" href=\"nav.xhtml\" media-type=\"application/xhtml+xml\" properties=\"nav\"/>\n<item id=\"ncx\" href=\"toc.ncx\" media-type=\"application/x-dtbncx+xml\"/>\n<item id=\"style\" href=\"style.css\" media-type=\"text/css\"/>\n");
            for (int i = 0; i < pages.Count; i++) opf.Append($"<item id=\"page-{i + 1}\" href=\"{pages[i].Name}\" media-type=\"application/xhtml+xml\"{(pages[i].Body.Contains("<math", StringComparison.Ordinal) ? " properties=\"mathml\"" : "")}/>\n");
            for (int i = 0; i < _pictures.Count; i++) opf.Append($"<item id=\"image-{i + 1}\" href=\"images/{i + 1}{_pictures[i].Extension}\" media-type=\"{_pictures[i].MediaType}\"/>\n");
            opf.Append("</manifest>\n<spine toc=\"ncx\">\n");
            for (int i = 0; i < pages.Count; i++) opf.Append($"<itemref idref=\"page-{i + 1}\"/>\n");
            zip.Add("book/book.opf", opf.Append("</spine>\n</package>\n").ToString());
            zip.Add("book/nav.xhtml", Page($"<nav epub:type=\"toc\"><h1>{Markup.Xml(_options.ContentsTitle)}</h1>\n{Navigation(shown, title, isOld: false)}</nav>\n"));
            zip.Add("book/toc.ncx", $"{Header}<ncx xmlns=\"http://www.daisy.org/z3986/2005/ncx/\" version=\"2005-1\"><head><meta name=\"dtb:uid\" content=\"{id}\"/></head><docTitle><text>{Markup.Xml(title)}</text></docTitle><navMap>\n{Navigation(shown, title, isOld: true)}</navMap></ncx>");
            zip.Add("book/style.css", Style);
            foreach (var (name, body) in pages) zip.Add("book/" + name, body);
            for (int i = 0; i < _pictures.Count; i++) zip.Add($"book/images/{i + 1}{_pictures[i].Extension}", _pictures[i].Bytes, isStored: true);
        }
        return stream.ToArray();

        string Page(string body) => $"{Header}<!DOCTYPE html>\n<html xmlns=\"http://www.w3.org/1999/xhtml\" xmlns:epub=\"http://www.idpf.org/2007/ops\" lang=\"{Markup.Xml(_options.Language)}\" xml:lang=\"{Markup.Xml(_options.Language)}\">\n<head><title>{Markup.Xml(_options.Title.Trim() is { Length: > 0 } t ? t : "Document")}</title><link rel=\"stylesheet\" type=\"text/css\" href=\"style.css\"/></head>\n<body>\n{body}</body>\n</html>\n";
    }

    /// <summary>The headings as nested lists, for new and for old readers.</summary>
    private string Navigation(List<HeadingBlock> headings, string title, bool isOld)
    {
        var w = new StringBuilder();
        int number = 0;
        if (headings.Count == 0) return isOld ? $"<navPoint id=\"point-1\"><navLabel><text>{Markup.Xml(title)}</text></navLabel><content src=\"chapter-1.xhtml\"/></navPoint>\n" : $"<ol><li><a href=\"chapter-1.xhtml\">{Markup.Xml(title)}</a></li></ol>\n";
        Branch(0, headings.Count);
        return w.ToString();

        void Branch(int from, int to)
        {
            if (!isOld) w.Append("<ol>\n");
            while (from < to)
            {
                int next = from + 1;
                while (next < to && headings[next].Level > headings[from].Level) next++;
                string target = Markup.Xml(TargetOf("#" + Uri.EscapeDataString(headings[from].Id))!), name = Markup.Xml(DocText.Of(headings[from].Content).Trim());
                w.Append(isOld ? $"<navPoint id=\"point-{++number}\"><navLabel><text>{name}</text></navLabel><content src=\"{target}\"/>" : $"<li><a href=\"{target}\">{name}</a>");
                if (next > from + 1) Branch(from + 1, next);
                w.Append(isOld ? "</navPoint>\n" : "</li>\n");
                from = next;
            }
            if (!isOld) w.Append("</ol>\n");
        }
    }

    private const string Style = """
        body { line-height: 1.6; }
        h1, h2, h3, h4, h5, h6 { line-height: 1.3; margin: 1.4em 0 .6em; page-break-after: avoid; }
        p { margin: .7em 0; }
        a { color: #0969da; }
        code, kbd, pre { font-family: Consolas, Menlo, monospace; }
        code, kbd { background: #f0f1f2; font-size: .9em; }
        pre { background: #f6f8fa; padding: .8em 1em; white-space: pre-wrap; line-height: 1.45; }
        pre code { background: none; }
        blockquote { border-left: 3px solid #d1d9e0; margin: .8em 0; padding: 0 0 0 1em; color: #59636e; }
        table { border-collapse: collapse; margin: 1em 0; }
        th, td { border: 1px solid #d1d9e0; padding: .35em .7em; }
        th { background: #f6f8fa; }
        img { max-width: 100%; }
        hr { border: 0; border-top: 1px solid #d1d9e0; margin: 1.6em 0; }
        .formula { text-align: center; margin: 1em 0; }
        .contents { margin: .2em 0; }
        """;
}
