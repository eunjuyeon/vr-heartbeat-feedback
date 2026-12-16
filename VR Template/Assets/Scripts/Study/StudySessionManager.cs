using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using UnityEngine;
using UnityEngine.XR;

namespace VRHeartbeatStudy
{
    public enum StudyLanguage
    {
        German = 0,
        English = 1
    }

    public enum StudyRunMode
    {
        AudioTestRun_Quick = 0,
        AudioTestRun_RealTime = 1,
        FullStudy_4x2 = 2,
        VisualTestRun_Quick = 3,
        HapticTestRun_Quick = 4,
        CombinedTestRun_Quick = 5
    }

    public enum SessionState
    {
        Idle_Setup = 0,
        Running_Baseline = 1,
        Running_Feedback = 2,
        Questionnaire_Washout = 3,
        BetweenTrials_Ready = 4,
        Session_Completed = 5,
        Session_Aborted = 6
    }

    /// <summary>
    /// End-to-end multi-participant orchestrator supporting the Audio-only Test Run (Quick & Real-Time)
    /// as well as the full 3x2 within-subjects + 30 s epoch ANOVA design.
    /// Manages condition sequences, window-bounded epoch logging, interactive world-space boards,
    /// safe exit conditions (completion, FMS safety stop, manual abort), and Desktop Experimenter Console.
    /// </summary>
    public class StudySessionManager : MonoBehaviour
    {
        private enum PendingExitContext
        {
            None = 0,
            ManualAbort = 1,
            FmsSafetyAfterSurvey = 2
        }

        private struct TrialDebriefRecord
        {
            public int TrialNumber;
            public StudyConditionSpec Condition;
            public float ActualMeanHr;
            public float PresentedMeanHr;
            public bool HasPerceivedHr;
            public int PerceivedHr;
            public bool HasDiscrimination;
            public bool MatchedReal;
            public bool DiscriminationCorrect;
            public bool HasFms;
            public int FmsSickness;
            public int FmsMax;
        }

        [Header("Study References")]
        public StudyProtocolConfig protocolConfig;
        public HeartbeatFeedbackController feedbackController;
        public PolarUDPReceiver polarReceiver;
        public StudyEnvironmentRig environmentRig;
        public StudyDataLogger dataLogger;
        public InVRQuestionnaireDisplay questionnaireDisplay;
        public ControllerPointerTargetTask pointerTargetTask;

        public const int MaxParticipantNumber = 16;

        [Header("Participant & Protocol Configuration")]
        public StudyRunMode runMode = StudyRunMode.FullStudy_4x2;
        public StudyLanguage studyLanguage = StudyLanguage.German;
        public string participantId = "P01";
        [Range(0, 7)]
        public int latinSquareRow = 0;
        public bool autoAssignRowFromParticipantId = true;
        public string sessionNotes = string.Empty;

        [Header("Audio Test Run (Quick) Durations (Seconds)")]
        [Range(5f, 60f)]
        public float quickBaselineDurationSec = 10f;
        [Range(10f, 180f)]
        public float quickFeedbackDurationSec = 30f;
        [Range(5f, 30f)]
        public float quickEpochDurationSec = 10f;
        [Range(5f, 60f)]
        public float quickWashoutDurationSec = 15f;

        [Header("Safety & Flow Controls")]
        public bool autoEnableSimFallbackInTestRun = true;
        [Range(5, 20)]
        public int fmsSafetyAbortThreshold = 12;
        public bool requireWashoutCompleteInFullStudy = false;
        public bool showDesktopTestStatusBar = true;

        [Header("Experimenter Desktop Console (Toggle Tab or H)")]
        public bool showExperimenterConsole = false;

        public SessionState CurrentState { get; private set; } = SessionState.Idle_Setup;
        public int CurrentTrialIndex { get; private set; }
        public int CurrentEpochIndex { get; private set; } = -1;
        public float PhaseElapsedSec { get; private set; }
        public bool IsExitConfirmationOpen => _isExitConfirmOpen;
        public int PlannedTrialCount => _trialSequence != null ? _trialSequence.Length : GetPlannedCountForMode(runMode);
        public QuestionnaireConfig ActiveQuestionnaireConfig => _questionnaireConfig ?? (_questionnaireConfig = QuestionnaireConfigLoader.Load(forceReload: false, language: studyLanguage));

        public event Action<SessionState> OnSessionStateChanged;
        public event Action<int, StudyConditionSpec> OnTrialStarted;
        public event Action<StudyDataLogger.EpochMetricsSummary> OnEpochFinalized;

        private StudyConditionSpec[] _trialSequence;
        private QuestionnaireConfig _questionnaireConfig;
        private StudyDataLogger.SubjectiveTrialResponse _draftResponse;
        private readonly List<TrialDebriefRecord> _debriefRecords = new List<TrialDebriefRecord>();

        private float _simRrTimer;
        private float _simPhaseCounter;
        private double _trialFeedbackTrueHrSum;
        private int _trialFeedbackTrueHrCount;
        private double _trialFeedbackPresHrSum;
        private int _trialFeedbackPresHrCount;
        private float _lastTrialActualHr;
        private float _lastTrialPresentedHr;

        private bool _isExitConfirmOpen;
        private PendingExitContext _pendingExitContext = PendingExitContext.None;
        private int _lastSubmittedFms;
        private string _lastExitSummaryStatus = "Abgeschlossen";
        private bool _wasMenuButtonPressed;

        [Tooltip("Test-run modes only: B (right) / Menu (left) / Esc saves & exits instantly without the confirm dialog.")]
        public bool quickExitInTestRuns = true;

        private Rect _consoleGuiRect;
        private Rect _statusBarGuiRect;
        private bool _consoleGuiVisibleThisFrame;
        private bool _statusBarGuiVisibleThisFrame;

        private GUIStyle _boxStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _headerStyle;

        public int ParticipantNumber { get; private set; } = 1;
        private float _lastSetupSensorRefreshTime = -10f;
        private string _cachedLocalIpHint;

        public bool IsTestRun => runMode != StudyRunMode.FullStudy_4x2;

        private bool IsQuickTestMode => runMode == StudyRunMode.AudioTestRun_Quick ||
                                         runMode == StudyRunMode.VisualTestRun_Quick ||
                                         runMode == StudyRunMode.HapticTestRun_Quick ||
                                         runMode == StudyRunMode.CombinedTestRun_Quick;

        public float ActiveBaselineDurationSec => IsQuickTestMode
            ? quickBaselineDurationSec
            : (protocolConfig != null ? protocolConfig.baselineDurationSec : 30f);

        public float ActiveFeedbackDurationSec => IsQuickTestMode
            ? quickFeedbackDurationSec
            : (protocolConfig != null ? protocolConfig.feedbackDurationSec : 180f);

        public float ActiveEpochDurationSec => IsQuickTestMode
            ? quickEpochDurationSec
            : (protocolConfig != null ? protocolConfig.epochDurationSec : 30f);

        public float ActiveWashoutDurationSec => IsQuickTestMode
            ? quickWashoutDurationSec
            : (protocolConfig != null ? protocolConfig.washoutDurationSec : 60f);

        public bool RequireWashoutCompleteNow => runMode == StudyRunMode.FullStudy_4x2 && requireWashoutCompleteInFullStudy;

        private int TotalFeedbackEpochs => Mathf.Max(1, Mathf.CeilToInt(ActiveFeedbackDurationSec / Mathf.Max(1f, ActiveEpochDurationSec)));

        private void Awake()
        {
            ResolveReferences();

            if (!IsTestRun)
            {
                showExperimenterConsole = false;
            }

            if (feedbackController != null)
            {
                if (runMode == StudyRunMode.FullStudy_4x2)
                {
                    feedbackController.useSimulatedFallbackWhenNoUDP = false;
                }
                else if (autoEnableSimFallbackInTestRun)
                {
                    feedbackController.useSimulatedFallbackWhenNoUDP = true;
                }
            }

            ParticipantNumber = ParseParticipantNumber(participantId);
            if (autoAssignRowFromParticipantId)
            {
                latinSquareRow = WilliamsLatinSquare.GetRowIndexForParticipant(participantId);
            }
            _questionnaireConfig = QuestionnaireConfigLoader.Load(forceReload: false, language: studyLanguage);
            _draftResponse = StudyDataLogger.SubjectiveTrialResponse.CreateDefault(_questionnaireConfig);
            questionnaireDisplay?.SetQuestionnaireConfig(_questionnaireConfig);
            RebuildTrialSequence();
        }

        public void ReloadQuestionnaireConfig()
        {
            SetQuestionnaireConfig(QuestionnaireConfigLoader.Load(forceReload: true, language: studyLanguage));
        }

