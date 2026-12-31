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
    public DevelopFinish Finish { get; init; } = DevelopFinish.Neutral;
    public int Vibrance { get; init; }
    public DevelopCurve Curve { get; init; } = new();
    public DevelopMixer Mixer { get; init; } = new();
    public bool Monochrome { get; init; }

    internal bool HasColorTools => Vibrance != 0 || Monochrome || Curve != DevelopCurve.Neutral || Mixer != DevelopMixer.Neutral;
    public bool HasColorEdits => Exposure != 0 || Contrast != 0 || Highlights != 0 || Shadows != 0 ||
        Temperature != 0 || Tint != 0 || Saturation != 0 || Blacks != 0 || Whites != 0 || HasColorTools;

    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Crop);
        ArgumentNullException.ThrowIfNull(Layers);
        ArgumentNullException.ThrowIfNull(Curve);
        ArgumentNullException.ThrowIfNull(Mixer);
        ArgumentNullException.ThrowIfNull(Finish);
        Finish.Validate();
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
        Check(Vibrance, 100, nameof(Vibrance));
        Check(Curve.Shadows, 100, nameof(Curve.Shadows));
        Check(Curve.Darks, 100, nameof(Curve.Darks));
        Check(Curve.Lights, 100, nameof(Curve.Lights));
        Check(Curve.Highlights, 100, nameof(Curve.Highlights));
        for (int i = 0; i < DevelopMixer.Count; i++)
        {
            var band = Mixer.Get(i);
            ArgumentNullException.ThrowIfNull(band);
            Check(band.Hue, 100, nameof(band.Hue));
            Check(band.Saturation, 100, nameof(band.Saturation));
            Check(band.Luminance, 100, nameof(band.Luminance));
        }
    }
}

internal static partial class DevelopRenderer
{
    private const int Resolution = 32768;
    private static readonly float[] Linear = Enumerable.Range(0, 256).Select(i => (float)Decode(i / 255d)).ToArray();
    private static readonly Lazy<float[]> Linear16 = new(() => Enumerable.Range(0, 65536)
        .Select(i => (float)Decode(i / 65535d)).ToArray());
    // Every tone table starts at the same linear samples. Keep their unrounded encoding
    // for interactive edits; the 8-bit display table cannot preserve the gain precision.
    private static readonly double[] Encoded = Enumerable.Range(0, Resolution + 1)
        .Select(i => Encode(i / (double)Resolution)).ToArray();
    private static readonly byte[] Srgb = Encoded.Select(x => (byte)Math.Round(255 * x)).ToArray();

    private static double Decode(double x) => x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
    internal static double Encode(double x) => x <= .0031308 ? x * 12.92 : 1.055 * Math.Pow(x, 1 / 2.4) - .055;
    internal static byte Channel(float value) => Srgb[(int)(Math.Clamp(value, 0, 1) * Resolution + .5f)];

