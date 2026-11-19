using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.Events;

namespace VRHeartbeatStudy
{
    /// <summary>
    /// Full JSON payload structure sent by polar_udp_bridge.py
    /// Includes BPM, RR-intervals (ms), HRV metrics (RMSSD, SDNN, pNN50),
    /// Battery %, 130 Hz Raw ECG samples (uV), and instant R-peak trigger flag.
    /// </summary>
    [Serializable]
    public class PolarHeartRatePacket
    {
        public int seq;
        public string packet_type;
        public double timestamp;
        public int bpm;
        public float[] rr_ms;
        public float latest_rr_ms;
        public float rmssd_ms;
        public float sdnn_ms;
        public float pnn50_pct;
        public int battery_pct;
        public bool contact;
        public bool ecg_active;
        public bool r_peak;
        public int[] ecg_uv;
        public bool simulated;
    }

    /// <summary>
    /// Factor B of the Experimental Design: Heart Rate Frequency Manipulation
    /// </summary>
    public enum HeartRateManipulationMode
    {
        Real = 0,   // 100% of true HR (R-peak / beat-locked in real time)
        Slower = 1, // e.g., -20% frequency (stretched RR-interval)
        Faster = 2  // e.g., +20% frequency (compressed RR-interval)
    }

    /// <summary>
    /// Low-latency, thread-safe UDP receiver for Polar H10 data in Unity 6.3 LTS.
    /// Supports R-Peak Phase-Synchronized triggering in Real mode, HRV-preserving
    /// frequency manipulation in Slower/Faster modes, and a 130 Hz ECG ring buffer.
    /// </summary>
    public class PolarUDPReceiver : MonoBehaviour
    {
        [Header("UDP Network Settings")]
        [Tooltip("Must match the --port argument of polar_udp_bridge.py")]
        public int listenPort = 5005;

        [Header("Factor B: Frequency Manipulation & Phase Lock")]
        public HeartRateManipulationMode manipulationMode = HeartRateManipulationMode.Real;

        [Tooltip("Percentage offset for Slower/Faster conditions (e.g. 0.20 = +/- 20%)")]
        [Range(0.05f, 0.50f)]
        public float manipulationPercentage = 0.20f;

        [Tooltip("If true, Real mode triggers immediately on incoming Polar H10 R-peaks for minimal latency")]
        public bool beatLockedInRealMode = true;

        [Tooltip("Real mode: detect R-peaks sample-accurately in Unity and PREDICT the next beat (lastPeak + RR), " +
                 "re-anchored on every detected peak. Removes the ~560 ms BLE ECG-frame quantization jitter.")]
        public bool predictiveRealMode = true;

        [Tooltip("Emit predicted beats this much earlier to compensate BLE transport + audio/haptic output latency (ms)")]
        [Range(0f, 200f)]
        public float predictionLeadMs = 0f;

        [Header("Live Telemetry (Read-Only in Inspector)")]
        [SerializeField] private bool isReceivingData;
        [SerializeField] private int trueBpm;
        [SerializeField] private float manipulatedBpm;
        [SerializeField] private float latestRrMs;
        [SerializeField] private float rmssdMs;
        [SerializeField] private float sdnnMs;
        [SerializeField] private float pnn50Pct;
        [SerializeField] private int batteryPct = -1;
        [SerializeField] private bool sensorContact;
        [SerializeField] private bool ecgActive;
        [SerializeField] private bool isSimulated;
        [SerializeField] private int totalPacketsReceived;

        [Header("Events for Biofeedback Modalities (Visual / Audio / Haptic)")]
        [Tooltip("Fired every time a new UDP packet arrives from Polar H10")]
        public UnityEvent<PolarHeartRatePacket> OnPacketReceived = new UnityEvent<PolarHeartRatePacket>();

        [Tooltip("Fired on each heartbeat according to the active Manipulation Mode (Real/Slower/Faster)")]
        public UnityEvent<float> OnHeartbeatTriggered = new UnityEvent<float>();

