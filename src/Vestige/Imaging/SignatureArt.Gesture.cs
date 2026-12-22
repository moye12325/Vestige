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

        if (brush)
        {
            BrushGesture(dc, letters, seed, ink, pressure, variant);
            return;
        }

        bool angular = letters.All(Rune.IsUpper);
        bool loop = Rune.IsLower(letters[0]);
        int style = variant;
        double pitch = seed[0] / 255d;
        double height = 85 + 22 * pitch;
        double slant = seed[1] * .04;
        double weight = pressure * (loop ? .99 : 1.08);
        dc.PushTransform(new RotateTransform(-2 - seed[2] * .02));
        dc.PushTransform(new SkewTransform(-5 - slant, 0));
        void Pen(Nib start, params Nib[] controls) => Stroke(dc, ink, weight, start, controls);
        // Leave a counter between the lead stroke and the faster, lighter phrase.
        bool compact = style == 1;
        double x = compact ? 112 : 94, y = 0;
        double h0 = height + (compact ? 26 : 0);
        double foot = compact ? 66 : 32;
        int initial = letters[0].Value;
        if (initial is 'o' or 'a' or 'g' or 'q')
        {
            Pen(new(69, -28, 0), new(132, -h0, 6), new(7, -h0 * .61, 9), new(4, -3, 8),
                new(1, 32, 6), new(58, -13, 4), new(71, -56, 4),
                new(78, -80, 3), new(22, 26, 10), new(x, 0, 2.4));
            if (initial == 'g')
                Pen(new(98, -71, 0), new(98, -42, 13), new(3, 126, 10), new(-13, 69, 4),
                    new(-29, 12, 4), new(63, 8, 3), new(x, 0, 2.4));
            else if (initial == 'q')
                Pen(new(94, -72, 0), new(88, -34, 12), new(51, 96, 9), new(75, 76, 4),
                    new(99, 56, 3), new(110, 41, 3), new(138, 33, 0));
        }
        else if (initial is 'y' or 'j')
        {
            if (initial == 'y')
                Pen(new(-55, -9, 0), new(16, -22, 4), new(44, -h0 * .95, 7), new(23, -h0 * .51, 7),
                    new(2, -h0 * .07, 11), new(-5, 36, 6), new(85, -58, 4));
            else
            {
                Pen(new(-41, 1, 0), new(9, -7, 3), new(72, -48, 5), new(85, -58, 4));
                Pen(new(106, -h0 - 8, 0), new(107, -h0 + 4, 14), new(96, -h0 + 10, 10), new(87, -h0 + 14, 0));
            }
            Pen(new(85, -58, 4), new(67, 1, 11), new(-9, 129, 10), new(-37, 81, 4),
                new(-65, 33, 3), new(52, 17, 4), new(x, 0, 2.4));
        }
        else if (initial == 'p')
        {
            Pen(new(-46, -6, 0), new(5, -16, 4), new(73, -h0, 5), new(56, -55, 6),
                new(39, -24, 12), new(-18, 58, 11), new(-26, 95, 0));
            Pen(new(30, -9, 2), new(102, -121, 5), new(146, -40, 11), new(69, -6, 6),
                new(25, 14, 5), new(38, 18, 4), new(x, 0, 2.4));
        }
        else if (initial is 'm' or 'n' or 'v' or 'w' or 'u')
            Pen(new(-74, 4, 0), new(4, 11, 5), new(54, -h0 * .98, 3), new(38, -h0 * .59, 6),
                new(22, -h0 * .2, 11), new(-7, 22, 7), new(22, -4, 4),
                new(68, -45, 4), new(103, -83, 4), new(76, -42, 6),
                new(49, -1, 11), new(54, 29, 7), new(x, 0, 2.4));
        else if (loop)
        {
            bool tall = initial is 'b' or 'd' or 'f' or 'h' or 'k' or 'l' or 't';
            double rise = tall ? h0 : h0 * .63;
            Pen(new(-66, 5, 0), new(0, 34, 4), new(137, -rise - 33, 3), new(78, -rise, 6),
                new(32, -rise + 26, 9), new(-28, 65, 10), new(51, -4, 3),
                new(108, -54, 3), new(112, -12, 8), new(37, -4, 2),
                new(80, -16, 9), new(64, 23, 7), new(x, 0, 2.4));
        }
        else if (initial is 'O' or 'G' or 'Q' or 'C' or 'S' or 'U')
        {
            Pen(new(74, -h0 * .48, 0), new(187, -h0 - 67, 5), new(31, -h0 - 23, 6), new(-5, -32, 11),
                new(-49, 65, 11), new(82, 21, 5), new(94, -58, 3),
                new(104, -121, 2), new(8, 31, 7), new(x, 0, 2.4));
            if (initial is 'G' or 'Q')
                Pen(new(21, -19, 0), new(58, -42, 10), new(93, foot + 13, 7), new(185, foot - 11, 0));
        }
        else if (initial is 'M' or 'N' or 'W' or 'V' or 'A')
        {
            Pen(new(-66, 25, 0), new(-17, 2, 4), new(59, -h0 - 44, 3), new(43, -h0, 6),
                new(27, -h0 + 44, 10), new(-19, 17, 14), new(-4, 4, 5),
                new(11, -9, 3), new(124, -h0 - 7, 4), new(93, -h0 + 23, 6),
                new(62, -h0 + 53, 10), new(35, 38, 9), new(x, 0, 2.4));
            if (initial is 'A' or 'W')
                Pen(new(-82, -19, 0), new(-4, -20, 6), new(115, -h0 * .6, 4), new(175, -h0 * .5, 0));
        }
        else if (initial is 'B' or 'D' or 'P' or 'R')
        {
            Pen(new(58, -h0 - 3, 0), new(53, -h0 + 12, 12), new(-4, -6, 11), new(-5, foot, 0));
            if (initial is 'B' or 'D')
                Pen(new(-35, -h0 * .56, 0), new(4, -h0 - 57, 6), new(211, -h0 - 26, 8), new(34, -53, 4),
                    new(186, -82, 6), new(20, 74, 11), new(15, 14, 4),
                    new(10, -16, 2), new(59, 24, 5), new(x, 0, 2.4));
            else
                Pen(new(-76, -h0 * .5, 0), new(15, -h0 - 59, 5), new(200, -h0 - 27, 10), new(28, -35, 3),
                    new(66, -52, 8), new(51, 29, 10), new(x, 0, 2.4));
        }
        else if (initial is 'T' or 'F' or 'E' or 'J' or 'I' or 'L')
        {
            Pen(new(98, -h0 - 14, 0), new(75, -h0 - 23, 13), new(-47, foot + 51, 10), new(x, 0, 2.4));
            Pen(new(-83, -h0 + 19, 0), new(-34, -h0 + 64, 8), new(108, -h0 - 37, 4), new(216, -h0 + 5, 0));
            if (initial is 'F' or 'E')
                Pen(new(-18, -22, 0), new(37, -29, 9), new(129, -63, 4), new(169, -48, 0));
        }
        else
        {
            Pen(new(-37, -6, 0), new(17, -28, 3), new(120, -h0 - 47, 5), new(80, -h0, 7),
                new(40, -h0 + 47, 12), new(12, -7, 9), new(11, foot, 0));
            Pen(new(176, -h0 + (angular ? -14 : 8), 0), new(136, -h0 + 18, 6), new(55, -24, 4), new(13, -19, 2),
                new(67, -43, 9), new(52, 26, 9), new(x, 0, 2.4));
        }
        // Reserve the lower register for one main loop, including the returning flourish.
        bool lowInitial = initial is 'g' or 'q' or 'j' or 'y' or 'p';
        bool hasLoop = lowInitial || style == 2;
        if (compact && !lowInitial)
            Pen(new(1, -14, 0), new(-30, 134, 9), new(207, 7, 4), new(189, -118, 0));
        int beats = Math.Min(letters.Length - 1, compact ? 3 : 5);
        for (int i = 0; i < beats; ++i)
        {
            int letter = letters[(i + 1) * (letters.Length - 1) / beats].Value;
            bool tall = letter is 'b' or 'd' or 'f' or 'h' or 'k' or 'l' or 't';
            bool descender = letter is 'g' or 'j' or 'p' or 'q' or 'y';
            double width = (compact ? 26 : 40) + seed[4 + i] * .06 + (letter is 'm' or 'w' ? 14 : 0);
            double h = (angular ? 55 : tall ? 68 : 19) + seed[10 + i] * .115;
            double end = seed[16 + i] * .07 - 13;
            double lift = x + width * (.83 + seed[22 + i] * .002);
            if (angular && i == beats - 1)
                Pen(new(x, y, 2.4), new(x + 38, -h, 4), new(x + width + 61, -h - 25, 2), new(x + width * .5, -h * .62, 4),
                    new(x - 11, -h * .4, 7), new(x + 84, -h * .76, 5), new(x + 36, -h * .39, 4),
                    new(x - 29, 13, 8), new(x + 28, -1, 6), new(x + width, end, 2.4));
            else if (descender && !hasLoop)
            {
                Pen(new(x, y, 2.4), new(x + 37, -28, 5), new(lift + 9, -64, 4), new(lift - 4, -28, 6),
                    new(lift - 17, 8, 12), new(x - 46, 115, 7), new(x - 69, 67, 4),
                    new(x - 92, 19, 3), new(x + 8, 17, 5), new(x + width, end, 2.4));
                hasLoop = true;
            }
            else if (descender)
            {
                double dip = (letter is 'p' or 'j' ? 34 : 16) + seed[10 + i] * .06;
                double knee = x + width * (letter is 'y' or 'g' ? .32 : .58);
                Pen(new(x, y, 2.4), new(x + 13, -h * .42, 3), new(lift + 7, -h * 1.5, 4), new(lift - 4, -h * .65, 5),
                    new(knee, dip * .48, 10), new(knee - 10, dip, 6), new(x + width, end, 2.4));
            }
            else if (!angular && !tall && (i % 2 == 0 || letter is 'a' or 'e' or 'o'))
                Pen(new(x, y, 2.4), new(x + width, -h * .74, 3), new(lift, -h - 10, 5), new(x + 15, -h * .5, 6),
                    new(x - 28, 17, 9), new(x + 7, 13, 4), new(x + width, end, 2.4));
            else
                Pen(new(x, y, 2.4), new(x + width * .35, -h * .48, 3), new(lift, -h * 1.46, 4), new(lift - 13, -h, 5),
                    new(x + width * .25, -h * .12, 10), new(x + width * .24, 24, 5), new(x + width, end, 2.4));
            x += width;
            y = end;
        }
        double finish = seed[27] * .16;
        if (beats == 0 && style == 0)
            Pen(new(x, y, 2.4), new(x + 24, -12, 4), new(x + 92, -finish, 3), new(x + 143, 11 - finish, 0));
        else if (beats == 0 && compact)
            Pen(new(x, y, 2.4), new(x + 19, -11, 5), new(x + 44, -19, 4), new(x + 51, -49, 0));
        else if (beats == 0 && initial == 'q')
            Pen(new(x, y, 2.4), new(x + 54, -35, 3), new(x + 137, -12, 7), new(x + 43, 56, 4),
                new(x - 14, 98, 3), new(x + 21, 84, 3), new(x + 133, 60 - finish, 0));
        else if (beats == 0 && lowInitial)
            Pen(new(x, y, 2.4), new(x + 68, -53, 3), new(x + 93, -5, 7), new(x + 7, 50, 5),
                new(x - 71, 97, 2), new(x - 61, 94, 4), new(x + 66, 65 - finish, 0));
        else if (style == 0)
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
            double turn = lowInitial ? x * .66 : Math.Min(x * .55, seed[28] * .39 + 18);
            double drop = (lowInitial ? 79 : 52) + seed[29] * .13;
            Pen(new(x, y, 2.4), new(x + 92, -70, 3), new(x + 149, 4, 7), new(turn, drop, 4),
                new(turn - 98, drop + 12, 2), new(turn + 83, -12, 4), new(x + 123, 33 - finish, 0));
        }
        dc.Pop();
        dc.Pop();
    }
}
