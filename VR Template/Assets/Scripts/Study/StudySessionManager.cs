using System;
using UnityEngine;
using UnityEngine.XR;

namespace VRHeartbeatStudy
{
    public enum SessionState
    {
        Idle_Setup = 0,
        Running_Baseline = 1,
        Running_Feedback = 2,
        Questionnaire_Washout = 3,
        BetweenTrials_Ready = 4,
        Session_Completed = 5
    }

    /// <summary>
    /// End-to-end multi-participant orchestrator for the 3x2 within-subjects + 30 s epoch ANOVA design.
    /// Manages Williams Latin Square counterbalancing, per-epoch HRV window logging,
    /// mirrored in-VR questionnaire & washout timing, and the Desktop Experimenter Console (Tab / H).
    /// </summary>
    public class StudySessionManager : MonoBehaviour
    {
        [Header("Study References")]
        public StudyProtocolConfig protocolConfig;
        public HeartbeatFeedbackController feedbackController;
        public PolarUDPReceiver polarReceiver;
        public StudyEnvironmentRig environmentRig;
        public ForestAmbientAudio ambientAudio;
        public StudyDataLogger dataLogger;
        public InVRQuestionnaireDisplay questionnaireDisplay;

        [Header("Participant & Protocol Configuration")]
        public string participantId = "P01";
        [Range(0, 5)]
        public int latinSquareRow = 0;
        public bool autoAssignRowFromParticipantId = true;
        public string sessionNotes = string.Empty;

        [Header("Experimenter Desktop Console (Toggle Tab or H)")]
        public bool showExperimenterConsole = false;

        public SessionState CurrentState { get; private set; } = SessionState.Idle_Setup;
        public int CurrentTrialIndex { get; private set; } // 0-based (0..5)
        public int CurrentEpochIndex { get; private set; } = -1;
        public float PhaseElapsedSec { get; private set; }

        public event Action<SessionState> OnSessionStateChanged;
        public event Action<int, StudyConditionSpec> OnTrialStarted;
        public event Action<StudyDataLogger.EpochMetricsSummary> OnEpochFinalized;

        private StudyConditionSpec[] _trialSequence;
        private StudyDataLogger.SubjectiveTrialResponse _draftResponse = StudyDataLogger.SubjectiveTrialResponse.CreateDefault();
        private float _simRrTimer;
        private float _simPhaseCounter;
        private double _trialFeedbackTrueHrSum;
        private int _trialFeedbackTrueHrCount;
        private double _trialFeedbackPresHrSum;
        private int _trialFeedbackPresHrCount;
        private float _lastTrialActualHr;
        private float _lastTrialPresentedHr;

        private GUIStyle _boxStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _headerStyle;

        private float BaselineDurationSec => protocolConfig != null ? protocolConfig.baselineDurationSec : 30f;
        private float FeedbackDurationSec => protocolConfig != null ? protocolConfig.feedbackDurationSec : 180f;
        private float EpochDurationSec => protocolConfig != null ? protocolConfig.epochDurationSec : 30f;
        private float WashoutDurationSec => protocolConfig != null ? protocolConfig.washoutDurationSec : 60f;
        private int TotalFeedbackEpochs => Mathf.Max(1, Mathf.CeilToInt(FeedbackDurationSec / Mathf.Max(1f, EpochDurationSec)));

        private void Awake()
        {
            if (protocolConfig == null) protocolConfig = FindFirstObjectByType<StudyProtocolConfig>();
            if (feedbackController == null) feedbackController = FindFirstObjectByType<HeartbeatFeedbackController>();
            if (polarReceiver == null) polarReceiver = FindFirstObjectByType<PolarUDPReceiver>();
            if (environmentRig == null) environmentRig = FindFirstObjectByType<StudyEnvironmentRig>();
            if (ambientAudio == null) ambientAudio = FindFirstObjectByType<ForestAmbientAudio>();
            if (dataLogger == null) dataLogger = FindFirstObjectByType<StudyDataLogger>();
            if (questionnaireDisplay == null) questionnaireDisplay = FindFirstObjectByType<InVRQuestionnaireDisplay>();

            if (autoAssignRowFromParticipantId)
            {
                latinSquareRow = WilliamsLatinSquare.GetRowIndexForParticipant(participantId);
            }
            _trialSequence = WilliamsLatinSquare.GetSequenceForRow(latinSquareRow);
        }

