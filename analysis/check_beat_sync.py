#!/usr/bin/env python3
"""
Audit beat-to-beat timing, dropouts, double-beats, phase prediction error, and Polar H10
RR signal quality from recorded VR Heartbeat Study sessions.

Usage:
    python3 analysis/check_beat_sync.py [SESSION_DIR_OR_STUDY_DATA_DIR]
"""

import argparse
import collections
import csv
import json
import math
import statistics
import sys
from pathlib import Path
from typing import Dict, List, Optional


def resolve_session_dir(target: Path) -> Optional[Path]:
    if (target / "feedback_events.csv").exists():
        return target
    if not target.exists() or not target.is_dir():
        return None
    candidates = sorted(
        (p for p in target.iterdir() if p.is_dir() and not p.name.startswith("_") and (p / "feedback_events.csv").exists()),
        key=lambda p: p.stat().st_mtime,
        reverse=True,
    )
    return candidates[0] if candidates else None


def percentile(sorted_vals: List[float], pct: float) -> float:
    if not sorted_vals:
        return 0.0
    idx = min(len(sorted_vals) - 1, max(0, int(math.floor(len(sorted_vals) * pct))))
    return sorted_vals[idx]


def audit_session(session_dir: Path) -> int:
    events_path = session_dir / "feedback_events.csv"
    rr_path = session_dir / "rr_intervals_raw.csv"
    meta_path = session_dir / "session_metadata.json"

    if not events_path.exists():
        print(f"[ERROR] feedback_events.csv not found in {session_dir}", file=sys.stderr)
        return 1

    meta = {}
    if meta_path.exists():
        with meta_path.open("r", encoding="utf-8-sig") as mf:
            meta = json.load(mf)

    with events_path.open("r", encoding="utf-8-sig", newline="") as ef:
        event_rows = list(csv.DictReader(ef))

    rr_rows: List[Dict[str, str]] = []
    if rr_path.exists():
        with rr_path.open("r", encoding="utf-8-sig", newline="") as rf:
            rr_rows = list(csv.DictReader(rf))

    print(f"=== Polar H10 Beat Sync Audit: {session_dir.name} ===")
    if meta:
        print(
            f"Participant={meta.get('participant_id', '?')} | Mode={meta.get('run_mode', '?')} | "
            f"Status={meta.get('status', '?')} | Order={meta.get('condition_order', '?')}"
        )

    events_by_trial: Dict[tuple, List[Dict[str, str]]] = collections.defaultdict(list)
    for row in event_rows:
        events_by_trial[(int(row["trial_index"]), row["condition_code"], row["speed_condition"])].append(row)

    rr_by_trial: Dict[int, List[Dict[str, str]]] = collections.defaultdict(list)
    for row in rr_rows:
        rr_by_trial[int(row["trial_index"])].append(row)

    if not events_by_trial:
        print("[WARN] No feedback events recorded in this session.")
        return 0

    any_issue = False
    for key in sorted(events_by_trial.keys()):
        trial_idx, cond_code, speed_cond = key
        rows = events_by_trial[key]
        dts_ms: List[float] = []
        true_bpms: List[float] = []
        pres_bpms: List[float] = []
        abs_errs: List[float] = []
        dropouts = 0
        doubles = 0

        prev_t: Optional[float] = None
        for r in rows:
            t = float(r["unity_time_s"])
            tb = float(r["true_bpm"])
            mb = float(r["manipulated_bpm"])
            if tb > 0:
                true_bpms.append(tb)
            if mb > 0:
                pres_bpms.append(mb)
            err_s = r.get("prediction_error_ms", "NaN")
            if err_s and err_s.lower() != "nan":
                abs_errs.append(abs(float(err_s)))

            if prev_t is not None:
                dt_ms = (t - prev_t) * 1000.0
                dts_ms.append(dt_ms)
                expected_ms = (60000.0 / mb) if mb > 0 else 850.0
                if dt_ms > 1.35 * expected_ms:
                    dropouts += 1
                if dt_ms < 0.72 * expected_ms:
                    doubles += 1
            prev_t = t

        tr_rr = rr_by_trial.get(trial_idx, [])
        total_rr = len(tr_rr)
        accepted_rr = sum(1 for r in tr_rr if r.get("accepted_nn", "").lower() == "true")
        long_spikes = sum(1 for r in tr_rr if float(r["rr_ms"]) > 1500.0)
        acc_pct = (accepted_rr / total_rr * 100.0) if total_rr > 0 else 100.0

        mean_true = statistics.mean(true_bpms) if true_bpms else 0.0
        mean_pres = statistics.mean(pres_bpms) if pres_bpms else 0.0
        emitted_bpm = (60000.0 / statistics.mean(dts_ms)) if dts_ms else 0.0
        min_dt = min(dts_ms) if dts_ms else 0.0
        med_dt = statistics.median(dts_ms) if dts_ms else 0.0
        max_dt = max(dts_ms) if dts_ms else 0.0

        abs_errs_sorted = sorted(abs_errs)
        mean_err = statistics.mean(abs_errs_sorted) if abs_errs_sorted else float("nan")
        p95_err = percentile(abs_errs_sorted, 0.95) if abs_errs_sorted else float("nan")

        if dropouts > 0 or doubles > 0:
            badge = "SYNC ISSUE"
            any_issue = True
        elif long_spikes >= 2 or acc_pct < 85.0:
            badge = "CHECK STRAP (PASS SYNC)"
        else:
            badge = "PASS"

        err_txt = f"mean={mean_err:.1f}ms p95={p95_err:.1f}ms" if not math.isnan(mean_err) else "N/A"
        print(
            f"\n[{badge}] Block {trial_idx}: {cond_code} ({speed_cond})\n"
            f"  Beats={len(rows)} | BPM true={mean_true:.1f} target={mean_pres:.1f} emitted={emitted_bpm:.1f}\n"
            f"  Intervals (ms): min={min_dt:.1f} med={med_dt:.1f} max={max_dt:.1f} | "
            f"Dropouts={dropouts} | DoubleBeats={doubles}\n"
            f"  Phase Sync |err|: {err_txt}\n"
            f"  Strap RR Quality: {accepted_rr}/{total_rr} accepted ({acc_pct:.1f}%), >1500ms spikes={long_spikes}"
        )

    print("\nAudit completed." + (" Issues detected!" if any_issue else " No beat timing issues."))
    return 0


def main() -> int:
    default_root = Path(__file__).resolve().parent.parent / "VR Template" / "StudyData"
    parser = argparse.ArgumentParser(description="Audit Polar H10 beat sync and RR signal quality.")
    parser.add_argument("target", nargs="?", default=str(default_root), help="Session folder or StudyData root")
    args = parser.parse_args()

    resolved = resolve_session_dir(Path(args.target).expanduser().resolve())
    if not resolved:
        print(f"[ERROR] No session with feedback_events.csv found at: {args.target}", file=sys.stderr)
        return 1
    return audit_session(resolved)


if __name__ == "__main__":
    raise SystemExit(main())
