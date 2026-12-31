using MarkText.Revive.Core.Editing;
using MarkText.Revive.Core.Markdown;
using MarkText.Revive.Core.Text;

namespace MarkText.Revive.Tests;

/// <summary>Pictures whose bytes are written into the text, as web clippers and other editors save them.</summary>
public class EmbeddedPictureTests
{
    private static readonly string s_data = string.Concat(Enumerable.Range(0, 40_000).Select(static i => (char)(i % 26 + (i % 3 == 0 ? 'a' : 'A')))) + "/+==";
    private static readonly string s_picture = $"![封面](data:image/jpeg;base64,{s_data})";
    private static readonly string s_words = string.Concat(Enumerable.Repeat("Some words 和中文，in a long line. ", 400));

    private static EditorSession Open(string text) => new(new MarkdownDocument(new TextDocument(Rope.From(text)), MarkdownOptions.Default));

    private static List<(EditorUnit Unit, Projection Shown)> Show(EditorSession session, int caret = -1)
    {
        var shown = new List<(EditorUnit, Projection)>();
        for (int block = 0; block < session.Markdown.Blocks.Count; block++)
        {
            int origin = session.Markdown.StartOf(block);
            foreach (var unit in session.UnitsOf(block))
            {
                var place = new UnitRef(block, 0, origin, unit);
                var text = place.TextIn(session.Text);
                int at = caret < 0 || caret < origin + unit.Start || caret > origin + unit.End ? -1 : text.FromSource(caret - origin);
                shown.Add((unit, session.Project(place, text, at, at)));
            }
        }
        return shown;
    }

    public static TheoryData<string, int> Documents() => new()
    {
        { s_picture, 1 },
        { $"# Title\n\n{s_picture}\r\n\r\ntext after", 1 },
        { $"> - {s_picture}\n", 1 },
        { $"## {s_picture}\n", 1 },
        { $"| a |\n|---|\n| {s_picture} |\n", 1 },
        { $"[{s_picture}](https://example.com)", 1 },
        { $"<img alt=\"x\" src=\"data:image/png;base64,{s_data}\"> and text", 1 },
        { $"{s_picture} {s_picture}\n{s_picture}", 3 },
        { $"{s_words}{s_picture}{s_words}{s_picture}{s_words}{s_words}", 2 },
        { $"{s_words}{s_words[..3000]}{s_picture}{s_words}{s_words}", 1 },
        { $"text ![a][x] text\n\n[x]: data:image/png;base64,{s_data}\n", 1 },
        { $"text ![a][x] text\n\n[x]: <data:image/png;base64,{s_data}>\n", 1 },
    };

    [Theory, MemberData(nameof(Documents))]
    public void PicturesStayWholeAndTheirContentIsNeverShown(string text, int pictures)
    {
        var session = Open(text);
        var shown = Show(session);
        Assert.Equal(pictures, shown.Sum(static s => s.Shown.Runs.Count(static r => r.Object == InlineObject.Image)));
        string piece = s_data[5000..5020];
        Assert.DoesNotContain(shown, s => s.Shown.Display.Contains(piece, StringComparison.Ordinal));
        for (int at = text.IndexOf("data:", StringComparison.Ordinal); at >= 0; at = text.IndexOf("data:", at + 1, StringComparison.Ordinal))
            Assert.DoesNotContain(Show(session, at), s => s.Shown.Display.Contains(piece, StringComparison.Ordinal));
        Assert.Equal(text, session.Text.ToString());
    }

    [Fact]
    public void LongTextAroundPicturesIsStillCut()
    {
        var units = Show(Open($"{s_words}{s_words}{s_picture}{s_words}{s_words}{s_picture}{s_words}")).ConvertAll(static s => s.Unit);
        Assert.InRange(units.Count, 3, 6);
        Assert.All(units, static u => Assert.InRange(u.End - u.Start - u.EmbeddedLength, 1, 26_000));
        for (int i = 1; i < units.Count; i++) Assert.Equal(units[i - 1].End, units[i].Start);
    }

    [Fact]
    public void TheSourceNextToTheCaretIsShortened()
    {
        var shown = Show(Open($"before\n\n{s_picture}"), "before\n\n".Length)[^1].Shown;
        Assert.Equal("![封面](data:image/jpeg;base64,…)" + Projection.ObjectCharacter, shown.Display);
    }

    [Fact]
    public void TheCaretStepsOverTheContentAndItGoesAtOnce()
    {
        var session = Open(s_picture);
        int from = s_picture.IndexOf(',') + 1, to = s_picture.Length - 1;
        session.MoveTo(from);
        session.MoveHorizontally(1, false, false);
        Assert.InRange(session.Caret, to, s_picture.Length);
        session.MoveTo(from);
        session.Delete();
        Assert.Equal("![封面](data:image/jpeg;base64,)", session.Text.ToString());
        session.Undo();
        Assert.Equal(s_picture, session.Text.ToString());
        session.MoveTo(to);
        session.Backspace();
        Assert.Equal("![封面](data:image/jpeg;base64,)", session.Text.ToString());
        session.Undo();
        Assert.Equal(s_picture, session.Text.ToString());
    }

    [Theory]
    [InlineData("![a](data:image/png;base64,iVBORw0KGgo=)")]
    [InlineData("data: some, text")]
    [InlineData("metadata:")]
    public void OtherTextIsLeftAlone(string text) => Assert.Equal(0, EmbeddedData.LengthIn(text + " " + s_words));
}
