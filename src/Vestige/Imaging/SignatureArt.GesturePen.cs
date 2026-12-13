using System.Text;
using System.Windows.Media;

namespace Vestige.Imaging;

internal static partial class SignatureArt
{
    // Work in nib units with the first join at the origin. The head and the
    // rhythm carry the name, while the large movement sets the composition.
    private sealed class GesturePen(DrawingContext dc, Brush ink, double pressure)
    {
        private enum Hand { Canopy, Pendant, Cut, Orbit }

        private void Pen(Nib start, params Nib[] controls) => Stroke(dc, ink, pressure, start, controls);

        public void Draw(Rune[] letters, byte[] seed, int index)
        {
            var hand = (Hand)(index % 4);
            double tilt = hand switch { Hand.Pendant => -12, Hand.Cut => -8, Hand.Orbit => -5, _ => -2 };
            dc.PushTransform(new RotateTransform(tilt + seed[0] * .04 - 5));
            dc.PushTransform(new SkewTransform(-(hand == Hand.Pendant ? 1 : 9) - seed[1] * .055, 0));

            double height = (hand == Hand.Canopy ? 73 : 86) + seed[2] * .18;
            if (Rune.IsLower(letters[0])) height *= .8;
            if (IsCjk(letters[0])) BrushHead(letters[0], height, seed[3]);
            else Initial(letters[0], height);

            // Sample across long inputs, always reaching the last character.
            int count = Math.Clamp(letters.Length - 1, 1, hand == Hand.Pendant ? 3 : 5);
            double x = 0, y = 0;
            for (int i = 0; i < count; i++)
            {
                Rune ch = letters[(i + 1) * (letters.Length - 1) / count];
                double width = (IsCjk(ch) ? 77 : 40) + seed[4 + i] * .12;
                if (hand == Hand.Pendant) width *= .81;
                double lift = (hand == Hand.Cut ? 52 : 23) + seed[9 + i] * .17;
                double end = seed[14 + i] * .1 - 13;
                dc.PushTransform(new TranslateTransform(x, y));
                Beat(ch, width, lift, end - y, seed[19 + i], hand);
                dc.Pop();
                x += width;
                y = end;
            }
            Finish(hand, x, y, height, letters[^1], seed, index / 4);
            dc.Pop();
            dc.Pop();
        }

