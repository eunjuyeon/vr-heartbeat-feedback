using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace VRHeartbeatStudy
{
    /// <summary>
    /// Crash-safe per-participant study data logger.
    /// Computes strictly window-bounded 30 s HRV metrics (mean HR, RMSSD, SDNN, pNN50)
    /// per Munoz et al. (2015), logs raw RR intervals and beat events, and exports
    /// ANOVA-ready CSVs + JSON metadata using invariant dot-decimal formatting.
    /// </summary>
    public class StudyDataLogger : MonoBehaviour
    {
        [Serializable]
        public struct EpochMetricsSummary
        {
            public int epochIndex;
            public string epochLabel;
            public float epochDurationSec;
            public int nnCount;
            public int rejectedRrCount;
            public float contactOkPct;
            public float meanHrBpm;
            public float meanRrMs;
            public float rmssdMs;
            public float sdnnMs;
            public float pnn50Pct;
            public float deltaHrBpm;
            public float deltaRmssdMs;
            public float deltaSdnnMs;
            public float presentedBpmMean;
            public bool validEpoch;
            public bool simulatedData;
        }

        [Serializable]
        public struct SubjectiveTrialResponse
        {
            public bool matchedRealHeartbeat;
            public int perceivedHrBpm;
            public int samValence;
            public int samArousal;
            public int fmsSickness;
            public string notes;

            /// <summary>
            /// Dynamic answers keyed by QuestionDefinition.id from questionnaire_config.json.
            /// Kept automatically in sync with the legacy fields above for full backward compatibility.
            /// </summary>
            public Dictionary<string, string> answers;

            public static SubjectiveTrialResponse CreateDefault()
            {
                return CreateDefault(QuestionnaireConfigLoader.ActiveConfig);
            }

            public static SubjectiveTrialResponse CreateDefault(QuestionnaireConfig config)
            {
                QuestionnaireConfig cfg = config ?? QuestionnaireConfig.CreateDefault();
                SubjectiveTrialResponse r = new SubjectiveTrialResponse
                {
                    matchedRealHeartbeat = true,
                    perceivedHrBpm = 70,
                    samValence = 5,
                    samArousal = 4,
                    fmsSickness = 0,
                    notes = string.Empty,
                    answers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                };

                if (cfg.questions != null)
                {
                    for (int i = 0; i < cfg.questions.Count; i++)
                    {
                        QuestionDefinition q = cfg.questions[i];
                        if (q == null || string.IsNullOrEmpty(q.id)) continue;
                        string raw = q.GetDefaultRawValue();
                        r.answers[q.id] = raw;
                        r.SyncToLegacyField(q, raw);
                    }
                }
                return r;
            }

            public SubjectiveTrialResponse Clone()
            {
                SubjectiveTrialResponse copy = this;
                if (answers != null)
                {
                    copy.answers = new Dictionary<string, string>(answers, StringComparer.OrdinalIgnoreCase);
                }
                return copy;
            }

            public void EnsureInitialized(QuestionnaireConfig config)
            {
                QuestionnaireConfig cfg = config ?? QuestionnaireConfigLoader.ActiveConfig;
                bool fromLegacyOnly = answers == null;
                if (fromLegacyOnly)
                {
                    answers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                }

                if (cfg == null || cfg.questions == null) return;

                for (int i = 0; i < cfg.questions.Count; i++)
                {
                    QuestionDefinition q = cfg.questions[i];
                    if (q == null || string.IsNullOrEmpty(q.id)) continue;

                    if (fromLegacyOnly && TryReadLegacyField(q, out string legacyVal))
                    {
                        answers[q.id] = legacyVal;
                    }
                    else if (!answers.ContainsKey(q.id))
                    {
                        string def = q.GetDefaultRawValue();
                        answers[q.id] = def;
                        SyncToLegacyField(q, def);
                    }
                    else
                    {
                        SyncToLegacyField(q, answers[q.id]);
                    }
                }
            }

            public string GetRawValue(QuestionDefinition q)
            {
                if (q == null) return string.Empty;
                if (answers != null && answers.TryGetValue(q.id, out string raw))
                {
                    return raw;
                }
                if (answers == null && TryReadLegacyField(q, out string legacyVal))
                {
                    return legacyVal;
                }
                return q.GetDefaultRawValue();
            }

            public bool GetBool(QuestionDefinition q)
            {
                if (q == null) return false;
                return q.ParseBoolOrDefault(GetRawValue(q));
            }

            public int GetInt(QuestionDefinition q)
            {
                if (q == null) return 0;
                return q.ParseIntOrDefault(GetRawValue(q));
            }

            public string GetString(QuestionDefinition q)
            {
                if (q == null) return string.Empty;
                return GetRawValue(q);
            }

            public void SetBool(QuestionDefinition q, bool value)
            {
                if (q == null || string.IsNullOrEmpty(q.id)) return;
                EnsureAnswerMap();
                string raw = value ? "true" : "false";
                answers[q.id] = raw;
                SyncToLegacyField(q, raw);
            }

            public void SetInt(QuestionDefinition q, int value)
            {
                if (q == null || string.IsNullOrEmpty(q.id)) return;
                EnsureAnswerMap();
                int clamped = Mathf.Clamp(value, q.min, q.max);
                string raw = clamped.ToString(CultureInfo.InvariantCulture);
                answers[q.id] = raw;
                SyncToLegacyField(q, raw);
            }

            public void SetString(QuestionDefinition q, string value)
            {
                if (q == null || string.IsNullOrEmpty(q.id)) return;
                EnsureAnswerMap();
                string raw = value ?? string.Empty;
                answers[q.id] = raw;
                SyncToLegacyField(q, raw);
            }

            private void EnsureAnswerMap()
            {
                if (answers == null)
                {
                    answers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                }
            }

            private bool TryReadLegacyField(QuestionDefinition q, out string raw)
            {
                raw = null;
                if (q == null) return false;
                string id = (q.id ?? string.Empty).Trim().ToLowerInvariant();
                string role = q.NormalizedRole;

                if (role == "discrimination_2afc" || id == "matched_real_heartbeat")
                {
                    raw = matchedRealHeartbeat ? "true" : "false";
                    return true;
                }
                if (role == "perceived_hr" || id == "perceived_hr_bpm")
                {
                    int v = perceivedHrBpm > 0 ? Mathf.Clamp(perceivedHrBpm, q.min, q.max) : q.defaultValue;
                    raw = v.ToString(CultureInfo.InvariantCulture);
                    return true;
                }
                if (id == "sam_valence")
                {
                    int v = samValence > 0 ? Mathf.Clamp(samValence, q.min, q.max) : q.defaultValue;
                    raw = v.ToString(CultureInfo.InvariantCulture);
                    return true;
                }
                if (id == "sam_arousal")
                {
                    int v = samArousal > 0 ? Mathf.Clamp(samArousal, q.min, q.max) : q.defaultValue;
                    raw = v.ToString(CultureInfo.InvariantCulture);
                    return true;
                }
                if (role == "fms_safety" || id == "fms_sickness")
                {
                    int v = Mathf.Clamp(fmsSickness, q.min, q.max);
                    raw = v.ToString(CultureInfo.InvariantCulture);
                    return true;
                }
                return false;
            }

            private void SyncToLegacyField(QuestionDefinition q, string raw)
            {
                if (q == null) return;
                string id = (q.id ?? string.Empty).Trim().ToLowerInvariant();
                string role = q.NormalizedRole;

                if (role == "discrimination_2afc" || id == "matched_real_heartbeat")
                {
                    matchedRealHeartbeat = q.ParseBoolOrDefault(raw);
                }
                else if (role == "perceived_hr" || id == "perceived_hr_bpm")
                {
                    perceivedHrBpm = q.ParseIntOrDefault(raw);
                }
                else if (id == "sam_valence")
                {
                    samValence = q.ParseIntOrDefault(raw);
                }
                else if (id == "sam_arousal")
                {
                    samArousal = q.ParseIntOrDefault(raw);
                }
                else if (role == "fms_safety" || id == "fms_sickness")
                {
                    fmsSickness = q.ParseIntOrDefault(raw);
                }
            }
        }

        [Serializable]
        private class SessionMetadata
        {
            public string participant_id;
            public int latin_square_row;
            public string language;
            public string run_mode;
            public int planned_trials;
            public string condition_order;
            public string started_utc_iso;
            public string ended_utc_iso;
            public string status;
            public string exit_reason;
            public string posture_mode;
            public float baseline_duration_s;
            public float feedback_duration_s;
            public float epoch_duration_s;
            public float washout_duration_s;
            public int completed_trials;
            public string unity_version;
            public string platform;
            public string questionnaire_source;
            public int questionnaire_question_count;
            public string session_notes;
        }

        [Header("Export Path & Validity Settings")]
        [Tooltip("When running inside the Unity Editor, writes to <ProjectRoot>/StudyData/ instead of persistentDataPath.")]
        public bool saveInsideProjectInEditor = true;
        [Tooltip("In desktop standalone builds (macOS/Windows/Linux), saves to Documents/VRHeartbeatStudy_Data instead of hidden Application Support/AppData (falls back to persistentDataPath if access is denied).")]
        public bool saveToDocumentsInStandalone = true;
        [HideInInspector]
        public string overrideRootDirectory = string.Empty;

        [Tooltip("Minimum accepted NN intervals required in a full 30 s epoch (scales proportionally for shorter test epochs).")]
        public int minValidNnFor30s = 15;

        [Range(50f, 100f)]
        public float minContactPct = 85f;

        [Range(0.10f, 0.50f)]
        [Tooltip("Reject RR intervals deviating more than this fraction from the recent median RR.")]
        public float artifactDeviationThreshold = 0.25f;

        public bool IsSessionOpen { get; private set; }
        public string ActiveSessionDirectory { get; private set; }

        private StreamWriter _epochsWriter;
        private StreamWriter _subjectiveWriter;
        private StreamWriter _rrWriter;
        private StreamWriter _eventsWriter;
        private StreamWriter _pointerTaskWriter;
        private SessionMetadata _metadata;
        private QuestionnaireConfig _activeQuestionnaireConfig;

        // Current epoch accumulation state (strictly window-bounded, never leaks across epochs)
        private int _curTrialIndex;
        private StudyConditionSpec _curCondition;
        private string _curPhase = "Idle";
        private int _curEpochIndex = -1;
        private string _curEpochLabel = "-";
        private string _curEpochStartIso;
        private float _curEpochStartUnityTime;

        private readonly List<float> _epochRrMs = new List<float>(128);
        private readonly List<int> _epochPacketBpms = new List<int>(64);
        private readonly List<float> _epochPresentedBpms = new List<float>(128);
        private readonly List<float> _recentValidRrHistory = new List<float>(32);
        private readonly List<float> _pendingShiftRr = new List<float>(4);
        private const int RecentValidRrWindowSize = 7;
        private int _epochRejectedRr;
        private int _epochContactOkCount;
        private int _epochTotalPacketCount;
        private bool _epochSawSimulated;

        // Trial-level baseline T0 reference (reset each condition)
        private float _baselineHrBpm;
        private float _baselineRmssdMs;
        private float _baselineSdnnMs;
        private bool _hasBaselineForTrial;

        public string GetStudyDataRootPath()
        {
            if (!string.IsNullOrWhiteSpace(overrideRootDirectory))
            {
                return Path.GetFullPath(overrideRootDirectory);
            }
#if UNITY_EDITOR
            if (saveInsideProjectInEditor)
            {
                return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "StudyData"));
            }
#endif
#if UNITY_STANDALONE_OSX || UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX
            if (saveToDocumentsInStandalone)
            {
                string docsDir = ResolveDesktopDocumentsDirectory();
                if (!string.IsNullOrWhiteSpace(docsDir))
                {
                    return Path.Combine(docsDir, "VRHeartbeatStudy_Data");
                }
            }
#endif
            return Path.Combine(Application.persistentDataPath, "StudyData");
        }

        private static string ResolveDesktopDocumentsDirectory()
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
#if UNITY_STANDALONE_OSX
            if (string.IsNullOrWhiteSpace(docs))
            {
                docs = Environment.GetEnvironmentVariable("HOME");
            }
            if (!string.IsNullOrWhiteSpace(docs))
            {
                docs = docs.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (!string.Equals(Path.GetFileName(docs), "Documents", StringComparison.OrdinalIgnoreCase))
                {
                    docs = Path.Combine(docs, "Documents");
                }
            }
