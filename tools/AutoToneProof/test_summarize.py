"""Run directly with python -B test_summarize.py. No photos required."""
import json
from pathlib import Path
import tempfile
import unittest

import summarize


def measurement(index, preview, full, raw=False):
    def frame(size, clipped):
        pixels = size * size
        count = dict(Red=clipped, Green=0, Blue=clipped, Pixels=pixels, OverBudget=clipped * 200 > pixels)
        clear = dict(Red=0, Green=0, Blue=0, Pixels=pixels, OverBudget=False)
        return dict(Width=size, Height=size, Current=count, Guarded=clear, LoadMs=2, CompareMs=3)

    return dict(Raw=raw, Digest=f"{index:064X}", Preview=frame(100, preview), Full=frame(100, full),
                ProcessPeakBytes=1048576 * index, GuardMs=1,
                Scales=dict(edge2560=frame(100, full), edge3200=frame(100, full),
                            point4=frame(25, 0), point8=frame(13, 0)))


class SummaryTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        (self.root / "private").mkdir()

    def write(self, n, report):
        (self.root / "private" / f"{n:03}.json").write_text(json.dumps(report), encoding="utf-8")

    def test_separates_all_four_cases_formats_and_settings_and_accounts_for_decode(self):
        for n, (preview, full) in enumerate([(50, 51), (51, 50), (100, 200), (0, 0), (0, 100)], 1):
            self.write(n, measurement(n, preview, full, raw=n == 5))
        result = summarize.summarize(self.root, 5)
        self.assertNotIn(f"{1:064X}", json.dumps(result))
        self.assertNotIn(self.root.name, json.dumps(result))
        self.assertEqual(5, result["peakMiB"])
        jpeg = result["other"]["Current"]
        self.assertEqual(2, jpeg["overFull"])
        self.assertEqual(1, jpeg["Preview"]["missed"])
        self.assertEqual(1, jpeg["Preview"]["falseAlarm"])
        self.assertAlmostEqual(1.0, jpeg["Preview"]["maxAbsPP"])
        self.assertEqual(0, jpeg["edge3200"]["missed"])
        self.assertEqual(0, result["other"]["Guarded"]["overFull"])
        self.assertEqual(1, result["raw"]["Current"]["Preview"]["missed"])
        timings = result["other"]["timingsMs"]
        self.assertEqual(7, timings["point4"]["median"])
        self.assertEqual(5, timings["edge2560"]["p95"])

    def test_rejects_missing_duplicate_or_nonconsecutive_inputs(self):
        self.write(1, measurement(1, 0, 0))
        self.write(3, measurement(2, 0, 0))
        with self.assertRaises(ValueError):
            summarize.summarize(self.root, 2)
        with self.assertRaises(ValueError):
            summarize.summarize(self.root, 3)
        self.write(2, measurement(1, 0, 0))
        with self.assertRaises(ValueError):
            summarize.summarize(self.root, 3)

    def test_rejects_invalid_measurements(self):
        for key, value in [("Pixels", 9999), ("Red", -1), ("Blue", 10001), ("OverBudget", True)]:
            bad = measurement(1, 0, 0)
            bad["Preview"]["Current"][key] = value
            self.write(1, bad)
            with self.subTest(key=key), self.assertRaises(ValueError):
                summarize.summarize(self.root, 1)

    def test_rejects_mixed_modes_and_bad_timings(self):
        self.write(1, measurement(1, 0, 0))
        bad = measurement(2, 0, 0)
        bad["Scales"] = None
        self.write(2, bad)
        with self.assertRaises(ValueError):
            summarize.summarize(self.root, 2)
        bad = measurement(2, 0, 0)
        bad["Full"]["CompareMs"] = float("nan")
        self.write(2, bad)
        with self.assertRaises(ValueError):
            summarize.summarize(self.root, 2)


if __name__ == "__main__":
    unittest.main()
