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
    /// Driven by a physiological arterial S1/S2 pressure-wave envelope with BPM-adaptive
    /// systolic timing, leaving the central FOV completely unobstructed for fixation/observation.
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
            CurrentPulseAmount = EvaluateArterialPulseEnvelope(0.042f * 0.5f, LastBeatBpm, out float wave);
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
        /// Evaluates a smooth physiological arterial pressure-wave pulse envelope with:
        /// - S1 aortic systolic ejection upstroke (~42 ms smoothstep) and organic runoff
        /// - S2 dicrotic secondary rebound at the BPM-adaptive systolic interval (~52% amplitude)
        /// - Smooth diastolic clearance before the next beat (never snaps or flashes).
        /// </summary>
        public static float EvaluateArterialPulseEnvelope(float elapsedSec, float bpm, out float systolicWave)
        {
            systolicWave = 0f;
            if (elapsedSec < 0f) return 0f;

            float rrSec = 60f / Mathf.Clamp(bpm, 35f, 180f);
            float maxWindow = Mathf.Min(0.85f * rrSec, 0.72f);
            if (elapsedSec >= maxWindow) return 0f;

            float s1ToS2 = ComputeSystolicIntervalSec(bpm);

            // S1 Systolic ejection wave
            const float s1RiseSec = 0.042f;
            float s1;
            if (elapsedSec < s1RiseSec)
            {
                float u = elapsedSec / s1RiseSec;
                s1 = u * u * (3f - 2f * u);
            }
            else
            {
                s1 = Mathf.Exp(-(elapsedSec - s1RiseSec) * 9.5f);
            }

            // Outward traveling systolic wave shimmer (peaks shortly after S1 upstroke)
            if (elapsedSec < 0.24f)
            {
                float wRise = Mathf.Clamp01(elapsedSec / 0.045f);
                float wDecay = Mathf.Exp(-Mathf.Max(0f, elapsedSec - 0.045f) * 11f);
                systolicWave = Mathf.Clamp01(wRise * wDecay);
            }

            // S2 Dicrotic notch / diastolic rebound
            float s2 = 0f;
            float s2Start = Mathf.Max(0.11f, s1ToS2 - 0.036f);
            if (elapsedSec >= s2Start)
            {
                float td = elapsedSec - s2Start;
                const float s2RiseSec = 0.036f;
                if (td < s2RiseSec)
                {
                    float u2 = td / s2RiseSec;
                    s2 = 0.52f * (u2 * u2 * (3f - 2f * u2));
                }
                else
                {
                    s2 = 0.52f * Mathf.Exp(-(td - s2RiseSec) * 8.5f);
                }
            }

            // Smooth end-of-cycle taper so envelope returns cleanly to 0 before next R-peak
            float tailFadeStart = maxWindow * 0.78f;
            float tailTaper = elapsedSec > tailFadeStart
                ? Mathf.Clamp01(1f - (elapsedSec - tailFadeStart) / Mathf.Max(0.02f, maxWindow - tailFadeStart))
                : 1f;

            float combined = Mathf.Max(s1, s2) * tailTaper;
            systolicWave *= tailTaper;
            return Mathf.Clamp01(combined);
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
