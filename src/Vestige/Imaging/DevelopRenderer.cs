using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vestige.Imaging;

// Exposure is stored in hundredths of a stop. Temperature and tint are relative shifts of a rendered image.
internal sealed record DevelopSettings(int Exposure = 0, int Contrast = 0, int Highlights = 0, int Shadows = 0,
    int Temperature = 0, int Tint = 0, int Saturation = 0, int Blacks = 0, int Whites = 0)
{
    public DevelopCrop Crop { get; init; } = new();

    public DevelopLayers Layers { get; init; } = DevelopLayers.Empty;
    public bool HasColorEdits => Exposure != 0 || Contrast != 0 || Highlights != 0 || Shadows != 0 ||
        Temperature != 0 || Tint != 0 || Saturation != 0 || Blacks != 0 || Whites != 0;

    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Crop);
        ArgumentNullException.ThrowIfNull(Layers);
        static void Check(int value, int limit, string name)
        {
            if (value < -limit || value > limit) throw new ArgumentOutOfRangeException(name);
        }
        Check(Exposure, 300, nameof(Exposure));
        Check(Contrast, 100, nameof(Contrast));
        Check(Highlights, 100, nameof(Highlights));
        Check(Shadows, 100, nameof(Shadows));
        Check(Blacks, 100, nameof(Blacks));
        Check(Whites, 100, nameof(Whites));
        Check(Temperature, 100, nameof(Temperature));
        Check(Tint, 100, nameof(Tint));
        Check(Saturation, 100, nameof(Saturation));
    }
}

internal static class DevelopRenderer
{
    private const int Resolution = 32768;
    private static readonly float[] Linear = Enumerable.Range(0, 256).Select(i => (float)Decode(i / 255d)).ToArray();
    private static readonly Lazy<float[]> Linear16 = new(() => Enumerable.Range(0, 65536)
        .Select(i => (float)Decode(i / 65535d)).ToArray());
    private static readonly byte[] Srgb = Enumerable.Range(0, Resolution + 1)
        .Select(i => (byte)Math.Round(255 * Encode(i / (double)Resolution))).ToArray();

    private static double Decode(double x) => x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
    private static double Encode(double x) => x <= .0031308 ? x * 12.92 : 1.055 * Math.Pow(x, 1 / 2.4) - .055;
    private static byte Channel(float value) => Srgb[(int)(Math.Clamp(value, 0, 1) * Resolution + .5f)];

    // Compose five monotonic curves in display space. A single gain for all channels preserves
    // chromaticity through the tone controls, up to the final clamp at the sRGB gamut boundary.
    private static float[] ToneGain(DevelopSettings edit)
    {
        if (edit.Contrast == 0 && edit.Highlights == 0 && edit.Shadows == 0 && edit.Blacks == 0 && edit.Whites == 0) return [];
        var table = new float[Resolution + 1];
        for (int i = 1; i <= Resolution; i++)
        {
            double linear = i / (double)Resolution;
            double x = Encode(linear);
            if (x < .72) x += edit.Shadows * .009 * x * (1 - x / .72);
            if (x > .28) x += edit.Highlights * .009 * (x - .28) * (1 - x) / .72;
            x += edit.Contrast * .009 * x * (1 - x) * (2 * x - 1);
            x += edit.Blacks * .001 * Math.Pow(1 - x, 5);
            x += edit.Whites * .001 * Math.Pow(x, 5);
            x = Math.Clamp(x, 0, 1);
            table[i] = (float)(Decode(x) / linear);
        }
        table[0] = table[1];
        return table;
    }

    private sealed class Adjustment(DevelopSettings edit, float[] tone)
    {
        private readonly float red = MathF.Pow(2, edit.Exposure / 100f + edit.Temperature * .005f + edit.Tint * .002f);
        private readonly float green = MathF.Pow(2, edit.Exposure / 100f - edit.Tint * .003f);
        private readonly float blue = MathF.Pow(2, edit.Exposure / 100f - edit.Temperature * .005f + edit.Tint * .002f);
        private readonly float saturation = 1 + edit.Saturation / 100f;

        public void Apply(ref float r, ref float g, ref float b, float weight)
        {
            float nr = r * red, ng = g * green, nb = b * blue;
            float y = .2126f * nr + .7152f * ng + .0722f * nb;
            float gain = tone.Length == 0 || y >= 1 ? 1 : tone[(int)(y * Resolution + .5f)];
            // Retain values above display white until final encoding. A later exposure can recover them.
            float Blend(float input, float shifted)
            {
                float adjusted = Math.Max(0, (y + (shifted - y) * saturation) * gain);
                return weight == 1 ? adjusted : input + (adjusted - input) * weight;
            }
            r = Blend(r, nr);
            g = Blend(g, ng);
            b = Blend(b, nb);
        }
    }

