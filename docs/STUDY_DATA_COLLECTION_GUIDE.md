# Leitfaden: Studiendurchführung & Datenerhebung (VR Heartbeat Biofeedback Study)

Dieser Leitfaden beschreibt den kompletten Ablauf der empirischen Datenerhebung für mehrere Versuchspersonen in der Unity-Szene [`ForestClearingStudy.unity`](../VR%20Template/Assets/Scenes/ForestClearingStudy.unity), abgestimmt auf das $3 \times 2$-Within-Subjects-Studiendesign mit 30-Sekunden-Zeitfenstern.

---

## 1. Studiendesign im Überblick

- **Design:** $3 \times 2$ Within-Subjects faktorielles Design + Zeitfaktor (`7` Epochen pro Bedingung)
- **Faktor A — Feedback-Modalität (3 Stufen):**
  1. `Visual`: Game-Style periphere Puls-Vignette am äußeren Sichtfeldrand (`PeripheralHeartbeatVignette`, zentrales Blickfeld bleibt komplett frei)
  2. `Audio`: Naturalistischer Lub-Dub-Herzschlag-Sound über `HeartbeatAudioEngine` (sample-genaues `AudioSettings.dspTime`-Scheduling, BPM-adaptives S1→S2-Systolenintervall nach Weissler, 6-fach Round-Robin in 3 Profilen: `Organic_ElevenLabs` Standard, `Stethoscope_PhysioNet` klinisch, `Interoceptive_Warm`)
  3. `Haptic`: Physiologischer S1/S2-Vibrations-Herzschlag auf den Meta Quest Touch Plus Controllern über `HeartbeatHapticEngine` (gleiches Weissler-S1→S2-Intervall wie Audio, geformte Anschlag-/Abkling-Hüllkurve aus 3 Impuls-Segmenten pro Schlag, S2 weicher als S1, Presets `Subtle` / `Balanced` / `Pronounced`, beide Hände standardmäßig)
- **Faktor B — Frequenzmanipulation (2 Stufen):**
  1. `Real_Normal (0%)`: Prädiktiv R-Peak-phasengekoppeltes Echtzeit-Feedback ohne Drift
  2. `Faster_Plus20 (+20%)`: Beschleunigtes Feedback mit $1.20 \times \text{aktueller Herzfrequenz}$
- **Zeitstruktur pro Bedingung (~4,5 Min):**
  1. **Pre-Stimulus Baseline ($T_0$, `30 s`):** Ruhige Waldlichtung ohne Biofeedback
  2. **Manipuliertes Feedback (`180 s`, im Inspector bis `240 s` anpassbar):** Segmentiert in strikt fensterbegrenzte 30-s-Epochen ($T_1 \dots T_6$ bzw. $T_8$), validiert nach **Munoz et al. (2015)**
  3. **Fragebogen & Washout (`60 s`):** Post-Condition-Kurzfragebogen in VR (`Questionnaire_UIAnchor`) + Erholungspause vor der nächsten Bedingung

---

## 2. Counterbalancing ($6 \times 6$ Williams Latin Square)

Implementiert in [`WilliamsLatinSquare.cs`](../VR%20Template/Assets/Scripts/Study/WilliamsLatinSquare.cs). Jede der 6 Bedingungen steht gleich oft an jeder Position und geht jeder anderen Bedingung genau gleich oft unmittelbar voraus (Carryover-Balance, ideal für $N = 18$ oder $N = 24$):

| Reihe | Probanden-IDs | 1. Bed. | 2. Bed. | 3. Bed. | 4. Bed. | 5. Bed. | 6. Bed. |
|---|---|---|---|---|---|---|---|
| **Row 1** | `P01, P07, P13, P19` | `Vis_Real` | `Vis_Fast` | `Hap_Fast` | `Aud_Real` | `Hap_Real` | `Aud_Fast` |
| **Row 2** | `P02, P08, P14, P20` | `Vis_Fast` | `Aud_Real` | `Vis_Real` | `Aud_Fast` | `Hap_Fast` | `Hap_Real` |
| **Row 3** | `P03, P09, P15, P21` | `Aud_Real` | `Aud_Fast` | `Vis_Fast` | `Hap_Real` | `Vis_Real` | `Hap_Fast` |
| **Row 4** | `P04, P10, P16, P22` | `Aud_Fast` | `Hap_Real` | `Aud_Real` | `Hap_Fast` | `Vis_Fast` | `Vis_Real` |
| **Row 5** | `P05, P11, P17, P23` | `Hap_Real` | `Hap_Fast` | `Aud_Fast` | `Vis_Real` | `Aud_Real` | `Vis_Fast` |
| **Row 6** | `P06, P12, P18, P24` | `Hap_Fast` | `Vis_Real` | `Hap_Real` | `Vis_Fast` | `Aud_Fast` | `Aud_Real` |