        private void Initial(Rune letter, double h)
        {
            if (letter.Value is 'b' or 'h' or 'k' or 'l')
            {
                Pen(new(-139, 7, 0), new(-73, -11, 4), new(-2, -h - 38, 3), new(-42, -h, 4),
                    new(-85, -h + 38, 9), new(-117, 44, 12), new(-62, -1, 4),
                    new(-15, -39, 4), new(-23, -55, 4), new(-44, -33, 6),
                    new(-66, -10, 8), new(-30, 17, 4), new(0, 0, 3));
                return;
            }
            int c = Rune.ToUpperInvariant(letter).Value;
            switch (c)
            {
                case 'A' or 'M' or 'N' or 'V' or 'W':
                    Pen(new(-132, 26, 0), new(-98, 8, 4), new(-38, -h - 36, 4), new(-34, -h, 7),
                        new(-30, -h * .63, 13), new(-51, 30, 8), new(0, 0, 3));
                    if (c == 'A')
                        Pen(new(-119, -11, 0), new(-101, -2, 8), new(-43, -48, 5), new(25, -49, 0));
                    else
                        Pen(new(-140, -h * .67, 0), new(-101, -h, 4), new(-117, 27, 14), new(-89, -18, 1));
                    break;
                case 'C' or 'G':
                    Pen(new(-75, -h * .38, 0), new(14, -h, 4), new(-25, -h * 1.49, 6), new(-94, -h * .62, 8),
                        new(-133, -h * .22, 12), new(-129, 56, 7), new(0, 0, 3));
                    break;
                case 'O' or 'Q' or 'U':
                    Pen(new(-19, -h * .47, 0), new(12, -h * 1.5, 5), new(-91, -h * .96, 11), new(-103, -24, 10),
                        new(-117, 55, 7), new(-5, -8, 2), new(-21, -h * .83, 3));
                    if (c == 'Q')
                        Pen(new(-98, -17, 0), new(-48, -73, 5), new(-40, 27, 10), new(0, 0, 3));
                    else
                        Pen(new(-62, -h * .87, 0), new(-5, -h * 1.3, 3), new(-46, 37, 10), new(0, 0, 3));
                    break;
                case 'B':
                    Pen(new(-119, -h * .58, 0), new(-94, -h, 3), new(-47, -h * 1.31, 6), new(-64, -h * .84, 7),
                        new(-84, -h * .29, 13), new(-112, -14, 7), new(-113, 30, 0));
                    Pen(new(-137, -27, 0), new(-67, -h * 1.45, 4), new(49, -h, 8), new(-37, -h * .56, 6),
                        new(-105, -h * .21, 3), new(-13, -h * .63, 5), new(-28, -23, 7),
                        new(-46, 21, 10), new(-157, 53, 3), new(0, 0, 3));
                    break;
                case 'P':
                    Pen(new(-47, -h, 0), new(-51, -h * .57, 14), new(-122, 17, 10), new(-117, 46, 0));
                    Pen(new(-143, -h * .43, 0), new(-42, -h * 1.62, 5), new(40, -h, 7), new(-47, -36, 5),
                        new(-116, 15, 4), new(-76, -34, 5), new(0, 0, 3));
                    break;
                case 'R' or 'D':
                    Pen(new(-46, -h, 0), new(-39, -h + 17, 12), new(-89, -4, 13), new(-91, 31, 0));
                    Pen(new(-145, -27, 0), new(-87, -h - 28, 5), new(61, -h - 14, 7), new(-39, -46, 5),
                        new(-128, 2, 3), new(-97, -70, 4), new(-54, -26, 7),
                        new(-36, -7, 9), new(-29, 22, 6), new(0, 0, 3));
                    break;
                case 'E' or 'S' or 'Z':
                    Pen(new(-133, -51, 0), new(-43, -h - 37, 3), new(9, -h + 1, 7), new(-58, -h * .61, 6),
                        new(-155, -3, 7), new(17, -65, 3), new(-59, -37, 6),
                        new(-133, -10, 14), new(-116, 47, 5), new(0, 0, 3));
                    break;
                case 'F' or 'H' or 'K' or 'T' or 'X' or 'Y':
                    Pen(new(-32, -h, 0), new(-26, -h + 21, 12), new(-99, -11, 11), new(-97, 29, 0));
                    Pen(new(-142, -h * .66, 0), new(-90, -h * .5, 10), new(-21, -h * 1.15, 3), new(46, -h, 0));
                    Pen(new(6, -h * .68, 0), new(-101, -4, 6), new(-94, -26, 3), new(-75, -31, 3),
                        new(-45, -39, 9), new(-48, 32, 9), new(0, 0, 3));
                    break;
                default:
                    Pen(new(-139, 16, 0), new(-61, -23, 4), new(-1, -h - 40, 4), new(-43, -h, 5),
                        new(-87, -h + 41, 12), new(-146, 68, 10), new(0, 0, 3));
                    break;
            }
        }

        private void BrushHead(Rune first, double h, int accent)
        {
            switch ((first.Value ^ (first.Value >> 4) ^ (accent >> 6)) % 4)
            {
                case 0:
                    Pen(new(-134, -h * .72, 0), new(-81, -h * .49, 12), new(-8, -h, 5), new(-57, -h * .48, 4),
                        new(-113, 9, 9), new(-98, 1, 12), new(-140, 19, 0));
                    Pen(new(-92, -h, 0), new(-52, -h + 10, 17), new(-93, 29, 10), new(0, 0, 3));
                    break;
                case 1:
                    Pen(new(-43, -h, 0), new(-48, -h + 20, 14), new(-99, -37, 8), new(-157, -20, 0));
                    Pen(new(-115, -67, 0), new(-87, -63, 17), new(-61, -42, 4), new(-97, 20, 3),
                        new(-109, 41, 7), new(-48, 2, 9), new(-19, -47, 4),
                        new(-8, -66, 3), new(-58, 29, 14), new(0, 0, 3));
                    break;
                case 2:
                    Pen(new(-114, -h, 0), new(-79, -h + 6, 17), new(-108, -22, 4), new(-137, -5, 0));
                    Pen(new(-139, -55, 0), new(-99, -33, 11), new(-3, -h - 15, 4), new(-32, -h * .65, 7),
                        new(-76, -15, 13), new(-137, 45, 6), new(0, 0, 3));
                    break;
                default:
                    Pen(new(-98, -h, 0), new(-82, -h + 40, 19), new(-8, -h + 6, 3), new(-115, -36, 2),
                        new(-181, 5, 6), new(-34, -87, 11), new(-52, -43, 6),
                        new(-69, 0, 10), new(-114, 42, 8), new(0, 0, 3));
                    break;
            }
            if (accent < 128)
                Pen(new(-82, -44, 0), new(-67, -33, 9), new(-17, -70, 6), new(22, -68, 0));
            else
                Pen(new(-34, -h - 12, 0), new(-18, -h + 1, 17), new(-24, -h + 12, 8), new(-43, -h + 27, 0));
        }