        // Public properties
        public bool IsReceivingData => isReceivingData;
        public int TrueBpm => trueBpm;
        public float ManipulatedBpm => manipulatedBpm;
        public float LatestRrMs => latestRrMs;
        public float RmssdMs => rmssdMs;
        public float SdnnMs => sdnnMs;
        public float Pnn50Pct => pnn50Pct;
        public int BatteryPct => batteryPct;
        public bool SensorContact => sensorContact;
        public bool EcgActive => ecgActive;
        public bool IsSimulated => isSimulated;
        public int TotalPacketsReceived => totalPacketsReceived;

        // Ring buffer for 2 seconds of 130 Hz Raw ECG (260 samples in microvolts)
        public const int EcgBufferSize = 260;
        private readonly float[] _ecgRingBufferUv = new float[EcgBufferSize];
        private int _ecgWriteIndex = 0;

        // Timestamped ECG history (4 s) for time-aligned comparison graphs (real ECG vs. feedback beats)
        public const float EcgSampleRate = 130f;
        public const int EcgHistorySize = 520;
        private readonly float[] _ecgHistUv = new float[EcgHistorySize];
        private readonly double[] _ecgHistTime = new double[EcgHistorySize];
        private int _ecgHistWrite = 0;
        private int _ecgHistCount = 0;
        private double _ecgSampleClock = -1.0; // estimated Unity time of the newest ECG sample

        // History of emitted (artificial) feedback beats in Unity unscaled time
        public const int BeatHistorySize = 32;
        private readonly double[] _beatHistTime = new double[BeatHistorySize];
        private int _beatHistWrite = 0;
        private int _beatHistCount = 0;

        // Arrival timestamps are taken on the receive thread (Stopwatch) and mapped to Unity time
        private readonly System.Diagnostics.Stopwatch _arrivalClock = System.Diagnostics.Stopwatch.StartNew();
        private double _stopwatchToUnityOffset;

        private struct ReceivedPacket
        {
            public PolarHeartRatePacket packet;
            public double arrivalStopwatchSec;
        }

        private UdpClient _udpClient;
        private Thread _receiveThread;
        private volatile bool _isRunning;
        private readonly ConcurrentQueue<ReceivedPacket> _packetQueue = new ConcurrentQueue<ReceivedPacket>();

        private float _lastPacketTime;
        private float _beatTimer;
        private float _lastBeatTriggerTime = -10f;
        private float _lastRPeakTime = -100f;

        // Real-mode beat-lock tuning
        private const float RealModeRefractoryFraction = 0.6f; // min spacing between beats = 60% of RR
        private const float RealModeFallbackFactor = 1.5f;     // fallback beat after 1.5x RR without R-peak

        /// <summary>
        /// Copies the chronological 130 Hz ECG waveform (in microvolts) into targetArray.
        /// </summary>
        public void GetChronologicalEcgSamples(float[] targetArray)
        {
            if (targetArray == null || targetArray.Length < EcgBufferSize) return;
            for (int i = 0; i < EcgBufferSize; i++)
            {
                int idx = (_ecgWriteIndex + i) % EcgBufferSize;
                targetArray[i] = _ecgRingBufferUv[idx];
            }
        }

        /// <summary>
        /// Copies the timestamped ECG history (chronological, Unity unscaled time in seconds).
        /// Returns the number of valid samples written.
        /// </summary>
        public int CopyTimedEcgHistory(float[] uvTarget, double[] timeTarget)
        {
            if (uvTarget == null || timeTarget == null) return 0;
            int n = Mathf.Min(_ecgHistCount, Mathf.Min(uvTarget.Length, timeTarget.Length));
            int start = (_ecgHistWrite - n + EcgHistorySize) % EcgHistorySize;
            for (int i = 0; i < n; i++)
            {
                int idx = (start + i) % EcgHistorySize;
                uvTarget[i] = _ecgHistUv[idx];
                timeTarget[i] = _ecgHistTime[idx];
            }
            return n;
        }

