using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vestige.Imaging;

// Displayed content rectangle to full, EXIF-corrected source. Work in continuous pixel
// coordinates here, so the same formula handles the pointer, edges and overlay centers.
internal sealed class DevelopMaskView(Rect image, DevelopCrop crop, int width, int height)
{
    private readonly Int32Rect bounds = crop.PixelBounds(width, height);
    public Rect Image => image;

    public double BrushRadius(double radius) => radius * Math.Min(width, height) * image.Width / bounds.Width;

    public Point ToSource(Point point) => Sample(Math.Clamp((point.X - image.Left) / image.Width, 0, 1),
        Math.Clamp((point.Y - image.Top) / image.Height, 0, 1));

    private Point Sample(double horizontal, double vertical)
    {
        double x = bounds.X + horizontal * bounds.Width, y = bounds.Y + vertical * bounds.Height;
        return crop.QuarterTurns switch
        {
            1 => new(y / width, (height - x) / height),
            2 => new((width - x) / width, (height - y) / height),
            3 => new((width - y) / width, x / height),
            _ => new(x / width, y / height)
        };
    }

    // A proof of coverage, independent of layer visibility, strength and the current color settings.
    public BitmapSource Overlay(DevelopMask mask, bool inverted, CancellationToken token = default)
    {
        var sample = mask.Prepare(width, height);
        double scale = Math.Min(1, 1024 / Math.Max(image.Width, image.Height));
        int w = Math.Max(1, (int)Math.Round(image.Width * scale));
        int h = Math.Max(1, (int)Math.Round(image.Height * scale));
        var bytes = new byte[4 * w * h];
        for (int y = 0; y < h; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < w; x++)
            {
                var point = Sample((x + .5) / w, (y + .5) / h);
                double weight = sample.Weight(point.X, point.Y);
                int i = 4 * (y * w + x);
                bytes[i] = 91;
                bytes[i + 1] = 58;
                bytes[i + 2] = 255;
                bytes[i + 3] = (byte)Math.Round(128 * (inverted ? 1 - weight : weight));
            }
        }
        var overlay = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bytes, 4 * w);
        overlay.Freeze();
        return overlay;
    }
}
