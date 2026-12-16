using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VRHeartbeatStudy.Editor
{
    /// <summary>
    /// Surgically wires ControllerPointerTargetTask onto StudyAnchors/FutureTask_GazeZone in
    /// ForestClearingStudy.unity (preserving OpenXR and scene tuning) and provides deterministic
    /// batchmode verification of 3.0 s controller-pointer dwell, grace, decay, respawn, and CSV logging.
    /// </summary>
    public static class PointerTargetTaskVerifier
    {
        private const string ScenePath = "Assets/Scenes/ForestClearingStudy.unity";

        [MenuItem("VR Study/Attach Pointer Target Task To Active Scene")]
        public static void AttachTaskToForestClearingScene()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            GameObject gazeZone = GameObject.Find("FutureTask_GazeZone");
            Assert(gazeZone != null, "StudyAnchors/FutureTask_GazeZone not found in ForestClearingStudy.unity.");

            StudyEnvironmentRig rig = UnityEngine.Object.FindFirstObjectByType<StudyEnvironmentRig>();
            InVRQuestionnaireDisplay board = UnityEngine.Object.FindFirstObjectByType<InVRQuestionnaireDisplay>();
            StudyDataLogger logger = UnityEngine.Object.FindFirstObjectByType<StudyDataLogger>();
            StudySessionManager session = UnityEngine.Object.FindFirstObjectByType<StudySessionManager>();
            StudyZoneGizmo gazeGizmo = gazeZone.GetComponent<StudyZoneGizmo>();

            Assert(rig != null, "StudyEnvironmentRig missing in scene.");
            Assert(board != null, "InVRQuestionnaireDisplay missing in scene.");
            Assert(logger != null, "StudyDataLogger missing in scene.");
            Assert(session != null, "StudySessionManager missing in scene.");

            ControllerPointerTargetTask task = gazeZone.GetComponent<ControllerPointerTargetTask>();
            if (task == null)
            {
                task = gazeZone.AddComponent<ControllerPointerTargetTask>();
            }

            task.enableTask = true;
            task.activeDuringBaseline = true;
            task.activeDuringFeedback = true;
            task.dwellDurationSec = 3.0f;
            task.headCamera = rig.headCamera;
            task.leftHandAnchor = rig.leftHandAnchor;
            task.rightHandAnchor = rig.rightHandAnchor;
            task.questionnaireDisplay = board;
            task.dataLogger = logger;
            task.zoneGizmo = gazeGizmo;
            task.targetShader = Shader.Find("Sprites/Default");

            session.pointerTargetTask = task;

            EditorUtility.SetDirty(gazeZone);
            EditorUtility.SetDirty(task);
            EditorUtility.SetDirty(session);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            bool saved = EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), ScenePath);
            Assert(saved, $"Failed to save updated scene at {ScenePath}.");
            AssetDatabase.SaveAssets();

            Debug.Log("[PointerTargetTaskVerifier] Attached & wired ControllerPointerTargetTask on FutureTask_GazeZone in ForestClearingStudy.unity.");
        }

        [MenuItem("VR Study/Verify Pointer Target Task")]
        public static void VerifyPointerTargetTask()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            GameObject gazeZone = GameObject.Find("FutureTask_GazeZone");
            Assert(gazeZone != null, "FutureTask_GazeZone missing in scene.");

            ControllerPointerTargetTask task = gazeZone.GetComponent<ControllerPointerTargetTask>();
            StudySessionManager session = UnityEngine.Object.FindFirstObjectByType<StudySessionManager>();
            StudyEnvironmentRig rig = UnityEngine.Object.FindFirstObjectByType<StudyEnvironmentRig>();
            InVRQuestionnaireDisplay board = UnityEngine.Object.FindFirstObjectByType<InVRQuestionnaireDisplay>();
            HeartbeatFeedbackController feedback = UnityEngine.Object.FindFirstObjectByType<HeartbeatFeedbackController>();
            StudyDataLogger logger = UnityEngine.Object.FindFirstObjectByType<StudyDataLogger>();

            Assert(task != null, "ControllerPointerTargetTask missing on FutureTask_GazeZone.");
            Assert(session != null && session.pointerTargetTask == task, "StudySessionManager.pointerTargetTask is not wired.");
            Assert(Mathf.Abs(task.dwellDurationSec - 3.0f) < 0.001f, $"Expected dwellDurationSec=3.0f, got {task.dwellDurationSec}.");
            Assert(task.targetShader != null, "ControllerPointerTargetTask.targetShader should be serialized (Sprites/Default).");

            string verifyRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "StudyData", "_verify_pointer_tmp"));
            if (Directory.Exists(verifyRoot))
            {
                Directory.Delete(verifyRoot, recursive: true);
            }
            Directory.CreateDirectory(verifyRoot);

            bool prevSeedFlag = task.useDeterministicSeed;
            int prevSeed = task.deterministicSeed;
            logger.overrideRootDirectory = verifyRoot;
            task.useDeterministicSeed = true;
            task.deterministicSeed = 42071;

            try
            {
                InvokeLifecycle(board, "Awake");
                InvokeLifecycle(feedback, "Awake");
                InvokeLifecycle(task, "Awake");
                InvokeLifecycle(session, "Awake");

                InvokeLifecycle(feedback, "OnEnable");
                InvokeLifecycle(session, "OnEnable");
                InvokeLifecycle(session, "Start");

                // 1. Must stay inactive during Idle_Setup and BetweenTrials_Ready
                Assert(!task.IsTaskActive && !task.HasVisibleTarget, "Task must be hidden during Idle_Setup.");
                session.SelectRunMode(StudyRunMode.AudioTestRun_Quick);
                session.StartParticipantSession("TEST_PTR_01", 0);
                string sessionDir = logger.ActiveSessionDirectory;
                Assert(!task.IsTaskActive && !task.HasVisibleTarget, "Task must stay hidden during BetweenTrials_Ready.");

                // 2. Start Trial 1 -> Baseline activates side task & spawns Target 1 inside FutureTask_GazeZone bounds
                session.StartCurrentTrial();
                Assert(session.CurrentState == SessionState.Running_Baseline, "Expected Running_Baseline.");
                Assert(task.IsTaskActive && task.HasVisibleTarget, "Task should be active with Target 1 in Running_Baseline.");

                Vector3 pivot = task.headCamera != null ? task.headCamera.transform.position : Vector3.zero;
                float dist1 = Vector3.Distance(pivot, task.CurrentTargetWorldPosition);
                Assert(Mathf.Abs(dist1 - task.arcRadius) < 0.1f, $"Expected target distance ~{task.arcRadius} m, got {dist1:F3} m.");
                Assert(Mathf.Abs(task.CurrentTargetYawDeg) <= task.horizontalHalfAngleDeg + 0.1f,
                    $"Target 1 yaw out of bounds: {task.CurrentTargetYawDeg:F2}");
                Assert(task.CurrentTargetPitchDeg >= task.minElevationDeg - 0.1f && task.CurrentTargetPitchDeg <= task.maxElevationDeg + 0.1f,
                    $"Target 1 pitch out of bounds: {task.CurrentTargetPitchDeg:F2}");

                float firstYaw = task.CurrentTargetYawDeg;
                float firstPitch = task.CurrentTargetPitchDeg;
                Vector3 rayOrigin = rig.rightHandAnchor != null ? rig.rightHandAnchor.position : new Vector3(0.2f, 1.0f, 0.25f);
                Ray aimRay1 = new Ray(rayOrigin, (task.CurrentTargetWorldPosition - rayOrigin).normalized);
                Ray missRay = new Ray(rayOrigin, Vector3.left);

                // 3. Aim for 1.5 s -> 50% progress
                for (int i = 0; i < 15; i++)
                {
                    task.StepTaskWithRay(aimRay1, true, 0.1f, "Right");
                }
                Assert(task.IsAimedAtTarget, "Expected IsAimedAtTarget=true while holding aim ray on target.");
                Assert(Mathf.Abs(task.CurrentDwellProgress01 - 0.50f) < 0.02f,
                    $"Expected ~0.50 progress after 1.5 s, got {task.CurrentDwellProgress01:F3}.");
                Assert(task.TargetsCompletedInTrial == 0, "Target 1 must not complete before 3.0 s.");

                // 4. Short micro-tremor miss (0.08 s < 0.14 s grace) -> progress preserved
                task.StepTaskWithRay(missRay, true, 0.08f, "Right");
                Assert(!task.IsAimedAtTarget, "Expected IsAimedAtTarget=false when ray misses.");
                Assert(task.CurrentDwellProgress01 >= 0.49f,
                    $"Grace period should preserve progress on 0.08 s miss, got {task.CurrentDwellProgress01:F3}.");

                // 5. Longer miss (0.60 s) -> smooth decay downward
                for (int i = 0; i < 6; i++)
                {
                    task.StepTaskWithRay(missRay, true, 0.1f, "Right");
                }
                Assert(task.CurrentDwellProgress01 < 0.45f && task.CurrentDwellProgress01 > 0.05f,
                    $"Expected partial smooth decay after 0.60 s miss, got {task.CurrentDwellProgress01:F3}.");

                // 6. Re-aim until Target 1 completes at 3.0 s dwell
                for (int i = 0; i < 35 && task.TargetsCompletedInTrial == 0; i++)
                {
                    task.StepTaskWithRay(aimRay1, true, 0.1f, "Right");
                }
                Assert(task.TargetsCompletedInTrial == 1, $"Expected TargetsCompletedInTrial=1, got {task.TargetsCompletedInTrial}.");
                Assert(!task.HasActiveTarget && task.HasVisibleTarget, "Target 1 should be in completion fade immediately after finishing.");

                // 7. Advance through completion fade (0.25 s) + respawn pause (0.65 s) until Target 2 spawns
                for (int i = 0; i < 12 && !(task.CurrentTargetIndex >= 2 && task.HasActiveTarget); i++)
                {
                    task.StepTaskWithRay(missRay, true, 0.1f, "Right");
                }
                Assert(task.CurrentTargetIndex >= 2 && task.HasActiveTarget && task.HasVisibleTarget,
                    "Target 2 should spawn after completion + respawn delay.");

                float angSep = Mathf.Sqrt(
                    Mathf.Pow(task.CurrentTargetYawDeg - firstYaw, 2f) +
                    Mathf.Pow(task.CurrentTargetPitchDeg - firstPitch, 2f));
                Assert(angSep >= task.minAngularSeparationDeg - 0.5f,
                    $"Expected Target 2 angular separation >= {task.minAngularSeparationDeg} deg, got {angSep:F2} deg.");

                // 8. Aim at Target 2 for 1.2 s (40%) and transition Baseline -> Feedback without resetting target
                Ray aimRay2 = new Ray(rayOrigin, (task.CurrentTargetWorldPosition - rayOrigin).normalized);
                for (int i = 0; i < 12; i++)
                {
                    task.StepTaskWithRay(aimRay2, true, 0.1f, "Right");
                }
                float preTransitionProgress = task.CurrentDwellProgress01;
                Assert(Mathf.Abs(preTransitionProgress - 0.40f) < 0.02f,
                    $"Expected ~0.40 progress before Baseline->Feedback transition, got {preTransitionProgress:F3}.");

                session.FinishCurrentPhaseEarly();
                Assert(session.CurrentState == SessionState.Running_Feedback, "Expected Running_Feedback.");
                Assert(task.IsTaskActive && task.HasVisibleTarget, "Target 2 must stay active across Baseline->Feedback transition.");
                Assert(Mathf.Abs(task.CurrentDwellProgress01 - preTransitionProgress) < 0.001f,
                    "Baseline->Feedback transition must not reset partial dwell progress.");

                // 9. Pause / Resume via ExitConfirm
                session.RequestSafeExit();
                Assert(task.IsPaused && !task.HasVisibleTarget, "Task must pause and hide while ExitConfirm is open.");
                session.CancelSafeExit();
                Assert(!task.IsPaused && task.HasVisibleTarget, "Task must resume cleanly on CancelSafeExit.");
                Assert(Mathf.Abs(task.CurrentDwellProgress01 - preTransitionProgress) < 0.001f,
                    "Pause/Resume must preserve dwell progress.");

                // 10. Complete Target 2 during Feedback, then transition to Questionnaire_Washout
                for (int i = 0; i < 25 && task.TargetsCompletedInTrial < 2; i++)
                {
                    task.StepTaskWithRay(aimRay2, true, 0.1f, "Right");
                }
                Assert(task.TargetsCompletedInTrial == 2, $"Expected TargetsCompletedInTrial=2, got {task.TargetsCompletedInTrial}.");

                session.FinishCurrentPhaseEarly();
                Assert(session.CurrentState == SessionState.Questionnaire_Washout, "Expected Questionnaire_Washout.");
                Assert(!task.IsTaskActive && !task.HasVisibleTarget, "Task must stop and hide immediately on Questionnaire_Washout.");

                // Submit Block 1 and finish Block 2 quickly to close session CSVs cleanly
                board.SetDraftForTesting(StudyDataLogger.SubjectiveTrialResponse.CreateDefault());
                session.SubmitQuestionnaireResponse(session.GetDraftResponse());

                session.StartCurrentTrial(); // Block 2 Baseline
                Assert(task.IsTaskActive && task.TargetsCompletedInTrial == 0, "Block 2 should reset TargetsCompletedInTrial to 0.");
                session.FinishCurrentPhaseEarly(); // Block 2 Feedback
                session.FinishCurrentPhaseEarly(); // Block 2 Survey
                board.SetDraftForTesting(StudyDataLogger.SubjectiveTrialResponse.CreateDefault());
                session.SubmitQuestionnaireResponse(session.GetDraftResponse());

                Assert(session.CurrentState == SessionState.Session_Completed, "Expected Session_Completed.");
                Assert(!task.IsTaskActive && !task.HasVisibleTarget, "Task must remain stopped after Session_Completed.");
                Assert(!logger.IsSessionOpen, "DataLogger must be closed after Session_Completed.");

                // 11. Verify pointer_task_events.csv content & invariant dot-decimal formatting
                string pointerCsv = Path.Combine(sessionDir, "pointer_task_events.csv");
                Assert(File.Exists(pointerCsv), $"Missing pointer_task_events.csv at {pointerCsv}");
                string[] lines = File.ReadAllLines(pointerCsv);
                Assert(lines.Length >= 5, $"Expected header + >=4 event rows in pointer_task_events.csv, got {lines.Length} lines.");
                Assert(lines[0] == "participant_id,trial_index,condition_code,modality,speed,phase,epoch_index,target_index,event_type,unity_time_s,utc_iso,yaw_deg,pitch_deg,distance_m,time_to_first_hit_s,completion_time_s,dwell_duration_s,hand_used",
                    $"Unexpected pointer_task_events.csv header: {lines[0]}");

                int spawnCount = 0;
                int completedCount = 0;
                for (int i = 1; i < lines.Length; i++)
                {
                    if (lines[i].Contains(",spawn,")) spawnCount++;
                    if (lines[i].Contains(",completed,"))
                    {
                        completedCount++;
                        Assert(lines[i].Contains(",3.000,"), $"Completed row missing invariant '3.000' dwell duration: {lines[i]}");
                    }
                }
                Assert(spawnCount >= 3, $"Expected >=3 spawn events across 2 blocks, got {spawnCount}.");
                Assert(completedCount == 2, $"Expected exactly 2 completed events, got {completedCount}.");

                Debug.Log("VERIFY_PASS: All Controller-Pointer Target Task checks passed.");
            }
            finally
            {
                InvokeLifecycle(session, "OnDisable");
                InvokeLifecycle(feedback, "OnDisable");
                InvokeLifecycle(task, "OnDestroy");
                InvokeLifecycle(logger, "OnDisable");
                InvokeLifecycle(board, "OnDestroy");
                logger.overrideRootDirectory = string.Empty;
                task.useDeterministicSeed = prevSeedFlag;
                task.deterministicSeed = prevSeed;
                if (Directory.Exists(verifyRoot))
                {
                    try { Directory.Delete(verifyRoot, recursive: true); } catch { /* ignore */ }
                }
            }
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
                throw new Exception("[PointerTargetTaskVerifier FAIL] " + message);
            }
        }
    }
}