        private void Beat(Rune ch, double w, double h, double end, int accent, Hand hand)
        {
            if (IsCjk(ch))
            {
                BrushBeat(ch, w, h + 23, end, accent);
                return;
            }
            if (Rune.IsUpper(ch)) h += 18;
            var join = new Nib(w, end, 3);
            int c = ch.Value;
            if (c is 'A' or 'M' or 'N' or 'W' or 'H')
            {
                Pen(new(0, 0, 3), new(w * .42, -h * .46, 3), new(w * .74, -h * 1.53, 4), new(w * .73, -h, 6),
                    new(w * .72, -h * .61, 11), new(w * .34, 25, 8), join);
                Pen(new(-11, -11, 0), new(17, -11, 6), new(w, -h * .57, 4), new(w + 27, -h * .51, 0));
            }
            else if (c is 'B' or 'E' or 'P' or 'R' or 'S')
                Pen(new(0, 0, 3), new(w * .84, -h, 4), new(w * 1.63, -h * 1.19, 4), new(w * .58, -h * .64, 5),
                    new(-18, -h * .19, 8), new(w * 1.45, -h * .57, 2), new(w * .56, -h * .35, 4),
                    new(-21, 5, 10), new(2, 19, 6), join);
            else if (c is 'g' or 'j' or 'p' or 'q' or 'y' || (accent < 55 && hand != Hand.Pendant))
                Pen(new(0, 0, 3), new(w * .38, -h, 4), new(w * .92, -h, 6), new(w * .53, -3, 7),
                    new(-3, 76, 8), new(-54, 79, 2), join);
            else if (c is 'b' or 'd' or 'f' or 'h' or 'k' or 'l' or 't' || accent > 191)
                Pen(new(0, 0, 3), new(w * .91, -h * .74, 3), new(w, -h * 1.82, 3), new(w * .48, -h, 5),
                    new(0, -h * .25, 12), new(-3, 28, 6), join);
            else if (hand == Hand.Cut || c is 'm' or 'n' or 'r' or 'v' or 'w' || accent > 125)
                Pen(new(0, 0, 3), new(w * .24, -h * .36, 4), new(w * .88, -h * 1.33, 3), new(w * .68, -h, 5),
                    new(w * .56, -h * .71, 8), new(-4, 33, 9), join);
            else
                Pen(new(0, 0, 3), new(w * .86, -h * .67, 3), new(w * .95, -h * 1.36, 4), new(w * .37, -h * .76, 6),
                    new(-20, 4, 10), new(w * .11, 21, 5), join);
        }

        private void BrushBeat(Rune ch, double w, double h, double end, int accent)
        {
            var join = new Nib(w, end, 3);
            double top = -h - accent * .13;
            switch ((ch.Value ^ (ch.Value >> 3) ^ (accent >> 6)) % 4)
            {
                case 0:
                    Pen(new(0, 0, 3), new(25, -12, 4), new(w, top, 6), new(w * .5, -h * .65, 7),
                        new(-8, -16, 8), new(-11, -31, 3), new(w + 35, -h * .8, 0));
                    Pen(new(w * .66, top - 15, 0), new(w * .95, top - 2, 16), new(0, 43, 10), join);
                    break;
                case 1:
                    Pen(new(0, 0, 3), new(36, -22, 7), new(w * .57, top, 3), new(w * .41, -38, 5),
                        new(-12, 23, 8), new(w * .66, -41, 4), new(w + 22, -54, 0));
                    Pen(new(w * .7, top, 0), new(w, top + 25, 19), new(w * .14, 61, 7), join);
                    break;
                case 2:
                    Pen(new(-13, top + 12, 0), new(11, top + 37, 13), new(w * .72, top - 11, 6), new(w + 7, top + 5, 0));
                    Pen(new(0, 0, 3), new(w, -h, 5), new(w * 1.06, -h, 9), new(w * .52, -28, 5),
                        new(-14, 27, 6), new(-38, 47, 5), new(-4, 15, 3),
                        new(29, -16, 5), new(w * .46, 0, 11), join);
                    break;
                default:
                    Pen(new(-17, -h * .75, 0), new(2, top + 13, 13), new(30, -h * .72, 9), new(10, -28, 0));
                    Pen(new(0, 0, 3), new(w * .65, -h * .61, 6), new(w * 1.14, top - 16, 4), new(w * .88, top + 4, 6),
                        new(w * .55, -h * .64, 12), new(-31, 36, 5), join);
                    break;
            }
        }

