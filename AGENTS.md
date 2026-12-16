# VR Heartbeat Biofeedback Study — Project Memory & Subagent Guidelines

> **Master Chat Conversation ID:** `09d80b88-f59b-420f-9ac8-4d14e5889362`
> **Purpose:** This file (`AGENTS.md`) serves as the persistent project memory across all chats and subagents in this workspace. Whenever study parameters, technical architecture, or design decisions are updated in the Master Chat (or via subchats), this file MUST be kept in sync.

---

## 1. Study Overview & Research Goal
- **Topic:** Effects of accelerated vs. real-time (normal) heartbeat biofeedback across different sensory modalities in Virtual Reality (VR), including the temporal progression (time course in 30 s epochs) of physiological and subjective responses.
- **Context:** University semester module / empirical user study (updated after meeting with course professor/instructors on 2026-11-11).

---

## 2. Experimental Design ($4 \times 2$ Within-Subjects Factorial Design + Time Factor)

> **Decided Concept:** Modality (4) $\times$ Heart Rate Frequency Manipulation (2) $\times$ Time Epoch ($6 \times 30\text{ s}$ vs. $30\text{ s}$ Baseline).
> **Discarded Alternatives:**
> - Simulated running / locomotion in VR (rejected due to cybersickness / vestibular confounds).
> - "Slower (-20%)" condition removed to focus statistical power (**8 conditions total**).

### Factor A: Feedback Modality (4 levels)
1. **Visual Feedback:** Game-style peripheral vascular pulse vignette (`PeripheralHeartbeatVignette.cs` + `VRStudy_PeripheralHeartbeatVignette.shader`), keeping the central FOV (`FutureTask_GazeZone`) 100% unobstructed.
2. **Audio Feedback:** Naturalistic low-frequency heartbeat sound (lub-dub stereo cue).
3. **Haptic Feedback:** Physiological S1/S2 vibrotactile heartbeat on both Meta Quest Touch Plus LRA controllers (`HeartbeatHapticEngine.cs`, same Weissler S1→S2 timing as the audio engine).
4. **Combined Feedback:** Synchronized Visual + Audio + Haptic heartbeat triggered on the exact same beat (`FeedbackModality.Combined`).

### Factor B: Heart Rate Frequency Manipulation (2 levels)
1. **Normal / Real (0%):** Phase-locked, zero-drift real-time feedback triggered directly by actual ECG R-peaks.
2. **Faster (+20%):** Accelerated feedback at $1.20 \times \text{instantaneous HR}$ (compressed RR-intervals).

### Factor C (For Physiological Time-Series Analysis): Time / Epoch (30 s Windows)
- Grounded in **Munoz et al. (2015)** (*"Validity of (Ultra-)Short Recordings for Heart Rate Variability Measurements"*, PLOS ONE), which validated 30 s recordings for ultra-short time-domain HRV (especially RMSSD, and SDNN when window lengths are matched).
- Each trial compares the **30 s Pre-Stimulus Baseline ($T_0$)** against **six consecutive 30 s epochs ($T_1 \dots T_6$)** during the 3-minute (180 s) manipulated feedback phase:
  - $T_0$ (Baseline): $-30\text{ s to } 0\text{ s}$ (no feedback)
  - $T_1$: $0\text{--}30\text{ s}$
  - $T_2$: $30\text{--}60\text{ s}$
  - $T_3$: $60\text{--}90\text{ s}$
  - $T_4$: $90\text{--}120\text{ s}$
  - $T_5$: $120\text{--}150\text{ s}$
  - $T_6$: $150\text{--}180\text{ s}$

- **Total Conditions:** **8 conditions** ($4 \times 2$), counterbalanced via an $8 \times 8$ Williams Latin Square ($N = 16$ participants = 2 complete balanced cycles).

---

## 3. Hardware & Host Setup
- **Host System:** macOS 26.6.2 (25G83) on Apple Silicon (M2).
- **VR Headset:** Meta Quest 3S (referred to as Meta Vision 3 S) + Quest Touch Plus Controllers.
- **Physiological Sensor:** Polar H10 chest strap (130 Hz ECG, Heart Rate in BPM, RR-intervals in ms via Bluetooth Low Energy / BLE).
- **Quest 3S Deployment Pipeline:** Unity standalone Android APK on Quest 3S receiving wireless UDP packets from the Mac Python bridge over local 5 GHz Wi-Fi / hotspot (port `5005`).