        private void OnEnable()
        {
            if (polarReceiver != null)
            {
                polarReceiver.OnPacketReceived.AddListener(HandlePolarPacketReceived);
            }
            if (feedbackController != null)
            {
                feedbackController.OnFeedbackBeatEmitted += HandleFeedbackBeatEmitted;
            }
            if (questionnaireDisplay != null)
            {
                questionnaireDisplay.OnResponseSubmitted += SubmitQuestionnaireResponse;
            }
        }

        private void OnDisable()
        {
            if (polarReceiver != null)
            {
                polarReceiver.OnPacketReceived.RemoveListener(HandlePolarPacketReceived);
            }
            if (feedbackController != null)
            {
                feedbackController.OnFeedbackBeatEmitted -= HandleFeedbackBeatEmitted;
            }
            if (questionnaireDisplay != null)
            {
                questionnaireDisplay.OnResponseSubmitted -= SubmitQuestionnaireResponse;
            }
        }

        public void StartParticipantSession(string overrideParticipantId = null, int? overrideLatinRow = null)
        {
            if (!string.IsNullOrWhiteSpace(overrideParticipantId))
            {
                participantId = overrideParticipantId.Trim();
            }

            if (overrideLatinRow.HasValue)
            {
                autoAssignRowFromParticipantId = false;
                latinSquareRow = ((overrideLatinRow.Value % 6) + 6) % 6;
            }
            else if (autoAssignRowFromParticipantId)
            {
                latinSquareRow = WilliamsLatinSquare.GetRowIndexForParticipant(participantId);
            }

            _trialSequence = WilliamsLatinSquare.GetSequenceForRow(latinSquareRow);
            CurrentTrialIndex = 0;
            CurrentEpochIndex = -1;
            PhaseElapsedSec = 0f;

            PostureMode posture = environmentRig != null ? environmentRig.postureMode : PostureMode.Seated;
            if (dataLogger != null)
            {
                dataLogger.StartSession(
                    participantId,
                    latinSquareRow,
                    posture,
                    BaselineDurationSec,
                    FeedbackDurationSec,
                    EpochDurationSec,
                    WashoutDurationSec,
                    sessionNotes
                );
            }

            if (feedbackController != null)
            {
                feedbackController.SetCondition(FeedbackModality.None_Baseline, FeedbackSpeed.Real_Normal);
            }
            questionnaireDisplay?.SetVisible(false);
            SetState(SessionState.BetweenTrials_Ready);
        }

        public void StartCurrentTrial()
        {
            if (_trialSequence == null)
            {
                _trialSequence = WilliamsLatinSquare.GetSequenceForRow(latinSquareRow);
            }
            if (CurrentState == SessionState.Idle_Setup)
            {
                StartParticipantSession();
            }
            if (CurrentTrialIndex >= _trialSequence.Length)
            {
                SetState(SessionState.Session_Completed);
                return;
            }

            StudyConditionSpec cond = _trialSequence[CurrentTrialIndex];
            PhaseElapsedSec = 0f;
            CurrentEpochIndex = 0;
            _simRrTimer = 0f;
            _trialFeedbackTrueHrSum = 0.0;
            _trialFeedbackTrueHrCount = 0;
            _trialFeedbackPresHrSum = 0.0;
            _trialFeedbackPresHrCount = 0;

            if (feedbackController != null)
            {
                feedbackController.SetCondition(FeedbackModality.None_Baseline, cond.Speed);
            }
            questionnaireDisplay?.SetVisible(false);

            dataLogger?.BeginEpoch(CurrentTrialIndex + 1, cond, "Baseline", 0, "T0_Baseline");
            SetState(SessionState.Running_Baseline);
            OnTrialStarted?.Invoke(CurrentTrialIndex + 1, cond);
        }

