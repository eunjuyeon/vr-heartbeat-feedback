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
        Real = 0,   // 100% of true HR (Soft-Lock PLL phase-synchronized to real ECG R-peaks)
        Slower = 1, // e.g., -20% frequency (stretched RR-interval)
        Faster = 2  // e.g., +20% frequency (compressed RR-interval)
    }

    /// <summary>
    /// Low-latency, thread-safe UDP receiver for Polar H10 data in Unity 6.3 LTS.
    /// Uses an outlier-safe Soft-Lock PLL in Real mode to stay phase-locked to 130 Hz
    /// ECG R-peaks while eliminating dropouts and double-beats on BLE jitter or dry-strap gaps.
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

        [Tooltip("If true, Real mode locks phase to incoming Polar H10 R-peaks")]
        public bool beatLockedInRealMode = true;

        [Tooltip("Real mode: use Soft-Lock PLL anchored to sample-accurate 130 Hz R-peaks")]
        public bool predictiveRealMode = true;

        [Tooltip("Emit predicted beats this much earlier to compensate BLE transport + audio/haptic output latency (ms)")]
        [Range(0f, 200f)]
        public float predictionLeadMs = 25f;

        [Header("Real-Mode Soft-Lock PLL Settings")]
        [Range(0.2f, 0.9f)]
        public float pllPhaseGain = 0.55f;

        [Range(0.08f, 0.30f)]
        [Tooltip("Max phase correction per beat as a fraction of RR interval")]
        public float pllMaxSlewFraction = 0.18f;

        [Range(0.70f, 0.90f)]
        [Tooltip("Hard anti-double-beat minimum interval as a fraction of current RR")]
        public float pllMinBeatIntervalFraction = 0.78f;

        [Range(1.10f, 1.35f)]
        [Tooltip("Hard anti-dropout maximum interval as a fraction of current RR")]
        public float pllMaxBeatIntervalFraction = 1.22f;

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
        public int RecentGattDropouts => _recentGattDropoutCount;
        public bool IsStrapSignalNoisy => isReceivingData && _recentGattDropoutCount >= 2;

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
        private double _ecgSampleClock = -1.0;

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

        private double _lastPacketUnityTime = -100.0;
        private float _beatTimer;
        private double _lastBeatTriggerTime = -100.0;
        private double _lastRPeakTime = -100.0;

        // Real-mode fallback tuning (only when predictiveRealMode is explicitly disabled)
        private const float RealModeRefractoryFraction = 0.6f;
        private const float RealModeFallbackFactor = 1.35f;

        // Outlier-safe RR and strap quality tracking
        private const int PeakRrWindowSize = 3;
        private readonly double[] _validPeakRrWindow = new double[PeakRrWindowSize];
        private int _validPeakRrWrite;
        private int _validPeakRrCount;

        private const int GattQualityWindowSize = 8;
        private readonly bool[] _gattSpikeHistory = new bool[GattQualityWindowSize];
        private int _gattSpikeWrite;
        private int _gattSpikeCount;
        private int _recentGattDropoutCount;
        private float _cleanGattRrSec;

        // Soft-Lock PLL state
        private double _pllNextBeatTime = -1.0;
        private double _pllPeriodSec = 0.85;
        private double _lastPllEmittedTime = -100.0;
        private HeartRateManipulationMode _lastSchedulerMode = (HeartRateManipulationMode)(-1);

        // Unity-side sample-accurate QRS/R-peak detector state
        private float _detBaseline;
        private float _detThreshold = 150f;
        private float _detPrev1, _detPrev2;
        private float _detRawPrev1, _detRawPrev2;
        private double _detPrev1Time;
        private int _detPrimed;
        private double _lastDetectedPeakTime = -100.0;
        private float _peakRrSec;

        public const int PeakHistorySize = 32;
        private readonly double[] _peakHistTime = new double[PeakHistorySize];
        private int _peakHistWrite, _peakHistCount;

        // Debug counters (shown in debug UI & Experimenter Console)
        public int PredictedBeatCount { get; private set; }
        public int LateBeatCount { get; private set; }
        public int CoastedBeatCount { get; private set; }
        public float LastPredictionErrorMs { get; private set; } = float.NaN;
        public float PeakRrMs => _peakRrSec * 1000f;

        public void GetChronologicalEcgSamples(float[] targetArray)
        {
            if (targetArray == null || targetArray.Length < EcgBufferSize) return;
            for (int i = 0; i < EcgBufferSize; i++)
            {
                int idx = (_ecgWriteIndex + i) % EcgBufferSize;
                targetArray[i] = _ecgRingBufferUv[idx];
            }
        }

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

        public int CopyDetectedPeaks(double[] timeTarget)
        {
            if (timeTarget == null) return 0;
            int n = Mathf.Min(_peakHistCount, timeTarget.Length);
            int start = (_peakHistWrite - n + PeakHistorySize) % PeakHistorySize;
            for (int i = 0; i < n; i++) timeTarget[i] = _peakHistTime[(start + i) % PeakHistorySize];
            return n;
        }

        /// <summary>
        /// Returns an outlier-protected single-beat RR interval (in seconds) cross-checked against trueBpm.
        /// Prevents missed-beat GATT multiples (e.g. 1874 ms / 2800 ms) from stalling the beat scheduler.
        /// </summary>
        public double GetPhysiologicalReferenceRrSec()
        {
            double bpmRr = (trueBpm >= 35 && trueBpm <= 210) ? (60.0 / trueBpm) : 0.85;
            if (_peakRrSec >= 0.30f && _peakRrSec <= 1.65f &&
                _peakRrSec >= 0.65 * bpmRr && _peakRrSec <= 1.40 * bpmRr)
            {
                return _peakRrSec;
            }
            if (_cleanGattRrSec >= 0.30f && _cleanGattRrSec <= 1.65f &&
                _cleanGattRrSec >= 0.65 * bpmRr && _cleanGattRrSec <= 1.40 * bpmRr)
            {
                return _cleanGattRrSec;
            }
            return bpmRr;
        }

        private void AppendTimedEcg(int[] samples, double arrivalUnityTime, double now)
        {
            int n = samples.Length;
            double chunkDur = n / EcgSampleRate;
            double predicted = _ecgSampleClock + chunkDur;
            double diff = arrivalUnityTime - predicted;

            if (_ecgSampleClock < 0.0)
            {
                _ecgSampleClock = arrivalUnityTime;
            }
            else
            {
                // If one or more BLE ECG chunks were dropped (diff > 0.38s), extrapolate the low-latency
                // clock across the missing integer chunks instead of snapping to a jittered arrival time.
                if (diff > 0.38 && chunkDur > 0.05)
                {
                    int missedChunks = Math.Max(1, (int)Math.Floor((diff + 0.22) / chunkDur));
                    predicted += missedChunks * chunkDur;
                    diff = arrivalUnityTime - predicted;
                }

                if (Math.Abs(diff) > 0.65)
                {
                    _ecgSampleClock = arrivalUnityTime;
                }
                else
                {
                    // Asymmetric envelope tracking: pull quickly toward earlier low-latency arrivals (0.75)
                    // while resisting positive BLE queue jitter (0.015).
                    _ecgSampleClock = predicted + diff * (diff < 0.0 ? 0.75 : 0.015);
                }
            }

            for (int i = 0; i < n; i++)
            {
                _ecgHistUv[_ecgHistWrite] = samples[i];
                double sampleTime = _ecgSampleClock - (n - 1 - i) / EcgSampleRate;
                _ecgHistTime[_ecgHistWrite] = sampleTime;
                _ecgHistWrite = (_ecgHistWrite + 1) % EcgHistorySize;
                if (_ecgHistCount < EcgHistorySize) _ecgHistCount++;
                DetectRPeakSample(samples[i], sampleTime, now);
            }
        }

        private void DetectRPeakSample(float rawUv, double t, double now)
        {
            _detBaseline += (rawUv - _detBaseline) * 0.025f;
            float hp = rawUv - _detBaseline;
            float slope = Mathf.Abs(rawUv - _detRawPrev1) + Mathf.Abs(_detRawPrev1 - _detRawPrev2);
            float energy = Mathf.Abs(hp) + 0.65f * slope;

            _detThreshold = Mathf.Max(85f, _detThreshold * 0.9990f);

            // Refractory capped strictly to [0.26 s, 0.42 s] via outlier-safe reference RR so
            // missed-beat GATT spikes (e.g. 1874 ms) never blind the QRS detector.
            double refRr = GetPhysiologicalReferenceRrSec();
            double minRefractory = Math.Clamp(0.45 * refRr, 0.26, 0.42);

            if (_detPrimed >= 2 &&
                _detPrev1 > _detThreshold && _detPrev1 >= _detPrev2 && _detPrev1 > energy &&
                _detPrev1Time - _lastDetectedPeakTime > minRefractory)
            {
                _detThreshold = Mathf.Clamp(0.5f * _detThreshold + 0.5f * (_detPrev1 * 0.52f), 85f, 3000f);
                OnRPeakDetected(_detPrev1Time, now);
            }

            _detRawPrev2 = _detRawPrev1;
            _detRawPrev1 = rawUv;
            _detPrev2 = _detPrev1;
            _detPrev1 = energy;
            _detPrev1Time = t;
            if (_detPrimed < 2) _detPrimed++;
        }

        private void OnRPeakDetected(double tPeak, double now)
        {
            double refRr = GetPhysiologicalReferenceRrSec();

            if (_lastDetectedPeakTime > 0.0)
            {
                double rr = tPeak - _lastDetectedPeakTime;
                if (rr >= 0.30 && rr <= 1.60 && rr >= 0.65 * refRr && rr <= 1.40 * refRr)
                {
                    _validPeakRrWindow[_validPeakRrWrite] = rr;
                    _validPeakRrWrite = (_validPeakRrWrite + 1) % PeakRrWindowSize;
                    if (_validPeakRrCount < PeakRrWindowSize) _validPeakRrCount++;

                    double medianRr = ComputeMedianDouble(_validPeakRrWindow, _validPeakRrCount);
                    _peakRrSec = (_peakRrSec > 0f)
                        ? Mathf.Lerp(_peakRrSec, (float)medianRr, 0.65f)
                        : (float)medianRr;
                }
                // Intentionally NEVER wipe _peakRrSec on missed-beat gaps (> 1.4 * refRr).
            }
            _lastDetectedPeakTime = tPeak;

            _peakHistTime[_peakHistWrite] = tPeak;
            _peakHistWrite = (_peakHistWrite + 1) % PeakHistorySize;
            if (_peakHistCount < PeakHistorySize) _peakHistCount++;

            // Measure phase sync error against the nearest emitted feedback beat within +/- 0.5 * refRr
            double bestDiff = double.MaxValue;
            for (int i = 0; i < _beatHistCount; i++)
            {
                double diff = _beatHistTime[i] - tPeak;
                if (Math.Abs(diff) <= 0.50 * refRr && Math.Abs(diff) < Math.Abs(bestDiff))
                {
                    bestDiff = diff;
                }
            }
            if (bestDiff != double.MaxValue)
            {
                LastPredictionErrorMs = (float)(bestDiff * 1000.0);
            }

            if (manipulationMode == HeartRateManipulationMode.Real && beatLockedInRealMode && predictiveRealMode)
            {
                NudgePllTowardPeak(tPeak, now);
            }
        }

        private void NudgePllTowardPeak(double tPeak, double now)
        {
            if (_pllNextBeatTime < 0.0 || _pllPeriodSec <= 0.2) return;
            if (now - tPeak > 2.2 * _pllPeriodSec) return;

            double leadSec = predictionLeadMs / 1000.0;
            // Allow k >= 0 so an R-peak arriving milliseconds before the current scheduled beat
            // aligns k=0 rather than wrapping forward by a full cycle.
            double k = Math.Max(0.0, Math.Round((_pllNextBeatTime + leadSec - tPeak) / _pllPeriodSec));
            double idealNext = tPeak + k * _pllPeriodSec - leadSec;

            double rawDelta = idealNext - _pllNextBeatTime;
            double maxSlew = pllMaxSlewFraction * _pllPeriodSec;
            double step = Math.Clamp(rawDelta * pllPhaseGain, -maxSlew, maxSlew);

            _pllNextBeatTime += step;

            if (_lastPllEmittedTime > 0.0)
            {
                double minNext = _lastPllEmittedTime + pllMinBeatIntervalFraction * _pllPeriodSec;
                double maxNext = _lastPllEmittedTime + pllMaxBeatIntervalFraction * _pllPeriodSec;
                _pllNextBeatTime = Math.Clamp(_pllNextBeatTime, minNext, maxNext);
            }
        }

        private bool UpdateRealModePLL(double now, float dt)
        {
            double refRr = GetPhysiologicalReferenceRrSec();
            if (refRr <= 0.25 || refRr >= 2.0) return false;

            double alpha = Math.Clamp(dt * 6.0, 0.02, 0.5);
            _pllPeriodSec = (_pllNextBeatTime < 0.0)
                ? refRr
                : (_pllPeriodSec + (refRr - _pllPeriodSec) * alpha);

            double leadSec = predictionLeadMs / 1000.0;
            if (_pllNextBeatTime < 0.0)
            {
                if (_lastDetectedPeakTime > 0.0 && (now - _lastDetectedPeakTime) <= 2.2 * _pllPeriodSec)
                {
                    double target = _lastDetectedPeakTime + _pllPeriodSec - leadSec;
                    while (target < now - 0.10 * _pllPeriodSec)
                    {
                        target += _pllPeriodSec;
                    }
                    _pllNextBeatTime = target;
                }
                else
                {
                    _pllNextBeatTime = now + _pllPeriodSec;
                }
            }

            if (_lastPllEmittedTime > 0.0)
            {
                double minNext = _lastPllEmittedTime + pllMinBeatIntervalFraction * _pllPeriodSec;
                double maxNext = _lastPllEmittedTime + pllMaxBeatIntervalFraction * _pllPeriodSec;
                _pllNextBeatTime = Math.Clamp(_pllNextBeatTime, minNext, maxNext);
            }

            if (now >= _pllNextBeatTime)
            {
                bool locked = ecgActive && _lastDetectedPeakTime > 0.0 && (now - _lastDetectedPeakTime) <= 1.8 * _pllPeriodSec;
                if (locked) PredictedBeatCount++;
                else CoastedBeatCount++;

                TriggerHeartbeat(now);
                _lastPllEmittedTime = now;

                double scheduledNext = _pllNextBeatTime + _pllPeriodSec;
                if (scheduledNext < now + 0.50 * _pllPeriodSec)
                {
                    scheduledNext = now + _pllPeriodSec;
                }
                _pllNextBeatTime = scheduledNext;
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
            double now = Time.unscaledTimeAsDouble;
            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.1f);
            _stopwatchToUnityOffset = now - _arrivalClock.Elapsed.TotalSeconds;

            while (_packetQueue.TryDequeue(out ReceivedPacket received))
            {
                double arrivalUnityTime = received.arrivalStopwatchSec + _stopwatchToUnityOffset;
                ProcessPacket(received.packet, arrivalUnityTime, now);
            }

            if (isReceivingData && (now - _lastPacketUnityTime > 3.5))
            {
                ResetStreamStateOnTimeout();
            }

            UpdateManipulatedBpm();
            if (!isReceivingData || manipulatedBpm <= 20f) return;

            StepBeatScheduler(now, dt);
        }

        /// <summary>
        /// Deterministic Editor-test hook to inject a decoded packet through the live signal pipeline.
        /// </summary>
        public void ProcessTestPacket(PolarHeartRatePacket packet, double arrivalUnityTime, double now)
        {
            if (packet == null) return;
            ProcessPacket(packet, arrivalUnityTime, now);
            UpdateManipulatedBpm();
        }

        /// <summary>
        /// Deterministic Editor-test hook to step the live beat scheduler at simulated time (now, dt).
        /// </summary>
        public void StepTestScheduler(double now, float dt)
        {
            if (isReceivingData && (now - _lastPacketUnityTime > 3.5))
            {
                ResetStreamStateOnTimeout();
            }
            UpdateManipulatedBpm();
            if (!isReceivingData || manipulatedBpm <= 20f) return;
            StepBeatScheduler(now, dt);
        }

        private void ProcessPacket(PolarHeartRatePacket packet, double arrivalUnityTime, double now)
        {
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
            _lastPacketUnityTime = now;
            isReceivingData = true;

            ValidateGattRrIntervals(packet);

            if (packet.ecg_uv != null && packet.ecg_uv.Length > 0)
            {
                for (int i = 0; i < packet.ecg_uv.Length; i++)
                {
                    _ecgRingBufferUv[_ecgWriteIndex] = packet.ecg_uv[i];
                    _ecgWriteIndex = (_ecgWriteIndex + 1) % EcgBufferSize;
                }
                AppendTimedEcg(packet.ecg_uv, arrivalUnityTime, now);
            }

            if (packet.r_peak)
            {
                _lastRPeakTime = now;
                if (manipulationMode == HeartRateManipulationMode.Real && beatLockedInRealMode && !predictiveRealMode)
                {
                    float baseIntervalSec = (float)GetPhysiologicalReferenceRrSec();
                    float refractorySec = Mathf.Max(0.33f, baseIntervalSec * RealModeRefractoryFraction);
                    if (now - _lastBeatTriggerTime >= refractorySec)
                    {
                        TriggerHeartbeat(now);
                    }
                    else
                    {
                        _beatTimer = 0f;
                    }
                }
            }

            UpdateManipulatedBpm();
            OnPacketReceived?.Invoke(packet);
        }

        private void StepBeatScheduler(double now, float dt)
        {
            dt = Mathf.Clamp(dt, 0f, 0.1f);
            if (_lastSchedulerMode != manipulationMode)
            {
                _lastSchedulerMode = manipulationMode;
                _pllNextBeatTime = -1.0;
                _beatTimer = 0f;
            }

            float baseIntervalSec = (float)GetPhysiologicalReferenceRrSec();

            if (manipulationMode == HeartRateManipulationMode.Real && beatLockedInRealMode && predictiveRealMode)
            {
                if (UpdateRealModePLL(now, dt))
                {
                    _beatTimer = 0f;
                    return;
                }
            }

            bool rPeakStreamAlive = (now - _lastRPeakTime) <= Mathf.Max(2.5f, baseIntervalSec * 2.5f);
            if (manipulationMode == HeartRateManipulationMode.Real && beatLockedInRealMode && rPeakStreamAlive)
            {
                _beatTimer += dt;
                if (_beatTimer >= baseIntervalSec * RealModeFallbackFactor)
                {
                    TriggerHeartbeat(now);
                }
                return;
            }

            float targetIntervalSec = GetManipulatedIntervalSeconds(baseIntervalSec);
            _beatTimer += dt;
            if (_beatTimer >= targetIntervalSec)
            {
                // Never retain more than half a beat of carry-over, preventing rapid-fire bursts after stalls/pauses.
                _beatTimer = Mathf.Min(_beatTimer - targetIntervalSec, targetIntervalSec * 0.5f);
                if (now - _lastBeatTriggerTime >= targetIntervalSec * 0.5f)
                {
                    TriggerHeartbeat(now, resetTimer: false);
                }
            }
        }

        private void ValidateGattRrIntervals(PolarHeartRatePacket packet)
        {
            double bpmRr = (trueBpm >= 35 && trueBpm <= 210) ? (60.0 / trueBpm) : 0.85;

            if (packet.rr_ms != null && packet.rr_ms.Length > 0)
            {
                for (int i = 0; i < packet.rr_ms.Length; i++)
                {
                    float rrSec = packet.rr_ms[i] / 1000f;
                    bool plausible = rrSec >= 0.30f && rrSec <= 1.65f &&
                                     rrSec >= 0.65 * bpmRr && rrSec <= 1.40 * bpmRr;
                    if (plausible)
                    {
                        _cleanGattRrSec = rrSec;
                    }
                    PushGattQualitySample(!plausible);
                }
            }
            else if (packet.latest_rr_ms > 0f && _cleanGattRrSec <= 0f)
            {
                float rrSec = packet.latest_rr_ms / 1000f;
                if (rrSec >= 0.30f && rrSec <= 1.65f &&
                    rrSec >= 0.65 * bpmRr && rrSec <= 1.40 * bpmRr)
                {
                    _cleanGattRrSec = rrSec;
                }
            }
        }

        private void PushGattQualitySample(bool isSpike)
        {
            _gattSpikeHistory[_gattSpikeWrite] = isSpike;
            _gattSpikeWrite = (_gattSpikeWrite + 1) % GattQualityWindowSize;
            if (_gattSpikeCount < GattQualityWindowSize) _gattSpikeCount++;

            int spikes = 0;
            for (int i = 0; i < _gattSpikeCount; i++)
            {
                if (_gattSpikeHistory[i]) spikes++;
            }
            _recentGattDropoutCount = spikes;
        }

        private void ResetStreamStateOnTimeout()
        {
            isReceivingData = false;
            _pllNextBeatTime = -1.0;
            _peakRrSec = 0f;
            _validPeakRrCount = 0;
            _validPeakRrWrite = 0;
            _gattSpikeCount = 0;
            _gattSpikeWrite = 0;
            _recentGattDropoutCount = 0;
            _cleanGattRrSec = 0f;
            _ecgSampleClock = -1.0;
        }

        private void TriggerHeartbeat(double now, bool resetTimer = true)
        {
            if (resetTimer) _beatTimer = 0f;
            _lastBeatTriggerTime = now;
            _beatHistTime[_beatHistWrite] = now;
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

        private static double ComputeMedianDouble(double[] buffer, int count)
        {
            if (count <= 0) return 0.0;
            double[] tmp = new double[count];
            Array.Copy(buffer, tmp, count);
            Array.Sort(tmp);
            int mid = count / 2;
            return (count % 2 == 1) ? tmp[mid] : 0.5 * (tmp[mid - 1] + tmp[mid]);
        }
    }
}