        /// <summary>
        /// Copies the timestamps (Unity unscaled time) of recently emitted feedback beats, chronological.
        /// </summary>
        public int CopyBeatHistory(double[] timeTarget)
        {
            if (timeTarget == null) return 0;
            int n = Mathf.Min(_beatHistCount, timeTarget.Length);
            int start = (_beatHistWrite - n + BeatHistorySize) % BeatHistorySize;
            for (int i = 0; i < n; i++)
            {
                timeTarget[i] = _beatHistTime[(start + i) % BeatHistorySize];
            }
            return n;
        }

        private void AppendTimedEcg(int[] samples, double arrivalUnityTime)
        {
            int n = samples.Length;
            double predicted = _ecgSampleClock + n / EcgSampleRate;

            // Smoothed sample clock: follow the nominal 130 Hz rate, slowly pulled toward the
            // BLE arrival time; hard resync after gaps / large jitter.
            if (_ecgSampleClock < 0.0 || Math.Abs(predicted - arrivalUnityTime) > 0.35)
                _ecgSampleClock = arrivalUnityTime;
            else
                _ecgSampleClock = predicted + (arrivalUnityTime - predicted) * 0.05;

            for (int i = 0; i < n; i++)
            {
                _ecgHistUv[_ecgHistWrite] = samples[i];
                double sampleTime = _ecgSampleClock - (n - 1 - i) / EcgSampleRate;
                _ecgHistTime[_ecgHistWrite] = sampleTime;
                _ecgHistWrite = (_ecgHistWrite + 1) % EcgHistorySize;
                if (_ecgHistCount < EcgHistorySize) _ecgHistCount++;
                DetectRPeakSample(samples[i], sampleTime);
            }
        }

        // ---------------------------------------------------------------------------------
        // Unity-side sample-accurate QRS/R-peak detector + predictive phase-locked beat scheduler
        // Polarity-invariant (works even when the Polar H10 strap is worn upside down or has
        // a dominant negative S/QS wave, e.g. -500 uV deflection with only +60 uV R-wave).
        // ---------------------------------------------------------------------------------
        private float _detBaseline;
        private float _detThreshold = 150f;
        private float _detPrev1, _detPrev2;
        private float _detRawPrev1, _detRawPrev2;
        private double _detPrev1Time;
        private int _detPrimed;
        private double _lastDetectedPeakTime = -100.0;
        private float _peakRrSec;                 // last valid peak-to-peak interval (s)
        private double _pendingBeatTarget = -1.0; // estimated true R-peak time of the next beat to emit
        private double _lastEmittedTarget = -100.0;
        private double _lastEmittedTime = -100.0;

        public const int PeakHistorySize = 32;
        private readonly double[] _peakHistTime = new double[PeakHistorySize];
        private int _peakHistWrite, _peakHistCount;

        // Debug counters (shown in debug UI)
        public int PredictedBeatCount { get; private set; }
        public int LateBeatCount { get; private set; }
        public int CoastedBeatCount { get; private set; }
        public float LastPredictionErrorMs { get; private set; } = float.NaN;
        public float PeakRrMs => _peakRrSec * 1000f;

        public int CopyDetectedPeaks(double[] timeTarget)
        {
            if (timeTarget == null) return 0;
            int n = Mathf.Min(_peakHistCount, timeTarget.Length);
            int start = (_peakHistWrite - n + PeakHistorySize) % PeakHistorySize;
            for (int i = 0; i < n; i++) timeTarget[i] = _peakHistTime[(start + i) % PeakHistorySize];
            return n;
        }

