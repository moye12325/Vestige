using System.Text;
using System.Windows.Media;

namespace Vestige.Imaging;

internal static partial class SignatureArt
{
    internal static string GestureName(int group) => group switch
    {
        0 => "舒展", 1 => "交叠", 2 => "回锋",
        7 => "合印", 8 => "水镜", 9 => "折扇", 10 => "垂柳", 11 => "留白", 12 => "双燕", 13 => "潮生",
        _ => ((group - 3) % 4) switch { 0 => "飞弧", 1 => "垂锋", 2 => "斜锋", _ => "环抱" }
    };

    // Each movement has a fixed silhouette. Seeded control points carry the name
    // through the counterforms, changes of pressure and the timing of the release.
    private sealed class Inscription(DrawingContext dc, Brush ink, double pressure, Rune[] letters, byte[] seed)
    {
        private void Pen(Nib start, params Nib[] points) => Stroke(dc, ink, pressure, start, points);
        private double Drift(int i, double scale) => (seed[i] / 127.5 - 1) * scale;
        private bool Sharp => letters.All(Rune.IsUpper);
        private bool Brush => IsCjk(letters[0]);
        private bool Loop => Rune.IsLower(letters[0]);
        private bool Bowl => letters[0].Value is 'B' or 'D' or 'O' or 'Q';

        public void Draw(int group)
        {
            dc.PushTransform(new RotateTransform(Drift(0, group == 8 ? 1 : 5)));
            dc.PushTransform(new SkewTransform(Drift(1, 7) - (Sharp ? 9 : 4), 0));
            switch (group)
            {
                case 7: Cipher(); break;
                case 8: Horizon(); break;
                case 9: Fan(); break;
                case 10: Willow(); break;
                case 11: Interval(); break;
                case 12: Wings(); break;
                case 13: Tide(); break;
            }
            dc.Pop();
            dc.Pop();
        }

        private void Cipher()
        {
            double x = 88 + Drift(2, 30), y = 47 + Drift(3, 17);
            if (Brush)
            {
                Pen(new(6, 22, 0), new(42, 50, 18), new(x, -10, 9), new(137, 18, 0));
                Pen(new(35, 1, 0), new(61, 7, 19), new(20, 61, 7), new(42, 50, 0));
            }
            else if (Bowl)
                Pen(new(19, 72, 0), new(79, -35, 6), new(159, -3, 5), new(96, 72, 8),
                    new(33, 147, 11), new(-50, 154, 5), new(26, -12, 0));
            else if (Loop)
                Pen(new(3, 99, 0), new(73, 67, 4), new(x + 35, -33, 3), new(74, 6, 6),
                    new(41, 45, 11), new(11, 151, 7), new(40, 134, 1));
            else
                Pen(new(-4, 49, 0), new(22, 41, 2), new(x, -22, 7), new(x - 1, 4, 8),
                    new(x - 2, 30, 13), new(32, 115, 10), new(27, 141, 0));
            Pen(new(143, -6, 0), new(126, 10, 6), new(-9, 132, 4), new(15, 90, 5),
                new(29, 66, 7), new(110, y - 27, 3), new(100, y, 7),
                new(75, y + 65, 13), new(82, 152, 6), new(146, 88, 0));
            if (Sharp || Brush)
                Pen(new(6, 79, 0), new(49, 84, 7), new(91, 36, 5), new(161, y - 4, 0));
            else
                Pen(new(97, 29, 0), new(191, 12, 4), new(91, 132, 6), new(45, 142, 3),
                    new(-18, 157, 4), new(65, 61, 3), new(153, 72, 0));
            Pen(new(115 + Drift(4, 13), 23, 0), new(104, 58, 4), new(x - 43, 122, 9), new(52, 165, 0));
        }