#endif
            return docs;
        }

        private static string CreateUniqueSessionDirectory(string root, string safeId, string stamp)
        {
            Directory.CreateDirectory(root);
            string folder = Path.Combine(root, $"{safeId}_{stamp}");
            int suffix = 1;
            while (Directory.Exists(folder))
            {
                folder = Path.Combine(root, $"{safeId}_{stamp}_{suffix++}");
            }
            Directory.CreateDirectory(folder);
            return folder;
        }

        public bool StartSession(
            string participantId,
            int latinSquareRow,
            PostureMode postureMode,
            float baselineSec,
            float feedbackSec,
            float epochSec,
            float washoutSec,
            string sessionNotes,
            string runModeName = "FullStudy_4x2",
            int plannedTrials = WilliamsLatinSquare.ConditionCount,
            string customConditionOrder = null,
            QuestionnaireConfig questionnaireConfig = null,
            string languageCode = "de")
        {
            CloseSession("interrupted_by_new_session", "new_session_started");
            _activeQuestionnaireConfig = questionnaireConfig ?? QuestionnaireConfigLoader.ActiveConfig;

            string safeId = SanitizeFileSegment(string.IsNullOrWhiteSpace(participantId) ? "P01" : participantId.Trim());
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string primaryRoot = GetStudyDataRootPath();
            string fallbackRoot = Path.Combine(Application.persistentDataPath, "StudyData");
            string folder;
            try
            {
                folder = CreateUniqueSessionDirectory(primaryRoot, safeId, stamp);
                string probePath = Path.Combine(folder, ".write_test");
                File.WriteAllText(probePath, "ok", Utf8NoBom);
                File.Delete(probePath);
            }
            catch (Exception ex) when (!string.Equals(primaryRoot, fallbackRoot, StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogWarning($"[StudyDataLogger] Could not write to '{primaryRoot}' ({ex.Message}); falling back to '{fallbackRoot}'.");
                folder = CreateUniqueSessionDirectory(fallbackRoot, safeId, stamp);
            }
            ActiveSessionDirectory = folder;

            _recentValidRrHistory.Clear();
            _pendingShiftRr.Clear();
            ClearEpochAccumulators();
            _hasBaselineForTrial = false;

            string orderSummary = !string.IsNullOrWhiteSpace(customConditionOrder)
                ? customConditionOrder
                : WilliamsLatinSquare.FormatSequenceSummary(latinSquareRow);

            _metadata = new SessionMetadata
            {
                participant_id = safeId,
                latin_square_row = latinSquareRow,
                language = string.IsNullOrWhiteSpace(languageCode) ? "de" : languageCode.Trim().ToLowerInvariant(),
                run_mode = string.IsNullOrWhiteSpace(runModeName) ? "FullStudy_4x2" : runModeName,
                planned_trials = Mathf.Max(1, plannedTrials),
                condition_order = orderSummary,
                started_utc_iso = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                ended_utc_iso = string.Empty,
                status = "in_progress",
                exit_reason = string.Empty,
                posture_mode = postureMode.ToString(),
                baseline_duration_s = baselineSec,
                feedback_duration_s = feedbackSec,
                epoch_duration_s = epochSec,
                washout_duration_s = washoutSec,
                completed_trials = 0,
                unity_version = Application.unityVersion,
                platform = Application.platform.ToString(),
                questionnaire_source = _activeQuestionnaireConfig != null ? _activeQuestionnaireConfig.SourceDescription : "default",
                questionnaire_question_count = (_activeQuestionnaireConfig != null && _activeQuestionnaireConfig.questions != null) ? _activeQuestionnaireConfig.questions.Count : 0,
                session_notes = sessionNotes ?? string.Empty
            };

            try
            {
                _epochsWriter = OpenCsvWriter(
                    Path.Combine(folder, "epochs_anova.csv"),
                    "participant_id,latin_square_row,trial_index,condition_code,modality,speed_condition,phase,epoch_index,epoch_label,epoch_start_iso,epoch_duration_s,nn_count,rejected_rr_count,contact_ok_pct,mean_hr_bpm,mean_rr_ms,rmssd_ms,sdnn_ms,pnn50_pct,delta_hr_bpm,delta_rmssd_ms,delta_sdnn_ms,presented_bpm_mean,valid_epoch,simulated_data"
                );
                _subjectiveWriter = OpenCsvWriter(
                    Path.Combine(folder, "subjective_responses.csv"),
                    BuildSubjectiveCsvHeader(_activeQuestionnaireConfig)
                );
                _rrWriter = OpenCsvWriter(
                    Path.Combine(folder, "rr_intervals_raw.csv"),
                    "participant_id,trial_index,condition_code,phase,epoch_index,epoch_label,unity_time_s,utc_iso,packet_seq,bpm_reported,rr_ms,accepted_nn,contact_ok,simulated"
                );
                _eventsWriter = OpenCsvWriter(
                    Path.Combine(folder, "feedback_events.csv"),
                    "participant_id,trial_index,condition_code,modality,speed_condition,phase,epoch_index,unity_time_s,utc_iso,true_bpm,manipulated_bpm,prediction_error_ms,simulated"
                );
                _pointerTaskWriter = OpenCsvWriter(
                    Path.Combine(folder, "pointer_task_events.csv"),
                    "participant_id,trial_index,condition_code,modality,speed,phase,epoch_index,target_index,event_type,unity_time_s,utc_iso,yaw_deg,pitch_deg,distance_m,time_to_first_hit_s,completion_time_s,dwell_duration_s,hand_used"
                );

                WriteMetadataFile();
                IsSessionOpen = true;
                Debug.Log($"[StudyDataLogger] Session opened at: {ActiveSessionDirectory}");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[StudyDataLogger] Failed to open session files: {e.Message}");
                CloseSession("open_failed");
                return false;
            }
        }

        public void BeginEpoch(int trialIndex, StudyConditionSpec condition, string phaseName, int epochIndex, string epochLabel)
        {
            if (!IsSessionOpen) return;

            _curTrialIndex = trialIndex;
            _curCondition = condition;
            _curPhase = phaseName;
            _curEpochIndex = epochIndex;
            _curEpochLabel = epochLabel;
            _curEpochStartIso = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            _curEpochStartUnityTime = Time.unscaledTime;

            if (epochIndex == 0)
            {
                _hasBaselineForTrial = false;
                _baselineHrBpm = 0f;
                _baselineRmssdMs = 0f;
                _baselineSdnnMs = 0f;
                _recentValidRrHistory.Clear();
                _pendingShiftRr.Clear();
            }

            ClearEpochAccumulators();
        }

        public void RecordPolarPacket(PolarHeartRatePacket packet)
        {
            if (!IsSessionOpen || packet == null) return;
            if (_curEpochIndex < 0) return;

            if (packet.bpm > 0)
            {
                _epochPacketBpms.Add(packet.bpm);
                _epochTotalPacketCount++;
                if (packet.contact) _epochContactOkCount++;
                if (packet.simulated) _epochSawSimulated = true;
            }

            if (packet.rr_ms == null || packet.rr_ms.Length == 0) return;

            for (int i = 0; i < packet.rr_ms.Length; i++)
            {
                RecordSingleRR(packet.rr_ms[i], packet.seq, packet.bpm, packet.contact, packet.simulated);
            }
            _rrWriter?.Flush();
        }

        public void RecordSyntheticRRInterval(float rrMs, int reportedBpm)
        {
            if (!IsSessionOpen || _curEpochIndex < 0) return;

            _epochPacketBpms.Add(reportedBpm);
            _epochTotalPacketCount++;
            _epochContactOkCount++;
            _epochSawSimulated = true;

            RecordSingleRR(rrMs, 0, reportedBpm, contactOk: true, simulated: true);
            _rrWriter?.Flush();
        }

        public void RecordFeedbackBeat(float trueBpm, float manipulatedBpm, float predictionErrorMs, bool simulated)
        {
            if (!IsSessionOpen || _curEpochIndex < 0) return;

            if (manipulatedBpm > 0f)
            {
                _epochPresentedBpms.Add(manipulatedBpm);
            }
            if (simulated) _epochSawSimulated = true;

            if (_eventsWriter != null)
            {
                string utcIso = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                string predStr = float.IsNaN(predictionErrorMs) ? "NaN" : F(predictionErrorMs, 2);
                _eventsWriter.WriteLine(string.Join(",",
                    Csv(_metadata.participant_id),
                    I(_curTrialIndex),
                    Csv(_curCondition.ConditionCode),
                    Csv(_curCondition.Modality.ToString()),
                    Csv(_curCondition.Speed.ToString()),
                    Csv(_curPhase),
                    I(_curEpochIndex),
                    F(Time.unscaledTime, 3),
                    Csv(utcIso),
                    F(trueBpm, 2),
                    F(manipulatedBpm, 2),
                    predStr,
                    B(simulated)
                ));
                _eventsWriter.Flush();
            }
        }

        public void RecordPointerTaskEvent(
            int targetIndex,
            string eventType,
            float yawDeg,
            float pitchDeg,
            float distanceM,
            float timeToFirstHitSec,
            float completionTimeSec,
            float dwellDurationSec,
            string handUsed)
        {
            if (!IsSessionOpen || _pointerTaskWriter == null) return;

            string utcIso = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            string firstHitStr = float.IsNaN(timeToFirstHitSec) ? "NaN" : F(timeToFirstHitSec, 3);
            string compTimeStr = float.IsNaN(completionTimeSec) ? "NaN" : F(completionTimeSec, 3);

            _pointerTaskWriter.WriteLine(string.Join(",",
                Csv(_metadata.participant_id),
                I(_curTrialIndex),
                Csv(_curCondition.ConditionCode),
                Csv(_curCondition.Modality.ToString()),
                Csv(_curCondition.Speed.ToString()),
                Csv(_curPhase),
                I(_curEpochIndex),
                I(targetIndex),
                Csv(eventType),
                F(Time.unscaledTime, 3),
                Csv(utcIso),
                F(yawDeg, 2),
                F(pitchDeg, 2),
                F(distanceM, 2),
                firstHitStr,
                compTimeStr,
                F(dwellDurationSec, 3),
                Csv(handUsed ?? string.Empty)
            ));
            _pointerTaskWriter.Flush();
        }

        public EpochMetricsSummary FinalizeEpoch(float configuredEpochDurationSec)
        {
            EpochMetricsSummary summary = ComputeCurrentEpochMetrics(configuredEpochDurationSec);

            if (!IsSessionOpen) return summary;

            if (_curEpochIndex == 0)
            {
                _baselineHrBpm = summary.meanHrBpm;
                _baselineRmssdMs = summary.rmssdMs;
                _baselineSdnnMs = summary.sdnnMs;
                _hasBaselineForTrial = summary.nnCount > 0 || summary.meanHrBpm > 0f;
                summary.deltaHrBpm = 0f;
                summary.deltaRmssdMs = 0f;
                summary.deltaSdnnMs = 0f;
            }
            else if (_hasBaselineForTrial && summary.meanHrBpm > 0f)
            {
                summary.deltaHrBpm = summary.meanHrBpm - _baselineHrBpm;
                summary.deltaRmssdMs = summary.rmssdMs - _baselineRmssdMs;
                summary.deltaSdnnMs = summary.sdnnMs - _baselineSdnnMs;
            }

            if (_epochsWriter != null)
            {
                _epochsWriter.WriteLine(string.Join(",",
                    Csv(_metadata.participant_id),
                    I(_metadata.latin_square_row),
                    I(_curTrialIndex),
                    Csv(_curCondition.ConditionCode),
                    Csv(_curCondition.Modality.ToString()),
                    Csv(_curCondition.Speed.ToString()),
                    Csv(_curPhase),
                    I(summary.epochIndex),
                    Csv(summary.epochLabel),
                    Csv(_curEpochStartIso),
                    F(summary.epochDurationSec, 2),
                    I(summary.nnCount),
                    I(summary.rejectedRrCount),
                    F(summary.contactOkPct, 1),
                    F(summary.meanHrBpm, 2),
                    F(summary.meanRrMs, 2),
                    F(summary.rmssdMs, 2),
                    F(summary.sdnnMs, 2),
                    F(summary.pnn50Pct, 1),
                    F(summary.deltaHrBpm, 2),
                    F(summary.deltaRmssdMs, 2),
                    F(summary.deltaSdnnMs, 2),
                    F(summary.presentedBpmMean, 2),
                    B(summary.validEpoch),
                    B(summary.simulatedData)
                ));
                _epochsWriter.Flush();
            }

            _curEpochIndex = -1;
            ClearEpochAccumulators();
            return summary;
        }

        public static string BuildSubjectiveCsvHeader(QuestionnaireConfig config)
        {
            QuestionnaireConfig cfg = config ?? QuestionnaireConfigLoader.ActiveConfig;
            List<string> cols = new List<string>(20)
            {
                "participant_id",
                "latin_square_row",
                "trial_index",
                "condition_code",
                "modality",
                "speed_condition"
            };

            if (cfg != null && cfg.questions != null)
            {
                for (int i = 0; i < cfg.questions.Count; i++)
                {
                    QuestionDefinition q = cfg.questions[i];
                    if (q == null || string.IsNullOrEmpty(q.id)) continue;

                    cols.Add(q.id);
                    string role = q.NormalizedRole;
                    if (role == "discrimination_2afc")
                    {
                        cols.Add("discrimination_correct");
                    }
                    else if (role == "perceived_hr")
                    {
                        cols.Add("actual_trial_mean_hr_bpm");
                        cols.Add("presented_trial_mean_hr_bpm");
                        cols.Add("perceived_minus_actual_bpm");
                    }
                }
            }

            cols.Add("washout_duration_s");
            cols.Add("submitted_iso");
            cols.Add("notes");
            return string.Join(",", cols);
        }

        public void RecordSubjectiveResponse(
            int trialIndex,
            StudyConditionSpec condition,
            float actualTrialMeanHrBpm,
            float presentedTrialMeanHrBpm,
            SubjectiveTrialResponse response,
            float washoutDurationSec)
        {
            if (!IsSessionOpen || _subjectiveWriter == null) return;

            QuestionnaireConfig cfg = _activeQuestionnaireConfig ?? QuestionnaireConfigLoader.ActiveConfig;
            response.EnsureInitialized(cfg);

            bool isRealCondition = condition.Speed == FeedbackSpeed.Real_Normal;
            List<string> cells = new List<string>(20)
            {
                Csv(_metadata.participant_id),
                I(_metadata.latin_square_row),
                I(trialIndex),
                Csv(condition.ConditionCode),
                Csv(condition.Modality.ToString()),
                Csv(condition.Speed.ToString())
            };

            if (cfg != null && cfg.questions != null)
            {
                for (int i = 0; i < cfg.questions.Count; i++)
                {
                    QuestionDefinition q = cfg.questions[i];
                    if (q == null || string.IsNullOrEmpty(q.id)) continue;

                    switch (q.ParsedType)
                    {
                        case QuestionInputType.Binary:
                            cells.Add(B(response.GetBool(q)));
                            break;
                        case QuestionInputType.Choice:
                            cells.Add(Csv(response.GetString(q)));
                            break;
                        default:
                            cells.Add(I(response.GetInt(q)));
                            break;
                    }

                    string role = q.NormalizedRole;
                    if (role == "discrimination_2afc")
                    {
                        bool matched = response.GetBool(q);
                        bool discriminationCorrect = isRealCondition == matched;
                        cells.Add(B(discriminationCorrect));
                    }
                    else if (role == "perceived_hr")
                    {
                        int perceivedHr = response.GetInt(q);
                        float perceivedMinusActual = actualTrialMeanHrBpm > 0f
                            ? (perceivedHr - actualTrialMeanHrBpm)
                            : 0f;
                        cells.Add(F(actualTrialMeanHrBpm, 2));
                        cells.Add(F(presentedTrialMeanHrBpm, 2));
                        cells.Add(F(perceivedMinusActual, 2));
                    }
                }
            }

            cells.Add(F(washoutDurationSec, 1));
            cells.Add(Csv(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)));
            cells.Add(Csv(response.notes));

            _subjectiveWriter.WriteLine(string.Join(",", cells));
            _subjectiveWriter.Flush();

            _metadata.completed_trials = Mathf.Max(_metadata.completed_trials, trialIndex);
            WriteMetadataFile();
        }

        public void GetLiveEpochStats(out int nnCount, out float meanHrBpm, out float rmssdMs)
        {
            EpochMetricsSummary s = ComputeCurrentEpochMetrics(Mathf.Max(1f, Time.unscaledTime - _curEpochStartUnityTime));
            nnCount = s.nnCount;
            meanHrBpm = s.meanHrBpm;
            rmssdMs = s.rmssdMs;
        }

        public void CloseSession(string finalStatus = "completed", string exitReason = "")
        {
            if (!IsSessionOpen) return;

            if (_metadata != null)
            {
                _metadata.status = finalStatus;
                _metadata.exit_reason = exitReason ?? string.Empty;
                _metadata.ended_utc_iso = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                WriteMetadataFile();
            }

            SafeCloseWriter(ref _epochsWriter);
            SafeCloseWriter(ref _subjectiveWriter);
            SafeCloseWriter(ref _rrWriter);
            SafeCloseWriter(ref _eventsWriter);
            SafeCloseWriter(ref _pointerTaskWriter);
            IsSessionOpen = false;
            _curEpochIndex = -1;
        }

        private void OnDisable()
        {
            if (IsSessionOpen) CloseSession("closed_on_disable", "component_disabled");
        }

        private void OnApplicationQuit()
        {
            if (IsSessionOpen) CloseSession("closed_on_quit", "application_quit");
        }

        private void RecordSingleRR(float rrMs, int seq, int reportedBpm, bool contactOk, bool simulated)
        {
            bool physValid = rrMs >= 300f && rrMs <= 2000f;
            float bpmRr = (reportedBpm >= 35 && reportedBpm <= 210) ? (60000f / reportedBpm) : 0f;
            bool bpmPlausible = (bpmRr <= 0f) || (rrMs >= 0.55f * bpmRr && rrMs <= 1.55f * bpmRr);

            bool artifactValid = true;
            if (physValid)
            {
                if (!bpmPlausible)
                {
                    artifactValid = false;
                }
                else if (_recentValidRrHistory.Count >= 3)
                {
                    float med = ComputeMedian(_recentValidRrHistory);
                    float last = _recentValidRrHistory[_recentValidRrHistory.Count - 1];
                    bool matchesMed = med <= 0f || (Mathf.Abs(rrMs - med) / med <= artifactDeviationThreshold);
                    bool smoothLast = last <= 0f || (Mathf.Abs(rrMs - last) / last <= artifactDeviationThreshold);
                    artifactValid = matchesMed || smoothLast;
                }
            }

            bool accepted = physValid && artifactValid;
            if (accepted)
            {
                _epochRrMs.Add(rrMs);
                _recentValidRrHistory.Add(rrMs);
                if (_recentValidRrHistory.Count > RecentValidRrWindowSize)
                {
                    _recentValidRrHistory.RemoveAt(0);
                }
                _pendingShiftRr.Clear();
            }
            else
            {
                if (physValid && bpmPlausible)
                {
                    if (_pendingShiftRr.Count == 0 ||
                        Mathf.Abs(rrMs - _pendingShiftRr[_pendingShiftRr.Count - 1]) / _pendingShiftRr[_pendingShiftRr.Count - 1] <= 0.20f)
                    {
                        _pendingShiftRr.Add(rrMs);
                    }
                    else
                    {
                        _pendingShiftRr.Clear();
                        _pendingShiftRr.Add(rrMs);
                    }

                    if (_pendingShiftRr.Count >= 3)
                    {
                        _recentValidRrHistory.Clear();
                        _recentValidRrHistory.AddRange(_pendingShiftRr);
                        _pendingShiftRr.Clear();
                        accepted = true;
                        _epochRrMs.Add(rrMs);
                    }
                }
                else
                {
                    _pendingShiftRr.Clear();
                }

                if (!accepted)
                {
                    _epochRejectedRr++;
                }
            }

            if (_rrWriter != null)
            {
                _rrWriter.WriteLine(string.Join(",",
                    Csv(_metadata.participant_id),
                    I(_curTrialIndex),
                    Csv(_curCondition.ConditionCode),
                    Csv(_curPhase),
                    I(_curEpochIndex),
                    Csv(_curEpochLabel),
                    F(Time.unscaledTime, 3),
                    Csv(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)),
                    I(seq),
                    I(reportedBpm),
                    F(rrMs, 2),
                    B(accepted),
                    B(contactOk),
                    B(simulated)
                ));
            }
        }

        private EpochMetricsSummary ComputeCurrentEpochMetrics(float targetDurationSec)
        {
            int n = _epochRrMs.Count;
            float elapsed = Mathf.Max(0.1f, Time.unscaledTime - _curEpochStartUnityTime);
            float contactPct = _epochTotalPacketCount > 0
                ? (_epochContactOkCount / (float)_epochTotalPacketCount) * 100f
                : 0f;

            float meanRr = 0f;
            float meanHr = 0f;
            float rmssd = 0f;
            float sdnn = 0f;
            float pnn50 = 0f;

            if (n >= 1)
            {
                double sumRr = 0.0;
                for (int i = 0; i < n; i++) sumRr += _epochRrMs[i];
                meanRr = (float)(sumRr / n);
                meanHr = meanRr > 0f ? 60000f / meanRr : 0f;
            }
            else if (_epochPacketBpms.Count > 0)
            {
                double sumBpm = 0.0;
                for (int i = 0; i < _epochPacketBpms.Count; i++) sumBpm += _epochPacketBpms[i];
                meanHr = (float)(sumBpm / _epochPacketBpms.Count);
            }

            if (n >= 2)
            {
                double sumSqDiff = 0.0;
                int nn50 = 0;
                for (int i = 0; i < n - 1; i++)
                {
                    double diff = _epochRrMs[i + 1] - _epochRrMs[i];
                    sumSqDiff += diff * diff;
                    if (Math.Abs(diff) > 50.0) nn50++;
                }
                rmssd = (float)Math.Sqrt(sumSqDiff / (n - 1));
                pnn50 = (nn50 / (float)(n - 1)) * 100f;

                double sumVar = 0.0;
                for (int i = 0; i < n; i++)
                {
                    double d = _epochRrMs[i] - meanRr;
                    sumVar += d * d;
                }
                sdnn = (float)Math.Sqrt(sumVar / (n - 1));
            }

            float presentedMean = 0f;
            if (_epochPresentedBpms.Count > 0)
            {
                double sumPres = 0.0;
                for (int i = 0; i < _epochPresentedBpms.Count; i++) sumPres += _epochPresentedBpms[i];
                presentedMean = (float)(sumPres / _epochPresentedBpms.Count);
            }

            int requiredNn = targetDurationSec >= 25f
                ? minValidNnFor30s
                : Mathf.Max(2, Mathf.RoundToInt(minValidNnFor30s * (targetDurationSec / 30f)));
            bool validEpoch = n >= requiredNn && contactPct >= minContactPct;

            return new EpochMetricsSummary
            {
                epochIndex = _curEpochIndex,
                epochLabel = _curEpochLabel,
                epochDurationSec = elapsed,
                nnCount = n,
                rejectedRrCount = _epochRejectedRr,
                contactOkPct = contactPct,
                meanHrBpm = meanHr,
                meanRrMs = meanRr,
                rmssdMs = rmssd,
                sdnnMs = sdnn,
                pnn50Pct = pnn50,
                deltaHrBpm = 0f,
                deltaRmssdMs = 0f,
                deltaSdnnMs = 0f,
                presentedBpmMean = presentedMean,
                validEpoch = validEpoch,
                simulatedData = _epochSawSimulated
            };
        }

        private void ClearEpochAccumulators()
        {
            _epochRrMs.Clear();
            _epochPacketBpms.Clear();
            _epochPresentedBpms.Clear();
            _epochRejectedRr = 0;
            _epochContactOkCount = 0;
            _epochTotalPacketCount = 0;
            _epochSawSimulated = false;
        }

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private void WriteMetadataFile()
        {
            if (_metadata == null || string.IsNullOrEmpty(ActiveSessionDirectory)) return;
            string json = JsonUtility.ToJson(_metadata, true);
            File.WriteAllText(Path.Combine(ActiveSessionDirectory, "session_metadata.json"), json, Utf8NoBom);
        }

        private static StreamWriter OpenCsvWriter(string path, string headerLine)
        {
            StreamWriter w = new StreamWriter(path, append: false, Utf8NoBom);
            w.WriteLine(headerLine);
            w.Flush();
            return w;
        }

        private static void SafeCloseWriter(ref StreamWriter writer)
        {
            if (writer == null) return;
            try
            {
                writer.Flush();
                writer.Dispose();
            }
            catch { /* ignore on shutdown */ }
            writer = null;
        }

        private static float ComputeMedian(List<float> values)
        {
            List<float> copy = new List<float>(values);
            copy.Sort();
            int mid = copy.Count / 2;
            return (copy.Count % 2 == 1) ? copy[mid] : 0.5f * (copy[mid - 1] + copy[mid]);
        }

        private static string SanitizeFileSegment(string input)
        {
            StringBuilder sb = new StringBuilder(input.Length);
            foreach (char c in input)
            {
                sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            }
            return sb.ToString();
        }

        private static string Csv(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            if (value.Contains(",") || value.Contains("\"") || value.Contains("\n") || value.Contains("\r"))
            {
                return "\"" + value.Replace("\"", "\"\"") + "\"";
            }
            return value;
        }

        private static string F(float value, int decimals)
        {
            return value.ToString("F" + decimals, CultureInfo.InvariantCulture);
        }

        private static string I(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static string B(bool value)
        {
            return value ? "true" : "false";
        }
    }
}
