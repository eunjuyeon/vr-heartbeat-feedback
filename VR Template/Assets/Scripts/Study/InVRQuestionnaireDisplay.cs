using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

namespace VRHeartbeatStudy
{
    /// <summary>
    /// World-space VR questionnaire board anchored at Questionnaire_UIAnchor (2.2 m eye level).
    /// Displays post-condition DVs (2AFC, Perceived HR 30-140 BPM, SAM Valence/Arousal 1-9, FMS 0-20)
    /// synchronized with StudySessionManager and navigable via Right VR Controller thumbstick + trigger.
    /// Hidden during Baseline and Feedback phases so the Forest Clearing stays completely pure.
    /// </summary>
    public class InVRQuestionnaireDisplay : MonoBehaviour
    {
        [Header("Panel Appearance")]
        public Material panelBackgroundMaterial;
        public Material panelAccentMaterial;
        public Vector2 panelSize = new Vector2(1.72f, 0.94f);

        public event Action<StudyDataLogger.SubjectiveTrialResponse> OnResponseSubmitted;

        [SerializeField] private GameObject boardRoot;
        [SerializeField] private TextMesh headerText;
        [SerializeField] private TextMesh[] itemTexts;
        [SerializeField] private TextMesh footerText;

        private StudyDataLogger.SubjectiveTrialResponse _draft = StudyDataLogger.SubjectiveTrialResponse.CreateDefault();
        private int _selectedRow;
        private bool _isVisible;
        private bool _allowVrInput;
        private bool _wasStickVertical;
        private bool _wasStickHorizontal;
        private bool _wasTriggerPressed;

        private static readonly Color ActiveRowColor = new Color(0.55f, 0.96f, 0.78f, 1f);
        private static readonly Color NormalRowColor = new Color(0.92f, 0.95f, 0.96f, 1f);

        private void Awake()
        {
            EnsureBoardBuilt();
            SetVisible(false);
        }

        public void EnsureBoardBuilt()
        {
            if (boardRoot != null && headerText != null && itemTexts != null && itemTexts.Length == 5 && footerText != null)
            {
                return;
            }

            Transform existing = transform.Find("QuestionnaireBoard");
            if (existing != null)
            {
                boardRoot = existing.gameObject;
                headerText = existing.Find("HeaderText")?.GetComponent<TextMesh>();
                footerText = existing.Find("FooterText")?.GetComponent<TextMesh>();
                itemTexts = new TextMesh[5];
                bool allFound = headerText != null && footerText != null;
                for (int i = 0; i < 5; i++)
                {
                    itemTexts[i] = existing.Find($"ItemRow_{i}")?.GetComponent<TextMesh>();
                    if (itemTexts[i] == null) allFound = false;
                }
                if (allFound) return;
            }

            BuildBoardHierarchy();
        }

