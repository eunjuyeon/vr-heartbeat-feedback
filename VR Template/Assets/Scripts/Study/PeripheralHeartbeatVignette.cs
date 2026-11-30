using UnityEngine;

namespace VRHeartbeatStudy
{
    public enum VisualPulseIntensityPreset
    {
        Subtle = 0,
        Balanced = 1,
        Pronounced = 2
    }

    /// <summary>
    /// Controls the game-style peripheral vascular heartbeat vignette.
    /// Driven by a single smooth, BPM-adaptive physiological pulse wave per heartbeat
    /// (unimodal swell and unhurried fade, zero double-blink), leaving the central FOV
    /// completely unobstructed for fixation/observation.
    /// </summary>
    public class PeripheralHeartbeatVignette : MonoBehaviour
    {
        [Header("References")]
        public Renderer vignetteRenderer;

        [Header("Preset & Transitions")]
        public VisualPulseIntensityPreset intensityPreset = VisualPulseIntensityPreset.Balanced;
        [Range(0.05f, 1.0f)]
        public float fadeInSec = 0.35f;
        [Range(0.05f, 1.0f)]
        public float fadeOutSec = 0.35f;

        [Header("Vascular Palette & Geometry")]
        public Color innerArterialColor = new Color(0.86f, 0.12f, 0.16f, 1.0f);
        public Color outerVenousColor = new Color(0.48f, 0.04f, 0.07f, 1.0f);
        [Range(0f, 0.30f)]
        public float baseRestAlpha = 0.045f;
        [Range(0f, 0.85f)]
        public float peakAlpha = 0.50f;
        [Range(0.40f, 0.95f)]
        public float innerRadius = 0.65f;
        [Range(0.85f, 1.45f)]
        public float outerRadius = 1.12f;
        [Range(0f, 0.22f)]
        public float pulseInwardReach = 0.105f;
        [Range(0f, 0.35f)]
        public float organicNoiseAmount = 0.14f;
        [Range(0.6f, 1.2f)]
        public float aspectCompensation = 0.86f;

        public float CurrentPulseAmount { get; private set; }
        public float CurrentSystolicWave { get; private set; }
        public float CurrentVisibility { get; private set; }
        public float LastBeatBpm { get; private set; } = 70f;
        public bool IsTargetActive { get; private set; }
        public bool IsEffectVisible => gameObject.activeSelf && CurrentVisibility > 0.001f;

        private static readonly int InnerColorId = Shader.PropertyToID("_InnerColor");
        private static readonly int OuterColorId = Shader.PropertyToID("_OuterColor");
        private static readonly int PulseAmountId = Shader.PropertyToID("_PulseAmount");
        private static readonly int SystolicWaveId = Shader.PropertyToID("_SystolicWave");
        private static readonly int VisibilityId = Shader.PropertyToID("_Visibility");
        private static readonly int BaseRestAlphaId = Shader.PropertyToID("_BaseRestAlpha");
        private static readonly int PeakAlphaId = Shader.PropertyToID("_PeakAlpha");
        private static readonly int InnerRadiusId = Shader.PropertyToID("_InnerRadius");
        private static readonly int OuterRadiusId = Shader.PropertyToID("_OuterRadius");
        private static readonly int PulseInwardReachId = Shader.PropertyToID("_PulseInwardReach");
        private static readonly int OrganicNoiseAmountId = Shader.PropertyToID("_OrganicNoiseAmount");
        private static readonly int AspectCompensationId = Shader.PropertyToID("_AspectCompensation");

        private MaterialPropertyBlock _mpb;
        private float _beatElapsed = 10f;

        private void Awake()
        {
            if (vignetteRenderer == null)
            {
                vignetteRenderer = GetComponent<Renderer>();
            }
            _mpb = new MaterialPropertyBlock();
            ApplyIntensityPreset(intensityPreset);
            SetActiveImmediate(false);
        }

        public void ApplyIntensityPreset(VisualPulseIntensityPreset preset)
        {
            intensityPreset = preset;
            switch (preset)
            {
                case VisualPulseIntensityPreset.Subtle:
                    baseRestAlpha = 0.025f;
                    peakAlpha = 0.34f;
                    innerRadius = 0.70f;
                    pulseInwardReach = 0.075f;
                    break;
                case VisualPulseIntensityPreset.Pronounced:
                    baseRestAlpha = 0.065f;
                    peakAlpha = 0.64f;
                    innerRadius = 0.59f;
                    pulseInwardReach = 0.130f;
                    break;
                case VisualPulseIntensityPreset.Balanced:
                default:
                    baseRestAlpha = 0.045f;
                    peakAlpha = 0.50f;
                    innerRadius = 0.65f;
                    pulseInwardReach = 0.105f;
                    break;
            }
            PushShaderProperties();
        }

        public void SetActive(bool active)
        {
            IsTargetActive = active;
            if (active && !gameObject.activeSelf)
            {
                gameObject.SetActive(true);
            }
            if (!active && CurrentVisibility <= 0.001f && gameObject.activeSelf)
            {
                gameObject.SetActive(false);
            }
        }

        public void SetActiveImmediate(bool active)
        {
            IsTargetActive = active;
            CurrentVisibility = active ? 1f : 0f;
            if (!active)
            {
                CurrentPulseAmount = 0f;
                CurrentSystolicWave = 0f;
                _beatElapsed = 10f;
            }

            if (active && !gameObject.activeSelf)
            {
                gameObject.SetActive(true);
            }
            PushShaderProperties();
            if (!active && gameObject.activeSelf)
            {
                gameObject.SetActive(false);
            }
        }