        public void FinishCurrentPhaseEarly()
        {
            if (CurrentState == SessionState.Running_Baseline)
            {
                TransitionBaselineToFeedback();
            }
            else if (CurrentState == SessionState.Running_Feedback)
            {
                TransitionFeedbackToQuestionnaire();
            }
        }

        public void SubmitQuestionnaireResponse(StudyDataLogger.SubjectiveTrialResponse response)
        {
            if (CurrentState != SessionState.Questionnaire_Washout) return;

            StudyConditionSpec cond = GetCurrentCondition();
            dataLogger?.RecordSubjectiveResponse(
                CurrentTrialIndex + 1,
                cond,
                _lastTrialActualHr,
                _lastTrialPresentedHr,
                response,
                PhaseElapsedSec
            );

            questionnaireDisplay?.SetVisible(false);
            CurrentTrialIndex++;
            CurrentEpochIndex = -1;
            PhaseElapsedSec = 0f;

            if (CurrentTrialIndex >= _trialSequence.Length)
            {
                dataLogger?.CloseSession("completed");
                SetState(SessionState.Session_Completed);
            }
            else
            {
                SetState(SessionState.BetweenTrials_Ready);
            }
        }

        public void AbortAndRestartCurrentTrial()
        {
            if (CurrentState != SessionState.Running_Baseline &&
                CurrentState != SessionState.Running_Feedback &&
                CurrentState != SessionState.Questionnaire_Washout)
            {
                return;
            }

            if (CurrentEpochIndex >= 0 && dataLogger != null)
            {
                dataLogger.FinalizeEpoch(EpochDurationSec);
            }
            questionnaireDisplay?.SetVisible(false);
            if (feedbackController != null)
            {
                feedbackController.SetCondition(FeedbackModality.None_Baseline, FeedbackSpeed.Real_Normal);
            }
            StartCurrentTrial();
        }

        public void EndSessionEarly()
        {
            if (CurrentEpochIndex >= 0 && dataLogger != null)
            {
                dataLogger.FinalizeEpoch(EpochDurationSec);
            }
            if (feedbackController != null)
            {
                feedbackController.SetCondition(FeedbackModality.None_Baseline, FeedbackSpeed.Real_Normal);
            }
            questionnaireDisplay?.SetVisible(false);
            dataLogger?.CloseSession("ended_early");
            CurrentEpochIndex = -1;
            PhaseElapsedSec = 0f;
            SetState(SessionState.Idle_Setup);
        }

        public StudyConditionSpec GetCurrentCondition()
        {
            if (_trialSequence == null || _trialSequence.Length == 0)
            {
                _trialSequence = WilliamsLatinSquare.GetSequenceForRow(latinSquareRow);
            }
            int idx = Mathf.Clamp(CurrentTrialIndex, 0, _trialSequence.Length - 1);
            return _trialSequence[idx];
        }

        public StudyDataLogger.SubjectiveTrialResponse GetDraftResponse() => _draftResponse;

        public void SetDraftResponse(StudyDataLogger.SubjectiveTrialResponse response)
        {
            _draftResponse = response;
            RefreshQuestionnaireBoard();
        }

        private void Update()
        {
            if (!XRSettings.isDeviceActive && (Input.GetKeyDown(KeyCode.Tab) || Input.GetKeyDown(KeyCode.H)))
            {
                showExperimenterConsole = !showExperimenterConsole;
            }

            if (CurrentState == SessionState.Running_Baseline)
            {
                PhaseElapsedSec += Time.unscaledDeltaTime;
                UpdateSimulatedRRStream();

                if (PhaseElapsedSec >= BaselineDurationSec)
                {
                    TransitionBaselineToFeedback();
                }
            }
            else if (CurrentState == SessionState.Running_Feedback)
            {
                PhaseElapsedSec += Time.unscaledDeltaTime;
                UpdateSimulatedRRStream();

                int targetEpoch = Mathf.Clamp(
                    Mathf.FloorToInt(PhaseElapsedSec / Mathf.Max(0.5f, EpochDurationSec)) + 1,
                    1,
                    TotalFeedbackEpochs
                );

                if (targetEpoch > CurrentEpochIndex)
                {
                    FinalizeActiveEpoch();
                    CurrentEpochIndex = targetEpoch;
                    dataLogger?.BeginEpoch(
                        CurrentTrialIndex + 1,
                        GetCurrentCondition(),
                        "Feedback",
                        CurrentEpochIndex,
                        $"T{CurrentEpochIndex}"
                    );
                }

                if (PhaseElapsedSec >= FeedbackDurationSec)
                {
                    TransitionFeedbackToQuestionnaire();
                }
            }
            else if (CurrentState == SessionState.Questionnaire_Washout)
            {
                PhaseElapsedSec += Time.unscaledDeltaTime;
                RefreshQuestionnaireBoard();
            }
        }

