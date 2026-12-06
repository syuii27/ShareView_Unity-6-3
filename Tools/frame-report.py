"""Per-replay runtime drops, GPU time and drop causes from Oculus telemetry captures.

Usage:
  python Tools/frame-report.py --logs <ObserverLogs dir> --telemetry <json> [<json> ...]
                               [--nvsmi <csv> ...] [--last-steps N]

Every SessionMeta in --logs whose replay lies inside a capture is one round. Rules are in docs/frame-measure.md:
a drop is a compositor frame that shows the same app frame as the one before it. With FrameLog the replay window runs
from its first row to the first showing of its last row's frame, the one before the black last step. Without it the
window starts at the SessionMeta start, moved onto the QueryPerformanceCounter clock by the mean offset that the other
replays' first qpcSec give, and ends at the last step, (sampleCount - 1) step intervals later. endTimeUtc is taken
after the logs are written, so it is not used. Needs at least one replay with FrameLog in the same boot as the captures. Standard library only.
"""
import argparse
import bisect
import csv
import glob
import json
import os
import statistics
from collections import Counter
from datetime import datetime, timezone


def pct(values, p):
    v = sorted(values)
    return v[min(len(v) - 1, int(p * len(v)))] if v else float("nan")


def utc_seconds(text):
    base, _, frac = text.rstrip("Z").partition(".")
    t = datetime.strptime(base, "%Y-%m-%dT%H:%M:%S").replace(tzinfo=timezone.utc).timestamp()
    return t + (float("0." + frac) if frac else 0.0)


def load_telemetry(path):
    with open(path, encoding="utf-8") as f:
        events = json.load(f)["Events"]
    frames, cur = [], None
    for e in events:
        name = e.get("Name")
        if name == "BeginCompositorFrame":
            cur = {}
        elif cur is None:
            continue
        elif "AppFrameIndex" in e:
            cur.update(ai=e["AppFrameIndex"], gpu=e["AppGpuRenderDuration"],
                       begin=e["AppBeginRenderingTime"], end=e["AppEndRenderingTime"])
        elif name == "AtwFrameStats":
            cur["latch"] = e["ActualCpuCompositionBeginSec"]
        elif name == "EndCompositorFrame":
            cur["vs"] = e["VSyncTime"]
            frames.append(cur)
            cur = None
    return frames


def load_framelog(path):
    header, lines = {}, []
    with open(path, encoding="utf-8") as f:
        for line in f:
            if line.startswith("#"):
                for part in line[1:].split():
                    k, _, v = part.partition("=")
                    header[k] = v
            else:
                lines.append(line)
    reader = csv.DictReader(lines)
    if "qpcSec" not in (reader.fieldnames or []):
        return header, []  # written before FrameLog had the QPC clock
    return header, [{k: (float(v) if v else None) for k, v in r.items()} for r in reader]


def load_nvsmi(path):
    out = []
    with open(path, encoding="utf-8") as f:
        for r in list(csv.reader(f))[1:]:
            if len(r) < 6:
                continue
            t = datetime.strptime(r[0].strip(), "%Y/%m/%d %H:%M:%S.%f").timestamp()  # local time
            out.append((t, float(r[1].split()[0]), float(r[2].split()[0]), r[5].strip()))
    return out


def classify(c, i, j, base, period, first, rows_of):
    """Cause of the drop at compositor frame i; c[j] first shows the late app frame."""
    for k in (i - 1, i, i + 1):
        if 0 < k < len(c) and c[k]["vs"] - c[k - 1]["vs"] > 1.5 * period:
            return "compositor"
    late = c[j]
    # A GPU that is over budget or nearly always busy delays the frames after it and makes the CPU wait for it, which
    # would otherwise read as a late submit, so it is checked first. Busy share: app GPU time over the 6 frames
    # before the drop until the late frame shows; editor drops measured at most 0.35, a GPU-bound exe about 0.85.
    k0 = max(1, i - 6)
    busy = sum(c[k]["gpu"] for k in range(k0 + 1, j + 1) if first[c[k]["ai"]] == k) / ((j - k0) * period)
    if late["gpu"] > period or busy > 0.7:
        return "gpu"
    # How much later than usual the late frame was submitted, and how much longer than usual its GPU work took.
    cpu_x = (late["end"] - c[i]["latch"]) - base["slack"]
    gpu_x = late["gpu"] - base["gpu"]
    if max(cpu_x, gpu_x) <= 0:
        return "unexplained"
    if gpu_x >= cpu_x:
        return "gpu"
    rows = rows_of(late["ai"])
    if rows is None:
        return "cpu"
    # A thread is named only if it overran the frame budget in this frame or the one before, which delays this one.
    # FrameTimingManager's main thread time runs from the frame start, so it includes waiting as well as work.
    budget = 1000 * period
    if any((r["cpuMainMs"] or 0) > budget for r in rows):
        return "cpu-main"
    if any((r["cpuRenderMs"] or 0) > budget for r in rows):
        return "cpu-render"
    return "cpu-other"