        public void BuildBoardHierarchy()
        {
            if (boardRoot != null)
            {
                if (Application.isPlaying) Destroy(boardRoot);
                else DestroyImmediate(boardRoot);
            }

            Shader spriteShader = Shader.Find("Sprites/Default");
            if (panelBackgroundMaterial == null && spriteShader != null)
            {
                panelBackgroundMaterial = new Material(spriteShader)
                {
                    color = new Color(0.08f, 0.11f, 0.14f, 0.92f),
                    renderQueue = 2950
                };
            }
            if (panelAccentMaterial == null && spriteShader != null)
            {
                panelAccentMaterial = new Material(spriteShader)
                {
                    color = new Color(0.28f, 0.68f, 0.54f, 0.95f),
                    renderQueue = 2960
                };
            }

            boardRoot = new GameObject("QuestionnaireBoard");
            boardRoot.transform.SetParent(transform, false);

            GameObject bgQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bgQuad.name = "PanelBackground";
            if (Application.isPlaying) Destroy(bgQuad.GetComponent<Collider>());
            else DestroyImmediate(bgQuad.GetComponent<Collider>());
            bgQuad.transform.SetParent(boardRoot.transform, false);
            bgQuad.transform.localScale = new Vector3(panelSize.x, panelSize.y, 1f);
            MeshRenderer bgMr = bgQuad.GetComponent<MeshRenderer>();
            if (panelBackgroundMaterial != null) bgMr.sharedMaterial = panelBackgroundMaterial;
            bgMr.shadowCastingMode = ShadowCastingMode.Off;
            bgMr.receiveShadows = false;

            GameObject accent = GameObject.CreatePrimitive(PrimitiveType.Quad);
            accent.name = "TopAccentBar";
            if (Application.isPlaying) Destroy(accent.GetComponent<Collider>());
            else DestroyImmediate(accent.GetComponent<Collider>());
            accent.transform.SetParent(boardRoot.transform, false);
            accent.transform.localPosition = new Vector3(0f, panelSize.y * 0.5f - 0.015f, -0.002f);
            accent.transform.localScale = new Vector3(panelSize.x, 0.03f, 1f);
            MeshRenderer acMr = accent.GetComponent<MeshRenderer>();
            if (panelAccentMaterial != null) acMr.sharedMaterial = panelAccentMaterial;
            acMr.shadowCastingMode = ShadowCastingMode.Off;
            acMr.receiveShadows = false;

            headerText = CreateTextObject(
                "HeaderText",
                boardRoot.transform,
                new Vector3(0f, panelSize.y * 0.5f - 0.055f, -0.015f),
                TextAnchor.UpperCenter,
                fontSize: 46,
                charSize: 0.0095f,
                new Color(0.75f, 0.96f, 0.86f, 1f),
                FontStyle.Bold
            );

            itemTexts = new TextMesh[5];
            float startY = panelSize.y * 0.5f - 0.175f;
            float rowStep = 0.118f;
            for (int i = 0; i < 5; i++)
            {
                itemTexts[i] = CreateTextObject(
                    $"ItemRow_{i}",
                    boardRoot.transform,
                    new Vector3(-panelSize.x * 0.5f + 0.075f, startY - i * rowStep, -0.015f),
                    TextAnchor.UpperLeft,
                    fontSize: 42,
                    charSize: 0.0082f,
                    NormalRowColor,
                    FontStyle.Normal
                );
            }

            footerText = CreateTextObject(
                "FooterText",
                boardRoot.transform,
                new Vector3(0f, -panelSize.y * 0.5f + 0.085f, -0.015f),
                TextAnchor.LowerCenter,
                fontSize: 38,
                charSize: 0.0076f,
                new Color(0.78f, 0.84f, 0.86f, 1f),
                FontStyle.Italic
            );

            RefreshTextContent(1, 6, WilliamsLatinSquare.CanonicalConditions[0], 60f);
        }

        public void SetVisible(bool visible)
        {
            _isVisible = visible;
            EnsureBoardBuilt();
            if (boardRoot != null && boardRoot.activeSelf != visible)
            {
                boardRoot.SetActive(visible);
            }
        }

        public void UpdateView(
            int trialNumber,
            int totalTrials,
            StudyConditionSpec completedCondition,
            float washoutRemainingSec,
            StudyDataLogger.SubjectiveTrialResponse draft,
            bool allowVrControllerInput)
        {
            _draft = draft;
            _allowVrInput = allowVrControllerInput;
            EnsureBoardBuilt();
            RefreshTextContent(trialNumber, totalTrials, completedCondition, washoutRemainingSec);
        }

