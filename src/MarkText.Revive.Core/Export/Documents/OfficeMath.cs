using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace MarkText.Revive.Core.Export.Documents;

/// <summary>Turns MathML into the formulas of Word, which can be edited there.</summary>
internal static class OfficeMath
{
    /// <summary>The content of an m:oMath element.</summary>
    public static string From(string mathMl)
    {
        var w = new StringBuilder();
        try
        {
            using var reader = XmlReader.Create(new StringReader(mathMl), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            Row(w, [.. XElement.Load(reader, LoadOptions.PreserveWhitespace).Elements()]);
        }
        catch (XmlException) { return ""; }
        return w.ToString();
    }

    private static string Escape(string text) => Markup.Xml(text);
    private static string Style(XElement e, string name)
    {
        foreach (string part in ((string?)e.Attribute("style") ?? "").Split(';')) if (part.Split(':', 2) is [var key, var value] && key.Trim() == name) return value.Trim();
        return "";
    }

    private static bool IsFence(XElement e) => e.Name.LocalName == "mo" && (string?)e.Attribute("fence") == "true";

    private const string Large = "∑∏∐∫∬∭∮∯∰⋃⋂⨆⋁⋀⨁⨂⨀⨄⨌";

    private static bool IsLarge(XElement e) => e.Name.LocalName is "munder" or "mover" or "munderover" or "msub" or "msup" or "msubsup" && e.Elements().FirstOrDefault() is { Name.LocalName: "mo", Value: { Length: > 0 } sign } && Large.Contains(sign, StringComparison.Ordinal);

    /// <summary>A name such as "sin" or "lim", with what stands above or below it. Word leaves the right space behind it.</summary>
    private static bool IsFunction(XElement e) => e.Name.LocalName is "munder" or "mover" or "munderover" or "msub" or "msup" or "msubsup" ? e.Elements().FirstOrDefault() is { } body && IsFunction(body)
        : e.Name.LocalName == "mi" && (string?)e.Attribute("mathvariant") == "normal" && e.Value.Length > 1 && e.Value.All(static c => char.IsAsciiLetter(c) || c is ' ' or '\u2009' or '\u00A0');

    private static void Row(StringBuilder w, List<XElement> items)
    {
        if (items.Count > 1 && (IsFence(items[0]) || IsFence(items[^1])))
        {
            // Everything between \left and \right is one object that grows with its content.
            bool opens = IsFence(items[0]), closes = IsFence(items[^1]);
            int from = opens ? 1 : 0, to = items.Count - (closes ? 1 : 0);
            var parts = new List<List<XElement>> { new() };
            string separator = "";
            for (int i = from; i < to; i++)
            {
                if (IsFence(items[i])) { separator = items[i].Value; parts.Add([]); }
                else parts[^1].Add(items[i]);
            }
            w.Append($"<m:d><m:dPr><m:begChr m:val=\"{(opens ? Escape(items[0].Value) : "")}\"/>{(separator.Length > 0 ? $"<m:sepChr m:val=\"{Escape(separator)}\"/>" : "")}<m:endChr m:val=\"{(closes ? Escape(items[^1].Value) : "")}\"/></m:dPr>");
            foreach (var part in parts) Argument(w, "e", part);
            w.Append("</m:d>");
            return;
        }
        for (int i = 0; i < items.Count; i++)
        {
            if (IsFunction(items[i]) && i + 1 < items.Count && items[i + 1].Name.LocalName is not ("mo" or "mspace" or "mtext"))
            {
                w.Append("<m:func>");
                Argument(w, "fName", items[i]);
                Argument(w, "e", items[++i]);
                w.Append("</m:func>");
                continue;
            }
            if (!IsLarge(items[i]))
            {
                Node(w, items[i]);
                continue;
            }
            // Word wants to know what a sum is over. Without that it shows an empty box.
            int end = i + 1;
            while (end < items.Count && !(items[end] is { Name.LocalName: "mo" } sign && "=<>≤≥≠≈≡∼+−-,;:→⇒".Contains(sign.Value, StringComparison.Ordinal) && end > i + 1) && !IsLarge(items[end])) end++;
            bool nested = end < items.Count && IsLarge(items[end]);
            var body = items.GetRange(i + 1, (nested ? items.Count : end) - i - 1);
            Sum(w, items[i], body);
            i += body.Count;
        }
    }

    private static void Sum(StringBuilder w, XElement e, List<XElement> body)
    {
        var parts = e.Elements().ToList();
        string name = e.Name.LocalName;
        var (sub, super) = name switch { "munder" or "msub" => (parts.ElementAtOrDefault(1), null), "mover" or "msup" => ((XElement?)null, parts.ElementAtOrDefault(1)), _ => (parts.ElementAtOrDefault(1), parts.ElementAtOrDefault(2)) };
        w.Append($"<m:nary><m:naryPr><m:chr m:val=\"{Escape(parts[0].Value)}\"/><m:limLoc m:val=\"{(name[1] == 's' ? "subSup" : "undOvr")}\"/>{(sub is null ? "<m:subHide m:val=\"1\"/>" : "")}{(super is null ? "<m:supHide m:val=\"1\"/>" : "")}</m:naryPr>");
        Argument(w, "sub", sub is null ? [] : [sub], isHidden: true);
        Argument(w, "sup", super is null ? [] : [super], isHidden: true);
        Argument(w, "e", body);
        w.Append("</m:nary>");
    }

    private static void Argument(StringBuilder w, string name, List<XElement> items, bool isHidden = false)
    {
        w.Append("<m:").Append(name).Append('>');
        int before = w.Length;
        Row(w, items);
        if (w.Length == before && !isHidden) Run(w, "\u200B", "p");
        w.Append("</m:").Append(name).Append('>');
    }

    private static void Argument(StringBuilder w, string name, XElement? item) => Argument(w, name, item is null ? [] : [item]);

    private static void Run(StringBuilder w, string text, string? style, bool isText = false)
    {
        if (text.Length == 0) return;
        w.Append("<m:r>");
        if (isText && text.Any(static c => char.IsLetter(c) || char.IsWhiteSpace(c))) w.Append("<m:rPr><m:nor/></m:rPr>");
        else if (isText) w.Append("<m:rPr><m:sty m:val=\"p\"/></m:rPr>");
        else if (style is not null) w.Append("<m:rPr><m:sty m:val=\"").Append(style).Append("\"/></m:rPr>");
        w.Append("<w:rPr><w:rFonts w:ascii=\"Cambria Math\" w:hAnsi=\"Cambria Math\"/>").Append(style == "b" ? "<w:b/>" : "").Append("</w:rPr><m:t xml:space=\"preserve\">").Append(Escape(text)).Append("</m:t></m:r>");
    }

    private static void Script(StringBuilder w, string tag, XElement body, params (string Name, XElement Item)[] scripts)
    {
        w.Append("<m:").Append(tag).Append('>');
        Argument(w, "e", body);
        foreach (var (name, item) in scripts) Argument(w, name, item);
        w.Append("</m:").Append(tag).Append('>');
    }

    private static void Node(StringBuilder w, XElement e)
    {
        var items = e.Elements().ToList();
        switch (e.Name.LocalName)
        {
            case "mi":
                Run(w, e.Value, (string?)e.Attribute("mathvariant") == "normal" || e.Value.Length > 2 ? "p" : null);
                break;
            case "mn" or "mo":
                Run(w, e.Value, e.Name.LocalName == "mo" ? "p" : null);
                break;
            case "mtext":
                Run(w, e.Value, Style(e, "font-weight") == "bold" ? "b" : null, isText: true);
                break;
            case "mspace":
                double em = double.TryParse(((string?)e.Attribute("width") ?? "").Replace("em", "", StringComparison.Ordinal), System.Globalization.CultureInfo.InvariantCulture, out double width) ? width : 0;
                Run(w, em >= 1.8 ? "\u2003\u2003" : em >= 0.9 ? "\u2003" : em >= 0.4 ? "\u2002" : em >= 0.2 ? "\u2005" : em > 0.05 ? "\u2009" : "", null, isText: true);
                break;
            case "mfrac" when items.Count == 2:
                w.Append("<m:f>").Append(((string?)e.Attribute("linethickness"))?.StartsWith("0em", StringComparison.Ordinal) == true ? "<m:fPr><m:type m:val=\"noBar\"/></m:fPr>" : "");
                Argument(w, "num", items[0]);
                Argument(w, "den", items[1]);
                w.Append("</m:f>");
                break;
            case "msqrt":
                w.Append("<m:rad><m:radPr><m:degHide m:val=\"1\"/></m:radPr><m:deg/>");
                Argument(w, "e", items);
                w.Append("</m:rad>");
                break;
            case "mroot" when items.Count == 2:
                w.Append("<m:rad>");
                Argument(w, "deg", items[1]);
                Argument(w, "e", items[0]);
                w.Append("</m:rad>");
                break;
            case "msub" when items.Count == 2: Script(w, "sSub", items[0], ("sub", items[1])); break;
            case "msup" when items.Count == 2: Script(w, "sSup", items[0], ("sup", items[1])); break;
            case "msubsup" when items.Count == 3: Script(w, "sSubSup", items[0], ("sub", items[1]), ("sup", items[2])); break;
            case "munderover" when items.Count == 3:
                w.Append("<m:limUpp><m:e>");
                Script(w, "limLow", items[0], ("lim", items[1]));
                w.Append("</m:e>");
                Argument(w, "lim", items[2]);
                w.Append("</m:limUpp>");
                break;
            case "munder" or "mover" when items.Count == 2:
                UnderOver(w, e, items);
                break;
            case "mtable":
                Matrix(w, e);
                break;
            case "mphantom":
                w.Append("<m:phant><m:phantPr><m:show m:val=\"0\"/></m:phantPr>");
                Argument(w, "e", items);
                w.Append("</m:phant>");
                break;
            case "mrow" when Style(e, "border").Length > 0:
                w.Append("<m:borderBox>");
                Argument(w, "e", items);
                w.Append("</m:borderBox>");
                break;
            case "mrow" when Style(e, "background").Contains("gradient", StringComparison.Ordinal) || Style(e, "text-decoration").Length > 0:
                string lines = Style(e, "background");
                w.Append("<m:borderBox><m:borderBoxPr><m:hideTop m:val=\"1\"/><m:hideBot m:val=\"1\"/><m:hideLeft m:val=\"1\"/><m:hideRight m:val=\"1\"/>");
                if (lines.Length == 0) w.Append("<m:strikeH m:val=\"1\"/>");
                if (lines.Contains("to bottom right", StringComparison.Ordinal)) w.Append("<m:strikeBLTR m:val=\"1\"/>");
                if (lines.Contains("to top right", StringComparison.Ordinal)) w.Append("<m:strikeTLBR m:val=\"1\"/>");
                w.Append("</m:borderBoxPr>");
                Argument(w, "e", items);
                w.Append("</m:borderBox>");
                break;
            default:
                Row(w, items);
                break;
        }
    }

    internal static string Combining(string accent) => accent switch { "^" => "\u0302", "ˇ" => "\u030C", "~" => "\u0303", "´" => "\u0301", "`" => "\u0300", "˙" => "\u0307", "¨" => "\u0308", "˘" => "\u0306", "¯" => "\u0305", "→" => "\u20D7", "˚" => "\u030A", _ => accent };

    private static void UnderOver(StringBuilder w, XElement e, List<XElement> items)
    {
        bool isUnder = e.Name.LocalName == "munder";
        string sign = items[1] is { Name.LocalName: "mo" } mark ? mark.Value : "";
        if (sign is "_" or "‾")
        {
            w.Append($"<m:bar><m:barPr><m:pos m:val=\"{(isUnder ? "bot" : "top")}\"/></m:barPr>");
            Argument(w, "e", items[0]);
            w.Append("</m:bar>");
            return;
        }
        if (sign is "⏞" or "⏟" or "⎴" or "⎵" or "⏠" or "⏡")
        {
            w.Append($"<m:groupChr><m:groupChrPr><m:chr m:val=\"{sign}\"/><m:pos m:val=\"{(isUnder ? "bot" : "top")}\"/><m:vertJc m:val=\"{(isUnder ? "top" : "bot")}\"/></m:groupChrPr>");
            Argument(w, "e", items[0]);
            w.Append("</m:groupChr>");
            return;
        }
        if (!isUnder && (string?)e.Attribute("accent") == "true")
        {
            w.Append($"<m:acc><m:accPr><m:chr m:val=\"{Escape(Combining(sign))}\"/></m:accPr>");
            Argument(w, "e", items[0]);
            w.Append("</m:acc>");
            return;
        }
        Script(w, isUnder ? "limLow" : "limUpp", items[0], ("lim", items[1]));
    }

    private static void Matrix(StringBuilder w, XElement e)
    {
        var rows = e.Elements().Select(static r => r.Elements().ToList()).ToList();
        // Tables as wide as the page only bring the number to its margin.
        if (Style(e, "width") == "100%")
        {
            foreach (var row in rows) row.RemoveAll(static c => !c.HasElements && Style(c, "width") == "50%");
            if (rows is [[var formula, var number]])
            {
                Row(w, [.. formula.Elements()]);
                Run(w, "\u2003\u2003", null, isText: true);
                Row(w, [.. number.Elements()]);
                return;
            }
        }
        int columns = rows.Count == 0 ? 0 : rows.Max(static r => r.Count);
        if (columns == 0) return;
        var cells = Enumerable.Range(0, columns).Select(i => rows.Find(r => i < r.Count)![i]).ToList();
        bool isAligned = cells.Exists(static c => Style(c, "padding-right") == "0" || Style(c, "padding-left") == "0");
        w.Append("<m:m><m:mPr><m:baseJc m:val=\"center\"/>").Append(isAligned ? "<m:cGpRule m:val=\"3\"/><m:cGp m:val=\"0\"/>" : "").Append("<m:mcs>");
        foreach (var cell in cells) w.Append($"<m:mc><m:mcPr><m:count m:val=\"1\"/><m:mcJc m:val=\"{(Style(cell, "text-align") is { Length: > 0 } side ? side : "center")}\"/></m:mcPr></m:mc>");
        w.Append("</m:mcs></m:mPr>");
        foreach (var row in rows)
        {
            w.Append("<m:mr>");
            for (int i = 0; i < columns; i++)
            {
                var content = i < row.Count ? row[i].Elements().ToList() : [];
                while (content is [{ Name.LocalName: "mrow" } only] && !only.Elements().Any(IsFence) && only.Attribute("style") is null) content = [.. only.Elements()];
                w.Append("<m:e>");
                // LibreOffice stumbles over an operator without anything on its left.
                if (content.Count == 0 || content[0].Name.LocalName == "mo" && !IsFence(content[0])) Run(w, "\u200B", "p");
                Row(w, content);
                w.Append("</m:e>");
            }
            w.Append("</m:mr>");
        }
        w.Append("</m:m>");
    }
}
