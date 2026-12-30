using Vestige.Proof;

namespace Vestige.Tests;

public sealed partial class ToneContinuityTests
{
    private sealed class NewColorErrors
    {
        public int Hue { get; private set; }
        public int Saturation { get; private set; }

        // Never offset a new error on one sample with a recovery on another.
        public void Measure(Pixel input, Pixel before, Pixel after)
        {
            var c = new ColorCounts();
            Compare(c, input, before, after);
            if (c.ShoulderHueOff > c.BaselineHueOff) Hue++;
            if (c.ShoulderSaturationOff > c.BaselineSaturationOff) Saturation++;
        }
    }

    // A11: bypass controls independently. Neither the reference nor the cap is
    // recomputed to favor an ablation. These are diagnoses, not render options.
    [TestMethod]
    [DataRow(false, false, 0)]
    [DataRow(true, false, 65)]
    [DataRow(false, true, 26)]
    [DataRow(true, true, 147)]
    public void ColorControlBypassesTradeHighlightFailuresForADarkError(
        bool bypassSaturation, bool bypassVibrance, int expectedUnlimitedErrors)
    {
        bool bypass = bypassSaturation || bypassVibrance;
        int row = 0, points = 0, rejected = 0, recovered = 0, added = 0, impossible = 0;
        int originalRejected = 0, greenConflicts = 0;
        var unlimited = new NewColorErrors();
        var limited = new NewColorErrors();
        foreach (var edit in DiagnosticCases())
        {
            row++;
            var original = Prepare(edit);
            var budget = new Budget(edit);
            var variant = new Budget(edit with
            {
                Saturation = bypassSaturation ? 0 : edit.Saturation,
                Vibrance = bypassVibrance ? 0 : edit.Vibrance
            });
            Assert.IsGreaterThanOrEqualTo(8, edit.Exposure);
            for (int n = 160; n <= 255; n++)
            {
                var gray = new Pixel((byte)n, (byte)n, (byte)n);
                Assert.AreEqual(original(gray), variant.Map8(gray, false), $"row={row} {n}");
                Assert.AreEqual(budget.Map8(gray), variant.Map8(gray), $"row={row} {n}");
            }

            foreach (var input in LampInputs(row <= 12))
            {
                points++;
                var before = original(input);
                var raw = BeforeLimit(variant, input);
                var output = Budget.Display(Budget.Attenuate(raw, budget.Limit(input.Peak), 1));
                var prior = budget.Map8(input);
                if (!bypass) Assert.AreEqual(prior, output);
                bool Accept(Pixel p) => RetainsColor(input, before, p);
                bool wasRejected = !Accept(prior);
                if (wasRejected) originalRejected++;
                if (!Accept(output))
                {
                    rejected++;
                    if (!wasRejected)
                    {
                        added++;
                        Assert.AreEqual((8, new Pixel(18, 34, 58)), (row, input));
                        Assert.AreEqual(new Pixel(35, 61, 99), before);
                        Assert.AreEqual(before, prior);
                        Assert.AreEqual(raw, Budget.Attenuate(raw, budget.Limit(input.Peak), 1));
                        byte blue = (byte)(bypassSaturation && bypassVibrance ? 98 : 99);
                        Assert.AreEqual(new Pixel(36, 61, blue), output);
                        Assert.IsGreaterThan(5d, Saturation(input) - Saturation(output));
                        Console.WriteLine($"A11 new row={row} input={input} before={before} A8={prior} after={output}");
                    }
                    // Every accepted fixed cap already witnesses a non-empty set.
                    if (!Plateaus(raw).Any(p => Accept(p.Output))) impossible++;
                }
                else if (wasRejected) recovered++;

                unlimited.Measure(input, before, Budget.Display(raw));
                limited.Measure(input, before, output);
                if (row is 2 or 15 && input == new Pixel(64, 240, 160))
                {
                    var gray = new NeutralRange(edit);
                    var neutral = Permitted(BeforeLimit(variant, new(240, 240, 240)), p => gray.Allows(240, p.R));
                    bool conflict = Intersect(neutral, Permitted(raw, Accept)).Count == 0;
                    Console.WriteLine($"A11 row={row} green={before}->{output} conflict={conflict}");
                    Assert.AreEqual(row == 2 && !bypass, conflict);
                    if (conflict) greenConflicts++;
                }
            }
        }
        Console.WriteLine($"A11 bypass S={bypassSaturation} V={bypassVibrance} raw {unlimited.Hue}/{unlimited.Saturation} cap {limited.Hue}/{limited.Saturation} " +
            $"rejected={rejected} recovered={recovered} added={added} impossible={impossible} green={greenConflicts}");
        Assert.AreEqual((15, 867, 46), (row, points, originalRejected));
        Assert.AreEqual(originalRejected - recovered + added, rejected);
        Assert.AreEqual((0, expectedUnlimitedErrors), (unlimited.Hue, unlimited.Saturation));
        Assert.AreEqual((0, bypass ? 1 : 46), (limited.Hue, limited.Saturation));
        Assert.AreEqual(bypass ? (46, 1, 0, 0) : (0, 0, 39, 1), (recovered, added, impossible, greenConflicts));
    }
}
