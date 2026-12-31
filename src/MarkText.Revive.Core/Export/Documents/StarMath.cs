using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace MarkText.Revive.Core.Export.Documents;

/// <summary>Adds the formula language of LibreOffice to MathML. LibreOffice prefers it, because its own reading of MathML loses accents, braces and more.</summary>
internal static class StarMath
{
    public static string Annotate(string mathMl)
    {
        XElement root;
        try { root = XElement.Parse(mathMl, LoadOptions.PreserveWhitespace); }
        catch (XmlException) { return mathMl; }
        var ns = root.Name.Namespace;
        string source = Row([.. root.Elements()]);
        root.ReplaceNodes(new XElement(ns + "semantics", new XElement(ns + "mrow", root.Nodes()), new XElement(ns + "annotation", new XAttribute("encoding", "StarMath 5.0"), source)));
        return root.ToString(SaveOptions.DisableFormatting);
    }

    private static string Quote(string text) => text.Length == 0 ? "{}" : "\"" + text.Replace('"', '″') + "\"";

    private static string Group(XElement? e) => e is null ? "{}" : "{" + Node(e) + "}";
    private static string Group(IEnumerable<XElement> items) => "{" + Row([.. items]) + "}";

    private static bool IsFence(XElement e) => e.Name.LocalName == "mo" && (string?)e.Attribute("fence") == "true";

    private static string Bracket(string sign, bool isLeft) => sign switch
    {
        "" or "." => "none",
        "{" => "lbrace",
        "}" => "rbrace",
        "|" or "∣" => isLeft ? "lline" : "rline",
        "‖" or "∥" => isLeft ? "ldline" : "rdline",
        "⟨" => "langle",
        "⟩" => "rangle",
        "⌊" => "lfloor",
        "⌋" => "rfloor",
        "⌈" => "lceil",
        "⌉" => "rceil",
        "(" or ")" or "[" or "]" => sign,
        _ => "none",
    };

