using UnityEngine;

namespace VRHeartbeatStudy
{
    public enum VisualPulseIntensityPreset
    {
        Subtle = 0,
        Balanced = 1,
        Pronounced = 2
    }

    public enum VisualPulseStyle
    {
        FocusBlur_A = 0,
        OcularPressure_B = 1,
        Hybrid_AB = 2
    }

    /// <summary>
    /// Controls the optical peripheral heartbeat biofeedback effect.
    /// Supports switchable physiological styles (Konzept A: FocusBlur_A, Konzept B: OcularPressure_B,
    /// and Hybrid_AB) driven by a single smooth, BPM-adaptive unimodal pulse wave per heartbeat,
    /// leaving the central FOV 100% sharp and unobstructed.
    /// </summary>
    public class PeripheralHeartbeatVignette : MonoBehaviour
    {
        [Header("References")]
        public PeripheralHeartbeatOpticalPass opticalPass;
        public Material effectMaterial;

        [Header("Optical Style & Intensity")]
        public VisualPulseStyle visualStyle = VisualPulseStyle.Hybrid_AB;
        public VisualPulseIntensityPreset intensityPreset = VisualPulseIntensityPreset.Balanced;
        [Range(0.05f, 1.0f)]
        public float fadeInSec = 0.35f;
        [Range(0.05f, 1.0f)]
        public float fadeOutSec = 0.35f;

        [Header("Progressive Optical Blur")]
        [Range(0f, 0.35f)]
        public float restBlurStrength = 0.06f;
        [Range(0f, 1.0f)]
        public float peakBlurStrength = 0.90f;
        [Range(0.5f, 1.8f)]
        public float blurSpreadScale = 1.0f;

        [Header("Physiological Ocular Dimming & Desaturation (Color-Neutral)")]
        [Range(0f, 0.20f)]
        public float restDarkening = 0.02f;
        [Range(0f, 0.60f)]
        public float peakDarkening = 0.22f;
        [Range(0f, 0.20f)]
        public float restDesaturation = 0.01f;
        [Range(0f, 0.60f)]
        public float peakDesaturation = 0.18f;

        [Header("Peripheral Geometry & Organic Contour")]
        [Range(0.40f, 0.90f)]
        public float innerRadius = 0.62f;
        [Range(0.85f, 1.45f)]
        public float outerRadius = 1.16f;
        [Range(0f, 0.22f)]
        public float pulseInwardReach = 0.09f;
        [Range(0f, 0.35f)]
        public float organicNoiseAmount = 0.14f;
        [Range(0.6f, 1.2f)]
        public float aspectCompensation = 0.86f;

        [Header("VR Headset Lens Compensation (XR only)")]
        [Tooltip("On Quest the outer ~30% of each eye buffer sits at the blurry/hidden lens edge, so the " +
                 "desktop-tuned periphery is barely visible. Scales the vignette radii inward and boosts " +
                 "dimming/desaturation only while an XR device is active (desktop preview unchanged).")]
        public bool applyVrLensCompensation = true;
        [Range(0.55f, 1.0f)]
        public float vrRadiusScale = 0.74f;
        [Range(1.0f, 2.5f)]
        public float vrDarkeningGain = 1.6f;
        [Range(1.0f, 2.5f)]
        public float vrDesaturationGain = 1.4f;

        public float CurrentPulseAmount { get; private set; }
        public float CurrentSystolicWave { get; private set; }
        public float CurrentVisibility { get; private set; }
        public float LastBeatBpm { get; private set; } = 70f;
        public bool IsTargetActive { get; private set; }
        public bool IsEffectVisible => gameObject.activeSelf && CurrentVisibility > 0.001f;

        private float _beatElapsed = 10f;
        private bool _isOneShotPreview;

        private void Awake()
        {
            EnsureOpticalPassResolved();
            ApplyStyleAndIntensity(visualStyle, intensityPreset);
            SetActiveImmediate(false);
        }

        private void OnDisable()
        {
            _isOneShotPreview = false;
            if (opticalPass != null)
            {
                opticalPass.enabled = false;
            }
        }

