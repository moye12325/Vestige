using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vestige.Imaging;

// Exposure is stored in hundredths of a stop. Temperature and tint are relative shifts of a rendered image.
internal sealed record DevelopSettings(int Exposure = 0, int Contrast = 0, int Highlights = 0, int Shadows = 0,
    int Temperature = 0, int Tint = 0, int Saturation = 0)
{
    public DevelopCrop Crop { get; init; } = new();

    public DevelopLayers Layers { get; init; } = DevelopLayers.Empty;
    public bool HasColorEdits => Exposure != 0 || Contrast != 0 || Highlights != 0 || Shadows != 0 ||
        Temperature != 0 || Tint != 0 || Saturation != 0;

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
        Check(Temperature, 100, nameof(Temperature));
        Check(Tint, 100, nameof(Tint));
        Check(Saturation, 100, nameof(Saturation));
    }
}

internal static class DevelopRenderer
{
    private const int Resolution = 32768;
    private static readonly float[] Linear = Enumerable.Range(0, 256).Select(i => (float)Decode(i / 255d)).ToArray();
    private static readonly byte[] Srgb = Enumerable.Range(0, Resolution + 1)
        .Select(i => (byte)Math.Round(255 * Encode(i / (double)Resolution))).ToArray();

    private static double Decode(double x) => x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
    private static double Encode(double x) => x <= .0031308 ? x * 12.92 : 1.055 * Math.Pow(x, 1 / 2.4) - .055;
    private static byte Channel(float value) => Srgb[(int)(Math.Clamp(value, 0, 1) * Resolution + .5f)];

    // Compose three monotonic curves in display space. A single gain for all channels preserves
    // chromaticity through the tone controls, up to the final clamp at the sRGB gamut boundary.
    private static float[] ToneGain(DevelopSettings edit)
    {
        if (edit.Contrast == 0 && edit.Highlights == 0 && edit.Shadows == 0) return [];
        var table = new float[Resolution + 1];
        for (int i = 1; i <= Resolution; i++)
        {
            double linear = i / (double)Resolution;
            double x = Encode(linear);
            if (x < .72) x += edit.Shadows * .009 * x * (1 - x / .72);
            if (x > .28) x += edit.Highlights * .009 * (x - .28) * (1 - x) / .72;
            x += edit.Contrast * .009 * x * (1 - x) * (2 * x - 1);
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
        source = edit.Crop.Apply(source);
        token.ThrowIfCancellationRequested();
        // Curves depend only on these three controls. Share the table within this render,
        // keeping the order, exposure, color balance and saturation of each adjustment.
        Dictionary<(int, int, int), float[]>? curves = null;
        Adjustment PrepareColor(DevelopSettings color)
        {
            var key = (color.Contrast, color.Highlights, color.Shadows);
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
        if (global == null && layers.Length == 0) return source;
        int width = source.PixelWidth, height = source.PixelHeight, stride = width * 3;
        var pixels = new byte[stride * height];
        var bitmap = source.Format == PixelFormats.Bgr24 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0);
        bitmap.CopyPixels(pixels, stride, 0);
        token.ThrowIfCancellationRequested();
        var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 8 };
        Parallel.For(0, height, options, row =>
        {
            int i = row * stride;
            for (int column = 0; column < width; column++, i += 3)
            {
                if ((column & 63) == 0) token.ThrowIfCancellationRequested();
                float b = Linear[pixels[i]], g = Linear[pixels[i + 1]], r = Linear[pixels[i + 2]];
                global?.Apply(ref r, ref g, ref b, 1);
                if (layers.Length != 0)
                {
                    // Invert the actual integer crop and turn, including rounded edges on odd dimensions.
                    int x = column + bounds.X, y = row + bounds.Y;
                    (int u, int v) = edit.Crop.QuarterTurns switch
                    {
                        1 => (y, fullHeight - 1 - x),
                        2 => (fullWidth - 1 - x, fullHeight - 1 - y),
                        3 => (fullWidth - 1 - y, x),
                        _ => (x, y)
                    };
                    foreach (var layer in layers)
                    {
                        float weight = (float)layer.Mask.PixelWeight(u, v);
                        if (weight > 0) layer.Color.Apply(ref r, ref g, ref b, weight);
                    }
                }
                pixels[i] = Channel(b);
                pixels[i + 1] = Channel(g);
                pixels[i + 2] = Channel(r);
            }
        });
        token.ThrowIfCancellationRequested();
        var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, stride);
        result.Freeze();
        token.ThrowIfCancellationRequested();
        return result;
    }
}