        private void TransitionBaselineToFeedback()
        {
            FinalizeActiveEpoch();
            StudyConditionSpec cond = GetCurrentCondition();
            PhaseElapsedSec = 0f;
            CurrentEpochIndex = 1;

            dataLogger?.BeginEpoch(CurrentTrialIndex + 1, cond, "Feedback", 1, "T1");
            if (feedbackController != null)
            {
                feedbackController.SetCondition(cond.Modality, cond.Speed);
            }
            SetState(SessionState.Running_Feedback);
        }

        private void TransitionFeedbackToQuestionnaire()
        {
            FinalizeActiveEpoch();
            CurrentEpochIndex = -1;
            PhaseElapsedSec = 0f;

            _lastTrialActualHr = _trialFeedbackTrueHrCount > 0
                ? (float)(_trialFeedbackTrueHrSum / _trialFeedbackTrueHrCount)
                : (polarReceiver != null ? polarReceiver.TrueBpm : 70f);

            _lastTrialPresentedHr = _trialFeedbackPresHrCount > 0
                ? (float)(_trialFeedbackPresHrSum / _trialFeedbackPresHrCount)
                : _lastTrialActualHr;

            if (feedbackController != null)
            {
                feedbackController.SetCondition(FeedbackModality.None_Baseline, FeedbackSpeed.Real_Normal);
            }

            _draftResponse = StudyDataLogger.SubjectiveTrialResponse.CreateDefault();
            _draftResponse.perceivedHrBpm = Mathf.Clamp(Mathf.RoundToInt(_lastTrialActualHr > 0f ? _lastTrialActualHr : 70f), 30, 140);
            if (questionnaireDisplay != null)
            {
                questionnaireDisplay.SetVisible(true);
                RefreshQuestionnaireBoard();
            }
            SetState(SessionState.Questionnaire_Washout);
        }

        private void FinalizeActiveEpoch()
        {
            if (dataLogger == null || CurrentEpochIndex < 0) return;

            float targetDur = CurrentEpochIndex == 0 ? BaselineDurationSec : EpochDurationSec;
            StudyDataLogger.EpochMetricsSummary summary = dataLogger.FinalizeEpoch(targetDur);
            if (summary.epochIndex >= 1 && summary.meanHrBpm > 0f)
            {
                _trialFeedbackTrueHrSum += summary.meanHrBpm;
                _trialFeedbackTrueHrCount++;
                if (summary.presentedBpmMean > 0f)
                {
                    _trialFeedbackPresHrSum += summary.presentedBpmMean;
                    _trialFeedbackPresHrCount++;
                }
            }
            OnEpochFinalized?.Invoke(summary);
        }

        private void HandlePolarPacketReceived(PolarHeartRatePacket packet)
        {
            if (CurrentState != SessionState.Running_Baseline && CurrentState != SessionState.Running_Feedback)
            {
                return;
            }
            dataLogger?.RecordPolarPacket(packet);
        }

        private void HandleFeedbackBeatEmitted(float trueBpm, float manipulatedBpm, bool simulated)
        {
            if (CurrentState != SessionState.Running_Feedback) return;
            float predErr = polarReceiver != null ? polarReceiver.LastPredictionErrorMs : float.NaN;
            dataLogger?.RecordFeedbackBeat(trueBpm, manipulatedBpm, predErr, simulated);
        }