        public void SetQuestionnaireConfig(QuestionnaireConfig config)
        {
            _questionnaireConfig = config ?? QuestionnaireConfigLoader.Load(forceReload: false, language: studyLanguage);
            _questionnaireConfig.Normalize();
            _draftResponse = StudyDataLogger.SubjectiveTrialResponse.CreateDefault(_questionnaireConfig);
            questionnaireDisplay?.SetQuestionnaireConfig(_questionnaireConfig);
        }

        private void Start()
        {
            pointerTargetTask?.StopTask("setup");
            if (CurrentState == SessionState.Idle_Setup && !_isExitConfirmOpen)
            {
                ShowStartMenuOnBoard();
            }
        }

        private void ResolveReferences()
        {
            if (protocolConfig == null) protocolConfig = FindFirstObjectByType<StudyProtocolConfig>();
            if (feedbackController == null) feedbackController = FindFirstObjectByType<HeartbeatFeedbackController>();
            if (polarReceiver == null) polarReceiver = FindFirstObjectByType<PolarUDPReceiver>();
            if (environmentRig == null) environmentRig = FindFirstObjectByType<StudyEnvironmentRig>();
            if (dataLogger == null) dataLogger = FindFirstObjectByType<StudyDataLogger>();
            if (questionnaireDisplay == null) questionnaireDisplay = FindFirstObjectByType<InVRQuestionnaireDisplay>();
            if (pointerTargetTask == null) pointerTargetTask = FindFirstObjectByType<ControllerPointerTargetTask>();
        }

        private void OnEnable()
        {
            ResolveReferences();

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
                questionnaireDisplay.OnRunModeSelected += SelectRunMode;
                questionnaireDisplay.OnParticipantStepRequested += StepParticipantNumber;
                questionnaireDisplay.OnLanguageSelected += SelectLanguage;
                questionnaireDisplay.OnStartSessionRequested += HandleStartSessionFromBoard;
                questionnaireDisplay.OnStartNextBlockRequested += StartCurrentTrial;
                questionnaireDisplay.OnDraftChanged += HandleSurveyDraftChanged;
                questionnaireDisplay.OnResponseSubmitted += SubmitQuestionnaireResponse;
                questionnaireDisplay.OnAbortRequested += RequestSafeExit;
                questionnaireDisplay.OnExitConfirmed += ConfirmSafeExit;
                questionnaireDisplay.OnExitCancelled += CancelSafeExit;
                questionnaireDisplay.OnRestartRequested += ReturnToSetupMenu;
                questionnaireDisplay.OnQuitApplicationRequested += HandleQuitApplicationRequested;
                questionnaireDisplay.IsPointerBlockedByOverlay = IsPointerOverDesktopUI;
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
                questionnaireDisplay.OnRunModeSelected -= SelectRunMode;
                questionnaireDisplay.OnParticipantStepRequested -= StepParticipantNumber;
                questionnaireDisplay.OnLanguageSelected -= SelectLanguage;
                questionnaireDisplay.OnStartSessionRequested -= HandleStartSessionFromBoard;
                questionnaireDisplay.OnStartNextBlockRequested -= StartCurrentTrial;
                questionnaireDisplay.OnDraftChanged -= HandleSurveyDraftChanged;
                questionnaireDisplay.OnResponseSubmitted -= SubmitQuestionnaireResponse;
                questionnaireDisplay.OnAbortRequested -= RequestSafeExit;
                questionnaireDisplay.OnExitConfirmed -= ConfirmSafeExit;
                questionnaireDisplay.OnExitCancelled -= CancelSafeExit;
                questionnaireDisplay.OnRestartRequested -= ReturnToSetupMenu;
                questionnaireDisplay.OnQuitApplicationRequested -= HandleQuitApplicationRequested;
                if (questionnaireDisplay.IsPointerBlockedByOverlay == IsPointerOverDesktopUI)
                {
                    questionnaireDisplay.IsPointerBlockedByOverlay = null;
                }
            }
        }

        public void SelectRunMode(StudyRunMode nextMode)
        {
            if (CurrentState != SessionState.Idle_Setup) return;
            runMode = nextMode;
            if (!IsTestRun)
            {
                showExperimenterConsole = false;
            }
            if (feedbackController != null)
            {
                if (runMode == StudyRunMode.FullStudy_4x2)
                {
                    feedbackController.useSimulatedFallbackWhenNoUDP = false;
                }
                else if (autoEnableSimFallbackInTestRun)
                {
                    feedbackController.useSimulatedFallbackWhenNoUDP = true;
                }
            }
            RebuildTrialSequence();
            ShowStartMenuOnBoard();
        }

        public void SelectLanguage(StudyLanguage nextLanguage)
        {
            if (studyLanguage == nextLanguage) return;
            studyLanguage = nextLanguage;
            SetQuestionnaireConfig(QuestionnaireConfigLoader.Load(forceReload: false, language: studyLanguage));
            if (CurrentState == SessionState.Idle_Setup)
            {
                ShowStartMenuOnBoard();
            }
            else if (CurrentState == SessionState.BetweenTrials_Ready)
            {
                ShowBetweenBlocksOnBoard();
            }
            else if (CurrentState == SessionState.Questionnaire_Washout)
            {
                ShowSurveyOnBoard();
            }
        }

        public void StepParticipantNumber(int delta)
        {
            if (CurrentState != SessionState.Idle_Setup) return;
            int next = ParticipantNumber + delta;
            while (next < 1) next += MaxParticipantNumber;
            while (next > MaxParticipantNumber) next -= MaxParticipantNumber;
            SetParticipantNumber(next);
        }

        public void SetParticipantNumber(int number)
        {
            ParticipantNumber = Mathf.Clamp(number, 1, MaxParticipantNumber);
            participantId = $"P{ParticipantNumber:00}";
            autoAssignRowFromParticipantId = true;
            latinSquareRow = WilliamsLatinSquare.GetRowIndexForParticipant(participantId);
            RebuildTrialSequence();
            if (CurrentState == SessionState.Idle_Setup)
            {
                ShowStartMenuOnBoard();
            }
        }

        private static int ParseParticipantNumber(string pid)
        {
            if (!string.IsNullOrWhiteSpace(pid))
            {
                StringBuilder digits = new StringBuilder();
                foreach (char ch in pid)
                {
                    if (char.IsDigit(ch)) digits.Append(ch);
                }
                if (digits.Length > 0 && int.TryParse(digits.ToString(), out int parsed) && parsed >= 1)
                {
                    return ((parsed - 1) % MaxParticipantNumber) + 1;
                }
            }
            return 1;
        }

        public void ReturnToSetupMenu()
        {
            pointerTargetTask?.StopTask("return_to_setup");
            _isExitConfirmOpen = false;
            _pendingExitContext = PendingExitContext.None;
            CurrentEpochIndex = -1;
            CurrentTrialIndex = 0;
            PhaseElapsedSec = 0f;
            if (feedbackController != null)
            {
                feedbackController.SetCondition(FeedbackModality.None_Baseline, FeedbackSpeed.Real_Normal);
            }
            RebuildTrialSequence();
            SetState(SessionState.Idle_Setup);
            ShowStartMenuOnBoard();
        }

        private void HandleStartSessionFromBoard()
        {
            StartParticipantSession();
        }

        public void StartParticipantSession(string overrideParticipantId = null, int? overrideLatinRow = null)
        {
            ResolveReferences();
            pointerTargetTask?.StopTask("session_setup");

            if (!string.IsNullOrWhiteSpace(overrideParticipantId))
            {
                participantId = overrideParticipantId.Trim();
            }
            ParticipantNumber = ParseParticipantNumber(participantId);

            if (overrideLatinRow.HasValue)
            {
                autoAssignRowFromParticipantId = false;
                int count = WilliamsLatinSquare.ConditionCount;
                latinSquareRow = ((overrideLatinRow.Value % count) + count) % count;
            }
            else if (autoAssignRowFromParticipantId)
            {
                latinSquareRow = WilliamsLatinSquare.GetRowIndexForParticipant(participantId);
            }

            RebuildTrialSequence();
            if (!IsTestRun)
            {
                showExperimenterConsole = false;
            }
            CurrentTrialIndex = 0;
            CurrentEpochIndex = -1;
            PhaseElapsedSec = 0f;
            _isExitConfirmOpen = false;
            _pendingExitContext = PendingExitContext.None;
            _debriefRecords.Clear();

            PostureMode posture = environmentRig != null ? environmentRig.postureMode : PostureMode.Seated;
            string orderSummary = WilliamsLatinSquare.FormatSequenceSummary(_trialSequence);
            QuestionnaireConfig qConfig = ActiveQuestionnaireConfig;
            questionnaireDisplay?.SetQuestionnaireConfig(qConfig);
            if (dataLogger != null)
            {
                dataLogger.StartSession(
                    participantId,
                    latinSquareRow,
                    posture,
                    ActiveBaselineDurationSec,
                    ActiveFeedbackDurationSec,
                    ActiveEpochDurationSec,
                    ActiveWashoutDurationSec,
                    sessionNotes,
                    runMode.ToString(),
                    _trialSequence.Length,
                    orderSummary,
                    qConfig,
                    studyLanguage == StudyLanguage.English ? "en" : "de"
                );
            }

            if (feedbackController != null)
            {
                feedbackController.SetCondition(FeedbackModality.None_Baseline, FeedbackSpeed.Real_Normal);
            }

            SetState(SessionState.BetweenTrials_Ready);
            ShowBetweenBlocksOnBoard();
        }

