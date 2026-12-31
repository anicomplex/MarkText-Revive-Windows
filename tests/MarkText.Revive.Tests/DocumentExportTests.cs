using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MarkText.Revive.Core.Export.Documents;
using MarkText.Revive.Core.Markdown;
using MarkText.Revive.Core.Text;

namespace MarkText.Revive.Tests;

/// <summary>Files for Word, LibreOffice, e-book readers, LaTeX and others, all written without another program.</summary>
public class DocumentExportTests
{
    private static readonly MarkdownOptions s_syntax = MarkdownOptions.Default with { Footnotes = true, GitHubAlerts = true, SuperSubScript = true, Highlight = true, FancyLists = true };
    private static readonly byte[] s_png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
    private static readonly XNamespace s_word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main", s_math = "http://schemas.openxmlformats.org/officeDocument/2006/math";

    public static TheoryData<string> Formats => [.. DocumentExport.Formats.Select(static f => f.Id)];

    private const string Rich = """
        # 标题 Title <&>

        [TOC]

        Text **bold** *it* ~~gone~~ `co<de>` ==hl== H~2~O x^2^ [link](https://example.com/?a=1&b=2) [in](#part) note[^1] again[^1].

        ## Part

        - one
          - two

            para
        - three

        4. four
        5. five

        - [x] done
        - [ ] open

        > quote
        >
        > > inner

        > [!WARNING]
        > careful

        | a | 中文 |
        |:--|--:|
        | 1 | x\|y |

        <table><tr><th colspan="2">wide</th></tr><tr><td rowspan="2">tall</td><td>1</td></tr><tr><td>2</td></tr></table>

        ```js
        if (a < b) return "x";

        end
        ```

        Inline $\frac{a}{b}$ and

        $$\sum_{i=1}^n \hat{x}_i = \begin{pmatrix} 1 & 2 \\ 3 & 4 \end{pmatrix}$$

        ---

        ![pic](a.png) ![missing](none.png)

        [^1]: note text
        """;

    private static (byte[] File, List<(string Path, byte[] Bytes)> Pictures) Build(string markdown, string id, DocumentOptions? options = null) =>
        DocumentExport.Build(Rope.From(markdown), DocumentExport.Formats.Single(f => f.Id == id), (options ?? new DocumentOptions()) with { Syntax = s_syntax, Title = "T & <t>", OutputPath = Path.Combine(Path.GetTempPath(), "out." + id), Picture = static url => url == "a.png" ? new PictureFile(s_png, ".png", 40, 20) : null });

    private static string Text(string markdown, string id) => Encoding.UTF8.GetString(Build(markdown, id).File);

    private static Dictionary<string, string> Parts(byte[] file)
    {
        using var zip = new ZipArchive(new MemoryStream(file));
        return zip.Entries.Where(static e => !e.FullName.EndsWith(".png", StringComparison.Ordinal)).ToDictionary(static e => e.FullName, static e => new StreamReader(e.Open()).ReadToEnd());
    }

    private static XElement Word(string markdown) => XElement.Parse(Parts(Build(markdown, "docx").File)["word/document.xml"]);

