using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VRHeartbeatStudy.Editor
{
    public static class QuestionnaireConfigVerifier
    {
        public static void Run()
        {
            const string scenePath = "Assets/Scenes/ForestClearingStudy.unity";
            EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

            StudySessionManager session = UnityEngine.Object.FindFirstObjectByType<StudySessionManager>();
            StudyDataLogger logger = UnityEngine.Object.FindFirstObjectByType<StudyDataLogger>();
            HeartbeatFeedbackController feedback = UnityEngine.Object.FindFirstObjectByType<HeartbeatFeedbackController>();
            InVRQuestionnaireDisplay board = UnityEngine.Object.FindFirstObjectByType<InVRQuestionnaireDisplay>();

            Assert(session != null && logger != null && feedback != null && board != null,
                "Core study components missing in ForestClearingStudy.unity.");

            string tempRoot = Path.Combine(Path.GetTempPath(), "VRHeartbeatStudy_QuestionnaireVerify_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempRoot);
            logger.overrideRootDirectory = tempRoot;

            try
            {
                InvokeLifecycle(board, "Awake");
                InvokeLifecycle(feedback, "Awake");
                InvokeLifecycle(session, "Awake");
                InvokeLifecycle(logger, "OnEnable");
                InvokeLifecycle(feedback, "OnEnable");
                InvokeLifecycle(session, "OnEnable");

                // -----------------------------------------------------------------
                // 1. Default questionnaire_config.json loads & matches legacy CSV header
                // -----------------------------------------------------------------
                QuestionnaireConfigLoader.ClearCache();
                QuestionnaireConfig defaultCfg = QuestionnaireConfigLoader.Load(forceReload: true);
                Assert(defaultCfg != null && defaultCfg.questions.Count == 5,
                    $"Expected 5 default questions from JSON, got {defaultCfg?.questions?.Count ?? -1}.");
                Assert(defaultCfg.SourceDescription.Contains("questionnaire_config.json"),
                    $"Expected JSON file source, got '{defaultCfg.SourceDescription}'.");

                string defaultHeader = StudyDataLogger.BuildSubjectiveCsvHeader(defaultCfg);
                const string expectedLegacyHeader =
                    "participant_id,latin_square_row,trial_index,condition_code,modality,speed_condition," +
                    "matched_real_heartbeat,discrimination_correct,perceived_hr_bpm,actual_trial_mean_hr_bpm," +
                    "presented_trial_mean_hr_bpm,perceived_minus_actual_bpm,sam_valence,sam_arousal," +
                    "fms_sickness,washout_duration_s,submitted_iso,notes";
                Assert(defaultHeader == expectedLegacyHeader,
                    $"Default CSV header mismatch.\nExpected: {expectedLegacyHeader}\nActual:   {defaultHeader}");

                session.SetQuestionnaireConfig(defaultCfg);
                Assert(board.SurveyQuestionCount == 5, $"Expected 5 board survey rows, got {board.SurveyQuestionCount}.");
                Assert(board.SurveyPageCount == 1, $"Expected 1 survey page for 5 items, got {board.SurveyPageCount}.");

                // -----------------------------------------------------------------
                // 2. Reduced JSON (2 questions only, no FMS / no 2AFC / no perceived HR)
                // -----------------------------------------------------------------
                const string reducedJson = @"{
                  ""itemsPerPage"": 5,
                  ""questions"": [
                    {
                      ""id"": ""comfort_score"",
                      ""type"": ""likert"",
                      ""prompt"": ""Wie angenehm war das Erlebnis?"",
                      ""min"": 1,
                      ""max"": 7,
                      ""defaultValue"": 4
                    },
                    {
                      ""id"": ""perceived_pace"",
                      ""type"": ""choice"",
                      ""prompt"": ""Wie schnell wirkte der Puls?"",
                      ""options"": [""Langsam"", ""Normal"", ""Schnell""],
                      ""defaultOption"": ""Normal""
                    }
                  ]
                }";

                QuestionnaireConfig reducedCfg = QuestionnaireConfigLoader.LoadFromJson(reducedJson, "reduced_test");
                session.SetQuestionnaireConfig(reducedCfg);
                Assert(board.SurveyQuestionCount == 2, $"Expected 2 rows for reduced JSON, got {board.SurveyQuestionCount}.");
                Assert(board.SurveyPageCount == 1, $"Expected 1 page for reduced JSON, got {board.SurveyPageCount}.");

                session.SelectRunMode(StudyRunMode.AudioTestRun_Quick);
                session.StartParticipantSession("QJSON_REDUCED", 0);
                string reducedDir = logger.ActiveSessionDirectory;

                session.StartCurrentTrial();
                session.FinishCurrentPhaseEarly(); // Baseline -> Feedback
                session.FinishCurrentPhaseEarly(); // Feedback -> Survey

                var reducedDraft = session.GetDraftResponse();
                reducedDraft.SetInt(reducedCfg.FindById("comfort_score"), 6);
                reducedDraft.SetString(reducedCfg.FindById("perceived_pace"), "Schnell");
                reducedDraft.notes = "Reduced config note";
                board.SetDraftForTesting(reducedDraft);
                session.SubmitQuestionnaireResponse(session.GetDraftResponse());

                Assert(!session.IsExitConfirmationOpen, "Reduced JSON without FMS must not trigger FMS safety dialog.");
                Assert(session.CurrentState == SessionState.BetweenTrials_Ready,
                    $"Expected BetweenTrials_Ready, got {session.CurrentState}.");
                session.EndSessionEarly();

                string[] reducedCsv = File.ReadAllLines(Path.Combine(reducedDir, "subjective_responses.csv"));
                Assert(reducedCsv.Length == 2, $"Expected 2 lines in reduced CSV, got {reducedCsv.Length}.");
                Assert(reducedCsv[0] == "participant_id,latin_square_row,trial_index,condition_code,modality,speed_condition,comfort_score,perceived_pace,washout_duration_s,submitted_iso,notes",
                    $"Unexpected reduced CSV header: {reducedCsv[0]}");
                Assert(reducedCsv[1].Contains(",6,Schnell,"),
                    $"Reduced CSV row missing expected custom answers: {reducedCsv[1]}");

                // -----------------------------------------------------------------
                // 3. Multi-page JSON (7 questions, all 4 input types, itemsPerPage=5)
                // -----------------------------------------------------------------
                const string multiPageJson = @"{
                  ""itemsPerPage"": 5,
                  ""questions"": [
                    { ""id"": ""q1_bin"", ""type"": ""binary"", ""prompt"": ""Frage 1"", ""yesLabel"": ""Ja"", ""noLabel"": ""Nein"", ""defaultBool"": false, ""role"": ""discrimination_2afc"" },
                    { ""id"": ""q2_slider"", ""type"": ""slider"", ""prompt"": ""Frage 2"", ""min"": 0, ""max"": 100, ""buttonStep"": 10, ""defaultValue"": 50 },
                    { ""id"": ""q3_likert"", ""type"": ""likert"", ""prompt"": ""Frage 3"", ""min"": 1, ""max"": 5, ""defaultValue"": 3 },
                    { ""id"": ""q4_choice"", ""type"": ""choice"", ""prompt"": ""Frage 4"", ""options"": [""A"", ""B, mit Komma"", ""C""], ""defaultOption"": ""A"" },
                    { ""id"": ""q5_likert"", ""type"": ""likert"", ""prompt"": ""Frage 5"", ""min"": 1, ""max"": 7, ""defaultValue"": 4 },
                    { ""id"": ""q6_slider"", ""type"": ""slider"", ""prompt"": ""Frage 6"", ""min"": 0, ""max"": 20, ""defaultValue"": 0, ""role"": ""fms_safety"", ""safetyWarningThreshold"": 10 },
                    { ""id"": ""q7_bin"", ""type"": ""binary"", ""prompt"": ""Frage 7"", ""defaultBool"": true }
                  ]
                }";

                QuestionnaireConfig multiCfg = QuestionnaireConfigLoader.LoadFromJson(multiPageJson, "multipage_test");
                session.ReturnToSetupMenu();
                session.SetQuestionnaireConfig(multiCfg);
                Assert(board.SurveyQuestionCount == 7, $"Expected 7 rows for multi-page JSON, got {board.SurveyQuestionCount}.");
                Assert(board.SurveyPageCount == 2, $"Expected 2 pages for 7 items (5/page), got {board.SurveyPageCount}.");

                session.StartParticipantSession("QJSON_MULTI", 0);
                string multiDir = logger.ActiveSessionDirectory;
                session.StartCurrentTrial();
                session.FinishCurrentPhaseEarly();
                session.FinishCurrentPhaseEarly();

                Assert(board.CurrentSurveyPage == 0, "Survey must start on page 0.");
                board.ChangeSurveyPage(1);
                Assert(board.CurrentSurveyPage == 1, "Expected page 1 after ChangeSurveyPage(1).");
                board.ChangeSurveyPage(-1);
                Assert(board.CurrentSurveyPage == 0, "Expected page 0 after ChangeSurveyPage(-1).");

                var multiDraft = session.GetDraftResponse();
                multiDraft.SetBool(multiCfg.FindById("q1_bin"), true);
                multiDraft.SetInt(multiCfg.FindById("q2_slider"), 80);
                multiDraft.SetInt(multiCfg.FindById("q3_likert"), 5);
                multiDraft.SetString(multiCfg.FindById("q4_choice"), "B, mit Komma");
                multiDraft.SetInt(multiCfg.FindById("q5_likert"), 7);
                multiDraft.SetInt(multiCfg.FindById("q6_slider"), 11); // >= custom threshold 10
                multiDraft.SetBool(multiCfg.FindById("q7_bin"), false);
                board.SetDraftForTesting(multiDraft);
                session.SubmitQuestionnaireResponse(session.GetDraftResponse());

                Assert(session.IsExitConfirmationOpen, "Custom fms_safety threshold (10) must trigger safety confirm at 11.");
                session.ConfirmSafeExit();

                string[] multiCsv = File.ReadAllLines(Path.Combine(multiDir, "subjective_responses.csv"));
                Assert(multiCsv.Length == 2, $"Expected 2 lines in multi-page CSV, got {multiCsv.Length}.");
                Assert(multiCsv[0].Contains("q1_bin,discrimination_correct,q2_slider,q3_likert,q4_choice,q5_likert,q6_slider,q7_bin"),
                    $"Unexpected multi-page CSV header: {multiCsv[0]}");
                Assert(multiCsv[1].Contains("true,true,80,5,\"B, mit Komma\",7,11,false"),
                    $"Multi-page CSV row missing expected escaped values: {multiCsv[1]}");

                // Restore default config cache
                QuestionnaireConfigLoader.ClearCache();
                Debug.Log("QUESTIONNAIRE_JSON_VERIFY_PASS: Default JSON, reduced config, multi-page config, dynamic CSV, and custom safety threshold passed.");
            }
            finally
            {
                InvokeLifecycle(session, "OnDisable");
                InvokeLifecycle(feedback, "OnDisable");
                InvokeLifecycle(logger, "OnDisable");
                QuestionnaireConfigLoader.ClearCache();
                try
                {
                    if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
                }
                catch (Exception) { }
            }
        }

        private static void InvokeLifecycle(object target, string methodName)
        {
            if (target == null) return;
            MethodInfo mi = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            mi?.Invoke(target, null);
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new Exception("QUESTIONNAIRE_JSON_VERIFY_FAIL: " + message);
            }
        }
    }
}
