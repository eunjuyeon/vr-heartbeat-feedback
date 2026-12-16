using System;
using System.IO;
using System.Reflection;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VRHeartbeatStudy.Editor
{
    /// <summary>
    /// Batchmode end-to-end verifier for the ForestClearingStudy scene, interactive board,
    /// 2-block Audio Test Run lifecycle, and all exit conditions (Completion, FMS Safety Abort,
    /// Manual Pause/Resume & Abort). Invoked via Unity -executeMethod.
    /// </summary>
    public static class StudyTestRunVerifier
    {
        private const string ScenePath = "Assets/Scenes/ForestClearingStudy.unity";

        public static void VerifyAudioTestRunEndToEnd()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            StudySessionManager session = UnityEngine.Object.FindFirstObjectByType<StudySessionManager>();
            StudyEnvironmentRig rig = UnityEngine.Object.FindFirstObjectByType<StudyEnvironmentRig>();
            InVRQuestionnaireDisplay board = UnityEngine.Object.FindFirstObjectByType<InVRQuestionnaireDisplay>();
            HeartbeatFeedbackController feedback = UnityEngine.Object.FindFirstObjectByType<HeartbeatFeedbackController>();
            StudyDataLogger logger = UnityEngine.Object.FindFirstObjectByType<StudyDataLogger>();
            PolarUDPReceiver receiver = UnityEngine.Object.FindFirstObjectByType<PolarUDPReceiver>();

            Assert(session != null, "StudySessionManager missing in scene.");
            Assert(rig != null, "StudyEnvironmentRig missing in scene.");
            Assert(board != null, "InVRQuestionnaireDisplay missing in scene.");
            Assert(feedback != null, "HeartbeatFeedbackController missing in scene.");
            Assert(logger != null, "StudyDataLogger missing in scene.");
            Assert(receiver != null, "PolarUDPReceiver missing in scene.");

            Assert(session.runMode == StudyRunMode.FullStudy_4x2, $"Expected FullStudy_4x2, got {session.runMode}.");
            Assert(session.autoEnableSimFallbackInTestRun, "autoEnableSimFallbackInTestRun should be true.");
            Assert(session.fmsSafetyAbortThreshold == 12, $"Expected fmsSafetyAbortThreshold=12, got {session.fmsSafetyAbortThreshold}.");
            Assert(rig.questionnaireDisplay == board, "StudyEnvironmentRig.questionnaireDisplay is not wired.");
            Assert(board.headCamera == rig.headCamera, "InVRQuestionnaireDisplay.headCamera is not wired.");
            Assert(board.rightHandAnchor == rig.rightHandAnchor, "InVRQuestionnaireDisplay.rightHandAnchor is not wired.");
            Assert(board.panelBackgroundMaterial != null && board.panelAccentMaterial != null, "Board materials missing.");
            Assert(feedback.useSimulatedFallbackWhenNoUDP, "HeartbeatFeedbackController.useSimulatedFallbackWhenNoUDP should be true.");
            Assert(feedback.heartbeatAudioSource != null, "HeartbeatFeedbackController.heartbeatAudioSource missing.");

            string verifyRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "StudyData", "_verify_tmp"));
            if (Directory.Exists(verifyRoot))
            {
                Directory.Delete(verifyRoot, recursive: true);
            }
            Directory.CreateDirectory(verifyRoot);
            logger.overrideRootDirectory = verifyRoot;

            try
            {
                InvokeLifecycle(board, "Awake");
                InvokeLifecycle(feedback, "Awake");
                InvokeLifecycle(session, "Awake");

                InvokeLifecycle(feedback, "OnEnable");
                InvokeLifecycle(session, "OnEnable");
                InvokeLifecycle(session, "Start");

                // -----------------------------------------------------------------
                // Rig 360° Full-Body Rotation & Gaze-Aligned Board Placement Check
                // -----------------------------------------------------------------
                rig.SetDesktopViewAngles(180f, 15f);
                Assert(Mathf.Abs(Mathf.DeltaAngle(rig.transform.eulerAngles.y, 180f)) < 0.5f,
                    $"Expected StudyPlayerRig root yaw=180 deg, got {rig.transform.eulerAngles.y}.");
                Assert(Mathf.Abs(Mathf.DeltaAngle(rig.headCamera.transform.localEulerAngles.x, 15f)) < 0.5f,
                    $"Expected headCamera local pitch=15 deg, got {rig.headCamera.transform.localEulerAngles.x}.");
                board.Hide();
                board.ShowStartMenu(session.runMode, 1, 16, session.participantId, 1, 8, session.studyLanguage, "Test", true, "127.0.0.1:5005");
                Assert(board.transform.position.z < -1.5f,
                    $"Expected gaze-aligned board in front of 180°-rotated rig (z < -1.5), got z={board.transform.position.z:F2}.");
                rig.RecenterView();
                board.Hide();
                board.ShowStartMenu(session.runMode, 1, 16, session.participantId, 1, 8, session.studyLanguage, "Test", true, "127.0.0.1:5005");

                // -----------------------------------------------------------------
                // Verify 8x8 Williams Latin Square (4x2), 1-16 Participants, DE/EN & Combined
                // -----------------------------------------------------------------
                Assert(session.runMode == StudyRunMode.FullStudy_4x2, $"Expected default runMode FullStudy_4x2, got {session.runMode}.");
                Assert(WilliamsLatinSquare.ConditionCount == 8, $"Expected 8 Williams conditions, got {WilliamsLatinSquare.ConditionCount}.");
                int[,] pairCounts = new int[8, 8];
                for (int r = 0; r < 8; r++)
                {
                    StudyConditionSpec[] seq = WilliamsLatinSquare.GetSequenceForRow(r);
                    Assert(seq.Length == 8, $"Row {r} must have 8 conditions.");
                    bool[] seenInRow = new bool[8];
                    for (int c = 0; c < 8; c++)
                    {
                        int idx = seq[c].Index;
                        Assert(!seenInRow[idx], $"Duplicate condition {idx} in Williams row {r}.");
                        seenInRow[idx] = true;
                        if (c > 0) pairCounts[seq[c - 1].Index, idx]++;
                    }
                }
                for (int a = 0; a < 8; a++)
                {
                    for (int b = 0; b < 8; b++)
                    {
                        if (a == b) continue;
                        Assert(pairCounts[a, b] == 1, $"Williams 8x8 carryover imbalance for pair ({a}->{b}): {pairCounts[a, b]}.");
                    }
                }

                // Participant 1..16 stepper & DE/EN language switch
                session.SetParticipantNumber(16);
                Assert(session.participantId == "P16" && session.latinSquareRow == 7,
                    $"Expected P16 -> row 7, got {session.participantId} / row {session.latinSquareRow}.");
                session.StepParticipantNumber(1);
                Assert(session.participantId == "P01" && session.latinSquareRow == 0,
                    $"Expected wrap P16+1 -> P01 / row 0, got {session.participantId} / row {session.latinSquareRow}.");
                session.SelectLanguage(StudyLanguage.English);
                Assert(session.studyLanguage == StudyLanguage.English, "Expected English language active.");
                session.SelectLanguage(StudyLanguage.German);

                // Combined modality triggers cleanly
                feedback.SetCondition(FeedbackModality.Combined, FeedbackSpeed.Faster_Plus20);
                feedback.OnHeartbeat(84f);
                feedback.SetCondition(FeedbackModality.None_Baseline, FeedbackSpeed.Real_Normal);

                // -----------------------------------------------------------------
                // Scenario A: Full 2-Block Audio Test Run (Aud_Real -> Aud_Fast)
                // -----------------------------------------------------------------
                session.SelectRunMode(StudyRunMode.AudioTestRun_Quick);
                GameObject forestEnv = GameObject.Find("ForestEnvironment");
                Assert(forestEnv != null || board.IsEnvironmentIsolated, "ForestEnvironment missing in scene.");
                Assert(session.CurrentState == SessionState.Idle_Setup, "Expected Idle_Setup on Start.");
                Assert(board.IsVisible, "StartMenu board should be visible on Start.");
                Assert(board.ActiveScreen == InVRQuestionnaireDisplay.BoardScreen.StartMenu, $"Expected StartMenu, got {board.ActiveScreen}.");
                Assert(board.IsEnvironmentIsolated, "Environment must be isolated while StartMenu is open.");
                Assert(rig.headCamera.clearFlags == CameraClearFlags.SolidColor, "Camera clearFlags must be SolidColor while StartMenu is open.");
                if (forestEnv != null) Assert(!forestEnv.activeSelf, "ForestEnvironment must be hidden while StartMenu is open.");

                session.StartParticipantSession("TEST_AUD_01", 0);
                string session1Dir = logger.ActiveSessionDirectory;
                Assert(session.CurrentState == SessionState.BetweenTrials_Ready, "Expected BetweenTrials_Ready after StartParticipantSession.");
                Assert(session.PlannedTrialCount == 2, $"Expected 2 planned audio blocks, got {session.PlannedTrialCount}.");
                Assert(board.ActiveScreen == InVRQuestionnaireDisplay.BoardScreen.BetweenBlocksReady, "Expected BetweenBlocksReady screen.");
                Assert(!board.IsEnvironmentIsolated, "Environment must be visible on minimal participant Start screen.");

                // Verify 2-second controller button hold starts the trial cleanly (and early release resets)
                board.StepStartHoldForTesting(true, 1.0f);
                Assert(board.StartHoldProgress01 > 0.45f && board.StartHoldProgress01 < 0.55f,
                    $"Expected ~0.50 start hold progress at 1.0 s, got {board.StartHoldProgress01:F2}.");
                Assert(session.CurrentState == SessionState.BetweenTrials_Ready, "Must not start before 2 s hold completes.");
                board.StepStartHoldForTesting(false, 0.1f);
                Assert(board.StartHoldProgress01 <= 0.001f, "Releasing controller button early must reset hold progress.");
                board.StepStartHoldForTesting(true, 1.0f);
                board.StepStartHoldForTesting(true, 1.05f);
                Assert(session.CurrentState == SessionState.Running_Baseline, "Holding controller button for 2 s must start trial.");

                // Block 1: Aud_Real
                Assert(session.CurrentState == SessionState.Running_Baseline, "Expected Running_Baseline in Block 1.");
                Assert(!board.IsVisible, "Board must be hidden during Baseline.");
                Assert(!board.IsEnvironmentIsolated, "Environment isolation must restore during Baseline.");
                Assert(rig.headCamera.clearFlags == CameraClearFlags.Skybox, "Camera clearFlags must restore to Skybox during Baseline.");
                if (forestEnv != null) Assert(forestEnv.activeSelf, "ForestEnvironment must be visible during Baseline.");
                Assert(feedback.activeModality == FeedbackModality.None_Baseline, "Feedback must be muted during Baseline.");

                FeedSyntheticRrBatch(logger, 937.5f, 64, 10); // ~64 BPM to verify no anchoring leak
                session.FinishCurrentPhaseEarly();

                Assert(session.CurrentState == SessionState.Running_Feedback, "Expected Running_Feedback in Block 1.");
                Assert(!board.IsVisible, "Board must be hidden during Feedback.");
                Assert(!board.IsEnvironmentIsolated, "Environment must remain restored during Feedback.");
                Assert(feedback.activeModality == FeedbackModality.Audio, $"Expected Audio modality, got {feedback.activeModality}.");
                Assert(feedback.activeSpeed == FeedbackSpeed.Real_Normal, $"Expected Real_Normal speed, got {feedback.activeSpeed}.");

                FeedSyntheticRrBatch(logger, 937.5f, 64, 15);
                for (int b = 0; b < 5; b++) feedback.OnHeartbeat(64f);
                session.FinishCurrentPhaseEarly();

                Assert(session.CurrentState == SessionState.Questionnaire_Washout, "Expected Questionnaire_Washout after Block 1 feedback.");
                Assert(board.IsVisible && board.ActiveScreen == InVRQuestionnaireDisplay.BoardScreen.InterBlockSurvey, "Expected InterBlockSurvey board.");
                Assert(board.IsEnvironmentIsolated, "Environment must isolate again on InterBlockSurvey.");
                if (forestEnv != null) Assert(!forestEnv.activeSelf, "ForestEnvironment must be hidden during InterBlockSurvey.");
                Assert(feedback.activeModality == FeedbackModality.None_Baseline, "Feedback must mute on Survey.");
                Assert(session.GetDraftResponse().perceivedHrBpm == 70, $"Expected neutral 70 BPM default (no anchoring), got {session.GetDraftResponse().perceivedHrBpm}.");

                var resp1 = new StudyDataLogger.SubjectiveTrialResponse
                {
                    matchedRealHeartbeat = true,
                    perceivedHrBpm = 68,
                    samValence = 7,
                    samArousal = 3,
                    fmsSickness = 1,
                    notes = "Block 1 verify"
                };
                board.SetDraftForTesting(resp1);
                Assert(session.GetDraftResponse().perceivedHrBpm == 68, "Board OnDraftChanged did not sync draft to StudySessionManager.");
                session.SubmitQuestionnaireResponse(session.GetDraftResponse());

                Assert(session.CurrentState == SessionState.BetweenTrials_Ready, "Expected BetweenTrials_Ready before Block 2.");
                Assert(board.ActiveScreen == InVRQuestionnaireDisplay.BoardScreen.BetweenBlocksReady, "Expected BetweenBlocksReady before Block 2.");

                // Block 2: Aud_Fast
                session.StartCurrentTrial();
                FeedSyntheticRrBatch(logger, 857.1f, 70, 10);
                session.FinishCurrentPhaseEarly();

                Assert(session.CurrentState == SessionState.Running_Feedback, "Expected Running_Feedback in Block 2.");
                Assert(feedback.activeModality == FeedbackModality.Audio, "Expected Audio modality in Block 2.");
                Assert(feedback.activeSpeed == FeedbackSpeed.Faster_Plus20, $"Expected Faster_Plus20 in Block 2, got {feedback.activeSpeed}.");

                FeedSyntheticRrBatch(logger, 857.1f, 70, 15);
                for (int b = 0; b < 6; b++) feedback.OnHeartbeat(84f);
                session.FinishCurrentPhaseEarly();

                var resp2 = new StudyDataLogger.SubjectiveTrialResponse
                {
                    matchedRealHeartbeat = false,
                    perceivedHrBpm = 84,
                    samValence = 6,
                    samArousal = 6,
                    fmsSickness = 2,
                    notes = "Block 2 verify"
                };
                board.SetDraftForTesting(resp2);
                session.SubmitQuestionnaireResponse(session.GetDraftResponse());

                Assert(session.CurrentState == SessionState.Session_Completed, $"Expected Session_Completed, got {session.CurrentState}.");
                Assert(!logger.IsSessionOpen, "DataLogger session must be closed after completion.");
                Assert(board.IsVisible && board.ActiveScreen == InVRQuestionnaireDisplay.BoardScreen.ExitSummary, "Expected ExitSummary after completion.");
                AssertSessionFiles(session1Dir, "completed", "AudioTestRun_Quick", 2, 2, "Aud_Real -> Aud_Fast");

                // -----------------------------------------------------------------
                // Scenario B: FMS Safety Abort Exit Condition (FMS >= 12)
                // -----------------------------------------------------------------
                session.ReturnToSetupMenu();
                Assert(session.CurrentState == SessionState.Idle_Setup, "Expected Idle_Setup after ReturnToSetupMenu.");
                Assert(board.ActiveScreen == InVRQuestionnaireDisplay.BoardScreen.StartMenu, "Expected StartMenu after ReturnToSetupMenu.");

                session.StartParticipantSession("TEST_FMS_ABORT", 1);
                string session2Dir = logger.ActiveSessionDirectory;
                session.StartCurrentTrial();
                FeedSyntheticRrBatch(logger, 857.1f, 70, 8);
                session.FinishCurrentPhaseEarly();
                FeedSyntheticRrBatch(logger, 857.1f, 70, 12);
                feedback.OnHeartbeat(84f);
                session.FinishCurrentPhaseEarly();

                var fmsResp = new StudyDataLogger.SubjectiveTrialResponse
                {
                    matchedRealHeartbeat = false,
                    perceivedHrBpm = 90,
                    samValence = 3,
                    samArousal = 7,
                    fmsSickness = 15,
                    notes = "FMS safety test"
                };
                board.SetDraftForTesting(fmsResp);
                session.SubmitQuestionnaireResponse(session.GetDraftResponse());

                Assert(session.IsExitConfirmationOpen, "FMS >= 12 must open safety ExitConfirm dialog.");
                Assert(board.ActiveScreen == InVRQuestionnaireDisplay.BoardScreen.ExitConfirm, "Expected ExitConfirm for FMS safety.");
                session.ConfirmSafeExit();

                Assert(session.CurrentState == SessionState.Session_Aborted, "Expected Session_Aborted after FMS safety confirmation.");
                Assert(!logger.IsSessionOpen, "DataLogger must be closed after FMS safety abort.");
                Assert(board.ActiveScreen == InVRQuestionnaireDisplay.BoardScreen.ExitSummary, "Expected ExitSummary after FMS safety abort.");
                AssertSessionFiles(session2Dir, "aborted_fms_safety", "AudioTestRun_Quick", 2, 1, "Aud_Fast -> Aud_Real");

                // -----------------------------------------------------------------
                // Scenario C: Manual Abort Pause -> Cancel Resume -> Confirm Abort
                // -----------------------------------------------------------------
                session.ReturnToSetupMenu();
                session.StartParticipantSession("TEST_MANUAL_ABORT", 0);
                string session3Dir = logger.ActiveSessionDirectory;
                session.StartCurrentTrial();
                FeedSyntheticRrBatch(logger, 857.1f, 70, 8);
                session.FinishCurrentPhaseEarly(); // Now in Running_Feedback (Audio)

                session.RequestSafeExit();
                Assert(session.IsExitConfirmationOpen, "RequestSafeExit must open ExitConfirm.");
                Assert(board.ActiveScreen == InVRQuestionnaireDisplay.BoardScreen.ExitConfirm, "Expected ExitConfirm on manual exit.");
                Assert(feedback.activeModality == FeedbackModality.None_Baseline, "Feedback must mute while ExitConfirm is open.");

                session.CancelSafeExit();
                Assert(!session.IsExitConfirmationOpen, "CancelSafeExit must clear ExitConfirm.");
                Assert(session.CurrentState == SessionState.Running_Feedback, "CancelSafeExit must resume Running_Feedback.");
                Assert(feedback.activeModality == FeedbackModality.Audio, "CancelSafeExit must restore Audio modality.");
                Assert(!board.IsVisible, "Board must hide again after resuming Running_Feedback.");

                FeedSyntheticRrBatch(logger, 857.1f, 70, 6);
                session.RequestSafeExit();
                session.ConfirmSafeExit();
                Assert(session.CurrentState == SessionState.Session_Aborted, "Expected Session_Aborted after manual confirm.");
                Assert(!logger.IsSessionOpen, "DataLogger must be closed after manual abort.");
                AssertSessionFiles(session3Dir, "aborted_by_user", "AudioTestRun_Quick", 2, 0, "Aud_Real -> Aud_Fast");

                // -----------------------------------------------------------------
                // Scenario D: RR Artifact Filter Re-Anchor Without Lock-Out + Spike Rejection
                // -----------------------------------------------------------------
                VerifyArtifactFilterNoLockout(logger);

                Debug.Log("VERIFY_PASS: All Audio Test Run, Interactive Survey & Exit Condition checks passed.");
            }
            finally
            {
                InvokeLifecycle(session, "OnDisable");
                InvokeLifecycle(feedback, "OnDisable");
                InvokeLifecycle(logger, "OnDisable");
                InvokeLifecycle(board, "OnDestroy");
                logger.overrideRootDirectory = string.Empty;
            }
        }

        private static void VerifyArtifactFilterNoLockout(StudyDataLogger logger)
        {
            Assert(
                logger.StartSession("TEST_RR_FILTER", 0, PostureMode.Seated, 30f, 30f, 30f, 5f, "Lockout regression"),
                "Failed to open TEST_RR_FILTER session.");
            string sessionDir = logger.ActiveSessionDirectory;

            var cond = new StudyConditionSpec(
                0,
                "Aud_Real",
                "Audio Real",
                FeedbackModality.Audio,
                FeedbackSpeed.Real_Normal
            );
            logger.BeginEpoch(1, cond, "Baseline", 0, "T0_Baseline");

            // Phase 1: 10 healthy beats around 700 ms (86 BPM)
            for (int i = 0; i < 10; i++)
            {
                logger.RecordSyntheticRRInterval(700f + (i % 2 == 0 ? 8f : -8f), 86);
            }

            // Phase 2: Physiological deceleration to ~62 BPM (960-1060 ms) for 15 beats
            float[] slowedRrs =
            {
                910f, 990f, 1040f, 1060f, 1020f,
                980f, 960f, 1010f, 1030f, 995f,
                975f, 1005f, 1025f, 985f, 970f
            };
            for (int i = 0; i < slowedRrs.Length; i++)
            {
                logger.RecordSyntheticRRInterval(slowedRrs[i], 62);
            }

            // Phase 3: Inject 3 dry-strap missed-beat spikes + 1 premature ectopic
            float[] artifacts = { 1874f, 2800f, 3153f, 420f };
            for (int i = 0; i < artifacts.Length; i++)
            {
                logger.RecordSyntheticRRInterval(artifacts[i], 63);
            }

            StudyDataLogger.EpochMetricsSummary summary = logger.FinalizeEpoch(30f);
            logger.CloseSession("completed", "rr_filter_test");

            Assert(summary.validEpoch, $"Expected TEST_RR_FILTER epoch valid, got validEpoch=false (nn={summary.nnCount}).");
            Assert(summary.nnCount >= 22, $"Expected >= 22 accepted NN intervals without lockout, got {summary.nnCount}.");
            Assert(summary.rejectedRrCount >= 4, $"Expected >= 4 rejected artifacts, got {summary.rejectedRrCount}.");

            string rawCsv = Path.Combine(sessionDir, "rr_intervals_raw.csv");
            Assert(File.Exists(rawCsv), $"Missing rr_intervals_raw.csv at {rawCsv}");
            string[] lines = File.ReadAllLines(rawCsv);
            int artifactRowsFound = 0;
            string[] expectedTokens = { ",1874.00,", ",2800.00,", ",3153.00,", ",420.00," };
            foreach (string line in lines)
            {
                foreach (string token in expectedTokens)
                {
                    if (line.Contains(token))
                    {
                        artifactRowsFound++;
                        Assert(!line.Contains(token + "true,"),
                            $"Artifact row must NOT be accepted as NN: {line}");
                    }
                }
            }
            Assert(artifactRowsFound == 4, $"Expected 4 logged artifact rows, found {artifactRowsFound}.");
        }

        private static void FeedSyntheticRrBatch(StudyDataLogger logger, float nominalRrMs, int bpm, int count)
        {
            for (int i = 0; i < count; i++)
            {
                float rr = nominalRrMs + ((i % 2 == 0) ? 12f : -12f);
                logger.RecordSyntheticRRInterval(rr, bpm);
            }
        }

        private static void AssertSessionFiles(
            string dir,
            string expectedStatus,
            string expectedMode,
            int expectedPlannedTrials,
            int expectedCompletedTrials,
            string expectedOrder)
        {
            Assert(!string.IsNullOrEmpty(dir) && Directory.Exists(dir), $"Session directory missing: {dir}");

            string[] required =
            {
                "session_metadata.json",
                "epochs_anova.csv",
                "subjective_responses.csv",
                "rr_intervals_raw.csv",
                "feedback_events.csv"
            };
            foreach (string f in required)
            {
                string full = Path.Combine(dir, f);
                Assert(File.Exists(full), $"Missing output file: {full}");
            }

            string metaJson = File.ReadAllText(Path.Combine(dir, "session_metadata.json"));
            Assert(metaJson.Contains($"\"status\": \"{expectedStatus}\""), $"Expected status '{expectedStatus}' in {metaJson}");
            Assert(metaJson.Contains($"\"run_mode\": \"{expectedMode}\""), $"Expected run_mode '{expectedMode}' in {metaJson}");
            Assert(metaJson.Contains($"\"planned_trials\": {expectedPlannedTrials}"), $"Expected planned_trials={expectedPlannedTrials} in {metaJson}");
            Assert(metaJson.Contains($"\"completed_trials\": {expectedCompletedTrials}"), $"Expected completed_trials={expectedCompletedTrials} in {metaJson}");
            Assert(metaJson.Contains($"\"condition_order\": \"{expectedOrder}\""), $"Expected condition_order '{expectedOrder}' in {metaJson}");
        }

        private static void InvokeLifecycle(object target, string methodName)
        {
            if (target == null) return;
            MethodInfo mi = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (mi != null)
            {
                mi.Invoke(target, null);
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new Exception("[StudyTestRunVerifier FAIL] " + message);
            }
        }
    }
}
