using MarkText.Revive.Core.Text;

namespace MarkText.Revive.Core.Export.Documents;

/// <param name="LinksPictures">Pictures stay files of their own, next to the document.</param>
public sealed record DocumentFormat(string Id, string Label, string Extension, bool LinksPictures = false);

/// <summary>Writes documents for other programs. Nothing else has to be installed for it.</summary>
public static class DocumentExport
{
    public static readonly DocumentFormat[] Formats =
    [
        new("docx", "Word", ".docx"), new("odt", "OpenDocument", ".odt"), new("rtf", "RTF", ".rtf"), new("epub", "EPUB", ".epub"),
        new("tex", "LaTeX", ".tex", true), new("rst", "reStructuredText", ".rst", true), new("org", "Org", ".org", true), new("mediawiki", "MediaWiki", ".wiki", true), new("textile", "Textile", ".textile", true),
    ];

    /// <returns>The file, and the pictures that have to stand next to it by their relative path.</returns>
    public static (byte[] File, List<(string Path, byte[] Bytes)> Pictures) Build(Rope text, DocumentFormat format, DocumentOptions options)
    {
        var content = DocumentReader.Read(text, options);
        return format.Id switch
        {
            "docx" => (WordWriter.Write(content, options), []),
            "odt" => (OpenDocumentWriter.Write(content, options), []),
            "rtf" => (RichTextWriter.Write(content, options), []),
            "epub" => (EpubWriter.Write(content, options), []),
            "tex" => LatexWriter.Write(content, options),
            "rst" => RestructuredWriter.Write(content, options),
            "org" => OrgWriter.Write(content, options),
            "mediawiki" => MediaWikiWriter.Write(content, options),
            "textile" => TextileWriter.Write(content, options),
            _ => throw new NotSupportedException(format.Id),
        };
    }
}