        // The baseline is local so phrases can be inset, raised or compressed.
        private void Phrase(double x, double y, double width, double height)
        {
            if (LongBrushPhrase)
            {
                BrushPhrase(x, y, width, height);
                return;
            }
            int beats = Math.Clamp(letters.Length - 1, Brush ? 1 : 2, 5);
            double w = width / beats;
            for (int i = 0; i < beats; i++)
            {
                Rune rune = letters[(i + 1) * (letters.Length - 1) / beats];
                double h = height * (1 + Drift(10 + i, .37));
                double peak = x + w * (.72 + Drift(16 + i, .26));
                var start = new Nib(x, y, 3);
                var end = new Nib(x + w, y, 3);
                if (i == beats - 1 && Rune.ToLowerInvariant(rune).Value is 'e' or 's')
                    Pen(start, new(x + w * .48, y - h * .3, 4), new(peak + 33, y - h * 1.38, 4), new(peak, y - h, 5),
                        new(peak - 33, y - h * .62, 8), new(x - 13, y + 20, 8), end);
                else if (Rune.IsUpper(rune))
                    Pen(start, new(x + w * .62, y - h, 4), new(peak + 7, y - h - 11, 3), new(peak, y - h, 6),
                        new(peak - 7, y - h + 11, 9), new(x + w * .31, y + h * .6, 8), end);
                else if (IsCjk(rune))
                {
                    Pen(start, new(x + w, y - h * 1.6, 6), new(x + w * .94, y - h, 11), new(peak - 16, y - h * .57, 5),
                        new(x - 13, y + 8, 7), new(x + w * .66, y - 7, 9), end);
                    Pen(new(peak - 15, y - h - 12, 0), new(peak - 2, y - h + 4, 12), new(x + 9, y + 11, 7), new(x - 8, y + 21, 0));
                }
                else if (rune.Value is 'a' or 'o' or 'd' or 'q')
                {
                    Pen(start, new(peak, y - h * .54, 4), new(peak + 6, y - h * 1.59, 3), new(x + w * .36, y - h * .8, 6),
                        new(x - 17, y + 7, 10), new(x + 14, y + 10, 4), new(peak, y - h * .77, 2));
                    Pen(new(peak + 5, y - h - 2, 0), new(peak + 3, y - h * .73, 7), new(peak - 24, y + h * .37, 7), end);
                }
                else if (rune.Value is 'm' or 'n' or 'v' || (rune.Value + seed[22 + i]) % 2 == 0)
                    Pen(start, new(peak, y - h, 3), new(peak + 14, y - h * 1.39, 5), new(peak - 3, y - h * .57, 5),
                        new(peak - 20, y + h * .25, 8), new(x + w * .45, y + 18, 5), end);
                else
                    Pen(start, new(peak + 18, y - h * .75, 4), new(peak, y - h * 1.49, 3), new(x + w * .32, y - h * .75, 6),
                        new(x - 18, y + 8, 9), new(x + w * .43, y + 14, 4), end);
                x += w;
            }
        }

        private bool LongBrushPhrase => letters.Length >= 4 && letters.All(IsCjk);

        // A compressed brush phrase needs a few broad turns, not a row of identical crosses.
        private void BrushPhrase(double x, double y, double width, double height)
        {
            int beats = width < 135 ? 2 : 3;
            double w = width / beats;
            var start = new Nib(x, y, 3);
            for (int i = 0; i < beats; i++)
            {
                int code = letters[(i + 1) * (letters.Length - 1) / beats].Value;
                double h = height * (1.16 + Drift(10 + i, .32));
                double peak = x + w * (.69 + Drift(16 + i, .14));
                var end = new Nib(x + w, i == beats - 1 ? y : y + Drift(19 + i, height * .28), 3);
                if (i == 0)
                {
                    double lift = (code & 1) == 0 ? h * .48 : h * .28;
                    Pen(start, new(x + w * .34, y - lift * .74, 5), new(peak + 11, y - lift * 1.8, 8), new(peak, y - lift, 3),
                        new(peak - 11, y - lift * .2, 4), new(x + w * .13, y + 21, 9), end);
                }
                else if (((code ^ (code >> 4) ^ i) & 1) == 0)
                    Pen(start, new(x + w * .45, y - h * .41, 4), new(peak + 14, y - h * 1.43, 5), new(peak, y - h * .72, 7),
                        new(peak - 14, y - h * .01, 10), new(x + w * .13, y + 14, 5), end);
                else
                    Pen(start, new(x + w * .19, y - h * .18, 8), new(peak + 16, y - h * .62, 6), new(peak, y - h * .35, 4),
                        new(peak - 16, y - h * .08, 6), new(x + w * .11, y + 16, 10), end);
                if (i == beats / 2)
                    Pen(new(x + w * .34, y - h - 18, 0), new(x + w * .45, y - h + 4, 11),
                        new(x + w * .18, y - h * .42, 7), new(x - 8, y - h * .29, 0));
                x += w;
                start = end;
            }
        }

        // Keep mixed scripts on the original paths even when the first letter is Latin.
        private bool Latin => letters.All(r => Rune.IsLetter(r) && r.Value is
            >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= 0x00C0 and <= 0x024F or >= 0x1E00 and <= 0x1EFF);