        private void DetectRPeakSample(float rawUv, double t)
        {
            // Remove baseline wander (slow EMA), then combine high-passed |amplitude| and |slope|
            // so both positive R-peaks and inverted/negative QRS complexes (-500 uV) are detected cleanly
            // while slow T-waves (~120 uV, low slope) are suppressed.
            _detBaseline += (rawUv - _detBaseline) * 0.025f;
            float hp = rawUv - _detBaseline;
            float slope = Mathf.Abs(rawUv - _detRawPrev1) + Mathf.Abs(_detRawPrev1 - _detRawPrev2);
            float energy = Mathf.Abs(hp) + 0.65f * slope;

            _detThreshold = Mathf.Max(110f, _detThreshold * 0.9990f); // slow decay (~half in 5.3 s)

            // Dynamic refractory period based on true heart rate (min 280 ms, ~52% of current RR)
            float expectedRr = (latestRrMs >= 300f && latestRrMs <= 2000f) ? (latestRrMs / 1000f) : 0.75f;
            double minRefractory = Math.Max(0.28, 0.52 * expectedRr);

            if (_detPrimed >= 2 &&
                _detPrev1 > _detThreshold && _detPrev1 >= _detPrev2 && _detPrev1 > energy &&
                _detPrev1Time - _lastDetectedPeakTime > minRefractory)
            {
                // Adapt threshold toward 55 % of the latest QRS energy peak
                _detThreshold = Mathf.Clamp(0.5f * _detThreshold + 0.5f * (_detPrev1 * 0.55f), 110f, 3000f);
                OnRPeakDetected(_detPrev1Time);
            }

            _detRawPrev2 = _detRawPrev1;
            _detRawPrev1 = rawUv;
            _detPrev2 = _detPrev1;
            _detPrev1 = energy;
            _detPrev1Time = t;
            if (_detPrimed < 2) _detPrimed++;
        }

        private void OnRPeakDetected(double tPeak)
        {
            if (_lastDetectedPeakTime > 0.0)
            {
                double rr = tPeak - _lastDetectedPeakTime;
                if (rr >= 0.30 && rr <= 2.0)
                {
                    float rrf = (float)rr;
                    _peakRrSec = (_peakRrSec > 0f) ? Mathf.Lerp(_peakRrSec, rrf, 0.35f) : rrf;
                }
                else if (rr > 2.0) _peakRrSec = 0f; // stream gap -> need two fresh peaks
            }
            _lastDetectedPeakTime = tPeak;

            _peakHistTime[_peakHistWrite] = tPeak;
            _peakHistWrite = (_peakHistWrite + 1) % PeakHistorySize;
            if (_peakHistCount < PeakHistorySize) _peakHistCount++;

            if (_peakRrSec <= 0f) return;

            if (Math.Abs(_lastEmittedTarget - tPeak) < 0.45 * _peakRrSec)
            {
                // This beat was already emitted predictively -> measure error
                LastPredictionErrorMs = (float)((_lastEmittedTarget - tPeak) * 1000.0);
            }
        }

        /// <summary>Predictive Real-mode scheduler. Returns false if it cannot run (no sample-accurate peaks).</summary>
        private bool UpdatePredictiveRealMode()
        {
            double now = Time.unscaledTimeAsDouble;
            bool peaksAlive = ecgActive && _peakRrSec > 0f && (now - _lastDetectedPeakTime) < Math.Max(2.5, 3.0 * _peakRrSec);
            if (!peaksAlive) return false;

            double rrSec = _peakRrSec;

            // Anchor on the latest detected R-peak and advance by integer multiples of RR until we reach
            // the first beat that hasn't been emitted yet — even if tPeak + 1*RR is already slightly in the
            // past (because the BLE packet arrived after the predicted beat instant).
            double target = _lastDetectedPeakTime + rrSec;
            while (target <= _lastEmittedTarget + 0.55 * rrSec)
            {
                target += rrSec;
            }
            _pendingBeatTarget = target;

            double lead = predictionLeadMs / 1000.0;
            if (now >= _pendingBeatTarget - lead && now - _lastEmittedTime >= 0.55 * rrSec)
            {
                bool isLate = now - _pendingBeatTarget > 0.035;
                bool isCoasting = _pendingBeatTarget - _lastDetectedPeakTime > 1.6 * rrSec;
                if (isCoasting) CoastedBeatCount++;
                else if (isLate) LateBeatCount++;
                else PredictedBeatCount++;

                TriggerHeartbeat();
                _lastEmittedTime = now;
                _lastEmittedTarget = _pendingBeatTarget;
            }
            return true;
        }

        private void OnEnable()
        {
            StartReceiver();
        }

        private void OnDisable()
        {
            StopReceiver();
        }

        private void OnApplicationQuit()
        {
            StopReceiver();
        }

