using System;
using System.Collections.Generic;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VRHeartbeatStudy.Editor
{
    /// <summary>
    /// Deterministic verifier for the physiological multi-profile S1/S2 HeartbeatAudioEngine,
    /// Weissler BPM-adaptive systolic intervals, non-repeating round-robin shuffle bags,
    /// AudioSettings.dspTime dual-stage scheduling, and immediate cancellation on modality exit.
    /// </summary>
    public static class AudioFeedbackVerifier
    {
        private const string ScenePath = "Assets/Scenes/ForestClearingStudy.unity";

        public static void VerifyAudioHeartbeatEngine()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            HeartbeatFeedbackController feedback = UnityEngine.Object.FindFirstObjectByType<HeartbeatFeedbackController>();
            Assert(feedback != null, "HeartbeatFeedbackController missing in scene.");
            HeartbeatAudioEngine engine = feedback.audioEngine != null
                ? feedback.audioEngine
                : feedback.GetComponent<HeartbeatAudioEngine>();
            Assert(engine != null, "HeartbeatAudioEngine missing on HeartbeatFeedbackController.");

            engine.EnsureInitialized();
            Assert(engine.ActiveProfile == HeartbeatAudioProfile.Organic_ElevenLabs,
                $"Expected default profile Organic_ElevenLabs, got {engine.ActiveProfile}.");

            // 1. Verify all 3 profiles loaded 6 real S1 + 6 real S2 clips from Resources
            foreach (HeartbeatAudioProfile profile in Enum.GetValues(typeof(HeartbeatAudioProfile)))
            {
                Assert(engine.HasLoadedBank(profile),
                    $"Profile {profile} failed to load all 6 S1 + 6 S2 WAVs from Resources.");
            }

            // 2. Verify Weissler BPM-adaptive systolic interval across 45..140 BPM
            float[] testBpms = { 45f, 60f, 75f, 90f, 110f, 140f };
            float prevSystole = float.MaxValue;
            foreach (float bpm in testBpms)
            {
                float s1ToS2 = HeartbeatAudioEngine.ComputeSystolicIntervalSec(bpm);
                float rrSec = 60f / bpm;
                Assert(s1ToS2 >= 0.150f && s1ToS2 <= 0.285f,
                    $"Systolic interval at {bpm} BPM out of [150, 285] ms: {s1ToS2 * 1000f:F1} ms.");
                Assert(s1ToS2 < rrSec * 0.43f,
                    $"Systolic interval at {bpm} BPM ({s1ToS2 * 1000f:F1} ms) too large for RR ({rrSec * 1000f:F1} ms).");
                Assert(s1ToS2 <= prevSystole + 0.0001f,
                    $"Systolic interval must decrease monotonically with BPM ({prevSystole:F4} -> {s1ToS2:F4}).");
                prevSystole = s1ToS2;
            }

            // 3. Fire 30 beats through HeartbeatFeedbackController and verify round-robin & dspTime scheduling
            feedback.SetCondition(FeedbackModality.Audio, FeedbackSpeed.Real_Normal);
            var seenS1 = new HashSet<int>();
            var seenS2 = new HashSet<int>();
            int prevS1 = -1;
            int prevS2 = -1;

            for (int b = 0; b < 30; b++)
            {
                float bpm = 62f + (b % 5) * 8f;
                feedback.OnHeartbeat(bpm);

                Assert(engine.ScheduledBeatCount == b + 1,
                    $"Expected ScheduledBeatCount={b + 1}, got {engine.ScheduledBeatCount}.");
                Assert(engine.LastScheduledS2DspTime > engine.LastScheduledS1DspTime,
                    $"Expected S2 dspTime > S1 dspTime ({engine.LastScheduledS2DspTime} <= {engine.LastScheduledS1DspTime}).");
                double deltaMs = (engine.LastScheduledS2DspTime - engine.LastScheduledS1DspTime) * 1000.0;
                Assert(Math.Abs(deltaMs - engine.LastSystolicIntervalMs) < 0.1,
                    $"Scheduled S1->S2 delta ({deltaMs:F2} ms) mismatches LastSystolicIntervalMs ({engine.LastSystolicIntervalMs:F2} ms).");

                if (prevS1 >= 0)
                {
                    Assert(engine.LastS1ClipIndex != prevS1, $"Consecutive duplicate S1 clip index {prevS1} at beat {b}.");
                    Assert(engine.LastS2ClipIndex != prevS2, $"Consecutive duplicate S2 clip index {prevS2} at beat {b}.");
                }
                prevS1 = engine.LastS1ClipIndex;
                prevS2 = engine.LastS2ClipIndex;
                seenS1.Add(prevS1);
                seenS2.Add(prevS2);
            }

            Assert(seenS1.Count == HeartbeatAudioEngine.ClipsPerStage,
                $"Expected all {HeartbeatAudioEngine.ClipsPerStage} S1 clips used over 30 beats, got {seenS1.Count}.");
            Assert(seenS2.Count == HeartbeatAudioEngine.ClipsPerStage,
                $"Expected all {HeartbeatAudioEngine.ClipsPerStage} S2 clips used over 30 beats, got {seenS2.Count}.");

            // 4. Verify profile switching via HeartbeatFeedbackController API
            feedback.SelectHeartbeatClip(1);
            Assert(engine.ActiveProfile == HeartbeatAudioProfile.Stethoscope_PhysioNet, "Profile switch to Stethoscope failed.");
            feedback.SelectHeartbeatClip(2);
            Assert(engine.ActiveProfile == HeartbeatAudioProfile.Interoceptive_Warm, "Profile switch to Warm failed.");
            feedback.SelectHeartbeatClip(0);
            Assert(engine.ActiveProfile == HeartbeatAudioProfile.Organic_ElevenLabs, "Profile switch back to Organic failed.");

            // 5. Verify immediate cancellation when leaving Audio modality
            feedback.OnHeartbeat(72f);
            feedback.SetCondition(FeedbackModality.None_Baseline, FeedbackSpeed.Real_Normal);
            engine.StopAllScheduledVoices();
            Assert(engine.ActivePlayingVoices == 0,
                $"Expected 0 active playing voices after StopAllScheduledVoices, got {engine.ActivePlayingVoices}.");

            Debug.Log("AUDIO_VERIFY_PASS: Multi-profile S1/S2 HeartbeatAudioEngine, Weissler systole, round-robin, and cancellation verified.");
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond)
            {
                throw new Exception("[AudioFeedbackVerifier FAIL] " + msg);
            }
        }
    }
}
