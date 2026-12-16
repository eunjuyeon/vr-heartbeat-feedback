using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace VRHeartbeatStudy
{
    public enum QuestionInputType
    {
        Binary = 0,
        Slider = 1,
        Likert = 2,
        Choice = 3
    }

    [Serializable]
    public class QuestionDefinition
    {
        /// <summary>
        /// Unique identifier used as CSV column name in subjective_responses.csv.
        /// </summary>
        public string id;

        /// <summary>
        /// One of: "binary", "slider", "likert", "choice".
        /// </summary>
        public string type;

        /// <summary>
        /// Question text shown on the in-VR board (automatic numbering "1. ", "2. ", ... is prepended).
        /// </summary>
        public string prompt;

        /// <summary>
        /// Short label shown in the desktop Experimenter Console (optional; defaults to prompt/id).
        /// </summary>
        public string consoleLabel;

        /// <summary>
        /// Optional unit suffix displayed next to slider values (e.g. "BPM" or "/ 20").
        /// </summary>
        public string unit;

        // Binary options
        public string yesLabel;
        public string noLabel;
        public bool defaultBool;

        // Slider / Likert numeric range
        public int min;
        public int max;
        public int step;
        public int buttonStep;
        public int keyboardStep;
        public int defaultValue;
        public string minusLabel;
        public string plusLabel;
        public string[] ticks;

        // Choice options
        public string[] options;
        public string defaultOption;

        /// <summary>
        /// Optional special study role:
        /// - "discrimination_2afc": logs discrimination_correct & debrief accuracy
        /// - "perceived_hr": logs actual/presented HR & perceived_minus_actual_bpm
        /// - "fms_safety": highlights warning & triggers safety confirmation at >= threshold
        /// Leave empty for standard custom questions.
        /// </summary>
        public string role;

        /// <summary>
        /// Optional warning/abort threshold (used when role == "fms_safety", or for slider warning styling).
        /// Set <= 0 to disable or fall back to StudySessionManager.fmsSafetyAbortThreshold for fms_safety.
        /// </summary>
        public int safetyWarningThreshold;

        public QuestionInputType ParsedType
        {
            get
            {
                string t = (type ?? string.Empty).Trim().ToLowerInvariant();
                switch (t)
                {
                    case "binary":
                    case "bool":
                    case "boolean":
                    case "yesno":
                    case "2afc":
                        return QuestionInputType.Binary;
                    case "slider":
                    case "range":
                        return QuestionInputType.Slider;
                    case "choice":
                    case "select":
                    case "options":
                        return QuestionInputType.Choice;
                    default:
                        return QuestionInputType.Likert;
                }
            }
        }

        public string NormalizedRole => (role ?? string.Empty).Trim().ToLowerInvariant();

        public string GetConsoleLabel()
        {
            if (!string.IsNullOrWhiteSpace(consoleLabel)) return consoleLabel.Trim();
            if (!string.IsNullOrWhiteSpace(prompt))
            {
                string p = prompt.Trim();
                return p.Length > 26 ? p.Substring(0, 26) + "…" : p;
            }
            return id ?? "Question";
        }

        public string GetDefaultRawValue()
        {
            switch (ParsedType)
            {
                case QuestionInputType.Binary:
                    return defaultBool ? "true" : "false";
                case QuestionInputType.Choice:
                    if (options != null && options.Length > 0)
                    {
                        if (!string.IsNullOrEmpty(defaultOption))
                        {
                            for (int i = 0; i < options.Length; i++)
                            {
                                if (string.Equals(options[i], defaultOption, StringComparison.Ordinal))
                                {
                                    return options[i];
                                }
                            }
                        }
                        return options[0];
                    }
                    return string.Empty;
                default:
                    return Mathf.Clamp(defaultValue, min, max).ToString(CultureInfo.InvariantCulture);
            }
        }

        public int GetChoiceIndex(string rawValue)
        {
            if (options == null || options.Length == 0) return 0;
            if (!string.IsNullOrEmpty(rawValue))
            {
                for (int i = 0; i < options.Length; i++)
                {
                    if (string.Equals(options[i], rawValue, StringComparison.Ordinal))
                    {
                        return i;
                    }
                }
            }
            return 0;
        }

        public string FormatValueForRowHeader(string rawValue)
        {
            switch (ParsedType)
            {
                case QuestionInputType.Binary:
                    return string.Empty;
                case QuestionInputType.Slider:
                {
                    int v = ParseIntOrDefault(rawValue);
                    if (string.IsNullOrWhiteSpace(unit))
                    {
                        return v.ToString(CultureInfo.InvariantCulture);
                    }
                    return $"{v} {unit.Trim()}";
                }
                case QuestionInputType.Likert:
                {
                    int v = ParseIntOrDefault(rawValue);
                    if (!string.IsNullOrWhiteSpace(unit))
                    {
                        return $"{v} {unit.Trim()}";
                    }
                    return $"{v} / {max}";
                }
                case QuestionInputType.Choice:
                {
                    int idx = GetChoiceIndex(rawValue);
                    return (options != null && idx < options.Length) ? options[idx] : (rawValue ?? string.Empty);
                }
                default:
                    return rawValue ?? string.Empty;
            }
        }

        public bool ParseBoolOrDefault(string rawValue)
        {
            if (string.IsNullOrEmpty(rawValue)) return defaultBool;
            string s = rawValue.Trim().ToLowerInvariant();
            if (s == "true" || s == "1" || s == "yes" || s == "ja") return true;
            if (s == "false" || s == "0" || s == "no" || s == "nein") return false;
            return defaultBool;
        }

        public int ParseIntOrDefault(string rawValue)
        {
            if (!string.IsNullOrEmpty(rawValue) &&
                int.TryParse(rawValue.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                return Mathf.Clamp(parsed, min, max);
            }
            return Mathf.Clamp(defaultValue, min, max);
        }

        public void Normalize(int index)
        {
            id = SanitizeId(id, index);
            prompt = string.IsNullOrWhiteSpace(prompt) ? id : prompt.Trim();

            switch (ParsedType)
            {
                case QuestionInputType.Binary:
                    type = "binary";
                    if (string.IsNullOrWhiteSpace(yesLabel)) yesLabel = "JA";
                    if (string.IsNullOrWhiteSpace(noLabel)) noLabel = "NEIN";
                    break;

                case QuestionInputType.Slider:
                    type = "slider";
                    if (max <= min)
                    {
                        min = 0;
                        max = 10;
                    }
                    step = Mathf.Max(1, step);
                    buttonStep = buttonStep > 0 ? buttonStep : step;
                    keyboardStep = keyboardStep > 0 ? keyboardStep : step;
                    defaultValue = Mathf.Clamp(defaultValue, min, max);
                    if (string.IsNullOrWhiteSpace(minusLabel))
                    {
                        minusLabel = buttonStep == 1 ? "-" : $"-{buttonStep}";
                    }
                    if (string.IsNullOrWhiteSpace(plusLabel))
                    {
                        plusLabel = buttonStep == 1 ? "+" : $"+{buttonStep}";
                    }
                    break;

                case QuestionInputType.Choice:
                    type = "choice";
                    if (options == null || options.Length == 0)
                    {
                        options = new[] { "Option 1", "Option 2" };
                    }
                    else
                    {
                        for (int i = 0; i < options.Length; i++)
                        {
                            if (string.IsNullOrWhiteSpace(options[i]))
                            {
                                options[i] = $"Option {i + 1}";
                            }
                            else
                            {
                                options[i] = options[i].Trim();
                            }
                        }
                    }
                    if (string.IsNullOrWhiteSpace(defaultOption))
                    {
                        defaultOption = options[0];
                    }
                    break;

                default:
                    type = "likert";
                    if (min == 0 && max == 0)
                    {
                        min = 1;
                        max = 9;
                    }
                    if (max < min)
                    {
                        int tmp = min;
                        min = max;
                        max = tmp;
                    }
                    if (max - min > 12)
                    {
                        max = min + 12;
                    }
                    step = 1;
                    buttonStep = 1;
                    keyboardStep = 1;
                    defaultValue = Mathf.Clamp(defaultValue, min, max);
                    break;
            }
        }

        private static string SanitizeId(string rawId, int index)
        {
            if (string.IsNullOrWhiteSpace(rawId))
            {
                return $"question_{index + 1}";
            }

            StringBuilder sb = new StringBuilder(rawId.Length);
            string trimmed = rawId.Trim();
            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                {
                    sb.Append(c);
                }
                else if (char.IsWhiteSpace(c))
                {
                    sb.Append('_');
                }
            }
            return sb.Length > 0 ? sb.ToString() : $"question_{index + 1}";
        }
    }

    [Serializable]
    public class QuestionnaireConfig
    {
        public string subHeader;
        public string submitButtonLabel;
        public string submitLastTrialButtonLabel;
        public string abortButtonLabel;
        public string prevPageButtonLabel;
        public string nextPageButtonLabel;
        public int itemsPerPage = 5;
        public List<QuestionDefinition> questions = new List<QuestionDefinition>();

        [NonSerialized] public string SourceDescription = "built-in default";

        public int EffectiveItemsPerPage => Mathf.Clamp(itemsPerPage <= 0 ? 5 : itemsPerPage, 1, 6);

        public QuestionDefinition FindByRole(string role)
        {
            if (questions == null || string.IsNullOrWhiteSpace(role)) return null;
            string target = role.Trim().ToLowerInvariant();
            for (int i = 0; i < questions.Count; i++)
            {
                if (questions[i] != null && questions[i].NormalizedRole == target)
                {
                    return questions[i];
                }
            }
            return null;
        }

        public QuestionDefinition FindById(string id)
        {
            if (questions == null || string.IsNullOrWhiteSpace(id)) return null;
            for (int i = 0; i < questions.Count; i++)
            {
                if (questions[i] != null && string.Equals(questions[i].id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return questions[i];
                }
            }
            return null;
        }

        public void Normalize()
        {
            if (string.IsNullOrWhiteSpace(subHeader))
                subHeader = "Bitte bewerten Sie den soeben erlebten Durchgang (ohne Zeitdruck):";
            if (string.IsNullOrWhiteSpace(submitButtonLabel))
                submitButtonLabel = "Antworten speichern & weiter";
            if (string.IsNullOrWhiteSpace(submitLastTrialButtonLabel))
                submitLastTrialButtonLabel = "Speichern & Testlauf abschließen";
            if (string.IsNullOrWhiteSpace(abortButtonLabel))
                abortButtonLabel = "Abbrechen (Exit)";
            if (string.IsNullOrWhiteSpace(prevPageButtonLabel))
                prevPageButtonLabel = "← Zurück";
            if (string.IsNullOrWhiteSpace(nextPageButtonLabel))
                nextPageButtonLabel = "Weiter →";

            itemsPerPage = Mathf.Clamp(itemsPerPage <= 0 ? 5 : itemsPerPage, 1, 6);

            if (questions == null)
            {
                questions = new List<QuestionDefinition>();
            }

            HashSet<string> usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = questions.Count - 1; i >= 0; i--)
            {
                if (questions[i] == null)
                {
                    questions.RemoveAt(i);
                }
            }

            for (int i = 0; i < questions.Count; i++)
            {
                questions[i].Normalize(i);
                string baseId = questions[i].id;
                string candidate = baseId;
                int suffix = 2;
                while (!usedIds.Add(candidate))
                {
                    candidate = $"{baseId}_{suffix}";
                    suffix++;
                }
                questions[i].id = candidate;
            }
        }

        public static QuestionnaireConfig CreateDefault()
        {
            QuestionnaireConfig cfg = new QuestionnaireConfig
            {
                subHeader = "Bitte bewerten Sie den soeben erlebten Durchgang (ohne Zeitdruck):",
                submitButtonLabel = "Antworten speichern & weiter",
                submitLastTrialButtonLabel = "Speichern & Testlauf abschließen",
                abortButtonLabel = "Abbrechen (Exit)",
                prevPageButtonLabel = "← Zurück",
                nextPageButtonLabel = "Weiter →",
                itemsPerPage = 5,
                SourceDescription = "built-in default",
                questions = new List<QuestionDefinition>
                {
                    new QuestionDefinition
                    {
                        id = "matched_real_heartbeat",
                        type = "binary",
                        prompt = "Passte das Feedback zu Ihrem eigenen Herzschlag?",
                        consoleLabel = "Matched Heartbeat?",
                        yesLabel = "JA — Echt",
                        noLabel = "NEIN — Verändert",
                        defaultBool = true,
                        role = "discrimination_2afc"
                    },
                    new QuestionDefinition
                    {
                        id = "perceived_hr_bpm",
                        type = "slider",
                        prompt = "Geschätzter eigener Puls (30–140 BPM)",
                        consoleLabel = "Perceived HR",
                        unit = "BPM",
                        min = 30,
                        max = 140,
                        step = 1,
                        buttonStep = 5,
                        keyboardStep = 2,
                        defaultValue = 70,
                        minusLabel = "-5",
                        plusLabel = "+5",
                        ticks = new[] { "30", "60", "90", "115", "140 BPM" },
                        role = "perceived_hr"
                    },
                    new QuestionDefinition
                    {
                        id = "sam_valence",
                        type = "likert",
                        prompt = "Stimmung / Valenz (1 unangenehm – 9 angenehm)",
                        consoleLabel = "SAM Valence",
                        min = 1,
                        max = 9,
                        defaultValue = 5
                    },
                    new QuestionDefinition
                    {
                        id = "sam_arousal",
                        type = "likert",
                        prompt = "Aufregung / Arousal (1 ruhig – 9 sehr aufgeregt)",
                        consoleLabel = "SAM Arousal",
                        min = 1,
                        max = 9,
                        defaultValue = 4
                    },
                    new QuestionDefinition
                    {
                        id = "fms_sickness",
                        type = "slider",
                        prompt = "Unwohlsein / Übelkeit (FMS)",
                        consoleLabel = "FMS Sickness",
                        unit = "/ 20",
                        min = 0,
                        max = 20,
                        step = 1,
                        buttonStep = 1,
                        keyboardStep = 1,
                        defaultValue = 0,
                        minusLabel = "-",
                        plusLabel = "+",
                        ticks = new[] { "0 kein", "5 leicht", "10 mäßig", "15 stark", "20 extrem" },
                        role = "fms_safety",
                        safetyWarningThreshold = 12
                    }
                }
            };
            cfg.Normalize();
            return cfg;
        }
    }

    /// <summary>
    /// Loads the inter-block questionnaire definition from JSON.
    /// Search order:
    /// 1. Optional runtime override in Application.persistentDataPath/questionnaire_config.json
    /// 2. Optional Desktop standalone override in ~/Documents/VRHeartbeatStudy_Data/questionnaire_config.json
    /// 3. Unity Editor direct file Assets/Resources/Study/questionnaire_config.json (picks up live edits immediately)
    /// 4. Bundled Resources/Study/questionnaire_config.json (works on all platforms including Quest 3S APK)
    /// 5. Built-in 5-question fallback
    /// </summary>
    public static class QuestionnaireConfigLoader
    {
        public const string ResourcePath = "Study/questionnaire_config";
        public const string FileName = "questionnaire_config.json";
        public const string ResourcePathEn = "Study/questionnaire_config_en";
        public const string FileNameEn = "questionnaire_config_en.json";

        private static QuestionnaireConfig s_Cached;
        private static StudyLanguage s_CachedLanguage = StudyLanguage.German;

        public static QuestionnaireConfig ActiveConfig => s_Cached ?? Load(forceReload: false, language: s_CachedLanguage);

        public static QuestionnaireConfig Load(bool forceReload = false, StudyLanguage language = StudyLanguage.German)
        {
            if (!forceReload && s_Cached != null && s_CachedLanguage == language)
            {
                return s_Cached;
            }

            s_CachedLanguage = language;

            // When English is selected, check English override/resource first before falling back to default
            if (language == StudyLanguage.English)
            {
                if (TryLoadByNames(FileNameEn, ResourcePathEn, out QuestionnaireConfig loadedEn))
                {
                    s_Cached = loadedEn;
                    return s_Cached;
                }
            }

            if (TryLoadByNames(FileName, ResourcePath, out QuestionnaireConfig loaded))
            {
                s_Cached = loaded;
                return s_Cached;
            }

            // Fallback
            Debug.LogWarning($"[QuestionnaireConfigLoader] Could not load {FileName}; using built-in default questions.");
            s_Cached = QuestionnaireConfig.CreateDefault();
            return s_Cached;
        }

        private static bool TryLoadByNames(string fileName, string resourcePath, out QuestionnaireConfig loaded)
        {
            loaded = null;

            // 1. Runtime override in persistentDataPath (Quest 3S / Desktop override without rebuild)
            string persistentOverride = Path.Combine(Application.persistentDataPath, fileName);
            if (TryLoadFile(persistentOverride, $"override ({persistentOverride})", out loaded))
            {
                return true;
            }

#if !UNITY_EDITOR && (UNITY_STANDALONE_OSX || UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX)
            // 2. Desktop standalone override in ~/Documents/VRHeartbeatStudy_Data/<fileName>
            try
            {
                string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (!string.IsNullOrEmpty(docs))
                {
                    string docsOverride = Path.Combine(docs, "VRHeartbeatStudy_Data", fileName);
                    if (TryLoadFile(docsOverride, $"documents override ({docsOverride})", out loaded))
                    {
                        return true;
                    }
                }
            }
            catch (Exception)
            {
                // Ignore if MyDocuments is unavailable
            }
#endif

#if UNITY_EDITOR
            // 3. Direct file read in Editor so manual JSON edits apply immediately without waiting for reimport
            string editorFile = Path.Combine(Application.dataPath, "Resources", "Study", fileName);
            if (TryLoadFile(editorFile, $"Assets/Resources/Study/{fileName}", out loaded))
            {
                return true;
            }
#endif

            // 4. Bundled Resources TextAsset (works synchronously on Quest 3S Android APK & Desktop)
            TextAsset asset = Resources.Load<TextAsset>(resourcePath);
            if (asset != null && !string.IsNullOrWhiteSpace(asset.text))
            {
                if (TryParseJson(asset.text, $"Resources/{resourcePath}.json", out loaded))
                {
                    return true;
                }
            }

            return false;
        }

        public static QuestionnaireConfig LoadFromJson(string json, string sourceLabel = "inline JSON")
        {
            if (TryParseJson(json, sourceLabel, out QuestionnaireConfig parsed))
            {
                return parsed;
            }
            return QuestionnaireConfig.CreateDefault();
        }

        public static void SetActiveConfigForTesting(QuestionnaireConfig config)
        {
            if (config != null)
            {
                config.Normalize();
            }
            s_Cached = config;
        }

        public static void ClearCache()
        {
            s_Cached = null;
        }

        private static bool TryLoadFile(string path, string sourceLabel, out QuestionnaireConfig config)
        {
            config = null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;

            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                return TryParseJson(json, sourceLabel, out config);
            }
            catch (Exception e)
            {
                Debug.LogError($"[QuestionnaireConfigLoader] Failed to read {path}: {e.Message}");
                return false;
            }
        }

        private static bool TryParseJson(string json, string sourceLabel, out QuestionnaireConfig config)
        {
            config = null;
            if (string.IsNullOrWhiteSpace(json)) return false;

            try
            {
                QuestionnaireConfig parsed = JsonUtility.FromJson<QuestionnaireConfig>(json);
                if (parsed == null)
                {
                    Debug.LogError($"[QuestionnaireConfigLoader] JSON parsed to null from {sourceLabel}.");
                    return false;
                }
                parsed.Normalize();
                parsed.SourceDescription = sourceLabel;
                config = parsed;
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[QuestionnaireConfigLoader] Invalid JSON in {sourceLabel}: {e.Message}");
                return false;
            }
        }
    }
}