        public void StartCurrentTrial()
        {
            if (_trialSequence == null || _trialSequence.Length == 0)
            {
                RebuildTrialSequence();
            }
            if (CurrentState == SessionState.Idle_Setup)
            {
                StartParticipantSession();
            }
            if (CurrentTrialIndex >= _trialSequence.Length)
            {
                CompleteSessionNormally();
                return;
            }

            StudyConditionSpec cond = _trialSequence[CurrentTrialIndex];
            PhaseElapsedSec = 0f;
            CurrentEpochIndex = 0;
            _simRrTimer = 0f;
            _isExitConfirmOpen = false;
            _pendingExitContext = PendingExitContext.None;
            _trialFeedbackTrueHrSum = 0.0;
            _trialFeedbackTrueHrCount = 0;
            _trialFeedbackPresHrSum = 0.0;
            _trialFeedbackPresHrCount = 0;

            if (feedbackController != null)
            {
                feedbackController.SetCondition(FeedbackModality.None_Baseline, cond.Speed);
            }
            questionnaireDisplay?.Hide();

            dataLogger?.BeginEpoch(CurrentTrialIndex + 1, cond, "Baseline", 0, "T0_Baseline");
            SetState(SessionState.Running_Baseline);
            if (pointerTargetTask != null && pointerTargetTask.enableTask && pointerTargetTask.activeDuringBaseline)
            {
                pointerTargetTask.StartTrialTask(recenterArc: true);
            }
            else
            {
                pointerTargetTask?.StopTask("baseline_task_disabled");
            }
            OnTrialStarted?.Invoke(CurrentTrialIndex + 1, cond);
        }

        public void FinishCurrentPhaseEarly()
        {
            if (_isExitConfirmOpen) return;

            if (CurrentState == SessionState.Idle_Setup)
            {
                if (Time.unscaledTime - _lastSetupSensorRefreshTime >= 0.75f)
                {
                    _lastSetupSensorRefreshTime = Time.unscaledTime;
                    questionnaireDisplay?.UpdateSetupSensorStatus(GetDetailedSensorLabel(), IsPolarLiveConnected());
                }
                return;
            }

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
            if (CurrentState != SessionState.Questionnaire_Washout || _isExitConfirmOpen) return;

            if (RequireWashoutCompleteNow && PhaseElapsedSec < ActiveWashoutDurationSec)
            {
                return;
            }

            QuestionnaireConfig qConfig = ActiveQuestionnaireConfig;
            response.EnsureInitialized(qConfig);
            _draftResponse = response.Clone();
            StudyConditionSpec cond = GetCurrentCondition();
            dataLogger?.RecordSubjectiveResponse(
                CurrentTrialIndex + 1,
                cond,
                _lastTrialActualHr,
                _lastTrialPresentedHr,
                response,
                PhaseElapsedSec
            );

            bool isReal = cond.Speed == FeedbackSpeed.Real_Normal;
            QuestionDefinition discQ = qConfig.FindByRole("discrimination_2afc");
            QuestionDefinition hrQ = qConfig.FindByRole("perceived_hr");
            QuestionDefinition fmsQ = qConfig.FindByRole("fms_safety");

            bool matchedReal = discQ != null ? response.GetBool(discQ) : response.matchedRealHeartbeat;
            int perceivedHr = hrQ != null ? response.GetInt(hrQ) : response.perceivedHrBpm;
            int fmsVal = fmsQ != null ? response.GetInt(fmsQ) : response.fmsSickness;
            int fmsMax = fmsQ != null ? fmsQ.max : 20;
            int effectiveFmsThreshold = (fmsQ != null && fmsQ.safetyWarningThreshold > 0)
                ? fmsQ.safetyWarningThreshold
                : fmsSafetyAbortThreshold;

            _debriefRecords.Add(new TrialDebriefRecord
            {
                TrialNumber = CurrentTrialIndex + 1,
                Condition = cond,
                ActualMeanHr = _lastTrialActualHr,
                PresentedMeanHr = _lastTrialPresentedHr,
                HasPerceivedHr = hrQ != null,
                PerceivedHr = perceivedHr,
                HasDiscrimination = discQ != null,
                MatchedReal = matchedReal,
                DiscriminationCorrect = (isReal == matchedReal),
                HasFms = fmsQ != null,
                FmsSickness = fmsVal,
                FmsMax = fmsMax
            });

            _lastSubmittedFms = fmsVal;
            questionnaireDisplay?.Hide();
            CurrentTrialIndex++;
            CurrentEpochIndex = -1;
            PhaseElapsedSec = 0f;

            // FMS Safety Exit Condition check before continuing when more blocks remain
            if (fmsQ != null && effectiveFmsThreshold > 0 && fmsVal >= effectiveFmsThreshold && CurrentTrialIndex < _trialSequence.Length)
            {
                _isExitConfirmOpen = true;
                _pendingExitContext = PendingExitContext.FmsSafetyAfterSurvey;
                bool en = studyLanguage == StudyLanguage.English;
                questionnaireDisplay?.ShowExitConfirm(
                    en ? "Safety Notice: Elevated Discomfort" : "Sicherheitshinweis: Erhöhtes Unwohlsein",
                    en
                        ? $"You reported a discomfort level of {fmsVal} / {fmsMax} (threshold: {effectiveFmsThreshold}).\nWould you like to stop the session now for your safety?"
                        : $"Sie haben ein Unwohlsein von {fmsVal} / {fmsMax} angegeben (Schwellenwert: {effectiveFmsThreshold}).\nMöchten Sie die Studie zu Ihrer Sicherheit jetzt beenden?",
                    en ? "Yes, stop safely & save" : "Ja, sicher beenden & speichern",
                    en ? "Continue anyway" : "Trotzdem fortfahren"
                );
                return;
            }

            AdvanceAfterSurveySubmission();
        }

        private void AdvanceAfterSurveySubmission()
        {
            if (CurrentTrialIndex >= _trialSequence.Length)
            {
                CompleteSessionNormally();
            }
            else
            {
                SetState(SessionState.BetweenTrials_Ready);
                ShowBetweenBlocksOnBoard();
            }
        }

        private void CompleteSessionNormally()
        {
            pointerTargetTask?.StopTask("session_completed");
            if (feedbackController != null)
            {
                feedbackController.SetCondition(FeedbackModality.None_Baseline, FeedbackSpeed.Real_Normal);
            }
            dataLogger?.CloseSession("completed", "all_blocks_completed");
            _lastExitSummaryStatus = studyLanguage == StudyLanguage.English
                ? "Completed"
                : "Regulär abgeschlossen";
            SetState(SessionState.Session_Completed);
            ShowExitSummaryOnBoard(completedNormally: true, _lastExitSummaryStatus);
        }

        public void RequestSafeExit()
        {
            if (_isExitConfirmOpen) return;

            if (CurrentState != SessionState.Running_Baseline &&
                CurrentState != SessionState.Running_Feedback &&
                CurrentState != SessionState.Questionnaire_Washout &&
                CurrentState != SessionState.BetweenTrials_Ready)
            {
                return;
            }

            _isExitConfirmOpen = true;
            _pendingExitContext = PendingExitContext.ManualAbort;
            pointerTargetTask?.SetPaused(true);

            if (feedbackController != null)
            {
                feedbackController.SetCondition(FeedbackModality.None_Baseline, FeedbackSpeed.Real_Normal);
            }

            bool en = studyLanguage == StudyLanguage.English;
            questionnaireDisplay?.ShowExitConfirm(
                en ? "End session early?" : "Durchgang vorzeitig beenden?",
                en
                    ? "The current trial has been paused.\nAll recorded heart rate data and responses remain saved."
                    : "Der aktuelle Durchgang wurde pausiert.\nAlle bisher gemessenen Herzdaten und Antworten bleiben gespeichert.",
                en ? "Yes, stop & save" : "Ja, sicher beenden & speichern",
                en ? "Resume session" : "Zurück zum Durchgang"
            );
        }

