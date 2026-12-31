using MarkText.Revive.Core.Markdown;

namespace MarkText.Revive.Core.Export.Documents;

/// <summary>A picture as it goes into a file.</summary>
/// <param name="Extension">With the dot: .png, .jpg or .gif. Everything else is converted before.</param>
/// <param name="Width">Size in units of 1/96 inch, as on the screen.</param>
/// <param name="Address">The full path of a picture that is a file of its own already.</param>
public sealed record PictureFile(byte[] Bytes, string Extension, double Width, double Height, string? Address = null)
{
    public string MediaType => Extension switch { ".jpg" => "image/jpeg", ".gif" => "image/gif", _ => "image/png" };
}

public sealed record DocumentOptions
{
    public ExportSettings Settings { get; init; } = new();
    public MarkdownOptions Syntax { get; init; } = MarkdownOptions.Default;
    public string Title { get; init; } = "";
    public string Language { get; init; } = "en";
    public string ContentsTitle { get; init; } = "Contents";
    public bool SoftBreakAsSpace { get; init; }
    public string? DocumentFolder { get; init; }

    /// <summary>File that is written. Pictures of formats that only link to them are placed next to it.</summary>
    public string OutputPath { get; init; } = "";

    /// <summary>Loads a picture. Null when it is missing or must not be loaded.</summary>
    public Func<string, PictureFile?>? Picture { get; init; }

    /// <summary>Draws a diagram from its language and source. Null when the language is none.</summary>
    public Func<string, string, PictureFile?>? Diagram { get; init; }

    /// <summary>Draws a formula, for formats that have none: its source, whether it stands alone, and its first number.</summary>
    public Func<string, bool, int, PictureFile?>? Formula { get; init; }
}

[Flags]
internal enum TextLook : ushort { None = 0, Bold = 1, Italic = 2, Strike = 4, Underline = 8, Code = 16, Highlight = 32, Super = 64, Sub = 128, Keyboard = 256, Small = 512 }

internal abstract record DocInline;
internal sealed record TextInline(string Text) : DocInline;
internal sealed record BreakInline : DocInline;
internal sealed record SpanInline(TextLook Look, List<DocInline> Content, string? Color = null, string? Background = null) : DocInline;
internal sealed record LinkInline(string Url, List<DocInline> Content) : DocInline;

/// <param name="WidthPercent">Width in percent of the text.</param>
internal sealed record ImageInline(string Url, string Alt, PictureFile? File, double? Width = null, double? Height = null, double? WidthPercent = null) : DocInline
{
    /// <summary>Size on the page, not wider and higher than there is room.</summary>
    public (double Width, double Height) SizeIn(double maxWidth, double maxHeight)
    {
        double w = Math.Max(1, File?.Width ?? 1), h = Math.Max(1, File?.Height ?? 1);
        double? wanted = WidthPercent is { } percent ? maxWidth * percent / 100 : Width;
        if (wanted is { } width && Height is { } height) (w, h) = (width, height);
        else if (wanted is { } only) (w, h) = (only, h * only / w);
        else if (Height is { } onlyHeight) (w, h) = (w * onlyHeight / h, onlyHeight);
        if (w > maxWidth) (w, h) = (maxWidth, h * maxWidth / w);
        if (h > maxHeight) (w, h) = (w * maxHeight / h, maxHeight);
        return (Math.Max(1, w), Math.Max(1, h));
    }
}

/// <param name="MathMl">Null when the formula has an error.</param>
/// <param name="Number">Number of its first equation in the document.</param>
internal sealed record FormulaInline(string Source, bool IsDisplay, string? MathMl, int Number) : DocInline;

/// <param name="Index">Position in <see cref="DocumentContent.Notes"/>.</param>
internal sealed record NoteInline(int Index) : DocInline;

internal abstract record DocBlock;
internal sealed record ParagraphBlock(List<DocInline> Content, ColumnAlignment Alignment = ColumnAlignment.None) : DocBlock;
internal sealed record HeadingBlock(int Level, List<DocInline> Content, string Id, ColumnAlignment Alignment = ColumnAlignment.None) : DocBlock;
internal sealed record CodeTextBlock(string Code, string Language) : DocBlock
{
    /// <summary>The language if it looks like a name, for formats in which other signs mean something. Otherwise empty.</summary>
    public string PlainLanguage => Language.Length is > 0 and < 40 && char.IsAsciiLetter(Language[0]) && Language.All(static c => char.IsAsciiLetterOrDigit(c) || c is '+' or '#' or '.' or '-' or '_') ? Language : "";
}
internal sealed record QuoteBlock(List<DocBlock> Content, string? Alert = null) : DocBlock;
internal sealed record ListItemBlock(List<DocBlock> Content, TaskState Task);
internal sealed record ListTextBlock(bool Ordered, int Start, ListStyle Style, char Delimiter, bool IsLoose, List<ListItemBlock> Items) : DocBlock
{
    public string MarkerOf(int index) => Ordered ? new ListMarker(Start + index, Style, Delimiter == '\0' ? '.' : Delimiter).ToString() : "•";
}
internal sealed record RuleBlock : DocBlock;
internal sealed record FormulaBlock(FormulaInline Formula) : DocBlock;
internal sealed record ContentsBlock(List<Heading> Headings) : DocBlock;

