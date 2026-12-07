using UnityEngine;

namespace VRHeartbeatStudy
{
    /// <summary>
    /// Quest 3S Single-Pass Instanced Stereo-compatible post-processing pass attached to Main Camera.
    /// Computes progressive multi-tier peripheral optical blur (1/2, 1/4, 1/8 res) and color-neutral
    /// physiological dimming/desaturation while leaving the central FOV 100% sharp pass-through.
    /// Disabled automatically when visual heartbeat feedback is inactive (0 ms GPU cost).
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(Camera))]
    public class PeripheralHeartbeatOpticalPass : MonoBehaviour
    {
        public Material effectMaterial;

        public bool HasValidMaterial => effectMaterial != null || _runtimeMaterial != null;

        private static readonly int PulseAmountId = Shader.PropertyToID("_PulseAmount");
        private static readonly int SystolicWaveId = Shader.PropertyToID("_SystolicWave");
        private static readonly int VisibilityId = Shader.PropertyToID("_Visibility");
        private static readonly int RestBlurStrengthId = Shader.PropertyToID("_RestBlurStrength");
        private static readonly int PeakBlurStrengthId = Shader.PropertyToID("_PeakBlurStrength");
        private static readonly int BlurSpreadScaleId = Shader.PropertyToID("_BlurSpreadScale");
        private static readonly int RestDarkeningId = Shader.PropertyToID("_RestDarkening");
        private static readonly int PeakDarkeningId = Shader.PropertyToID("_PeakDarkening");
        private static readonly int RestDesaturationId = Shader.PropertyToID("_RestDesaturation");
        private static readonly int PeakDesaturationId = Shader.PropertyToID("_PeakDesaturation");
        private static readonly int InnerRadiusId = Shader.PropertyToID("_InnerRadius");
        private static readonly int OuterRadiusId = Shader.PropertyToID("_OuterRadius");
        private static readonly int PulseInwardReachId = Shader.PropertyToID("_PulseInwardReach");
        private static readonly int OrganicNoiseAmountId = Shader.PropertyToID("_OrganicNoiseAmount");
        private static readonly int AspectCompensationId = Shader.PropertyToID("_AspectCompensation");
        private static readonly int BlurTexNearId = Shader.PropertyToID("_BlurTexNear");
        private static readonly int BlurTexMidId = Shader.PropertyToID("_BlurTexMid");
        private static readonly int BlurTexFarId = Shader.PropertyToID("_BlurTexFar");

        private Material _runtimeMaterial;
        private float _visibilityCached;

        public void ApplyParameters(
            float pulseAmount,
            float systolicWave,
            float visibility,
            float restBlurStrength,
            float peakBlurStrength,
            float blurSpreadScale,
            float restDarkening,
            float peakDarkening,
            float restDesaturation,
            float peakDesaturation,
            float innerRadius,
            float outerRadius,
            float pulseInwardReach,
            float organicNoiseAmount,
            float aspectCompensation)
        {
            _visibilityCached = Mathf.Clamp01(visibility);
            if (!EnsureRuntimeMaterial()) return;

            _runtimeMaterial.SetFloat(PulseAmountId, Mathf.Clamp01(pulseAmount));
            _runtimeMaterial.SetFloat(SystolicWaveId, Mathf.Clamp01(systolicWave));
            _runtimeMaterial.SetFloat(VisibilityId, _visibilityCached);
            _runtimeMaterial.SetFloat(RestBlurStrengthId, Mathf.Clamp(restBlurStrength, 0f, 0.35f));
            _runtimeMaterial.SetFloat(PeakBlurStrengthId, Mathf.Clamp01(peakBlurStrength));
            _runtimeMaterial.SetFloat(BlurSpreadScaleId, Mathf.Clamp(blurSpreadScale, 0.5f, 1.8f));
            _runtimeMaterial.SetFloat(RestDarkeningId, Mathf.Clamp(restDarkening, 0f, 0.20f));
            _runtimeMaterial.SetFloat(PeakDarkeningId, Mathf.Clamp(peakDarkening, 0f, 0.60f));
            _runtimeMaterial.SetFloat(RestDesaturationId, Mathf.Clamp(restDesaturation, 0f, 0.20f));
            _runtimeMaterial.SetFloat(PeakDesaturationId, Mathf.Clamp(peakDesaturation, 0f, 0.60f));
            _runtimeMaterial.SetFloat(InnerRadiusId, Mathf.Clamp(innerRadius, 0.30f, 0.90f));
            _runtimeMaterial.SetFloat(OuterRadiusId, Mathf.Clamp(outerRadius, 0.70f, 1.45f));
            _runtimeMaterial.SetFloat(PulseInwardReachId, Mathf.Clamp(pulseInwardReach, 0f, 0.22f));
            _runtimeMaterial.SetFloat(OrganicNoiseAmountId, Mathf.Clamp(organicNoiseAmount, 0f, 0.35f));
            _runtimeMaterial.SetFloat(AspectCompensationId, Mathf.Clamp(aspectCompensation, 0.6f, 1.2f));
        }

        private bool EnsureRuntimeMaterial()
        {
            if (_runtimeMaterial != null) return true;

            if (effectMaterial != null && effectMaterial.shader != null && effectMaterial.shader.isSupported)
            {
                _runtimeMaterial = new Material(effectMaterial)
                {
                    hideFlags = HideFlags.DontSave
                };
                return true;
            }

            Shader shader = Shader.Find("Custom/VRStudy/PeripheralHeartbeatVignette");
            if (shader != null && shader.isSupported)
            {
                _runtimeMaterial = new Material(shader)
                {
                    hideFlags = HideFlags.DontSave
                };
                return true;
            }

            return false;
        }

        private void OnRenderImage(RenderTexture src, RenderTexture dest)
        {
            if (src == null) return;

            if (Camera.current != null && Camera.current.cameraType != CameraType.Game)
            {
                Graphics.Blit(src, dest);
                return;
            }

            if (_visibilityCached <= 0.001f || !EnsureRuntimeMaterial())
            {
                Graphics.Blit(src, dest);
                return;
            }

            RenderTexture rtHalf = null;
            RenderTexture rtQuarter = null;
            RenderTexture rtQuarterTmp = null;
            RenderTexture rtEighth = null;

            try
            {
                // Clone src descriptor so XR Single-Pass Instanced Texture2DArray & vrUsage stay intact.
                RenderTextureDescriptor descHalf = src.descriptor;
                descHalf.depthBufferBits = 0;
                descHalf.msaaSamples = 1;
                descHalf.useMipMap = false;
                descHalf.autoGenerateMips = false;
                descHalf.width = Mathf.Max(64, src.width / 2);
                descHalf.height = Mathf.Max(64, src.height / 2);

                RenderTextureDescriptor descQuarter = descHalf;
                descQuarter.width = Mathf.Max(32, src.width / 4);
                descQuarter.height = Mathf.Max(32, src.height / 4);

                RenderTextureDescriptor descEighth = descHalf;
                descEighth.width = Mathf.Max(16, src.width / 8);
                descEighth.height = Mathf.Max(16, src.height / 8);

                rtHalf = RenderTexture.GetTemporary(descHalf);
                rtQuarter = RenderTexture.GetTemporary(descQuarter);
                rtQuarterTmp = RenderTexture.GetTemporary(descQuarter);
                rtEighth = RenderTexture.GetTemporary(descEighth);

                ConfigureBlurRt(rtHalf);
                ConfigureBlurRt(rtQuarter);
                ConfigureBlurRt(rtQuarterTmp);
                ConfigureBlurRt(rtEighth);

                Graphics.Blit(src, rtHalf, _runtimeMaterial, 0);
                Graphics.Blit(rtHalf, rtQuarter, _runtimeMaterial, 1);
                Graphics.Blit(rtQuarter, rtQuarterTmp, _runtimeMaterial, 2);
                Graphics.Blit(rtQuarterTmp, rtEighth, _runtimeMaterial, 3);

                _runtimeMaterial.SetTexture(BlurTexNearId, rtHalf);
                _runtimeMaterial.SetTexture(BlurTexMidId, rtQuarterTmp);
                _runtimeMaterial.SetTexture(BlurTexFarId, rtEighth);

                Graphics.Blit(src, dest, _runtimeMaterial, 4);
            }
            finally
            {
                if (rtHalf != null) RenderTexture.ReleaseTemporary(rtHalf);
                if (rtQuarter != null) RenderTexture.ReleaseTemporary(rtQuarter);
                if (rtQuarterTmp != null) RenderTexture.ReleaseTemporary(rtQuarterTmp);
                if (rtEighth != null) RenderTexture.ReleaseTemporary(rtEighth);
            }
        }

        private static void ConfigureBlurRt(RenderTexture rt)
        {
            if (rt == null) return;
            rt.filterMode = FilterMode.Bilinear;
            rt.wrapMode = TextureWrapMode.Clamp;
        }

        private void OnDestroy()
        {
            if (_runtimeMaterial != null)
            {
                if (Application.isPlaying)
                    Destroy(_runtimeMaterial);
                else
                    DestroyImmediate(_runtimeMaterial);
                _runtimeMaterial = null;
            }
        }
    }
}
