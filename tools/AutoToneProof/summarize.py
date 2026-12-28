"""Aggregate AutoToneProof --scales and optional --risk runs without exporting input identifiers."""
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


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path, help="local run directory containing private/*.json")
    parser.add_argument("expected", type=int, help="number of input files, not pairs")
    parser.add_argument("--risk", nargs=2, metavar=("RISK_ROOT", "JPEG_COUNT"),
                        help="compare a --risk run with the same --scales inputs (excluding RAW)")
    args = parser.parse_args()
    try:
        report = (risks(args.root, args.expected, Path(args.risk[0]), int(args.risk[1]))
                  if args.risk else summarize(args.root, args.expected))
        print(json.dumps(report, indent=2))
    except (OSError, ValueError, KeyError, TypeError, OverflowError):
        sys.exit("Invalid or incomplete measurement run; verify mode, count and unique inputs.")