        private void UpdateSimulatedRRStream()
        {
            if (feedbackController == null || !feedbackController.useSimulatedFallbackWhenNoUDP) return;
            if (polarReceiver != null && polarReceiver.IsReceivingData) return;

            float baseBpm = Mathf.Max(40f, feedbackController.simulatedBpm);
            _simRrTimer += Time.unscaledDeltaTime;
            float nominalInterval = 60f / baseBpm;
            if (_simRrTimer >= nominalInterval)
            {
                _simRrTimer -= nominalInterval;
                _simPhaseCounter += 0.65f;
                // Realistic respiratory sinus arrhythmia (+/- 22 ms variation) for non-zero HRV during offline tests
                float rrMs = (60000f / baseBpm) + Mathf.Sin(_simPhaseCounter) * 22f + Mathf.Cos(_simPhaseCounter * 1.7f) * 8f;
                int bpm = Mathf.RoundToInt(60000f / Mathf.Max(300f, rrMs));
                dataLogger?.RecordSyntheticRRInterval(rrMs, bpm);
            }
        }

        private void RefreshQuestionnaireBoard()
        {
            if (questionnaireDisplay == null) return;
            float remaining = Mathf.Max(0f, WashoutDurationSec - PhaseElapsedSec);
            questionnaireDisplay.UpdateView(
                CurrentTrialIndex + 1,
                _trialSequence != null ? _trialSequence.Length : WilliamsLatinSquare.ConditionCount,
                GetCurrentCondition(),
                remaining,
                _draftResponse,
                allowVrControllerInput: true
            );
        }

        private void SetState(SessionState next)
        {
            if (CurrentState == next) return;
            CurrentState = next;
            OnSessionStateChanged?.Invoke(next);
        }

        private void OnGUI()
        {
            if (XRSettings.isDeviceActive || !showExperimenterConsole) return;

            EnsureGuiStyles();
            const float width = 412f;
            float height = Mathf.Min(Screen.height - 32f, 640f);
            GUILayout.BeginArea(new Rect(Screen.width - width - 16f, 16f, width, height));
            GUILayout.BeginVertical(_boxStyle);

            GUILayout.Label("<b>VR Heartbeat Study — Experimenter Console</b>  <i>(Tab / H)</i>", _headerStyle);
            DrawPolarTelemetryLine();
            GUILayout.Space(4);

            if (CurrentState == SessionState.Idle_Setup)
            {
                DrawSetupPanel();
            }
            else if (CurrentState == SessionState.Session_Completed)
            {
                DrawCompletedPanel();
            }
            else
            {
                DrawActiveSessionPanel();
            }

            GUILayout.EndVertical();
            GUILayout.EndArea();
        }

        private void DrawPolarTelemetryLine()
        {
            bool udpOk = polarReceiver != null && polarReceiver.IsReceivingData;
            bool simFallback = feedbackController != null && feedbackController.useSimulatedFallbackWhenNoUDP && !udpOk;
            string source = udpOk
                ? (polarReceiver.IsSimulated ? "<color=#FFD54F>UDP SIM</color>" : "<color=#66BB6A>POLAR H10 BLE</color>")
                : (simFallback ? "<color=#81D4FA>OFFLINE SIM HR</color>" : "<color=#EF5350>NO POLAR UDP</color>");

            int bpm = udpOk ? polarReceiver.TrueBpm : (feedbackController != null ? Mathf.RoundToInt(feedbackController.simulatedBpm) : 0);
            float rr = udpOk ? polarReceiver.LatestRrMs : (bpm > 0 ? 60000f / bpm : 0f);
            string contact = !udpOk ? "-" : (polarReceiver.SensorContact ? "<color=#66BB6A>OK</color>" : "<color=#FFA726>NO</color>");
            string batt = (polarReceiver != null && polarReceiver.BatteryPct >= 0) ? $"{polarReceiver.BatteryPct}%" : "-";

            GUILayout.Label($"<b>Sensor:</b> {source} | <b>HR:</b> {bpm} BPM | <b>RR:</b> {rr:F0} ms | <b>Contact:</b> {contact} | <b>Batt:</b> {batt}", _labelStyle);
        }

