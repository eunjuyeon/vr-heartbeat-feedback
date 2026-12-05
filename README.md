# VR Heartbeat Feedback Study

**Does seeing, hearing, or feeling a heartbeat in VR change how people perceive their own heart rate?**

A Unity VR environment for Meta Quest 3S that delivers heartbeat feedback through three modalities — **visual** (pulsing heart icon), **audio** (heartbeat sound), and **haptic** (controller vibration) — combined with a live ECG pipeline from a Polar H10 chest strap. Built for an empirical within-subjects user study.

> Team project (3 members) for *Current Topics in Human-Computer Interaction* (Prof. Niels Henze), University of Tübingen, Winter 2026/27.
> **My role:** haptic feedback implementation and the Unity ↔ Quest VR build/integration.

<!-- TODO: add a photo of the setup (Quest 3S + Polar H10) and a short clip of each feedback condition -->

---

## System overview

```
Polar H10 ──BLE──► polar_udp_bridge.py (macOS) ──UDP :5005 / JSON──► Unity 6.3 app on Quest 3S
  ECG 130 Hz         • HR & RR intervals                               • PolarUDPReceiver.cs
  HR / RR            • HRV (RMSSD, SDNN, pNN50)                        • Visual / Audio / Haptic feedback
                     • real-time R-peak detection                      • HeartRateDebugUI.cs
```

| Path | Purpose |
|---|---|
| `polar-ble-bridge/polar_udp_bridge.py` | BLE → UDP bridge: HR, RR intervals, HRV, raw ECG with R-peak detection; `--simulate` mode for testing without the sensor |
| `polar-ble-bridge/generate_heartbeat_wavs.py` | Synthesizes heartbeat sound variants for the audio condition |
| `VR Template/` | Unity 6.3 LTS project (Meta XR SDK) for Quest 3S |
| `unity-scripts/` | Standalone copies of the Unity receiver and debug UI scripts |
| `AGENTS.md` | Study design notes and decision log |

## Study design (in progress)

- **Within-subjects** comparison of feedback modality (visual / audio / haptic) and heartbeat tempo conditions
- **Measures:** heart rate and HRV relative to baseline (Polar H10), perceived heart rate, perceived match with one's own heartbeat, valence / arousal (SAM), simulator sickness
- Seated, passive VR scene (no locomotion) to avoid cybersickness confounds

<!-- TODO: update once the final conditions are fixed, and add results after data collection -->

## Run

**Bridge (macOS, Python 3):**

```bash
pip install -r requirements.txt
python polar-ble-bridge/polar_udp_bridge.py --ip <QUEST_IP>      # real sensor
python polar-ble-bridge/polar_udp_bridge.py --simulate            # no sensor
```

**VR app:** open `VR Template/` in Unity 6.3 LTS (`6000.3.28f1`), build for Android, and deploy to the Quest 3S on the same Wi-Fi network as the Mac.

## Tech stack

Unity 6.3 · C# · Meta XR SDK · Meta Quest 3S · Python · bleak (BLE) · UDP · Polar H10