        private void RefreshTextContent(
            int trialNumber,
            int totalTrials,
            StudyConditionSpec completedCondition,
            float washoutRemainingSec)
        {
            if (headerText == null || itemTexts == null || itemTexts.Length < 5 || footerText == null) return;

            int mins = Mathf.FloorToInt(Mathf.Max(0f, washoutRemainingSec) / 60f);
            int secs = Mathf.FloorToInt(Mathf.Max(0f, washoutRemainingSec) % 60f);
            headerText.text = $"Durchgang {trialNumber} / {totalTrials} abgeschlossen  —  Ruhepause ({mins:00}:{secs:00})";

            string[] lines =
            {
                $"1. Passte das Feedback zum eigenen Herzschlag?   {(_draft.matchedRealHeartbeat ? "[ JA (Echt) ]  /  Nein" : "Ja  /  [ NEIN (Manipuliert) ]")}",
                $"2. Geschätzter Puls (30–140 BPM):   < {_draft.perceivedHrBpm} BPM >",
                $"3. Stimmung / Valenz (1 negativ – 9 positiv):   [ {_draft.samValence} / 9 ]",
                $"4. Aufregung / Arousal (1 ruhig – 9 stark):   [ {_draft.samArousal} / 9 ]",
                $"5. Unwohlsein / Übelkeit FMS (0 kein – 20 stark):   [ {_draft.fmsSickness} / 20 ]"
            };

            for (int i = 0; i < 5; i++)
            {
                bool active = _allowVrInput && (i == _selectedRow);
                itemTexts[i].text = (active ? "> " : "  ") + lines[i];
                itemTexts[i].color = active ? ActiveRowColor : NormalRowColor;
                itemTexts[i].fontStyle = active ? FontStyle.Bold : FontStyle.Normal;
            }

            footerText.text = _allowVrInput
                ? "Versuchsleiter-Eingabe aktiv  |  VR: Rechter Stick wählen, Trigger bestätigen"
                : $"Bedingung: {completedCondition.DisplayLabel}  —  Bitte Antworten laut nennen.";
        }

        private void Update()
        {
            if (!_isVisible || !_allowVrInput || !XRSettings.isDeviceActive) return;

            InputDevice rightHand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (!rightHand.isValid) return;

            if (rightHand.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 stick))
            {
                if (Mathf.Abs(stick.y) > 0.65f)
                {
                    if (!_wasStickVertical)
                    {
                        _selectedRow = (_selectedRow + (stick.y < 0f ? 1 : 4)) % 5;
                        _wasStickVertical = true;
                    }
                }
                else
                {
                    _wasStickVertical = false;
                }

                if (Mathf.Abs(stick.x) > 0.65f)
                {
                    if (!_wasStickHorizontal)
                    {
                        AdjustSelectedRow(stick.x > 0f ? 1 : -1);
                        _wasStickHorizontal = true;
                    }
                }
                else
                {
                    _wasStickHorizontal = false;
                }
            }

            if (rightHand.TryGetFeatureValue(CommonUsages.triggerButton, out bool triggerPressed))
            {
                if (triggerPressed && !_wasTriggerPressed)
                {
                    OnResponseSubmitted?.Invoke(_draft);
                }
                _wasTriggerPressed = triggerPressed;
            }
        }

        private void AdjustSelectedRow(int step)
        {
            switch (_selectedRow)
            {
                case 0:
                    _draft.matchedRealHeartbeat = !_draft.matchedRealHeartbeat;
                    break;
                case 1:
                    _draft.perceivedHrBpm = Mathf.Clamp(_draft.perceivedHrBpm + step * 2, 30, 140);
                    break;
                case 2:
                    _draft.samValence = Mathf.Clamp(_draft.samValence + step, 1, 9);
                    break;
                case 3:
                    _draft.samArousal = Mathf.Clamp(_draft.samArousal + step, 1, 9);
                    break;
                case 4:
                    _draft.fmsSickness = Mathf.Clamp(_draft.fmsSickness + step, 0, 20);
                    break;
            }
        }

        private static TextMesh CreateTextObject(
            string name,
            Transform parent,
            Vector3 localPos,
            TextAnchor anchor,
            int fontSize,
            float charSize,
            Color color,
            FontStyle style)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            TextMesh tm = go.AddComponent<TextMesh>();
            tm.anchor = anchor;
            tm.alignment = anchor == TextAnchor.UpperLeft ? TextAlignment.Left : TextAlignment.Center;
            tm.fontSize = fontSize;
            tm.characterSize = charSize;
            tm.color = color;
            tm.fontStyle = style;
            return tm;
        }
    }
}
