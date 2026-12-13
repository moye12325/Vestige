using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vestige.Imaging;

// Exposure is stored in hundredths of a stop. Temperature and tint are relative shifts of a rendered image.
internal sealed record DevelopSettings(int Exposure = 0, int Contrast = 0, int Highlights = 0, int Shadows = 0,
    int Temperature = 0, int Tint = 0, int Saturation = 0)
{
    public DevelopCrop Crop { get; init; } = new();

    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Crop);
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

    public static BitmapSource Render(BitmapSource source, DevelopSettings edit, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        edit.Validate();
        if ((long)source.PixelWidth * source.PixelHeight > ImageThumbnails.MaxActualSizePixels)
            throw new ArgumentException("照片超过 7200 万像素。", nameof(source));
        source = edit.Crop.Apply(source);
        if (edit == new DevelopSettings { Crop = edit.Crop }) return source;
        int width = source.PixelWidth, height = source.PixelHeight, stride = width * 3;
        var pixels = new byte[stride * height];
        var bitmap = source.Format == PixelFormats.Bgr24 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0);
        bitmap.CopyPixels(pixels, stride, 0);
        token.ThrowIfCancellationRequested();
        float red = MathF.Pow(2, edit.Exposure / 100f + edit.Temperature * .005f + edit.Tint * .002f);
        float green = MathF.Pow(2, edit.Exposure / 100f - edit.Tint * .003f);
        float blue = MathF.Pow(2, edit.Exposure / 100f - edit.Temperature * .005f + edit.Tint * .002f);
        float saturation = 1 + edit.Saturation / 100f;
        var tone = ToneGain(edit);
        var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 8 };
        Parallel.For(0, height, options, row =>
        {
            int end = (row + 1) * stride;
            for (int i = row * stride; i < end; i += 3)
            {
                float b = Linear[pixels[i]] * blue, g = Linear[pixels[i + 1]] * green, r = Linear[pixels[i + 2]] * red;
                float luminance = .2126f * r + .7152f * g + .0722f * b;
                float gain = tone.Length == 0 || luminance >= 1 ? 1 : tone[(int)(luminance * Resolution + .5f)];
                pixels[i] = Channel((luminance + (b - luminance) * saturation) * gain);
                pixels[i + 1] = Channel((luminance + (g - luminance) * saturation) * gain);
                pixels[i + 2] = Channel((luminance + (r - luminance) * saturation) * gain);
            }
        });
        token.ThrowIfCancellationRequested();
        var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, stride);
        result.Freeze();
        return result;
    }
}
