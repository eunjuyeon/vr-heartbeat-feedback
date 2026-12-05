using System;
using System.Collections.Generic;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VRHeartbeatStudy.Editor
{
    /// <summary>
    /// Deterministic verifier for the S1/S2 HeartbeatHapticEngine (Meta Quest Touch Plus):
    /// shared Weissler timing with the audio engine, shaped decaying envelopes, S2 softer than S1,
    /// diastolic silence before the next beat at +20% tempo, presets, beat-overlap cancellation,
    /// controller routing, immediate stop on modality exit, and the HapticTestRun_Quick sequence.
    /// Uses the engine's injectable clock, so it runs in Edit Mode without a headset.
    /// </summary>
    public static class HapticFeedbackVerifier
    {
        private const string ScenePath = "Assets/Scenes/ForestClearingStudy.unity";
        private const double StepSec = 0.001; // 1 ms simulated frame for exact-timing assertions

        public static void VerifyHapticHeartbeatEngine()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            HeartbeatFeedbackController feedback = UnityEngine.Object.FindFirstObjectByType<HeartbeatFeedbackController>();
            Assert(feedback != null, "HeartbeatFeedbackController missing in scene.");
            HeartbeatHapticEngine engine = feedback.EnsureHapticEngine();
            Assert(engine != null, "HeartbeatHapticEngine could not be resolved on HeartbeatFeedbackController.");
            engine.enableMicroHumanization = false; // deterministic amplitudes for this check
            engine.ApplyIntensityPreset(HapticPulseIntensityPreset.Balanced);

            var records = new List<HeartbeatHapticEngine.HapticImpulseRecord>();
            Action<HeartbeatHapticEngine.HapticImpulseRecord> recorder = r => records.Add(r);
            engine.OnImpulseDispatched += recorder;

            try
            {
                // 1. Timing model identical to the audio engine (cross-modal consistency)
                foreach (float bpm in new[] { 45f, 60f, 75f, 90f, 110f, 140f, 168f })
                {
                    float hap = HeartbeatHapticEngine.ComputeSystolicIntervalSec(bpm);
                    float aud = HeartbeatAudioEngine.ComputeSystolicIntervalSec(bpm);
                    Assert(Mathf.Approximately(hap, aud),
                        $"Haptic systole ({hap * 1000f:F1} ms) differs from audio ({aud * 1000f:F1} ms) at {bpm} BPM.");
                }

                // 2. Single beat envelope across rest, normal and +20% tempos
                double t = 100.0;
                foreach (float bpm in new[] { 55f, 72f, 72f * 1.2f, 115f * 1.2f })
                {
                    records.Clear();
                    float rrSec = 60f / bpm;
                    engine.TriggerHeartbeatAt(bpm, 1f, t);
                    RunClock(engine, t, t + rrSec);

                    Assert(records.Count == HeartbeatHapticEngine.SegmentsPerStage * 2,
                        $"Expected {HeartbeatHapticEngine.SegmentsPerStage * 2} impulses at {bpm:F0} BPM, got {records.Count}.");

                    var s1 = records.FindAll(r => r.Stage == HeartbeatHapticEngine.HapticStage.S1_Lub);
                    var s2 = records.FindAll(r => r.Stage == HeartbeatHapticEngine.HapticStage.S2_Dub);
                    Assert(Math.Abs(s1[0].DispatchTimeSec - t) < 1e-6, $"S1 onset not dispatched immediately at {bpm:F0} BPM.");

                    double s2OnsetMs = (s2[0].DispatchTimeSec - t) * 1000.0;
                    Assert(Math.Abs(s2OnsetMs - engine.LastSystolicIntervalMs) <= 1.01,
                        $"S2 onset {s2OnsetMs:F1} ms != systolic interval {engine.LastSystolicIntervalMs:F1} ms at {bpm:F0} BPM.");

                    AssertDecaying(s1, "S1", bpm);
                    AssertDecaying(s2, "S2", bpm);
                    Assert(s2[0].Amplitude < s1[0].Amplitude,
                        $"S2 peak ({s2[0].Amplitude:F2}) must be softer than S1 ({s1[0].Amplitude:F2}) at {bpm:F0} BPM.");

                    var lastS1 = s1[s1.Count - 1];
                    Assert(lastS1.DispatchTimeSec + lastS1.DurationSec < s2[0].DispatchTimeSec - 0.020,
                        $"S1 thump runs into S2 at {bpm:F0} BPM (no audible/tactile gap).");

                    var lastS2 = s2[s2.Count - 1];
                    double s2EndSec = lastS2.DispatchTimeSec + lastS2.DurationSec - t;
                    Assert(s2EndSec < rrSec * 0.70,
                        $"S2 ends at {s2EndSec * 1000:F0} ms, leaving no diastolic pause before next beat ({rrSec * 1000:F0} ms) at {bpm:F0} BPM.");

                    foreach (var r in records)
                    {
                        Assert(r.Amplitude > 0f && r.Amplitude <= 1f, $"Amplitude out of (0,1]: {r.Amplitude}.");
                        Assert(r.DurationSec >= 0.010f && r.DurationSec <= 0.2f, $"Segment duration out of range: {r.DurationSec}.");
                    }
                    Assert(!engine.IsPulseInProgress, $"Pending segments left after full RR at {bpm:F0} BPM.");
                    t += rrSec + 1.0;
                }

                // 3. Presets are strictly ordered Subtle < Balanced < Pronounced
                float prevPeak = -1f;
                foreach (HapticPulseIntensityPreset preset in Enum.GetValues(typeof(HapticPulseIntensityPreset)))
                {
                    engine.ApplyIntensityPreset(preset);
                    engine.TriggerHeartbeatAt(72f, 1f, t);
                    RunClock(engine, t, t + 1.0);
                    Assert(engine.LastS1PeakAmplitude > prevPeak, $"Preset {preset} S1 peak not above previous preset.");
                    prevPeak = engine.LastS1PeakAmplitude;
                    t += 2.0;
                }
                engine.ApplyIntensityPreset(HapticPulseIntensityPreset.Balanced);

                // 4. Master gain scales amplitude; gain 0 emits nothing
                records.Clear();
                engine.TriggerHeartbeatAt(72f, 0f, t);
                RunClock(engine, t, t + 1.0);
                Assert(records.Count == 0, $"Gain 0 must not vibrate, got {records.Count} impulses.");
                t += 2.0;

                // 5. A new beat (e.g. PLL re-lock burst) cancels the remainder of the previous one
                records.Clear();
                engine.TriggerHeartbeatAt(72f, 1f, t);
                engine.TriggerHeartbeatAt(72f, 1f, t + 0.050); // before previous S2
                RunClock(engine, t + 0.050, t + 1.0);
                int s2Count = records.FindAll(r => r.Stage == HeartbeatHapticEngine.HapticStage.S2_Dub).Count;
                Assert(s2Count == HeartbeatHapticEngine.SegmentsPerStage,
                    $"Overlapping beats should yield exactly one S2 thump, got {s2Count} S2 segments.");
                t += 2.0;

                // 6. StopAllHaptics clears pending segments immediately
                engine.TriggerHeartbeatAt(72f, 1f, t);
                Assert(engine.IsPulseInProgress, "Expected pending S1/S2 segments right after trigger.");
                engine.StopAllHaptics();
                Assert(!engine.IsPulseInProgress, "StopAllHaptics left pending segments.");
                t += 2.0;

                // 7. Controller routing: only the Haptic modality drives the engine; leaving it stops vibration
                int before = engine.ScheduledBeatCount;
                feedback.SetCondition(FeedbackModality.Visual, FeedbackSpeed.Real_Normal);
                feedback.OnHeartbeat(72f);
                Assert(engine.ScheduledBeatCount == before, "Haptic engine fired outside the Haptic modality.");

                feedback.SetCondition(FeedbackModality.Haptic, FeedbackSpeed.Faster_Plus20);
                feedback.OnHeartbeat(86.4f);
                Assert(engine.ScheduledBeatCount == before + 1, "Haptic modality did not trigger the haptic engine.");
                Assert(engine.IsPulseInProgress, "Expected S2 still pending right after routed beat.");
                feedback.SetCondition(FeedbackModality.None_Baseline, FeedbackSpeed.Real_Normal);
                Assert(!engine.IsPulseInProgress, "Switching to baseline did not stop pending haptics.");

                // 8. HapticTestRun_Quick 2-block counterbalanced sequence
                var even = WilliamsLatinSquare.GetHapticOnlySequence(0);
                var odd = WilliamsLatinSquare.GetHapticOnlySequence(1);
                Assert(even.Length == 2 && even[0].ConditionCode == "Hap_Real" && even[1].ConditionCode == "Hap_Fast",
                    "Even row haptic sequence must be Hap_Real -> Hap_Fast.");
                Assert(odd.Length == 2 && odd[0].ConditionCode == "Hap_Fast" && odd[1].ConditionCode == "Hap_Real",
                    "Odd row haptic sequence must be Hap_Fast -> Hap_Real.");

                Debug.Log("HAPTIC_VERIFY_PASS: S1/S2 HeartbeatHapticEngine timing, envelopes, presets, cancellation, routing, and HapticTestRun_Quick verified.");
            }
            finally
            {
                engine.OnImpulseDispatched -= recorder;
                engine.enableMicroHumanization = true;
                engine.StopAllHaptics();
            }
        }

        private static void RunClock(HeartbeatHapticEngine engine, double fromSec, double toSec)
        {
            for (double now = fromSec; now <= toSec + 1e-9; now += StepSec)
            {
                engine.AdvanceSchedule(now);
            }
        }

        private static void AssertDecaying(List<HeartbeatHapticEngine.HapticImpulseRecord> stage, string label, float bpm)
        {
            Assert(stage.Count == HeartbeatHapticEngine.SegmentsPerStage,
                $"{label} expected {HeartbeatHapticEngine.SegmentsPerStage} segments at {bpm:F0} BPM, got {stage.Count}.");
            for (int i = 1; i < stage.Count; i++)
            {
                Assert(stage[i].Amplitude < stage[i - 1].Amplitude,
                    $"{label} envelope not decaying at {bpm:F0} BPM (segment {i}: {stage[i].Amplitude:F2} >= {stage[i - 1].Amplitude:F2}).");
                Assert(stage[i].DispatchTimeSec > stage[i - 1].DispatchTimeSec,
                    $"{label} segments out of order at {bpm:F0} BPM.");
            }
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond)
            {
                throw new Exception("[HapticFeedbackVerifier FAIL] " + msg);
            }
        }
    }
}