    [Theory]
    [InlineData("docx")]
    [InlineData("odt")]
    [InlineData("epub")]
    public void PackagesAreWellFormed(string id)
    {
        var parts = Parts(Build(Rich, id).File);
        foreach (var (name, content) in parts)
            if (name.EndsWith(".xml", StringComparison.Ordinal) || name.EndsWith(".rels", StringComparison.Ordinal) || name.EndsWith("html", StringComparison.Ordinal) || name.EndsWith(".opf", StringComparison.Ordinal) || name.EndsWith(".ncx", StringComparison.Ordinal))
                Assert.NotNull(XDocument.Parse(content).Root);
        if (id != "docx")
        {
            // Programs look for this at a fixed place in the file.
            byte[] file = Build(Rich, id).File;
            Assert.Equal("mimetypeapplication/", Encoding.ASCII.GetString(file, 30, 20));
        }
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void NothingIsLost(string id)
    {
        var (file, pictures) = Build(Rich, id);
        string all = id is "docx" or "odt" or "epub" ? string.Concat(Parts(file).Values) : Encoding.UTF8.GetString(file);
        foreach (string word in (string[])["Title", "bold", "gone", "link", "two", "para", "three", "five", "done", "quote", "inner", "careful", "wide", "tall", "return", "end", "note text", "missing"]) Assert.Contains(word, all, StringComparison.Ordinal);
        Assert.Contains(id == "rtf" ? "\\u20013?\\u25991?" : "中文", all, StringComparison.Ordinal);
        Assert.Equal(DocumentExport.Formats.Single(f => f.Id == id).LinksPictures ? 1 : 0, pictures.Count);
        foreach (var (path, bytes) in pictures)
        {
            Assert.Equal(s_png, bytes);
            Assert.StartsWith("out_media/picture-", path, StringComparison.Ordinal);
            Assert.Contains(id == "mediawiki" ? Path.GetFileName(path) : path, all, StringComparison.Ordinal);
        }
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void EmptyAndStrangeTextsAreNoProblem(string id)
    {
        foreach (string text in (string[])["", "\n\n", "---", "- ", "> ", "# ", "|a|\n|--|", "```\n```", "[^1]\n\n[^1]:", "<table></table>", "$$\n$$", "a\u0001b\uD800c", "# \n\n[TOC]", "[x](<>)", "![]()", new string('>', 400) + " deep", string.Concat(Enumerable.Range(0, 60).Select(static i => new string(' ', i * 2) + "- x\n"))])
        {
            var (file, _) = Build(text, id);
            if (id is "docx" or "odt" or "epub") foreach (var (name, content) in Parts(file)) if (name.EndsWith("ml", StringComparison.Ordinal)) XDocument.Parse(content);
        }
    }

    [Fact]
    public void WordGetsRealHeadingsListsNotesAndFormulas()
    {
        var parts = Parts(Build(Rich, "docx").File);
        var body = XElement.Parse(parts["word/document.xml"]);
        string[] styles = [.. body.Descendants(s_word + "pStyle").Select(static s => (string)s.Attribute(s_word + "val")!)];
        Assert.Contains("Heading1", styles);
        Assert.Contains("Heading2", styles);
        Assert.Contains("SourceCode", styles);
        Assert.Equal(7, body.Descendants(s_word + "numPr").Count());
        Assert.Single(body.Descendants(s_word + "footnoteReference"));
        Assert.Contains("note text", parts["word/footnotes.xml"], StringComparison.Ordinal);
        Assert.Contains("w:start w:val=\"4\"", parts["word/numbering.xml"], StringComparison.Ordinal);
        Assert.Single(body.Descendants(s_math + "oMathPara"));
        Assert.Single(body.Descendants(s_math + "nary"));
        Assert.Single(body.Descendants(s_math + "acc"));
        Assert.Single(body.Descendants(s_math + "m"));
        Assert.Single(body.Descendants(s_word + "gridSpan"));
        Assert.Equal(2, body.Descendants(s_word + "vMerge").Count());
        Assert.Single(body.Descendants(s_word + "tblHeader"), static h => h.Ancestors(s_word + "tbl").First().Value.Contains("中文", StringComparison.Ordinal));
        // Every link and picture has its target.
        var known = XElement.Parse(parts["word/_rels/document.xml.rels"]).Elements().Select(static r => (string)r.Attribute("Id")!).ToHashSet();
        foreach (Match match in Regex.Matches(parts["word/document.xml"], "r:(?:id|embed)=\"([^\"]+)\"")) Assert.Contains(match.Groups[1].Value, known);
        var marks = body.Descendants(s_word + "bookmarkStart").Select(static m => (string)m.Attribute(s_word + "name")!).ToHashSet();
        foreach (var link in body.Descendants(s_word + "hyperlink")) if ((string?)link.Attribute(s_word + "anchor") is { } anchor) Assert.Contains(anchor, marks);
    }

    [Fact]
    public void AWrongFormulaStaysReadable()
    {
        var body = Word("a $\\frac{1$ b");
        Assert.Empty(body.Descendants(s_math + "oMath"));
        Assert.Contains("\\frac{1", body.Value, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void DangerousThingsAreLeftOut(string id)
    {
        const string Hostile = "<script>alert('boom')</script>\n\n[a](javascript:boom()) <a href=\"javascript:boom()\">b</a> <img src=x onerror=\"boom()\">\n\n<iframe src=\"https://example.com/boom\"></iframe>\n";
        var (file, _) = Build(Hostile, id);
        string all = id is "docx" or "odt" or "epub" ? string.Concat(Parts(file).Values) : Encoding.UTF8.GetString(file);
        Assert.DoesNotContain("boom", all, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("tex", "50% & $5 #a_b {c} \\d ~e ^f", "50\\% \\& \\$5 \\#a\\_b \\{c\\} \\textbackslash{}d \\textasciitilde{}e \\textasciicircum{}f")]
    [InlineData("tex", "a -- b", "a -{}- b")]
    [InlineData("rst", "a\\*b\\*c d_ e_f x::", "a\\*b\\*c d\\_ e_f x:\\:")]
    [InlineData("rst", "1986\\. A year", "\\1986. A year")]
    [InlineData("mediawiki", "\\[\\[a\\]\\] ''b'' {{c}} &lt;d>", "&#91;&#91;a&#93;&#93; &#39;&#39;b&#39;&#39; &#123;&#123;c&#125;&#125; &lt;d&gt;")]
    [InlineData("textile", "\\*a\\* b-c", "&#42;a&#42; b-c")]
    [InlineData("org", "\\*a\\* /b/ c", "*\u200Ba* /\u200Bb/ c")]
    public void SignsOfTheOtherLanguageAreEscaped(string id, string markdown, string expected) => Assert.Contains(expected, Text(markdown, id), StringComparison.Ordinal);

    [Fact]
    public void TableLinesHaveTheSameWidthForReadersOfRestructuredText()
    {
        string text = Text("| ✅ a | 🟠 |\n|---|---|\n| ⬜中文e\u0301 | हिन्दी |\n| ≤ × … | ❤️ |\n", "rst");
        // Measured with docutils: ✅, 🟠 and ⬜ take two columns, a joined accent none, a variation selector one.
        Assert.Equal([2, 2, 2, 1, 2, 5], ((string[])["✅", "🟠", "⬜", "e\u0301", "❤\uFE0F", "हिन्दी"]).Select(TextColumns.Of));
        Assert.Single(text.Split('\n').Where(static l => l.StartsWith('+') || l.StartsWith('|')).Select(TextColumns.Of).Distinct());
    }

    [Fact]
    public void LatexCannotBeInjected()
    {
        string text = Text("\\input{/etc/passwd} `\\write18{x}` $\\input{/etc/passwd}$ [a](https://e.com/}\\input{x})\n\n```\n\\end{Verbatim}\\input{y}\n```\n", "tex");
        Assert.DoesNotContain("\\input", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\\write", text, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(text, @"\\end\{Verbatim\}"));
    }

    [Fact]
    public void RemotePicturesAreAskedForOnlyThroughTheCaller()
    {
        var asked = new List<string>();
        var options = new DocumentOptions { Syntax = s_syntax, OutputPath = "x.docx", Picture = url => { asked.Add(url); return null; } };
        DocumentExport.Build(Rope.From("![far](https://example.com/a.png)"), DocumentExport.Formats[0], options);
        Assert.Equal(["https://example.com/a.png"], asked);
    }

    [Fact]
    public void BooksHaveAFileForEachChapter()
    {
        var parts = Parts(Build("# One\n\ntext [to](#two)\n\n# Two\n\n## Sub\n\ntext\n", "epub").File);
        Assert.Contains("Two", parts["book/chapter-2.xhtml"], StringComparison.Ordinal);
        Assert.Contains("href=\"chapter-2.xhtml#two\"", parts["book/chapter-1.xhtml"], StringComparison.Ordinal);
        Assert.Contains("chapter-2.xhtml#sub", parts["book/nav.xhtml"], StringComparison.Ordinal);
        Assert.Contains("chapter-2.xhtml#sub", parts["book/toc.ncx"], StringComparison.Ordinal);
    }

    [Fact]
    public void LongDocumentsTakeLittleTime()
    {
        string text = string.Concat(Enumerable.Repeat(Rich.Replace("[^1]: note text", "", StringComparison.Ordinal) + "\n\n", 400));
        foreach (var format in DocumentExport.Formats)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Build(text, format.Id);
            Assert.True(clock.ElapsedMilliseconds < 20_000, $"{format.Id}: {clock.ElapsedMilliseconds} ms for {text.Length} characters");
        }
    }
}
