# Architektur, Dateireferenz & Wissenschaftliche Grundlagen (VR Heartbeat Study)

Dieses Dokument ist die zentrale Gesamtübersicht für das Repository **`heartbeat`** (Branch `development`). Es dokumentiert alle aktiven Python- und C#-Skripte, die Custom-Shader, die mathematisch-physiologischen Konzepte (Bluetooth-LE-Übertragung, R-Zacken-Detektion, Soft-Lock PLL, Artefakt-Filterung, Ultra-Short-HRV) sowie die zugrunde liegenden medizinischen Paper und Richtlinien.

---

## 1. Signal- & Studien-Pipeline im Überblick

```text
Polar H10 Brustgurt
  ├─ BLE GATT 0x2A37 (BPM, Hautkontakt, RR in 1/1024 s)
  └─ BLE Polar PMD (130 Hz 24-Bit Roh-EKG in µV)
          │
          ▼  (polar_udp_bridge.py via bleak / CoreBluetooth)
    UDP JSON (Port 5005)
          │
          ▼  (PolarUDPReceiver.cs — Hintergrund-Thread + 130 Hz Sample-Clock)
  QRS-Detektor + Soft-Lock PLL (25 ms Lead, 0.78–1.22× RR Guard)
          ├── Real (0%) / Faster (+20%) Beat-Trigger ──▶ HeartbeatFeedbackController
          │                                                ├─ Visual: PeripheralHeartbeatVignette
          │                                                ├─ Audio:  HeartbeatAudioEngine (S1/S2 dspTime)
          │                                                └─ Haptic: Quest Touch Plus Dual-Pulse
          └── Raw RR & Beat Events ──────────────────────▶ StudyDataLogger (30-s-Epochen T0..T6)
                                                            ├─ Artefakt-Filter (300–2000 ms, ±25 % Median, 3-Beat-Re-Anchor)
                                                            └─ Export: epochs_anova.csv, subjective_responses.csv,
                                                                       rr_intervals_raw.csv, feedback_events.csv
```

---

## 2. Wissenschaftliche & medizinische Quellen (inkl. lokale PDFs)

### Lokal heruntergeladene Open-Access-Volltexte (`docs/papers/`)

