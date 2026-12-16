using System;
using UnityEngine;

namespace VRHeartbeatStudy
{
    public enum FeedbackModality
    {
        None_Baseline = 0,
        Visual = 1,
        Audio = 2,
        Haptic = 3,
        Combined = 4
    }

    public enum FeedbackSpeed
    {
        Real_Normal = 0,
        Faster_Plus20 = 1
    }

    /// <summary>
    /// Modular biofeedback router for the 4 (Visual/Audio/Haptic/Combined) x 2 (Real 0% / Faster +20%)
    /// within-subjects VR study design. Subscribes to PolarUDPReceiver.OnHeartbeatTriggered.
    /// </summary>
    public class HeartbeatFeedbackController : MonoBehaviour
    {
        [Header("Study Condition")]
        public FeedbackModality activeModality = FeedbackModality.None_Baseline;
        public FeedbackSpeed activeSpeed = FeedbackSpeed.Real_Normal;
        [Range(0.05f, 0.50f)]
        public float fasterOffsetPercent = 0.20f;

        [Header("System References")]
        public PolarUDPReceiver polarReceiver;
        public AudioSource heartbeatAudioSource;
        public PeripheralHeartbeatVignette peripheralVignette;
        public HeartbeatAudioEngine audioEngine;
        public HeartbeatHapticEngine hapticEngine;
        public Transform visualHeartRoot;
        public Renderer visualHeartRenderer;

        [Header("Audio Settings")]
        public string heartbeatClipResourcePath = "Audio/Heartbeats/Heartbeat_1_Internal_Deep";
        [Range(0f, 1f)]
        public float audioVolume = 0.85f;

        public string[] AvailableHeartbeatClipPaths { get; } =
        {
            "Audio/Heartbeats/Organic_ElevenLabs",
            "Audio/Heartbeats/Stethoscope_PhysioNet",
            "Audio/Heartbeats/Interoceptive_Warm"
        };

        public int SelectedClipIndex { get; private set; }
        public float LastBeatUnityTime { get; private set; } = -10f;
        public float LastAudioSystolicIntervalMs => audioEngine != null ? audioEngine.LastSystolicIntervalMs : 0f;
        public float LastHapticSystolicIntervalMs => hapticEngine != null ? hapticEngine.LastSystolicIntervalMs : 0f;

        [Header("Visual HUD Pulse Settings")]
        public float visualBaseScale = 0.105f;
        public float visualPulseMultiplier = 1.38f;
        [Range(0f, 1f)]
        public float visualBaseAlpha = 0.52f;
        [Range(0f, 1f)]
        public float visualPeakAlpha = 0.94f;

        [Header("Quest Controller Haptic Settings")]
        [Tooltip("Master gain for the Touch Plus S1/S2 vibrotactile heartbeat (shape & preset live on HeartbeatHapticEngine).")]
        [Range(0f, 1f)]
        public float hapticGain = 1.0f;

        [Header("Offline Preview Fallback (No Polar UDP Connected)")]
        public bool useSimulatedFallbackWhenNoUDP = false;
        [Range(40f, 140f)]
        public float simulatedBpm = 70f;

        /// <summary>
        /// Fired whenever a feedback stimulus beat is emitted (trueBpm, manipulatedBpm, isSimulatedFallback).
        /// </summary>
        public event Action<float, float, bool> OnFeedbackBeatEmitted;

        private static readonly int AlphaPropId = Shader.PropertyToID("_Alpha");
        private AudioClip _heartbeatClip;
        private MaterialPropertyBlock _mpb;
        private float _beatElapsed = 10f;
        private float _simTimer;
        private FeedbackModality _lastSyncedModality = (FeedbackModality)(-1);
        private FeedbackSpeed _lastSyncedSpeed = (FeedbackSpeed)(-1);
        private float _lastSyncedOffset = -1f;

        private void Awake()
        {
            _mpb = new MaterialPropertyBlock();

            if (polarReceiver == null)
            {
                polarReceiver = FindFirstObjectByType<PolarUDPReceiver>();
            }
            if (heartbeatAudioSource == null)
            {
                heartbeatAudioSource = GetComponent<AudioSource>();
            }
            if (heartbeatAudioSource != null)
            {
                heartbeatAudioSource.playOnAwake = false;
                heartbeatAudioSource.spatialBlend = 0f;
            }
            if (peripheralVignette == null)
            {
                peripheralVignette = FindFirstObjectByType<PeripheralHeartbeatVignette>(FindObjectsInactive.Include);
            }
            if (audioEngine == null)
            {
                audioEngine = GetComponent<HeartbeatAudioEngine>();
            }
            if (audioEngine == null)
            {
                audioEngine = gameObject.AddComponent<HeartbeatAudioEngine>();
            }
            audioEngine.EnsureInitialized();
            SelectedClipIndex = (int)audioEngine.ActiveProfile;
            EnsureHapticEngine();

            LoadHeartbeatClip(heartbeatClipResourcePath);

            SyncConditionState(force: true);
            ApplyVisualPulse(0f);
        }

