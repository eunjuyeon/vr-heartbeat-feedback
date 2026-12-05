#!/usr/bin/env python3
"""
Builds and verifies the multi-profile S1/S2 round-robin heartbeat audio bank
at 48 kHz / 16-bit PCM Mono for the VR Heartbeat Biofeedback Study.

Profiles generated into:
  VR Template/Assets/Resources/Audio/Heartbeats/<Profile>/S1_01..06.wav & S2_01..06.wav

1. Organic_ElevenLabs (Default):
   - Sliced from the close-up human heartbeat recording (polar-ble-bridge/audio_sources/elevenlabs_heartbeat_60bpm.mp3)
   - Balanced dual-device mastering (headphones deep sub-bass + Meta Quest 3S strap-speaker upper-bass clarity)
2. Stethoscope_PhysioNet (Clinical Real Human):
   - Downloaded & screened from PhysioNet/CinC Challenge 2016 training-a normal human PCG records
   - Crisp authentic valve closure transients + balanced mastering
3. Interoceptive_Warm (Soft Internal Body Resonance):
   - Warm bone-conduction low-pass profile derived from the organic S1/S2 pairs

Usage:
  python3 build_heartbeat_audio_bank.py           # Build + verify
  python3 build_heartbeat_audio_bank.py --verify  # Verify existing 36 WAVs only
"""

import argparse
import math
import os
import shutil
import struct
import subprocess
import sys
import urllib.request
import wave

SAMPLE_RATE = 48000
NUM_VARIATIONS = 6
PROFILES = (
    "Organic_ElevenLabs",
    "Stethoscope_PhysioNet",
    "Interoceptive_Warm",
)

PHYSIONET_CANDIDATES = [
    "a0007", "a0009", "a0011", "a0012", "a0016",
    "a0019", "a0025", "a0027", "a0028", "a0029",
]
PHYSIONET_URL_TMPL = "https://physionet.org/files/challenge-2016/1.0.0/training-a/{rec}.wav"


# ---------------------------------------------------------------------------
# Pure-Python Biquad DSP Helpers (48 kHz)
# ---------------------------------------------------------------------------

def apply_biquad(samples, b0, b1, b2, a0, a1, a2):
    b0 /= a0
    b1 /= a0
    b2 /= a0
    a1 /= a0
    a2 /= a0
    x1 = x2 = y1 = y2 = 0.0
    out = [0.0] * len(samples)
    for i, x in enumerate(samples):
        y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2
        x2, x1 = x1, x
        y2, y1 = y1, y
        out[i] = y
    return out


def biquad_highpass(samples, freq_hz, q=0.7071, sr=SAMPLE_RATE):
    w0 = 2.0 * math.pi * freq_hz / sr
    cos_w0 = math.cos(w0)
    alpha = math.sin(w0) / (2.0 * q)
    b0 = (1.0 + cos_w0) * 0.5
    b1 = -(1.0 + cos_w0)
    b2 = (1.0 + cos_w0) * 0.5
    a0 = 1.0 + alpha
    a1 = -2.0 * cos_w0
    a2 = 1.0 - alpha
    return apply_biquad(samples, b0, b1, b2, a0, a1, a2)


def biquad_lowpass(samples, freq_hz, q=0.7071, sr=SAMPLE_RATE):
    w0 = 2.0 * math.pi * freq_hz / sr
    cos_w0 = math.cos(w0)
    alpha = math.sin(w0) / (2.0 * q)
    b0 = (1.0 - cos_w0) * 0.5
    b1 = 1.0 - cos_w0
    b2 = (1.0 - cos_w0) * 0.5
    a0 = 1.0 + alpha
    a1 = -2.0 * cos_w0
    a2 = 1.0 - alpha
    return apply_biquad(samples, b0, b1, b2, a0, a1, a2)


def biquad_peaking_eq(samples, freq_hz, gain_db, q=0.85, sr=SAMPLE_RATE):
    A = 10.0 ** (gain_db / 40.0)
    w0 = 2.0 * math.pi * freq_hz / sr
    cos_w0 = math.cos(w0)
    alpha = math.sin(w0) / (2.0 * q)
    b0 = 1.0 + alpha * A
    b1 = -2.0 * cos_w0
    b2 = 1.0 - alpha * A
    a0 = 1.0 + alpha / A
    a1 = -2.0 * cos_w0
    a2 = 1.0 - alpha / A
    return apply_biquad(samples, b0, b1, b2, a0, a1, a2)