        public void StartReceiver()
        {
            if (_isRunning) return;

            try
            {
                _udpClient = new UdpClient(listenPort);
                _isRunning = true;
                _receiveThread = new Thread(ReceiveLoop)
                {
                    IsBackground = true,
                    Name = "PolarH10_UDP_Thread"
                };
                _receiveThread.Start();
                Debug.Log($"[PolarUDPReceiver] Listening for Polar H10 UDP packets on port {listenPort}...");
            }
            catch (Exception e)
            {
                Debug.LogError($"[PolarUDPReceiver] Failed to start UDP listener on port {listenPort}: {e.Message}");
            }
        }

        public void StopReceiver()
        {
            _isRunning = false;

            if (_udpClient != null)
            {
                try { _udpClient.Close(); } catch { /* ignore */ }
                _udpClient = null;
            }

            if (_receiveThread != null && _receiveThread.IsAlive)
            {
                _receiveThread.Join(200);
                _receiveThread = null;
            }
        }

        private void ReceiveLoop()
        {
            IPEndPoint remoteEndPoint = new IPEndPoint(IPAddress.Any, 0);

            while (_isRunning)
            {
                try
                {
                    byte[] data = _udpClient.Receive(ref remoteEndPoint);
                    string json = Encoding.UTF8.GetString(data);
                    PolarHeartRatePacket packet = JsonUtility.FromJson<PolarHeartRatePacket>(json);
                    if (packet != null)
                    {
                        _packetQueue.Enqueue(new ReceivedPacket
                        {
                            packet = packet,
                            arrivalStopwatchSec = _arrivalClock.Elapsed.TotalSeconds
                        });
                    }
                }
                catch (SocketException)
                {
                    break;
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[PolarUDPReceiver] Packet parse error: {e.Message}");
                }
            }
        }

