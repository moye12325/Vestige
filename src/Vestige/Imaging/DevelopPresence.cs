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

    public void Apply(byte[] pixels, int width, int height, ParallelOptions options)
    {
        int size = width * height;
        int shortEdge = Math.Min(width, height);
        int fineRadius = Math.Clamp(shortEdge / 550, 1, 16);
        int wideRadius = Math.Clamp(shortEdge / 65, 3, 128);
        byte[] scratch = new byte[size];
        byte[]? fine = null, broad = null, veil = null;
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
                    scratch[i] = Math.Min(pixels[i * 3], Math.Min(pixels[i * 3 + 1], pixels[i * 3 + 2]));
            });
            veil = Blur(scratch, width, height, wideRadius, options);
        }
        Parallel.For(0, height, options, y =>
        {
            for (int i = y * width; i < (y + 1) * width; i++)
            {
                int j = 3 * i;
                int luma = Luma(pixels, j);
                float delta = fine == null ? 0 : Texture * .007f * (luma - fine[i]);
                if (broad != null)
                {
                    float midtones = luma * (255 - luma) / 16256f;
                    float band = fine![i] - broad[i];
                    delta += Clarity * .009f * midtones * band / (1 + Math.Abs(band) / 48);
                }
                float gain = veil == null ? 1 + Dehaze * .004f : 1 / (1 - Dehaze * .000021f * veil[i]);
                for (int c = j; c < j + 3; c++)
                    pixels[c] = (byte)Math.Clamp(255 + (pixels[c] + delta - 255) * gain + .5f, 0, 255);
            }
        });
    }

    private static byte Luma(byte[] pixels, int i) =>
        (byte)((19 * pixels[i] + 183 * pixels[i + 1] + 54 * pixels[i + 2] + 128) >> 8);

    // Rolling row and column sums, renormalized at the crop boundaries.
    private static byte[] Blur(byte[] source, int width, int height, int radius, ParallelOptions options)
    {
        var output = new byte[source.Length];
        Parallel.For(0, height, options, y =>
        {
            int offset = y * width, sum = 0, start = 0, end = 0;
            for (int x = 0; x < width; x++)
            {
                while (end < width && end <= x + radius) sum += source[offset + end++];
                if (start < x - radius) sum -= source[offset + start++];
                int count = end - start;
                output[offset + x] = (byte)((sum + count / 2) / count);
            }
        });
        // Retain just the rows that will be needed again as the window moves.
        Parallel.For(0, (width + 127) / 128, options, block =>
        {
            int left = block * 128, length = Math.Min(128, width - left);
            Span<int> sums = stackalloc int[128];
            sums.Clear();
            var rows = new byte[length * (radius + 1)];
            int start = 0, end = 0;
            for (int y = 0; y < height; y++)
            {
                if ((y & 127) == 0) options.CancellationToken.ThrowIfCancellationRequested();
                while (end < height && end <= y + radius)
                {
                    int first = end++ * width + left;
                    for (int x = 0; x < length; x++) sums[x] += output[first + x];
                }
                if (start < y - radius)
                {
                    int first = start++ % (radius + 1) * length;
                    for (int x = 0; x < length; x++) sums[x] -= rows[first + x];
                }
                int offset = y * width + left, count = end - start;
                Array.Copy(output, offset, rows, y % (radius + 1) * length, length);
                for (int x = 0; x < length; x++) output[offset + x] = (byte)((sums[x] + count / 2) / count);
            }
        });
        return output;
    }
}