def frame_offset(c, rows):
    """FrameLog's frame number less the runtime's app frame index, a constant: the app frame of a row is the first
    whose rendering begins after that row's LateUpdate."""
    first = {}
    for i in range(len(c)):
        first.setdefault(c[i]["ai"], i)
    apps = sorted((c[first[a]] for a in first), key=lambda x: x["begin"])
    begins = [a["begin"] for a in apps]
    shift = Counter()
    for r in rows:
        k = bisect.bisect_left(begins, r["qpcSec"])
        if k < len(apps):
            shift[int(r["frame"]) - apps[k]["ai"]] += 1
    return shift.most_common(1)[0][0]


def window_stats(c, w0, w1, period, rows):
    """Drops and their causes for compositor frames whose vsync lies in [w0, w1]."""
    idx = [i for i in range(1, len(c)) if w0 <= c[i]["vs"] <= w1]
    if not idx:
        return None
    first = {}
    for i in range(len(c)):
        first.setdefault(c[i]["ai"], i)
    ontime = [i for i in idx if i >= 2 and c[i]["ai"] != c[i - 1]["ai"] and first[c[i]["ai"]] == i
              and c[i - 1]["ai"] != c[i - 2]["ai"]]
    base = {"slack": statistics.median(c[i]["end"] - c[i]["latch"] for i in ontime),
            "gpu": statistics.median(c[i]["gpu"] for i in ontime)}

    rows_of = lambda ai: None
    if rows:
        offset = frame_offset(c, rows)
        by_frame = {int(r["frame"]): r for r in rows}
        rows_of = lambda ai: ([r for r in (by_frame.get(ai + offset), by_frame.get(ai + offset - 1)) if r]
                              if ai + offset in by_frame else None)

    causes = Counter()
    drops = 0
    for i in idx:
        if c[i]["ai"] != c[i - 1]["ai"]:
            continue
        drops += 1
        j = next((j for j in range(i, len(c)) if c[j]["ai"] != c[i]["ai"]), None)
        causes["unexplained" if j is None else classify(c, i, j, base, period, first, rows_of)] += 1
    gaps = sum(1 for i in idx if c[i]["vs"] - c[i - 1]["vs"] > 1.5 * period)
    gpu = [c[i]["gpu"] * 1000 for i in idx]
    return {"frames": len(idx), "drops": drops, "compositorMissed": gaps, "causes": causes,
            "gpuP50": pct(gpu, 0.5), "gpuP99": pct(gpu, 0.99), "slackMs": base["slack"] * 1000}


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--logs", required=True)
    ap.add_argument("--telemetry", nargs="+", required=True)
    ap.add_argument("--nvsmi", nargs="*", default=[])
    ap.add_argument("--last-steps", type=int, default=0, help="also report the last N replay steps (FrameLog only)")
    a = ap.parse_args()

    captures = [load_telemetry(p) for p in a.telemetry]
    captures = [[f for f in c if "ai" in f and "latch" in f] for c in captures]
    period = statistics.median(c[i]["vs"] - c[i - 1]["vs"] for c in captures for i in range(1, len(c)))
    inside = lambda t0, t1: next((c for c in captures if c and c[0]["vs"] <= t0 and t1 <= c[-1]["vs"]), None)

    sessions = []
    for meta_path in sorted(glob.glob(os.path.join(a.logs, "SessionMeta_*.json"))):
        suffix = os.path.basename(meta_path)[len("SessionMeta_"):-len(".json")]
        with open(meta_path, encoding="utf-8") as f:
            meta = json.load(f)
        log_path = os.path.join(a.logs, "FrameLog_" + suffix + ".csv")
        header, rows = load_framelog(log_path) if os.path.exists(log_path) else ({}, [])
        sessions.append((suffix, meta, header, rows))

    offsets = []
    for _, meta, _, rows in sessions:
        if rows and inside(rows[0]["qpcSec"], rows[-1]["qpcSec"]):
            offsets.append(rows[0]["qpcSec"] - utc_seconds(meta["startTimeUtc"]))
    if not offsets:
        raise SystemExit("No replay with FrameLog lies inside the captures; cannot place the replay windows.")
    offset = statistics.mean(offsets)
    print(f"refresh {1 / period:.2f} Hz; UTC to QPC offset from {len(offsets)} FrameLog replays, "
          f"spread {1000 * (max(offsets) - min(offsets)):.0f} ms")

    nv = [s for p in a.nvsmi for s in load_nvsmi(p)]
    order = ["cpu-main", "cpu-render", "cpu-other", "cpu", "gpu", "compositor", "unexplained"]
    print("round | mask | FrameLog | s | frames | drops | % | compositor missed | app GPU p50/p99 ms | causes")
    for suffix, meta, header, rows in sessions:
        w0 = utc_seconds(meta["startTimeUtc"]) + offset
        w1 = w0 + (meta["sampleCount"] - 1) * meta["frameRateInterval"]
        c = inside(w0, w1)
        if c is None:
            continue
        if rows:
            # With FrameLog the replay runs from its first row, as the mean offset drifts by tens of ms over an hour,
            # to the first showing of its last row's frame: the next frame is the last step's, already black, so
            # repeats from there on are the end. App frame indices start again in another run, so search forward.
            w0 = rows[0]["qpcSec"]
            last_ai = int(rows[-1]["frame"]) - frame_offset(c, rows)
            w1 = c[next(i for i in range(len(c)) if c[i]["vs"] >= w0 and c[i]["ai"] >= last_ai)]["vs"]
        windows = [(suffix, w0, rows)]
        if a.last_steps and rows:
            start = meta["recordedFrameCount"] - a.last_steps * meta["replayFrameStep"]
            r0 = next(r for r in rows if r["shown"] >= start)
            windows.append((f"{suffix} last {a.last_steps}", r0["qpcSec"], [r for r in rows if r["qpcSec"] >= r0["qpcSec"]]))
        for label, start_q, win_rows in windows:
            s = window_stats(c, start_q, w1, period, win_rows)
            if s is None:
                continue
            causes = ", ".join(f"{k} {s['causes'][k]}" for k in order if s["causes"][k])
            print(f"{label} | {meta['maskName']} | {'on' if rows else 'off'} | {w1 - start_q:.1f} | {s['frames']} | "
                  f"{s['drops']} | {100 * s['drops'] / s['frames']:.2f} | {s['compositorMissed']} | "
                  f"{s['gpuP50']:.2f}/{s['gpuP99']:.2f} | {causes}")
            if win_rows:
                main = [r["cpuMainMs"] for r in win_rows if r["cpuMainMs"] is not None]
                late = sum(1 for p, r in zip(win_rows, win_rows[1:]) if r["time"] - p["time"] > 1.5 * period)
                print(f"    FrameLog: late frames {late}, main thread p50/p99/max {pct(main, .5):.1f}/"
                      f"{pct(main, .99):.1f}/{max(main) if main else float('nan'):.1f} ms, usual submit "
                      f"{-s['slackMs']:.1f} ms before latch")
        if header:
            print(f"    header: eyeTexture {header.get('eyeTextureAtBegin', header.get('eyeTexture'))} -> "
                  f"{header.get('atSave', '?')}, "
                  f"frameTimingStats {header.get('frameTimingStats')}, framesPerStep {header.get('framesPerStep')}")
        samples = [x for x in nv if w0 <= x[0] + offset <= w1]
        if samples:
            print(f"    nvidia-smi: util p50/max {pct([x[1] for x in samples], .5):.0f}/{max(x[1] for x in samples):.0f}%, "
                  f"clock {min(x[2] for x in samples):.0f}-{max(x[2] for x in samples):.0f} MHz, "
                  f"pstate {'/'.join(sorted({x[3] for x in samples}))}")


if __name__ == "__main__":
    main()