/// <param name="IsCovered">The place belongs to a cell above or to the left that spans it.</param>
internal sealed record TableCell(List<DocInline> Content, ColumnAlignment Alignment, bool IsHeader = false, int Columns = 1, int Rows = 1, bool IsCovered = false);

/// <summary>Every row has a cell for every column.</summary>
internal sealed record TableBlock(List<TableCell[]> Rows, int HeaderRows) : DocBlock
{
    public int ColumnCount => Rows.Count == 0 ? 0 : Rows[0].Length;

    /// <summary>What part of the width each column should get, by the length of its text. Adds up to one.</summary>
    public double[] Shares()
    {
        var longest = new double[ColumnCount];
        foreach (var row in Rows)
            for (int i = 0; i < row.Length; i++)
                if (row[i].Columns == 1) longest[i] = Math.Max(longest[i], Math.Clamp(DocText.WidthOf(row[i].Content), 4, 60));
        for (int i = 0; i < longest.Length; i++) longest[i] = Math.Max(4, longest[i]);
        double sum = longest.Sum();
        return [.. longest.Select(l => l / sum)];
    }

    /// <summary>Whether a line needs more characters than fit next to each other.</summary>
    public bool IsWide(double characters)
    {
        double sum = 0;
        for (int i = 0; i < ColumnCount; i++) sum += 3 + Rows.Max(r => r[i].Columns == 1 ? DocText.WidthOf(r[i].Content) : 0);
        return sum > characters;
    }
}

internal sealed record DocumentContent(List<DocBlock> Blocks, List<List<DocBlock>> Notes);

internal static class DocText
{
    public static string Of(IEnumerable<DocInline> content) => string.Concat(content.Select(static i => i switch
    {
        TextInline t => t.Text, BreakInline => " ", SpanInline s => Of(s.Content), LinkInline l => Of(l.Content), ImageInline p => p.Alt, FormulaInline f => f.Source, _ => "",
    }));

    /// <summary>Width of a text in Latin letters.</summary>
    public static double WidthOf(string text)
    {
        double width = 0;
        foreach (char c in text) width += c >= '\u2E80' ? 2 : 1;
        return width;
    }

    public static double WidthOf(List<DocInline> content)
    {
        double most = 0, line = 0;
        foreach (var inline in content)
        {
            if (inline is BreakInline) line = 0;
            else line += inline is ImageInline { File: { } file } ? Math.Min(60, file.Width / 7) : WidthOf(Of([inline]));
            most = Math.Max(most, line);
        }
        return most;
    }

    public static IEnumerable<DocInline> All(IEnumerable<DocInline> content)
    {
        foreach (var inline in content)
        {
            yield return inline;
            var inner = inline switch { SpanInline s => s.Content, LinkInline l => l.Content, _ => null };
            if (inner is not null) foreach (var child in All(inner)) yield return child;
        }
    }

    /// <summary>The headings that can be linked to, those in quotes and lists as well.</summary>
    public static IEnumerable<HeadingBlock> Headings(IEnumerable<DocBlock> blocks)
    {
        foreach (var block in blocks)
        {
            if (block is HeadingBlock { Id.Length: > 0 } heading) yield return heading;
            var inner = block switch { QuoteBlock q => q.Content, ListTextBlock l => l.Items.SelectMany(static i => i.Content), _ => null };
            if (inner is not null) foreach (var child in Headings(inner)) yield return child;
        }
    }

    /// <summary>Colors of highlighted code on a light background, as six hexadecimal digits.</summary>
    public static string? ColorOf(string token)
    {
        foreach (string part in token.Split(' '))
        {
            string? color = part switch
            {
                "comment" or "prolog" or "doctype" or "cdata" => "6A737D",
                "keyword" or "atrule" or "operator" or "important" or "deleted" => "CF222E",
                "string" or "char" or "attr-value" or "regex" or "inserted" or "url" => "0A3069",
                "number" or "boolean" or "constant" or "symbol" or "property" or "attr-name" or "variable" => "0550AE",
                "function" or "class-name" or "builtin" or "title" => "8250DF",
                "tag" or "selector" => "116329",
                _ => null,
            };
            if (color is not null) return color;
        }
        return null;
    }

    public static string AlertColor(string alert) => alert switch { "Note" => "0969DA", "Tip" => "1A7F37", "Important" => "8250DF", "Warning" => "9A6700", _ => "CF222E" };
}
