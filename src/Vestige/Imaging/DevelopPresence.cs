using System.Numerics;
namespace Vestige.Imaging;

// Separate fine and broad luminance changes. Estimate the neutral veil from
// the weakest RGB channel, smoothing the estimate to avoid boosting pixel noise.
internal sealed record DevelopPresence(int Texture, int Clarity, int Dehaze)
{
    public void Validate()
    {
        if (Texture is < -100 or > 100 || Clarity is < -100 or > 100 || Dehaze is < -100 or > 100)
            throw new ArgumentOutOfRangeException(nameof(DevelopPresence));
    }

    public void Apply<T>(T[] pixels, int width, int height, ParallelOptions options) where T : unmanaged, IBinaryInteger<T>, IMinMaxValue<T>
    {
        int scale = int.CreateChecked(T.MaxValue) / 255;
        int size = width * height;
        int shortEdge = Math.Min(width, height);
        int fineRadius = Math.Clamp(shortEdge / 550, 1, 16);
        int wideRadius = Math.Clamp(shortEdge / 65, 3, 128);
        T[] scratch = new T[size];
        T[]? fine = null, broad = null, veil = null;
        if (Texture != 0 || Clarity != 0)
        {
            Parallel.For(0, height, options, y =>
            {
                for (int i = y * width; i < (y + 1) * width; i++) scratch[i] = Luma(pixels, i * 3);
            });
            fine = Blur(scratch, width, height, fineRadius, options);
            if (Clarity != 0) broad = Blur(scratch, width, height, wideRadius, options);
        }
        if (Dehaze > 0)
        {
            Parallel.For(0, height, options, y =>
            {
                for (int i = y * width; i < (y + 1) * width; i++)
                    scratch[i] = T.Min(pixels[i * 3], T.Min(pixels[i * 3 + 1], pixels[i * 3 + 2]));
            });
            veil = Blur(scratch, width, height, wideRadius, options);
        }
        Parallel.For(0, height, options, y =>
        {
            for (int i = y * width; i < (y + 1) * width; i++)
            {
                int j = 3 * i;
                int luma = int.CreateChecked(Luma(pixels, j));
                float delta = fine == null ? 0 : Texture * .007f * (luma - int.CreateChecked(fine[i]));
                if (broad != null)
                {
                    float level = luma / (float)scale;
                    float midtones = level * (255 - level) / 16256f;
                    float band = float.CreateChecked(fine![i]) - float.CreateChecked(broad[i]);
                    delta += Clarity * .009f * midtones * band / (1 + Math.Abs(band) / (48 * scale));
                }
                float gain = veil == null ? 1 + Dehaze * .004f : 1 / (1 - Dehaze * .000021f * float.CreateChecked(veil[i]) / scale);
                for (int c = j; c < j + 3; c++)
                    pixels[c] = T.CreateSaturating(255 * scale + (float.CreateChecked(pixels[c]) + delta - 255 * scale) * gain + .5f);
            }
        });
    }

    private static T Luma<T>(T[] pixels, int i) where T : IBinaryInteger<T> =>
        T.CreateChecked((19 * int.CreateChecked(pixels[i]) + 183 * int.CreateChecked(pixels[i + 1]) +
            54 * int.CreateChecked(pixels[i + 2]) + 128) >> 8);

    // Rolling row and column sums, renormalized at the crop boundaries.
    private static T[] Blur<T>(T[] source, int width, int height, int radius, ParallelOptions options) where T : IBinaryInteger<T>
    {
        var output = new T[source.Length];
        Parallel.For(0, height, options, y =>
        {
            int offset = y * width, sum = 0, start = 0, end = 0;
            for (int x = 0; x < width; x++)
            {
                while (end < width && end <= x + radius) sum += int.CreateChecked(source[offset + end++]);
                if (start < x - radius) sum -= int.CreateChecked(source[offset + start++]);
                int count = end - start;
                output[offset + x] = T.CreateChecked((sum + count / 2) / count);
            }
        });
        // Retain just the rows that will be needed again as the window moves.
        Parallel.For(0, (width + 127) / 128, options, block =>
        {
            int left = block * 128, length = Math.Min(128, width - left);
            Span<int> sums = stackalloc int[128];
            sums.Clear();
            var rows = new T[length * (radius + 1)];
            int start = 0, end = 0;
            for (int y = 0; y < height; y++)
            {
                if ((y & 127) == 0) options.CancellationToken.ThrowIfCancellationRequested();
                while (end < height && end <= y + radius)
                {
                    int first = end++ * width + left;
                    for (int x = 0; x < length; x++) sums[x] += int.CreateChecked(output[first + x]);
                }
                if (start < y - radius)
                {
                    int first = start++ % (radius + 1) * length;
                    for (int x = 0; x < length; x++) sums[x] -= int.CreateChecked(rows[first + x]);
                }
                int offset = y * width + left, count = end - start;
                Array.Copy(output, offset, rows, y % (radius + 1) * length, length);
                for (int x = 0; x < length; x++) output[offset + x] = T.CreateChecked((sums[x] + count / 2) / count);
            }
        });
        return output;
    }
}