---

## 3. Labor-Ablauf (SOP pro Versuchsperson)

1. **Polar H10 & UDP-Bridge starten:**
   - Brustgurt befeuchten und anlegen; Bridge auf dem Mac starten (`./Start_Polar_H10.command` bzw. `python3 polar-ble-bridge/polar_udp_bridge.py --ip <QUEST_IP_ODER_127.0.0.1> --port 5005`).
   - Im Testlauf ohne Gurt kann im Experimenter-Panel alternativ **Offline Sim HR Fallback** aktiviert werden (wird im Export mit `simulated_data=true` markiert).
2. **Unity-Szene starten & Versuchsleiter-Konsole öffnen:**
   - Szene [`ForestClearingStudy.unity`](../VR%20Template/Assets/Scenes/ForestClearingStudy.unity) starten.
   - Auf dem Mac-Desktop **`Tab`** oder **`H`** drücken, um die **Experimenter Console** (`StudySessionManager`) einzublenden (in der Quest-VR-Brille bleibt dieses Overlay automatisch unsichtbar).
3. **Proband anlegen:**
   - `Participant ID` eingeben (z. B. `P04`) — die Williams-Reihe wird automatisch zugewiesen (bei Bedarf manuell änderbar).
   - Sitz-/Steh-Haltung wählen (`Seated` / `Standing`), optionale Notiz eintragen und **`Start Participant Session`** klicken.
4. **Durchgänge `1/6` bis `6/6`:**
   - **`Start Condition X/6`** starten → automatisch läuft `30 s` Baseline ($T_0$) und geht nahtlos in `180 s` Feedback ($T_1 \dots T_6$) über.
   - Nach Abschluss des Feedbacks blendet sich vor der Versuchsperson das ruhige Welt-Fragebogen-Board (`Questionnaire_UIAnchor`) ein.
   - Antworten entweder vom Versuchsleiter in der Konsole eintragen (spiegeln sich live auf dem VR-Board) oder direkt per rechtem Quest-Controller (Stick + Trigger) eingeben lassen.
   - Nach `Save Response & Continue` sind alle Daten sofort auf die Festplatte geflusht; die nächste Bedingung steht bereit.

---

## 4. Speicherorte & Dateiformate (Export)

Pro Session wird automatisch ein eindeutiger, absturzsicherer Ordner angelegt (jede Zeile wird sofort geflusht):
- **Im Unity Editor:** `heartbeat/VR Template/StudyData/<ParticipantID>_<YYYYMMDD_HHmmss>/`
- **Als Standalone-Build auf Quest 3S:** `<Application.persistentDataPath>/StudyData/<ParticipantID>_<YYYYMMDD_HHmmss>/`

Alle Dezimalzahlen verwenden zwingend **Invariant Culture (Punkt `.` als Dezimaltrenner)**.

### Enthaltene Dateien pro Session

1. **`session_metadata.json`:** Probanden-ID, Williams-Reihe, komplette Bedingungsfolge, Start-/Endzeit (UTC ISO-8601), Status (`in_progress` / `completed` / `ended_early`), Haltung, Timing-Parameter, `completed_trials`, Notizen.
2. **`epochs_anova.csv`** *(Hauptdatei für $3 \times 2 \times 7$ Repeated-Measures ANOVA)*:
   - Schlüsselspalten: `participant_id`, `latin_square_row`, `trial_index`, `condition_code`, `modality`, `speed_condition`, `phase`, `epoch_index`, `epoch_label` (`T0_Baseline`, `T1`..`T6`)
   - Qualitäts-Flags: `nn_count`, `rejected_rr_count`, `contact_ok_pct`, `valid_epoch`, `simulated_data`
   - Physiologische DVs (strikt fensterbegrenzt auf das jeweilige 30-s-Fenster!):
     - `mean_hr_bpm`, `mean_rr_ms`, `rmssd_ms`, `sdnn_ms`, `pnn50_pct`
     - `delta_hr_bpm`, `delta_rmssd_ms`, `delta_sdnn_ms` (Differenz gegenüber $T_0$ derselben Bedingung)
     - `presented_bpm_mean` (tatsächlich dargebotene Biofeedback-Frequenz)