        private void DrawSetupPanel()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Participant ID:", _labelStyle, GUILayout.Width(105));
            string nextId = GUILayout.TextField(participantId, 24);
            if (nextId != participantId)
            {
                participantId = nextId;
                if (autoAssignRowFromParticipantId)
                {
                    latinSquareRow = WilliamsLatinSquare.GetRowIndexForParticipant(participantId);
                    _trialSequence = WilliamsLatinSquare.GetSequenceForRow(latinSquareRow);
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label($"Williams Row ({latinSquareRow + 1}/6):", _labelStyle, GUILayout.Width(135));
            if (GUILayout.Button("<", GUILayout.Width(28)))
            {
                autoAssignRowFromParticipantId = false;
                latinSquareRow = (latinSquareRow + 5) % 6;
                _trialSequence = WilliamsLatinSquare.GetSequenceForRow(latinSquareRow);
            }
            if (GUILayout.Button(">", GUILayout.Width(28)))
            {
                autoAssignRowFromParticipantId = false;
                latinSquareRow = (latinSquareRow + 1) % 6;
                _trialSequence = WilliamsLatinSquare.GetSequenceForRow(latinSquareRow);
            }
            if (GUILayout.Button("Auto ID"))
            {
                autoAssignRowFromParticipantId = true;
                latinSquareRow = WilliamsLatinSquare.GetRowIndexForParticipant(participantId);
                _trialSequence = WilliamsLatinSquare.GetSequenceForRow(latinSquareRow);
            }
            GUILayout.EndHorizontal();

            GUILayout.Label($"<b>Order:</b> <size=11>{WilliamsLatinSquare.FormatSequenceSummary(latinSquareRow)}</size>", _labelStyle);

            GUILayout.BeginHorizontal();
            GUILayout.Label("Session Notes:", _labelStyle, GUILayout.Width(105));
            sessionNotes = GUILayout.TextField(sessionNotes, 80);
            GUILayout.EndHorizontal();

            DrawSharedHardwareToggles();
            GUILayout.Space(6);

            if (GUILayout.Button("Start Participant Session (6 Conditions)", GUILayout.Height(30)))
            {
                StartParticipantSession();
            }
        }

        private void DrawActiveSessionPanel()
        {
            StudyConditionSpec cond = GetCurrentCondition();
            GUILayout.Label($"<b>Participant:</b> {participantId} (Row {latinSquareRow + 1})  |  <b>Condition:</b> {CurrentTrialIndex + 1}/6 — {cond.DisplayLabel}", _labelStyle);
            GUILayout.Label($"<b>State:</b> {CurrentState}  |  <b>Elapsed:</b> {PhaseElapsedSec:F1}s  |  <b>Epoch:</b> {(CurrentEpochIndex >= 0 ? $"T{CurrentEpochIndex}" : "-")}", _labelStyle);

            if (dataLogger != null && (CurrentState == SessionState.Running_Baseline || CurrentState == SessionState.Running_Feedback))
            {
                dataLogger.GetLiveEpochStats(out int nn, out float meanHr, out float rmssd);
                GUILayout.Label($"<b>Live Epoch Window:</b> NN={nn}  |  Mean HR={meanHr:F1} BPM  |  RMSSD={rmssd:F1} ms", _labelStyle);
            }

            DrawSharedHardwareToggles();
            GUILayout.Space(6);

            if (CurrentState == SessionState.BetweenTrials_Ready)
            {
                if (GUILayout.Button($"Start Condition {CurrentTrialIndex + 1}/6 ({cond.ConditionCode})", GUILayout.Height(30)))
                {
                    StartCurrentTrial();
                }
            }
            else if (CurrentState == SessionState.Running_Baseline || CurrentState == SessionState.Running_Feedback)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Advance Phase (Test)", GUILayout.Height(26))) FinishCurrentPhaseEarly();
                if (GUILayout.Button("Restart Trial", GUILayout.Height(26))) AbortAndRestartCurrentTrial();
                GUILayout.EndHorizontal();
            }
            else if (CurrentState == SessionState.Questionnaire_Washout)
            {
                DrawQuestionnaireInputs();
            }

            GUILayout.Space(6);
            if (GUILayout.Button("End Session & Save", GUILayout.Height(24)))
            {
                EndSessionEarly();
            }
        }