        public static string GetStyleDisplayName(VisualPulseStyle style)
        {
            switch (style)
            {
                case VisualPulseStyle.FocusBlur_A:
                    return "A: Fokus-Blur";
                case VisualPulseStyle.OcularPressure_B:
                    return "B: Okulärer Druck";
                case VisualPulseStyle.Hybrid_AB:
                default:
                    return "Hybrid A+B";
            }
        }

        public void ApplyVisualStyle(VisualPulseStyle style)
        {
            ApplyStyleAndIntensity(style, intensityPreset);
        }

        public void ApplyIntensityPreset(VisualPulseIntensityPreset preset)
        {
            ApplyStyleAndIntensity(visualStyle, preset);
        }

        public void ApplyStyleAndIntensity(VisualPulseStyle style, VisualPulseIntensityPreset preset)
        {
            visualStyle = style;
            intensityPreset = preset;

            float baseRestBlur;
            float basePeakBlur;
            float baseRestDark;
            float basePeakDark;
            float baseRestDesat;
            float basePeakDesat;

            switch (style)
            {
                case VisualPulseStyle.FocusBlur_A:
                    baseRestBlur = 0.06f;
                    basePeakBlur = 0.94f;
                    baseRestDark = 0.00f;
                    basePeakDark = 0.055f;
                    baseRestDesat = 0.00f;
                    basePeakDesat = 0.00f;
                    outerRadius = 1.15f;
                    break;

                case VisualPulseStyle.OcularPressure_B:
                    baseRestBlur = 0.05f;
                    basePeakBlur = 0.80f;
                    baseRestDark = 0.03f;
                    basePeakDark = 0.36f;
                    baseRestDesat = 0.02f;
                    basePeakDesat = 0.32f;
                    outerRadius = 1.18f;
                    break;

                case VisualPulseStyle.Hybrid_AB:
                default:
                    baseRestBlur = 0.06f;
                    basePeakBlur = 0.90f;
                    baseRestDark = 0.02f;
                    basePeakDark = 0.22f;
                    baseRestDesat = 0.01f;
                    basePeakDesat = 0.18f;
                    outerRadius = 1.16f;
                    break;
            }

            float blurMul;
            float darkMul;
            float desatMul;
            switch (preset)
            {
                case VisualPulseIntensityPreset.Subtle:
                    blurMul = 0.72f;
                    blurSpreadScale = 0.80f;
                    darkMul = 0.68f;
                    desatMul = 0.70f;
                    innerRadius = 0.67f;
                    pulseInwardReach = 0.065f;
                    break;

                case VisualPulseIntensityPreset.Pronounced:
                    blurMul = 1.00f;
                    blurSpreadScale = 1.30f;
                    darkMul = 1.28f;
                    desatMul = 1.25f;
                    innerRadius = 0.56f;
                    pulseInwardReach = 0.115f;
                    break;

                case VisualPulseIntensityPreset.Balanced:
                default:
                    blurMul = 1.00f;
                    blurSpreadScale = 1.00f;
                    darkMul = 1.00f;
                    desatMul = 1.00f;
                    innerRadius = 0.62f;
                    pulseInwardReach = 0.090f;
                    break;
            }

            restBlurStrength = Mathf.Clamp(baseRestBlur * blurMul, 0f, 0.35f);
            peakBlurStrength = Mathf.Clamp01(basePeakBlur * blurMul);
            restDarkening = Mathf.Clamp(baseRestDark * darkMul, 0f, 0.20f);
            peakDarkening = Mathf.Clamp(basePeakDark * darkMul, 0f, 0.52f);
            restDesaturation = Mathf.Clamp(baseRestDesat * desatMul, 0f, 0.20f);
            peakDesaturation = Mathf.Clamp(basePeakDesat * desatMul, 0f, 0.48f);

            PushShaderProperties();
        }

        public void SetActive(bool active)
        {
            IsTargetActive = active;
            if (active)
            {
                _isOneShotPreview = false;
                if (!gameObject.activeSelf)
                {
                    gameObject.SetActive(true);
                }
            }
            if (!active && !_isOneShotPreview && CurrentVisibility <= 0.001f && gameObject.activeSelf)
            {
                gameObject.SetActive(false);
            }
            PushShaderProperties();
        }

