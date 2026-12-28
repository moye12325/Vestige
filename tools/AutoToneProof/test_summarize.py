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

    def test_risk_join_uses_digests_not_order_and_outputs_only_aggregates(self):
        risk = self.root / "risk"
        (risk / "private").mkdir(parents=True)
        for n in (1, 2):
            baseline = measurement(n, 0, 0)
            baseline["GuardExposure"] = 30
            if n == 1:
                baseline["Preview"]["Guarded"]["Green"] = 25
                baseline["Full"]["Guarded"].update(Green=65, OverBudget=True)
                baseline["Scales"]["point4"]["Guarded"].update(Green=4, OverBudget=True)
            self.write(n, baseline)
            d2 = dict(Exposure=30, Detail=dict(Clipping=baseline["Full"]["Guarded"], MeanLumaChange=10))
            point = dict(Exposure=20, Detail=dict(Clipping=measurement(n, 0, 0)["Full"]["Guarded"], MeanLumaChange=7))
            trial = dict(Digest=baseline["Digest"], Triggered=n == 1, D2=d2, Point=point if n == 1 else d2,
                         Full=point if n == 1 else d2, Larger=d2, FullMs=500,
                         PointMs=200 if n == 1 else None, LargerMs=100 if n == 1 else None)
            (risk / "private" / f"{3-n:03}.json").write_text(json.dumps(trial), encoding="utf-8")
        self.write(3, measurement(3, 0, 0, raw=True))
        summary = summarize.risks(self.root, 3, risk, 2)
        self.assertNotIn(baseline["Digest"], json.dumps(summary))
        self.assertEqual(1, summary["triggered"])
        self.assertEqual(0, summary["Point"]["overFull"])
        self.assertEqual(1, summary["Point"]["changed"])
        self.assertEqual(3, summary["Point"]["lumaDrop"]["median"])
        self.assertEqual(1, summary["Larger"]["overFull"])
        self.assertEqual(1, summary["Larger"]["differentFromFull"])
        self.assertIsNone(summary["Larger"]["lumaDrop"])
        for changes in ({"GuardExposure": 40}, {"Digest": "A" * 64}, {"Raw": True}):
            self.write(2, {**baseline, **changes})
            with self.assertRaises(ValueError):
                summarize.risks(self.root, 3, risk, 2)

    def test_risk_rejects_unjustified_or_inconsistent_fallback(self):
        baseline = measurement(1, 0, 0)
        baseline["GuardExposure"] = 30
        d2 = dict(Exposure=30, Detail=dict(Clipping=baseline["Full"]["Guarded"], MeanLumaChange=5))
        row = dict(Triggered=False, D2=d2, Point=d2, Full=d2, Larger=d2, FullMs=500, PointMs=None, LargerMs=None)
        for changes in (dict(Full={**d2, "Exposure": 20}), dict(Triggered=True), dict(PointMs=0),
                        dict(FullMs=None), dict(Full={**d2, "Detail": {**d2["Detail"], "MeanLumaChange": 6}})):
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                summarize.validate_risk({**row, **changes}, baseline)
        baseline["Preview"]["Guarded"]["Green"] = 25
        baseline["Scales"]["point4"]["Guarded"].update(Green=4, OverBudget=True)
        with self.assertRaises(ValueError):
            summarize.validate_risk({**row, "Triggered": True, "PointMs": 100, "LargerMs": 50}, baseline)

    def shoulder_trial(self, n, changed):
        frame = measurement(n, 0, 0)
        clear = frame["Full"]["Guarded"]
        detail = dict(Clipping=dict(clear, Red=65, OverBudget=True), NewPositions=65, StrongPairs=10,
                      FlattenedPairs=7)
        d2 = dict(Exposure=30, Detail=detail)
        adjusted = dict(Clipping=clear, NewPositions=0, StrongPairs=0, FlattenedPairs=0)
        point = dict(Exposure=20, Detail=adjusted) if changed else d2
        baseline = dict(Digest=frame["Digest"], Triggered=True, D2=d2, Point=point)
        self.write(n, baseline)
        empty = dict(Pixels=0, Point=None, Shoulder=None)
        impact = dict(StrongPairs=10, D2Flat=7, PointFlat=0 if changed else 7, ShoulderFlat=2 if changed else 7,
                      Dark=empty, Middle=dict(Pixels=500, Point=4 if changed else 0, Shoulder=0), Bright=empty)
        return dict(baseline, Impact=impact, Shoulder=adjusted if changed else detail,
                    ShoulderMs=12 if changed else None)

    def test_shoulder_pairs_are_fixed_to_d2_and_regions_exclude_unchanged_frames(self):
        trial = self.root / "trial"
        (trial / "private").mkdir(parents=True)
        for n in (1, 2):
            row = self.shoulder_trial(n, n == 1)
            (trial / "private" / f"{3-n:03}.json").write_text(json.dumps(row), encoding="utf-8")
        result = summarize.shoulders(self.root, 2, trial)
        self.assertNotIn(row["Digest"], json.dumps(result))
        self.assertEqual(1, result["changed"])
        self.assertEqual(10, result["fixedPairs"]["StrongPairs"])
        self.assertEqual(1, result["pairComparisonToPoint"]["worse"])
        self.assertEqual(4, result["regions"]["Middle"]["Point"]["median"])
        self.assertIsNone(result["regions"]["Dark"]["Point"])

    def test_shoulder_rejects_drift_invalid_counts_and_changes_without_rollback(self):
        row = self.shoulder_trial(1, True)
        for changes in (dict(Triggered=1), dict(Point=row["D2"]), dict(ShoulderMs=None),
                        dict(Impact=dict(row["Impact"], ShoulderFlat=11)),
                        dict(Impact=dict(row["Impact"], D2Flat=6)),
                        dict(Impact=dict(row["Impact"], Bright=dict(Pixels=0, Point=2, Shoulder=0))),
                        dict(Shoulder=dict(row["Shoulder"], Clipping=row["D2"]["Detail"]["Clipping"]))):
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                summarize.validate_shoulder(dict(row, **changes), row)
        same = self.shoulder_trial(2, False)
        with self.assertRaises(ValueError):
            summarize.validate_shoulder(dict(same, Impact=row["Impact"]), same)

    def test_audit_reconciles_changed_subset_without_exporting_identifiers(self):
        baseline = self.shoulder_trial(1, True)
        self.write(1, baseline)
        self.write(2, self.shoulder_trial(2, False))
        folder = self.root / "audit"
        (folder / "private").mkdir(parents=True)
        report = folder / "private" / "001.json"
        pair = dict(AlreadyClipped=False, SharedChannels=1, MinLuma=224, PointOnlyFlat=0,
                    ShoulderOnlyFlat=2, BothFlat=0, NeitherFlat=8, StillLostBeforeQuantization=1,
                    ShoulderFlatBeforeQuantization=1)
        colors = dict(Changed=25, LowChroma=6, HueCompared=16, BaselineHueOff=4, ShoulderHueOff=0,
                      SaturatedCompared=9, SaturatedBaselineHueOff=3, SaturatedShoulderHueOff=0,
                      BaselineSaturationOff=1, ShoulderSaturationOff=0, MaxHue=11, HueOver5=5,
                      MaxSaturationDelta=6, SaturationDownOver5=0, SaturationUpOver5=2)
        audit = dict(Pairs=[pair], SourceWhite=2, WhiteDimmed=2, WhiteDropScaled=30000,
                     AtCeiling=colors, BelowCeiling=colors, PrivateName="not-for-output")
        row = dict(baseline, Audit=audit)
        report.write_text(json.dumps(row), encoding="utf-8")
        result = summarize.audits(self.root, 2, folder)
        self.assertEqual(2, result["worse"]["ShoulderOnlyFlat"])
        self.assertEqual(1.5, result["meanWhiteDrop"])
        self.assertNotIn("not-for-output", json.dumps(result))
        self.assertNotIn(row["Digest"], json.dumps(result))
        for change in (dict(Digest="A" * 64), dict(Impact=dict(row["Impact"], ShoulderFlat=1)),
                       dict(Audit=dict(audit, Pairs=[dict(pair, NeitherFlat=9)])),
                       dict(Audit=dict(audit, WhiteDimmed=3)),
                       dict(Audit=dict(audit, AtCeiling=dict(colors, HueCompared=20))),
                       dict(Audit=dict(audit, AtCeiling=dict(colors, MaxHue=float("nan"))))):
            report.write_text(json.dumps(dict(row, **change)), encoding="utf-8")
            with self.subTest(change=change), self.assertRaises(ValueError):
                summarize.audits(self.root, 2, folder)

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