3. **`subjective_responses.csv`** *(Subjektive DVs nach jeder Bedingung)*:
   - `matched_real_heartbeat` (2AFC: `true`/`false`), `discrimination_correct`, `perceived_hr_bpm` (30–140), `actual_trial_mean_hr_bpm`, `presented_trial_mean_hr_bpm`, `perceived_minus_actual_bpm`, `sam_valence` (1–9), `sam_arousal` (1–9), `fms_sickness` (0–20), `washout_duration_s`, `notes`.
4. **`rr_intervals_raw.csv`:** Jedes einzelne RR-Intervall mit Zeitstempel, Epoche, `accepted_nn` (Artefaktfilter aktiv) und Hautkontakt-Status — für nachträgliche manuelle Nachprüfung oder Frequenzbereichs-HRV.
5. **`feedback_events.csv`:** Jeder ausgespielte visuelle, akustische oder haptische Herzschlag-Impuls inkl. `true_bpm`, `manipulated_bpm` und `prediction_error_ms`.

---

## 5. Fensterbegrenzte HRV-Berechnung & Artefaktfilter

[`StudyDataLogger.cs`](../VR%20Template/Assets/Scripts/Study/StudyDataLogger.cs) verwendet **nicht** den rollierenden 60-Schläge-Puffer aus dem Debug-UI, da dieser zwischen Epochen überlappen würde. Stattdessen gilt:
- Bei jedem Epochenwechsel ($T_0 \to T_1 \to \dots \to T_6$) wird ein sauberer Epochen-Akkumulator zurückgesetzt.
- Nur physiologisch plausible Intervalle (`300 ms <= RR <= 2000 ms`, entsprechend `30..200 BPM`) mit maximal `±25 %` Abweichung vom Median der letzten 15 gültigen NN-Intervalle werden als `accepted_nn=true` gezählt.
- `valid_epoch=true` erfordert in vollen 30-s-Fenstern mindestens `15` akzeptierte NN-Intervalle sowie `>= 85 %` Sensorkontakt.

---

## 6. Daten-Audit & Zusammenführung für R / Python / JASP

Das Skript [`analysis/merge_and_check_study_data.py`](../analysis/merge_and_check_study_data.py) prüft alle Session-Ordner und erzeugt fertige Master-Tabellen:

```bash
python3 analysis/merge_and_check_study_data.py "VR Template/StudyData"
```

Ausgabe unter `VR Template/StudyData/_merged/`:
- `merged_epochs_anova.csv`
- `merged_subjective.csv`
- Konsolenbericht über Vollständigkeit (`6/6` Bedingungen), ungültige/simulierte Epochen, Latin-Square-Verteilung und erste Mittelwerte ($\Delta\text{HR}$, $\Delta\text{RMSSD}$).

---

## 7. Audio-Testlauf, Inter-Block-Umfrage & Exit-Bedingungen (`feature/audio-test-run-survey`)

Auf dem Branch `feature/audio-test-run-survey` startet die Szene standardmäßig im Modus **`AudioTestRun_Quick`** (Audio-only Testlauf, 2 Blöcke), sodass der gesamte Studienfluss am Stück durchlaufen werden kann, während die volle $3 \times 2$-Struktur vollständig erhalten bleibt:

### A. Auswählbare Ablauf-Modi (`StudyRunMode`)
- **`AudioTestRun_Quick` (Standard auf diesem Branch):** 2 Audio-Blöcke (`Aud_Real` & `Aud_Fast`, per Reihenparität ausbalanciert) mit verkürzten Testzeiten (`10 s` Baseline $T_0$ $\rightarrow$ `30 s` Audio-Feedback in $3 \times 10\text{ s}$-Epochen $T_1\dots T_3$ $\rightarrow$ `15 s` Umfrage ohne Warte-Zwang). Gesamtdauer ca. 2 Minuten; falls kein Polar H10 per UDP streamt, greift automatisch der Offline-HR-Simulator (`70 BPM` mit RSA-Variation).
- **`AudioTestRun_RealTime`:** Dieselben 2 Audio-Blöcke mit den regulären Studien-Zeitfenstern (`30 s` Baseline, `180 s` Feedback in $6 \times 30\text{ s}$-Epochen, `60 s` Washout).
- **`VisualTestRun_Quick` / `HapticTestRun_Quick`:** Dieselbe Kurzstruktur wie `AudioTestRun_Quick`, aber mit 2 Visual-Blöcken (`Vis_Real` & `Vis_Fast`) bzw. 2 Haptik-Blöcken (`Hap_Real` & `Hap_Fast`). Für den Haptik-Testlauf beide Controller locker in den Händen halten lassen.
- **`FullStudy_3x2`:** Alle 6 Bedingungen des $6 \times 6$ Williams Latin Square (`Visual`, `Audio`, `Haptic` $\times$ `Real_Normal` / `Faster_Plus20`).