        public void SetActiveImmediate(bool active)
        {
            if (this == null) return;
            IsTargetActive = active;
            _isOneShotPreview = false;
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
        /// Triggers a single live preview pulse (useful from the Experimenter Console while idle)
        /// that smoothly completes one heartbeat wave and turns the optical pass back off.
        /// </summary>
        public void TriggerPreviewBeat(float bpm)
        {
            LastBeatBpm = Mathf.Clamp(bpm, 35f, 180f);
            _beatElapsed = 0f;
            CurrentVisibility = 1f;
            _isOneShotPreview = !IsTargetActive;

            if (!gameObject.activeSelf)
            {
                gameObject.SetActive(true);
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
            _isOneShotPreview = false;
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
            _beatElapsed += dt;

            if (_isOneShotPreview && !IsTargetActive)
            {
                if (_beatElapsed >= ComputePulseDurationSec(LastBeatBpm))
                {
                    _isOneShotPreview = false;
                }
                else
                {
                    CurrentVisibility = 1f;
                }
            }

            if (!_isOneShotPreview)
            {
                float targetVis = IsTargetActive ? 1f : 0f;
                float fadeDur = IsTargetActive ? Mathf.Max(0.05f, fadeInSec) : Mathf.Max(0.05f, fadeOutSec);
                CurrentVisibility = Mathf.MoveTowards(CurrentVisibility, targetVis, dt / fadeDur);
            }

            CurrentPulseAmount = EvaluateArterialPulseEnvelope(_beatElapsed, LastBeatBpm, out float wave);
            CurrentSystolicWave = wave;

            PushShaderProperties();

            if (!IsTargetActive && !_isOneShotPreview && CurrentVisibility <= 0.001f && gameObject.activeSelf)
            {
                CurrentPulseAmount = 0f;
                CurrentSystolicWave = 0f;
                if (opticalPass != null) opticalPass.enabled = false;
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

        private void EnsureOpticalPassResolved()
        {
            if (this == null) return;
            if (opticalPass == null)
            {
                Camera cam = GetComponentInParent<Camera>();
                if (cam == null) cam = Camera.main;
                if (cam != null)
                {
                    opticalPass = cam.GetComponent<PeripheralHeartbeatOpticalPass>();
                    if (opticalPass == null && (IsTargetActive || CurrentVisibility > 0.001f))
                    {
                        opticalPass = cam.gameObject.AddComponent<PeripheralHeartbeatOpticalPass>();
                    }
                }
            }

            if (opticalPass != null && opticalPass.effectMaterial == null && effectMaterial != null)
            {
                opticalPass.effectMaterial = effectMaterial;
            }
        }

        private void PushShaderProperties()
        {
            if (this == null) return;
            EnsureOpticalPassResolved();
            if (opticalPass == null) return;

            bool vrComp = applyVrLensCompensation && UnityEngine.XR.XRSettings.isDeviceActive;
            float radiusMul = vrComp ? vrRadiusScale : 1f;
            float darkMul = vrComp ? vrDarkeningGain : 1f;
            float desatMul = vrComp ? vrDesaturationGain : 1f;

            opticalPass.ApplyParameters(
                CurrentPulseAmount,
                CurrentSystolicWave,
                CurrentVisibility,
                restBlurStrength,
                peakBlurStrength,
                blurSpreadScale,
                Mathf.Clamp(restDarkening * darkMul, 0f, 0.20f),
                Mathf.Clamp(peakDarkening * darkMul, 0f, 0.60f),
                Mathf.Clamp(restDesaturation * desatMul, 0f, 0.20f),
                Mathf.Clamp(peakDesaturation * desatMul, 0f, 0.60f),
                innerRadius * radiusMul,
                outerRadius * radiusMul,
                pulseInwardReach,
                organicNoiseAmount,
                aspectCompensation);

            opticalPass.enabled = gameObject.activeSelf && CurrentVisibility > 0.001f;
        }
    }
}
