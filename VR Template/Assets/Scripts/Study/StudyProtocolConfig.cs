using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR;

namespace VRHeartbeatStudy
{
    public enum StudyPhase
    {
        Idle = 0,
        Baseline = 1,
        Feedback = 2,
        Washout = 3
    }

    /// <summary>
    /// Trial timeline scaffold supporting 30 s Pre-Stimulus Baseline (T0),
    /// 180-240 s Feedback Exposure segmented into 30 s ANOVA epochs (T1..T6/T8),
    /// and post-condition Washout. Includes an optional Desktop Experimenter Overlay (Tab / H).
    /// </summary>
    public class StudyProtocolConfig : MonoBehaviour
    {
        [Header("Study References")]
        public HeartbeatFeedbackController feedbackController;
        public StudyEnvironmentRig environmentRig;
        public ForestAmbientAudio ambientAudio;

        [Header("ANOVA Timeline Settings (Seconds)")]
        [Range(10f, 90f)]
        public float baselineDurationSec = 30f;

        [Range(60f, 300f)]
        public float feedbackDurationSec = 180f;

        [Range(10f, 60f)]
        public float epochDurationSec = 30f;

        [Range(10f, 120f)]
        public float washoutDurationSec = 60f;

        [Header("Experimenter Desktop Overlay (Toggle with Tab or H)")]
        public bool showExperimenterOverlay = false;

        [Header("Lifecycle Events")]
        public UnityEvent<StudyPhase> OnPhaseChanged = new UnityEvent<StudyPhase>();
        public UnityEvent<int> OnEpochChanged = new UnityEvent<int>();

        public StudyPhase CurrentPhase { get; private set; } = StudyPhase.Idle;
        public float PhaseElapsedSec { get; private set; }
        public int CurrentEpochIndex { get; private set; } = -1;
        public int TotalFeedbackEpochs => Mathf.Max(1, Mathf.CeilToInt(feedbackDurationSec / Mathf.Max(1f, epochDurationSec)));

        private FeedbackModality _pendingModality = FeedbackModality.Visual;
        private FeedbackSpeed _pendingSpeed = FeedbackSpeed.Real_Normal;
        private GUIStyle _boxStyle;
        private GUIStyle _labelStyle;
        private bool _hasSessionManager;

        private void Awake()
        {
            if (feedbackController == null) feedbackController = FindFirstObjectByType<HeartbeatFeedbackController>();
            if (environmentRig == null) environmentRig = FindFirstObjectByType<StudyEnvironmentRig>();
            if (ambientAudio == null) ambientAudio = FindFirstObjectByType<ForestAmbientAudio>();
            _hasSessionManager = FindFirstObjectByType<StudySessionManager>() != null;
        }

        public void StartTrial(FeedbackModality modality, FeedbackSpeed speed)
        {
            _pendingModality = modality;
            _pendingSpeed = speed;

            PhaseElapsedSec = 0f;
            SetPhase(StudyPhase.Baseline);
            SetEpoch(0); // T0 = Pre-Stimulus Baseline

            if (feedbackController != null)
            {
                feedbackController.SetCondition(FeedbackModality.None_Baseline, _pendingSpeed);
            }
        }

        public void StopTrial()
        {
            PhaseElapsedSec = 0f;
            SetPhase(StudyPhase.Idle);
            SetEpoch(-1);

            if (feedbackController != null)
            {
                feedbackController.SetCondition(FeedbackModality.None_Baseline, _pendingSpeed);
            }
        }

        private void SetPhase(StudyPhase next)
        {
            if (CurrentPhase == next) return;
            CurrentPhase = next;
            OnPhaseChanged?.Invoke(next);
        }

        private void SetEpoch(int epochIndex)
        {
            if (CurrentEpochIndex == epochIndex) return;
            CurrentEpochIndex = epochIndex;
            OnEpochChanged?.Invoke(epochIndex);
        }

