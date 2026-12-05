using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace VRHeartbeatStudy
{
    public enum HapticPulseIntensityPreset
    {
        Subtle = 0,
        Balanced = 1,
        Pronounced = 2
    }

    public enum HapticHandTarget
    {
        BothHands = 0,
        LeftHandOnly = 1,
        RightHandOnly = 2
    }

    /// <summary>
    /// Physiological dual-stage (S1 "Lub" -> S2 "Dub") vibrotactile heartbeat engine for the
    /// Meta Quest Touch Plus controllers (LRA actuators).
    ///
    /// Mirrors HeartbeatAudioEngine so the Haptic modality feels like the Audio/Visual ones:
    /// - S1 -> S2 onset uses the same Weissler BPM-adaptive systolic interval as the audio engine
    ///   (HeartbeatAudioEngine.ComputeSystolicIntervalSec), so tempo shifts feel organic.
    /// - Each stage is a shaped "thump" (attack -> decay) rendered as consecutive impulse segments.
    ///   A newer impulse replaces the running one on Quest/OpenXR, so the segments form a smooth
    ///   decaying envelope instead of one flat, buzzy rectangle.
    /// - Subtle / Balanced / Pronounced presets (like the visual vignette) + micro-humanization.
    ///
    /// Uses the provider-agnostic UnityEngine.XR InputDevice API, so it works with OpenXR
    /// (Meta Quest feature group) or the Oculus XR plugin without extra packages.
    /// S1 fires in the same frame as the R-peak trigger; later segments are dispatched in Update
    /// on the unscaled realtime clock (precision = 1 display frame, ~11-14 ms on Quest 3S).
    /// </summary>
    public class HeartbeatHapticEngine : MonoBehaviour
    {
        public enum HapticStage
        {
            S1_Lub = 0,
            S2_Dub = 1
        }

        /// <summary>One impulse handed to the controllers (for verifiers & telemetry).</summary>
        public struct HapticImpulseRecord
        {
            public HapticStage Stage;
            public int SegmentIndex;
            public double DispatchTimeSec;
            public float Amplitude;
            public float DurationSec;
            public int DeliveredDeviceCount;
        }

        private struct PendingSegment
        {
            public double DueTimeSec;
            public float Amplitude;
            public float DurationSec;
            public HapticStage Stage;
            public int SegmentIndex;
        }

        // Envelope shape per stage: segment start (fraction of stage duration) and relative amplitude.
        // Fast attack, then an exponential-like decay — the tactile analogue of a valve closure thump.
        private static readonly float[] SegmentStartFractions = { 0.00f, 0.30f, 0.58f };
        private static readonly float[] SegmentAmplitudeShape = { 1.00f, 0.60f, 0.28f };
        public const int SegmentsPerStage = 3;
        private const int MaxPendingSegments = SegmentsPerStage * 2;

        [Header("Output Routing")]
        public HapticHandTarget handTarget = HapticHandTarget.BothHands;
        [Tooltip("XR haptic channel (Touch Plus exposes a single channel 0).")]
        public uint hapticChannel = 0u;

        [Header("Intensity Preset")]
        public HapticPulseIntensityPreset intensityPreset = HapticPulseIntensityPreset.Balanced;

        [Header("S1 'Lub' (Primary Thump)")]
        [Range(0f, 1f)]
        public float s1PeakAmplitude = 0.68f;
        [Range(0.030f, 0.160f)]
        public float s1DurationSec = 0.085f;

        [Header("S2 'Dub' (Softer Echo)")]
        [Range(0f, 1f)]
        public float s2RelativeAmplitude = 0.62f;
        [Range(0.025f, 0.140f)]
        public float s2DurationSec = 0.065f;

        [Header("Timing")]
        [Tooltip("Non-final segments are held this much longer so a late frame never leaves a gap " +
                 "(the next segment replaces the running impulse).")]
        [Range(0f, 0.040f)]
        public float segmentOverlapGuardSec = 0.020f;
        [Tooltip("Shorten S1/S2 thumps slightly at high BPM so the diastolic pause stays clearly empty.")]
        public bool compressThumpsAtHighBpm = true;

        [Header("Physiological Micro-Humanization")]
        public bool enableMicroHumanization = true;
        [Range(0f, 0.10f)]
        public float amplitudeJitterFraction = 0.04f;

        /// <summary>Fired for every impulse segment dispatched (also in Editor / desktop without XR).</summary>
        public event Action<HapticImpulseRecord> OnImpulseDispatched;

        // Read-only telemetry for verifiers & experimenter console
        public int ScheduledBeatCount { get; private set; }
        public int DispatchedImpulseCount { get; private set; }
        public double LastBeatTriggerTimeSec { get; private set; } = -1.0;
        public double LastS1DispatchTimeSec { get; private set; } = -1.0;
        public double LastS2DispatchTimeSec { get; private set; } = -1.0;
        public float LastSystolicIntervalMs { get; private set; }
        public float LastS2OnsetLatenessMs { get; private set; }
        public float LastS1PeakAmplitude { get; private set; }
        public float LastS2PeakAmplitude { get; private set; }
        public int PendingSegmentCount => _pendingCount - _pendingCursor;
        public bool IsPulseInProgress => PendingSegmentCount > 0;
        public int ConnectedHapticControllerCount
        {
            get
            {
                RefreshDevicesIfNeeded(force: false);
                return (_leftDevice.isValid && _leftSupportsImpulse ? 1 : 0) +
                       (_rightDevice.isValid && _rightSupportsImpulse ? 1 : 0);
            }
        }

        private readonly PendingSegment[] _pending = new PendingSegment[MaxPendingSegments];
        private int _pendingCount;
        private int _pendingCursor;
        private double _plannedS2OnsetSec = -1.0;

        private InputDevice _leftDevice;
        private InputDevice _rightDevice;
        private bool _leftSupportsImpulse;
        private bool _rightSupportsImpulse;
        private float _nextDeviceRefreshTime;
        private bool _devicesDirty = true;
        private readonly List<InputDevice> _deviceScratch = new List<InputDevice>(4);

        private System.Random _rng;
        private bool _initialized;

        private static double RealtimeNow => Time.realtimeSinceStartupAsDouble;

        private void Awake()
        {
            EnsureInitialized();
        }

        private void OnEnable()
        {
            InputDevices.deviceConnected += HandleDeviceChanged;
            InputDevices.deviceDisconnected += HandleDeviceChanged;
            _devicesDirty = true;
        }

        private void OnDisable()
        {
            InputDevices.deviceConnected -= HandleDeviceChanged;
            InputDevices.deviceDisconnected -= HandleDeviceChanged;
            StopAllHaptics();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) StopAllHaptics();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus) StopAllHaptics();
        }

        public void EnsureInitialized()
        {
            if (_initialized) return;
            _rng = new System.Random(20261205);
            ApplyIntensityPreset(intensityPreset);
            _initialized = true;
        }

        public void ApplyIntensityPreset(HapticPulseIntensityPreset preset)
        {
            intensityPreset = preset;
            switch (preset)
            {
                case HapticPulseIntensityPreset.Subtle:
                    s1PeakAmplitude = 0.42f;
                    s2RelativeAmplitude = 0.58f;
                    s1DurationSec = 0.070f;
                    s2DurationSec = 0.055f;
                    break;
                case HapticPulseIntensityPreset.Pronounced:
                    s1PeakAmplitude = 0.92f;
                    s2RelativeAmplitude = 0.66f;
                    s1DurationSec = 0.100f;
                    s2DurationSec = 0.078f;
                    break;
                case HapticPulseIntensityPreset.Balanced:
                default:
                    s1PeakAmplitude = 0.68f;
                    s2RelativeAmplitude = 0.62f;
                    s1DurationSec = 0.085f;
                    s2DurationSec = 0.065f;
                    break;
            }
        }

        /// <summary>
        /// S1 -> S2 onset interval in seconds. Deliberately identical to the audio engine so the
        /// Audio and Haptic modalities share one physiological timing model.
        /// </summary>
        public static float ComputeSystolicIntervalSec(float bpm)
        {
            return HeartbeatAudioEngine.ComputeSystolicIntervalSec(bpm);
        }

        /// <summary>BPM-adaptive thump length multiplier (1.0 @ <= 60 BPM -> 0.82 @ >= 130 BPM).</summary>
        public float ComputeThumpDurationScale(float bpm)
        {
            if (!compressThumpsAtHighBpm) return 1f;
            float t = Mathf.Clamp01((bpm - 60f) / 70f);
            return Mathf.Lerp(1f, 0.82f, t);
        }

        /// <summary>Plays one heartbeat (S1 now, S2 after the systolic interval) on the controllers.</summary>
        public void TriggerHeartbeat(float manipulatedBpm, float masterGain)
        {
            TriggerHeartbeatAt(manipulatedBpm, masterGain, RealtimeNow);
        }

        /// <summary>
        /// Clock-injectable variant (used by Update-free verifiers). Starts a new beat at <paramref name="nowSec"/>,
        /// cancelling whatever is left of the previous beat (e.g. after a PLL re-lock burst).
        /// </summary>
        public void TriggerHeartbeatAt(float manipulatedBpm, float masterGain, double nowSec)
        {
            EnsureInitialized();

            float bpm = Mathf.Clamp(manipulatedBpm, 35f, 180f);
            float gain = Mathf.Clamp01(masterGain);
            float systolicSec = ComputeSystolicIntervalSec(bpm);
            float durScale = ComputeThumpDurationScale(bpm);

            float s1Dur = s1DurationSec * durScale;
            float s2Dur = s2DurationSec * durScale;
            // Never let S1 run into S2: keep at least 25 ms of silence between the two thumps.
            s1Dur = Mathf.Min(s1Dur, systolicSec - 0.025f);

            float s1Jitter = enableMicroHumanization ? 1f + NextSignedUnit() * amplitudeJitterFraction : 1f;
            float s2Jitter = enableMicroHumanization ? 1f + NextSignedUnit() * amplitudeJitterFraction : 1f;

            // Subtle S2 crispness under higher arousal, matching the audio engine (+0% @ 60 -> +8% @ 110+ BPM)
            float arousalT = Mathf.Clamp01((bpm - 60f) / 50f);
            float s2ArousalBoost = Mathf.Lerp(1.0f, 1.08f, arousalT);

            float s1Peak = Mathf.Clamp01(s1PeakAmplitude * gain * s1Jitter);
            float s2Peak = Mathf.Clamp01(s1PeakAmplitude * s2RelativeAmplitude * s2ArousalBoost * gain * s2Jitter);
            s2Peak = Mathf.Min(s2Peak, s1Peak); // S2 must never out-thump S1

            // Cancel the remainder of the previous beat.
            _pendingCount = 0;
            _pendingCursor = 0;

            EnqueueStage(HapticStage.S1_Lub, nowSec, s1Dur, s1Peak);
            EnqueueStage(HapticStage.S2_Dub, nowSec + systolicSec, s2Dur, s2Peak);

            _plannedS2OnsetSec = nowSec + systolicSec;
            LastBeatTriggerTimeSec = nowSec;
            LastSystolicIntervalMs = systolicSec * 1000f;
            LastS1PeakAmplitude = s1Peak;
            LastS2PeakAmplitude = s2Peak;
            ScheduledBeatCount++;

            // S1 onset goes out immediately (same frame as the R-peak trigger) for minimal latency.
            AdvanceSchedule(nowSec);
        }

        /// <summary>Dispatches every pending segment whose due time has been reached.</summary>
        public void AdvanceSchedule(double nowSec)
        {
            while (_pendingCursor < _pendingCount && _pending[_pendingCursor].DueTimeSec <= nowSec + 1e-6)
            {
                PendingSegment seg = _pending[_pendingCursor];
                _pendingCursor++;
                Dispatch(seg, nowSec);
            }

            if (_pendingCursor >= _pendingCount)
            {
                _pendingCount = 0;
                _pendingCursor = 0;
            }
        }

        /// <summary>Clears pending segments and stops any running vibration immediately.</summary>
        public void StopAllHaptics()
        {
            bool hadPending = _pendingCount > 0;
            _pendingCount = 0;
            _pendingCursor = 0;
            _plannedS2OnsetSec = -1.0;

            if (!XRSettings.isDeviceActive && !hadPending) return;
            RefreshDevicesIfNeeded(force: false);
            if (_leftDevice.isValid) _leftDevice.StopHaptics();
            if (_rightDevice.isValid) _rightDevice.StopHaptics();
        }

        /// <summary>Short single confirmation tap (e.g. experimenter "Test Haptic" without a full beat).</summary>
        public void SendTestTap(float amplitude = 0.5f, float durationSec = 0.06f)
        {
            SendToControllers(Mathf.Clamp01(amplitude), Mathf.Max(0.01f, durationSec));
        }

        private void Update()
        {
            if (_pendingCount > 0)
            {
                AdvanceSchedule(RealtimeNow);
            }
        }

        private void EnqueueStage(HapticStage stage, double onsetSec, float stageDurSec, float peakAmp)
        {
            if (peakAmp <= 0.001f || stageDurSec <= 0.005f) return;

            for (int i = 0; i < SegmentsPerStage; i++)
            {
                float startFrac = SegmentStartFractions[i];
                float endFrac = i + 1 < SegmentsPerStage ? SegmentStartFractions[i + 1] : 1f;
                float segLen = (endFrac - startFrac) * stageDurSec;
                bool isFinal = i == SegmentsPerStage - 1;

                if (_pendingCount >= MaxPendingSegments) return;
                _pending[_pendingCount++] = new PendingSegment
                {
                    DueTimeSec = onsetSec + startFrac * stageDurSec,
                    Amplitude = Mathf.Clamp01(peakAmp * SegmentAmplitudeShape[i]),
                    DurationSec = isFinal ? segLen : segLen + segmentOverlapGuardSec,
                    Stage = stage,
                    SegmentIndex = i
                };
            }
        }

        private void Dispatch(PendingSegment seg, double nowSec)
        {
            float duration = seg.DurationSec;

            // If this frame arrived late, trim the segment so the thump still ends on time.
            double plannedEnd = seg.DueTimeSec + seg.DurationSec;
            double remaining = plannedEnd - nowSec;
            if (remaining < duration)
            {
                duration = (float)Math.Max(0.010, remaining);
            }

            int delivered = SendToControllers(seg.Amplitude, duration);
            DispatchedImpulseCount++;

            if (seg.SegmentIndex == 0)
            {
                if (seg.Stage == HapticStage.S1_Lub)
                {
                    LastS1DispatchTimeSec = nowSec;
                }
                else
                {
                    LastS2DispatchTimeSec = nowSec;
                    if (_plannedS2OnsetSec >= 0.0)
                    {
                        LastS2OnsetLatenessMs = (float)((nowSec - _plannedS2OnsetSec) * 1000.0);
                    }
                }
            }

            OnImpulseDispatched?.Invoke(new HapticImpulseRecord
            {
                Stage = seg.Stage,
                SegmentIndex = seg.SegmentIndex,
                DispatchTimeSec = nowSec,
                Amplitude = seg.Amplitude,
                DurationSec = duration,
                DeliveredDeviceCount = delivered
            });
        }

        private int SendToControllers(float amplitude, float durationSec)
        {
            if (!XRSettings.isDeviceActive) return 0;
            RefreshDevicesIfNeeded(force: false);

            int delivered = 0;
            if (handTarget != HapticHandTarget.RightHandOnly && _leftDevice.isValid && _leftSupportsImpulse)
            {
                if (_leftDevice.SendHapticImpulse(hapticChannel, amplitude, durationSec)) delivered++;
            }
            if (handTarget != HapticHandTarget.LeftHandOnly && _rightDevice.isValid && _rightSupportsImpulse)
            {
                if (_rightDevice.SendHapticImpulse(hapticChannel, amplitude, durationSec)) delivered++;
            }

            if (delivered == 0)
            {
                // Controllers may have gone to sleep / reconnected: re-resolve on the next pulse.
                _devicesDirty = true;
            }
            return delivered;
        }

        private void RefreshDevicesIfNeeded(bool force)
        {
            bool stale = !_leftDevice.isValid || !_rightDevice.isValid;
            if (!force && !_devicesDirty && (!stale || Time.unscaledTime < _nextDeviceRefreshTime)) return;

            _devicesDirty = false;
            _nextDeviceRefreshTime = Time.unscaledTime + 1.0f;
            _leftDevice = ResolveController(InputDeviceCharacteristics.Left, XRNode.LeftHand, out _leftSupportsImpulse);
            _rightDevice = ResolveController(InputDeviceCharacteristics.Right, XRNode.RightHand, out _rightSupportsImpulse);
        }

        private InputDevice ResolveController(InputDeviceCharacteristics side, XRNode fallbackNode, out bool supportsImpulse)
        {
            supportsImpulse = false;
            _deviceScratch.Clear();
            InputDevices.GetDevicesWithCharacteristics(
                InputDeviceCharacteristics.Controller | InputDeviceCharacteristics.HeldInHand | side,
                _deviceScratch);

            InputDevice device = _deviceScratch.Count > 0 ? _deviceScratch[0] : InputDevices.GetDeviceAtXRNode(fallbackNode);
            if (device.isValid && device.TryGetHapticCapabilities(out HapticCapabilities caps))
            {
                supportsImpulse = caps.supportsImpulse;
            }
            return device;
        }

        private void HandleDeviceChanged(InputDevice _)
        {
            _devicesDirty = true;
        }

        private float NextSignedUnit()
        {
            return (float)(_rng.NextDouble() * 2.0 - 1.0);
        }
    }
}
