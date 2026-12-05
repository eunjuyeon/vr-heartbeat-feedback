using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRHeartbeatStudy.Editor
{
    /// <summary>
    /// Deterministic multi-profile 130 Hz ECG + 560 ms BLE burst stress-test suite
    /// verifying PolarUDPReceiver's Soft-Lock PLL against dropouts, double-beats,
    /// dry-strap GATT spikes, HR ramps, and BLE jitter.
    /// </summary>
    public static class PolarSyncVerifier
    {
        private struct SimConfig
        {
            public string Name;
            public HeartRateManipulationMode Mode;
            public Func<double, float> BpmAtTime;
            public float RsaAmplitudeMs;
            public float BaseBleTransportDelaySec;
            public float MaxJitterSec;
            public int[] DropEcgFrameIndices;
            public HashSet<int> ZeroEcgBeatIndices;
            public Dictionary<int, float> CorruptedGattRrBySec;
            public double PauseAtSec;
            public double PauseDurationSec;
            public int Seed;
        }

        private struct SimResult
        {
            public string Name;
            public int EmittedBeats;
            public int Dropouts;
            public int DoubleBeats;
            public float MinDtMs;
            public float MaxDtMs;
            public float MeanEmittedBpm;
            public float MeanExpectedBpm;
            public float MeanAbsPhaseErrMs;
            public float P95AbsPhaseErrMs;
            public float PostRecoveryAbsErrMs;
        }

        public static void RunSyncStressTestSuite()
        {
            var results = new List<SimResult>
            {
                RunProfile1_CleanResting(),
                RunProfile2_DryStrapDropoutsAndGattSpikes(),
                RunProfile3_HrRamp(),
                RunProfile4_HeavyBleJitterAndPacketLoss(),
                RunProfile5_FasterPlus20WithGattArtifact(),
                RunProfile6_FasterPauseResumeNoBurst()
            };

            Debug.Log("=== Polar H10 Soft-Lock PLL Sync Stress-Test Summary ===");
            foreach (SimResult r in results)
            {
                Debug.Log(
                    $"  [{r.Name}] beats={r.EmittedBeats} | dropouts={r.Dropouts} | doubles={r.DoubleBeats} | " +
                    $"dt=[{r.MinDtMs:F0}..{r.MaxDtMs:F0}]ms | bpm={r.MeanEmittedBpm:F1}/{r.MeanExpectedBpm:F1} | " +
                    $"|err|_mean={r.MeanAbsPhaseErrMs:F1}ms |err|_p95={r.P95AbsPhaseErrMs:F1}ms"
                );
            }
            Debug.Log("SYNC_VERIFY_PASS: All 6 Polar H10 sync stress-test profiles passed with 0 dropouts and 0 double-beats.");
        }

        private static SimResult RunProfile1_CleanResting()
        {
            var cfg = new SimConfig
            {
                Name = "1_Clean_Resting_65BPM_RSA",
                Mode = HeartRateManipulationMode.Real,
                BpmAtTime = _ => 65f,
                RsaAmplitudeMs = 35f,
                BaseBleTransportDelaySec = 0.020f,
                MaxJitterSec = 0.015f,
                Seed = 101
            };
            SimResult r = Simulate30Seconds(cfg);
            Assert(r.Dropouts == 0, $"{cfg.Name}: expected 0 dropouts, got {r.Dropouts}");
            Assert(r.DoubleBeats == 0, $"{cfg.Name}: expected 0 double beats, got {r.DoubleBeats}");
            Assert(r.MeanAbsPhaseErrMs < 35f, $"{cfg.Name}: expected mean |err| < 35 ms, got {r.MeanAbsPhaseErrMs:F1} ms");
            Assert(r.P95AbsPhaseErrMs < 75f, $"{cfg.Name}: expected p95 |err| < 75 ms, got {r.P95AbsPhaseErrMs:F1} ms");
            return r;
        }

        private static SimResult RunProfile2_DryStrapDropoutsAndGattSpikes()
        {
            // Mirrors P01_20261123_135600 Block 1: 63 BPM with 1-, 2-, and 3-beat ECG dropouts + GATT spikes
            var droppedBeats = new HashSet<int>
            {
                6, 7, 8,     // 3-beat dropout (~6-9 s)
                15, 16,      // 2-beat dropout (~14-16 s)
                23           // 1-beat dropout (~22 s)
            };
            var badGatt = new Dictionary<int, float>
            {
                { 6, 1874f },
                { 8, 2800f },
                { 15, 3153f },
                { 22, 1806f }
            };
            var cfg = new SimConfig
            {
                Name = "2_DryStrap_Dropouts_GattSpikes",
                Mode = HeartRateManipulationMode.Real,
                BpmAtTime = _ => 63f,
                RsaAmplitudeMs = 18f,
                BaseBleTransportDelaySec = 0.020f,
                MaxJitterSec = 0.020f,
                ZeroEcgBeatIndices = droppedBeats,
                CorruptedGattRrBySec = badGatt,
                Seed = 202
            };
            SimResult r = Simulate30Seconds(cfg);
            float nomMs = 60000f / 63f;
            Assert(r.Dropouts == 0, $"{cfg.Name}: expected 0 dropouts, got {r.Dropouts}");
            Assert(r.DoubleBeats == 0, $"{cfg.Name}: expected 0 double beats, got {r.DoubleBeats}");
            Assert(r.MinDtMs > 0.75f * nomMs, $"{cfg.Name}: minDt {r.MinDtMs:F1}ms <= 0.75*RR");
            Assert(r.MaxDtMs < 1.30f * nomMs, $"{cfg.Name}: maxDt {r.MaxDtMs:F1}ms >= 1.30*RR");
            Assert(r.PostRecoveryAbsErrMs < 50f, $"{cfg.Name}: post-recovery phase error {r.PostRecoveryAbsErrMs:F1}ms >= 50ms");
            return r;
        }

        private static SimResult RunProfile3_HrRamp()
        {
            var cfg = new SimConfig
            {
                Name = "3_HR_Ramp_60_to_95_to_65",
                Mode = HeartRateManipulationMode.Real,
                BpmAtTime = t =>
                {
                    if (t < 10.0) return 60f + (float)(t / 10.0) * 35f;
                    if (t < 20.0) return 95f - (float)((t - 10.0) / 10.0) * 30f;
                    return 65f;
                },
                RsaAmplitudeMs = 15f,
                BaseBleTransportDelaySec = 0.020f,
                MaxJitterSec = 0.015f,
                Seed = 303
            };
            SimResult r = Simulate30Seconds(cfg);
            Assert(r.Dropouts == 0, $"{cfg.Name}: expected 0 dropouts, got {r.Dropouts}");
            Assert(r.DoubleBeats == 0, $"{cfg.Name}: expected 0 double beats, got {r.DoubleBeats}");
            Assert(Mathf.Abs(r.MeanEmittedBpm - r.MeanExpectedBpm) <= 3.0f,
                $"{cfg.Name}: mean emitted BPM {r.MeanEmittedBpm:F1} deviates >3 BPM from {r.MeanExpectedBpm:F1}");
            return r;
        }

        private static SimResult RunProfile4_HeavyBleJitterAndPacketLoss()
        {
            var cfg = new SimConfig
            {
                Name = "4_Heavy_BLE_Jitter_PacketLoss",
                Mode = HeartRateManipulationMode.Real,
                BpmAtTime = _ => 70f,
                RsaAmplitudeMs = 20f,
                BaseBleTransportDelaySec = 0.010f,
                MaxJitterSec = 0.220f,
                DropEcgFrameIndices = new[] { 14, 34 },
                Seed = 404
            };
            SimResult r = Simulate30Seconds(cfg);
            Assert(r.Dropouts == 0, $"{cfg.Name}: expected 0 dropouts, got {r.Dropouts}");
            Assert(r.DoubleBeats == 0, $"{cfg.Name}: expected 0 double beats, got {r.DoubleBeats}");
            Assert(r.MeanAbsPhaseErrMs < 55f, $"{cfg.Name}: expected mean |err| < 55 ms, got {r.MeanAbsPhaseErrMs:F1} ms");
            return r;
        }

        private static SimResult RunProfile5_FasterPlus20WithGattArtifact()
        {
            var badGatt = new Dictionary<int, float> { { 10, 1850f }, { 18, 1890f } };
            var cfg = new SimConfig
            {
                Name = "5_Faster_Plus20_With_GattArtifact",
                Mode = HeartRateManipulationMode.Faster,
                BpmAtTime = _ => 65f,
                RsaAmplitudeMs = 15f,
                BaseBleTransportDelaySec = 0.020f,
                MaxJitterSec = 0.020f,
                CorruptedGattRrBySec = badGatt,
                Seed = 505
            };
            SimResult r = Simulate30Seconds(cfg);
            Assert(r.Dropouts == 0, $"{cfg.Name}: expected 0 dropouts, got {r.Dropouts}");
            Assert(r.DoubleBeats == 0, $"{cfg.Name}: expected 0 double beats, got {r.DoubleBeats}");
            Assert(r.MeanEmittedBpm >= 75f && r.MeanEmittedBpm <= 81f,
                $"{cfg.Name}: expected Faster(+20%) BPM in [75, 81], got {r.MeanEmittedBpm:F1}");
            return r;
        }

        private static SimResult RunProfile6_FasterPauseResumeNoBurst()
        {
            var cfg = new SimConfig
            {
                Name = "6_Faster_PauseResume_NoBurst",
                Mode = HeartRateManipulationMode.Faster,
                BpmAtTime = _ => 70f,
                RsaAmplitudeMs = 15f,
                BaseBleTransportDelaySec = 0.020f,
                MaxJitterSec = 0.020f,
                PauseAtSec = 12.0,
                PauseDurationSec = 5.0,
                Seed = 606
            };
            SimResult r = Simulate30Seconds(cfg);
            float expectedIntervalMs = 60000f / (70f * 1.20f);
            Assert(r.EmittedBeats >= 20, $"{cfg.Name}: expected >= 20 active beats around pause, got {r.EmittedBeats}");
            Assert(r.Dropouts == 0, $"{cfg.Name}: expected 0 dropouts, got {r.Dropouts}");
            Assert(r.DoubleBeats == 0, $"{cfg.Name}: expected 0 double beats after resume, got {r.DoubleBeats}");
            Assert(r.MinDtMs >= 0.72f * expectedIntervalMs,
                $"{cfg.Name}: minDt {r.MinDtMs:F1}ms < 0.72*{expectedIntervalMs:F1}ms (burst detected)");
            return r;
        }

        private struct ScheduledPacket
        {
            public double DeliverTime;
            public PolarHeartRatePacket Packet;
        }

        private static SimResult Simulate30Seconds(SimConfig cfg)
        {
            const double durationSec = 30.0;
            const double sampleRate = 130.0;
            const int chunkSamples = 73;
            const double frameStep = 1.0 / 60.0;

            System.Random rng = new System.Random(cfg.Seed);

            // 1. Pre-generate ground-truth R-peaks over [0..30.5 s]
            var allBeatTimes = new List<double>();
            var activeEcgBeatTimes = new List<double>();
            double nextBeat = 0.35;
            int beatIdx = 0;
            while (nextBeat < durationSec + 0.5)
            {
                allBeatTimes.Add(nextBeat);
                if (cfg.ZeroEcgBeatIndices == null || !cfg.ZeroEcgBeatIndices.Contains(beatIdx))
                {
                    activeEcgBeatTimes.Add(nextBeat);
                }

                float bpm = cfg.BpmAtTime(nextBeat);
                double baseRr = 60.0 / bpm;
                double rsa = (cfg.RsaAmplitudeMs / 1000.0) * Math.Sin(nextBeat * 1.35);
                nextBeat += Math.Clamp(baseRr + rsa, 0.35, 1.50);
                beatIdx++;
            }

            // 2. Build 73-sample BLE ECG packets & 1 Hz GATT HR packets
            var droppedFrames = new HashSet<int>(cfg.DropEcgFrameIndices ?? Array.Empty<int>());
            var packetSchedule = new List<ScheduledPacket>();
            int totalSamples = (int)Math.Ceiling(durationSec * sampleRate);
            int seq = 0;
            int frameIdx = 0;

            for (int s0 = 0; s0 < totalSamples; s0 += chunkSamples)
            {
                int count = Math.Min(chunkSamples, totalSamples - s0);
                int[] uv = new int[count];
                for (int i = 0; i < count; i++)
                {
                    double tSample = (s0 + i) / sampleRate;
                    uv[i] = EvaluateSyntheticEcgUv(tSample, activeEcgBeatTimes);
                }

                if (!droppedFrames.Contains(frameIdx))
                {
                    double lastSampleTime = (s0 + count - 1) / sampleRate;
                    double jitter = rng.NextDouble() * cfg.MaxJitterSec;
                    double deliver = lastSampleTime + cfg.BaseBleTransportDelaySec + jitter;
                    double avgChunkTime = (s0 + count * 0.5) / sampleRate;
                    int bpm = Mathf.RoundToInt(cfg.BpmAtTime(avgChunkTime));

                    packetSchedule.Add(new ScheduledPacket
                    {
                        DeliverTime = deliver,
                        Packet = new PolarHeartRatePacket
                        {
                            seq = ++seq,
                            packet_type = "ecg",
                            timestamp = deliver,
                            bpm = bpm,
                            rr_ms = Array.Empty<float>(),
                            latest_rr_ms = 0f,
                            battery_pct = 90,
                            contact = true,
                            ecg_active = true,
                            r_peak = false,
                            ecg_uv = uv,
                            simulated = false
                        }
                    });
                }
                frameIdx++;
            }

            int lastCompletedBeat = 0;
            for (int sec = 1; sec <= (int)durationSec; sec++)
            {
                var rrList = new List<float>();
                if (cfg.CorruptedGattRrBySec != null && cfg.CorruptedGattRrBySec.TryGetValue(sec, out float badRr))
                {
                    rrList.Add(badRr);
                    while (lastCompletedBeat + 1 < allBeatTimes.Count && allBeatTimes[lastCompletedBeat + 1] <= sec)
                    {
                        lastCompletedBeat++;
                    }
                }
                else
                {
                    while (lastCompletedBeat + 1 < allBeatTimes.Count && allBeatTimes[lastCompletedBeat + 1] <= sec)
                    {
                        float rrMs = (float)((allBeatTimes[lastCompletedBeat + 1] - allBeatTimes[lastCompletedBeat]) * 1000.0);
                        rrList.Add(rrMs);
                        lastCompletedBeat++;
                    }
                }

                float latestRr = rrList.Count > 0 ? rrList[rrList.Count - 1] : (60000f / cfg.BpmAtTime(sec));
                int bpm = Mathf.RoundToInt(cfg.BpmAtTime(sec));
                packetSchedule.Add(new ScheduledPacket
                {
                    DeliverTime = sec + 0.012,
                    Packet = new PolarHeartRatePacket
                    {
                        seq = ++seq,
                        packet_type = "hr",
                        timestamp = sec + 0.012,
                        bpm = bpm,
                        rr_ms = rrList.ToArray(),
                        latest_rr_ms = latestRr,
                        battery_pct = 90,
                        contact = true,
                        ecg_active = true,
                        r_peak = false,
                        ecg_uv = Array.Empty<int>(),
                        simulated = false
                    }
                });
            }

            packetSchedule.Sort((a, b) => a.DeliverTime.CompareTo(b.DeliverTime));

            // 3. Drive PolarUDPReceiver deterministically frame-by-frame
            GameObject go = new GameObject("PolarSyncVerifier_Temp");
            PolarUDPReceiver receiver = go.AddComponent<PolarUDPReceiver>();
            receiver.manipulationMode = cfg.Mode;
            receiver.manipulationPercentage = 0.20f;
            receiver.beatLockedInRealMode = true;
            receiver.predictiveRealMode = true;
            receiver.predictionLeadMs = 25f;

            var emittedTimes = new List<double>();
            double currentNow = 0.0;
            receiver.OnHeartbeatTriggered.AddListener(_ => emittedTimes.Add(currentNow));

            try
            {
                int pktCursor = 0;
                bool pauseApplied = false;
                for (double t = 0.0; t <= durationSec; t += frameStep)
                {
                    double stepDt = frameStep;
                    if (cfg.PauseDurationSec > 0.0 && !pauseApplied && t >= cfg.PauseAtSec)
                    {
                        pauseApplied = true;
                        t += cfg.PauseDurationSec;
                        stepDt = cfg.PauseDurationSec;
                    }

                    currentNow = t;
                    while (pktCursor < packetSchedule.Count && packetSchedule[pktCursor].DeliverTime <= t)
                    {
                        ScheduledPacket sp = packetSchedule[pktCursor++];
                        receiver.ProcessTestPacket(sp.Packet, sp.DeliverTime, t);
                    }
                    receiver.StepTestScheduler(t, (float)stepDt);
                }
            }
            finally
            {
                receiver.StopReceiver();
                UnityEngine.Object.DestroyImmediate(go);
            }

            // 4. Analyze emitted intervals and phase error after warm-up (t >= 2.0 s)
            var stableEmitted = new List<double>();
            for (int i = 0; i < emittedTimes.Count; i++)
            {
                if (emittedTimes[i] >= 2.0) stableEmitted.Add(emittedTimes[i]);
            }

            int dropouts = 0;
            int doubles = 0;
            float minDtMs = float.MaxValue;
            float maxDtMs = 0f;
            var dts = new List<double>();
            double modeMult = cfg.Mode == HeartRateManipulationMode.Faster ? 1.20 : 1.0;

            for (int i = 1; i < stableEmitted.Count; i++)
            {
                double dt = stableEmitted[i] - stableEmitted[i - 1];
                bool spansPause = cfg.PauseDurationSec > 0.0 &&
                    stableEmitted[i - 1] <= cfg.PauseAtSec + 0.05 &&
                    stableEmitted[i] >= cfg.PauseAtSec + cfg.PauseDurationSec - 0.05;
                if (spansPause)
                {
                    continue;
                }

                dts.Add(dt);
                float dtMs = (float)(dt * 1000.0);
                if (dtMs < minDtMs) minDtMs = dtMs;
                if (dtMs > maxDtMs) maxDtMs = dtMs;

                double midT = 0.5 * (stableEmitted[i] + stableEmitted[i - 1]);
                double expectedRr = (60.0 / cfg.BpmAtTime(midT)) / modeMult;
                if (dt > 1.32 * expectedRr) dropouts++;
                if (dt < 0.72 * expectedRr) doubles++;
            }

            double sumDt = 0.0;
            for (int i = 0; i < dts.Count; i++) sumDt += dts[i];
            float meanEmittedBpm = dts.Count > 0 ? (float)(60.0 / (sumDt / dts.Count)) : 0f;

            double trueBpmIntegral = 0.0;
            int trueBpmCount = 0;
            for (double t = 2.0; t <= durationSec; t += 0.25)
            {
                trueBpmIntegral += cfg.BpmAtTime(t) * modeMult;
                trueBpmCount++;
            }
            float meanExpectedBpm = trueBpmCount > 0 ? (float)(trueBpmIntegral / trueBpmCount) : 0f;

            var absErrsMs = new List<float>();
            var postRecoveryErrsMs = new List<float>();
            if (cfg.Mode == HeartRateManipulationMode.Real)
            {
                for (int i = 0; i < stableEmitted.Count; i++)
                {
                    double eb = stableEmitted[i];
                    if (eb < 3.0) continue;
                    double bestAbs = double.MaxValue;
                    for (int p = 0; p < activeEcgBeatTimes.Count; p++)
                    {
                        double diff = Math.Abs(eb - activeEcgBeatTimes[p]);
                        if (diff < bestAbs) bestAbs = diff;
                    }
                    double localRr = 60.0 / cfg.BpmAtTime(eb);
                    if (bestAbs <= 0.45 * localRr)
                    {
                        float errMs = (float)(bestAbs * 1000.0);
                        absErrsMs.Add(errMs);
                        if (eb >= 25.0) postRecoveryErrsMs.Add(errMs);
                    }
                }
            }

            float meanAbsErr = 0f;
            float p95AbsErr = 0f;
            if (absErrsMs.Count > 0)
            {
                absErrsMs.Sort();
                float s = 0f;
                for (int i = 0; i < absErrsMs.Count; i++) s += absErrsMs[i];
                meanAbsErr = s / absErrsMs.Count;
                int p95Idx = Mathf.Clamp(Mathf.FloorToInt(absErrsMs.Count * 0.95f), 0, absErrsMs.Count - 1);
                p95AbsErr = absErrsMs[p95Idx];
            }

            float postRecMean = 0f;
            if (postRecoveryErrsMs.Count > 0)
            {
                float s = 0f;
                for (int i = 0; i < postRecoveryErrsMs.Count; i++) s += postRecoveryErrsMs[i];
                postRecMean = s / postRecoveryErrsMs.Count;
            }

            return new SimResult
            {
                Name = cfg.Name,
                EmittedBeats = stableEmitted.Count,
                Dropouts = dropouts,
                DoubleBeats = doubles,
                MinDtMs = minDtMs == float.MaxValue ? 0f : minDtMs,
                MaxDtMs = maxDtMs,
                MeanEmittedBpm = meanEmittedBpm,
                MeanExpectedBpm = meanExpectedBpm,
                MeanAbsPhaseErrMs = meanAbsErr,
                P95AbsPhaseErrMs = p95AbsErr,
                PostRecoveryAbsErrMs = postRecMean
            };
        }

        private static int EvaluateSyntheticEcgUv(double t, List<double> beatTimes)
        {
            double uv = 22.0 * Math.Sin(t * 1.4); // subtle respiratory baseline wander
            for (int i = 0; i < beatTimes.Count; i++)
            {
                double dt = t - beatTimes[i];
                if (dt < -0.10 || dt > 0.36) continue;

                // Q dip, sharp R peak (+1150 uV), S dip, slow T wave (+140 uV)
                uv += -180.0 * Math.Exp(-Math.Pow((dt + 0.022) / 0.008, 2.0));
                uv += 1150.0 * Math.Exp(-Math.Pow(dt / 0.010, 2.0));
                uv += -340.0 * Math.Exp(-Math.Pow((dt - 0.024) / 0.010, 2.0));
                uv += 140.0 * Math.Exp(-Math.Pow((dt - 0.210) / 0.048, 2.0));
            }
            return (int)Math.Round(uv);
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond)
            {
                throw new Exception("[PolarSyncVerifier FAIL] " + msg);
            }
        }
    }
}
