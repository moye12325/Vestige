"""Aggregate AutoToneProof measurement runs without exporting input identifiers."""
import argparse
import json
import math
from pathlib import Path
import re
from statistics import median
import sys

SCALES = ("edge2560", "edge3200", "point4", "point8")
VARIANTS = ("Current", "Guarded")


def require(condition):
    if not condition:
        raise ValueError("Inconsistent measurement")


def validate(report):
    require(type(report["Raw"]) is bool and re.fullmatch("[0-9A-F]{64}", report["Digest"]))
    require(type(report["ProcessPeakBytes"]) is int and report["ProcessPeakBytes"] > 0)
    require(isinstance(report["Scales"], dict) and set(report["Scales"]) == set(SCALES))
    frames = {"Preview": report["Preview"], "Full": report["Full"], **report["Scales"]}
    times = [report["GuardMs"]]
    for name, frame in frames.items():
        times.extend((frame["LoadMs"], frame["CompareMs"]))
        for axis in ("Width", "Height"):
            size = frame[axis]
            require(type(size) is int and 0 < size <= report["Full"][axis])
            if name.startswith("point"):
                step = int(name[-1])
                require(size == (report["Full"][axis] + step - 1) // step)
        for variant in VARIANTS:
            counts = frame[variant]
            total = counts["Pixels"]
            require(type(total) is int and total == frame["Width"] * frame["Height"])
            channels = [counts[color] for color in ("Red", "Green", "Blue")]
            require(all(type(c) is int and 0 <= c <= total for c in channels))
            require(counts["OverBudget"] is (max(channels) * 200 > total))
    require(all(type(t) in (float, int) and math.isfinite(t) and t >= 0 for t in times))
    return frames


def distribution(values):
    values = sorted(values)
    return {"median": round(median(values), 6), "p95": round(values[math.ceil(.95 * len(values)) - 1], 6)}


def rate(counts):
    return 100 * max(counts[color] for color in ("Red", "Green", "Blue")) / counts["Pixels"]


def compare(frames, variant):
    reference = [row["Full"][variant] for row in frames]
    result = {"overFull": sum(v["OverBudget"] for v in reference)}
    for name in ("Preview", *SCALES):
        missed = false_alarm = 0
        errors = []
        for row, full in zip(frames, reference):
            estimate = row[name][variant]
            missed += full["OverBudget"] and not estimate["OverBudget"]
            false_alarm += estimate["OverBudget"] and not full["OverBudget"]
            errors.append(abs(rate(estimate) - rate(full)))
        result[name] = {"missed": missed, "falseAlarm": false_alarm, "maxAbsPP": round(max(errors), 6),
                        "absPP": distribution(errors)}
    return result


def timings(frames):
    results = {}
    for name in ("Preview", *SCALES, "Full"):
        # Only point samples depend on having already decoded the full frame.
        results[name] = distribution(row[name]["LoadMs"] + row[name]["CompareMs"] +
                                     (row["Full"]["LoadMs"] if name.startswith("point") else 0)
                                     for row in frames)
    return results


def read_batch(root, expected):
    folder = root / "private"
    paths = list(folder.glob("*.json"))
    require(expected > 0 and len(paths) == expected)
    require({p.name for p in paths} == {f"{n:03}.json" for n in range(1, expected + 1)})
    reports = [json.loads(p.read_text(encoding="utf-8")) for p in paths]
    require(len({r["Digest"] for r in reports}) == expected)
    return reports


def summarize(root, expected):
    reports = read_batch(root, expected)
    groups = {"raw": [], "other": []}
    for report in reports:
        frames = validate(report)
        groups["raw" if report["Raw"] else "other"].append(frames)
    result = {"peakMiB": round(max(r["ProcessPeakBytes"] for r in reports) / 2**20, 2)}
    for group, frames in groups.items():
        if frames:
            result[group] = {"count": len(frames), "timingsMs": timings(frames),
                             **{variant: compare(frames, variant) for variant in VARIANTS}}
    return result


def validate_risk(row, baseline):
    d2 = row["D2"]
    exposure = d2["Exposure"]
    require(type(exposure) is int and type(baseline["GuardExposure"]) is int and exposure == baseline["GuardExposure"])
    require(d2["Detail"]["Clipping"] == baseline["Full"]["Guarded"])
    trigger = exposure > 0 and rate(baseline["Preview"]["Guarded"]) >= .25
    require(row["Triggered"] is trigger)
    seen = {exposure: d2}
    # The first fallback step must agree with the fixed D2 result at that scale.
    for name, frame in (("Larger", baseline["Scales"]["edge2560"]),
                        ("Point", baseline["Scales"]["point4"]), ("Full", baseline["Full"])):
        trial = row[name]
        ms = row[name + "Ms"]
        if name != "Full" and not trigger:
            require(trial == d2 and ms is None)
        else:
            require(type(ms) in (int, float) and math.isfinite(ms) and ms >= 0)
        ev = trial["Exposure"]
        require(type(ev) is int and (ev == exposure or
                (0 <= ev < exposure and (ev == 0 or (exposure - ev) % 10 == 0))))
        should_reduce = (name == "Full" or trigger) and exposure > 0 and frame["Guarded"]["OverBudget"]
        require((ev < exposure) == should_reduce)
        if name == "Full" and ev > 0:
            require(not trial["Detail"]["Clipping"]["OverBudget"])
        require(seen.setdefault(ev, trial) == trial)
    for trial in seen.values():
        detail = trial["Detail"]
        delta = detail["MeanLumaChange"]
        require(type(delta) in (int, float) and math.isfinite(delta) and abs(delta) <= 255)
        clips = detail["Clipping"]
        total = clips["Pixels"]
        require(type(total) is int and total == baseline["Full"]["Guarded"]["Pixels"])
        counts = [clips[channel] for channel in ("Red", "Green", "Blue")]
        require(all(type(c) is int and 0 <= c <= total for c in counts))
        require(clips["OverBudget"] is (max(counts) * 200 > total))


def risks(root, expected, risk_root, risk_count):
    baseline = read_batch(root, expected)
    for row in baseline:
        validate(row)
    by_digest = {r["Digest"]: r for r in baseline if not r["Raw"]}
    trials = read_batch(risk_root, risk_count)
    require(set(by_digest) == {r["Digest"] for r in trials})
    for row in trials:
        validate_risk(row, by_digest[row["Digest"]])
    active = [r for r in trials if r["Triggered"]]
    result = {"count": len(trials), "triggered": len(active)}
    for key in ("D2", "Larger", "Point", "Full"):
        drops = [r["D2"]["Detail"]["MeanLumaChange"] - r[key]["Detail"]["MeanLumaChange"]
                 for r in trials if r["D2"]["Exposure"] != r[key]["Exposure"]]
        result[key] = {
            "changed": len(drops),
            "overFull": sum(r[key]["Detail"]["Clipping"]["OverBudget"] for r in trials),
            "differentFromFull": sum(r[key]["Exposure"] != r["Full"]["Exposure"] for r in trials),
            "lumaDrop": distribution(drops) if drops else None,
            "triggeredMs": distribution(r[key + "Ms"] for r in active) if active and key != "D2" else None,
        }
    return result


def validate_shoulder(row, baseline=None):
    require(type(row["Triggered"]) is bool and re.fullmatch("[0-9A-F]{64}", row["Digest"]))
    if baseline is not None:
        for key in ("Triggered", "D2", "Point"):
            require(row[key] == baseline[key])
    d2 = row["D2"]["Detail"]
    require(all(type(row[key]["Exposure"]) is int for key in ("Point", "D2")))
    changed = row["Point"]["Exposure"] < row["D2"]["Exposure"]
    ms = row["ShoulderMs"]
    impact = row["Impact"]
    detail = row["Shoulder"]
    if changed:
        require(row["Triggered"] is True and type(ms) in (int, float) and math.isfinite(ms) and ms >= 0)
    else:
        require(row["D2"] == row["Point"] and ms is None and detail == d2)
    total = d2["Clipping"]["Pixels"]
    require(type(total) is int and total > 0)
    for trial in (d2, row["Point"]["Detail"], detail):
        clips = trial["Clipping"]
        require(type(clips["Pixels"]) is int and clips["Pixels"] == total)
        counts = [clips[c] for c in ("Red", "Green", "Blue")]
        require(all(type(c) is int and 0 <= c <= total for c in counts))
        require(clips["OverBudget"] is (max(counts) * 200 > total))
        positions = trial["NewPositions"]
        require(type(positions) is int and max(counts) <= positions <= min(total, sum(counts)))
        pairs, flat = trial["StrongPairs"], trial["FlattenedPairs"]
        require(type(pairs) is int and type(flat) is int and 0 <= flat <= pairs <= max(0, positions - 1))
    strong = impact["StrongPairs"]
    require(type(strong) is int and 0 <= strong < total and strong == d2["StrongPairs"])
    require(impact["D2Flat"] == d2["FlattenedPairs"])
    require(all(type(impact[key]) is int and 0 <= impact[key] <= strong
                for key in ("D2Flat", "PointFlat", "ShoulderFlat")))
    if not changed:
        require(impact["D2Flat"] == impact["PointFlat"] == impact["ShoulderFlat"])
    region_total = 0
    for name in ("Dark", "Middle", "Bright"):
        region = impact[name]
        pixels = region["Pixels"]
        require(type(pixels) is int and 0 <= pixels <= total)
        region_total += pixels
        for key in ("Point", "Shoulder"):
            delta = region[key]
            if not pixels:
                require(delta is None)
            else:
                require(type(delta) in (int, float) and math.isfinite(delta) and abs(delta) <= 255)
                require(changed or delta == 0)
    require(region_total <= total - d2["NewPositions"])
    return changed


def shoulders(risk_root, expected, shoulder_root):
    baseline = {r["Digest"]: r for r in read_batch(risk_root, expected)}
    trials = read_batch(shoulder_root, expected)
    require(all(re.fullmatch("[0-9A-F]{64}", digest) for digest in baseline))
    require(set(baseline) == {r["Digest"] for r in trials})
    changed = [r for r in trials if validate_shoulder(r, baseline[r["Digest"]])]
    regions = {}
    for name in ("Dark", "Middle", "Bright"):
        rows = [r["Impact"][name] for r in changed if r["Impact"][name]["Pixels"]]
        regions[name] = {"count": len(rows), **{key: distribution([r[key] for r in rows]) if rows else None
                                                for key in ("Point", "Shoulder")}}
    return {"count": len(trials), "triggered": sum(r["Triggered"] for r in trials), "changed": len(changed),
            "overFull": {**{key: sum(r[key]["Detail"]["Clipping"]["OverBudget"] for r in trials)
                            for key in ("D2", "Point")},
                         "Shoulder": sum(r["Shoulder"]["Clipping"]["OverBudget"] for r in trials)},
            "fixedPairs": {key: sum(r["Impact"][key] for r in changed)
                           for key in ("StrongPairs", "D2Flat", "PointFlat", "ShoulderFlat")},
            "pairComparisonToPoint": {"better": sum(r["Impact"]["ShoulderFlat"] < r["Impact"]["PointFlat"] for r in changed),
                                      "worse": sum(r["Impact"]["ShoulderFlat"] > r["Impact"]["PointFlat"] for r in changed)},
            "regions": regions, "shoulderMs": distribution([r["ShoulderMs"] for r in changed]) if changed else None}


PAIR_FIELDS = ("PointOnlyFlat", "ShoulderOnlyFlat", "BothFlat", "NeitherFlat",
               "ShoulderFlatBeforeQuantization", "StillLostBeforeQuantization")
COLOR_FIELDS = ("Changed", "LowChroma", "HueCompared", "BaselineHueOff", "ShoulderHueOff",
                "SaturatedCompared", "SaturatedBaselineHueOff", "SaturatedShoulderHueOff",
                "BaselineSaturationOff", "ShoulderSaturationOff", "HueOver5",
                "SaturationDownOver5", "SaturationUpOver5")


def validate_audit(row):
    audit, impact = row["Audit"], row["Impact"]
    pixels = row["Shoulder"]["Clipping"]["Pixels"]
    seen = set()
    for pair in audit["Pairs"]:
        key = pair["AlreadyClipped"], pair["SharedChannels"], pair["MinLuma"]
        require(type(key[0]) is bool and type(key[1]) is int and key[1] in (1, 2, 3))
        require(type(key[2]) is int and key[2] in (0, 192, 224) and key not in seen)
        seen.add(key)
        require(all(type(pair[k]) is int and pair[k] >= 0 for k in PAIR_FIELDS))
        require(pair["StillLostBeforeQuantization"] <= pair["ShoulderFlatBeforeQuantization"] <= pair["ShoulderOnlyFlat"])
    counts = {k: sum(p[k] for p in audit["Pairs"]) for k in PAIR_FIELDS}
    require(sum(counts[k] for k in PAIR_FIELDS[:4]) == impact["StrongPairs"])
    for name in ("Point", "Shoulder"):
        require(counts[name + "OnlyFlat"] + counts["BothFlat"] == impact[name + "Flat"])
    require(all(type(audit[k]) is int for k in ("WhiteDimmed", "SourceWhite", "WhiteDropScaled")))
    require(0 <= audit["WhiteDimmed"] <= audit["SourceWhite"] <= pixels)
    require(audit["WhiteDimmed"] <= audit["WhiteDropScaled"] <= 2550000 * audit["WhiteDimmed"])
    for name in ("AtCeiling", "BelowCeiling"):
        c = audit[name]
        require(all(type(c[k]) is int and 0 <= c[k] <= c["Changed"] for k in COLOR_FIELDS))
        valid = c["Changed"] - c["LowChroma"]
        require(c["HueOver5"] <= valid and c["SaturatedCompared"] <= c["HueCompared"] <= valid)
        for variant in ("BaselineHueOff", "ShoulderHueOff"):
            require(c["Saturated" + variant] <= min(c["SaturatedCompared"], c[variant]) and c[variant] <= c["HueCompared"])
        require(c["SaturationDownOver5"] + c["SaturationUpOver5"] <= c["Changed"])
        for field, limit in (("MaxHue", 180), ("MaxSaturationDelta", 100)):
            require(type(c[field]) in (int, float) and 0 <= c[field] <= limit)
    require(audit["AtCeiling"]["Changed"] + audit["BelowCeiling"]["Changed"] <= pixels)


def pair_summary(rows):
    pairs = [p for r in rows for p in r["Audit"]["Pairs"]]
    result = {k: sum(p[k] for p in pairs) for k in PAIR_FIELDS}
    result["frames"] = len(rows)
    for name, bands in (("MinLuma", (0, 192, 224)), ("SharedChannels", (1, 2, 3)), ("AlreadyClipped", (False, True))):
        result["lossesBy" + name] = {v: sum(p["ShoulderOnlyFlat"] for p in pairs if p[name] == v) for v in bands}
    return result


def audits(root, expected, audit_root):
    # Re-run only the subset where the frozen D4 curve was actually applied.
    baseline = {r["Digest"]: r for r in read_batch(root, expected) if validate_shoulder(r)}
    rows = read_batch(audit_root, len(baseline))
    require(set(baseline) == {r["Digest"] for r in rows})
    groups = {key: [] for key in ("better", "worse", "tie")}
    for row in rows:
        prior = baseline[row["Digest"]]
        require(validate_shoulder(row, prior) and row["Shoulder"] == prior["Shoulder"] and row["Impact"] == prior["Impact"])
        validate_audit(row)
        delta = row["Impact"]["ShoulderFlat"] - row["Impact"]["PointFlat"]
        groups["better" if delta < 0 else "worse" if delta > 0 else "tie"].append(row)
    result = {name: pair_summary(group) for name, group in groups.items()}
    for name in ("BelowCeiling", "AtCeiling"):
        colors = [row["Audit"][name] for row in rows]
        result[name] = {key: sum(c[key] for c in colors) for key in COLOR_FIELDS}
        for key in ("MaxHue", "MaxSaturationDelta"):
            result[name][key] = max(c[key] for c in colors)
    for field in ("SourceWhite", "WhiteDimmed"):
        result[field] = sum(row["Audit"][field] for row in rows)
    drop = sum(row["Audit"]["WhiteDropScaled"] for row in rows)
    result["meanWhiteDrop"] = drop / (10000 * result["SourceWhite"]) if result["SourceWhite"] else None
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path, help="local run directory containing private/*.json")
    parser.add_argument("expected", type=int, help="number of input files, not pairs")
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument("--risk", nargs=2, metavar=("RISK_ROOT", "JPEG_COUNT"),
                        help="compare a --risk run with the same --scales inputs (excluding RAW)")
    modes.add_argument("--shoulder", type=Path, metavar="SHOULDER_ROOT",
                       help="compare a --shoulder run with the same JPEG --risk inputs in ROOT")
    modes.add_argument("--audit", type=Path, metavar="AUDIT_ROOT",
                       help="verify a --shoulder rerun of all changed JPEGs against the earlier --shoulder batch")
    args = parser.parse_args()
    try:
        if args.risk:
            report = risks(args.root, args.expected, Path(args.risk[0]), int(args.risk[1]))
        elif args.shoulder:
            report = shoulders(args.root, args.expected, args.shoulder)
        elif args.audit:
            report = audits(args.root, args.expected, args.audit)
        else:
            report = summarize(args.root, args.expected)
        print(json.dumps(report, indent=2))
    except (OSError, ValueError, KeyError, TypeError, OverflowError):
        sys.exit("Invalid or incomplete measurement run; verify mode, count and unique inputs.")