        public void ConfirmSafeExit()
        {
            if (!_isExitConfirmOpen) return;

            PendingExitContext ctx = _pendingExitContext;
            _isExitConfirmOpen = false;
            _pendingExitContext = PendingExitContext.None;

            if (ctx == PendingExitContext.FmsSafetyAfterSurvey)
            {
                AbortSession("aborted_fms_safety", $"fms_threshold_reached_{_lastSubmittedFms}");
            }
            else
            {
                AbortSession("aborted_by_user", "user_confirmed_exit");
            }
        }

        public void CancelSafeExit()
        {
            if (!_isExitConfirmOpen) return;

            PendingExitContext ctx = _pendingExitContext;
            _isExitConfirmOpen = false;
            _pendingExitContext = PendingExitContext.None;

            if (ctx == PendingExitContext.FmsSafetyAfterSurvey)
            {
                AdvanceAfterSurveySubmission();
                return;
            }

            // Resume paused phase cleanly
            StudyConditionSpec cond = GetCurrentCondition();
            switch (CurrentState)
            {
                case SessionState.Running_Baseline:
                    questionnaireDisplay?.Hide();
                    pointerTargetTask?.SetPaused(false);
                    break;
                case SessionState.Running_Feedback:
                    questionnaireDisplay?.Hide();
                    if (feedbackController != null)
                    {
                        feedbackController.SetCondition(cond.Modality, cond.Speed);
                    }
                    pointerTargetTask?.SetPaused(false);
                    break;
                case SessionState.Questionnaire_Washout:
                    pointerTargetTask?.StopTask("questionnaire_washout");
                    ShowSurveyOnBoard();
                    break;
                case SessionState.BetweenTrials_Ready:
                    pointerTargetTask?.StopTask("between_trials");
                    ShowBetweenBlocksOnBoard();
                    break;
            }
        }

        public void AbortSession(string status, string exitReason)
        {
            pointerTargetTask?.StopTask("session_aborted");
            if (CurrentEpochIndex >= 0 && dataLogger != null &&
                (CurrentState == SessionState.Running_Baseline || CurrentState == SessionState.Running_Feedback))
            {
                FinalizeActiveEpoch();
            }

            if (feedbackController != null)
            {
                feedbackController.SetCondition(FeedbackModality.None_Baseline, FeedbackSpeed.Real_Normal);
            }

            dataLogger?.CloseSession(status, exitReason);
            CurrentEpochIndex = -1;
            PhaseElapsedSec = 0f;
            _isExitConfirmOpen = false;
            _pendingExitContext = PendingExitContext.None;

            bool en = studyLanguage == StudyLanguage.English;
            _lastExitSummaryStatus = status == "aborted_fms_safety"
                ? (en ? "Safety stop (FMS)" : "Sicherheits-Abbruch (FMS)")
                : (status == "ended_early"
                    ? (en ? "Ended by experimenter" : "Durch Versuchsleiter beendet")
                    : (en ? "Ended early" : "Vorzeitig beendet (Abbruch)"));

            SetState(SessionState.Session_Aborted);
            ShowExitSummaryOnBoard(completedNormally: false, _lastExitSummaryStatus);
        }

        public void AbortAndRestartCurrentTrial()
        {
            if (CurrentState != SessionState.Running_Baseline &&
                CurrentState != SessionState.Running_Feedback &&
                CurrentState != SessionState.Questionnaire_Washout)
            {
                return;
            }

            pointerTargetTask?.StopTask("trial_restarted");
            if (CurrentEpochIndex >= 0 && dataLogger != null)
            {
                dataLogger.FinalizeEpoch(ActiveEpochDurationSec);
            }
            questionnaireDisplay?.Hide();
            if (feedbackController != null)
            {
                feedbackController.SetCondition(FeedbackModality.None_Baseline, FeedbackSpeed.Real_Normal);
            }
            StartCurrentTrial();
        }

        public void EndSessionEarly()
        {
            if (CurrentState == SessionState.Idle_Setup) return;
            AbortSession("ended_early", "experimenter_console");
        }

        public StudyConditionSpec GetCurrentCondition()
        {
            if (_trialSequence == null || _trialSequence.Length == 0)
            {
                RebuildTrialSequence();
            }
            int idx = Mathf.Clamp(CurrentTrialIndex, 0, _trialSequence.Length - 1);
            return _trialSequence[idx];
        }

        public StudyDataLogger.SubjectiveTrialResponse GetDraftResponse() => _draftResponse;

        public void SetDraftResponse(StudyDataLogger.SubjectiveTrialResponse response)
        {
            _draftResponse = response.Clone();
            _draftResponse.EnsureInitialized(ActiveQuestionnaireConfig);
            questionnaireDisplay?.SyncDraftFromExperimenter(_draftResponse);
        }

        public bool IsPointerOverDesktopUI()
        {
            Vector2 guiPos = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            if (_consoleGuiVisibleThisFrame && _consoleGuiRect.Contains(guiPos)) return true;
            if (_statusBarGuiVisibleThisFrame && _statusBarGuiRect.Contains(guiPos)) return true;
            return false;
        }

        private void HandleSurveyDraftChanged(StudyDataLogger.SubjectiveTrialResponse updated)
        {
            _draftResponse = updated.Clone();
            _draftResponse.EnsureInitialized(ActiveQuestionnaireConfig);
        }