        public void TriggerBeat(float bpm)
        {
            LastBeatBpm = Mathf.Clamp(bpm, 35f, 180f);
            _beatElapsed = 0f;
            if (!IsTargetActive)
            {
                SetActive(true);
            }
            CurrentPulseAmount = EvaluateArterialPulseEnvelope(0f, LastBeatBpm, out float wave);
            CurrentSystolicWave = wave;
            PushShaderProperties();
        }

        /// <summary>
        /// Deterministic preview hook for Editor verification and screenshot capture.
        /// </summary>
        public void SetPulseForPreview(float elapsedSec, float bpm, float visibility = 1f)
        {
            IsTargetActive = visibility > 0.001f;
            CurrentVisibility = Mathf.Clamp01(visibility);
            LastBeatBpm = Mathf.Clamp(bpm, 35f, 180f);
            _beatElapsed = Mathf.Max(0f, elapsedSec);

            if (CurrentVisibility > 0.001f && !gameObject.activeSelf)
            {
                gameObject.SetActive(true);
            }

            CurrentPulseAmount = EvaluateArterialPulseEnvelope(_beatElapsed, LastBeatBpm, out float wave);
            CurrentSystolicWave = wave;
            PushShaderProperties();

            if (CurrentVisibility <= 0.001f && gameObject.activeSelf)
            {
                gameObject.SetActive(false);
            }
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            float targetVis = IsTargetActive ? 1f : 0f;
            float fadeDur = IsTargetActive ? Mathf.Max(0.05f, fadeInSec) : Mathf.Max(0.05f, fadeOutSec);
            CurrentVisibility = Mathf.MoveTowards(CurrentVisibility, targetVis, dt / fadeDur);

            _beatElapsed += dt;
            CurrentPulseAmount = EvaluateArterialPulseEnvelope(_beatElapsed, LastBeatBpm, out float wave);
            CurrentSystolicWave = wave;

            PushShaderProperties();

            if (!IsTargetActive && CurrentVisibility <= 0.001f && gameObject.activeSelf)
            {
                CurrentPulseAmount = 0f;
                CurrentSystolicWave = 0f;
                gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// Computes BPM-adaptive physiological systolic S1->S2 interval (seconds) grounded in
        /// Weissler's electromechanical systole slope.
        /// </summary>
        public static float ComputeSystolicIntervalSec(float bpm)
        {
            float clampedBpm = Mathf.Clamp(bpm, 35f, 180f);
            float rrSec = 60f / clampedBpm;
            float weisslerSec = 0.375f - 0.00175f * Mathf.Clamp(bpm, 40f, 160f);
            return Mathf.Clamp(weisslerSec, 0.150f, Mathf.Min(0.285f, rrSec * 0.42f));
        }

        /// <summary>
        /// Computes the BPM-adaptive duration (seconds) of a single smooth peripheral pulse wave,
        /// leaving ~28-38% calm rest before the next beat.
        /// </summary>
        public static float ComputePulseDurationSec(float bpm)
        {
            float rrSec = 60f / Mathf.Clamp(bpm, 35f, 180f);
            return Mathf.Clamp(rrSec * 0.72f, 0.28f, 0.62f);
        }

        /// <summary>
        /// Evaluates a single, sustained, unimodal physiological pulse wave per heartbeat:
        /// - Smooth smoothstep swell up to a rounded crest (~22% of pulse duration)
        /// - Unhurried raised-cosine fade back to rest (zero secondary bounce or blinking)
        /// - Clean clearance before the next R-peak across 35..180 BPM.
        /// </summary>
        public static float EvaluateArterialPulseEnvelope(float elapsedSec, float bpm, out float systolicWave)
        {
            systolicWave = 0f;
            float pulseDuration = ComputePulseDurationSec(bpm);
            if (elapsedSec < 0f || elapsedSec >= pulseDuration)
            {
                return 0f;
            }

            float u = elapsedSec / pulseDuration;
            const float peakU = 0.22f;

            float pulse;
            if (u < peakU)
            {
                float r = u / peakU;
                pulse = r * r * (3f - 2f * r);
            }
            else
            {
                float d = (u - peakU) / (1f - peakU);
                float smoothDrop = 0.5f * (1f + Mathf.Cos(d * Mathf.PI));
                pulse = Mathf.Pow(smoothDrop, 1.35f);
            }

            if (u < 0.65f)
            {
                systolicWave = Mathf.Sin((u / 0.65f) * Mathf.PI) * 0.75f;
            }

            return Mathf.Clamp01(pulse);
        }

        private void PushShaderProperties()
        {
            if (vignetteRenderer == null)
            {
                vignetteRenderer = GetComponent<Renderer>();
            }
            if (vignetteRenderer == null) return;
            if (_mpb == null) _mpb = new MaterialPropertyBlock();

            vignetteRenderer.GetPropertyBlock(_mpb);
            _mpb.SetColor(InnerColorId, innerArterialColor);
            _mpb.SetColor(OuterColorId, outerVenousColor);
            _mpb.SetFloat(PulseAmountId, CurrentPulseAmount);
            _mpb.SetFloat(SystolicWaveId, CurrentSystolicWave);
            _mpb.SetFloat(VisibilityId, CurrentVisibility);
            _mpb.SetFloat(BaseRestAlphaId, baseRestAlpha);
            _mpb.SetFloat(PeakAlphaId, peakAlpha);
            _mpb.SetFloat(InnerRadiusId, innerRadius);
            _mpb.SetFloat(OuterRadiusId, outerRadius);
            _mpb.SetFloat(PulseInwardReachId, pulseInwardReach);
            _mpb.SetFloat(OrganicNoiseAmountId, organicNoiseAmount);
            _mpb.SetFloat(AspectCompensationId, aspectCompensation);
            vignetteRenderer.SetPropertyBlock(_mpb);
        }
    }
}
