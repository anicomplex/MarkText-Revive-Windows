namespace MarkText.Revive.Core.Markdown;

/// <summary>
/// Files written into the text itself, as in ![](data:image/png;base64,iVBOR…). Such an address may have a million
/// characters that mean nothing to a reader.
/// </summary>
public static class EmbeddedData
{
    /// <summary>Shorter ones are as easy to read as any other address.</summary>
    public const int Shortest = 100;

    /// <summary>The next long content of a data address in [from, to), without the "data:image/png;base64," before it.</summary>
    public static bool Next(string text, int from, int to, out int start, out int end)
    {
        for (int at = from; at < to; at++)
        {
            at = text.IndexOf("data:", at, to - at, StringComparison.OrdinalIgnoreCase);
            if (at < 0) break;
            int limit = Math.Min(to, at + 200);
            int head = text.AsSpan(at, limit - at).IndexOfAny(", \t\n()<>\"");
            if (head < 0 || text[at + head] != ',') continue;
            start = at + head + 1;
            int length = text.AsSpan(start, to - start).IndexOfAny(" \t\r\n()<>\"");
            end = length < 0 ? to : start + length;
            if (end - start >= Shortest) return true;
        }
        start = end = to;
        return false;
    }

    /// <summary>The picture or tag around [start, end), which would lose its meaning if it were cut.</summary>
    public static (int Start, int End) Whole(string text, int start, int end)
    {
        const int Reach = 2000;
        int from = Math.Max(0, start - Reach);
        int open = text.LastIndexOf("![", start - 1, start - from, StringComparison.Ordinal);
        bool isTag = open < 0 && (open = text.LastIndexOf('<', start - 1, start - from)) >= 0;
        if (open >= 0)
        {
            start = open;
            int close = text.IndexOf(isTag ? '>' : ')', end, Math.Min(Reach, text.Length - end));
            if (close >= 0) end = close + 1;
        }
        // A link around the picture: [![](data:…)](address)
        if (start > 0 && text[start - 1] == '[' && end + 1 < text.Length && text[end] == ']' && text[end + 1] == '(')
        {
            int close = text.IndexOf(')', end, Math.Min(Reach, text.Length - end));
            if (close >= 0) (start, end) = (start - 1, close + 1);
        }
        return (start, end);
    }

    /// <summary>Number of characters in a text that belong to such contents.</summary>
    public static int LengthIn(string text)
    {
        int length = 0;
        for (int at = 0; Next(text, at, text.Length, out int start, out int end); at = end) length += end - start;
        return length;
    }
}