        private void HandleQuitApplicationRequested()
        {
            if (dataLogger != null && dataLogger.IsSessionOpen)
            {
                dataLogger.CloseSession("quit_from_ui", "quit_button");
            }
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void RebuildTrialSequence()
        {
            if (runMode == StudyRunMode.FullStudy_4x2)
            {
                _trialSequence = WilliamsLatinSquare.GetSequenceForRow(latinSquareRow);
            }
            else if (runMode == StudyRunMode.VisualTestRun_Quick)
            {
                _trialSequence = WilliamsLatinSquare.GetVisualOnlySequence(latinSquareRow);
            }
            else if (runMode == StudyRunMode.HapticTestRun_Quick)
            {
                _trialSequence = WilliamsLatinSquare.GetHapticOnlySequence(latinSquareRow);
            }
            else if (runMode == StudyRunMode.CombinedTestRun_Quick)
            {
                _trialSequence = WilliamsLatinSquare.GetCombinedOnlySequence(latinSquareRow);
            }
            else
            {
                _trialSequence = WilliamsLatinSquare.GetAudioOnlySequence(latinSquareRow);
            }
        }

        private static int GetPlannedCountForMode(StudyRunMode mode)
        {
            return mode == StudyRunMode.FullStudy_4x2 ? WilliamsLatinSquare.ConditionCount : 2;
        }

        private void Update()
        {
            if (IsTestRun && !XRSettings.isDeviceActive && (Input.GetKeyDown(KeyCode.Tab) || Input.GetKeyDown(KeyCode.H)))
            {
                showExperimenterConsole = !showExperimenterConsole;
            }

            HandleExitHotkeys();

            if (_isExitConfirmOpen) return;

            if (CurrentState == SessionState.Idle_Setup)
            {
                if (Time.unscaledTime - _lastSetupSensorRefreshTime >= 0.75f)
                {
                    _lastSetupSensorRefreshTime = Time.unscaledTime;
                    questionnaireDisplay?.UpdateSetupSensorStatus(GetDetailedSensorLabel(), IsPolarLiveConnected());
                }
                return;
            }

            if (CurrentState == SessionState.Running_Baseline)
            {
                PhaseElapsedSec += Time.unscaledDeltaTime;
                UpdateSimulatedRRStream();

                if (PhaseElapsedSec >= ActiveBaselineDurationSec)
                {
                    TransitionBaselineToFeedback();
                }
            }
            else if (CurrentState == SessionState.Running_Feedback)
            {
                PhaseElapsedSec += Time.unscaledDeltaTime;
                UpdateSimulatedRRStream();

                int targetEpoch = Mathf.Clamp(
                    Mathf.FloorToInt(PhaseElapsedSec / Mathf.Max(0.5f, ActiveEpochDurationSec)) + 1,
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

                if (PhaseElapsedSec >= ActiveFeedbackDurationSec)
                {
                    TransitionFeedbackToQuestionnaire();
                }
            }
            else if (CurrentState == SessionState.Questionnaire_Washout)
            {
                PhaseElapsedSec += Time.unscaledDeltaTime;
                if (questionnaireDisplay != null)
                {
                    float remaining = Mathf.Max(0f, ActiveWashoutDurationSec - PhaseElapsedSec);
                    bool canSubmit = !RequireWashoutCompleteNow || remaining <= 0.05f;
                    questionnaireDisplay.UpdateSurveyTimer(remaining, canSubmit);
                }
            }
        }

        private void HandleExitHotkeys()
        {
            bool desktopEsc = !XRSettings.isDeviceActive && Input.GetKeyDown(KeyCode.Escape);
            bool vrMenuPressed = false;
            if (XRSettings.isDeviceActive)
            {
                InputDevice left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
                InputDevice right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
                bool leftMenu = left.isValid && left.TryGetFeatureValue(CommonUsages.menuButton, out bool lm) && lm;
                bool rightSec = right.isValid && right.TryGetFeatureValue(CommonUsages.secondaryButton, out bool rs) && rs;
                bool combined = leftMenu || rightSec;
                if (combined && !_wasMenuButtonPressed)
                {
                    vrMenuPressed = true;
                }
                _wasMenuButtonPressed = combined;
            }

            if (!desktopEsc && !vrMenuPressed) return;

            // Test-run modes: one press of B / left Menu / Esc saves and exits immediately (no confirm
            // dialog) so pilot walkthroughs can be cut short quickly. Full study keeps the confirm step.
            if (quickExitInTestRuns && runMode != StudyRunMode.FullStudy_4x2 && !_isExitConfirmOpen &&
                (CurrentState == SessionState.Running_Baseline ||
                 CurrentState == SessionState.Running_Feedback ||
                 CurrentState == SessionState.Questionnaire_Washout ||
                 CurrentState == SessionState.BetweenTrials_Ready))
            {
                AbortSession("aborted_by_user", "quick_test_exit");
                return;
            }

            if (_isExitConfirmOpen)
            {
                CancelSafeExit();
            }
            else
            {
                RequestSafeExit();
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
            if (pointerTargetTask != null && pointerTargetTask.enableTask && pointerTargetTask.activeDuringFeedback)
            {
                if (!pointerTargetTask.IsTaskActive)
                {
                    pointerTargetTask.StartTrialTask(recenterArc: true);
                }
            }
            else
            {
                pointerTargetTask?.StopTask("feedback_task_disabled");
            }
        }

        private void TransitionFeedbackToQuestionnaire()
        {
            pointerTargetTask?.StopTask("questionnaire_washout");
            FinalizeActiveEpoch();
            CurrentEpochIndex = -1;
            PhaseElapsedSec = 0f;

            _lastTrialActualHr = _trialFeedbackTrueHrCount > 0
                ? (float)(_trialFeedbackTrueHrSum / _trialFeedbackTrueHrCount)
                : (polarReceiver != null && polarReceiver.IsReceivingData ? polarReceiver.TrueBpm : (feedbackController != null ? feedbackController.simulatedBpm : 70f));

            _lastTrialPresentedHr = _trialFeedbackPresHrCount > 0
                ? (float)(_trialFeedbackPresHrSum / _trialFeedbackPresHrCount)
                : _lastTrialActualHr;

            if (feedbackController != null)
            {
                feedbackController.SetCondition(FeedbackModality.None_Baseline, FeedbackSpeed.Real_Normal);
            }

            // Neutral defaults from questionnaire_config.json prevent anchoring bias from leaking actual trial HR
            _draftResponse = StudyDataLogger.SubjectiveTrialResponse.CreateDefault(ActiveQuestionnaireConfig);
            SetState(SessionState.Questionnaire_Washout);
            ShowSurveyOnBoard();
        }

        private void FinalizeActiveEpoch()
        {
            if (dataLogger == null || CurrentEpochIndex < 0) return;

            float targetDur = CurrentEpochIndex == 0 ? ActiveBaselineDurationSec : ActiveEpochDurationSec;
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
            if (_isExitConfirmOpen) return;
            if (CurrentState != SessionState.Running_Baseline && CurrentState != SessionState.Running_Feedback)
            {
                return;
            }
            dataLogger?.RecordPolarPacket(packet);
        }

        private void HandleFeedbackBeatEmitted(float trueBpm, float manipulatedBpm, bool simulated)
        {
            if (_isExitConfirmOpen || CurrentState != SessionState.Running_Feedback) return;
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

        // =====================================================================
        // Board Sync Helpers
        // =====================================================================

        private void ShowStartMenuOnBoard()
        {
            if (questionnaireDisplay == null) return;
            questionnaireDisplay.SetLanguage(studyLanguage);
            string sensorText = GetDetailedSensorLabel();
            string ipHint = GetLocalIpHint();
            questionnaireDisplay.ShowStartMenu(
                runMode,
                ParticipantNumber,
                MaxParticipantNumber,
                participantId,
                latinSquareRow + 1,
                WilliamsLatinSquare.ConditionCount,
                studyLanguage,
                sensorText,
                IsPolarLiveConnected(),
                ipHint
            );
        }

        private void ShowBetweenBlocksOnBoard()
        {
            if (questionnaireDisplay == null) return;
            questionnaireDisplay.SetLanguage(studyLanguage);
            StudyConditionSpec nextCond = GetCurrentCondition();
            questionnaireDisplay.ShowBetweenBlocks(
                CurrentTrialIndex + 1,
                PlannedTrialCount,
                nextCond.Modality,
                ActiveBaselineDurationSec,
                ActiveFeedbackDurationSec,
                ActiveWashoutDurationSec,
                isInitialParticipantWelcome: CurrentTrialIndex == 0
            );
        }

        private void ShowSurveyOnBoard()
        {
            if (questionnaireDisplay == null) return;
            questionnaireDisplay.SetLanguage(studyLanguage);
            StudyConditionSpec cond = GetCurrentCondition();
            float remaining = Mathf.Max(0f, ActiveWashoutDurationSec - PhaseElapsedSec);
            questionnaireDisplay.ShowSurvey(
                CurrentTrialIndex + 1,
                PlannedTrialCount,
                cond.Modality,
                remaining,
                RequireWashoutCompleteNow,
                fmsSafetyAbortThreshold,
                _draftResponse
            );
        }

        private void ShowExitSummaryOnBoard(bool completedNormally, string statusLabel)
        {
            if (questionnaireDisplay == null) return;
            questionnaireDisplay.SetLanguage(studyLanguage);
            bool en = studyLanguage == StudyLanguage.English;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < _debriefRecords.Count; i++)
            {
                TrialDebriefRecord r = _debriefRecords[i];
                StringBuilder line = new StringBuilder();
                line.Append($"Block {r.TrialNumber}: {r.Condition.DisplayLabel} | ");
                line.Append(en
                    ? $"Actual: {r.ActualMeanHr:F0} BPM (Pres: {r.PresentedMeanHr:F0})"
                    : $"Ist: {r.ActualMeanHr:F0} BPM (Präs: {r.PresentedMeanHr:F0})");
                if (r.HasPerceivedHr)
                {
                    line.Append(en ? $" | Est: {r.PerceivedHr} BPM" : $" | Schätzung: {r.PerceivedHr} BPM");
                }
                if (r.HasDiscrimination)
                {
                    string matchStr = en
                        ? (r.DiscriminationCorrect ? "correct" : "missed")
                        : (r.DiscriminationCorrect ? "korrekt" : "daneben");
                    string respStr = en
                        ? (r.MatchedReal ? "Real" : "Altered")
                        : (r.MatchedReal ? "Echt" : "Verändert");
                    line.Append(en ? $" | {respStr} ({matchStr})" : $" | Urteil: {respStr} ({matchStr})");
                }
                if (r.HasFms)
                {
                    line.Append($" | FMS: {r.FmsSickness}/{r.FmsMax}");
                }
                sb.AppendLine(line.ToString());
            }

            string folder = dataLogger != null && !string.IsNullOrEmpty(dataLogger.ActiveSessionDirectory)
                ? dataLogger.ActiveSessionDirectory
                : (en ? "(no folder opened)" : "(kein Ordner geöffnet)");

            questionnaireDisplay.ShowExitSummary(
                completedNormally,
                statusLabel,
                _debriefRecords.Count,
                PlannedTrialCount,
                sb.ToString().TrimEnd(),
                folder
            );
        }

        private bool IsPolarLiveConnected()
        {
            return polarReceiver != null && polarReceiver.IsReceivingData;
        }

        private string GetDetailedSensorLabel()
        {
            bool udpOk = polarReceiver != null && polarReceiver.IsReceivingData;
            if (udpOk)
            {
                string src = polarReceiver.IsSimulated ? "UDP Sim" : "Polar H10 BLE";
                return $"{src} ({polarReceiver.TrueBpm} BPM)";
            }
            bool simOk = feedbackController != null && feedbackController.useSimulatedFallbackWhenNoUDP;
            return simOk ? $"Offline Sim ({feedbackController.simulatedBpm:F0} BPM)" : "Kein Polar UDP";
        }

        private string GetLocalIpHint()
        {
            if (!string.IsNullOrEmpty(_cachedLocalIpHint))
            {
                return _cachedLocalIpHint;
            }
            int port = polarReceiver != null ? polarReceiver.listenPort : 5005;
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (UnicastIPAddressInformation addr in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (addr.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(addr.Address))
                        {
                            _cachedLocalIpHint = $"{addr.Address}:{port}";
                            return _cachedLocalIpHint;
                        }
                    }
                }
            }
            catch
            {
                // Ignore platform network enumeration errors
            }
            _cachedLocalIpHint = $"<Quest-IP>:{port}";
            return _cachedLocalIpHint;
        }

        private void SetState(SessionState next)
        {
            if (CurrentState == next) return;
            CurrentState = next;
            OnSessionStateChanged?.Invoke(next);
        }

        // =====================================================================
        // Desktop Experimenter Console & Compact Test Status Bar (Test Runs Only)
        // =====================================================================

        private void OnGUI()
        {
            _consoleGuiVisibleThisFrame = false;
            _statusBarGuiVisibleThisFrame = false;

            if (XRSettings.isDeviceActive || !IsTestRun) return;

            EnsureGuiStyles();

            if (showDesktopTestStatusBar && !_isExitConfirmOpen &&
                (CurrentState == SessionState.Running_Baseline || CurrentState == SessionState.Running_Feedback))
            {
                DrawDesktopTestStatusBar();
            }

            if (!showExperimenterConsole) return;

            const float width = 424f;
            float height = Mathf.Min(Screen.height - 32f, 710f);
            _consoleGuiRect = new Rect(Screen.width - width - 16f, 16f, width, height);
            _consoleGuiVisibleThisFrame = true;

            GUILayout.BeginArea(_consoleGuiRect);
            GUILayout.BeginVertical(_boxStyle);

            GUILayout.Label("<b>VR Heartbeat Study — Experimenter Console</b>  <i>(Tab / H)</i>", _headerStyle);
            DrawPolarTelemetryLine();
            GUILayout.Space(4);

            if (CurrentState == SessionState.Idle_Setup)
            {
                DrawSetupPanel();
            }
            else if (CurrentState == SessionState.Session_Completed || CurrentState == SessionState.Session_Aborted)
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

        private void DrawDesktopTestStatusBar()
        {
            StudyConditionSpec cond = GetCurrentCondition();
            bool isBaseline = CurrentState == SessionState.Running_Baseline;
            bool showVisualStyleBar = !isBaseline &&
                                      (cond.Modality == FeedbackModality.Visual || cond.Modality == FeedbackModality.Combined) &&
                                      feedbackController != null && feedbackController.peripheralVignette != null;
            float barW = Mathf.Min(Screen.width - 32f, showVisualStyleBar ? 940f : 800f);
            const float barH = 66f;
            _statusBarGuiRect = new Rect(16f, Screen.height - barH - 16f, barW, barH);
            _statusBarGuiVisibleThisFrame = true;

            float phaseTarget = isBaseline ? ActiveBaselineDurationSec : ActiveFeedbackDurationSec;
            float remaining = Mathf.Max(0f, phaseTarget - PhaseElapsedSec);

            int bpm = (polarReceiver != null && polarReceiver.IsReceivingData)
                ? polarReceiver.TrueBpm
                : (feedbackController != null ? Mathf.RoundToInt(feedbackController.simulatedBpm) : 0);
            bool beatFlash = !isBaseline && feedbackController != null && (Time.unscaledTime - feedbackController.LastBeatUnityTime) < 0.22f;
            string beatDot = isBaseline ? "<color=#90A4AE>○</color>" : (beatFlash ? "<color=#66BB6A>●</color>" : "<color=#455A64>●</color>");
            string taskStatus = string.Empty;
            if (pointerTargetTask != null && pointerTargetTask.IsTaskActive)
            {
                string aimPart = pointerTargetTask.IsAimedAtTarget
                    ? $" ({Mathf.RoundToInt(pointerTargetTask.CurrentDwellProgress01 * 100f)}%)"
                    : string.Empty;
                taskStatus = $"  |  <b>Punkte:</b> {pointerTargetTask.TargetsCompletedInTrial}{aimPart}";
            }

            GUILayout.BeginArea(_statusBarGuiRect, _boxStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label(
                $"<b>Block {CurrentTrialIndex + 1}/{PlannedTrialCount}</b> ({cond.Modality})  |  " +
                $"<b>Phase:</b> {(isBaseline ? "Baseline" : $"{cond.Modality}-Feedback")}  |  " +
                $"<b>Epoche:</b> {(CurrentEpochIndex >= 0 ? $"T{CurrentEpochIndex}" : "-")}  |  " +
                $"<b>Rest:</b> {remaining:F0}s  |  <b>Puls:</b> {bpm} BPM {beatDot}{taskStatus}",
                _labelStyle
            );
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (showVisualStyleBar)
            {
                string[] styleLabels = { "A: Blur", "B: Druck", "Hybrid" };
                int activeStyle = (int)feedbackController.peripheralVignette.visualStyle;
                for (int i = 0; i < styleLabels.Length; i++)
                {
                    if (GUILayout.Toggle(activeStyle == i, styleLabels[i], GUI.skin.button, GUILayout.Width(68), GUILayout.Height(24)))
                    {
                        if (activeStyle != i)
                        {
                            feedbackController.peripheralVignette.ApplyVisualStyle((VisualPulseStyle)i);
                        }
                    }
                }
            }
            if (GUILayout.Button("Phase überspringen", GUILayout.Height(24))) FinishCurrentPhaseEarly();
            if (GUILayout.Button("Konsole (Tab)", GUILayout.Width(110), GUILayout.Height(24))) showExperimenterConsole = !showExperimenterConsole;
            if (GUILayout.Button("Exit (Esc)", GUILayout.Width(90), GUILayout.Height(24))) RequestSafeExit();
            GUILayout.EndHorizontal();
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

            if (udpOk)
            {
                string syncErr = float.IsNaN(polarReceiver.LastPredictionErrorMs)
                    ? "-"
                    : $"{polarReceiver.LastPredictionErrorMs:+0;-0;0} ms";
                GUILayout.Label(
                    $"<b>Sync Err:</b> {syncErr} | <b>Locked/Coast:</b> {polarReceiver.PredictedBeatCount}/{polarReceiver.CoastedBeatCount} | <b>Peak RR:</b> {polarReceiver.PeakRrMs:F0} ms",
                    _labelStyle
                );

                if (polarReceiver.IsStrapSignalNoisy)
                {
                    GUILayout.Label(
                        "<color=#FFA726><b>⚠ Unruhiges Polar-Signal (RR-Aussetzer) — Elektroden leicht anfeuchten!</b></color>",
                        _labelStyle
                    );
                }
            }
        }

        private void DrawSetupPanel()
        {
            GUILayout.Label("<b>Run Mode:</b>", _labelStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Toggle(runMode == StudyRunMode.FullStudy_4x2, "Vollstudie 4x2", GUI.skin.button))
            {
                if (runMode != StudyRunMode.FullStudy_4x2) SelectRunMode(StudyRunMode.FullStudy_4x2);
            }
            if (GUILayout.Toggle(runMode == StudyRunMode.CombinedTestRun_Quick, "Combined Quick", GUI.skin.button))
            {
                if (runMode != StudyRunMode.CombinedTestRun_Quick) SelectRunMode(StudyRunMode.CombinedTestRun_Quick);
            }
            if (GUILayout.Toggle(runMode == StudyRunMode.AudioTestRun_Quick, "Audio Quick", GUI.skin.button))
            {
                if (runMode != StudyRunMode.AudioTestRun_Quick) SelectRunMode(StudyRunMode.AudioTestRun_Quick);
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Toggle(runMode == StudyRunMode.VisualTestRun_Quick, "Visual Quick", GUI.skin.button))
            {
                if (runMode != StudyRunMode.VisualTestRun_Quick) SelectRunMode(StudyRunMode.VisualTestRun_Quick);
            }
            if (GUILayout.Toggle(runMode == StudyRunMode.HapticTestRun_Quick, "Haptic Quick", GUI.skin.button))
            {
                if (runMode != StudyRunMode.HapticTestRun_Quick) SelectRunMode(StudyRunMode.HapticTestRun_Quick);
            }
            if (GUILayout.Toggle(runMode == StudyRunMode.AudioTestRun_RealTime, "Audio Echtzeit", GUI.skin.button))
            {
                if (runMode != StudyRunMode.AudioTestRun_RealTime) SelectRunMode(StudyRunMode.AudioTestRun_RealTime);
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Sprache / Lang:", _labelStyle, GUILayout.Width(105));
            if (GUILayout.Toggle(studyLanguage == StudyLanguage.German, "Deutsch", GUI.skin.button))
            {
                if (studyLanguage != StudyLanguage.German) SelectLanguage(StudyLanguage.German);
            }
            if (GUILayout.Toggle(studyLanguage == StudyLanguage.English, "English", GUI.skin.button))
            {
                if (studyLanguage != StudyLanguage.English) SelectLanguage(StudyLanguage.English);
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Participant ID:", _labelStyle, GUILayout.Width(105));
            if (GUILayout.Button("-", GUILayout.Width(26))) StepParticipantNumber(-1);
            string nextId = GUILayout.TextField(participantId, 24);
            if (GUILayout.Button("+", GUILayout.Width(26))) StepParticipantNumber(+1);
            if (nextId != participantId)
            {
                participantId = nextId;
                ParticipantNumber = ParseParticipantNumber(participantId);
                if (autoAssignRowFromParticipantId)
                {
                    latinSquareRow = WilliamsLatinSquare.GetRowIndexForParticipant(participantId);
                    RebuildTrialSequence();
                }
                ShowStartMenuOnBoard();
            }
            GUILayout.EndHorizontal();

            int condCount = WilliamsLatinSquare.ConditionCount;
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Williams Row ({latinSquareRow + 1}/{condCount}):", _labelStyle, GUILayout.Width(135));
            if (GUILayout.Button("<", GUILayout.Width(28)))
            {
                autoAssignRowFromParticipantId = false;
                latinSquareRow = (latinSquareRow + condCount - 1) % condCount;
                RebuildTrialSequence();
                ShowStartMenuOnBoard();
            }
            if (GUILayout.Button(">", GUILayout.Width(28)))
            {
                autoAssignRowFromParticipantId = false;
                latinSquareRow = (latinSquareRow + 1) % condCount;
                RebuildTrialSequence();
                ShowStartMenuOnBoard();
            }
            if (GUILayout.Button("Auto ID"))
            {
                autoAssignRowFromParticipantId = true;
                latinSquareRow = WilliamsLatinSquare.GetRowIndexForParticipant(participantId);
                RebuildTrialSequence();
                ShowStartMenuOnBoard();
            }
            GUILayout.EndHorizontal();

            GUILayout.Label($"<b>Order:</b> <size=11>{WilliamsLatinSquare.FormatSequenceSummary(_trialSequence)}</size>", _labelStyle);
            GUILayout.Label(
                $"<b>Timing:</b> Base {ActiveBaselineDurationSec:F0}s -> Feedback {ActiveFeedbackDurationSec:F0}s ({TotalFeedbackEpochs}x{ActiveEpochDurationSec:F0}s) -> Survey {ActiveWashoutDurationSec:F0}s",
                _labelStyle
            );

            GUILayout.BeginHorizontal();
            GUILayout.Label("Session Notes:", _labelStyle, GUILayout.Width(105));
            sessionNotes = GUILayout.TextField(sessionNotes, 80);
            GUILayout.EndHorizontal();

            QuestionnaireConfig qCfg = ActiveQuestionnaireConfig;
            int qCount = qCfg.questions != null ? qCfg.questions.Count : 0;
            GUILayout.BeginHorizontal();
            GUILayout.Label($"<b>Survey JSON:</b> {qCount} Fragen ({studyLanguage})", _labelStyle);
            if (GUILayout.Button("Reload JSON", GUILayout.Width(100)))
            {
                ReloadQuestionnaireConfig();
            }
            GUILayout.EndHorizontal();

            DrawSharedHardwareToggles();
            GUILayout.Space(6);

            if (GUILayout.Button($"Start Session ({PlannedTrialCount} Conditions)", GUILayout.Height(30)))
            {
                StartParticipantSession();
            }
        }

        private void DrawActiveSessionPanel()
        {
            StudyConditionSpec cond = GetCurrentCondition();
            GUILayout.Label($"<b>Participant:</b> {participantId} (Row {latinSquareRow + 1})  |  <b>Mode:</b> {runMode}", _labelStyle);
            GUILayout.Label($"<b>Condition:</b> {CurrentTrialIndex + 1}/{PlannedTrialCount} — {cond.DisplayLabel}", _labelStyle);
            GUILayout.Label($"<b>State:</b> {CurrentState}  |  <b>Elapsed:</b> {PhaseElapsedSec:F1}s  |  <b>Epoch:</b> {(CurrentEpochIndex >= 0 ? $"T{CurrentEpochIndex}" : "-")}", _labelStyle);

            if (dataLogger != null && (CurrentState == SessionState.Running_Baseline || CurrentState == SessionState.Running_Feedback))
            {
                dataLogger.GetLiveEpochStats(out int nn, out float meanHr, out float rmssd);
                GUILayout.Label($"<b>Live Epoch Window:</b> NN={nn}  |  Mean HR={meanHr:F1} BPM  |  RMSSD={rmssd:F1} ms", _labelStyle);
            }

            DrawSharedHardwareToggles();
            GUILayout.Space(6);

            if (_isExitConfirmOpen)
            {
                GUILayout.Label("<b><color=#FFB74D>Exit-Abfrage auf dem VR-Board aktiv (pausiert)...</color></b>", _labelStyle);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Confirm Exit & Save", GUILayout.Height(28))) ConfirmSafeExit();
                if (GUILayout.Button("Cancel / Resume", GUILayout.Height(28))) CancelSafeExit();
                GUILayout.EndHorizontal();
            }
            else if (CurrentState == SessionState.BetweenTrials_Ready)
            {
                if (GUILayout.Button($"Start Block {CurrentTrialIndex + 1}/{PlannedTrialCount} ({cond.ConditionCode})", GUILayout.Height(30)))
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
            if (!_isExitConfirmOpen && GUILayout.Button("End Session & Save", GUILayout.Height(24)))
            {
                EndSessionEarly();
            }
        }

        private void DrawQuestionnaireInputs()
        {
            GUILayout.Label($"<b>Post-Condition Survey</b>  <i>(Washout: {PhaseElapsedSec:F0}s / {ActiveWashoutDurationSec:F0}s)</i>", _labelStyle);

            QuestionnaireConfig qCfg = ActiveQuestionnaireConfig;
            _draftResponse.EnsureInitialized(qCfg);

            bool prevChanged = GUI.changed;
            GUI.changed = false;

            if (qCfg.questions != null)
            {
                for (int i = 0; i < qCfg.questions.Count; i++)
                {
                    QuestionDefinition q = qCfg.questions[i];
                    if (q == null) continue;

                    string lbl = $"{i + 1}. {q.GetConsoleLabel()}";
                    GUILayout.BeginHorizontal();

                    switch (q.ParsedType)
                    {
                        case QuestionInputType.Binary:
                        {
                            bool cur = _draftResponse.GetBool(q);
                            GUILayout.Label(lbl, _labelStyle, GUILayout.Width(145));
                            if (GUILayout.Toggle(cur, " " + q.yesLabel, GUI.skin.button) && !cur)
                                _draftResponse.SetBool(q, true);
                            if (GUILayout.Toggle(!cur, " " + q.noLabel, GUI.skin.button) && cur)
                                _draftResponse.SetBool(q, false);
                            break;
                        }
                        case QuestionInputType.Choice:
                        {
                            string[] opts = q.options ?? new[] { "Option 1" };
                            int curIdx = q.GetChoiceIndex(_draftResponse.GetString(q));
                            GUILayout.Label(lbl, _labelStyle, GUILayout.Width(135));
                            int nextIdx = GUILayout.SelectionGrid(curIdx, opts, Mathf.Min(opts.Length, 3));
                            if (nextIdx != curIdx && nextIdx >= 0 && nextIdx < opts.Length)
                                _draftResponse.SetString(q, opts[nextIdx]);
                            break;
                        }
                        default: // Slider or Likert
                        {
                            int cur = _draftResponse.GetInt(q);
                            string valSuffix = q.ParsedType == QuestionInputType.Likert && string.IsNullOrWhiteSpace(q.unit)
                                ? $"{cur}/{q.max}"
                                : (string.IsNullOrWhiteSpace(q.unit) ? cur.ToString() : $"{cur} {q.unit.Trim()}");
                            GUILayout.Label($"{lbl}: <b>{valSuffix}</b>", _labelStyle, GUILayout.Width(165));
                            int next = Mathf.RoundToInt(GUILayout.HorizontalSlider(cur, q.min, q.max));
                            if (next != cur)
                                _draftResponse.SetInt(q, next);
                            break;
                        }
                    }

                    GUILayout.EndHorizontal();
                }
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label("Trial Notes:", _labelStyle, GUILayout.Width(80));
            _draftResponse.notes = GUILayout.TextField(_draftResponse.notes ?? string.Empty, 80);
            GUILayout.EndHorizontal();

            if (GUI.changed)
            {
                questionnaireDisplay?.SyncDraftFromExperimenter(_draftResponse);
            }
            GUI.changed |= prevChanged;

            bool canSubmit = !RequireWashoutCompleteNow || PhaseElapsedSec >= ActiveWashoutDurationSec;
            GUI.enabled = canSubmit;
            if (GUILayout.Button(canSubmit ? "Save Response & Continue" : "Waiting for Washout...", GUILayout.Height(28)))
            {
                SubmitQuestionnaireResponse(_draftResponse);
            }
            GUI.enabled = true;
        }

        private void DrawCompletedPanel()
        {
            string title = CurrentState == SessionState.Session_Completed
                ? $"Session Completed for {participantId}!"
                : $"Session Stopped ({_lastExitSummaryStatus}) for {participantId}";
            GUILayout.Label($"<b>{title}</b>", _labelStyle);
            GUILayout.Label($"Completed Blocks: {_debriefRecords.Count} / {PlannedTrialCount}", _labelStyle);
            if (dataLogger != null && !string.IsNullOrEmpty(dataLogger.ActiveSessionDirectory))
            {
                GUILayout.Label($"<size=11>Saved to: {dataLogger.ActiveSessionDirectory}</size>", _labelStyle);
            }
            if (GUILayout.Button("Return to Setup Menu", GUILayout.Height(28)))
            {
                ReturnToSetupMenu();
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

            if (pointerTargetTask != null)
            {
                pointerTargetTask.enableTask = GUILayout.Toggle(
                    pointerTargetTask.enableTask,
                    $" Nebenaufgabe ({pointerTargetTask.dwellDurationSec:F1} s Pointer)  [Block: {pointerTargetTask.TargetsCompletedInTrial}, Gesamt: {pointerTargetTask.TargetsCompletedTotal}]"
                );
            }

            if (feedbackController != null)
            {
                feedbackController.useSimulatedFallbackWhenNoUDP = GUILayout.Toggle(
                    feedbackController.useSimulatedFallbackWhenNoUDP,
                    $" Offline Sim HR Fallback ({feedbackController.simulatedBpm:F0} BPM)"
                );

                GUILayout.BeginHorizontal();
                GUILayout.Label("Audio Sound:", _labelStyle, GUILayout.Width(82));
                string[] clipNames = { "Organic", "Stethoscope", "Warm" };
                for (int i = 0; i < clipNames.Length; i++)
                {
                    if (GUILayout.Toggle(feedbackController.SelectedClipIndex == i, clipNames[i], GUI.skin.button))
                    {
                        if (feedbackController.SelectedClipIndex != i)
                        {
                            feedbackController.SelectHeartbeatClip(i);
                        }
                    }
                }
                GUILayout.EndHorizontal();

                if (feedbackController.peripheralVignette != null)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label("Visual Style:", _labelStyle, GUILayout.Width(96));
                    string[] styleNames = { "A: Blur", "B: Druck", "Hybrid A+B" };
                    int activeStyle = (int)feedbackController.peripheralVignette.visualStyle;
                    for (int i = 0; i < styleNames.Length; i++)
                    {
                        if (GUILayout.Toggle(activeStyle == i, styleNames[i], GUI.skin.button))
                        {
                            if (activeStyle != i)
                            {
                                feedbackController.peripheralVignette.ApplyVisualStyle((VisualPulseStyle)i);
                            }
                        }
                    }
                    GUILayout.EndHorizontal();

                    GUILayout.BeginHorizontal();
                    GUILayout.Label("Visual Intensity:", _labelStyle, GUILayout.Width(96));
                    string[] presetNames = { "Subtle", "Balanced", "Pronounced" };
                    int activePreset = (int)feedbackController.peripheralVignette.intensityPreset;
                    for (int i = 0; i < presetNames.Length; i++)
                    {
                        if (GUILayout.Toggle(activePreset == i, presetNames[i], GUI.skin.button))
                        {
                            if (activePreset != i)
                            {
                                feedbackController.peripheralVignette.ApplyIntensityPreset((VisualPulseIntensityPreset)i);
                            }
                        }
                    }
                    if (GUILayout.Button("Test Pulse", GUILayout.Width(76), GUILayout.Height(20)))
                    {
                        float testBpm = (polarReceiver != null && polarReceiver.IsReceivingData && polarReceiver.TrueBpm > 20)
                            ? polarReceiver.TrueBpm
                            : feedbackController.simulatedBpm;
                        feedbackController.peripheralVignette.TriggerPreviewBeat(testBpm);
                    }
                    GUILayout.EndHorizontal();
                }

                HeartbeatHapticEngine haptic = feedbackController.hapticEngine;
                if (haptic != null)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label("Haptic Pulse:", _labelStyle, GUILayout.Width(96));
                    string[] hapticPresetNames = { "Subtle", "Balanced", "Pronounced" };
                    int activeHapticPreset = (int)haptic.intensityPreset;
                    for (int i = 0; i < hapticPresetNames.Length; i++)
                    {
                        if (GUILayout.Toggle(activeHapticPreset == i, hapticPresetNames[i], GUI.skin.button))
                        {
                            if (activeHapticPreset != i)
                            {
                                haptic.ApplyIntensityPreset((HapticPulseIntensityPreset)i);
                            }
                        }
                    }
                    GUILayout.EndHorizontal();

                    GUILayout.BeginHorizontal();
                    GUILayout.Label("Haptic Hand:", _labelStyle, GUILayout.Width(96));
                    string[] handNames = { "Both", "Left", "Right" };
                    for (int i = 0; i < handNames.Length; i++)
                    {
                        if (GUILayout.Toggle((int)haptic.handTarget == i, handNames[i], GUI.skin.button))
                        {
                            haptic.handTarget = (HapticHandTarget)i;
                        }
                    }
                    GUILayout.EndHorizontal();

                    int controllers = haptic.ConnectedHapticControllerCount;
                    string controllerColor = controllers > 0 ? "#81C784" : "#FFA726";
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(
                        $"Haptic Gain ({Mathf.RoundToInt(feedbackController.hapticGain * 100f)}%)  <color={controllerColor}>[{controllers}/2 Controller]</color>:",
                        _labelStyle, GUILayout.Width(205));
                    feedbackController.hapticGain = GUILayout.HorizontalSlider(feedbackController.hapticGain, 0f, 1f);
                    if (GUILayout.Button("Test Haptic", GUILayout.Width(86), GUILayout.Height(20)))
                    {
                        float testBpm = (polarReceiver != null && polarReceiver.IsReceivingData && polarReceiver.TrueBpm > 20)
                            ? polarReceiver.TrueBpm
                            : feedbackController.simulatedBpm;
                        haptic.TriggerHeartbeat(testBpm, feedbackController.hapticGain);
                    }
                    GUILayout.EndHorizontal();
                }

                GUILayout.BeginHorizontal();
                GUILayout.Label($"Audio Vol ({Mathf.RoundToInt(feedbackController.audioVolume * 100f)}%):", _labelStyle, GUILayout.Width(115));
                feedbackController.audioVolume = GUILayout.HorizontalSlider(feedbackController.audioVolume, 0f, 1f);
                if (GUILayout.Button("Test Beat", GUILayout.Width(76), GUILayout.Height(20)))
                {
                    float testBpm = (polarReceiver != null && polarReceiver.IsReceivingData && polarReceiver.TrueBpm > 20)
                        ? polarReceiver.TrueBpm
                        : feedbackController.simulatedBpm;
                    if (feedbackController.audioEngine != null)
                    {
                        feedbackController.audioEngine.TriggerHeartbeat(testBpm, feedbackController.audioVolume);
                    }
                    else
                    {
                        feedbackController.TriggerManualBeat();
                    }
                }
                GUILayout.EndHorizontal();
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
