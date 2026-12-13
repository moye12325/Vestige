using System.Text;
using System.Windows.Media;

namespace Vestige.Imaging;

internal static partial class SignatureArt
{
    // A mark for a print can be abstract. The beginning follows case and script,
    // the middle compresses the name into beats and the last movement lifts off.
    private static void Gesture(DrawingContext dc, string name, byte[] seed, Brush ink, double pressure, int variant)
    {
        var letters = name.EnumerateRunes().Where(Rune.IsLetterOrDigit).ToArray();
        bool brush = letters.Any(IsCjk);
        if (variant is >= 7 and <= 13)
        {
            new Inscription(dc, ink, pressure * (brush ? 1.42 : 1.08), letters, seed).Draw(variant);
            return;
        }
        if (variant >= 3)
        {
            var pen = new GesturePen(dc, ink, pressure * (brush ? 1.48 : 1.13));
            pen.Draw(letters, seed, variant - 3);
            return;
        }

        bool angular = letters.All(Rune.IsUpper);
        bool loop = Rune.IsLower(letters[0]);
        int style = variant % 3;
        double pitch = seed[0] / 255d;
        double height = 85 + 22 * pitch;
        double slant = seed[1] * .04;
        double weight = pressure * (brush ? 1.32 : loop ? .95 : 1.08);
        dc.PushTransform(new RotateTransform(-2 - seed[2] * .02));
        dc.PushTransform(new SkewTransform(-5 - slant, 0));
        void Pen(Nib start, params Nib[] controls) => Stroke(dc, ink, weight, start, controls);
        if (brush && style == 1)
        {
            Pen(new(-12, -68, 0), new(34, -42, 14), new(91, -117, 7), new(167, -88, 0));
            Pen(new(25, -height - 25, 0), new(52, -height - 16, 18), new(36, -70, 8), new(54, -50, 0));
            Pen(new(127, -height - 51, 0), new(154, -height - 40, 13), new(48, -29, 7), new(16, -10, 2),
                new(-20, 12, 3), new(123, -68, 12), new(75, -11, 10),
                new(58, 10, 8), new(14, 53, 10), new(-13, 57, 0));
            Pen(new(11, 21, 0), new(59, 1, 7), new(128, -41, 8), new(154, -24, 0));
        }
        else if (style == 1)
        {
            // Upright counterstroke crossing a loose oval, with one open side.
            double peak = height + 20;
            double foot = 53 + seed[3] * .1;
            Pen(new(-17, 23, 0), new(40, 7, 3), new(168, -peak - 36, 4), new(117, -peak, 6),
                new(67, -peak + 34, 11), new(11, 67, 14), new(75, foot, 2),
                new(138, foot + 5, 2), new(229, -84, 3), new(196, -94, 0));
            Pen(new(15, -42, 0), new(92, -35, 7), new(161, -64, 3), new(216, -peak + 13, 0));
            if (angular)
                Pen(new(157, -peak - 10, 0), new(185, -peak, 13), new(102, 26, 9), new(140, 56, 0));
            else
                Pen(new(1, -7, 0), new(48, -100, 4), new(207, -113, 4), new(144, -29, 8),
                    new(104, 24, 6), new(177, 28, 4), new(216, 0, 0));
        }
        else if (brush)
        {
            Pen(new(-14, -59, 0), new(20, -42, 17), new(68, -97, 9), new(127, -81, 0));
            Pen(new(21, -height, 0), new(41, -height + 7, 19), new(32, -57, 9), new(42, -45, 0));
            Pen(new(86, -height - 13, 0), new(110, -height, 17), new(54, -29, 5), new(22, -20, 1),
                new(2, -15, 3), new(117, -59, 11), new(72, -25, 10),
                new(43, -4, 10), new(18, 13, 8), new(-13, 27, 0));
            Pen(new(-10, 3, 0), new(31, -7, 14), new(80, -25, 5), new(128, -26, 0));
        }
        else if (loop)
        {
            Pen(new(-42, 16, 0), new(29, 11, 3), new(127, -height - 38, 3), new(80, -height, 4),
                new(48, -height + 27, 6), new(-9, 62, 11), new(52, 0, 3),
                new(132, -78, 3), new(95, -27, 5), new(44, -13, 0));
        }
        else
        {
            Pen(new(-24, -4, 0), new(16, -28, 3), new(118, -height - 44, 5), new(78, -height + 6, 7),
                new(55, -height * .59, 12), new(12, -7, 8), new(11, 38, 0));
            Pen(new(157, -height + (angular ? -12 : 8), 0), new(108, -height + 19, 6), new(41, -26, 3), new(-14, -9, 0));
        }

        double x = style == 1 ? 111 : 93, y = 0;
        Pen(new(27, -15, 0), new(57, -37, 10), new(47, 36, 9), new(x, y, 2.4));
        if (brush)
        {
            // A second, lighter movement with a broken cross stroke and a hooked finish.
            double arm = style == 1 ? 171 : 212 + seed[6] * .11;
            double rise = 32 + seed[7] * .13;
            double tip = style == 1 ? 259 : style == 0 ? 388 : 303;
            Pen(new(x, y, 2.4), new(x + 19, -14, 3), new(x + 65, -rise - 23, 9), new(x + 37, -rise + 4, 7),
                new(x + 11, -16, 9), new(x + 13, -6, 4), new(arm - 4, -35, 4),
                new(arm + 14, -42, 7), new(tip - 35, -61, 6), new(tip, -42, 0));
            Pen(new(arm + 23, -height, 0), new(arm + 41, -height + 18, 16), new(arm - 41, 3, 8), new(arm - 26, 34, 5),
                new(arm - 18, 48, 4), new(arm + 21, 4, 2), new(arm + 37, -2, 0));
            if (style == 2)
                Pen(new(12, 32, 0), new(39, 72, 8), new(109, -2, 4), new(337, 14, 0));
            else
                Pen(new(arm - 4, -42, 0), new(arm + 7, -46, 2), new(tip - 51, -58, 2), new(tip - 34, -54, 0));
            dc.Pop();
            dc.Pop();
            return;
        }
        int beats = Math.Clamp(letters.Length - 1, 2, style == 1 ? 3 : 5);
        for (int i = 0; i < beats; ++i)
        {
            double width = (style == 1 ? 25 : 40) + seed[4 + i] * .06;
            double h = (angular ? 55 : 19) + seed[10 + i] * .115;
            double end = seed[16 + i] * .07 - 13;
            double lift = x + width * (.83 + seed[22 + i] * .002);
            if (angular && i == beats - 1)
                Pen(new(x, y, 2.4), new(x + 38, -h, 4), new(x + width + 61, -h - 25, 2), new(x + width * .5, -h * .62, 4),
                    new(x - 11, -h * .4, 7), new(x + 84, -h * .76, 5), new(x + 36, -h * .39, 4),
                    new(x - 29, 13, 8), new(x + 28, -1, 6), new(x + width, end, 2.4));
            else if ((i + variant / 3) % 2 == 0 && !angular)
                Pen(new(x, y, 2.4), new(x + width, -h * .74, 3), new(lift, -h - 10, 5), new(x + 15, -h * .5, 6),
                    new(x - 28, 17, 9), new(x + 7, 13, 4), new(x + width, end, 2.4));
            else
                Pen(new(x, y, 2.4), new(x + width * .35, -h * .48, 3), new(lift, -h * 1.46, 4), new(lift - 13, -h, 5),
                    new(x + width * .25, -h * .12, 10), new(x + width * .24, 24, 5), new(x + width, end, 2.4));
            x += width;
            y = end;
        }
        double finish = seed[27] * .16;
        if (style == 0)
        {
            if (angular)
                Pen(new(x, y, 2.4), new(x + 58, -25, 6), new(x + 129, -finish, 3), new(x + 208, -finish + 24, 0));
            else Pen(new(x, y, 2.4), new(x + 26, -24, 4), new(x + 68, -52, 3), new(x + 22, -16, 5),
                new(x - 26, 21, 7), new(x + 110, -finish, 3), new(x + 208, 6 - finish, 0));
            if (angular)
                Pen(new(x * .42, 19, 0), new(x * .62, -3, 6), new(x, -42, 4), new(x + 68, -52, 0));
        }
        else if (style == 1)
            Pen(new(x, y, 2.4), new(x + 57, -45, 3), new(x + 27, -8, 6), new(x + 4, 3, 7),
                new(x - 25, 16, 6), new(x + 23, 30, 2), new(x + 55, 21, 0));
        else
        {
            Pen(new(x, y, 2.4), new(x + 146, -92, 3), new(x + 103, 27, 7), new(41, 52, 3),
                new(-23, 59, 2), new(121, -16, 4), new(x + 138, 41 - finish, 0));
            if (loop)
                Pen(new(x - 8, -height, 0), new(x + 32, -height + 15, 13), new(x - 50, 67, 8), new(x + 14, 49, 0));
        }
        dc.Pop();
        dc.Pop();
    }
}