        private void Update()
        {
            if (!_hasSessionManager && !XRSettings.isDeviceActive && (Input.GetKeyDown(KeyCode.Tab) || Input.GetKeyDown(KeyCode.H)))
            {
                showExperimenterOverlay = !showExperimenterOverlay;
            }

            if (CurrentPhase == StudyPhase.Idle) return;

            PhaseElapsedSec += Time.unscaledDeltaTime;

            switch (CurrentPhase)
            {
                case StudyPhase.Baseline:
                    if (PhaseElapsedSec >= baselineDurationSec)
                    {
                        PhaseElapsedSec = 0f;
                        SetPhase(StudyPhase.Feedback);
                        SetEpoch(1); // T1
                        if (feedbackController != null)
                        {
                            feedbackController.SetCondition(_pendingModality, _pendingSpeed);
                        }
                    }
                    break;

                case StudyPhase.Feedback:
                    int epoch = Mathf.Clamp(
                        Mathf.FloorToInt(PhaseElapsedSec / Mathf.Max(1f, epochDurationSec)) + 1,
                        1,
                        TotalFeedbackEpochs
                    );
                    SetEpoch(epoch);

                    if (PhaseElapsedSec >= feedbackDurationSec)
                    {
                        PhaseElapsedSec = 0f;
                        SetPhase(StudyPhase.Washout);
                        SetEpoch(-1);
                        if (feedbackController != null)
                        {
                            feedbackController.SetCondition(FeedbackModality.None_Baseline, _pendingSpeed);
                        }
                    }
                    break;

                case StudyPhase.Washout:
                    if (PhaseElapsedSec >= washoutDurationSec)
                    {
                        StopTrial();
                    }
                    break;
            }
        }

        private void OnGUI()
        {
            if (_hasSessionManager || XRSettings.isDeviceActive || !showExperimenterOverlay) return;

            if (_labelStyle == null)
            {
                _labelStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    richText = true
                };
            }
            if (_boxStyle == null)
            {
                _boxStyle = new GUIStyle(GUI.skin.box);
            }

            const float width = 328f;
            const float height = 340f;
            GUILayout.BeginArea(new Rect(Screen.width - width - 16f, 16f, width, height), _boxStyle);
            GUILayout.Label("<b><size=14>Study Experimenter Controls</size></b>  <i>(Tab/H)</i>", _labelStyle);
            GUILayout.Space(4);

            if (feedbackController != null)
            {
                GUILayout.Label($"<b>Modality (Factor A):</b> {feedbackController.activeModality}", _labelStyle);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Baseline")) feedbackController.SetCondition(FeedbackModality.None_Baseline, feedbackController.activeSpeed);
                if (GUILayout.Button("Visual")) feedbackController.SetCondition(FeedbackModality.Visual, feedbackController.activeSpeed);
                if (GUILayout.Button("Audio")) feedbackController.SetCondition(FeedbackModality.Audio, feedbackController.activeSpeed);
                if (GUILayout.Button("Haptic")) feedbackController.SetCondition(FeedbackModality.Haptic, feedbackController.activeSpeed);
                GUILayout.EndHorizontal();

                GUILayout.Space(4);
                GUILayout.Label($"<b>Speed (Factor B):</b> {feedbackController.activeSpeed}", _labelStyle);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Normal (0%)")) feedbackController.SetCondition(feedbackController.activeModality, FeedbackSpeed.Real_Normal);
                if (GUILayout.Button("Faster (+20%)")) feedbackController.SetCondition(feedbackController.activeModality, FeedbackSpeed.Faster_Plus20);
                GUILayout.EndHorizontal();

                GUILayout.Space(4);
                feedbackController.useSimulatedFallbackWhenNoUDP = GUILayout.Toggle(
                    feedbackController.useSimulatedFallbackWhenNoUDP,
                    $" Offline Sim HR ({feedbackController.simulatedBpm:F0} BPM)"
                );
                if (GUILayout.Button("Trigger Manual Beat")) feedbackController.TriggerManualBeat();
            }

            GUILayout.Space(6);
            if (environmentRig != null)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label($"<b>Posture:</b> {environmentRig.postureMode}", _labelStyle, GUILayout.Width(130));
                if (GUILayout.Button("Seated")) environmentRig.SetPosture(PostureMode.Seated);
                if (GUILayout.Button("Standing")) environmentRig.SetPosture(PostureMode.Standing);
                GUILayout.EndHorizontal();
            }

            if (ambientAudio != null)
            {
                ambientAudio.enableAmbience = GUILayout.Toggle(ambientAudio.enableAmbience, " Forest Breeze Ambience");
            }

            GUILayout.Space(6);
            string epochLabel = CurrentEpochIndex >= 0 ? $"T{CurrentEpochIndex}" : "-";
            GUILayout.Label($"<b>Trial Phase:</b> {CurrentPhase} | <b>Epoch:</b> {epochLabel} | <b>Elapsed:</b> {PhaseElapsedSec:F1}s", _labelStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Start Trial (30s Base + 180s)"))
            {
                var mod = feedbackController != null ? feedbackController.activeModality : FeedbackModality.Visual;
                if (mod == FeedbackModality.None_Baseline) mod = FeedbackModality.Visual;
                var spd = feedbackController != null ? feedbackController.activeSpeed : FeedbackSpeed.Real_Normal;
                StartTrial(mod, spd);
            }
            if (GUILayout.Button("Stop", GUILayout.Width(64)))
            {
                StopTrial();
            }
            GUILayout.EndHorizontal();

            GUILayout.EndArea();
        }
    }
}
