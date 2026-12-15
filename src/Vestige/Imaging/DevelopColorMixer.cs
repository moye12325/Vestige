namespace Vestige.Imaging;

internal static partial class DevelopRenderer
{
    private static class ColorMixer
    {
        // Select bands in display RGB so e.g. sRGB (255, 128, 0) lands at orange.
        // Interpolate transfer tables to retain low bits through subsequent layers.
        private static readonly float[] Display = Enumerable.Range(0, Resolution + 1)
            .Select(i => (float)Encode(i / (double)Resolution)).ToArray();

        private static float Lookup(float[] table, float x)
        {
            float position = Math.Clamp(x, 0, 1) * (table.Length - 1);
            int i = Math.Min((int)position, table.Length - 2);
            return float.Lerp(table[i], table[i + 1], position - i);
        }

        public static void Apply(DevelopMixer mixer, ref float r, ref float g, ref float b, ref float saturation)
        {
            // Normalize highlights for hue selection without clipping recoverable values.
            float scale = Math.Max(1, Math.Max(r, Math.Max(g, b)));
            float red = Lookup(Display, r / scale), green = Lookup(Display, g / scale), blue = Lookup(Display, b / scale);
            float high = Math.Max(red, Math.Max(green, blue)), low = Math.Min(red, Math.Min(green, blue));
            float range = high - low;
            if (range == 0) return;

            // One hue unit is 60 degrees. The band centers are 0, 30, 60, 120, 180,
            // 240, 270 and 300 degrees. Crossfade into red again at the seam.
            float hue = high == red ? (green - blue) / range :
                high == green ? 2 + (blue - red) / range : 4 + (red - green) / range;
            if (hue < 0) hue += 6;
            float band = hue switch
            {
                < 1 => 2 * hue,
                < 4 => hue + 1,
                < 5 => 2 * hue - 3,
                _ => hue + 2
            };
            int i = Math.Min((int)band, DevelopMixer.Count - 1);
            var left = mixer.Get(i);
            var right = mixer.Get((i + 1) % DevelopMixer.Count);
            float t = band - i;
            t = t * t * (3 - 2 * t);
            float Blend(int first, int next) => (first + (next - first) * t) / 100f;
            saturation *= 1 + Blend(left.Saturation, right.Saturation);
            float shift = Blend(left.Hue, right.Hue);
            float light = Blend(left.Luminance, right.Luminance);
            if (shift == 0 && light == 0) return;

            // Move toward white or black, fading out the effect as chroma vanishes.
            // Keep the selected hue tied to the input throughout this adjustment.
            float amount = .5f * Math.Abs(light) * range;
            float target = light > 0 ? 1 : 0;
            high = float.Lerp(high, target, amount);
            low = float.Lerp(low, target, amount);
            hue += .5f * shift;
            if (hue < 0) hue += 6;
            if (hue >= 6) hue -= 6;
            float ChannelAt(float center)
            {
                float distance = Math.Abs(hue - center);
                float factor = Math.Clamp(2 - Math.Min(distance, 6 - distance), 0, 1);
                return scale * Lookup(Linear16.Value, float.Lerp(low, high, factor));
            }
            r = ChannelAt(0);
            g = ChannelAt(2);
            b = ChannelAt(4);
        }
    }
}
