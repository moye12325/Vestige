using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vestige.Imaging;

internal sealed record DevelopLens(int Distortion, int RedShift, int BlueShift)
{
    public void Validate()
    {
        if (Distortion is < -100 or > 100 || RedShift is < -100 or > 100 || BlueShift is < -100 or > 100)
            throw new ArgumentOutOfRangeException(nameof(DevelopLens));
    }
}

internal static partial class DevelopRenderer
{
    // Inverse sampling uses the optical center of the entire upright frame. Cropping
    // and mask positions are expressed in corrected coordinates, even after rotation.
    private sealed class LensSampler
    {
        private readonly int width, height;
        private readonly float cx, cy, radial, scale, red, blue;
        private readonly byte[]? bgr;
        private readonly ushort[]? rgb;
        private readonly float[] table;

        internal LensSampler(BitmapSource input, DevelopLens lens, CancellationToken token)
        {
            width = input.PixelWidth;
            height = input.PixelHeight;
            cx = (width - 1) * .5f;
            cy = (height - 1) * .5f;
            float strength = lens.Distortion * .0018f;
            radial = strength / Math.Max(1, cx * cx + cy * cy);
            red = lens.RedShift * .000075f;
            blue = lens.BlueShift * .000075f;
            // Constrain the largest sampling radius so no transparent wedges appear.
            scale = 1 / (1 + Math.Max(0, strength) + Math.Max(0, Math.Max(red, blue)));
            bool high = input.Format == PixelFormats.Rgb48;
            table = high ? Linear16.Value : Linear;
            if (high) rgb = new ushort[width * height * 3];
            else
            {
                if (input.Format != PixelFormats.Bgr24) input = new FormatConvertedBitmap(input, PixelFormats.Bgr24, null, 0);
                bgr = new byte[width * height * 3];
            }
            for (int y = 0; y < height; y += 128)
            {
                token.ThrowIfCancellationRequested();
                input.CopyPixels(new Int32Rect(0, y, width, Math.Min(height - y, 128)), (Array?)rgb ?? bgr!,
                    width * (high ? 6 : 3), y * width * 3);
            }
        }

        internal (float R, float G, float B) Sample(int u, int v)
        {
            float dx = u - cx, dy = v - cy;
            float factor = 1 + radial * (dx * dx + dy * dy);
            float ChannelAt(float distance, int channel)
            {
                float x = Math.Clamp(cx + dx * distance, 0, width - 1);
                float y = Math.Clamp(cy + dy * distance, 0, height - 1);
                int left = (int)x, top = (int)y;
                int a = (top * width + left) * 3 + (rgb == null ? 2 - channel : channel);
                int b = left + 1 < width ? a + 3 : a;
                int next = top + 1 < height ? 3 * width : 0;
                float Value(int index) => table[rgb == null ? bgr![index] : rgb[index]];
                float t = x - left, s = y - top;
                return (Value(a) * (1 - t) + Value(b) * t) * (1 - s) + (Value(a + next) * (1 - t) + Value(b + next) * t) * s;
            }
            return (ChannelAt((factor + red) * scale, 0), ChannelAt(factor * scale, 1), ChannelAt((factor + blue) * scale, 2));
        }
    }
}