        private void Horizon()
        {
            bool latin = Latin;
            double x = 115 + Drift(4, 33);
            double h = latin ? (Loop ? 84 : 74) + Drift(5, 10) : (Loop ? 77 : 63) + Drift(5, 16);
            if (Bowl)
                Pen(new(-15, 28, 0), new(15, 8, 5), new(x + 33, -h - 23, 5), new(x - 13, -h, 7),
                    new(x - 59, -h + 23, latin ? 15 : 12), new(-42, 24, 5), new(161, 0, 3));
            else Pen(new(-51, 7, 0), new(43, 15, 4), new(x + 37, -h - 22, 4), new(x, -h, 6),
                new(x - 37, -h + 22, latin ? 13 : 9), new(31, 43, 6), new(95, -4, 3),
                new(139, -36, 4), new(111, 10, 9), new(161, 0, 3));
            if (!Loop)
                Pen(new(166, -h, 0), new(125, -h + 23, 4), new(79, -3, 8), new(28, -5, 0));
            if (latin)
            {
                Phrase(161, 0, 173, Sharp ? 55 : 42);
                Pen(new(334, 0, 3), new(363, -24, 4), new(392, -20 + Drift(8, 13), 3), new(448, -12, 0));
                Pen(new(28, 39, 0), new(143, 17, 5), new(278, 19, 3), new(339 + Drift(6, 60), 13, 0));
                return;
            }
            Phrase(161, 0, 156, Sharp ? 47 : 26);
            Pen(new(317, 0, 3), new(353, -20, 3), new(418, -15 + Drift(8, 14), 3), new(508, -11, 0));
            Pen(new(28, 39, 0), new(143, 17, 4), new(278, 19, 2), new(339 + Drift(6, 81), 13, 0));
        }

        private void Fan()
        {
            if (Brush)
            {
                double top = LongBrushPhrase ? -104 + Drift(2, 18) : -91 + Drift(2, 36);
                double mid = 48 + Drift(8, LongBrushPhrase ? 10 : 31);
                Pen(new(-75, top + 39, 0), new(-31, top + 65, 17), new(51, top - 44, 7), new(125, top, 0));
                Pen(new(-22, top - 38, 0), new(18, top - 27, 17), new(-51, 7, 9), new(-32, 17, 0));
                Pen(new(84, top - 49, 0), new(110, top - 28, 17), new(-64, 97, 6), new(-90, 52, 2),
                    new(-102, 31, 5), new(mid, -35, 9), new(108, -53, 0));
                Phrase(mid, 6, 118, 60);
                Pen(new(mid + 118, 6, 3), new(211, -18, 7), new(206, -75, 6), new(328, -73 + Drift(4, 36), 0));
                if (((letters[^1].Value ^ (letters[^1].Value >> 5)) & 1) == 0)
                    Pen(new(271, -139, 0), new(279, -99, 16), new(116, 96, 11), new(110, 85, 0));
                else
                    Pen(new(159, -116, 0), new(250, -125, 12), new(73, 149, 10), new(278, 21, 0));
                return;
            }
            if (Latin)
            {
                LatinFan();
                return;
            }
            int count = Math.Clamp(letters.Length, 3, 6);
            double x = -42;
            for (int i = 0; i < count; i++)
            {
                double h = 116 - Math.Abs(i - count / 2d) * 14 + Drift(5 + i, 23);
                double right = 33 + i * 10 + Drift(11 + i, 14);
                if (Loop || (!Sharp && i > 0))
                {
                    if (i > 0 && !Loop) h *= .68;
                    Pen(new(x - right * .87, 6 + Drift(19 + i, 20), 0), new(x + 64, -h, 3), new(x + right + 41, -h - 62, 4), new(x + right, -h, 5),
                        new(x + right - 41, -h + 62, 9), new(x - 84, 92, 11), new(x + 61, -17 + Drift(5 + i, 22), 0));
                }
                else Pen(new(x - right, 23 + Drift(19 + i, 18), 0), new(x, -h * .62, 3), new(x + right + 26, -h - 37, 4), new(x + right, -h, 6),
                    new(x + right - 26, -h + 37, 10), new(x + 1, -1, 12), new(x - 9, 41 - i * 6, 0));
                x += 52 + Drift(24 + i, 13);
            }
            if (Loop)
                Pen(new(-114, 37, 0), new(51, 57, 5), new(x + 30, -59, 5), new(x + 42, -11, 0));
            else Pen(new(-140, 37, 0), new(-64, 17, 5), new(x - 74, -87, 6), new(x + 102, -82 + Drift(3, 33), 0));
            Pen(new(x + 95, -54, 0), new(x + 64, -55, 4), new(x - 120, 31, 14), new(x - 36, 3, 5),
                new(x + 21, -16, 4), new(x + 76, -11, 3), new(x + 136, -34, 0));
        }