def decode_audio_to_48k_mono(input_path):
    pcm = subprocess.check_output(
        ["ffmpeg", "-v", "error", "-i", input_path, "-ac", "1", "-ar", str(SAMPLE_RATE), "-f", "s16le", "-"]
    )
    n = len(pcm) // 2
    return [x / 32768.0 for x in struct.unpack(f"<{n}h", pcm)]


def write_wav_48k_mono(filepath, samples):
    os.makedirs(os.path.dirname(filepath), exist_ok=True)
    with wave.open(filepath, "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(SAMPLE_RATE)
        frames = bytearray()
        for s in samples:
            v = max(-1.0, min(1.0, s))
            frames.extend(struct.pack("<h", int(round(v * 32767.0))))
        wf.writeframes(frames)


def read_wav_48k_mono(filepath):
    with wave.open(filepath, "rb") as wf:
        assert wf.getnchannels() == 1, f"{filepath}: expected mono, got {wf.getnchannels()}ch"
        assert wf.getsampwidth() == 2, f"{filepath}: expected 16-bit, got {wf.getsampwidth()*8}-bit"
        assert wf.getframerate() == SAMPLE_RATE, f"{filepath}: expected {SAMPLE_RATE} Hz, got {wf.getframerate()}"
        raw = wf.readframes(wf.getnframes())
    n = len(raw) // 2
    return [x / 32768.0 for x in struct.unpack(f"<{n}h", raw)]


# ---------------------------------------------------------------------------
# Envelope, Onset Trim, Mastering & Slicing
# ---------------------------------------------------------------------------

def compute_rms(samples):
    if not samples:
        return 0.0
    return math.sqrt(sum(x * x for x in samples) / len(samples))


def compute_rms_envelope(samples, win_ms=4.0, step_ms=2.0, sr=SAMPLE_RATE):
    win = max(1, int(win_ms * 0.001 * sr))
    step = max(1, int(step_ms * 0.001 * sr))
    env = []
    # Use prefix sum of squares for O(N) fast envelope computation
    sq = [0.0] * (len(samples) + 1)
    acc = 0.0
    for i, x in enumerate(samples):
        acc += x * x
        sq[i + 1] = acc
    for i in range(0, len(samples) - win, step):
        mean_sq = (sq[i + win] - sq[i]) / win
        env.append((i / sr, math.sqrt(max(0.0, mean_sq))))
    return env


def trim_and_master_clip(
    raw_slice,
    target_rms,
    hpf_hz=28.0,
    lpf_hz=460.0,
    presence_hz=145.0,
    presence_db=2.8,
    warm_sat=0.12,
    min_dur_s=0.115,
    max_dur_s=0.220,
):
    # 1. Remove DC & sub-sonic mud, apply EQ
    sig = biquad_highpass(raw_slice, hpf_hz)
    sig = biquad_lowpass(sig, lpf_hz)
    if abs(presence_db) > 0.05:
        sig = biquad_peaking_eq(sig, presence_hz, presence_db, q=0.85)

    # 2. Gentle parallel harmonic saturation for Quest 3S open-ear speakers + warm chest feel
    if warm_sat > 0.0:
        peak_pre = max(abs(x) for x in sig) or 1.0
        sig = [
            x + warm_sat * peak_pre * math.tanh(2.5 * (x / peak_pre))
            for x in sig
        ]
        sig = biquad_lowpass(sig, lpf_hz)

    # 3. Trim leading silence precisely to acoustic onset (3% of peak, with 0.5 ms pre-roll)
    peak = max(abs(x) for x in sig) or 1.0
    onset_thresh = 0.03 * peak
    onset_idx = 0
    for i, x in enumerate(sig):
        if abs(x) >= onset_thresh:
            onset_idx = i
            break
    preroll = int(0.0005 * SAMPLE_RATE)
    start_idx = max(0, onset_idx - preroll)
    sig = sig[start_idx:]

    # 4. Trim trailing near-silence after the main energy has decayed (< 1.2% of peak for 12 ms)
    min_len = int(min_dur_s * SAMPLE_RATE)
    max_len = int(max_dur_s * SAMPLE_RATE)
    if len(sig) > max_len:
        sig = sig[:max_len]

    tail_thresh = 0.015 * (max(abs(x) for x in sig) or 1.0)
    last_active = min_len
    for i in range(len(sig) - 1, min_len - 1, -1):
        if abs(sig[i]) >= tail_thresh:
            last_active = i + int(0.012 * SAMPLE_RATE)
            break
    end_len = max(min_len, min(len(sig), last_active))
    sig = sig[:end_len]

    # 5. Smooth raised-cosine fade-in (1.5 ms) and fade-out (22 ms)
    fade_in = min(len(sig) // 4, int(0.0015 * SAMPLE_RATE))
    fade_out = min(len(sig) // 3, int(0.022 * SAMPLE_RATE))
    for i in range(fade_in):
        w = 0.5 * (1.0 - math.cos(math.pi * i / fade_in))
        sig[i] *= w
    for i in range(fade_out):
        w = 0.5 * (1.0 + math.cos(math.pi * i / fade_out))
        sig[len(sig) - 1 - i] *= w

    # 6. Loudness-normalize to target RMS + clean soft safety limiter below 0.92
    rms = compute_rms(sig) or 1e-6
    gain = target_rms / rms
    sig = [x * gain for x in sig]

    # Smooth soft-knee ceiling at 0.90 (never hard clips)
    ceiling = 0.90
    limited = []
    for x in sig:
        ax = abs(x)
        if ax > 0.72:
            sign = 1.0 if x >= 0.0 else -1.0
            excess = (ax - 0.72) / (1.0 - 0.72)
            ax = 0.72 + (ceiling - 0.72) * math.tanh(excess * 1.4)
            limited.append(sign * ax)
        else:
            limited.append(x)

    # Final DC trim
    mean_dc = sum(limited) / len(limited)
    return [x - mean_dc for x in limited]


# ---------------------------------------------------------------------------
# ElevenLabs Slicing (Organic_ElevenLabs & Interoceptive_Warm)
# ---------------------------------------------------------------------------

def extract_elevenlabs_s1_s2_raw(mp3_path):
    samples = decode_audio_to_48k_mono(mp3_path)
    env = compute_rms_envelope(samples, win_ms=4.0, step_ms=2.0)

    # Select 6 cleanest beats (beats 0, 2, 3, 5, 7, 8; beat 0..9 are on 1.0s grid)
    beat_indices = [0, 2, 3, 5, 7, 8]
    s1_raw_list = []
    s2_raw_list = []

    for b in beat_indices:
        s1_cands = [(t, r) for t, r in env if b - 0.04 <= t <= b + 0.14]
        s2_cands = [(t, r) for t, r in env if b + 0.14 <= t <= b + 0.42]
        s1_pk = max(s1_cands, key=lambda x: x[1])
        s2_pk = max(s2_cands, key=lambda x: x[1])
        mid_cands = [(t, r) for t, r in env if s1_pk[0] < t < s2_pk[0]]
        valley = min(mid_cands, key=lambda x: x[1])

        s1_start_t = max(0.0, s1_pk[0] - 0.030)
        s1_end_t = min(valley[0], s1_start_t + 0.210)
        s2_start_t = max(valley[0], s2_pk[0] - 0.032)
        s2_end_t = min(len(samples) / SAMPLE_RATE, s2_start_t + 0.210)

        s1_raw_list.append(samples[int(s1_start_t * SAMPLE_RATE):int(s1_end_t * SAMPLE_RATE)])
        s2_raw_list.append(samples[int(s2_start_t * SAMPLE_RATE):int(s2_end_t * SAMPLE_RATE)])

    return s1_raw_list, s2_raw_list


# ---------------------------------------------------------------------------
# PhysioNet Challenge 2016 Screening & Slicing (Stethoscope_PhysioNet)
# ---------------------------------------------------------------------------

def detect_clean_pcg_pairs(samples):
    """
    Detects S1/S2 cardiac cycles in a real human stethoscope recording (PCG)
    and returns (score, list_of_(s1_start_s, s1_end_s, s2_start_s, s2_end_s)).
    """
    # Filter to primary heart-sound band 28..380 Hz for robust envelope detection
    bp = biquad_lowpass(biquad_highpass(samples, 28.0), 380.0)
    env = compute_rms_envelope(bp, win_ms=10.0, step_ms=4.0)
    if len(env) < 100:
        return -1.0, []

    vals = [r for _, r in env]
    sorted_v = sorted(vals)
    noise_floor = sorted_v[int(0.25 * len(sorted_v))]
    p95 = sorted_v[int(0.95 * len(sorted_v))]
    if p95 <= 1e-5 or p95 / max(1e-6, noise_floor) < 3.0:
        return -1.0, []

    thresh = max(noise_floor * 3.2, p95 * 0.24)
    peaks = []
    for i in range(4, len(env) - 4):
        t, r = env[i]
        if r > thresh and r == max(vals[i - 4:i + 5]):
            if not peaks or (t - peaks[-1][0]) > 0.13:
                peaks.append((t, r))

    if len(peaks) < 12:
        return -1.0, []

    # Pair consecutive peaks into (S1, S2) where systole < diastole
    pairs = []
    i = 0
    while i < len(peaks) - 1:
        t1, r1 = peaks[i]
        t2, r2 = peaks[i + 1]
        dt12 = t2 - t1
        dt_next = (peaks[i + 2][0] - t2) if (i + 2 < len(peaks)) else 0.55
        if 0.16 <= dt12 <= 0.36 and dt_next >= dt12 * 1.25 and dt_next <= 1.10:
            # Find valley between S1 and S2
            mid = [(t, r) for t, r in env if t1 < t < t2]
            valley_t, valley_r = min(mid, key=lambda x: x[1])
            # Find pre-S1 quiet floor and full S2 decay floor
            pre = [(t, r) for t, r in env if max(0.0, t1 - 0.14) <= t < t1]
            post = [(t, r) for t, r in env if t2 + 0.10 <= t <= min(env[-1][0], t2 + 0.25)]
            pre_min_t = min(pre, key=lambda x: x[1])[0] if pre else max(0.0, t1 - 0.045)
            post_min_t = min(post, key=lambda x: x[1])[0] if post else t2 + 0.15

            s1_s = max(pre_min_t, t1 - 0.045)
            s1_e = min(valley_t, s1_s + 0.195)
            s2_s = max(valley_t, t2 - 0.040)
            s2_e = min(post_min_t, s2_s + 0.190)

            local_snr = min(r1, r2) / max(1e-6, max(valley_r, noise_floor))
            if (s1_e - s1_s) >= 0.095 and (s2_e - s2_s) >= 0.095 and local_snr > 2.2:
                pairs.append((local_snr, s1_s, s1_e, s2_s, s2_e))
            i += 2
        else:
            i += 1

    if len(pairs) < NUM_VARIATIONS:
        return -1.0, []

    # Score recording by median SNR of top 6 clean cycles + overall SNR ratio
    pairs.sort(key=lambda x: x[0], reverse=True)
    top = pairs[:NUM_VARIATIONS]
    score = sum(p[0] for p in top) / len(top) + 0.2 * (p95 / max(1e-6, noise_floor))
    return score, top


def fetch_and_select_physionet_normal(cache_dir, audio_sources_dir):
    os.makedirs(cache_dir, exist_ok=True)
    os.makedirs(audio_sources_dir, exist_ok=True)

    # Check if already archived in audio_sources
    existing_raw = None
    for fn in sorted(os.listdir(audio_sources_dir)):
        if fn.startswith("physionet_2016_") and fn.endswith("_normal.wav"):
            existing_raw = os.path.join(audio_sources_dir, fn)
            break

    best_rec = None
    best_score = -1.0
    best_pairs = []
    best_samples = None
    best_raw_path = None

    candidates_to_scan = []
    if existing_raw:
        rec_name = os.path.basename(existing_raw).replace("physionet_2016_", "").replace("_normal.wav", "")
        candidates_to_scan.append((rec_name, existing_raw))

    for rec in PHYSIONET_CANDIDATES:
        local_p = os.path.join(cache_dir, f"{rec}.wav")
        if not os.path.exists(local_p):
            url = PHYSIONET_URL_TMPL.format(rec=rec)
            try:
                res = subprocess.run(
                    ["curl", "-fsSL", "--max-time", "15", "-A", "VRHeartbeatStudy/1.0", url, "-o", local_p],
                    capture_output=True,
                    text=True,
                )
                if res.returncode != 0 or not os.path.exists(local_p):
                    if os.path.exists(local_p):
                        os.remove(local_p)
                    print(f"[PhysioNet] Skipped {rec}: curl exit {res.returncode}")
                    continue
                with open(local_p, "rb") as f:
                    hdr = f.read(4)
                if hdr != b"RIFF":
                    os.remove(local_p)
                    print(f"[PhysioNet] Skipped {rec}: non-RIFF response")
                    continue
            except Exception as exc:
                print(f"[PhysioNet] Skipped {rec}: {exc}")
                continue
        if os.path.exists(local_p):
            candidates_to_scan.append((rec, local_p))

    for rec, path in candidates_to_scan:
        try:
            samples = decode_audio_to_48k_mono(path)
            score, pairs = detect_clean_pcg_pairs(samples)
            print(f"[PhysioNet] Candidate {rec}: score={score:.2f}, clean_pairs={len(pairs)}")
            if score > best_score and len(pairs) >= NUM_VARIATIONS:
                best_score = score
                best_rec = rec
                best_pairs = pairs
                best_samples = samples
                best_raw_path = path
        except Exception as exc:
            print(f"[PhysioNet] Failed analyzing {rec}: {exc}")

    if best_rec is None:
        raise RuntimeError("Could not obtain a clean PhysioNet Challenge 2016 normal heart sound recording.")

    archived_path = os.path.join(audio_sources_dir, f"physionet_2016_{best_rec}_normal.wav")
    if os.path.abspath(best_raw_path) != os.path.abspath(archived_path):
        shutil.copy2(best_raw_path, archived_path)
    print(f"[PhysioNet] Selected '{best_rec}' (score={best_score:.2f}) -> {archived_path}")

    # Gently clean raw PCG (28..420 Hz) before slicing
    cleaned = biquad_lowpass(biquad_highpass(best_samples, 28.0), 420.0)
    s1_raw = [cleaned[int(s1s * SAMPLE_RATE):int(s1e * SAMPLE_RATE)] for _, s1s, s1e, _, _ in best_pairs]
    s2_raw = [cleaned[int(s2s * SAMPLE_RATE):int(s2e * SAMPLE_RATE)] for _, _, _, s2s, s2e in best_pairs]
    return best_rec, s1_raw, s2_raw


# ---------------------------------------------------------------------------
# Spectral & Acoustic Verification
# ---------------------------------------------------------------------------

def band_rms_ratio(samples, f_lo, f_hi):
    """Fast DFT energy in [f_lo, f_hi] using 8x downsampling (6 kHz Nyquist)."""
    ds = samples[::8]
    ds_sr = SAMPLE_RATE / 8.0
    m = len(ds)
    e = 0.0
    for f in range(f_lo, f_hi + 1, 10):
        w = 2.0 * math.pi * f / ds_sr
        re = sum(ds[k] * math.cos(w * k) for k in range(m))
        im = sum(ds[k] * math.sin(w * k) for k in range(m))
        e += (re * re + im * im) / (m * m)
    return math.sqrt(e)


def verify_audio_bank(resources_root):
    print("\n=== Verifying 36 S1/S2 Heartbeat WAVs ===")
    all_ok = True
    for profile in PROFILES:
        pdir = os.path.join(resources_root, profile)
        for kind, expected_rms in (("S1", 0.24), ("S2", 0.182)):
            for idx in range(1, NUM_VARIATIONS + 1):
                fp = os.path.join(pdir, f"{kind}_{idx:02d}.wav")
                if not os.path.exists(fp):
                    raise AssertionError(f"Missing audio file: {fp}")
                samples = read_wav_48k_mono(fp)
                dur = len(samples) / SAMPLE_RATE
                peak = max(abs(x) for x in samples)
                rms = compute_rms(samples)

                # Onset time check (first sample >= 3% of peak)
                onset_idx = next((i for i, x in enumerate(samples) if abs(x) >= 0.03 * peak), len(samples))
                onset_ms = onset_idx / SAMPLE_RATE * 1000.0

                e_sub = band_rms_ratio(samples, 30, 90)
                e_spk = band_rms_ratio(samples, 90, 240)
                e_tot = e_sub + e_spk + 1e-9

                assert 0.10 <= dur <= 0.24, f"{fp}: duration {dur:.3f}s out of [0.10, 0.24]"
                assert peak <= 0.96, f"{fp}: peak {peak:.3f} > 0.96 (clipping risk)"
                assert rms >= 0.08, f"{fp}: rms {rms:.3f} too quiet"
                assert onset_ms <= 5.0, f"{fp}: onset latency {onset_ms:.2f}ms > 5.0ms"
                assert e_sub / e_tot >= 0.10, f"{fp}: insufficient headphone sub-bass energy (30-90 Hz)"
                assert e_spk / e_tot >= 0.12, f"{fp}: insufficient Quest 3S speaker energy (90-240 Hz)"

                if idx == 1:
                    print(
                        f"  [{profile:22s}] {kind}_01: dur={dur*1000:5.1f}ms | onset={onset_ms:4.2f}ms | "
                        f"peak={peak:.2f} | rms={rms:.3f} (target~{expected_rms:.2f}) | "
                        f"sub30-90={e_sub/e_tot*100:4.1f}% spk90-240={e_spk/e_tot*100:4.1f}%"
                    )
    if all_ok:
        print("AUDIO_BANK_VERIFY_PASS: All 36 WAV files (3 profiles x 6 S1 + 6 S2) passed all checks.")


# ---------------------------------------------------------------------------
# Main
# ---------------------------------------------------------------------------

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--verify", action="store_true", help="Only verify existing generated WAV bank")
    args = parser.parse_args()

    script_dir = os.path.dirname(os.path.abspath(__file__))
    heartbeat_root = os.path.dirname(script_dir)
    resources_root = os.path.join(heartbeat_root, "VR Template", "Assets", "Resources", "Audio", "Heartbeats")
    audio_sources_dir = os.path.join(script_dir, "audio_sources")
    cache_dir = "/Users/Jonah/.gemini/antigravity/brain/579c413b-7c6c-417f-a27e-03729921b8a2/scratch/physionet_candidates"

    if args.verify:
        verify_audio_bank(resources_root)
        return

    el_mp3 = os.path.join(audio_sources_dir, "elevenlabs_heartbeat_60bpm.mp3")
    if not os.path.exists(el_mp3):
        raise FileNotFoundError(f"Missing ElevenLabs source MP3 at {el_mp3}")

    # 1. Organic_ElevenLabs
    el_s1_raw, el_s2_raw = extract_elevenlabs_s1_s2_raw(el_mp3)
    for idx in range(NUM_VARIATIONS):
        s1 = trim_and_master_clip(
            el_s1_raw[idx], target_rms=0.240,
            hpf_hz=28.0, lpf_hz=460.0, presence_hz=145.0, presence_db=2.8, warm_sat=0.14
        )
        s2 = trim_and_master_clip(
            el_s2_raw[idx], target_rms=0.182,
            hpf_hz=32.0, lpf_hz=480.0, presence_hz=165.0, presence_db=3.0, warm_sat=0.12
        )
        write_wav_48k_mono(os.path.join(resources_root, "Organic_ElevenLabs", f"S1_{idx+1:02d}.wav"), s1)
        write_wav_48k_mono(os.path.join(resources_root, "Organic_ElevenLabs", f"S2_{idx+1:02d}.wav"), s2)

    # 2. Stethoscope_PhysioNet (Dual-device mastered: preserve real PCG transients + add 120-220Hz presence for Quest 3S speakers)
    rec_name, pn_s1_raw, pn_s2_raw = fetch_and_select_physionet_normal(cache_dir, audio_sources_dir)
    for idx in range(NUM_VARIATIONS):
        s1 = trim_and_master_clip(
            pn_s1_raw[idx], target_rms=0.235,
            hpf_hz=42.0, lpf_hz=520.0, presence_hz=135.0, presence_db=7.5, warm_sat=0.16
        )
        s2 = trim_and_master_clip(
            pn_s2_raw[idx], target_rms=0.178,
            hpf_hz=46.0, lpf_hz=540.0, presence_hz=155.0, presence_db=7.5, warm_sat=0.14
        )
        write_wav_48k_mono(os.path.join(resources_root, "Stethoscope_PhysioNet", f"S1_{idx+1:02d}.wav"), s1)
        write_wav_48k_mono(os.path.join(resources_root, "Stethoscope_PhysioNet", f"S2_{idx+1:02d}.wav"), s2)

    # 3. Interoceptive_Warm
    for idx in range(NUM_VARIATIONS):
        s1 = trim_and_master_clip(
            el_s1_raw[idx], target_rms=0.240,
            hpf_hz=28.0, lpf_hz=210.0, presence_hz=110.0, presence_db=4.0, warm_sat=0.16
        )
        s2 = trim_and_master_clip(
            el_s2_raw[idx], target_rms=0.180,
            hpf_hz=30.0, lpf_hz=225.0, presence_hz=120.0, presence_db=3.8, warm_sat=0.14
        )
        write_wav_48k_mono(os.path.join(resources_root, "Interoceptive_Warm", f"S1_{idx+1:02d}.wav"), s1)
        write_wav_48k_mono(os.path.join(resources_root, "Interoceptive_Warm", f"S2_{idx+1:02d}.wav"), s2)

    print(f"Generated 36 S1/S2 WAVs across 3 profiles (PhysioNet record: {rec_name}).")
    verify_audio_bank(resources_root)


if __name__ == "__main__":
    main()