        private void DrawQuestionnaireInputs()
        {
            GUILayout.Label($"<b>Post-Condition Questionnaire</b>  <i>(Washout: {PhaseElapsedSec:F0}s / {WashoutDurationSec:F0}s)</i>", _labelStyle);

            GUILayout.BeginHorizontal();
            GUILayout.Label("1. Matched Heartbeat?", _labelStyle, GUILayout.Width(145));
            if (GUILayout.Toggle(_draftResponse.matchedRealHeartbeat, " Yes (Real)", GUI.skin.button))
                _draftResponse.matchedRealHeartbeat = true;
            if (GUILayout.Toggle(!_draftResponse.matchedRealHeartbeat, " No (Manip.)", GUI.skin.button))
                _draftResponse.matchedRealHeartbeat = false;
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label($"2. Perceived HR: <b>{_draftResponse.perceivedHrBpm} BPM</b>", _labelStyle, GUILayout.Width(165));
            _draftResponse.perceivedHrBpm = Mathf.RoundToInt(GUILayout.HorizontalSlider(_draftResponse.perceivedHrBpm, 30f, 140f));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label($"3. SAM Valence: <b>{_draftResponse.samValence}/9</b>", _labelStyle, GUILayout.Width(140));
            _draftResponse.samValence = Mathf.RoundToInt(GUILayout.HorizontalSlider(_draftResponse.samValence, 1f, 9f));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label($"4. SAM Arousal: <b>{_draftResponse.samArousal}/9</b>", _labelStyle, GUILayout.Width(140));
            _draftResponse.samArousal = Mathf.RoundToInt(GUILayout.HorizontalSlider(_draftResponse.samArousal, 1f, 9f));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label($"5. FMS Sickness: <b>{_draftResponse.fmsSickness}/20</b>", _labelStyle, GUILayout.Width(140));
            _draftResponse.fmsSickness = Mathf.RoundToInt(GUILayout.HorizontalSlider(_draftResponse.fmsSickness, 0f, 20f));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Trial Notes:", _labelStyle, GUILayout.Width(80));
            _draftResponse.notes = GUILayout.TextField(_draftResponse.notes ?? string.Empty, 80);
            GUILayout.EndHorizontal();

            RefreshQuestionnaireBoard();

            if (GUILayout.Button("Save Response & Continue", GUILayout.Height(28)))
            {
                SubmitQuestionnaireResponse(_draftResponse);
            }
        }

        private void DrawCompletedPanel()
        {
            GUILayout.Label($"<b>Session Completed for {participantId}!</b>", _labelStyle);
            if (dataLogger != null)
            {
                GUILayout.Label($"<size=11>Saved to: {dataLogger.ActiveSessionDirectory}</size>", _labelStyle);
            }
            if (GUILayout.Button("Prepare Next Participant", GUILayout.Height(28)))
            {
                SetState(SessionState.Idle_Setup);
            }
        }

        private void DrawSharedHardwareToggles()
        {
            if (environmentRig != null)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label($"Posture ({environmentRig.postureMode}):", _labelStyle, GUILayout.Width(135));
                if (GUILayout.Button("Seated")) environmentRig.SetPosture(PostureMode.Seated);
                if (GUILayout.Button("Standing")) environmentRig.SetPosture(PostureMode.Standing);
                GUILayout.EndHorizontal();
            }

            if (feedbackController != null)
            {
                feedbackController.useSimulatedFallbackWhenNoUDP = GUILayout.Toggle(
                    feedbackController.useSimulatedFallbackWhenNoUDP,
                    $" Offline Sim HR Fallback ({feedbackController.simulatedBpm:F0} BPM)"
                );
            }

            if (ambientAudio != null)
            {
                ambientAudio.enableAmbience = GUILayout.Toggle(ambientAudio.enableAmbience, " Forest Breeze Ambience");
            }
        }

        private void EnsureGuiStyles()
        {
            if (_boxStyle == null) _boxStyle = new GUIStyle(GUI.skin.box);
            if (_labelStyle == null) _labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, richText = true, wordWrap = true };
            if (_headerStyle == null) _headerStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, richText = true };
        }
    }
}
