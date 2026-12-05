using UnityEngine;

namespace VRHeartbeatStudy
{
    /// <summary>
    /// Full Biofeedback Testbench HUD for Unity 6.3 LTS:
    /// - 3D Visual Heartbeat Pulse Sphere
    /// - Procedural "Lub-Dub" Audio Synthesizer
    /// - Live 130 Hz ECG Oscilloscope Waveform Graph (uV)
    /// - Time-aligned Artificial Feedback ECG graph (synthetic PQRST at each emitted beat) + lag readout
    /// - Live HRV Metrics (RMSSD, SDNN, pNN50) & Battery Level
    /// - Interactive Factor A & Factor B Controls
    /// </summary>
    [RequireComponent(typeof(PolarUDPReceiver))]
    [RequireComponent(typeof(AudioSource))]
    public class HeartRateDebugUI : MonoBehaviour
    {
        [Header("Modality Toggles (Factor A Preview)")]
        public bool enableVisualPulse = true;
        public bool enableAudioPulse = true;

        [Header("Visual Pulse Target")]
        [Tooltip("Assign any 3D object to pulse on each heartbeat. Auto-finds 'PolarH10_PulseSphere' if empty.")]
        public Transform pulseTarget;

        [Tooltip("Scale multiplier on heartbeat trigger")]
        public float pulseScaleMultiplier = 1.40f;

        [Tooltip("How fast the object returns to its base scale")]
        public float pulseDecaySpeed = 7.5f;

        private PolarUDPReceiver _receiver;
        private AudioSource _audioSource;
        private AudioClip _lubDubClip;
        private Vector3 _baseScale = Vector3.one;
        private float _currentPulse = 0f;
        private Renderer _targetRenderer;
        private readonly Color _baseColor = new Color(0.85f, 0.12f, 0.18f);
        private readonly Color _pulseColor = new Color(1.0f, 0.35f, 0.40f);

        // Live ECG Oscilloscope Textures (time-aligned: real ECG vs. artificial feedback ECG)
        private Texture2D _ecgTexture;
        private Texture2D _feedbackTexture;
        private Color32[] _ecgClearPixels;
        private Color32[] _ecgPixels;
        private Color32[] _feedbackPixels;
        private const int EcgTexWidth = 420;
        private const int EcgTexHeight = 90;

        [Header("ECG Comparison Graph")]
        [Tooltip("Visible time window of both graphs (seconds)")]
        [Range(1.5f, 4f)]
        public float graphWindowSec = 3.0f;

        [Tooltip("Display delay so the burst-wise BLE ECG stream (73 samples ≈ 560 ms per frame) scrolls smoothly")]
        [Range(0f, 1.2f)]
        public float graphDisplayDelaySec = 0.65f;

        private readonly float[] _histUv = new float[PolarUDPReceiver.EcgHistorySize];
        private readonly double[] _histTime = new double[PolarUDPReceiver.EcgHistorySize];
        private readonly double[] _beatTimes = new double[PolarUDPReceiver.BeatHistorySize];
        private readonly double[] _rPeakTimes = new double[32];
        private int _rPeakCount;
        private float _meanLagMs = float.NaN;
        private float _lastLagMs = float.NaN;
        private int _lagSampleCount;

        private static readonly Color32 RealEcgColor = new Color32(0, 230, 118, 255);
        private static readonly Color32 FeedbackColor = new Color32(255, 171, 64, 255);
        private static readonly Color32 BeatMarkerColor = new Color32(255, 214, 0, 170);
        private static readonly Color32 RPeakMarkerColor = new Color32(255, 82, 82, 200);
        private static readonly Color32 InactiveColor = new Color32(120, 144, 156, 255);

        private void Awake()
        {
            _receiver = GetComponent<PolarUDPReceiver>();
            _audioSource = GetComponent<AudioSource>();
            _audioSource.playOnAwake = false;
            _audioSource.spatialBlend = 0f;
            _lubDubClip = CreateProceduralLubDubClip();

            InitEcgTexture();

            if (pulseTarget == null)
            {
                GameObject existing = GameObject.Find("PolarH10_PulseSphere");
                if (existing != null)
                {
                    pulseTarget = existing.transform;
                }
                else
                {
                    GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    sphere.name = "PolarH10_PulseSphere";
                    sphere.transform.position = new Vector3(0.45f, 1.15f, 0.5f);
                    pulseTarget = sphere.transform;
                }
            }

            _baseScale = pulseTarget.localScale;
            _targetRenderer = pulseTarget.GetComponent<Renderer>();
            if (_targetRenderer != null)
            {
                _targetRenderer.material.color = _baseColor;
            }
        }

