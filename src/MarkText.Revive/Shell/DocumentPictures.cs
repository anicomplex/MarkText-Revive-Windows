using System.Windows.Media.Imaging;
using MarkText.Revive.Core.Diagrams;
using MarkText.Revive.Core.Export.Documents;
using MarkText.Revive.Core.Mathematics;
using MarkText.Revive.Core.Text;
using MarkText.Revive.Editor;

namespace MarkText.Revive.Shell;

/// <summary>Pictures, diagrams and formulas for documents of other programs. Runs on a thread for pages, not on that of the window.</summary>
internal sealed class DocumentPictures(ImageStore images, string? folder, DocumentFormat format, DiagramColors colors, Dictionary<string, string> answers, Rope text, MarkdownOptions syntax, CancellationToken stop)
{
    private const double Sharpness = 2, LargestSide = 6000;
    private readonly Dictionary<string, PictureFile?> _known = [];
    private EquationLabels? _labels;
    private bool _isOffline;

    public PictureFile? Load(string url)
    {
        stop.ThrowIfCancellationRequested();
        string address = ImageStore.Resolve(url, folder);
        if (_known.TryGetValue(address, out var known)) return known;
        return _known[address] = Read(address);
    }

    private PictureFile? Read(string address)
    {
        bool isRemote = ImageStore.IsRemote(address);
        if (!images.Allows(address) || isRemote && _isOffline) return null;
        try
        {
            var bytes = Task.Run(() => ImageStore.ReadAsync(address), stop).GetAwaiter().GetResult();
            string? file = isRemote || address.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? null : address;
            // Kinds of pictures that every program knows go in as they are.
            string? extension = bytes is [0x89, (byte)'P', (byte)'N', (byte)'G', ..] ? ".png" : bytes is [0xFF, 0xD8, ..] ? ".jpg" : bytes is [(byte)'G', (byte)'I', (byte)'F', ..] && format.Id is not ("rtf" or "tex") ? ".gif" : null;
            if (extension is not null)
            {
                var frame = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
                // Few of them turn photos the way that the camera says.
                if (ImageStore.Orientation(frame) == 1) return new PictureFile(bytes, extension, frame.PixelWidth, frame.PixelHeight, file);
            }
            var entry = new ImageEntry(address);
            ImageStore.Decode(entry, bytes);
            var picture = Png(dc => dc.DrawImage(entry.Source, new Rect(entry.Size)), entry.Size, entry.IsVector ? Sharpness : entry.Source is BitmapSource bitmap ? bitmap.PixelWidth / entry.Size.Width : 1);
            // Formats that only point to pictures can point to this one, except for LaTeX, which reads few kinds.
            return format.Id == "tex" ? picture : picture with { Address = file };
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            // Damaged files fail in many ways. A picture that is missing must not keep anybody from the text.
            _isOffline |= isRemote;
            return null;
        }
    }

    public PictureFile? Draw(string language, string code)
    {
        stop.ThrowIfCancellationRequested();
        if (!UnitBuilder.IsDiagram(language)) return null;
        try
        {
            string? svg = Diagram.NeedsServer(language) ? answers.GetValueOrDefault(code) : Diagram.ToSvg(language, code, colors);
            if (svg is null) return null;
            var (drawing, size) = Svg.Render(svg);
            return Png(dc => dc.DrawDrawing(drawing), size, Sharpness);
        }
        catch (Exception) { return null; }
    }

    /// <summary>Draws a formula in the size of the text.</summary>
    public PictureFile? Set(string source, bool isDisplay, int number)
    {
        stop.ThrowIfCancellationRequested();
        try
        {
            var labels = EquationLabels.ReferencesIn(source).Length > 0 ? _labels ??= new EquationLabels(text, BlockParser.ParseAll(text, syntax), syntax) : null;
            var formula = FormulaRenderer.Get(source, isDisplay, number, labels);
            if (formula.Body is not { } body) return null;
            const double Size = 14 * FormulaRenderer.Scale;
            double tags = formula.Tags.Count > 0 ? formula.Tags.Max(static t => t.Box.Width) + 3 : 0;
            var size = new Size(Math.Ceiling((body.Width + tags) * Size) + 2, Math.Ceiling((body.Height + body.Depth) * Size) + 2);
            double baseline = body.Height * Size + 1;
            return Png(dc =>
            {
                FormulaRenderer.Draw(dc, body, new Point(1, baseline), Size, Brushes.Black, static name => Core.Theming.Rgba.Parse(name) is { } c ? new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B)) : null);
                foreach (var (tag, y) in formula.Tags) FormulaRenderer.Draw(dc, tag, new Point(size.Width - 1 - tag.Width * Size, baseline + y * Size), Size, Brushes.Black, static _ => null);
            }, size, 4);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException) { return null; }
    }

    private static PictureFile Png(Action<DrawingContext> draw, Size size, double scale)
    {
        scale = Math.Min(scale, LargestSide / Math.Max(1, Math.Max(size.Width, size.Height)));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(scale, scale));
            draw(dc);
        }
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(size.Width * scale)), Math.Max(1, (int)Math.Ceiling(size.Height * scale)), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return new PictureFile(stream.ToArray(), ".png", size.Width, size.Height);
    }
}
