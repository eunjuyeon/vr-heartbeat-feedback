#!/usr/bin/env python3
"""
Audit, validate, and merge per-participant VR Heartbeat Study data folders into
ANOVA-ready master CSV tables (R / pingouin / JASP / SPSS compatible).

Usage:
    python3 analysis/merge_and_check_study_data.py [STUDY_DATA_DIR] [--out OUT_DIR]
"""

import argparse
import collections
import csv
import json
import statistics
import sys
from pathlib import Path
from typing import Dict, List, Tuple

EXPECTED_CONDITIONS = {
    "Vis_Real", "Vis_Fast",
    "Aud_Real", "Aud_Fast",
    "Hap_Real", "Hap_Fast",
    "Cmb_Real", "Cmb_Fast",
}
EXPECTED_CONDITIONS_3X2 = {"Vis_Real", "Vis_Fast", "Aud_Real", "Aud_Fast", "Hap_Real", "Hap_Fast"}
AUDIO_TEST_CONDITIONS = {"Aud_Real", "Aud_Fast"}
VISUAL_TEST_CONDITIONS = {"Vis_Real", "Vis_Fast"}
HAPTIC_TEST_CONDITIONS = {"Hap_Real", "Hap_Fast"}
COMBINED_TEST_CONDITIONS = {"Cmb_Real", "Cmb_Fast"}


def resolve_expected_conditions(run_mode: str):
    mode = str(run_mode or "FullStudy_4x2")
    if mode.startswith("AudioTestRun"):
        return AUDIO_TEST_CONDITIONS
    if mode.startswith("VisualTestRun"):
        return VISUAL_TEST_CONDITIONS
    if mode.startswith("HapticTestRun"):
        return HAPTIC_TEST_CONDITIONS
    if mode.startswith("CombinedTestRun"):
        return COMBINED_TEST_CONDITIONS
    if mode == "FullStudy_3x2":
        return EXPECTED_CONDITIONS_3X2
    return EXPECTED_CONDITIONS


def parse_bool(val: str) -> bool:
    return str(val).strip().lower() == "true"


def parse_float(val: str, field: str, path: Path, row_num: int) -> float:
    try:
        return float(val)
    except ValueError as exc:
        raise ValueError(f"{path}:{row_num} non-float value '{val}' in '{field}' (check decimal separator!)") from exc