        private void LoadHeartbeatClip(string resourcePath)
        {
            if (!string.IsNullOrEmpty(resourcePath))
            {
                heartbeatClipResourcePath = resourcePath;
            }

            _heartbeatClip = Resources.Load<AudioClip>(heartbeatClipResourcePath);
            if (_heartbeatClip == null)
            {
                _heartbeatClip = CreateFallbackLubDubClip();
            }
        }

        public void SelectHeartbeatClip(int index)
        {
            int count = audioEngine != null ? HeartbeatAudioEngine.ProfileCount : AvailableHeartbeatClipPaths.Length;
            if (count <= 0) return;
            int clamped = ((index % count) + count) % count;
            SelectedClipIndex = clamped;
            if (audioEngine != null)
            {
                audioEngine.SelectProfile(clamped);
            }
        }

        private void OnEnable()
        {
            if (polarReceiver != null)
            {
                polarReceiver.OnHeartbeatTriggered.AddListener(OnHeartbeat);
            }
        }

        private void OnDisable()
        {
            if (polarReceiver != null)
            {
                polarReceiver.OnHeartbeatTriggered.RemoveListener(OnHeartbeat);
            }
            if (hapticEngine != null) hapticEngine.StopAllHaptics();
            if (peripheralVignette != null) peripheralVignette.SetActiveImmediate(false);
            if (audioEngine != null) audioEngine.StopAllScheduledVoices();
        }

        public void SetCondition(FeedbackModality modality, FeedbackSpeed speed)
        {
            activeModality = modality;
            activeSpeed = speed;
            SyncConditionState(force: true);
        }

        public void TriggerManualBeat()
        {
            float bpm = (polarReceiver != null && polarReceiver.ManipulatedBpm > 20f)
                ? polarReceiver.ManipulatedBpm
                : simulatedBpm * (activeSpeed == FeedbackSpeed.Faster_Plus20 ? (1f + fasterOffsetPercent) : 1f);
            OnHeartbeat(bpm);
        }

        private void SyncConditionState(bool force)
        {
            if (!force &&
                _lastSyncedModality == activeModality &&
                _lastSyncedSpeed == activeSpeed &&
                Mathf.Approximately(_lastSyncedOffset, fasterOffsetPercent))
            {
                return;
            }

            _lastSyncedModality = activeModality;
            _lastSyncedSpeed = activeSpeed;
            _lastSyncedOffset = fasterOffsetPercent;

            if (polarReceiver != null)
            {
                polarReceiver.manipulationPercentage = fasterOffsetPercent;
                polarReceiver.manipulationMode = activeSpeed == FeedbackSpeed.Faster_Plus20
                    ? HeartRateManipulationMode.Faster
                    : HeartRateManipulationMode.Real;
            }

            bool visualActive = activeModality == FeedbackModality.Visual || activeModality == FeedbackModality.Combined;
            bool audioActive = activeModality == FeedbackModality.Audio || activeModality == FeedbackModality.Combined;
            bool hapticActive = activeModality == FeedbackModality.Haptic || activeModality == FeedbackModality.Combined;

            if (peripheralVignette != null)
            {
                peripheralVignette.SetActive(visualActive);
                if (visualHeartRoot != null)
                {
                    visualHeartRoot.gameObject.SetActive(false);
                }
            }
            else if (visualHeartRoot != null)
            {
                visualHeartRoot.gameObject.SetActive(visualActive);
            }
            if (!audioActive)
            {
                audioEngine?.StopAllScheduledVoices();
            }
            if (!hapticActive)
            {
                hapticEngine?.StopAllHaptics();
            }
        }

        /// <summary>
        /// Resolves (or lazily adds) the HeartbeatHapticEngine on this GameObject so scenes built before
        /// the haptic engine existed still get the full S1/S2 vibrotactile feedback.
        /// </summary>
        public HeartbeatHapticEngine EnsureHapticEngine()
        {
            if (hapticEngine == null)
            {
                hapticEngine = GetComponent<HeartbeatHapticEngine>();
            }
            if (hapticEngine == null)
            {
                hapticEngine = gameObject.AddComponent<HeartbeatHapticEngine>();
            }
            hapticEngine.EnsureInitialized();
            return hapticEngine;
        }

        private void Update()
        {
            SyncConditionState(force: false);

            // Optional offline preview generator when no live Polar UDP bridge is running
            if (useSimulatedFallbackWhenNoUDP && (polarReceiver == null || !polarReceiver.IsReceivingData))
            {
                float mult = activeSpeed == FeedbackSpeed.Faster_Plus20 ? (1f + fasterOffsetPercent) : 1f;
                float effectiveBpm = Mathf.Max(30f, simulatedBpm * mult);
                float interval = 60f / effectiveBpm;
                _simTimer += Time.unscaledDeltaTime;
                if (_simTimer >= interval)
                {
                    _simTimer -= interval;
                    OnHeartbeat(effectiveBpm);
                }
            }
            else
            {
                _simTimer = 0f;
            }

            bool visualFallbackActive = activeModality == FeedbackModality.Visual || activeModality == FeedbackModality.Combined;
            if (visualFallbackActive && peripheralVignette == null && visualHeartRoot != null)
            {
                _beatElapsed += Time.unscaledDeltaTime;
                float pulse = EvaluateLubDubEnvelope(_beatElapsed);
                ApplyVisualPulse(pulse);
            }
        }

