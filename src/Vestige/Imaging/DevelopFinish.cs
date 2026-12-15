using System.Text.Json.Serialization;

namespace Vestige.Imaging;

// Global tools. Lens is sampled before crop. The rest apply once after layer compositing.
internal sealed record DevelopFinish([property: JsonRequired] int Sharpen = 0, [property: JsonRequired] int Denoise = 0,
    [property: JsonRequired] int Vignette = 0, [property: JsonRequired] int Grain = 0)
{
    public DevelopLens? Lens { get; init; }
    public DevelopPointCurves? Points { get; init; }
    public DevelopPresence? Presence { get; init; }
    public DevelopGrade? Grade { get; init; }
    internal static DevelopFinish Neutral { get; } = new();

    public void Validate()
    {
        Lens?.Validate();
        Points?.Validate();
        Presence?.Validate();
        Grade?.Validate();
        if (Sharpen is < 0 or > 100 || Denoise is < 0 or > 100 || Vignette is < -100 or > 100 || Grain is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(DevelopFinish));
    }

    // A fixed hash in output pixel coordinates keeps redraws repeatable.
    private static float Noise(int index)
    {
        uint x = unchecked((uint)index + 0x9E3779B9u);
        x = unchecked((x ^ (x >> 16)) * 0x7feb352du);
        x = unchecked((x ^ (x >> 15)) * 0x846ca68bu);
        x ^= x >> 16;
        return ((x & 255) + ((x >> 8) & 255) + ((x >> 16) & 255)) / 765f - .5f;
    }

    public void Apply(byte[] pixels, int width, int height, ParallelOptions options)
    {
        if (this == Neutral) return;
        Points?.Apply(pixels, width, height, options);
        Presence?.Apply(pixels, width, height, options);
        if (Grade == null && Sharpen == 0 && Denoise == 0 && Vignette == 0 && Grain == 0) return;
        var grading = Grade?.BuildTable();
        bool detail = Sharpen != 0 || Denoise != 0;
        // Keep only luminance for the detail pass. Rows can then be modified independently.
        byte[] luma = detail ? new byte[width * height] : [];
        if (detail) Parallel.For(0, height, options, y =>
        {
            for (int i = y * width; i < (y + 1) * width; i++)
                luma[i] = (byte)((19 * pixels[3 * i] + 183 * pixels[3 * i + 1] + 54 * pixels[3 * i + 2] + 128) >> 8);
        });
        Parallel.For(0, height, options, y =>
        {
            float v = (2f * y + 1 - height) / height;
            for (int x = 0; x < width; x++)
            {
                if ((x & 1023) == 0) options.CancellationToken.ThrowIfCancellationRequested();
                int i = y * width + x;
                float shift = 0;
                if (detail)
                {
                    // Cross-shaped unsharp mask and edge-aware smoothing of small variations.
                    int c = luma[i];
                    int left = luma[x > 0 ? i - 1 : i], right = luma[x < width - 1 ? i + 1 : i];
                    int top = luma[y > 0 ? i - width : i], bottom = luma[y < height - 1 ? i + width : i];
                    float high = c - (left + right + top + bottom) * .25f;
                    float attenuation = 1 - .008f * Denoise / (1 + high * high / 576f);
                    shift = high * (attenuation * (1 + Sharpen * .0075f) - 1);
                }
                float u = (2f * x + 1 - width) / width;
                float distance = .5f * (u * u + v * v);
                float falloff = Vignette * .008f * distance * distance;
                if (Grain != 0) shift += Grain * Noise(i);
                var tint = grading == null ? default : grading[(19 * pixels[3 * i] + 183 * pixels[3 * i + 1] + 54 * pixels[3 * i + 2] + 128) >> 8];
                for (int j = 3 * i; j < 3 * i + 3; j++)
                {
                    float value = pixels[j] + shift + tint[3 * i + 2 - j];
                    value += falloff * (falloff < 0 ? value : 255 - value);
                    pixels[j] = (byte)Math.Clamp(value + .5f, 0, 255);
                }
            }
        });
    }
}