    private static string Row(List<XElement> items)
    {
        if (items.Count > 1 && (IsFence(items[0]) || IsFence(items[^1])))
        {
            bool opens = IsFence(items[0]), closes = IsFence(items[^1]);
            var inside = items.GetRange(opens ? 1 : 0, items.Count - (opens ? 1 : 0) - (closes ? 1 : 0));
            var w = new StringBuilder($"left {Bracket(opens ? items[0].Value : "", true)} ");
            foreach (var e in inside) w.Append(IsFence(e) ? " mline " : "");
            if (inside.Exists(IsFence))
            {
                int at = inside.FindIndex(IsFence);
                w.Clear().Append($"left {Bracket(opens ? items[0].Value : "", true)} {Group(inside[..at])} mline {Group(inside[(at + 1)..].Where(static e => !IsFence(e)))}");
            }
            else w.Append(Group(inside));
            return w.Append($" right {Bracket(closes ? items[^1].Value : "", false)}").ToString();
        }
        var text = new StringBuilder();
        bool needsLeft = true;
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Name.LocalName == "mo" && !IsFence(items[i]))
            {
                string sign = items[i].Value;
                bool isSign = needsLeft && sign is "−" or "-" or "+" or "±" or "∓" && needsLeft;
                if (Operator(sign) is { } known) text.Append(isSign ? "" : needsLeft ? "{} " : "").Append(known).Append(i == items.Count - 1 || items[i + 1].Name.LocalName == "mo" && known is not ("," or ";") ? " {} " : " ");
                else text.Append(Quote(sign)).Append(' ');
                needsLeft = Operator(sign) is not null;
                continue;
            }
            text.Append(Node(items[i])).Append(' ');
            needsLeft = items[i].Name.LocalName == "mspace";
        }
        return text.ToString();
    }

    private static string? Operator(string sign) => sign switch
    {
        "=" or "+" or "<" or ">" => sign,
        "−" or "-" => "-",
        "±" => "+-",
        "∓" => "-+",
        "×" => "times",
        "⋅" or "·" => "cdot",
        "÷" => "div",
        "∗" => "*",
        "≤" => "<=",
        "≥" => ">=",
        "≠" => "<>",
        "≈" => "approx",
        "≡" => "equiv",
        "∼" => "sim",
        "≃" => "simeq",
        "∝" => "prop",
        "→" => "toward",
        "⇒" => "drarrow",
        "⇐" => "dlarrow",
        "⇔" => "dlrarrow",
        "∈" => "in",
        "∉" => "notin",
        "⊂" => "subset",
        "⊆" => "subseteq",
        "⊃" => "supset",
        "⊇" => "supseteq",
        "∪" => "union",
        "∩" => "intersection",
        "∧" => "and",
        "∨" => "or",
        "⊕" => "oplus",
        "⊗" => "otimes",
        "⊥" => "ortho",
        "∥" => "parallel",
        _ => null,
    };

    private static string? Large(XElement e) => e.Name.LocalName != "mo" ? null : e.Value switch { "∑" => "sum", "∏" => "prod", "∐" => "coprod", "∫" => "int", "∬" => "iint", "∭" => "iiint", "∮" => "lint", "∯" => "llint", "∰" => "lllint", "⋃" or "⋂" or "⨆" or "⋁" or "⋀" or "⨁" or "⨂" or "⨀" => "oper " + e.Value, _ => null };

    private static string Style(XElement e, string name)
    {
        foreach (string part in ((string?)e.Attribute("style") ?? "").Split(';')) if (part.Split(':', 2) is [var key, var value] && key.Trim() == name) return value.Trim();
        return "";
    }

    private static string Limits(XElement body, XElement? sub, XElement? super, bool isBeside)
    {
        if (Large(body) is { } large) return isBeside ? $"{{{large}{(sub is null ? "" : $" _{Group(sub)}")}{(super is null ? "" : $" ^{Group(super)}")} {{}}}}" : $"{{{large}{(sub is null ? "" : $" from {Group(sub)}")}{(super is null ? "" : $" to {Group(super)}")} {{}}}}";
        string prefix = isBeside ? "" : "c";
        return $"{{{Group(body)}{(sub is null ? "" : $" {(isBeside ? "_" : prefix + "sub")} {Group(sub)}")}{(super is null ? "" : $" {(isBeside ? "^" : prefix + "sup")} {Group(super)}")}}}";
    }

    private static string Node(XElement e)
    {
        var items = e.Elements().ToList();
        switch (e.Name.LocalName)
        {
            case "mi":
                if (e.Value.Length == 1 && char.IsAsciiLetter(e.Value[0]) && (string?)e.Attribute("mathvariant") != "normal") return e.Value;
                return (string?)e.Attribute("mathvariant") == "normal" || e.Value.Length > 2 || !e.Value.All(char.IsLetter) ? Quote(e.Value) : $"ital {Quote(e.Value)}";
            case "mn":
                return e.Value.All(static c => char.IsAsciiDigit(c) || c == '.') ? e.Value : Quote(e.Value);
            case "mo":
                return Large(e) is { } large ? $"{{{large} {{}}}}" : Row([e]);
            case "mtext":
                return Style(e, "font-weight") == "bold" ? $"bold {Quote(e.Value)}" : Quote(e.Value);
            case "mspace":
                double em = double.TryParse(((string?)e.Attribute("width") ?? "").Replace("em", "", StringComparison.Ordinal), System.Globalization.CultureInfo.InvariantCulture, out double width) ? width : 0;
                return em >= 1.8 ? "~~~~" : em >= 0.9 ? "~~" : em >= 0.4 ? "~" : em > 0.05 ? "`" : "";
            case "mfrac" when items.Count == 2:
                return ((string?)e.Attribute("linethickness"))?.StartsWith("0em", StringComparison.Ordinal) == true ? $"{{stack {{{Group(items[0])} # {Group(items[1])}}}}}" : $"{{{Group(items[0])} over {Group(items[1])}}}";
            case "msqrt": return $"{{sqrt {Group(items)}}}";
            case "mroot" when items.Count == 2: return $"{{nroot {Group(items[1])} {Group(items[0])}}}";
            case "msub" when items.Count == 2: return Limits(items[0], items[1], null, true);
            case "msup" when items.Count == 2: return Limits(items[0], null, items[1], true);
            case "msubsup" when items.Count == 3: return Limits(items[0], items[1], items[2], true);
            case "munderover" when items.Count == 3: return Limits(items[0], items[1], items[2], false);
            case "munder" or "mover" when items.Count == 2:
                bool isUnder = e.Name.LocalName == "munder";
                string sign = items[1].Name.LocalName == "mo" ? items[1].Value : "";
                if (sign is "_" or "‾") return $"{{{(isUnder ? "underline" : "overline")} {Group(items[0])}}}";
                if (sign is "⏞" or "⏟") return $"{{{Group(items[0])} {(isUnder ? "underbrace" : "overbrace")} {{}}}}";
                // The text at a brace belongs to the brace.
                if (items[0] is { Name.LocalName: "munder" or "mover" } inner && inner.Elements().ToList() is [var body, { Name.LocalName: "mo", Value: "⏞" or "⏟" } brace]) return $"{{{Group(body)} {(brace.Value == "⏟" ? "underbrace" : "overbrace")} {Group(items[1])}}}";
                if (!isUnder && (string?)e.Attribute("accent") == "true")
                {
                    bool isWide = (string?)items[1].Attribute("stretchy") == "true" || items[0].Value.Length > 1;
                    string? accent = sign switch { "^" => isWide ? "widehat" : "hat", "ˇ" => "check", "~" => isWide ? "widetilde" : "tilde", "´" => "acute", "`" => "grave", "˙" => "dot", "¨" => "ddot", "⃛" => "dddot", "˘" => "breve", "¯" => isWide ? "overline" : "bar", "→" or "⃗" => isWide ? "widevec" : "vec", "˚" => "circle", _ => null };
                    if (accent is not null) return $"{{{accent} {Group(items[0])}}}";
                }
                return isUnder ? Limits(items[0], items[1], null, false) : Limits(items[0], null, items[1], false);
            case "mtable":
                var rows = e.Elements().Select(static r => r.Elements().ToList()).ToList();
                if (Style(e, "width") == "100%")
                {
                    foreach (var row in rows) row.RemoveAll(static c => !c.HasElements && Style(c, "width") == "50%");
                    if (rows is [[var formula, var number]]) return $"{Row([.. formula.Elements()])} ~~~~ {Row([.. number.Elements()])}";
                }
                int columns = rows.Count == 0 ? 0 : rows.Max(static r => r.Count);
                return columns == 0 ? "{}" : $"{{matrix {{{string.Join(" ## ", rows.Select(r => string.Join(" # ", Enumerable.Range(0, columns).Select(i => i >= r.Count ? "{}" : (Style(r[i], "text-align") switch { "left" => "alignl ", "right" => "alignr ", _ => "" }) + Group(r[i].Elements())))))}}}}}";
            case "mphantom": return $"{{phantom {Group(items)}}}";
            case "mrow" when Style(e, "background").Contains("gradient", StringComparison.Ordinal) || Style(e, "text-decoration").Length > 0: return $"{{overstrike {Group(items)}}}";
            default: return items.Count == 0 ? "{}" : Group(items);
        }
    }
}