---

## 4. Decisions & Status Tracker
- [x] **Design Type:** Within-Subjects $4 \times 2$ factorial design (8 conditions: Visual, Audio, Haptic, Combined × Normal 0% / Faster +20%), counterbalanced via $8 \times 8$ Williams Latin Square ($N = 16$, selectable as `P01`–`P16` directly in the Quest 3S Experimenter Setup Menu).
- [x] **Manipulation Magnitude:** Normal ($0\%$, phase-locked to QRS R-peaks) vs. Faster ($+20\%$ offset).
- [x] **Trial & Washout Timing:** Trial-Specific Baseline Design per condition:
  1. **Baseline:** 30 s pre-stimulus baseline (validated via Munoz et al., 2015).
  2. **Stimulus Exposure ("Manipuliertes Feedback"):** 180 s (3 min), analyzed in $6 \times 30\text{ s}$ epochs ($T_1\text{--}T_6$) relative to the 30 s baseline ($T_0$).
  3. **Questionnaire & Break / Washout:** ~60 s in-VR survey & rest before next condition (bilingual **Deutsch / English** selectable by the experimenter at startup, logged in `session_metadata.json`).
  - **Total VR Session Duration:** $8 \times 4.5\text{ min} \approx 36\text{ min}$.
- [x] **Experimenter→Participant Handoff & Quest 3S Deployment:** App launches on the isolated **Experimenter Setup Screen** (Participant `1–16`, Language `Deutsch / English`, Mode default `FullStudy_4x2`, live Polar H10 status + Quest local IP:5005). Clicking *"Umgebung laden (An Teilnehmer)"* reveals the Forest Clearing with a clean, blinded **Participant Ready** board in DE/EN where the participant starts when ready. Quest 3S APK build via `VR Study/Build Quest 3S Android APK` (`StudyBuildTools.cs`) and cross-platform data pull via `analysis/pull_quest_study_data.py`. `polar_udp_bridge.py` (`bleak`) is cross-platform (macOS, Windows 10/11, Linux).
- [x] **Dependent Variables (DVs):**
  - Physiological (per 30 s bin): $\Delta\text{HR}$ (mean BPM shift vs. 30 s baseline), $\Delta\text{RMSSD}$ (primary ultra-short HRV metric per Munoz et al., 2015), $\Delta\text{SDNN}$ (window-matched 30 s comparison).
  - Subjective (post-condition): 2AFC discrimination ("Did it match your heartbeat?"), Perceived HR visual slider (30–140 BPM), SAM (Valence & Arousal), short SSQ/FMS.
  - Task/Scenario in VR: Seated/standing passive observation in a serene, neutral nature environment (no locomotion).
