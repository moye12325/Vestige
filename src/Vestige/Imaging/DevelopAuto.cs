namespace Vestige.Imaging;

internal sealed partial record DevelopHistogram
{
    private int[] Luma { get; init; } = [];
    private int[] Chroma { get; init; } = [];
    private int[] Peak { get; init; } = [];

    // Always evaluate the original proof. Keep artistic choices (WB, curves, masks,
    // crop and effects) intact and replace the basic adjustments as a single edit.
    internal DevelopSettings AutoAdjust(DevelopSettings current)
    {
        int total = Luma.Sum();
        if (total == 0 || BlackCount + WhiteCount == total) return current;
        int Percentile(int[] bins, double fraction)
        {
            int remaining = (int)Math.Ceiling(total * fraction);
            for (int i = 0; i < bins.Length; i++)
                if ((remaining -= bins[i]) <= 0) return i;
            return 255;
        }
        static int Limit(double value, int low, int high) => (int)Math.Clamp(Math.Round(value), low, high);
        int low = Percentile(Luma, .01), high = Percentile(Luma, .99);
        int median = Percentile(Luma, .50), peak = Percentile(Peak, .995);
        // Headroom is measured on the brightest channel: a saturated red can clip
        // well before the luminance histogram appears to reach display white.
        static double Linear(int code) => code <= 10 ? code / 3294.6 : Math.Pow((code / 255d + .055) / 1.055, 2.4);
        double desired = .64 * Math.Log2(Linear(116) / Linear(Math.Max(median, 4)));
        double headroom = Math.Log2(1 / Linear(Math.Max(peak, 1)));
        int exposure = Limit(Math.Min(desired, headroom) * 100, -115, 130);
        int range = high - low;
        int muted = Percentile(Chroma, .75);
        bool color = !current.Monochrome && muted > 3;
        return current with
        {
            Exposure = exposure,
            Highlights = Limit((205 - high) * .68, -45, 0),
            Shadows = Limit((58 - low) * .54 + Math.Max(0, desired - exposure / 100d) * 12, 0, 48),
            Contrast = Limit((184 - range) * .18, -12, 24),
            Blacks = Limit((6 - low) * .55, -16, 4),
            Whites = Limit((235 - peak) * .24, -10, exposure > 30 ? 4 : 12),
            Vibrance = color ? Limit((76 - muted) * .23, -8, 16) : 0,
            Saturation = color ? Limit((55 - muted) * .045, -5, 3) : 0
        };
    }
}
