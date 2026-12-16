#!/usr/bin/env python3
"""
Pull StudyData folders from a USB-connected Meta Quest 3S via ADB and
optionally run merge_and_check_study_data.py to audit & merge all CSVs.

Works on macOS, Windows, and Linux (requires Android Platform-Tools `adb` in PATH).

Usage:
    python3 analysis/pull_quest_study_data.py
    python3 analysis/pull_quest_study_data.py --dest ./StudyData_Quest --merge
"""

import argparse
import shutil
import subprocess
import sys
from pathlib import Path

DEFAULT_PACKAGE_ID = "com.DefaultCompany.VRTemplate"


def main() -> int:
    repo_root = Path(__file__).resolve().parent.parent
    default_dest = repo_root / "VR Template" / "StudyData"

    parser = argparse.ArgumentParser(description="Pull VR Heartbeat Study data from Meta Quest 3S via ADB.")
    parser.add_argument("--package", default=DEFAULT_PACKAGE_ID, help=f"Android package ID (default: {DEFAULT_PACKAGE_ID})")
    parser.add_argument("--dest", default=str(default_dest), help=f"Local destination StudyData folder (default: {default_dest})")
    parser.add_argument("--merge", action="store_true", help="Automatically run merge_and_check_study_data.py after pulling")
    args = parser.parse_args()

    adb = shutil.which("adb")
    if not adb:
        print("[ERROR] 'adb' not found in PATH. Install Android Platform-Tools or Meta Quest Developer Hub.", file=sys.stderr)
        return 1

    remote_path = f"/sdcard/Android/data/{args.package}/files/StudyData/."
    dest_dir = Path(args.dest).expanduser().resolve()
    dest_dir.mkdir(parents=True, exist_ok=True)

    print(f"Checking connected Quest 3S device...")
    dev_proc = subprocess.run([adb, "devices"], capture_output=True, text=True)
    print(dev_proc.stdout.strip())
    if dev_proc.returncode != 0:
        print(dev_proc.stderr.strip(), file=sys.stderr)
        return dev_proc.returncode

    print(f"Pulling {remote_path} -> {dest_dir} ...")
    pull_proc = subprocess.run([adb, "pull", remote_path, str(dest_dir)], capture_output=True, text=True)
    if pull_proc.stdout:
        print(pull_proc.stdout.strip())
    if pull_proc.returncode != 0:
        print(pull_proc.stderr.strip(), file=sys.stderr)
        print("[HINT] Ensure Quest 3S is unlocked, USB debugging is allowed, and at least one session has been started.", file=sys.stderr)
        return pull_proc.returncode

    if args.merge:
        merge_script = Path(__file__).resolve().parent / "merge_and_check_study_data.py"
        print(f"\nRunning audit & merge: {merge_script}")
        merge_proc = subprocess.run([sys.executable, str(merge_script), str(dest_dir)])
        return merge_proc.returncode

    print(f"\nDone! Study data saved to: {dest_dir}")
    print(f"Next step: python3 analysis/merge_and_check_study_data.py \"{dest_dir}\"")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
