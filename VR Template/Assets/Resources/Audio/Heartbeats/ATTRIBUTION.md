# Heartbeat Audio Bank Attribution & Mastering Documentation

This directory contains the 48 kHz / 16-bit PCM Mono S1 ("Lub") and S2 ("Dub") round-robin audio clips used by `VRHeartbeatStudy.HeartbeatAudioEngine`.

## Profiles

1. **`Organic_ElevenLabs/` (Default Study Profile)**
   - **Source:** `polar-ble-bridge/audio_sources/elevenlabs_heartbeat_60bpm.mp3` (close-up human heartbeat recording provided in the project).
   - **Processing:** Sliced into 6 independent S1 (`S1_01..S1_06.wav`) and 6 independent S2 (`S2_01..S2_06.wav`) one-shot clips, trimmed to acoustic onset (`<= 5 ms` onset latency for sample-accurate `AudioSettings.dspTime` Polar H10 R-peak sync), high-passed at 28 Hz, gently enhanced around 145–165 Hz (+2.8 to +3.0 dB) with warm parallel saturation for dual-device playback (headphones sub-bass + Meta Quest 3S strap-speaker clarity), low-passed above 460–480 Hz, and loudness-matched (`S1 RMS ≈ 0.240`, `S2 RMS ≈ 0.182`).

2. **`Stethoscope_PhysioNet/` (Authentic Clinical Human Stethoscope Profile)**
   - **Source:** PhysioNet / Computing in Cardiology Challenge 2016 — *Classification of Heart Sound Recordings* (`training-a/a0012.wav`, normal human phonocardiogram, archived in `polar-ble-bridge/audio_sources/physionet_2016_a0012_normal.wav`).
   - **Citation:** Liu C, Springer D, Li Q, Moody B, Juan RA, Chorro FJ, Castells F, Roig JM, Silva I, Johnson AEW, Syed Z, Schmidt SE, Papadaniil CD, Hadjileontiadis L, Naseri H, Moukadem A, Dieterlen A, Brandt C, Tang H, Samieinasab M, Samieinasab MR, Sameni R, Mark RG, Clifford GD. *An open access database for the evaluation of heart sound algorithms.* Physiological Measurement, 2016;37(12):2181–2213.
   - **License:** Open Data Commons Attribution License (ODC-By) v1.0 / PhysioNet Open Access.
   - **Processing:** Resampled to 48 kHz Mono, bandpass-cleaned (30–540 Hz), sliced into 6 highest-SNR S1/S2 cardiac cycles, onset-trimmed (`<= 5 ms`), loudness-matched (`S1 RMS ≈ 0.235`, `S2 RMS ≈ 0.178`).

3. **`Interoceptive_Warm/` (Soft Internal Body Resonance Profile)**
   - **Source:** Derived from `Organic_ElevenLabs` raw S1/S2 slices.
   - **Processing:** Warmer tissue/bone-conduction roll-off (low-passed at 195–210 Hz with 95–110 Hz body resonance boost) for participants preferring a softer internal heartbeat.

## Rebuilding & Verification

Run from `heartbeat/`:
```bash
python3 polar-ble-bridge/build_heartbeat_audio_bank.py
python3 polar-ble-bridge/build_heartbeat_audio_bank.py --verify
```