        private void Finish(Hand hand, double x, double y, double height, Rune last, byte[] seed, int round)
        {
            var end = new Nib(x, y, 3);
            double reach = 77 + seed[24] * .32;
            double depth = 58 + seed[25] * .21;
            double turn = (last.Value % 7 - 3) * 8;
            // Reverse the secondary flourish on successive passes through the hands.
            bool reverse = ((last.Value ^ (last.Value >> 3) ^ round) & 1) != 0;
            switch (hand)
            {
                case Hand.Canopy:
                    Pen(end, new(x + 13, y - 9, 4), new(x + 53, -49, 5), new(x + 31, -17, 5),
                        new(x - 11, 43, 9), new(x + reach * .67, turn - 27, 4), new(x + reach, turn, 0));
                    if (reverse)
                        Pen(new(-82, 34, 0), new(-56, -43, 3), new(x * .32, -height - depth, 8), new(x + reach, -height + 16, 0));
                    else
                        Pen(new(-177, -25, 0), new(-39, -height - depth, 8), new(x * .59, -height - 15, 3), new(x + 35, -38, 0));
                    break;
                case Hand.Pendant when reverse:
                    Pen(end, new(x + 70, -52, 5), new(x + 44, -height, 4), new(x + 8, -16, 8),
                        new(x - 18, 47, 14), new(x - 88, depth + 52, 4), new(x - 31, depth, 3),
                        new(x + 76, depth - 93, 2), new(-24, 20, 6), new(-136, 54 + turn, 0));
                    break;
                case Hand.Pendant:
                    Pen(end, new(x + 33, -29, 4), new(x + 55, -height + turn, 5), new(x + 25, -54, 7),
                        new(x - 39, 55, 13), new(-75, depth + 60, 4), new(-42, depth * .62, 3),
                        new(-21, -5, 2), new(x + 50, -36, 6), new(x + reach * .57, 17 + turn, 0));
                    break;
                case Hand.Cut:
                    Pen(end, new(x + 53, -33, 5), new(x + 94, -99, 4), new(x + 61, -depth, 6),
                        new(x + 27, -depth + 12, 9), new(x - 11, 12, 8), new(x - 46, 41, 0));
                    if (reverse)
                        Pen(new(-152, -6, 0), new(-41, -depth - 14, 7), new(x * .74, 32, 3), new(x + reach, -37 + turn, 0));
                    else
                        Pen(new(-151, 35, 0), new(-53, 37, 10), new(x + 42, -51, 4), new(x + reach, turn - 19, 0));
                    break;
                case Hand.Orbit when reverse:
                    Pen(end, new(x + 124, -67, 5), new(x + 52, depth, 4), new(-13, depth * .59, 3),
                        new(-177, depth * .35, 3), new(-162, -height - 43, 4), new(-10, -height - 11, 5),
                        new(38, -height, 4), new(x + 4, -32, 2), new(x + reach, -60 + turn, 0));
                    break;
                case Hand.Orbit:
                    Pen(end, new(x + 165, -90, 5), new(x + 52, -height - 27, 3), new(x * .29, -height - 5, 2),
                        new(-139, -height + 19, 3), new(-211, depth, 4), new(-44, depth * .66, 5),
                        new(21, depth * .53, 5), new(x + 31, turn - 11, 2), new(x + reach, 28 + turn, 0));
                    break;
            }
        }
    }
}
