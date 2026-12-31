using System.Globalization;
using System.IO.Compression;
using System.Text;
using MarkText.Revive.Core.Highlighting;
using MarkText.Revive.Core.Markdown;

namespace MarkText.Revive.Core.Export.Documents;

internal static class Markup
{
    /// <summary>Text for an element or an attribute in double quotes.</summary>
    public static string Xml(string text) => HtmlRenderer.Escape(text);

    public static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>An address that every program accepts, or null when there is no way to write it.</summary>
    public static string? Address(string url)
    {
        string encoded = HtmlRenderer.EncodeUrl(url.Trim().Replace('\\', '/'));
        // "C:/notes/a.md" is a path and not an address of the kind "C:".
        if (encoded is [_, ':', '/', ..] && char.IsAsciiLetter(encoded[0])) encoded = "file:///" + encoded;
        return encoded.Length is > 0 and < 2000 && Uri.IsWellFormedUriString(encoded, UriKind.RelativeOrAbsolute) ? encoded : null;
    }

    public static bool IsAbsolute(string url) => url.StartsWith("//", StringComparison.Ordinal) || Uri.TryCreate(url, UriKind.Absolute, out _);

    /// <summary>The lines of a code block in pieces of one color.</summary>
    public static IEnumerable<List<(string Text, string? Color)>> Lines(CodeTextBlock block)
    {
        var highlighter = Highlighter.For(block.Language);
        var state = LineState.Start;
        var tokens = new List<Token>();
        foreach (string line in block.Code.Split('\n'))
        {
            var pieces = new List<(string, string?)>();
            if (highlighter is null)
            {
                if (line.Length > 0) pieces.Add((line, null));
                yield return pieces;
                continue;
            }
            tokens.Clear();
            state = highlighter.Tokenize(line, state, tokens);
            int at = 0;
            foreach (var token in tokens)
            {
                if (token.Start < at) continue;
                if (token.Start > at) pieces.Add((line[at..token.Start], null));
                pieces.Add((line.Substring(token.Start, token.Length), DocText.ColorOf(token.Class)));
                at = token.End;
            }
            if (at < line.Length) pieces.Add((line[at..], null));
            yield return pieces;
        }
    }

    /// <summary>Writes an entry of a package.</summary>
    public static void Add(this ZipArchive archive, string name, string content, bool isStored = false) => archive.Add(name, Encoding.UTF8.GetBytes(content), isStored);

    public static void Add(this ZipArchive archive, string name, byte[] content, bool isStored = false)
    {
        using var stream = archive.CreateEntry(name, isStored ? CompressionLevel.NoCompression : CompressionLevel.Optimal).Open();
        stream.Write(content);
    }
}

/// <summary>Finds the way from a document to pictures that stay files of their own.</summary>
internal sealed class LinkedPictures(DocumentOptions options)
{
    private readonly Dictionary<string, byte[]> _files = [];

    /// <summary>Pictures that have to be written, by their path relative to the document.</summary>
    public List<(string Path, byte[] Bytes)> Files => [.. _files.Select(static f => (f.Key, f.Value))];

    /// <summary>The path or address of a picture, or null when there is none.</summary>
    public string? PathOf(ImageInline image, Func<string, bool>? accepts = null)
    {
        if (image.File is not { } file) return image.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || image.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? Markup.Address(image.Url) : null;
        string folder = Path.GetDirectoryName(Path.GetFullPath(options.OutputPath)) ?? "";
        if (file.Address is { } address)
        {
            string way = Path.GetRelativePath(folder, address).Replace('\\', '/');
            if (accepts?.Invoke(way) != false) return way;
        }
        // The name comes from the content, so nobody else's picture is replaced and the same picture is written once.
        string name = Path.GetFileNameWithoutExtension(options.OutputPath);
        if (accepts?.Invoke(name) == false) name = "pictures";
        string path = $"{name}_media/picture-{Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(file.Bytes))[..12]}{file.Extension}";
        _files[path] = file.Bytes;
        return path;
    }
}

internal static class Lines
{
    /// <summary>The lines of a paragraph. Markup that goes over a line break is closed and opened again.</summary>
    public static List<List<DocInline>> Of(List<DocInline> content)
    {
        var lines = new List<List<DocInline>> { new() };
        foreach (var inline in content)
        {
            if (inline is BreakInline)
            {
                lines.Add([]);
                continue;
            }
            var inner = inline switch { SpanInline s => Of(s.Content), LinkInline l => Of(l.Content), _ => null };
            if (inner is not { Count: > 1 })
            {
                lines[^1].Add(inline);
                continue;
            }
            for (int i = 0; i < inner.Count; i++)
            {
                if (i > 0) lines.Add([]);
                if (inner[i].Count > 0) lines[^1].Add(inline is SpanInline span ? span with { Content = inner[i] } : ((LinkInline)inline) with { Content = inner[i] });
            }
        }
        return lines;
    }

    /// <summary>Text with every line but the first moved to the right.</summary>
    public static string Indent(string text, string first, string rest)
    {
        var lines = text.TrimEnd('\n').Split('\n');
        return string.Join('\n', lines.Select((l, i) => i == 0 ? (first + l).TrimEnd() : l.Length == 0 ? "" : rest + l)) + "\n";
    }
}
