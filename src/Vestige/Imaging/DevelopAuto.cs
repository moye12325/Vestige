namespace Vestige.Imaging;

internal sealed partial record DevelopHistogram
{
    private int[] Luma { get; init; } = [];
    private int[] Chroma { get; init; } = [];
    private int[] Peak { get; init; } = [];

    // Always evaluate the original proof. Keep artistic choices (WB, curves, masks,
    // crop and effects) intact and replace the basic adjustments as a single edit.
    internal static string[] ChangedParameters(DevelopSettings before, DevelopSettings after)
    {
        var changes = new List<string>();
        if (before.Exposure != after.Exposure) changes.Add(Ui.Format($"曝光 {after.Exposure / 100d:+0.00;-0.00;0.00} EV"));
        if (before.Contrast != after.Contrast) changes.Add(Ui.Format($"对比度 {after.Contrast:+0;-0;0}"));
        if (before.Highlights != after.Highlights) changes.Add(Ui.Format($"高光 {after.Highlights:+0;-0;0}"));
        if (before.Shadows != after.Shadows) changes.Add(Ui.Format($"阴影 {after.Shadows:+0;-0;0}"));
        if (before.Whites != after.Whites) changes.Add(Ui.Format($"白色色阶 {after.Whites:+0;-0;0}"));
        if (before.Blacks != after.Blacks) changes.Add(Ui.Format($"黑色色阶 {after.Blacks:+0;-0;0}"));
        if (before.Vibrance != after.Vibrance) changes.Add(Ui.Format($"自然饱和度 {after.Vibrance:+0;-0;0}"));
        if (before.Saturation != after.Saturation) changes.Add(Ui.Format($"饱和度 {after.Saturation:+0;-0;0}"));
        return changes.Count == 0 ? [Ui.Text("没有需要调整的基础参数")] : changes.ToArray();
    }

    internal DevelopSettings AutoAdjust(DevelopSettings current) => AutoAdjust(current, smoothHighlights: false);

    // The comparison harness opts in; the editor retains its original P99.5 rule.
    internal DevelopSettings AutoAdjust(DevelopSettings current, bool smoothHighlights)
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
        int median = Percentile(Luma, .50);
        double peak = smoothHighlights ? HighlightMean(total) : Percentile(Peak, .995);
        // Headroom is measured on the brightest channel: a saturated red can clip
        // well before the luminance histogram appears to reach display white.
        static double Linear(double code) => code <= 10 ? code / 3294.6 : Math.Pow((code / 255d + .055) / 1.055, 2.4);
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

    // Average the peak-channel quantile over P99.5–P99.9. Weight partial bins
    // by rank overlap so the transition does not depend on the preview size.
    private double HighlightMean(int total)
    {
        double start = total * .995, end = total * .999, sum = 0;
        int rank = 0;
        for (int code = 0; code < Peak.Length && rank < end; code++)
        {
            int next = rank + Peak[code];
            double overlap = Math.Min(end, next) - Math.Max(start, rank);
            if (overlap > 0) sum += code * overlap;
            rank = next;
        }
        return sum / (end - start);
    }
}