    public static BitmapSource Render(BitmapSource source, DevelopSettings edit, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        edit.Validate();
        if ((long)source.PixelWidth * source.PixelHeight > ImageThumbnails.MaxActualSizePixels)
            throw new ArgumentException("照片超过 7200 万像素。", nameof(source));
        int fullWidth = source.PixelWidth, fullHeight = source.PixelHeight;
        var bounds = edit.Crop.PixelBounds(fullWidth, fullHeight);
        bool highDepth = source.Format == PixelFormats.Rgb48;
        if (!highDepth) source = edit.Crop.Apply(source);
        token.ThrowIfCancellationRequested();
        // Curves depend only on these three controls. Share the table within this render,
        // keeping the order, exposure, color balance and saturation of each adjustment.
        Dictionary<(int, int, int, int, int), float[]>? curves = null;
        Adjustment PrepareColor(DevelopSettings color)
        {
            var key = (color.Contrast, color.Highlights, color.Shadows, color.Blacks, color.Whites);
            if (key == default) return new(color, []);
            curves ??= new();
            if (!curves.TryGetValue(key, out var tone)) curves.Add(key, tone = ToneGain(color));
            return new(color, tone);
        }
        var global = edit.HasColorEdits ? PrepareColor(edit) : null;
        var layers = edit.Layers.Where(l => l.Visible && l.Opacity > 0 && l.Settings.HasColorEdits)
            .Select(l =>
            {
                token.ThrowIfCancellationRequested();
                var mask = l.Prepare(fullWidth, fullHeight);
                token.ThrowIfCancellationRequested();
                return (Mask: mask, Color: PrepareColor(l.Settings));
            }).ToArray();
        token.ThrowIfCancellationRequested();
        bool neutral = global == null && layers.Length == 0;
        if (!highDepth && neutral) return source;
        int width = bounds.Width, height = bounds.Height, stride = width * 3;
        var pixels = new byte[stride * height];
        var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 8 };

        // Invert the actual integer crop and turn, including rounded edges on odd dimensions.
        (int U, int V) Original(int column, int row)
        {
            int x = column + bounds.X, y = row + bounds.Y;
            return edit.Crop.QuarterTurns switch
            {
                1 => (y, fullHeight - 1 - x),
                2 => (fullWidth - 1 - x, fullHeight - 1 - y),
                3 => (fullWidth - 1 - y, x),
                _ => (x, y)
            };
        }

        void Adjust(int i, int u, int v, float r, float g, float b)
        {
            global?.Apply(ref r, ref g, ref b, 1);
            foreach (var layer in layers)
            {
                float weight = (float)layer.Mask.PixelWeight(u, v);
                if (weight > 0) layer.Color.Apply(ref r, ref g, ref b, weight);
            }
            pixels[i] = Channel(b);
            pixels[i + 1] = Channel(g);
            pixels[i + 2] = Channel(r);
        }

        if (highDepth)
        {
            // WPF transforms can silently convert Rgb48 to 8 bits. Read upright source blocks
            // directly and rotate while writing the final BGR pixels. Bound temporary storage.
            const int edge = 256;
            int across = (width + edge - 1) / edge;
            int total = across * ((height + edge - 1) / edge);
            var linear = Linear16.Value;
            var buffers = new ushort[Math.Min(8, total)][];
            for (int i = 0; i < buffers.Length; i++) buffers[i] = new ushort[edge * edge * 3];
            var tiles = new (int Left, int Top, int Right, int Bottom, Int32Rect Input)[buffers.Length];
            for (int first = 0; first < total; first += buffers.Length)
            {
                int count = Math.Min(buffers.Length, total - first);
                for (int j = 0; j < count; j++)
                {
                    token.ThrowIfCancellationRequested();
                    int left = (first + j) % across * edge, top = (first + j) / across * edge;
                    int right = Math.Min(left + edge, width), bottom = Math.Min(top + edge, height);
                    var a = Original(left, top);
                    var b = Original(right - 1, bottom - 1);
                    var input = new Int32Rect(Math.Min(a.U, b.U), Math.Min(a.V, b.V),
                        Math.Abs(a.U - b.U) + 1, Math.Abs(a.V - b.V) + 1);
                    tiles[j] = (left, top, right, bottom, input);
                    source.CopyPixels(input, buffers[j], input.Width * 6, 0);
                }
                Parallel.For(0, count, options, j =>
                {
                    var (left, top, right, bottom, input) = tiles[j];
                    var samples = buffers[j];
                    for (int row = top; row < bottom; row++)
                    for (int col = left; col < right; col++)
                    {
                        if ((col & 63) == 0) token.ThrowIfCancellationRequested();
                        var (u, v) = Original(col, row);
                        int k = ((v - input.Y) * input.Width + u - input.X) * 3;
                        int i = row * stride + col * 3;
                        if (neutral)
                        {
                            pixels[i] = (byte)((samples[k + 2] + 128) / 257);
                            pixels[i + 1] = (byte)((samples[k + 1] + 128) / 257);
                            pixels[i + 2] = (byte)((samples[k] + 128) / 257);
                        }
                        else Adjust(i, u, v, linear[samples[k]], linear[samples[k + 1]], linear[samples[k + 2]]);
                    }
                });
            }
        }
        else
        {
            var bitmap = source.Format == PixelFormats.Bgr24 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0);
            bitmap.CopyPixels(pixels, stride, 0);
            token.ThrowIfCancellationRequested();
            Parallel.For(0, height, options, row =>
            {
                int i = row * stride;
                for (int column = 0; column < width; column++, i += 3)
                {
                    if ((column & 63) == 0) token.ThrowIfCancellationRequested();
                    var (u, v) = layers.Length == 0 ? default : Original(column, row);
                    Adjust(i, u, v, Linear[pixels[i + 2]], Linear[pixels[i + 1]], Linear[pixels[i]]);
                }
            });
        }
        token.ThrowIfCancellationRequested();
        var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, stride);
        result.Freeze();
        token.ThrowIfCancellationRequested();
        return result;
    }
}
