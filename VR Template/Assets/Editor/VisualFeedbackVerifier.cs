using System;
using System.IO;
using System.Reflection;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VRHeartbeatStudy.Editor
{
    /// <summary>
    /// Deterministic verifier and GPU screenshot suite for the peripheral vascular
    /// heartbeat vignette (Visual modality) and VisualTestRun_Quick end-to-end flow.
    /// </summary>
    public static class VisualFeedbackVerifier
    {
        private const string ScenePath = "Assets/Scenes/ForestClearingStudy.unity";

        public static void VerifyVisualVignetteEndToEnd()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            StudySessionManager session = UnityEngine.Object.FindFirstObjectByType<StudySessionManager>();
            StudyEnvironmentRig rig = UnityEngine.Object.FindFirstObjectByType<StudyEnvironmentRig>();
            InVRQuestionnaireDisplay board = UnityEngine.Object.FindFirstObjectByType<InVRQuestionnaireDisplay>();
            HeartbeatFeedbackController feedback = UnityEngine.Object.FindFirstObjectByType<HeartbeatFeedbackController>();
            StudyDataLogger logger = UnityEngine.Object.FindFirstObjectByType<StudyDataLogger>();
            PeripheralHeartbeatVignette vignette = UnityEngine.Object.FindFirstObjectByType<PeripheralHeartbeatVignette>(FindObjectsInactive.Include);

            Assert(session != null, "StudySessionManager missing.");
            Assert(rig != null, "StudyEnvironmentRig missing.");
            Assert(board != null, "InVRQuestionnaireDisplay missing.");
            Assert(feedback != null, "HeartbeatFeedbackController missing.");
            Assert(logger != null, "StudyDataLogger missing.");
            Assert(vignette != null, "PeripheralHeartbeatVignette missing.");
            Assert(feedback.peripheralVignette == vignette, "HeartbeatFeedbackController.peripheralVignette not wired.");
            Assert(GameObject.Find("VisualHeartbeatHUD") == null, "Legacy floating VisualHeartbeatHUD heart icon must not exist.");

            MeshFilter mf = vignette.GetComponent<MeshFilter>();
            MeshRenderer mr = vignette.GetComponent<MeshRenderer>();
            Assert(mf != null && mf.sharedMesh != null, "Vignette MeshFilter/mesh missing.");
            Assert(mf.sharedMesh.bounds.size.x >= 50f, $"Vignette mesh bounds too small ({mf.sharedMesh.bounds.size}); risk of frustum culling.");
            Assert(mr != null && mr.sharedMaterial != null, "Vignette MeshRenderer/material missing.");
            Assert(mr.sharedMaterial.shader.name == "Custom/VRStudy/PeripheralHeartbeatVignette",
                $"Unexpected vignette shader: {mr.sharedMaterial.shader.name}");

            // Verify strictly unimodal single-pulse envelope across 60, 75, 100, 130 BPM
            float[] bpms = { 60f, 75f, 100f, 130f };
            foreach (float bpm in bpms)
            {
                float rr = 60f / bpm;
                float pulseDur = PeripheralHeartbeatVignette.ComputePulseDurationSec(bpm);

                float startVal = PeripheralHeartbeatVignette.EvaluateArterialPulseEnvelope(0f, bpm, out _);
                Assert(startVal <= 0.01f, $"At {bpm} BPM expected smooth start near 0 at t=0, got {startVal:F3}.");

                float peakVal = 0f;
                float peakT = 0f;
                const int steps = 200;
                for (int s = 0; s <= steps; s++)
                {
                    float t = (s / (float)steps) * pulseDur;
                    float v = PeripheralHeartbeatVignette.EvaluateArterialPulseEnvelope(t, bpm, out float wave);
                    Assert(!float.IsNaN(v) && !float.IsInfinity(v) && v >= 0f && v <= 1f, "Envelope returned invalid float.");
                    Assert(!float.IsNaN(wave) && wave >= 0f && wave <= 1f, "SystolicWave returned invalid float.");
                    if (v > peakVal)
                    {
                        peakVal = v;
                        peakT = t;
                    }
                }
                Assert(peakVal >= 0.96f, $"At {bpm} BPM expected single smooth peak >= 0.96, got {peakVal:F3}.");
                Assert(peakT >= 0.18f * pulseDur && peakT <= 0.28f * pulseDur,
                    $"At {bpm} BPM expected peak near 0.22 * pulseDur ({pulseDur:F3}s), got {peakT:F3}s.");

                // Strictly monotonically non-increasing after peak (zero secondary bounce / blinking)
                float prev = peakVal;
                for (float t = peakT + 0.002f; t <= pulseDur + 0.02f; t += 0.003f)
                {
                    float v = PeripheralHeartbeatVignette.EvaluateArterialPulseEnvelope(t, bpm, out _);
                    Assert(v <= prev + 1e-4f,
                        $"At {bpm} BPM expected strictly unimodal decay after peak (t={t:F3}s: {v:F4} > {prev:F4}).");
                    prev = v;
                }

                float midDecay = PeripheralHeartbeatVignette.EvaluateArterialPulseEnvelope(0.45f * pulseDur, bpm, out _);
                Assert(midDecay >= 0.40f,
                    $"At {bpm} BPM expected sustained pulse at 45% duration (>= 0.40), got {midDecay:F3}.");

                float tail = PeripheralHeartbeatVignette.EvaluateArterialPulseEnvelope(0.85f * rr, bpm, out _);
                Assert(tail <= 0.01f, $"At {bpm} BPM expected clean return to 0 before next beat, got {tail:F3}.");
            }

            string verifyRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "StudyData", "_verify_visual_tmp"));
            if (Directory.Exists(verifyRoot)) Directory.Delete(verifyRoot, recursive: true);
            Directory.CreateDirectory(verifyRoot);
            logger.overrideRootDirectory = verifyRoot;

            try
            {
                InvokeLifecycle(vignette, "Awake");
                InvokeLifecycle(board, "Awake");
                InvokeLifecycle(feedback, "Awake");
                InvokeLifecycle(session, "Awake");
                InvokeLifecycle(feedback, "OnEnable");
                InvokeLifecycle(session, "OnEnable");
                InvokeLifecycle(session, "Start");

                Assert(!vignette.IsEffectVisible, "Vignette must be hidden during Idle_Setup.");

                session.SelectRunMode(StudyRunMode.VisualTestRun_Quick);
                session.StartParticipantSession("TEST_VIS_01", 0);
                string sessionDir = logger.ActiveSessionDirectory;
                Assert(session.PlannedTrialCount == 2, $"Expected 2 planned Visual blocks, got {session.PlannedTrialCount}.");

                // Block 1: Vis_Real
                session.StartCurrentTrial();
                Assert(session.CurrentState == SessionState.Running_Baseline, "Expected Running_Baseline in Block 1.");
                Assert(!vignette.IsTargetActive, "Vignette must stay inactive during Baseline.");
                FeedSyntheticRrBatch(logger, 857.1f, 70, 10);
                session.FinishCurrentPhaseEarly();

                Assert(session.CurrentState == SessionState.Running_Feedback, "Expected Running_Feedback in Block 1.");
                Assert(feedback.activeModality == FeedbackModality.Visual, $"Expected Visual modality, got {feedback.activeModality}.");
                Assert(vignette.IsTargetActive && vignette.gameObject.activeSelf, "Vignette must activate on Visual feedback.");

                FeedSyntheticRrBatch(logger, 857.1f, 70, 15);
                for (int b = 0; b < 4; b++) feedback.OnHeartbeat(70f);
                Assert(vignette.IsTargetActive && Mathf.Approximately(vignette.LastBeatBpm, 70f),
                    "Vignette must be active and track LastBeatBpm on TriggerBeat.");
                vignette.SetPulseForPreview(0.135f, 70f, 1f);
                Assert(vignette.CurrentPulseAmount > 0.90f, $"Expected peak pulse > 0.90 at 0.135s, got {vignette.CurrentPulseAmount:F3}.");
                session.FinishCurrentPhaseEarly();

                Assert(session.CurrentState == SessionState.Questionnaire_Washout, "Expected Questionnaire_Washout.");
                Assert(!vignette.IsTargetActive, "Vignette must deactivate on Survey.");

                board.SetDraftForTesting(new StudyDataLogger.SubjectiveTrialResponse
                {
                    matchedRealHeartbeat = true,
                    perceivedHrBpm = 70,
                    samValence = 7,
                    samArousal = 4,
                    fmsSickness = 0,
                    notes = "Vis block 1"
                });
                session.SubmitQuestionnaireResponse(session.GetDraftResponse());

                // Block 2: Vis_Fast + pause/resume check
                session.StartCurrentTrial();
                FeedSyntheticRrBatch(logger, 857.1f, 70, 8);
                session.FinishCurrentPhaseEarly();
                Assert(feedback.activeModality == FeedbackModality.Visual && feedback.activeSpeed == FeedbackSpeed.Faster_Plus20,
                    "Expected Vis_Fast in Block 2.");
                Assert(vignette.IsTargetActive, "Vignette must be active in Block 2 feedback.");

                session.RequestSafeExit();
                Assert(!vignette.IsTargetActive, "Vignette must deactivate while ExitConfirm is open.");
                session.CancelSafeExit();
                Assert(vignette.IsTargetActive, "Vignette must re-activate after cancelling ExitConfirm.");

                FeedSyntheticRrBatch(logger, 857.1f, 70, 15);
                for (int b = 0; b < 5; b++) feedback.OnHeartbeat(84f);
                session.FinishCurrentPhaseEarly();

                board.SetDraftForTesting(new StudyDataLogger.SubjectiveTrialResponse
                {
                    matchedRealHeartbeat = false,
                    perceivedHrBpm = 82,
                    samValence = 6,
                    samArousal = 5,
                    fmsSickness = 1,
                    notes = "Vis block 2"
                });
                session.SubmitQuestionnaireResponse(session.GetDraftResponse());

                Assert(session.CurrentState == SessionState.Session_Completed, $"Expected Session_Completed, got {session.CurrentState}.");
                Assert(!vignette.IsTargetActive, "Vignette must be off on completion.");

                string epochsCsv = File.ReadAllText(Path.Combine(sessionDir, "epochs_anova.csv"));
                Assert(epochsCsv.Contains(",Visual,"), "Expected Visual modality logged in epochs_anova.csv.");
                string eventsCsv = File.ReadAllText(Path.Combine(sessionDir, "feedback_events.csv"));
                Assert(eventsCsv.Contains(",Visual,"), "Expected Visual beat events logged in feedback_events.csv.");

                Debug.Log("VISUAL_VERIFY_PASS: PeripheralHeartbeatVignette envelope, central clear FOV, VisualTestRun_Quick, and logging verified.");
            }
            finally
            {
                InvokeLifecycle(session, "OnDisable");
                InvokeLifecycle(feedback, "OnDisable");
                InvokeLifecycle(logger, "OnDisable");
                InvokeLifecycle(board, "OnDestroy");
                logger.overrideRootDirectory = string.Empty;
                if (Directory.Exists(verifyRoot)) Directory.Delete(verifyRoot, recursive: true);
            }
        }

        public static void CaptureVisualVignetteScreenshots()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            StudyEnvironmentRig rig = UnityEngine.Object.FindFirstObjectByType<StudyEnvironmentRig>();
            InVRQuestionnaireDisplay board = UnityEngine.Object.FindFirstObjectByType<InVRQuestionnaireDisplay>();
            PeripheralHeartbeatVignette vignette = UnityEngine.Object.FindFirstObjectByType<PeripheralHeartbeatVignette>(FindObjectsInactive.Include);
            Assert(rig != null && rig.headCamera != null, "Rig/headCamera missing.");
            Assert(vignette != null, "PeripheralHeartbeatVignette missing.");

            board?.Hide();
            rig.RecenterView();

            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Screenshots", "visual_vignette_verify"));
            Directory.CreateDirectory(outDir);

            const int w = 1280;
            const int h = 720;

            vignette.ApplyIntensityPreset(VisualPulseIntensityPreset.Balanced);

            vignette.SetActiveImmediate(false);
            Texture2D texBase = RenderCameraToTexture(rig.headCamera, w, h);
            SavePng(texBase, Path.Combine(outDir, "01_baseline_clean.png"));

            vignette.SetPulseForPreview(elapsedSec: 0.135f, bpm: 70f, visibility: 1f);
            Texture2D texPeak = RenderCameraToTexture(rig.headCamera, w, h);
            SavePng(texPeak, Path.Combine(outDir, "02_visual_pulse_peak.png"));

            vignette.SetPulseForPreview(elapsedSec: 0.340f, bpm: 70f, visibility: 1f);
            Texture2D texDecay = RenderCameraToTexture(rig.headCamera, w, h);
            SavePng(texDecay, Path.Combine(outDir, "03_visual_pulse_decay.png"));

            vignette.SetPulseForPreview(elapsedSec: 0.720f, bpm: 70f, visibility: 1f);
            Texture2D texRest = RenderCameraToTexture(rig.headCamera, w, h);
            SavePng(texRest, Path.Combine(outDir, "04_visual_diastole_rest.png"));

            // Side-view panning shot of denser clearing forest
            vignette.SetActiveImmediate(false);
            rig.SetDesktopViewAngles(-45f, 4f);
            Texture2D texPan = RenderCameraToTexture(rig.headCamera, w, h);
            SavePng(texPan, Path.Combine(outDir, "05_clearing_pan_left.png"));
            rig.RecenterView();

            // Verify central 40% FOV is 100% unobstructed and outer corners show clear warm crimson pulse
            Color[] basePx = texBase.GetPixels();
            Color[] s1Px = texPeak.GetPixels();

            double centerDiffSum = 0.0;
            int centerCount = 0;
            double edgeRedShiftSum = 0.0;
            int edgeCount = 0;

            for (int y = 0; y < h; y++)
            {
                float ny = Mathf.Abs((y + 0.5f) / h * 2f - 1f);
                for (int x = 0; x < w; x++)
                {
                    float nx = Mathf.Abs((x + 0.5f) / w * 2f - 1f);
                    Color cb = basePx[y * w + x];
                    Color cs = s1Px[y * w + x];

                    if (nx <= 0.40f && ny <= 0.40f)
                    {
                        centerDiffSum += Mathf.Abs(cs.r - cb.r) + Mathf.Abs(cs.g - cb.g) + Mathf.Abs(cs.b - cb.b);
                        centerCount++;
                    }
                    else if (nx >= 0.88f || ny >= 0.88f)
                    {
                        // Crimson vignette shifts (R - G) upward relative to baseline
                        float baseWarmth = cb.r - cb.g;
                        float s1Warmth = cs.r - cs.g;
                        edgeRedShiftSum += (s1Warmth - baseWarmth);
                        edgeCount++;
                    }
                }
            }

            double meanCenterDiff = centerDiffSum / (centerCount * 3.0);
            double meanEdgeWarmthShift = edgeRedShiftSum / edgeCount;
            Debug.Log($"[VisualFeedbackVerifier] S1 Screenshot Pixel Audit: centerMeanAbsDiff={meanCenterDiff:F5}, outerWarmthShift={meanEdgeWarmthShift:F4}");

            Assert(meanCenterDiff < 0.002, $"Central 40% FOV must remain unobstructed (diff={meanCenterDiff:F5} >= 0.002).");
            Assert(meanEdgeWarmthShift > 0.025, $"Outer periphery must show visible crimson pulse shift (shift={meanEdgeWarmthShift:F4} <= 0.025).");

            UnityEngine.Object.DestroyImmediate(texBase);
            UnityEngine.Object.DestroyImmediate(texPeak);
            UnityEngine.Object.DestroyImmediate(texDecay);
            UnityEngine.Object.DestroyImmediate(texRest);
            UnityEngine.Object.DestroyImmediate(texPan);

            Debug.Log($"VISUAL_SCREENSHOT_PASS: Rendered 5 screenshots to {outDir} and verified unobstructed center + peripheral pulse.");
        }

        public static void VerifyEnvironmentPerformanceBudget()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            Light[] lights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
            Assert(lights.Length == 1, $"Expected exactly 1 directional Light for Quest 3S perf, got {lights.Length}.");

            GameObject treesRoot = GameObject.Find("ForestEnvironment/Trees");
            Assert(treesRoot != null, "ForestEnvironment/Trees missing.");
            int treeCount = treesRoot.transform.childCount;
            Assert(treeCount >= 260, $"Expected >= 260 trees for lush clearing horizon, got {treeCount}.");

            // Ensure FutureTask_GazeZone forward corridor (0..22 m, +/- 38 deg) has zero trees
            for (int i = 0; i < treeCount; i++)
            {
                Vector3 pos = treesRoot.transform.GetChild(i).position;
                float r = Mathf.Sqrt(pos.x * pos.x + pos.z * pos.z);
                if (pos.z > 0f && r < 22.0f)
                {
                    float halfAngle = Mathf.Abs(Mathf.Atan2(pos.x, pos.z)) * Mathf.Rad2Deg;
                    Assert(halfAngle > 38f, $"Tree '{treesRoot.transform.GetChild(i).name}' intrudes into forward gaze corridor at ({pos.x:F1}, {pos.z:F1}).");
                }
            }

            long totalTris = 0;
            int shadowCasters = 0;
            MeshFilter[] filters = UnityEngine.Object.FindObjectsByType<MeshFilter>(FindObjectsSortMode.None);
            foreach (MeshFilter mf in filters)
            {
                if (mf.sharedMesh == null) continue;
                MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || !mr.enabled) continue;
                totalTris += mf.sharedMesh.triangles.Length / 3;
                if (mr.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off)
                {
                    shadowCasters++;
                }
            }

            Assert(totalTris < 320000, $"Total scene triangles {totalTris} exceeds Quest 3S budget (320,000).");
            Assert(shadowCasters <= 190, $"Shadow-casting MeshRenderers {shadowCasters} exceeds Quest 3S budget (190).");

            // Verify GPU instancing enabled on key tree/foliage/rock materials
            string[] instancedMats =
            {
                "Assets/Environment/Materials/BirchBarkMat.mat",
                "Assets/Environment/Materials/PineBarkMat.mat",
                "Assets/Environment/Materials/BirchLeavesMat.mat",
                "Assets/Environment/Materials/OakLeavesMat.mat",
                "Assets/Environment/Materials/PineBoughsMat.mat",
                "Assets/Environment/Materials/MossyRockMat.mat",
                "Assets/Environment/Materials/MeadowGrassMat.mat"
            };
            foreach (string mp in instancedMats)
            {
                Material m = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(mp);
                Assert(m != null && m.enableInstancing, $"Material {mp} missing or GPU Instancing disabled.");
            }

            Debug.Log($"ENV_PERF_VERIFY_PASS: trees={treeCount}, totalTris={totalTris}, shadowCasters={shadowCasters}, lights={lights.Length}.");
        }

        private static Texture2D RenderCameraToTexture(Camera cam, int w, int h)
        {
            RenderTexture rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            RenderTexture prevActive = RenderTexture.active;
            RenderTexture prevTarget = cam.targetTexture;

            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;

            Texture2D tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();

            cam.targetTexture = prevTarget;
            RenderTexture.active = prevActive;
            UnityEngine.Object.DestroyImmediate(rt);
            return tex;
        }

        private static void SavePng(Texture2D tex, string path)
        {
            File.WriteAllBytes(path, tex.EncodeToPNG());
        }

        private static void FeedSyntheticRrBatch(StudyDataLogger logger, float nominalRrMs, int bpm, int count)
        {
            for (int i = 0; i < count; i++)
            {
                float rr = nominalRrMs + ((i % 2 == 0) ? 12f : -12f);
                logger.RecordSyntheticRRInterval(rr, bpm);
            }
        }

        private static void InvokeLifecycle(object target, string methodName)
        {
            if (target == null) return;
            MethodInfo mi = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (mi != null) mi.Invoke(target, null);
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("[VisualFeedbackVerifier FAIL] " + msg);
        }
    }
}