        private void LatinFan()
        {
            // Anchor the fan at the capital, then open the ribs progressively to the right.
            double h = 109 + Drift(2, 16);
            if (Sharp && letters[0].Value is 'A' or 'V' or 'W' or 'M' or 'N' or 'K')
            {
                Pen(new(-108, 29, 0), new(-55, -23, 5), new(4, -h - 21, 3), new(23, -h - 44, 6),
                    new(32, -h - 11, 10), new(-32, 27, 14), new(0, 0, 4));
                if (letters[0].Value == 'K')
                    Pen(new(81, -h - 18, 0), new(-61, 1, 7), new(-42, -61, 7), new(33, 36, 0));
            }
            else if (letters[0].Value is 'B' or 'D')
            {
                Pen(new(17, -h - 9, 0), new(-1, -h + 12, 9), new(-34, -13, 15), new(-71, 36, 0));
                Pen(new(-70, -64, 0), new(38, -h - 90, 5), new(122, -h + 7, 8), new(-15, -55, 5),
                    new(66, -67, 6), new(15, -16, 9), new(0, 0, 4));
            }
            else if (Bowl || Loop)
                Pen(new(-16, -67, 0), new(62, -h - 26, 5), new(20, -h - 43, 7), new(-37, -54, 10),
                    new(-94, h - 65, 13), new(-56, 44, 6), new(0, 0, 4));
            else
            {
                Pen(new(-103, 3, 0), new(-63, -27, 4), new(45, -h - 59, 4), new(11, -h, 7),
                    new(-23, -h + 59, 13), new(-80, 58, 11), new(0, 0, 4));
                if (letters[0].Value is 'T' or 'F' or 'E')
                    Pen(new(-65, -h + 17, 0), new(-31, -h + 36, 11), new(18, -h - 24, 6), new(121, -h - 11, 0));
            }

            int beats = Math.Clamp(letters.Length - 1, 2, 5);
            int liftAt = beats >= 4 ? beats / 2 : -1;
            double x = 0, y = 0;
            for (int i = 0; i < beats; i++)
            {
                Rune letter = letters[(i + 1) * (letters.Length - 1) / beats];
                bool tall = Rune.IsUpper(letter) || letter.Value is 'b' or 'd' or 'f' or 'h' or 'k' or 'l' or 't';
                bool lift = i == liftAt;
                if (lift) x += 20;
                double advance = (letter.Value is 'i' or 'l' ? 36 : 51) + Drift(11 + i, 9);
                double peak = x + 42 + i * 12 + Drift(19 + i, 11);
                double top = y - (tall ? 104 : 60) - Drift(5 + i, 18);
                double end = -5 * i + Drift(24 + i, 10);
                var start = new Nib(x, y, lift ? 0 : 4);
                var finish = new Nib(x + advance, end, i + 1 == liftAt ? 0 : 4);
                if (Sharp)
                    Pen(start, new(x + 22, y - 19, 4), new(peak - 11, top + 9, 3), new(peak, top, 5),
                        new(peak - 3, top + 20, 10), new(x + 24, end + 15, 12), finish);
                else if (Rune.IsUpper(letter))
                    Pen(start, new(x + 28, y - 41, 4), new(peak + 19, top - 28, 3), new(peak, top, 6),
                        new(peak - 19, top + 28, 10), new(x + 7, end + 23, 12), finish);
                else
                    Pen(start, new(peak - 21, y - 13, 4), new(peak + 24, top - 29, 4), new(peak, top, 6),
                        new(peak - 24, top + 29, 11), new(x - 13, end + 41, 10), finish);
                x += advance;
                y = end;
            }
            if (Sharp)
            {
                Pen(new(x, y, 4), new(x + 29, y - 22, 5), new(x + 79, y - 47, 3), new(x + 107, y - 55, 0));
                Pen(new(-113, -17, 0), new(17, -24, 7), new(x + 90, -157, 4), new(x + 112, -136, 0));
                return;
            }
            Pen(new(x, y, 4), new(x + 58, y - 43, 4), new(x + 92, y - 16, 3), new(x + 135, y - 46, 0));
            if (Loop)
                Pen(new(-91, 22, 0), new(-35, 65, 6), new(x + 33, -35, 4), new(x + 62, -5, 0));
            else
                Pen(new(-119, 41, 0), new(-53, 22, 5), new(x - 67, -92, 7), new(x + 115, -93 + Drift(3, 27), 0));
        }