        public void OnHeartbeat(float manipulatedBpm)
        {
            if (activeModality != FeedbackModality.None_Baseline)
            {
                LastBeatUnityTime = Time.unscaledTime;
            }

            bool usingSim = useSimulatedFallbackWhenNoUDP && (polarReceiver == null || !polarReceiver.IsReceivingData);
            float trueBpm = (!usingSim && polarReceiver != null && polarReceiver.TrueBpm > 0)
                ? polarReceiver.TrueBpm
                : simulatedBpm;
            OnFeedbackBeatEmitted?.Invoke(trueBpm, manipulatedBpm, usingSim);

            switch (activeModality)
            {
                case FeedbackModality.Visual:
                    TriggerVisualBeat(manipulatedBpm);
                    break;

                case FeedbackModality.Audio:
                    TriggerAudioBeat(manipulatedBpm);
                    break;

                case FeedbackModality.Haptic:
                    TriggerHapticBeat(manipulatedBpm);
                    break;

                case FeedbackModality.Combined:
                    TriggerVisualBeat(manipulatedBpm);
                    TriggerAudioBeat(manipulatedBpm);
                    TriggerHapticBeat(manipulatedBpm);
                    break;

                case FeedbackModality.None_Baseline:
                default:
                    break;
            }
        }

        private void TriggerVisualBeat(float manipulatedBpm)
        {
            if (peripheralVignette != null)
            {
                peripheralVignette.TriggerBeat(manipulatedBpm);
            }
            else
            {
                _beatElapsed = 0f;
                ApplyVisualPulse(1f);
            }
        }

        private void TriggerAudioBeat(float manipulatedBpm)
        {
            if (audioEngine != null)
            {
                audioEngine.TriggerHeartbeat(manipulatedBpm, audioVolume);
            }
            else if (heartbeatAudioSource != null && _heartbeatClip != null)
            {
                heartbeatAudioSource.PlayOneShot(_heartbeatClip, audioVolume);
            }
        }

        private void TriggerHapticBeat(float manipulatedBpm)
        {
            EnsureHapticEngine().TriggerHeartbeat(manipulatedBpm, hapticGain);
        }

        private static float EvaluateLubDubEnvelope(float t)
        {
            if (t < 0f || t > 0.42f) return 0f;

            // Primary systolic "Lub" peak
            float lub = 0f;
            if (t < 0.16f)
            {
                float rise = Mathf.Clamp01(t / 0.035f);
                float decay = Mathf.Exp(-Mathf.Max(0f, t - 0.035f) * 20f);
                lub = rise * decay;
            }

            // Secondary diastolic "Dub" peak
            float dub = 0f;
            if (t >= 0.13f && t < 0.40f)
            {
                float td = t - 0.13f;
                float rise2 = Mathf.Clamp01(td / 0.035f);
                float decay2 = Mathf.Exp(-Mathf.Max(0f, td - 0.035f) * 18f);
                dub = 0.58f * rise2 * decay2;
            }

            return Mathf.Clamp01(Mathf.Max(lub, dub));
        }

        private void ApplyVisualPulse(float normalizedPulse)
        {
            if (visualHeartRoot != null)
            {
                float scale = visualBaseScale * Mathf.Lerp(1.0f, visualPulseMultiplier, normalizedPulse);
                visualHeartRoot.localScale = Vector3.one * scale;
            }

            if (visualHeartRenderer != null)
            {
                float alpha = Mathf.Lerp(visualBaseAlpha, visualPeakAlpha, normalizedPulse);
                visualHeartRenderer.GetPropertyBlock(_mpb);
                _mpb.SetFloat(AlphaPropId, alpha);
                visualHeartRenderer.SetPropertyBlock(_mpb);
            }
        }

        private static AudioClip CreateFallbackLubDubClip()
        {
            const int sampleRate = 44100;
            const float duration = 0.38f;
            int totalSamples = Mathf.CeilToInt(sampleRate * duration);
            float[] samples = new float[totalSamples];

            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                float sample = 0f;

                if (t < 0.12f)
                {
                    float env = Mathf.Sin((t / 0.12f) * Mathf.PI) * Mathf.Exp(-t * 18f);
                    sample += env * (0.75f * Mathf.Sin(2f * Mathf.PI * 58f * t) + 0.25f * Mathf.Sin(2f * Mathf.PI * 116f * t));
                }

                if (t >= 0.16f && t < 0.27f)
                {
                    float t2 = t - 0.16f;
                    float env2 = Mathf.Sin((t2 / 0.11f) * Mathf.PI) * Mathf.Exp(-t2 * 22f);
                    sample += 0.65f * env2 * (0.7f * Mathf.Sin(2f * Mathf.PI * 72f * t2) + 0.3f * Mathf.Sin(2f * Mathf.PI * 144f * t2));
                }

                samples[i] = Mathf.Clamp(sample * 1.35f, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("StudyFallback_LubDub", totalSamples, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
