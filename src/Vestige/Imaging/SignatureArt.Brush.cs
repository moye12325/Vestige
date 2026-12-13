using System.Text;
using System.Windows.Media;

namespace Vestige.Imaging;

internal static partial class SignatureArt
{
    private static void BrushGesture(DrawingContext dc, Rune[] letters, byte[] seed, Brush ink, double pressure, int variant)
    {
        // Keep a character's underlying movement stable when its neighbours change.
        // Eight abstract movements, selected by the high bits of a multiplicative hash.
        // The full-name seed varies the reach and height within each movement.
        static int Motion(Rune r) => (int)(unchecked((uint)r.Value * 2654435761u) >> 29);
        double Drift(int i, double radius) => (seed[i] / 127.5 - 1) * radius;

        bool compact = variant == 1;
        int first = (Motion(letters[0]) + 3 * variant) % 8, last = Motion(letters[^1]);
        int middle = Motion(letters[letters.Length / 2]);
        double weight = pressure * (compact ? 1.24 : 1.32);
        void Pen(Nib start, params Nib[] controls) => Stroke(dc, ink, weight, start, controls);

        double h = (compact ? 140 : 104) + Drift(2, 13);
        double reach = 77 + Drift(3, 17);
        dc.PushTransform(new RotateTransform(-4 + Drift(0, 2.5)));
        dc.PushTransform(new SkewTransform(-9 + Drift(1, 6), 0));
        dc.PushTransform(new ScaleTransform(compact ? .94 : 1, 1));

        // The opening stroke can be lifted, folded or swept through the next beat.
        var join = new Nib(96, 0, 3);
        switch (first)
        {
            case 0:
                Pen(new(-20, -h + 19, 0), new(-4, -h + 31, 18), new(7, -38, 11), new(-3, -18, 0));
                Pen(new(-16, -h + 30, 0), new(19, -h + 47, 8), new(reach + 61, -h - 42, 8), new(reach, -h + 13, 10),
                    new(reach - 61, -h + 68, 13), new(-21, -19, 6), new(68, -49, 0));
                Pen(new(48, -h + 34, 0), new(66, -h + 43, 16), new(16, 12, 9), new(-24, 34, 0));
                Pen(new(21, -20, 0), new(49, -27, 11), new(52, 19, 9), join);
                break;
            case 7:
                Pen(new(-9, -h + 25, 0), new(22, -h + 36, 13), new(reach + 34, -h - 29, 9), new(reach, -h + 8, 8),
                    new(reach - 34, -h + 45, 6), new(10, -65, 5), new(55, -53, 8),
                    new(100, -41, 13), new(50, -6, 7), new(18, -19, 0));
                Pen(new(18, -h + 8, 0), new(38, -h + 21, 18), new(16, -6, 11), new(-13, 36, 0));
                Pen(new(35, -31, 0), new(51, -32, 12), new(46, 23, 9), join);
                break;
            case 1:
                Pen(new(27, -h - 12, 0), new(62, -h + 12, 16), new(-12, -52, 10), new(-34, -44, 0));
                Pen(new(1, -72, 0), new(21, -66, 18), new(8, -11, 8), new(-1, 24, 0));
                Pen(new(43, -h + 20, 0), new(reach, -h + 59, 13), new(103, -h + 5, 10), new(94, -h + 42, 6),
                    new(85, -h + 79, 8), new(8, -28, 8), new(51, -46, 9),
                    new(94, -51, 10), new(25, 26, 8), join);
                break;
            case 5:
                Pen(new(-27, -57, 0), new(7, -41, 15), new(51, -95, 8), new(118, -77, 0));
                Pen(new(45, -h - 13, 0), new(70, -h, 18), new(50, 8, 12), new(19, 38, 0));
                Pen(new(reach, -81, 0), new(reach + 13, -64, 12), new(3, -7, 9), new(-29, 3, 0));
                Pen(new(33, -39, 0), new(54, -47, 13), new(63, 20, 9), join);
                break;
            case 2:
                Pen(new(-1, -h, 0), new(27, -h + 1, 17), new(39, -h + 27, 16), new(24, -h + 25, 0));
                Pen(new(-28, -53, 0), new(-6, -59, 17), new(4, -36, 12), new(-8, -35, 0));
                Pen(new(-27, 12, 0), new(13, 6, 15), new(reach + 55, -h - 54, 4), new(reach, -h + 1, 8),
                    new(reach - 55, -h + 56, 15), new(19, 31, 9), join);
                break;
            case 3:
                Pen(new(-25, -h + 11, 0), new(5, -h + 9, 19), new(34, -79, 10), new(11, -59, 0));
                Pen(new(-24, -21, 0), new(24, -21, 18), new(reach + 44, -h - 14, 3), new(reach, -h, 8),
                    new(reach - 44, -h + 14, 14), new(11, 39, 10), join);
                break;
            case 4:
                Pen(new(43, -h - 9, 0), new(64, -h + 1, 17), new(47, -59, 10), new(34, -39, 0));
                Pen(new(-11, -h + 36, 0), new(4, -h + 41, 14), new(-23, -24, 10), new(7, -40, 6),
                    new(37, -56, 4), new(reach, -72, 12), new(93, -57, 0));
                Pen(new(reach + 9, -h, 0), new(119, -h + 12, 17), new(33, 13, 9), new(-21, 28, 0));
                Pen(new(28, -28, 0), new(63, -43, 11), new(52, 21, 10), join);
                break;
            default:
                Pen(new(-17, -h + 39, 0), new(17, -h + 52, 14), new(70, -h - 18, 8), new(123, -h + 3, 0));
                Pen(new(20, -h + 21, 0), new(35, -h + 29, 17), new(16, 3, 10), new(-31, 30, 0));
                Pen(new(12, -23, 0), new(53, -33, 7), new(reach + 43, -104, 6), new(reach, -65, 9),
                    new(reach - 43, -26, 14), new(34, 26, 7), join);
                break;
        }

        double x = (compact ? 169 : 196) + Drift(4, 14);
        double y = (compact ? -38 : -23) + Drift(5, 13);
        double rise = (compact ? 97 : 72) + Drift(6, 16);
        var exit = new Nib(x, y, 4);
        if (letters.Length == 1)
            Pen(join, new(145, -29, 4), new(x - 52, y + 4, 9), exit);
        else if (middle is 0 or 4)
        {
            Pen(join, new(142, -25, 5), new(x + 11, -rise - 32, 6), new(133, -rise, 8),
                new(71, -rise + 32, 14), new(132, 10, 6), exit);
            Pen(new(132, -rise - 25, 0), new(160, -rise - 18, 17), new(125, 0, 9), new(91, 29, 0));
        }
        else if (middle == 6 && (letters[letters.Length / 2].Value & 1) == 0)
        {
            Pen(join, new(130, -19, 5), new(151, -rise, 9), new(102, -rise + 13, 0));
            Pen(new(155, -rise - 17, 0), new(185, -rise - 3, 16), new(99, 58, 9), exit);
        }
        else if (middle is 1 or 6)
        {
            Pen(join, new(128, -21, 3), new(153, -69, 10), new(119, -43, 8),
                new(85, -17, 7), new(162, -59, 9), new(x + 19, -79, 0));
            Pen(new(167, -rise - 17, 0), new(190, -rise + 8, 18), new(96, 19, 9), exit);
        }
        else if (middle is 2 or 7)
            Pen(join, new(140, -24, 4), new(172, -rise - 23, 6), new(133, -rise, 8),
                new(94, -rise + 23, 15), new(81, 57, 9), new(141, 4, 4),
                new(177, -28, 5), new(x - 35, y + 28, 9), exit);
        else
        {
            Pen(join, new(128, -9, 6), new(152, -56, 8), new(114, -54, 0));
            Pen(new(101, -rise, 0), new(122, -rise + 19, 15), new(x - 33, -rise - 25, 6), new(165, -rise + 7, 9),
                new(128, -rise + 39, 12), new(114, 16, 6), exit);
        }

        // Keep the compact hand upright. Reserve room below the third for the return.
        double tip = (compact ? 287 : variant == 0 ? 386 : 326) + Drift(7, 21);
        double top = -h + Drift(8, 20);
        double foot = (compact ? 57 : 28) + Drift(9, 10);
        if (last is 0 or 4)
        {
            Pen(exit, new(x + 48, y - 22, 5), new(tip - 58, y - 48, 8), new(tip, y - 24, 0));
            Pen(new(x + 55, top, 0), new(x + 80, top + 12, 17), new(x - 26, foot - 4, 12), new(x - 5, foot, 5),
                new(x + 16, foot + 4, 3), new(x + 46, -5, 4), new(x + 86, -11, 0));
        }
        else if (last is 1 or 3)
        {
            Pen(exit, new(x + 43, y - 16, 5), new(x + 90, top - 28, 6), new(x + 43, top + 5, 9),
                new(x - 4, top + 38, 14), new(x - 49, foot + 21, 11), new(x + 19, foot - 9, 5),
                new(x + 101, foot - 39, 4), new(tip - 45, -55, 5), new(tip, -50, 0));
        }
        else if (last is 2 or 7)
        {
            Pen(exit, new(x + 48, y - 24, 5), new(tip - 3, top - 7, 9), new(tip - 43, top + 30, 8),
                new(tip - 83, top + 67, 14), new(x + 15, foot, 10), new(x - 14, foot, 0));
            Pen(new(x + 14, top, 0), new(x + 34, top + 19, 16), new(x + 10, -11, 8), new(tip + 19, 8, 0));
        }
        else
        {
            Pen(exit, new(x + 41, y - 28, 6), new(x + 84, -65, 11), new(x - 4, foot, 0));
            Pen(new(x + 37, top, 0), new(x + 75, top + 13, 17), new(x - 9, -12, 11), new(tip, foot - 10, 0));
        }
        if (variant == 2)
        {
            double turn = 56 + Drift(10, 34);
            if (last is 1 or 3 or 7)
                Pen(new(tip - 21, -51, 0), new(tip + 81, -40, 10), new(turn + 64, 57, 6), new(turn, 38, 3),
                    new(turn - 64, 19, 5), new(x - 42, 8, 9), new(tip + 39, 45 + Drift(11, 24), 0));
            else if (last is 0 or 4 or 5)
                Pen(new(tip - 13, -18, 0), new(tip + 16, 14, 12), new(x - 31, 24, 5), new(turn, 57, 0));
            else
                Pen(new(turn - 46, 23, 0), new(turn + 6, 87, 12), new(x - 52, -12, 5), new(tip + 47, 19, 0));
        }
        else if (compact)
            Pen(new(-28, 40, 0), new(41, 20, 10), new(131, -126, 5), new(235, -107, 0));
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }
}