- [x] **Technical Stack & Architecture:** Documented in [Google Doc Specification](https://docs.google.com/document/d/1dHm4Yygn9Af6Jc8HSLo8wOU_TzT_wBg1wsY2C96ijOU/edit).
  - **Game Engine:** Unity 6.3 LTS (`6000.3.28f1`) with Built-in Render Pipeline in `VR Template/`.
  - **XR Runtime (added 2026-12-07):** `com.unity.xr.management` `4.7.0` + `com.unity.xr.openxr` `1.16.1` (Android: OpenXR + Meta Quest feature group, Meta Quest Touch Plus Controller Profile). Required for head/controller tracking and `SendHapticImpulse` haptics on Quest 3S; without it the APK ran as a flat 2D app and haptics never fired. OpenXR does not auto-track the camera: `StudyEnvironmentRig.cs` applies the HMD pose (`XRNode.CenterEye`) to `Main Camera` in `Update` + `Application.onBeforeRender` and requests a `Floor` tracking origin (fallback: origin lifted to posture eye height). VR comfort tuning: in-VR board `vrTheaterScale = 0.8` (≈55° wide at 1.65 m, was 1.28 ≈ 80°); `PeripheralHeartbeatVignette` XR-only lens compensation (`vrRadiusScale = 0.74`, darkening ×1.6, desaturation ×1.4) because the desktop-tuned periphery fell on the hidden/blurry Quest lens edge — desktop preview unchanged. VR laser uses the OpenXR aim/pointer pose (`usePointerAimPose`, grip-pose fallback). Test-run modes: B / left Menu / Esc = instant save & exit to summary (`quickExitInTestRuns`); `FullStudy_3x2` keeps the confirm dialog. Haptic intensity raised after Quest pilot (S1 peak Subtle/Balanced/Pronounced = 0.58/0.88/1.00, S2 relative 0.60/0.70/0.74, envelope 1.00/0.72/0.42). Quest audio: `HeartbeatAudioEngine` loops an inaudible keep-alive source (`keepAudioOutputAlive`) and preloads all clips, because Unity's audio output suspension froze `dspTime` during silent baselines and `PlayScheduled` beats stayed silent (the "Enable Output Suspension" checkbox is editor-only and irrelevant for Quest). Beat diagnostics logged as `[HeartbeatAudioEngine] beat#…`.
  - **VR Study Environment (`VR Template/Assets/Scenes/ForestClearingStudy.unity`):** Bright, sunlit, zero-locomotion forest clearing ("Waldlichtung") generated via `VR Template/Assets/Editor/ForestClearingBuilder.cs` with:
    - `StudyPlayerRig` / `StudyEnvironmentRig` (first-person torso & stylized hands with closed wrists/forearms, seated/standing posture support, `UnityEngine.XR` head & Touch Plus controller tracking + desktop preview controls).
    - `StudyAnchors`: `PlayerSpawnPoint`, `FutureTask_GazeZone` (reserved clear forward arc at `6.0 m`, $\pm 38^\circ$, hosting `ControllerPointerTargetTask` for the `3.0 s` controller-pointer target fixation side task), and `Questionnaire_UIAnchor` (`2.2 m` eye level).
    - `StudySystems`: `PolarUDPReceiver` (port `5005`), `HeartbeatFeedbackController` (Visual HUD / Audio / S1-S2 Haptic via `HeartbeatHapticEngine` + Real `0%` / Faster `+20%`), `StudyProtocolConfig` (`30 s` baseline + `180 s` stimulus in `30 s` ANOVA epochs + `60 s` washout), `StudySessionManager`, `StudyDataLogger`, and `InVRQuestionnaireDisplay`.
  - **Active Integration & Testing Branch (`test`, branched off `main`):**
    - **Environment & Data Collection:** Procedural tangent-space normal maps (`MeadowDetail_Normal.png`, `BirchBark_Normal.png`, `PineBark_Normal.png`, `MossyRock_Normal.png`) + dual-frequency ground tiling (`VRStudy_VertexColorGround.shader`), botanical alpha-cutout canopies (`BirchLeafSprig.png`, `OakLeafSprig.png`, `PineNeedleBough.png` with `VRStudy_RealisticFoliageCutout.shader` & `addshadow`), `CloudPuffCluster.png` cumulus clouds, multi-participant orchestration & logging (`WilliamsLatinSquare.cs`, `StudySessionManager.cs`, `StudyDataLogger.cs`, `merge_and_check_study_data.py`), and guides (`docs/STUDY_DATA_COLLECTION_GUIDE.md`, `docs/VR_REALISM_AND_QUEST3S_GUIDE.md`).
    - **Audio Test Run, Interactive Board & 360° Rig Rotation:** Adds `StudyRunMode` (`AudioTestRun_Quick` default for 2-block Audio walkthroughs, `AudioTestRun_RealTime`, `FullStudy_3x2`), interactive 5-screen world-space board (`InVRQuestionnaireDisplay.cs`) with gaze-aligned placement (`alignToGazeWhenShown`, `boardDistanceMeters = 2.2`), full 360° root-rig rotation (`StudyEnvironmentRig.cs`, VR 45° snap-turn default + Desktop Q/E/arrows/drag), bidirectional Experimenter Console sync, blind presentation, and explicit Exit Conditions (completion debrief, FMS `>= 12` safety abort, `Esc`/VR Menu/B pause & abort).
    - **Polar H10 Sync & Reliability Fixes:** Soft-Lock PLL (`predictionLeadMs = 25`) + outlier-safe 130 Hz R-peak/RR estimator + anti-burst `dt`/timer guard (`PolarUDPReceiver.cs`), lockout-free RR artifact filter (`StudyDataLogger.cs`, 7-beat window + 3-beat re-anchor), live console `Sync Err` & dry-strap warning telemetry (`StudySessionManager.cs`), 6-profile deterministic verifier (`PolarSyncVerifier.cs`), end-to-end test run + filter regression verifier (`StudyTestRunVerifier.cs`), and post-run beat audit (`analysis/check_beat_sync.py`).
    - **Realistic Peripheral Visual Vignette & Standalone Fullscreen UI (`feature/realistic-heartbeat-visual`):** Stereo-safe clip-space vascular vignette (`VRStudy_PeripheralHeartbeatVignette.shader` + `PeripheralHeartbeatVignette.cs`) driven by a single smooth BPM-adaptive pulse wave (unimodal swell & fade, no double-blink), `Subtle`/`Balanced`/`Pronounced` presets, `VisualTestRun_Quick` 2-block walkthrough mode, `VisualFeedbackVerifier.cs`, isolated standalone fullscreen menu/survey (`InVRQuestionnaireDisplay.cs` + `VRStudy_CrispFont.shader`), and Quest-3S-budgeted forest environment polish (315 instanced trees across 4 rings, 1024×1024 dual-normal ground/bark textures, dedicated rock/wood maps, 4,000 grass tufts, 460 clustered wildflowers, backlit foliage translucency, `ENV_PERF_VERIFY_PASS`: 273k tris / 163 shadow casters).
    - **Realistic S1/S2 Haptic Engine (`feature/realistic-heartbeat-haptic`):** `HeartbeatHapticEngine.cs` replaces the old fixed-delay dual-pulse coroutine: Touch Plus LRA S1→S2 vibrotactile heartbeat sharing the audio engine's Weissler BPM-adaptive systolic interval, 3-segment attack/decay envelope per thump (S2 softer, ≥ 25 ms S1/S2 gap, BPM-adaptive thump compression), `Subtle`/`Balanced`/`Pronounced` presets, `BothHands`/`LeftHandOnly`/`RightHandOnly` routing, `hapticGain` on `HeartbeatFeedbackController`, immediate stop on modality exit/pause/focus loss, `HapticTestRun_Quick` 2-block walkthrough mode, console controls, and `HapticFeedbackVerifier.cs` (`HAPTIC_VERIFY_PASS`).
    - **Realistic S1/S2 Audio Engine (`feature/realistic-heartbeat-audio`):** `HeartbeatAudioEngine.cs` with 4-voice `AudioSettings.dspTime` `PlayScheduled` scheduling, Weissler BPM-adaptive systolic S1→S2 timing (`ComputeSystolicIntervalSec`), non-repeating Fisher-Yates round-robin across 36 mastered 48 kHz mono WAVs in 3 profiles (`Organic_ElevenLabs` default, `Stethoscope_PhysioNet` from PhysioNet 2016 `a0012`, `Interoceptive_Warm`), micro-humanization, and `AudioFeedbackVerifier.cs`.
    - **Controller-Pointer Side Task (`feature/controller-pointer-task`, branched off `origin/feature/quest-openxr-vr`):** `ControllerPointerTargetTask.cs` + `XRControllerPointerUtility.cs` attached to `FutureTask_GazeZone`, spawning calm, non-pulsing, silent/non-haptic light points at `6.0 m` (`±28°` horizontal, `-4°..+14°` elevation) requiring a `3.0 s` continuous controller-pointer hold (OpenXR aim/pointer pose in VR with `0.14 s` tremor grace & smooth decay; mouse/center ray in desktop preview), automatically hidden on survey/pause/exit, wired into `StudySessionManager.cs` + `ForestClearingBuilder.cs` + `ForestClearingStudy.unity`, logging `pointer_task_events.csv` via `StudyDataLogger.cs`, and verified via `PointerTargetTaskVerifier.cs`. macOS/desktop standalone builds save study data to `~/Documents/VRHeartbeatStudy_Data/` (fallback to `Application.persistentDataPath/StudyData`; Quest 3S and Unity Editor paths unchanged).
  - **Polar H10 Connection Architecture:** Mac Python BLE Bridge (`bleak` / CoreBluetooth) streaming low-latency JSON packets via UDP (`5005`) to Unity (`polar-ble-bridge/polar_udp_bridge.py` & `VR Template/Assets/Scripts/HeartRate/PolarUDPReceiver.cs`).

---

## 5. Instructions for Subchats & Subagents
1. **Always adhere to the setup defined in this file** when writing code, designing experiments, drafting questionnaires, or creating analysis scripts.
2. **If a subchat makes a binding change** to the study setup or architecture, update Section 2–4 of this `AGENTS.md` file (or report back to the Master Chat `09d80b88-f59b-420f-9ac8-4d14e5889362`) so all other chats stay aligned.