        private void Willow()
        {
            bool latin = Latin;
            double x = 70 + Drift(5, 23), h = 91 + Drift(6, latin ? 18 : 28);
            if (Bowl)
                Pen(new(23, -6, 0), new(-34, -96, 5), new(174, -h - 76, 4), new(62, -30, 7),
                    new(-50, h + 16, latin ? 14 : 12), new(-93, 32, 6), new(89, -14, 3));
            else Pen(new(-17, -31, 0), new(12, -52, 4), new(x + 63, -h - 67, 5), new(x, -h, 6),
                new(x - 63, -h + 67, latin ? 15 : 11), new(-13, 44, 7), new(29, 4, 4),
                new(71, -36, 3), new(66, -5, 8), new(89, -14, 3));
            if (latin)
            {
                Phrase(89, -14, 172, 52);
                double foot = 130 + Drift(4, 30);
                Pen(new(261, -14, 3), new(359, -77, 5), new(325, -140, 6), new(270, -48, 8),
                    new(215, 44, 14), new(foot + 51, 115, 14), new(foot, 123, 5),
                    new(foot - 51, 131, 4), new(foot + 25, 28, 4), new(390, -3, 0));
            }
            else
            {
                Phrase(89, -14, 129, 43);
                double left = 91 + Drift(4, 31);
                Pen(new(218, -14, 3), new(322, -69, 4), new(286, -152, 4), new(229, -55, 6),
                    new(172, 42, 10), new(left + 47, 147, 12), new(left, 154, 4),
                    new(left - 47, 161, 3), new(left + 44, 33, 3), new(350, -6, 0));
            }
            if (Brush || Sharp)
                Pen(new(83, -h - 11, 0), new(117, -88, 8), new(28, 61, 6), new(-12, 74, 0));
        }

        private void Interval()
        {
            double h = 102 + Drift(2, 34), x = 53 + Drift(5, 29);
            Pen(new(-17, 39, 0), new(38, -18, 5), new(x + 61, -h - 62, 3), new(x, -h, 8),
                new(x - 61, -h + 62, 16), new(-15, 65, 6), new(43, 1, 3),
                new(101, -63, 3), new(83, -45, 9), new(62, -31, 0));
            Pen(new(12, -11, 0), new(67, -58, 13), new(85, 91, 8), new(247 + Drift(3, 58), 77, 0));
            if (Sharp || Brush)
                Pen(new(39, -93, 0), new(86, -72, 9), new(107, -134, 7), new(164, -128, 0));
            double y = -36 + Drift(9, 21);
            Phrase(135, y, 137, Sharp ? 49 : 32);
            Pen(new(272, y, 3), new(314, y - 18, 4), new(371, y - 17, 3), new(427, y - 43 + Drift(7, 34), 0));
        }

        private void Wings()
        {
            double y = -63 + Drift(3, 21), w = 97 + Drift(4, 38);
            Pen(new(-59, 12, 0), new(2, -12, 4), new(w + 29, y - 135, 4), new(w, y, 9),
                new(w - 9, y + 42, 13), new(w - 43, 54, 7), new(125, -11, 3));
            Pen(new(-32, -54, 0), new(41, -33, 4), new(110, -168, 9), new(245, -138 + Drift(6, 40), 0));
            Phrase(125, -11, 118, 42);
            Pen(new(243, -11, 3), new(303, -49, 4), new(316, -113, 5), new(292, -62, 7),
                new(268, -11, 12), new(209, 61, 5), new(392, -49 + Drift(7, 35), 0));
            Pen(new(36, 56, 0), new(107, 100, 6), new(263, -50, 4), new(399, 23 + Drift(8, 39), 0));
        }

        private void Tide()
        {
            double x = 66 + Drift(2, 24), y = -69 + Drift(3, 24);
            Pen(new(114, -31, 0), new(183, -140, 5), new(-43, y - 78, 9), new(0, 0, 8),
                new(43, 78 - y, 8), new(301, 68, 3), new(344, 8, 0));
            Pen(new(x + 30, -157, 0), new(x + 52, -96, 10), new(-32, 90, 10), new(103, -13, 3));
            Phrase(103, -13, 141, 51);
            Pen(new(244, -13, 3), new(299, -41, 4), new(339, y - 57, 4), new(271, y - 20, 5),
                new(203, y + 17, 4), new(214, 12, 10), new(329, -57, 3),
                new(377, -86, 2), new(388, -69, 3), new(437, -87 + Drift(4, 48), 0));
        }
    }
}
