using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vestige.Proof;

// Only for pointwise edits. No averaging or max pooling: select a complete,
// unmodified source pixel in each cell, with jitter to avoid a fixed stripe phase.
internal static class PointSampler
{
    internal static BitmapSource Take(BitmapSource input, int step, CancellationToken token = default)
    {
        if (step is not (4 or 8)) throw new ArgumentOutOfRangeException(nameof(step));
        token.ThrowIfCancellationRequested();
        if (input.Format != PixelFormats.Bgr32 && input.Format != PixelFormats.Rgb48)
            input = AutoComparison.Bgr(input);
        int width = input.PixelWidth, height = input.PixelHeight, bytes = input.Format.BitsPerPixel / 8;
        int w = (width + step - 1) / step, h = (height + step - 1) / step;
        int stride = checked(width * bytes);
        var band = new byte[checked(stride * step)];
        var output = new byte[checked(w * h * bytes)];
        uint state = 0x6a09e667; // local and fixed so repeats do not depend on input order or runtime RNG
        for (int y = 0; y < h; y++)
        {
            token.ThrowIfCancellationRequested();
            int top = Boundary(y, height, h), rows = Boundary(y + 1, height, h) - top;
            input.CopyPixels(new Int32Rect(0, top, width, rows), band, stride, 0);
            int left = 0;
            for (int x = 0; x < w; x++)
            {
                int right = Boundary(x + 1, width, w);
                int sx = left + Offset(right - left), sy = Offset(rows);
                band.AsSpan(sy * stride + sx * bytes, bytes).CopyTo(output.AsSpan((y * w + x) * bytes, bytes));
                left = right;
            }
        }
        var sample = BitmapSource.Create(w, h, 96, 96, input.Format, null, output, w * bytes);
        sample.Freeze();
        return sample;

        static int Boundary(int index, int size, int cells) => (int)((long)index * size / cells);

        int Offset(int length)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (int)(((ulong)state * (uint)length) >> 32);
        }
    }
}
