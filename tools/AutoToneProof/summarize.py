"""Aggregate one successful AutoToneProof --scales run, without exporting input identifiers."""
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


def summarize(root, expected):
    folder = root / "private"
    paths = list(folder.glob("*.json"))
    require(expected > 0 and len(paths) == expected)
    require({p.name for p in paths} == {f"{n:03}.json" for n in range(1, expected + 1)})
    reports = [json.loads(p.read_text(encoding="utf-8")) for p in paths]
    groups = {"raw": [], "other": []}
    for report in reports:
        frames = validate(report)
        groups["raw" if report["Raw"] else "other"].append(frames)
    require(len({r["Digest"] for r in reports}) == expected)
    result = {"peakMiB": round(max(r["ProcessPeakBytes"] for r in reports) / 2**20, 2)}
    for group, frames in groups.items():
        if frames:
            result[group] = {"count": len(frames), "timingsMs": timings(frames),
                             **{variant: compare(frames, variant) for variant in VARIANTS}}
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path, help="local run directory containing private/*.json")
    parser.add_argument("expected", type=int, help="number of input files, not pairs")
    args = parser.parse_args()
    try:
        print(json.dumps(summarize(args.root, args.expected), indent=2))
    except (OSError, ValueError, KeyError, TypeError, OverflowError):
        sys.exit("Invalid or incomplete --scales run; verify mode, count and unique inputs.")
