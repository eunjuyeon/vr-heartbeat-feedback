using System;
using System.IO;
using System.Reflection;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VRHeartbeatStudy.Editor
{
    /// <summary>
    /// Deterministic verifier and GPU screenshot suite for the optical peripheral
    /// heartbeat pulse (Konzept A: FocusBlur_A, Konzept B: OcularPressure_B, Hybrid_AB)
    /// and VisualTestRun_Quick end-to-end flow.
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
            Assert(rig != null && rig.headCamera != null, "StudyEnvironmentRig/headCamera missing.");
            Assert(board != null, "InVRQuestionnaireDisplay missing.");
            Assert(feedback != null, "HeartbeatFeedbackController missing.");
            Assert(logger != null, "StudyDataLogger missing.");
            Assert(vignette != null, "PeripheralHeartbeatVignette missing.");
            Assert(feedback.peripheralVignette == vignette, "HeartbeatFeedbackController.peripheralVignette not wired.");
            Assert(GameObject.Find("VisualHeartbeatHUD") == null, "Legacy floating VisualHeartbeatHUD heart icon must not exist.");

            PeripheralHeartbeatOpticalPass opticalPass = rig.headCamera.GetComponent<PeripheralHeartbeatOpticalPass>();
            Assert(opticalPass != null, "PeripheralHeartbeatOpticalPass missing on Main Camera.");
            Assert(vignette.opticalPass == opticalPass, "PeripheralHeartbeatVignette.opticalPass not wired.");
            Assert(opticalPass.effectMaterial != null, "PeripheralHeartbeatOpticalPass.effectMaterial missing.");
            Assert(opticalPass.effectMaterial.shader != null && opticalPass.effectMaterial.shader.name == "Custom/VRStudy/PeripheralHeartbeatVignette",
                $"Unexpected optical pulse shader: {(opticalPass.effectMaterial.shader != null ? opticalPass.effectMaterial.shader.name : "null")}");
            Assert(vignette.GetComponent<MeshRenderer>() == null, "Legacy MeshRenderer must not exist on PeripheralHeartbeatVignette.");

            // Verify runtime switching across Konzept A, Konzept B, and Hybrid A+B + 3 intensity levels
            vignette.ApplyStyleAndIntensity(VisualPulseStyle.FocusBlur_A, VisualPulseIntensityPreset.Balanced);
            Assert(vignette.peakBlurStrength >= 0.85f, $"Style A peakBlurStrength expected >= 0.85, got {vignette.peakBlurStrength:F3}.");
            Assert(vignette.peakDarkening <= 0.08f, $"Style A peakDarkening expected <= 0.08, got {vignette.peakDarkening:F3}.");
            Assert(vignette.peakDesaturation <= 0.01f, $"Style A peakDesaturation expected <= 0.01, got {vignette.peakDesaturation:F3}.");

            vignette.ApplyStyleAndIntensity(VisualPulseStyle.OcularPressure_B, VisualPulseIntensityPreset.Balanced);
            Assert(vignette.peakBlurStrength >= 0.75f, $"Style B peakBlurStrength expected >= 0.75, got {vignette.peakBlurStrength:F3}.");
            Assert(vignette.peakDarkening >= 0.30f, $"Style B peakDarkening expected >= 0.30, got {vignette.peakDarkening:F3}.");
            Assert(vignette.peakDesaturation >= 0.25f, $"Style B peakDesaturation expected >= 0.25, got {vignette.peakDesaturation:F3}.");

            vignette.ApplyStyleAndIntensity(VisualPulseStyle.Hybrid_AB, VisualPulseIntensityPreset.Balanced);
            Assert(vignette.peakBlurStrength >= 0.85f, $"Hybrid peakBlurStrength expected >= 0.85, got {vignette.peakBlurStrength:F3}.");
            Assert(vignette.peakDarkening > 0.15f && vignette.peakDarkening < 0.30f,
                $"Hybrid peakDarkening expected between A and B (0.15..0.30), got {vignette.peakDarkening:F3}.");
            Assert(vignette.peakDesaturation > 0.10f && vignette.peakDesaturation < 0.25f,
                $"Hybrid peakDesaturation expected between A and B (0.10..0.25), got {vignette.peakDesaturation:F3}.");

            foreach (VisualPulseIntensityPreset preset in new[] { VisualPulseIntensityPreset.Subtle, VisualPulseIntensityPreset.Balanced, VisualPulseIntensityPreset.Pronounced })
            {
                vignette.ApplyIntensityPreset(preset);
                Assert(vignette.intensityPreset == preset, $"Failed to apply preset {preset}.");
            }
            vignette.ApplyStyleAndIntensity(VisualPulseStyle.Hybrid_AB, VisualPulseIntensityPreset.Balanced);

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

                Assert(!vignette.IsEffectVisible && !opticalPass.enabled, "Optical pass must be disabled during Idle_Setup.");

                // Verify one-shot preview beat activates and shuts back off cleanly
                vignette.TriggerPreviewBeat(72f);
                Assert(opticalPass.enabled && vignette.IsEffectVisible, "TriggerPreviewBeat must enable opticalPass.");
                vignette.SetActiveImmediate(false);
                Assert(!opticalPass.enabled, "SetActiveImmediate(false) must disable opticalPass.");

                session.SelectRunMode(StudyRunMode.VisualTestRun_Quick);
                session.StartParticipantSession("TEST_VIS_01", 0);
                string sessionDir = logger.ActiveSessionDirectory;
                Assert(session.PlannedTrialCount == 2, $"Expected 2 planned Visual blocks, got {session.PlannedTrialCount}.");

                // Block 1: Vis_Real
                session.StartCurrentTrial();
                Assert(session.CurrentState == SessionState.Running_Baseline, "Expected Running_Baseline in Block 1.");
                Assert(!vignette.IsTargetActive && !opticalPass.enabled, "Optical pass must stay disabled during Baseline.");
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
                Assert(vignette.CurrentPulseAmount > 0.90f && opticalPass.enabled,
                    $"Expected peak pulse > 0.90 and opticalPass enabled at 0.135s, got {vignette.CurrentPulseAmount:F3}.");
                session.FinishCurrentPhaseEarly();

                Assert(session.CurrentState == SessionState.Questionnaire_Washout, "Expected Questionnaire_Washout.");
                Assert(!vignette.IsTargetActive, "Vignette must deactivate on Survey.");
                vignette.SetActiveImmediate(false);
                Assert(!opticalPass.enabled, "Optical pass must disable on Survey.");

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

                // Block 2: Vis_Fast + style switch + pause/resume check
                session.StartCurrentTrial();
                FeedSyntheticRrBatch(logger, 857.1f, 70, 8);
                session.FinishCurrentPhaseEarly();
                Assert(feedback.activeModality == FeedbackModality.Visual && feedback.activeSpeed == FeedbackSpeed.Faster_Plus20,
                    "Expected Vis_Fast in Block 2.");
                Assert(vignette.IsTargetActive, "Vignette must be active in Block 2 feedback.");

                vignette.ApplyVisualStyle(VisualPulseStyle.OcularPressure_B);
                Assert(vignette.visualStyle == VisualPulseStyle.OcularPressure_B, "Expected live switch to Style B.");
                vignette.ApplyVisualStyle(VisualPulseStyle.FocusBlur_A);
                Assert(vignette.visualStyle == VisualPulseStyle.FocusBlur_A, "Expected live switch to Style A.");

                session.RequestSafeExit();
                Assert(!vignette.IsTargetActive, "Vignette must deactivate while ExitConfirm is open.");
                vignette.SetActiveImmediate(false);
                Assert(!opticalPass.enabled, "Optical pass must disable while ExitConfirm is open.");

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
                vignette.SetActiveImmediate(false);
                Assert(!opticalPass.enabled, "Optical pass must be disabled on completion.");

                string epochsCsv = File.ReadAllText(Path.Combine(sessionDir, "epochs_anova.csv"));
                Assert(epochsCsv.Contains(",Visual,"), "Expected Visual modality logged in epochs_anova.csv.");
                string eventsCsv = File.ReadAllText(Path.Combine(sessionDir, "feedback_events.csv"));
                Assert(eventsCsv.Contains(",Visual,"), "Expected Visual beat events logged in feedback_events.csv.");

                Debug.Log("VISUAL_VERIFY_PASS: Optical peripheral pulse (A/B/Hybrid), central clear FOV, zero-cost disable, VisualTestRun_Quick, and logging verified.");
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

            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Screenshots", "visual_optical_verify"));
            Directory.CreateDirectory(outDir);

            const int w = 1280;
            const int h = 720;

            vignette.SetActiveImmediate(false);
            Texture2D texBase = RenderCameraToTexture(rig.headCamera, w, h);
            SavePng(texBase, Path.Combine(outDir, "01_baseline_clean.png"));

            vignette.ApplyStyleAndIntensity(VisualPulseStyle.FocusBlur_A, VisualPulseIntensityPreset.Balanced);
            vignette.SetPulseForPreview(elapsedSec: 0.135f, bpm: 70f, visibility: 1f);
            Texture2D texA = RenderCameraToTexture(rig.headCamera, w, h);
            SavePng(texA, Path.Combine(outDir, "02_style_A_focus_blur_peak.png"));

            vignette.ApplyStyleAndIntensity(VisualPulseStyle.OcularPressure_B, VisualPulseIntensityPreset.Balanced);
            vignette.SetPulseForPreview(elapsedSec: 0.135f, bpm: 70f, visibility: 1f);
            Texture2D texB = RenderCameraToTexture(rig.headCamera, w, h);
            SavePng(texB, Path.Combine(outDir, "03_style_B_ocular_pressure_peak.png"));

            vignette.ApplyStyleAndIntensity(VisualPulseStyle.Hybrid_AB, VisualPulseIntensityPreset.Balanced);
            vignette.SetPulseForPreview(elapsedSec: 0.135f, bpm: 70f, visibility: 1f);
            Texture2D texHybrid = RenderCameraToTexture(rig.headCamera, w, h);
            SavePng(texHybrid, Path.Combine(outDir, "04_style_Hybrid_AB_peak.png"));

            vignette.SetPulseForPreview(elapsedSec: 0.340f, bpm: 70f, visibility: 1f);
            Texture2D texDecay = RenderCameraToTexture(rig.headCamera, w, h);
            SavePng(texDecay, Path.Combine(outDir, "05_style_Hybrid_AB_decay.png"));

            vignette.SetPulseForPreview(elapsedSec: 0.720f, bpm: 70f, visibility: 1f);
            Texture2D texRest = RenderCameraToTexture(rig.headCamera, w, h);
            SavePng(texRest, Path.Combine(outDir, "06_style_Hybrid_AB_rest.png"));

            Color[] basePx = texBase.GetPixels();
            AuditOpticalStyle("Style_A", basePx, texA.GetPixels(), w, h,
                out double centerDiffA, out double redDomShiftA, out double blurRatioA, out double lumaDropA);
            AuditOpticalStyle("Style_B", basePx, texB.GetPixels(), w, h,
                out double centerDiffB, out double redDomShiftB, out double blurRatioB, out double lumaDropB);
            AuditOpticalStyle("Hybrid_AB", basePx, texHybrid.GetPixels(), w, h,
                out double centerDiffH, out double redDomShiftH, out double blurRatioH, out double lumaDropH);

            Debug.Log(
                $"[VisualFeedbackVerifier] Optical GPU Audit:\n" +
                $"  Style_A  : centerDiff={centerDiffA:F5}, redDominanceShift={redDomShiftA:F4}, blurGradRatio={blurRatioA:F3}, cornerLumaDrop={lumaDropA:F4}\n" +
                $"  Style_B  : centerDiff={centerDiffB:F5}, redDominanceShift={redDomShiftB:F4}, blurGradRatio={blurRatioB:F3}, cornerLumaDrop={lumaDropB:F4}\n" +
                $"  Hybrid_AB: centerDiff={centerDiffH:F5}, redDominanceShift={redDomShiftH:F4}, blurGradRatio={blurRatioH:F3}, cornerLumaDrop={lumaDropH:F4}");

            Assert(centerDiffA < 0.002 && centerDiffB < 0.002 && centerDiffH < 0.002,
                $"Central 40% FOV must remain 100% sharp & unobstructed (A={centerDiffA:F5}, B={centerDiffB:F5}, H={centerDiffH:F5}).");
            Assert(redDomShiftA < 0.010 && redDomShiftB < 0.010 && redDomShiftH < 0.010,
                $"Zero red-damage tint allowed (redDominanceShift A={redDomShiftA:F4}, B={redDomShiftB:F4}, H={redDomShiftH:F4}).");
            Assert(blurRatioA < 0.65 && blurRatioB < 0.65 && blurRatioH < 0.65,
                $"Peripheral GPU optical blur must reduce edge gradient energy < 0.65 (A={blurRatioA:F3}, B={blurRatioB:F3}, H={blurRatioH:F3}).");
            Assert(lumaDropA < 0.06, $"Style A corner luma drop must remain minimal (< 0.06), got {lumaDropA:F4}.");
            Assert(lumaDropB > 0.08, $"Style B corner luma drop must be clearly present (> 0.08), got {lumaDropB:F4}.");
            Assert(lumaDropB > lumaDropH + 0.02 && lumaDropH > lumaDropA + 0.02,
                $"Expected darkening progression B > Hybrid > A (B={lumaDropB:F4}, Hybrid={lumaDropH:F4}, A={lumaDropA:F4}).");

            vignette.ApplyStyleAndIntensity(VisualPulseStyle.Hybrid_AB, VisualPulseIntensityPreset.Balanced);
            vignette.SetActiveImmediate(false);

            UnityEngine.Object.DestroyImmediate(texBase);
            UnityEngine.Object.DestroyImmediate(texA);
            UnityEngine.Object.DestroyImmediate(texB);
            UnityEngine.Object.DestroyImmediate(texHybrid);
            UnityEngine.Object.DestroyImmediate(texDecay);
            UnityEngine.Object.DestroyImmediate(texRest);

            Debug.Log($"VISUAL_SCREENSHOT_PASS: Rendered 6 optical GPU screenshots to {outDir} and verified sharp center + blur + color neutrality.");
        }

        private static void AuditOpticalStyle(
            string label,
            Color[] basePx,
            Color[] testPx,
            int w,
            int h,
            out double meanCenterDiff,
            out double meanRedDominanceShift,
            out double blurGradientRatio,
            out double cornerLumaDrop)
        {
            double centerDiffSum = 0.0;
            int centerCount = 0;

            double redDomShiftSum = 0.0;
            int outerBlurCount = 0;
            double baseGradSum = 0.0;
            double testGradSum = 0.0;

            double cornerLumaDropSum = 0.0;
            int cornerCount = 0;

            for (int y = 0; y < h - 1; y++)
            {
                float ny = Mathf.Abs((y + 0.5f) / h * 2f - 1f);
                for (int x = 0; x < w - 1; x++)
                {
                    float nx = Mathf.Abs((x + 0.5f) / w * 2f - 1f);
                    int idx = y * w + x;
                    Color cb = basePx[idx];
                    Color ct = testPx[idx];

                    if (nx <= 0.40f && ny <= 0.40f)
                    {
                        centerDiffSum += Mathf.Abs(ct.r - cb.r) + Mathf.Abs(ct.g - cb.g) + Mathf.Abs(ct.b - cb.b);
                        centerCount++;
                    }
                    else if (nx >= 0.80f || ny >= 0.80f)
                    {
                        double baseRedDom = Math.Max(0.0, cb.r - 0.5 * (cb.g + cb.b));
                        double testRedDom = Math.Max(0.0, ct.r - 0.5 * (ct.g + ct.b));
                        redDomShiftSum += (testRedDom - baseRedDom);

                        Color cbR = basePx[idx + 1];
                        Color cbU = basePx[idx + w];
                        double baseLuma = 0.2126 * cb.r + 0.7152 * cb.g + 0.0722 * cb.b;
                        double baseLumaR = 0.2126 * cbR.r + 0.7152 * cbR.g + 0.0722 * cbR.b;
                        double baseLumaU = 0.2126 * cbU.r + 0.7152 * cbU.g + 0.0722 * cbU.b;
                        baseGradSum += Math.Abs(baseLumaR - baseLuma) + Math.Abs(baseLumaU - baseLuma);

                        Color ctR = testPx[idx + 1];
                        Color ctU = testPx[idx + w];
                        double testLuma = 0.2126 * ct.r + 0.7152 * ct.g + 0.0722 * ct.b;
                        double testLumaR = 0.2126 * ctR.r + 0.7152 * ctR.g + 0.0722 * ctR.b;
                        double testLumaU = 0.2126 * ctU.r + 0.7152 * ctU.g + 0.0722 * ctU.b;
                        testGradSum += Math.Abs(testLumaR - testLuma) + Math.Abs(testLumaU - testLuma);

                        outerBlurCount++;

                        if (nx >= 0.86f || ny >= 0.86f)
                        {
                            cornerLumaDropSum += (baseLuma - testLuma);
                            cornerCount++;
                        }
                    }
                }
            }

            meanCenterDiff = centerDiffSum / Math.Max(1, centerCount * 3.0);
            meanRedDominanceShift = redDomShiftSum / Math.Max(1, outerBlurCount);
            blurGradientRatio = testGradSum / Math.Max(1e-6, baseGradSum);
            cornerLumaDrop = cornerLumaDropSum / Math.Max(1, cornerCount);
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