| Datei | Autoren & Titel | Rolle im Projekt |
|---|---|---|
| [`Munoz_2015_UltraShort_HRV_Validity_PLOS_ONE.pdf`](papers/Munoz_2015_UltraShort_HRV_Validity_PLOS_ONE.pdf) | **Muñoz, M. L., van Roon, A., Riese, H., Thio, C., Oostenbroek, E., Westrik, I., et al. (2015).** *Validity of (Ultra-)Short Recordings for Heart Rate Variability Measurements.* PLOS ONE, 10(9): e0138921. DOI: [`10.1371/journal.pone.0138921`](https://doi.org/10.1371/journal.pone.0138921) · `PMC4586454` | Begründet die **30-Sekunden-Epochen** (`T0_Baseline` + `T1..T6`), **RMSSD** als primäre Ultra-Short-HRV-Metrik und den strikten Vergleich gleich langer 30-s-Fenster für **SDNN**. |
| [`Shaffer_Ginsberg_2017_HRV_Metrics_Norms_Frontiers.pdf`](papers/Shaffer_Ginsberg_2017_HRV_Metrics_Norms_Frontiers.pdf) | **Shaffer, F. & Ginsberg, J. P. (2017).** *An Overview of Heart Rate Variability Metrics and Norms.* Frontiers in Public Health, 5:258. DOI: [`10.3389/fpubh.2017.00258`](https://doi.org/10.3389/fpubh.2017.00258) · `PMC5624990` | Referenzwerk zu Zeitbereichs-HRV (`RMSSD`, `SDNN`, `pNN50`), Vergleichbarkeit von Aufnahme-Längen (24 h vs. 5 min vs. Ultra-Short) und physiologischen Normbereichen. |

### Weitere maßgebliche Paper & Richtlinien (DOI / PMC)

| Thema | Quelle | Anwendung im Code |
|---|---|---|
| **HRV-Standards & NN-Metriken** | **Task Force of ESC & NASPE (1996).** *Heart rate variability: Standards of measurement, physiological interpretation, and clinical use.* Circulation 93(5):1043–1065 / Eur Heart J 17(3):354–381. DOI: [`10.1161/01.cir.93.5.1043`](https://doi.org/10.1161/01.cir.93.5.1043) | Definition normaler NN-Intervalle, Berechnungsformeln für Mean HR, RMSSD, SDNN und pNN50 in `StudyDataLogger.cs` und `HRVCalculator`. |
| **Polar H10 Validierung** | **Gilgen-Ammann, R., Schweizer, T., & Wyss, T. (2019).** *RR interval signal quality of a heart rate monitor and an ECG Holter at rest and during exercise.* Eur J Appl Physiol 119(7):1525–1532. DOI: [`10.1007/s00421-019-04142-5`](https://doi.org/10.1007/s00421-019-04142-5) · **Schaffarczyk, M. et al. (2022).** *Validity of the Polar H10 Sensor for Heart Rate Variability Analysis.* Sensors 22(17):6536 (`PMC9459793`) | Empirische Validierung des Polar H10 Brustgurts (99,6 % RR-Signalqualität; hohe Übereinstimmung zu 12-Kanal-/Holter-EKG für lineare HRV-Metriken). |
| **RR-Artefaktkorrektur** | **Lipponen, J. A. & Tarvainen, M. P. (2019).** *A robust algorithm for heart rate variability time series artefact correction using novel beat classification.* J Med Eng Technol 43(3):173–181. DOI: [`10.1080/03091902.2019.1640306`](https://doi.org/10.1080/03091902.2019.1640306) | Basis des lokalen Median-Artefaktfilters (`±25 %` Toleranz zum 7-Beat-Median/Vorgänger) inkl. Schutz gegen Lockout bei echten HF-Wechseln. |
| **Echtzeit-QRS-Detektion** | **Pan, J. & Tompkins, W. J. (1985).** *A Real-Time QRS Detection Algorithm.* IEEE Trans Biomed Eng BME-32(3):230–236. DOI: [`10.1109/TBME.1985.325532`](https://doi.org/10.1109/TBME.1985.325532) | Grundlage für Hochpass-/Steigungs-Filterung, adaptive Schwelle und Refraktärzeit (`260–420 ms`) auf dem 130-Hz-EKG. |
| **Systolische S1→S2-Zeitintervalle** | **Weissler, A. M., Harris, W. S., & Schoenfeld, C. D. (1968).** *Systolic Time Intervals in Heart Failure in Man.* Circulation 37(2):149–159. DOI: [`10.1161/01.cir.37.2.149`](https://doi.org/10.1161/01.cir.37.2.149) | Lineare HF-Abhängigkeit der elektromechanischen Systole (`QS2 = 546 - 2.1 · HR`), abgebildet in `HeartbeatAudioEngine.ComputeSystolicIntervalSec`. |
| **Klinische Herzton-Datenbank** | **Liu, C., Springer, D., Clifford, G. D. et al. (2016).** *An open access database for the evaluation of heart sound algorithms.* Physiological Measurement 37(12):2181–2213. | Quelle für das klinische Profil `Stethoscope_PhysioNet` (`training-a/a0012.wav`, ODC-By v1.0). |
| **Carryover-Counterbalancing** | **Williams, E. J. (1949).** *Experimental designs balanced for the estimation of residual effects of treatments.* Aust J Sci Res A 2:149–168. | Mathematische Basis der `6×6` Williams-Latin-Square-Reihenfolge (`WilliamsLatinSquare.cs`). |

---

## 3. Vollständige Dateireferenz (Skripte, Shader & Dokumente)

### A. Bluetooth-LE-Bridge & Audio-Bank (`polar-ble-bridge/`)

1. **[`polar-ble-bridge/polar_udp_bridge.py`](../polar-ble-bridge/polar_udp_bridge.py)**
   - **Aufgabe:** Verbindet sich auf macOS via `bleak`/CoreBluetooth mit dem Polar H10, empfängt parallel Standard-GATT-Herzfrequenz/RR (`0x2A37`), Akkustand (`0x2A19`) und den proprietären Polar-PMD-130-Hz-EKG-Stream (`fb005c80-...`), berechnet rollende HRV-Kennwerte und streamt JSON-Pakete per UDP (`Port 5005`) an Unity (inkl. `--simulate`-Modus).
   - **Konzepte:** Bluetooth SIG GATT `1/1024 s` RR-Dekodierung (`(raw_rr / 1024) * 1000 ms`), 24-Bit-Little-Endian-µV-EKG-Dekodierung, `RealTimeRPeakDetector` (adaptive Schwelle + `280 ms` Refraktärzeit), `HRVCalculator` (60-Schlag-Fenster für RMSSD/SDNN/pNN50, Plausibilität `300–2000 ms`).
   - **Quellen:** Bluetooth SIG HR Profile `0x180D`/`0x2A37`, Polar BLE SDK (PMD Service), Pan & Tompkins (1985), Task Force (1996).
   - **Warum es funktioniert:** Entkoppelt BLE-I/O vollständig vom Unity-Frameloop und liefert neben den gemittelten Geräte-BPM echte 1/1024-s-RR-Intervalle sowie 130-Hz-Roh-EKG-Wellenformen mit minimaler Latenz.

2. **[`polar-ble-bridge/build_heartbeat_audio_bank.py`](../polar-ble-bridge/build_heartbeat_audio_bank.py)**
   - **Aufgabe:** Erzeugt und verifiziert (`--verify`) die 36 mono-normalisierten 48-kHz/16-Bit-WAV-Dateien (`6× S1` + `6× S2`) für die drei Profile `Organic_ElevenLabs`, `Stethoscope_PhysioNet` und `Interoceptive_Warm`.
   - **Konzepte:** Biquad-Hoch-/Tiefpass-Mastering, Onset-Trimming (`<= 5 ms`), RMS-Lautheitsabgleich (`S1 > S2`) sowie Dual-Device-EQ (Sub-Bass für Kopfhörer + 145–165 Hz Klarheit für Quest-3S-Bügellautsprecher).
   - **Quellen:** Liu et al. (2016) / PhysioNet 2016 (`a0012`).
   - **Warum es funktioniert:** Getrennte S1- und S2-One-Shots ohne Vorlaufstille erlauben exaktes `dspTime`-Scheduling ohne künstliches Pitch-Shifting.

3. **[`polar-ble-bridge/generate_heartbeat_wavs.py`](../polar-ble-bridge/generate_heartbeat_wavs.py)**
   - **Aufgabe:** Synthetisiert die drei Fallback-/Legacy-One-Shot-WAVs (`Heartbeat_1_Internal_Deep.wav`, `Heartbeat_2_Stethoscope_Real.wav`, `Heartbeat_3_SubThump_Multimodal.wav`) bei 48 kHz ohne führende Stille (`0.360 s` Gesamtdauer).
   - **Konzepte:** Kaskadierte 1-Pol-RC-Tief-/Hochpassfilter, gedämpfte Sinus-Formanten und `4 ms` End-Fade-Out.
   - **Warum es funktioniert:** Garantiert klickfreie, latenzfreie Fallback-Clips direkt ab `t = 0.000 s`.

---

### B. Signalempfang, R-Zacken-Sync & Diagnose (`VR Template/Assets/Scripts/HeartRate/`)

4. **[`PolarUDPReceiver.cs`](../VR%20Template/Assets/Scripts/HeartRate/PolarUDPReceiver.cs)**
   - **Aufgabe:** Thread-sicherer UDP-Empfänger in Unity (`Port 5005`), 130-Hz-EKG-Zeitachsen-Rekonstruktion, QRS-Detektor, Ausreißerschutz, Soft-Lock PLL (`Real` 0 %) und Intervall-Kompression (`Faster` +20 % / `Slower` -20 %).
   - **Konzepte:**
     - *Asymmetrische Sample-Clock-Korrektur (`AppendTimedEcg`):* zieht frühe Pakete mit Gain `0.75` nach und dämpft verzögerte BLE-Queues (`0.015`), extrapoliert bei Paketverlusten (`diff > 0.38 s`).
     - *QRS-Detektor (`DetectRPeakSample`):* Hochpass (`rawUv - _detBaseline`) + Slope-Energie (`|hp| + 0.65 · slope`), adaptive Schwelle (`>= 85 µV`) und Refraktärzeit `Clamp(0.45 · refRr, 0.26 s, 0.42 s)`.
     - *Ausreißersichere RR-Referenz (`GetPhysiologicalReferenceRrSec`):* 3-Beat-Median der R-Zacken-Abstände (`_peakRrSec`), geprüft gegen `[0.30, 1.65] s` und `[0.65, 1.40] × bpmRr`, Fallback auf sauberes GATT-RR (`_cleanGattRrSec`) bzw. `60 / trueBpm`.
     - *Soft-Lock PLL (`UpdateRealModePLL`):* `predictionLeadMs = 25 ms`, sanfte Phasenkorrektur (`pllPhaseGain = 0.55`, max. Slew `0.18 × RR`) und harte Intervallgrenzen `[0.78, 1.22] × RR` gegen Doppel-/Aussetzer-Beats.
   - **Quellen:** Pan & Tompkins (1985), Gilgen-Ammann et al. (2019), Schaffarczyk et al. (2022).
   - **Warum es funktioniert:** Selbst bei 560-ms-BLE-Bursts oder einzelnen trockenen Elektroden-Spikes (z. B. `1874 ms`) bleibt der Herzschlag-Trigger stabil phasenverriegelt und erzeugt nach Pausen keine Beat-Salven (`dt <= 0.1 s`, Carry-over `<= 0.5 × Target`).

5. **[`HeartRateDebugUI.cs`](../VR%20Template/Assets/Scripts/HeartRate/HeartRateDebugUI.cs)**
   - **Aufgabe:** Diagnose-HUD (`PolarH10TestScene`) mit Live-130-Hz-EKG-Oszilloskop und zeitlich abgeglichenem Vergleichsgraph zwischen echtem EKG und emittierten Feedback-Schlägen.
   - **Konzepte:** Ringpuffer-Projektion über `CopyTimedEcgHistory` und `CopyBeatHistory` mit `graphDisplayDelaySec = 0.65 s`.
   - **Warum es funktioniert:** Macht die Phasenlage zwischen realer R-Zacke und künstlichem Stimulus direkt sichtbar.

---

### C. Biofeedback-Modalitäten, Rig & Fullscreen-UI (`VR Template/Assets/Scripts/Study/`)

6. **[`HeartbeatAudioEngine.cs`](../VR%20Template/Assets/Scripts/Study/HeartbeatAudioEngine.cs)**
   - **Aufgabe:** Sample-genauer dualer Herzton-Synthesizer (`S1` + `S2`) mit 4-Stimmen-`AudioSource`-Pool, 3 Profilen, Fisher-Yates-Round-Robin ohne Wiederholung und Mikro-Variation (`±1.2 %` Pitch, `±5 %` Gain).
   - **Konzepte:** `AudioSettings.dspTime + PlayScheduled`, Weissler-adaptive Systolenzeit `ComputeSystolicIntervalSec(bpm) = Clamp(0.375 - 0.00175 · bpm, 0.150, min(0.285, 0.42 · RR))`.
   - **Quellen:** Weissler et al. (1968), Liu et al. (2016).
   - **Warum es funktioniert:** Das DSP-Scheduling eliminiert Unity-Frame-Jitter, während die Weissler-Formel das `S1→S2`-Intervall bei hohen BPM (`+20 %`) physiologisch verkürzt, sodass die Diastole sauber getrennt bleibt.

7. **[`PeripheralHeartbeatVignette.cs`](../VR%20Template/Assets/Scripts/Study/PeripheralHeartbeatVignette.cs)** *(+ [`VRStudy_PeripheralHeartbeatVignette.shader`](../VR%20Template/Assets/Environment/Shaders/VRStudy_PeripheralHeartbeatVignette.shader))*
   - **Aufgabe:** Steuert die periphere Gefäß-Vignette für die `Visual`-Bedingung (3 Presets: `Subtle`, `Balanced`, `Pronounced`; zentrales Sichtfeld bleibt komplett frei).
   - **Konzepte:** Unimodale, BPM-adaptive arterielle Pulswelle ohne sekundäres Nachblinken (`EvaluateArterialPulseEnvelope`), stereosicheres Clip-Space-Quad (`UNITY_VERTEX_OUTPUT_STEREO`).
   - **Warum es funktioniert:** Vermeidet zentrales Verdecken der Waldlichtung sowie binokulare Disparitätsartefakte auf der Quest 3S.

8. **[`HeartbeatFeedbackController.cs`](../VR%20Template/Assets/Scripts/Study/HeartbeatFeedbackController.cs)**
   - **Aufgabe:** Zentrale Schaltstelle für Faktor A (`Visual`, `Audio`, `Haptic`, `None_Baseline`) und Faktor B (`Real_Normal`, `Faster_Plus20`), Controller-Dual-Pulse-Haptik (`Lub` `0.65` / `90 ms` → `150 ms` Pause → `Dub` `0.42` / `70 ms`) sowie Offline-Simulator (`70 BPM`).
   - **Konzepte:** Event-Entkopplung von `PolarUDPReceiver.OnHeartbeatTriggered` zu allen Modalitäten inkl. `OnFeedbackBeatEmitted`-Logging-Hook.
   - **Warum es funktioniert:** Garantierte Stummschaltung in Baseline/Umfrage und sofortiges Umschalten ohne Drift.

9. **[`InVRQuestionnaireDisplay.cs`](../VR%20Template/Assets/Scripts/Study/InVRQuestionnaireDisplay.cs)** *(+ [`VRStudy_CrispFont.shader`](../VR%20Template/Assets/Environment/Shaders/VRStudy_CrispFont.shader))*
   - **Aufgabe:** Isolierte Fullscreen-/VR-Theater-Oberfläche für die 5 Bildschirme (`StartMenu`, `BetweenBlocksReady`, `InterBlockSurvey`, `ExitConfirm`, `ExitSummary`). Blendet beim Öffnen `ForestEnvironment`, Nebel, Skybox und Avatar aus.
   - **Konzepte:** Dynamische Frustum-Skalierung auf dem Desktop (`LateUpdate`), gaze-zentrierte Theater-Skalierung in VR, 2AFC + HR-Slider (`30–140 BPM`, neutraler Start `70 BPM`) + SAM Valenz/Arousal (`1–9`) + FMS (`0–20`), sowie 4×4-Footprint-Supersampling im `VRStudy_CrispFont.shader` über `ddx`/`ddy`.
   - **Warum es funktioniert:** Vermeidet visuelle Ablenkung durch die Umgebung, Verankerungsverzerrung (neutraler Startwert) und verpixelte/ausgebrochene Schrift bei Downsampling.

10. **[`StudyEnvironmentRig.cs`](../VR%20Template/Assets/Scripts/Study/StudyEnvironmentRig.cs)**
    - **Aufgabe:** Erstperson-VR-/Desktop-Rig ohne Lokomotion (Sitz-/Stehhöhe `1.25 m` / `1.65 m`, 360°-Root-Rotation via Snap/Smooth-Turn oder Maus/Tastatur, Avatar-Körper & Hände werden während UI-Einblendung sauber ausgeblendet).
    - **Warum es funktioniert:** Verhindert Cybersickness durch fehlende virtuelle Bewegung und verhindert auf dem Desktop versehentliches Wegdrehen während des Fragebogens.

11. **[`StudyZoneGizmo.cs`](../VR%20Template/Assets/Scripts/Study/StudyZoneGizmo.cs)**
    - **Aufgabe:** Reine Editor-Gizmos für die reservierte vordere Blickzone (`6.0 m`, `±38°`) und das UI-Panel ohne Laufzeit-Overhead.

---

### D. Protokoll, Design & Daten-Logging (`VR Template/Assets/Scripts/Study/`)

12. **[`WilliamsLatinSquare.cs`](../VR%20Template/Assets/Scripts/Study/WilliamsLatinSquare.cs)**
    - **Aufgabe:** Deterministisches `6×6` Williams Latin Square für alle `3×2`-Bedingungen (`Vis_Real`, `Vis_Fast`, `Aud_Real`, `Aud_Fast`, `Hap_Real`, `Hap_Fast`) plus paritätsbalancierte 2-Block-Testläufe (`Audio`/`Visual`).
    - **Quellen:** Williams (1949).
    - **Warum es funktioniert:** Jede Bedingung folgt exakt gleich oft auf jede andere und steht gleich oft an jeder Position (ausgeglichene Sequenz- und Carryover-Effekte).

13. **[`StudyProtocolConfig.cs`](../VR%20Template/Assets/Scripts/Study/StudyProtocolConfig.cs)**
    - **Aufgabe:** Protokoll-Timing-Konfiguration (`30 s` Baseline `T0`, `180 s` Feedback in `30 s`-Epochen `T1..T6`, `60 s` Washout) und Standalone-Fallback ohne `StudySessionManager`.
    - **Quellen:** Muñoz et al. (2015).

14. **[`StudySessionManager.cs`](../VR%20Template/Assets/Scripts/Study/StudySessionManager.cs)**
    - **Aufgabe:** Orchestriert komplette Multi-Probanden-Durchläufe (`AudioTestRun_Quick`, `VisualTestRun_Quick`, `AudioTestRun_RealTime`, `FullStudy_3x2`), wechselt Zustände, syncronisiert Entwürfe mit der Experimenter Console (`Tab`/`H`), überwacht Abbruchbedingungen (reguläres Ende, `FMS >= 12` Sicherheitsstopp, `Esc`/VR-Menü) und speist den Offline-HR-Simulator inkl. respiratorischer Sinusarrhythmie.
    - **Warum es funktioniert:** Trennt Probanden-UI strikt von der Verblindung/Steuerung der Versuchsleitung und schließt Datenströme bei jedem Exit-Pfad deterministisch ab.

15. **[`StudyDataLogger.cs`](../VR%20Template/Assets/Scripts/Study/StudyDataLogger.cs)**
    - **Aufgabe:** Absturzsicheres per-Probanden-Logging in `session_metadata.json`, `epochs_anova.csv`, `subjective_responses.csv`, `rr_intervals_raw.csv` und `feedback_events.csv` (jeweils mit `AutoFlush`).
    - **Konzepte:**
      - *Artefaktfilter (`RecordSingleRR`):* `300–2000 ms`, `0.55–1.55 × bpmRr`, max. `±25 %` Abweichung vom Median der letzten 7 gültigen Intervalle oder vom direkten Vorgänger.
      - *Lockout-freies Re-Anchoring:* Nach 3 aufeinanderfolgenden konsistenten Schlägen (`±20 %` untereinander) wird das Medianfenster auf das neue Niveau verankert (`_pendingShiftRr`).
      - *Epochen-Metriken:* `Mean HR`, `Mean RR`, `RMSSD`, `SDNN`, `pNN50` sowie `Δ`-Werte relativ zu `T0_Baseline`; Qualitätsflags `minValidNnFor30s = 15`, `minContactPct = 85 %`.
    - **Quellen:** Muñoz et al. (2015), Task Force (1996), Shaffer & Ginsberg (2017), Lipponen & Tarvainen (2019).
    - **Warum es funktioniert:** Verhindert einerseits, dass Gurt-Aussetzer die empfindliche RMSSD-Varianz verzerren, und verhindert andererseits, dass schnelle echte Pulsänderungen dauerhaft blockiert werden.

---

### E. Szenen-Builder, Verifier & Post-Run-Analyse

16. **[`ForestClearingBuilder.cs`](../VR%20Template/Assets/Editor/ForestClearingBuilder.cs)**
    - **Aufgabe:** Prozeduraler Editor-Generator für `ForestClearingStudy.unity` (Boden-/Rinden-/Fels-Texturen & Normal Maps, 315 instanziierte Bäume, Gras/Wildblumen, Avatar, Studio-Anker und verdrahtete Systeme im Quest-3S-Dreiecks-/Shadow-Budget).
17. **[`PolarSyncVerifier.cs`](../VR%20Template/Assets/Editor/PolarSyncVerifier.cs)**
    - **Aufgabe:** Deterministischer 6-Profil-Stresstest für `PolarUDPReceiver` (Ruhe, Dry-Strap-Spikes, HR-Rampe, starker BLE-Jitter, `+20%`, Pause/Resume ohne Burst).
18. **[`AudioFeedbackVerifier.cs`](../VR%20Template/Assets/Editor/AudioFeedbackVerifier.cs)**
    - **Aufgabe:** Verifiziert alle 36 Audio-WAVs, Weissler-S1→S2-Kurve (`45–140 BPM`), Round-Robin ohne Wiederholung, `dspTime`-Scheduling und sofortiges Stoppen bei Modalitätswechsel.
19. **[`VisualFeedbackVerifier.cs`](../VR%20Template/Assets/Editor/VisualFeedbackVerifier.cs)**
    - **Aufgabe:** Prüft unimodale Puls-Hüllkurve, freies zentrales 40-%-Sichtfeld per Render-Pixel-Audit, `VisualTestRun_Quick`-Ablauf und Quest-3S-Performance-Budget (`< 320k` Tris, `<= 190` Shadow Casters, 1 Licht).
20. **[`StudyTestRunVerifier.cs`](../VR%20Template/Assets/Editor/StudyTestRunVerifier.cs)**
    - **Aufgabe:** End-to-End-Integrationstest für Fullscreen-UI-Isolation, 2-Block-Testlauf, FMS-Sicherheitsabbruch (`>= 12`), Pause/Resume, manuelles Beenden und Lockout-Freiheit des RR-Filters.
21. **[`analysis/check_beat_sync.py`](../analysis/check_beat_sync.py)**
    - **Aufgabe:** Post-Run-Audit einer Session auf Dropouts (`dt > 1.35 × erwartet`), Double-Beats (`dt < 0.72 × erwartet`), `prediction_error_ms`-Verteilung und `accepted_nn`-Quote.
22. **[`analysis/merge_and_check_study_data.py`](../analysis/merge_and_check_study_data.py)**
    - **Aufgabe:** Prüft alle Probanden-Ordner auf Vollständigkeit, Counterbalancing-Balance, Dezimalformat und führt sie in `epochs_anova_master.csv` und `subjective_responses_master.csv` (für R/JASP/SPSS/pingouin) zusammen.

---

### F. Custom-Shader (`VR Template/Assets/Environment/Shaders/`) & weitere Guides

- **UI & Feedback:** [`VRStudy_CrispFont.shader`](../VR%20Template/Assets/Environment/Shaders/VRStudy_CrispFont.shader) (4×4-Footprint-Supersampling für scharfen Text), [`VRStudy_PeripheralHeartbeatVignette.shader`](../VR%20Template/Assets/Environment/Shaders/VRStudy_PeripheralHeartbeatVignette.shader) (stereosichere periphere Pulswelle), [`VRStudy_HeartbeatHUD.shader`](../VR%20Template/Assets/Environment/Shaders/VRStudy_HeartbeatHUD.shader) (Legacy-HUD-Material).
- **Waldlichtung (Quest 3S optimiert):** [`VRStudy_VertexColorGround.shader`](../VR%20Template/Assets/Environment/Shaders/VRStudy_VertexColorGround.shader), [`VRStudy_RealisticFoliageCutout.shader`](../VR%20Template/Assets/Environment/Shaders/VRStudy_RealisticFoliageCutout.shader), [`VRStudy_SunlitFoliage.shader`](../VR%20Template/Assets/Environment/Shaders/VRStudy_SunlitFoliage.shader), [`VRStudy_GrassBlades.shader`](../VR%20Template/Assets/Environment/Shaders/VRStudy_GrassBlades.shader), [`VRStudy_SunShaft.shader`](../VR%20Template/Assets/Environment/Shaders/VRStudy_SunShaft.shader).
- **Weitere Guides:** [`STUDY_DATA_COLLECTION_GUIDE.md`](STUDY_DATA_COLLECTION_GUIDE.md) · [`VR_REALISM_AND_QUEST3S_GUIDE.md`](VR_REALISM_AND_QUEST3S_GUIDE.md) · [`ATTRIBUTION.md`](../VR%20Template/Assets/Resources/Audio/Heartbeats/ATTRIBUTION.md).