    // Compose the tone controls in display space. A single gain for all channels preserves
    // chromaticity through the tone controls, up to the final clamp at the sRGB gamut boundary.
    internal static float[] ToneGain(DevelopSettings edit)
    {
        var table = new float[Resolution + 1];
        for (int i = 1; i <= Resolution; i++)
        {
            double linear = i / (double)Resolution;
            double x = Encoded[i];
            if (x < .72) x += edit.Shadows * .009 * x * (1 - x / .72);
            if (x > .28) x += edit.Highlights * .009 * (x - .28) * (1 - x) / .72;
            x += edit.Contrast * .009 * x * (1 - x) * (2 * x - 1);
            if (edit.Blacks != 0) x += edit.Blacks * .001 * Math.Pow(1 - x, 5);
            if (edit.Whites != 0) x += edit.Whites * .001 * Math.Pow(x, 5);
            x = edit.Curve.Map(x);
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
        private readonly float saturation = edit.Monochrome ? 0 : 1 + edit.Saturation / 100f;
        private readonly float vibrance = edit.Vibrance / 100f;
        private readonly DevelopMixer? mixer = edit.Mixer == DevelopMixer.Neutral ? null : edit.Mixer;

        public void Apply(ref float r, ref float g, ref float b, float weight)
        {
            float nr = r * red, ng = g * green, nb = b * blue;
            float chroma = saturation;
            if (vibrance != 0)
            {
                // Protect saturated colors from further boosts. Negative vibrance can
                // still soften them, but acts most strongly on muted colors.
                float peak = Math.Max(nr, Math.Max(ng, nb));
                if (peak > 0)
                {
                    float muted = Math.Min(nr, Math.Min(ng, nb)) / peak;
                    chroma *= 1 + vibrance * (vibrance > 0 ? muted : .35f + .65f * muted);
                }
            }
            if (mixer != null) ColorMixer.Apply(mixer, ref nr, ref ng, ref nb, ref chroma);
            float y = .2126f * nr + .7152f * ng + .0722f * nb;
            float gain = 1;
            if (tone.Length > 0 && y < 1)
            {
                float position = Math.Max(0, y) * Resolution;
                int bin = (int)position;
                gain = float.Lerp(tone[bin], tone[bin + 1], position - bin);
            }
            // Retain values above display white until final encoding. A later exposure can recover them.
            float Blend(float input, float shifted)
            {
                float adjusted = Math.Max(0, (y + (shifted - y) * chroma) * gain);
                return weight == 1 ? adjusted : input + (adjusted - input) * weight;
            }
            r = Blend(r, nr);
            g = Blend(g, ng);
            b = Blend(b, nb);
        }
    }

    // Offline proof only: use the same global adjustment without losing the values above display white.
    // Crop, masked layers and finishing are not representable by a per-pixel color transform.
    internal static Func<byte, byte, byte, (float R, float G, float B)> PrepareGlobalProof(DevelopSettings edit)
    {
        edit.Validate();
        if (edit.Layers.Count != 0 || edit.Finish != DevelopFinish.Neutral || edit.Crop != new DevelopCrop())
            throw new ArgumentException("Expected global color adjustments only.", nameof(edit));
        var key = (edit.Contrast, edit.Highlights, edit.Shadows, edit.Blacks, edit.Whites, edit.Curve);
        var adjustment = new Adjustment(edit, key == (0, 0, 0, 0, 0, DevelopCurve.Neutral) ? [] : ToneGain(edit));
        return (red, green, blue) =>
        {
            float r = Linear[red], g = Linear[green], b = Linear[blue];
            adjustment.Apply(ref r, ref g, ref b, 1);
            return (r, g, b);
        };
    }

    public static BitmapSource Render(BitmapSource source, DevelopSettings edit, CancellationToken token = default,
        bool preserveDepth = false)
    {
        token.ThrowIfCancellationRequested();
        edit.Validate();
        if ((long)source.PixelWidth * source.PixelHeight > ImageThumbnails.MaxActualSizePixels)
            throw new ArgumentException(Ui.Text("照片超过 7200 万像素。"), nameof(source));
        int fullWidth = source.PixelWidth, fullHeight = source.PixelHeight;
        var bounds = edit.Crop.PixelBounds(fullWidth, fullHeight);
        bool highDepth = source.Format == PixelFormats.Rgb48;
        if (!highDepth && edit.Finish.Lens == null) source = edit.Crop.Apply(source);
        token.ThrowIfCancellationRequested();
        // Share tables only between adjustments with identical tone controls.
        Dictionary<(int, int, int, int, int, DevelopCurve), float[]>? curves = null;
        Adjustment PrepareColor(DevelopSettings color)
        {
            var key = (color.Contrast, color.Highlights, color.Shadows, color.Blacks, color.Whites, color.Curve);
            if (key == (0, 0, 0, 0, 0, DevelopCurve.Neutral)) return new(color, []);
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
        if (!highDepth && neutral && edit.Finish == DevelopFinish.Neutral) return source;
        int width = bounds.Width, height = bounds.Height, stride = width * 3;
        // Preserve the decoded RAW samples through compositing and finishing. The UI
        // and JPEG encoder still take the compact BGR preview path.
        ushort[]? wide = highDepth && preserveDepth ? new ushort[stride * height] : null;
        byte[] pixels = wide == null ? new byte[stride * height] : [];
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
            if (wide != null)
            {
                static ushort Encode16(float value) => (ushort)Math.Round(65535 * Encode(Math.Clamp(value, 0, 1)));
                wide[i] = Encode16(b);
                wide[i + 1] = Encode16(g);
                wide[i + 2] = Encode16(r);
                return;
            }
            pixels[i] = Channel(b);
            pixels[i + 1] = Channel(g);
            pixels[i + 2] = Channel(r);
        }

        if (edit.Finish.Lens is { } lens)
        {
            var sampler = new LensSampler(source, lens, token);
            Parallel.For(0, height, options, row =>
            {
                for (int column = 0; column < width; column++)
                {
                    if ((column & 63) == 0) token.ThrowIfCancellationRequested();
                    var (u, v) = Original(column, row);
                    var (r, g, b) = sampler.Sample(u, v);
                    Adjust(row * stride + column * 3, u, v, r, g, b);
                }
            });
        }
        else if (highDepth)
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
                        if (neutral && wide != null)
                        {
                            wide[i] = samples[k + 2];
                            wide[i + 1] = samples[k + 1];
                            wide[i + 2] = samples[k];
                        }
                        else if (neutral)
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
            if (!neutral) Parallel.For(0, height, options, row =>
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
        BitmapSource result;
        if (wide != null)
        {
            edit.Finish.Apply(wide, width, height, options);
            // Finish uses BGR ordering at both depths. WIC exposes 16-bit samples as RGB.
            Parallel.For(0, height, options, row =>
            {
                for (int i = row * stride; i < (row + 1) * stride; i += 3)
                    (wide[i], wide[i + 2]) = (wide[i + 2], wide[i]);
            });
            result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Rgb48, null, wide, stride * 2);
        }
        else
        {
            edit.Finish.Apply(pixels, width, height, options);
            result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, stride);
        }
        result.Freeze();
        token.ThrowIfCancellationRequested();
        return result;
    }
}