        private void InitEcgTexture()
        {
            _ecgTexture = CreateGraphTexture();
            _feedbackTexture = CreateGraphTexture();
            _ecgClearPixels = new Color32[EcgTexWidth * EcgTexHeight];
            _ecgPixels = new Color32[_ecgClearPixels.Length];
            _feedbackPixels = new Color32[_ecgClearPixels.Length];
            Color32 bg = new Color32(14, 20, 28, 255);
            Color32 grid = new Color32(28, 42, 56, 255);

            for (int y = 0; y < EcgTexHeight; y++)
            {
                for (int x = 0; x < EcgTexWidth; x++)
                {
                    bool isGrid = (x % 35 == 0) || (y % 18 == 0);
                    _ecgClearPixels[y * EcgTexWidth + x] = isGrid ? grid : bg;
                }
            }
            _ecgTexture.SetPixels32(_ecgClearPixels);
            _ecgTexture.Apply();
            _feedbackTexture.SetPixels32(_ecgClearPixels);
            _feedbackTexture.Apply();
        }

        private static Texture2D CreateGraphTexture()
        {
            return new Texture2D(EcgTexWidth, EcgTexHeight, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
        }

        private float _ecgDisplayMin = -650f;
        private float _ecgDisplayMax = 650f;

        private int UvToY(float uv, float minUv, float maxUv)
        {
            float normalized = Mathf.InverseLerp(minUv, maxUv, uv);
            return Mathf.Clamp(Mathf.RoundToInt(normalized * (EcgTexHeight - 10)) + 5, 1, EcgTexHeight - 2);
        }

        /// <summary>
        /// Synthetic PQRST template (uV) centered on the R-wave at dt = 0 s.
        /// Used to render the artificial feedback beats as an ECG-like trace.
        /// </summary>
        private static float SyntheticEcgTemplate(float dt)
        {
            if (dt < -0.3f || dt > 0.5f) return 0f;
            float p = 120f * Mathf.Exp(-((dt + 0.16f) * (dt + 0.16f)) / (2f * 0.020f * 0.020f));
            float q = -180f * Mathf.Exp(-((dt + 0.025f) * (dt + 0.025f)) / (2f * 0.008f * 0.008f));
            float r = 1450f * Mathf.Exp(-(dt * dt) / (2f * 0.010f * 0.010f));
            float s = -320f * Mathf.Exp(-((dt - 0.03f) * (dt - 0.03f)) / (2f * 0.009f * 0.009f));
            float t = 260f * Mathf.Exp(-((dt - 0.25f) * (dt - 0.25f)) / (2f * 0.040f * 0.040f));
            return p + q + r + s + t;
        }

        private static void DrawSegment(Color32[] px, int x0, int y0, int x1, int y1, Color32 c)
        {
            if (x1 < x0) { (x0, x1) = (x1, x0); (y0, y1) = (y1, y0); }
            int span = Mathf.Max(1, x1 - x0);
            int prevY = y0;
            for (int x = x0; x <= x1; x++)
            {
                if (x < 0 || x >= EcgTexWidth) { prevY = Mathf.RoundToInt(Mathf.Lerp(y0, y1, (float)(x - x0) / span)); continue; }
                int y = Mathf.RoundToInt(Mathf.Lerp(y0, y1, (float)(x - x0) / span));
                int yMin = Mathf.Min(prevY, y), yMax = Mathf.Max(prevY, y);
                for (int py = yMin; py <= yMax; py++)
                {
                    px[py * EcgTexWidth + x] = c;
                    if (py + 1 < EcgTexHeight) px[(py + 1) * EcgTexWidth + x] = c;
                }
                prevY = y;
            }
        }

        private static void DrawMarker(Color32[] px, int x, Color32 c, bool dashed)
        {
            if (x < 0 || x >= EcgTexWidth) return;
            for (int y = 0; y < EcgTexHeight; y++)
            {
                if (dashed && (y / 4) % 2 == 1) continue;
                px[y * EcgTexWidth + x] = c;
            }
        }

        /// <summary>
        /// Fallback polarity-invariant QRS detection on the timestamped Unity-side ECG history.
        /// </summary>
        private void DetectRPeaks(int n)
        {
            _rPeakCount = 0;
            if (n < 5) return;
            float maxAbsUv = 0f;
            for (int i = 0; i < n; i++) maxAbsUv = Mathf.Max(maxAbsUv, Mathf.Abs(_histUv[i]));
            float threshold = Mathf.Max(150f, maxAbsUv * 0.55f);
            double lastPeak = -100.0;
            for (int i = 1; i < n - 1 && _rPeakCount < _rPeakTimes.Length; i++)
            {
                float v = Mathf.Abs(_histUv[i]);
                if (v > threshold && v >= Mathf.Abs(_histUv[i - 1]) && v > Mathf.Abs(_histUv[i + 1]) && _histTime[i] - lastPeak > 0.30)
                {
                    _rPeakTimes[_rPeakCount++] = _histTime[i];
                    lastPeak = _histTime[i];
                }
            }
        }

        private void UpdateEcgGraphTexture()
        {
            if (_ecgTexture == null || _receiver == null) return;

            double windowEnd = Time.unscaledTimeAsDouble - graphDisplayDelaySec;
            double windowStart = windowEnd - graphWindowSec;
            float pxPerSec = EcgTexWidth / graphWindowSec;

            int n = _receiver.CopyTimedEcgHistory(_histUv, _histTime);
            int beatCount = _receiver.CopyBeatHistory(_beatTimes);
            _rPeakCount = _receiver.CopyDetectedPeaks(_rPeakTimes);
            if (_rPeakCount == 0) DetectRPeaks(n);

            System.Array.Copy(_ecgClearPixels, _ecgPixels, _ecgPixels.Length);
            System.Array.Copy(_ecgClearPixels, _feedbackPixels, _feedbackPixels.Length);

            // --- Markers: detected real R-peaks (red, dashed) & emitted feedback beats (yellow) on BOTH graphs
            for (int i = 0; i < _rPeakCount; i++)
            {
                int x = Mathf.RoundToInt((float)(_rPeakTimes[i] - windowStart) * pxPerSec);
                DrawMarker(_ecgPixels, x, RPeakMarkerColor, true);
                DrawMarker(_feedbackPixels, x, RPeakMarkerColor, true);
            }
            for (int i = 0; i < beatCount; i++)
            {
                int x = Mathf.RoundToInt((float)(_beatTimes[i] - windowStart) * pxPerSec);
                DrawMarker(_ecgPixels, x, BeatMarkerColor, false);
                DrawMarker(_feedbackPixels, x, BeatMarkerColor, false);
            }

            // --- Graph 1: real Polar H10 ECG (timestamped samples, auto-scaled to actual signal range)
            float winMin = 99999f, winMax = -99999f;
            for (int i = 0; i < n; i++)
            {
                if (_histTime[i] >= windowStart && _histTime[i] <= windowEnd)
                {
                    if (_histUv[i] < winMin) winMin = _histUv[i];
                    if (_histUv[i] > winMax) winMax = _histUv[i];
                }
            }
            if (winMax > winMin + 80f)
            {
                float pad = (winMax - winMin) * 0.18f;
                _ecgDisplayMin = Mathf.Lerp(_ecgDisplayMin, winMin - pad, 0.2f);
                _ecgDisplayMax = Mathf.Lerp(_ecgDisplayMax, winMax + pad, 0.2f);
            }

            Color32 realColor = _receiver.EcgActive ? RealEcgColor : InactiveColor;
            bool hasPrev = false;
            int prevX = 0, prevY = 0;
            for (int i = 0; i < n; i++)
            {
                double t = _histTime[i];
                if (t < windowStart - 0.05 || t > windowEnd + 0.05) { hasPrev = false; continue; }
                int x = Mathf.RoundToInt((float)(t - windowStart) * pxPerSec);
                int y = UvToY(_histUv[i], _ecgDisplayMin, _ecgDisplayMax);
                // Break the line at stream gaps (> 100 ms)
                if (hasPrev && i > 0 && t - _histTime[i - 1] < 0.1)
                    DrawSegment(_ecgPixels, prevX, prevY, x, y, realColor);
                prevX = x; prevY = y; hasPrev = true;
            }

            // --- Graph 2: artificial feedback ECG (synthetic PQRST at each emitted beat)
            int fPrevY = UvToY(0f, -800f, 1600f);
            for (int x = 0; x < EcgTexWidth; x++)
            {
                double t = windowStart + x / (double)pxPerSec;
                float uv = 0f;
                for (int b = 0; b < beatCount; b++)
                    uv += SyntheticEcgTemplate((float)(t - _beatTimes[b]));
                int y = UvToY(uv, -800f, 1600f);
                DrawSegment(_feedbackPixels, Mathf.Max(0, x - 1), fPrevY, x, y, FeedbackColor);
                fPrevY = y;
            }

            // --- Lag readout: emitted beat vs. preceding real R-peak (meaningful in Real mode)
            UpdateLagStats(beatCount);

            _ecgTexture.SetPixels32(_ecgPixels);
            _ecgTexture.Apply();
            _feedbackTexture.SetPixels32(_feedbackPixels);
            _feedbackTexture.Apply();
        }

        private void UpdateLagStats(int beatCount)
        {
            float sum = 0f;
            int count = 0;
            float last = float.NaN;
            for (int b = 0; b < beatCount; b++)
            {
                double beat = _beatTimes[b];
                double best = double.MaxValue;
                for (int p = 0; p < _rPeakCount; p++)
                {
                    double lag = beat - _rPeakTimes[p];
                    if (lag >= -0.25 && lag <= 0.35 && Mathf.Abs((float)lag) < Mathf.Abs((float)best)) best = lag;
                }
                if (best != double.MaxValue)
                {
                    float ms = (float)(best * 1000.0);
                    sum += ms; count++; last = ms;
                }
            }
            _lagSampleCount = count;
            _meanLagMs = count > 0 ? sum / count : float.NaN;
            _lastLagMs = last;
        }

        private void OnEnable()
        {
            if (_receiver != null)
            {
                _receiver.OnHeartbeatTriggered.AddListener(OnHeartbeat);
            }
        }

        private void OnDisable()
        {
            if (_receiver != null)
            {
                _receiver.OnHeartbeatTriggered.RemoveListener(OnHeartbeat);
            }
        }

        public void OnHeartbeat(float currentManipulatedBpm)
        {
            if (enableVisualPulse)
            {
                _currentPulse = 1.0f;
            }

            if (enableAudioPulse && _audioSource != null && _lubDubClip != null)
            {
                _audioSource.PlayOneShot(_lubDubClip, 0.85f);
            }
        }

        private void Update()
        {
            if (pulseTarget != null)
            {
                _currentPulse = Mathf.MoveTowards(_currentPulse, 0f, Time.deltaTime * pulseDecaySpeed);
                float scaleFactor = enableVisualPulse ? Mathf.Lerp(1.0f, pulseScaleMultiplier, _currentPulse) : 1.0f;
                pulseTarget.localScale = _baseScale * scaleFactor;

                if (_targetRenderer != null)
                {
                    _targetRenderer.material.color = Color.Lerp(_baseColor, _pulseColor, _currentPulse);
                }
            }

            if (Time.frameCount % 2 == 0)
            {
                UpdateEcgGraphTexture();
            }
        }

        private AudioClip CreateProceduralLubDubClip()
        {
            int sampleRate = 44100;
            float duration = 0.38f;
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

                samples[i] = Mathf.Clamp(sample * 1.4f, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("Procedural_LubDub", totalSamples, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private void OnGUI()
        {
            GUIStyle labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                richText = true
            };

            GUILayout.BeginArea(new Rect(16, 16, 470, 740), GUI.skin.box);
            GUILayout.Label("<b><size=16>Polar H10 <-> Unity 6.3 Biofeedback Telemetry</size></b>", labelStyle);
            GUILayout.Space(4);

            string statusColor = _receiver.IsReceivingData ? "#4CAF50" : "#FF5252";
            string statusText = _receiver.IsReceivingData
                ? (_receiver.IsSimulated ? "CONNECTED (PYTHON SIMULATION)" : "CONNECTED (POLAR H10 BLE)")
                : $"WAITING FOR UDP (Port {_receiver.listenPort})...";

            string battText = _receiver.BatteryPct >= 0 ? $"{_receiver.BatteryPct}%" : "N/A";
            GUILayout.Label($"Status: <color={statusColor}><b>{statusText}</b></color>", labelStyle);
            GUILayout.Label($"Packets: <b>{_receiver.TotalPacketsReceived}</b>  |  Contact: <b>{(_receiver.SensorContact ? "<color=#4CAF50>OK</color>" : "<color=#FFC107>NO</color>")}</b>  |  Battery: <b>{battText}</b>", labelStyle);
            GUILayout.Space(4);

            // Cardiac & HRV Section
            GUILayout.Label($"True Heart Rate: <b><size=19>{_receiver.TrueBpm} BPM</size></b>   |   Latest RR: <b>{_receiver.LatestRrMs:F1} ms</b>", labelStyle);
            GUILayout.Label($"<b>Live HRV (Time-Domain):</b>  RMSSD: <b><color=#80D8FF>{_receiver.RmssdMs:F1} ms</color></b>  |  SDNN: <b>{_receiver.SdnnMs:F1} ms</b>  |  pNN50: <b>{_receiver.Pnn50Pct:F0}%</b>", labelStyle);
            GUILayout.Space(6);

            // ECG comparison: real Polar H10 ECG vs. artificial feedback ECG (shared time axis)
            string ecgStatus = _receiver.EcgActive ? "<color=#00E676>ACTIVE (130 Hz uV)</color>" : "<color=#FFB74D>WAITING FOR PMD STREAM...</color>";
            GUILayout.Label($"<b>Real ECG (Polar H10):</b> {ecgStatus}", labelStyle);
            if (_ecgTexture != null)
            {
                GUILayout.Label(_ecgTexture, GUILayout.Width(EcgTexWidth), GUILayout.Height(EcgTexHeight));
            }
            GUILayout.Label($"<b>Artificial Feedback ECG</b> <color=#FFAB40>({_receiver.manipulationMode}, {_receiver.ManipulatedBpm:F1} BPM)</color>", labelStyle);
            if (_feedbackTexture != null)
            {
                GUILayout.Label(_feedbackTexture, GUILayout.Width(EcgTexWidth), GUILayout.Height(EcgTexHeight));
            }
            string lagText = float.IsNaN(_meanLagMs)
                ? "n/a"
                : $"Ø {_meanLagMs:+0;-0;0} ms  (last {_lastLagMs:+0;-0;0} ms, n={_lagSampleCount})";
            string predErr = float.IsNaN(_receiver.LastPredictionErrorMs)
                ? "n/a"
                : $"{_receiver.LastPredictionErrorMs:+0;-0;0} ms";
            GUILayout.Label($"<size=12><color=#FF5252>┆ real R-peak</color>   <color=#FFD600>│ feedback beat</color>   Lag beat−R: <b>{lagText}</b></size>", labelStyle);
            GUILayout.Label($"<size=12>Pred err: <b>{predErr}</b>  |  Peak RR: <b>{_receiver.PeakRrMs:F0} ms</b>  |  Beats (pred/late/coast): <b>{_receiver.PredictedBeatCount}/{_receiver.LateBeatCount}/{_receiver.CoastedBeatCount}</b></size>", labelStyle);
            GUILayout.Space(4);

            // Factor B Controls
            GUILayout.Label($"<b>Factor B – Frequency Manipulation ({_receiver.manipulationMode}):</b>  Target: <b><size=16>{_receiver.ManipulatedBpm:F1} BPM</size></b>", labelStyle);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button($"Slower (-{_receiver.manipulationPercentage * 100:F0}%)", GUILayout.Height(28)))
            {
                _receiver.manipulationMode = HeartRateManipulationMode.Slower;
            }
            if (GUILayout.Button("Real (R-Peak Sync)", GUILayout.Height(28)))
            {
                _receiver.manipulationMode = HeartRateManipulationMode.Real;
            }
            if (GUILayout.Button($"Faster (+{_receiver.manipulationPercentage * 100:F0}%)", GUILayout.Height(28)))
            {
                _receiver.manipulationMode = HeartRateManipulationMode.Faster;
            }
            GUILayout.EndHorizontal();

            _receiver.beatLockedInRealMode = GUILayout.Toggle(
                _receiver.beatLockedInRealMode,
                " R-Peak Phase-Lock in 'Real' Mode (Zero Drift)"
            );
            _receiver.predictiveRealMode = GUILayout.Toggle(
                _receiver.predictiveRealMode,
                " Predictive Sample-Accurate Phase-Lock (removes 560 ms BLE packet jitter)"
            );

            GUILayout.Space(4);
            GUILayout.Label("<b>Factor A – Active Feedback Modalities:</b>", labelStyle);
            GUILayout.BeginHorizontal();
            enableVisualPulse = GUILayout.Toggle(enableVisualPulse, " Visual Pulse (3D Sphere)", GUILayout.Height(22));
            enableAudioPulse = GUILayout.Toggle(enableAudioPulse, " Audio (Lub-Dub)", GUILayout.Height(22));
            GUILayout.EndHorizontal();

            GUILayout.Space(4);
            if (GUILayout.Button("Trigger Manual Test Heartbeat", GUILayout.Height(26)))
            {
                OnHeartbeat(_receiver.ManipulatedBpm > 0 ? _receiver.ManipulatedBpm : 72f);
            }

            GUILayout.EndArea();
        }
    }
}