        private void Update()
        {
            bool instantRPeakReceivedThisFrame = false;

            _stopwatchToUnityOffset = Time.unscaledTimeAsDouble - _arrivalClock.Elapsed.TotalSeconds;

            // 1. Dequeue all packets received on the background thread
            while (_packetQueue.TryDequeue(out ReceivedPacket received))
            {
                PolarHeartRatePacket packet = received.packet;
                double arrivalUnityTime = received.arrivalStopwatchSec + _stopwatchToUnityOffset;

                if (packet.bpm > 0) trueBpm = packet.bpm;
                if (packet.latest_rr_ms > 0f) latestRrMs = packet.latest_rr_ms;
                rmssdMs = packet.rmssd_ms;
                sdnnMs = packet.sdnn_ms;
                pnn50Pct = packet.pnn50_pct;
                if (packet.battery_pct >= 0) batteryPct = packet.battery_pct;
                sensorContact = packet.contact;
                ecgActive = packet.ecg_active;
                isSimulated = packet.simulated;
                totalPacketsReceived = packet.seq;
                _lastPacketTime = Time.unscaledTime;
                isReceivingData = true;

                // Append any 130 Hz ECG samples (in microvolts) to ring buffer
                if (packet.ecg_uv != null && packet.ecg_uv.Length > 0)
                {
                    for (int i = 0; i < packet.ecg_uv.Length; i++)
                    {
                        _ecgRingBufferUv[_ecgWriteIndex] = packet.ecg_uv[i];
                        _ecgWriteIndex = (_ecgWriteIndex + 1) % EcgBufferSize;
                    }
                    AppendTimedEcg(packet.ecg_uv, arrivalUnityTime);
                }

                if (packet.r_peak)
                {
                    instantRPeakReceivedThisFrame = true;
                }

                UpdateManipulatedBpm();
                OnPacketReceived?.Invoke(packet);
            }

            // Timeout check (if no packet for > 3.5 seconds)
            if (isReceivingData && (Time.unscaledTime - _lastPacketTime > 3.5f))
            {
                isReceivingData = false;
            }

            UpdateManipulatedBpm();
            if (!isReceivingData || manipulatedBpm <= 20f) return;

            // 2. Real-Time Beat Triggering (R-Peak Phase-Locked vs. Manipulated Interval)
            float baseIntervalSec = (latestRrMs >= 300f && latestRrMs <= 2000f)
                ? (latestRrMs / 1000f)
                : (60f / Mathf.Max(30f, trueBpm));

            float targetIntervalSec = GetManipulatedIntervalSeconds(baseIntervalSec);

            float now = Time.unscaledTime;
            if (instantRPeakReceivedThisFrame) _lastRPeakTime = now;

            // REAL mode, predictive phase lock (preferred): beats scheduled at estimated true R-peak times
            if (manipulationMode == HeartRateManipulationMode.Real && beatLockedInRealMode && predictiveRealMode)
            {
                if (UpdatePredictiveRealMode())
                {
                    _beatTimer = 0f;
                    return;
                }
                // else: fall through to packet-triggered mode until two sample-accurate peaks exist
            }

            // REAL mode, beat-locked: R-peaks are the ONLY trigger source while they are streaming.
            // The oscillator is demoted to a dropout fallback, so it can no longer fire just before
            // a slightly late (BLE/Wi-Fi jittered) R-peak and cause a double beat.
            bool rPeakStreamAlive = (now - _lastRPeakTime) <= Mathf.Max(2.5f, baseIntervalSec * 2.5f);
            if (manipulationMode == HeartRateManipulationMode.Real && beatLockedInRealMode && rPeakStreamAlive)
            {
                // Adaptive refractory: 60% of the current RR interval (min 330 ms ≈ 180 BPM)
                float refractorySec = Mathf.Max(0.33f, baseIntervalSec * RealModeRefractoryFraction);

                if (instantRPeakReceivedThisFrame)
                {
                    if (now - _lastBeatTriggerTime >= refractorySec)
                    {
                        TriggerHeartbeat();
                    }
                    else
                    {
                        // R-peak belongs to a beat that was already emitted (e.g. by the fallback):
                        // swallow it, but re-anchor the phase to the true R-peak.
                        _beatTimer = 0f;
                    }
                    return;
                }

                // Fallback only if an expected R-peak is clearly missing (detector miss / packet loss)
                _beatTimer += Time.unscaledDeltaTime;
                if (_beatTimer >= baseIntervalSec * RealModeFallbackFactor)
                {
                    TriggerHeartbeat();
                }
                return;
            }

            // Phase-aligned oscillator (drives Slower/Faster modes and Real mode without R-peak stream)
            _beatTimer += Time.unscaledDeltaTime;
            if (_beatTimer >= targetIntervalSec)
            {
                TriggerHeartbeat();
            }
        }

        private void TriggerHeartbeat()
        {
            _beatTimer = 0f;
            _lastBeatTriggerTime = Time.unscaledTime;
            _beatHistTime[_beatHistWrite] = Time.unscaledTimeAsDouble;
            _beatHistWrite = (_beatHistWrite + 1) % BeatHistorySize;
            if (_beatHistCount < BeatHistorySize) _beatHistCount++;
            OnHeartbeatTriggered?.Invoke(manipulatedBpm);
        }

        private float GetManipulatedIntervalSeconds(float trueIntervalSeconds)
        {
            switch (manipulationMode)
            {
                case HeartRateManipulationMode.Slower:
                    return trueIntervalSeconds / Mathf.Max(0.2f, 1f - manipulationPercentage);
                case HeartRateManipulationMode.Faster:
                    return trueIntervalSeconds / (1f + manipulationPercentage);
                case HeartRateManipulationMode.Real:
                default:
                    return trueIntervalSeconds;
            }
        }

        private void UpdateManipulatedBpm()
        {
            if (trueBpm <= 0)
            {
                manipulatedBpm = 0f;
                return;
            }

            switch (manipulationMode)
            {
                case HeartRateManipulationMode.Slower:
                    manipulatedBpm = trueBpm * (1f - manipulationPercentage);
                    break;
                case HeartRateManipulationMode.Faster:
                    manipulatedBpm = trueBpm * (1f + manipulationPercentage);
                    break;
                case HeartRateManipulationMode.Real:
                default:
                    manipulatedBpm = trueBpm;
                    break;
            }
        }
    }
}