def audit_and_merge(study_data_dir: Path, out_dir: Path) -> int:
    if not study_data_dir.exists():
        print(f"[ERROR] StudyData directory not found: {study_data_dir}", file=sys.stderr)
        return 1

    session_dirs = sorted(
        p for p in study_data_dir.iterdir()
        if p.is_dir() and not p.name.startswith("_") and (p / "session_metadata.json").exists()
    )

    if not session_dirs:
        print(f"[WARN] No participant session folders with session_metadata.json found in {study_data_dir}")
        return 1

    merged_epochs: List[Dict[str, str]] = []
    merged_subjective: List[Dict[str, str]] = []
    epochs_header: List[str] = []
    subj_header: List[str] = []

    latin_row_counts = collections.Counter()
    issues: List[str] = []
    summary_bins: Dict[Tuple[str, str], List[Tuple[float, float]]] = collections.defaultdict(list)

    print(f"=== VR Heartbeat Study Data Audit ({len(session_dirs)} session folder(s)) ===")

    for sdir in session_dirs:
        meta_path = sdir / "session_metadata.json"
        epochs_path = sdir / "epochs_anova.csv"
        subj_path = sdir / "subjective_responses.csv"

        with meta_path.open("r", encoding="utf-8-sig") as mf:
            meta = json.load(mf)

        pid = meta.get("participant_id", sdir.name)
        ls_row = int(meta.get("latin_square_row", -1))
        run_mode = meta.get("run_mode", "FullStudy_4x2")
        language = meta.get("language", "de")
        status = meta.get("status", "unknown")
        expected_conds = resolve_expected_conditions(run_mode)
        expected_count = int(meta.get("planned_trials", len(expected_conds)))
        latin_row_counts[ls_row] += 1

        if not epochs_path.exists() or not subj_path.exists():
            issues.append(f"{sdir.name}: Missing epochs_anova.csv or subjective_responses.csv")
            continue

        with epochs_path.open("r", encoding="utf-8-sig", newline="") as ef:
            reader = csv.DictReader(ef)
            if not epochs_header and reader.fieldnames:
                epochs_header = list(reader.fieldnames)
            ep_rows = list(reader)

        with subj_path.open("r", encoding="utf-8-sig", newline="") as sf:
            reader = csv.DictReader(sf)
            if not subj_header and reader.fieldnames:
                subj_header = list(reader.fieldnames)
            sj_rows = list(reader)

        seen_conds_ep = {r["condition_code"] for r in ep_rows}
        seen_conds_sj = {r["condition_code"] for r in sj_rows}
        invalid_epochs = 0
        sim_epochs = 0

        for idx, row in enumerate(ep_rows, start=2):
            d_hr = parse_float(row["delta_hr_bpm"], "delta_hr_bpm", epochs_path, idx)
            d_rmssd = parse_float(row["delta_rmssd_ms"], "delta_rmssd_ms", epochs_path, idx)
            parse_float(row["mean_hr_bpm"], "mean_hr_bpm", epochs_path, idx)
            parse_float(row["rmssd_ms"], "rmssd_ms", epochs_path, idx)
            parse_float(row["sdnn_ms"], "sdnn_ms", epochs_path, idx)

            is_valid = parse_bool(row["valid_epoch"])
            is_sim = parse_bool(row["simulated_data"])
            if not is_valid:
                invalid_epochs += 1
            if is_sim:
                sim_epochs += 1

            summary_bins[(row["condition_code"], row["epoch_label"])].append((d_hr, d_rmssd))
            merged_epochs.append(row)

        for idx, row in enumerate(sj_rows, start=2):
            parse_float(row["perceived_minus_actual_bpm"], "perceived_minus_actual_bpm", subj_path, idx)
            merged_subjective.append(row)

        missing_conds = sorted(expected_conds - seen_conds_ep)
        print(
            f"- {sdir.name} | PID={pid} | Lang={language} | Mode={run_mode} | Row={ls_row + 1} | Status={status} | "
            f"Epochs={len(ep_rows)} (invalid={invalid_epochs}, sim={sim_epochs}) | "
            f"Subj={len(sj_rows)} | Conds={len(seen_conds_sj)}/{expected_count}"
        )
        if missing_conds:
            issues.append(f"{sdir.name}: Incomplete conditions (missing: {', '.join(missing_conds)})")
        if invalid_epochs > 0:
            issues.append(f"{sdir.name}: {invalid_epochs} epoch(s) flagged valid_epoch=false (low NN or contact < 85%)")
        if sim_epochs > 0:
            issues.append(f"{sdir.name}: {sim_epochs} epoch(s) contain simulated data (simulated_data=true)")

    out_dir.mkdir(parents=True, exist_ok=True)
    if epochs_header and merged_epochs:
        with (out_dir / "merged_epochs_anova.csv").open("w", encoding="utf-8", newline="") as f:
            w = csv.DictWriter(f, fieldnames=epochs_header)
            w.writeheader()
            w.writerows(merged_epochs)

    if subj_header and merged_subjective:
        with (out_dir / "merged_subjective.csv").open("w", encoding="utf-8", newline="") as f:
            w = csv.DictWriter(f, fieldnames=subj_header)
            w.writeheader()
            w.writerows(merged_subjective)

    print("\n=== Williams Latin Square Distribution (Rows 1..8) ===")
    print("  " + ", ".join(f"Row {r + 1}: {latin_row_counts[r]}" for r in range(8)))

    if summary_bins:
        print("\n=== Condition x Epoch Summary (Mean dHR [BPM] / Mean dRMSSD [ms]) ===")
        for (cond, ep), vals in sorted(summary_bins.items()):
            mean_dhr = statistics.mean(v[0] for v in vals)
            mean_drm = statistics.mean(v[1] for v in vals)
            print(f"  {cond:10s} | {ep:12s} | n={len(vals):2d} | dHR={mean_dhr:+6.2f} BPM | dRMSSD={mean_drm:+6.2f} ms")

    if issues:
        print("\n=== Audit Notices / Warnings ===")
        for msg in issues:
            print(f"  [!] {msg}")
    else:
        print("\n=== Audit Result: CLEAN (all sessions complete and valid) ===")

    print(f"\nMerged files written to: {out_dir}")
    return 0


def main() -> int:
    default_root = Path(__file__).resolve().parent.parent / "VR Template" / "StudyData"
    parser = argparse.ArgumentParser(description="Audit and merge VR Heartbeat Study participant CSV files.")
    parser.add_argument("study_data_dir", nargs="?", default=str(default_root), help="Root StudyData folder")
    parser.add_argument("--out", default=None, help="Output folder for merged CSVs (default: <study_data_dir>/_merged)")
    args = parser.parse_args()

    study_dir = Path(args.study_data_dir).expanduser().resolve()
    out_dir = Path(args.out).expanduser().resolve() if args.out else (study_dir / "_merged")
    return audit_and_merge(study_dir, out_dir)


if __name__ == "__main__":
    raise SystemExit(main())