### B. Interaktive Zwischenumfrage (In-VR & Desktop)
- Zwischen den Blöcken erscheint automatisch das Welt-Board (`Questionnaire_UIAnchor`, `2.2 m` vor dem Probanden). Während Baseline und Feedback bleibt das Board ausgeblendet, damit die Waldlichtung ungestört wirkt.
- **Verblindung:** Während laufender Blöcke und auf der Umfrage wird nie verraten, ob `0%` oder `+20%` aktiv war. Der Schätzwert-Slider für den gefühlten Puls startet neutral bei `70 BPM` (kein Anchoring an den echten Puls).
- **Bedienung:**
  - **Desktop:** Buttons anklicken, Slider mit linker Maustaste ziehen, oder per Tastatur (`↑`/`↓` Zeile wählen, `←`/`→` Wert ändern, `Enter`/`Space` bestätigen). Die Kameradrehung pausiert auf dem Board automatisch (`Rechtsklick + Ziehen` dreht weiter).
  - **Quest 3S VR:** Laserpointer vom rechten Controller + Trigger zum Klicken/Ziehen, alternativ rechter Thumbstick + `A`/Trigger.
  - **Versuchsleiter-Konsole (`Tab` / `H`):** Änderungen in der Konsole und auf dem 3D-Board synchronisieren sich bidirektional in Echtzeit.

### C. Haptisches Feedback (Quest Touch Plus) prüfen
- **Versuchsleiter-Konsole (`Tab` / `H`):** `Haptic Pulse` (`Subtle` / `Balanced` / `Pronounced`), `Haptic Hand` (`Both` / `Left` / `Right`), `Haptic Gain` und Button `Test Haptic` (spielt einen vollständigen S1/S2-Schlag mit dem aktuellen Puls). Die Anzeige `[n/2 Controller]` zeigt, wie viele Controller Vibration unterstützen (orange = keiner gefunden → Controller aufwecken).
- Beim Verlassen der Haptik-Bedingung, bei Pause, Abbruch oder App-Fokusverlust wird jede laufende Vibration sofort gestoppt.
- Automatischer Check (Edit Mode, ohne Headset): `VRHeartbeatStudy.Editor.HapticFeedbackVerifier.VerifyHapticHeartbeatEngine` → `HAPTIC_VERIFY_PASS`.

### D. Definierte Exit-Bedingungen
1. **Regulärer Abschluss (`status = "completed"`):** Nach dem letzten Block werden alle CSVs & `session_metadata.json` geschlossen und eine Debriefing-Übersicht (Ist-Puls vs. Schätzung, 2AFC-Treffer, Speicherpfad) angezeigt.
2. **FMS-Sicherheitsabbruch (`status = "aborted_fms_safety"`):** Erreicht das Unwohlsein in einer Zwischenumfrage `fms_sickness >= 12` (konfigurierbar über `fmsSafetyAbortThreshold`), speichert das System die Antwort zuerst und zeigt eine Sicherheitsabfrage zum sofortigen Beenden.
3. **Manueller Ausstieg / Not-Aus (`status = "aborted_by_user"`):** Jederzeit über **`Esc`** (Desktop), **`Menü` / `B`** (VR-Controller) oder den Button **`Abbrechen (Exit)`** erreichbar. Der aktuelle Durchgang wird pausiert und Audio stummgeschaltet; nach Bestätigung werden offene Epochen sauber abgeschlossen und alle bisher erfassten Daten gespeichert.

---

## 8. Vorbereitung für die spätere Fixations-/Blickaufgabe

- Der Platzhalter **`StudyAnchors/FutureTask_GazeZone`** (`(0, 1.55, 6.0)`) reserviert einen komplett baum- und blendfreien Sichtkorridor (`±38°` horizontal, `-6°..+16°` vertikal).
- Für die spätere Implementierung genügt es, auf die C#-Events von `StudySessionManager` zu abonnieren:
  - `OnTrialStarted(int trialNum, StudyConditionSpec cond)`
  - `OnSessionStateChanged(SessionState state)` (`Running_Baseline` / `Running_Feedback` → Zielpunkte aktivieren; `Questionnaire_Washout` → Zielpunkte ausblenden).
