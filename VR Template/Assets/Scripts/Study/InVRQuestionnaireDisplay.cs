using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

namespace VRHeartbeatStudy
{
    /// <summary>
    /// Interactive world-space study board anchored at Questionnaire_UIAnchor (2.2 m).
    /// Supports 5 screens without external UI/TMP packages: StartMenu, BetweenBlocksReady,
    /// InterBlockSurvey (5 DVs + Submit/Abort), ExitConfirm, and ExitSummary.
    /// Operable via Desktop mouse raycast/drag, Desktop keyboard, and Quest 3S laser + thumbstick.
    /// </summary>
    public class InVRQuestionnaireDisplay : MonoBehaviour
    {
        public enum BoardScreen
        {
            Hidden = 0,
            StartMenu = 1,
            BetweenBlocksReady = 2,
            InterBlockSurvey = 3,
            ExitConfirm = 4,
            ExitSummary = 5
        }

        private enum WidgetKind
        {
            None = 0,
            ModeButton = 1,
            StartSessionButton = 2,
            QuitAppButton = 3,
            StartBlockButton = 4,
            AbortButton = 5,
            TwoAfcYesButton = 6,
            TwoAfcNoButton = 7,
            HrSliderTrack = 8,
            HrStepButton = 9,
            SamValenceButton = 10,
            SamArousalButton = 11,
            FmsSliderTrack = 12,
            FmsStepButton = 13,
            SubmitSurveyButton = 14,
            ExitConfirmButton = 15,
            ExitCancelButton = 16,
            RestartSessionButton = 17
        }

        private enum SliderKind
        {
            None = 0,
            PerceivedHr = 1,
            FmsDiscomfort = 2
        }

        private sealed class ButtonWidget
        {
            public GameObject Root;
            public MeshRenderer BgRenderer;
            public TextMesh Label;
            public Collider Collider;
            public WidgetKind Kind;
            public int IntArg;
            public bool Selected;
            public bool Disabled;
        }

        private sealed class SliderWidget
        {
            public SliderKind Kind;
            public Transform HitRoot;
            public Collider HitCollider;
            public Transform FillTransform;
            public MeshRenderer FillRenderer;
            public Transform KnobTransform;
            public MeshRenderer KnobRenderer;
            public float TrackWidth;
            public float MinValue;
            public float MaxValue;
            public float StepValue;
        }

        [Header("Panel Appearance")]
        public Material panelBackgroundMaterial;
        public Material panelAccentMaterial;
        public Vector2 panelSize = new Vector2(1.92f, 1.24f);

        [Header("Interaction References")]
        public Camera headCamera;
        public Transform rightHandAnchor;
        public Transform leftHandAnchor;

        [Header("Gaze-Aligned Placement")]
        public bool alignToGazeWhenShown = true;
        public float boardDistanceMeters = 2.2f;
        public float boardHeightOffset = 0.12f;
        public float boardTiltDeg = 4f;

        /// <summary>
        /// Optional callback supplied by StudySessionManager to prevent mouse clicks on
        /// desktop IMGUI overlays from clicking through to the 3D board.
        /// </summary>
        public Func<bool> IsPointerBlockedByOverlay;

        public bool IsVisible => _isVisible;
        public BoardScreen ActiveScreen => _activeScreen;
        public bool IsPointerOverBoardOrDragging => _isVisible && (_pointerOverBoard || _activeDragSlider != SliderKind.None);

        public event Action<StudyRunMode> OnRunModeSelected;
        public event Action OnStartSessionRequested;
        public event Action OnStartNextBlockRequested;
        public event Action<StudyDataLogger.SubjectiveTrialResponse> OnDraftChanged;
        public event Action<StudyDataLogger.SubjectiveTrialResponse> OnResponseSubmitted;
        public event Action OnAbortRequested;
        public event Action OnExitConfirmed;
        public event Action OnExitCancelled;
        public event Action OnRestartRequested;
        public event Action OnQuitApplicationRequested;

        [SerializeField] private GameObject boardRoot;

        private readonly List<Material> _runtimeMaterials = new List<Material>();
        private readonly Dictionary<Collider, ButtonWidget> _buttonMap = new Dictionary<Collider, ButtonWidget>();
        private readonly Dictionary<Collider, SliderWidget> _sliderMap = new Dictionary<Collider, SliderWidget>();
        private readonly List<ButtonWidget> _allButtons = new List<ButtonWidget>();

        private Shader _spriteShader;
        private Material _runtimeBgMat;
        private Material _runtimeAccentMat;
        private Material _rowHighlightMat;
        private Material _trackMat;
        private Material _fillNormalMat;
        private Material _fillWarnMat;
        private Material _knobMat;
        private Material _btnNormalMat;
        private Material _btnHoverMat;
        private Material _btnSelectedMat;
        private Material _btnPrimaryMat;
        private Material _btnPrimaryHoverMat;
        private Material _btnDangerMat;
        private Material _btnDangerHoverMat;
        private Material _btnDisabledMat;

        private Collider _bgCollider;
        private TextMesh _headerText;
        private TextMesh _subHeaderText;
        private TextMesh _footerText;

        // Screen roots
        private GameObject _startMenuGroup;
        private GameObject _betweenBlocksGroup;
        private GameObject _surveyGroup;
        private GameObject _exitConfirmGroup;
        private GameObject _exitSummaryGroup;

        // StartMenu refs
        private TextMesh _startInfoText;
        private readonly ButtonWidget[] _modeButtons = new ButtonWidget[4];
        private ButtonWidget _startBtn;
        private ButtonWidget _startQuitBtn;
        private StudyRunMode _selectedRunMode = StudyRunMode.AudioTestRun_Quick;

        // BetweenBlocks refs
        private TextMesh _betweenBodyText;
        private ButtonWidget _startBlockBtn;
        private ButtonWidget _betweenAbortBtn;

        // Survey refs
        private Transform _surveyRowHighlight;
        private TextMesh[] _surveyRowLabels;
        private ButtonWidget _btn2AfcYes;
        private ButtonWidget _btn2AfcNo;
        private SliderWidget _hrSlider;
        private ButtonWidget _btnHrMinus;
        private ButtonWidget _btnHrPlus;
        private readonly ButtonWidget[] _valenceButtons = new ButtonWidget[9];
        private readonly ButtonWidget[] _arousalButtons = new ButtonWidget[9];
        private SliderWidget _fmsSlider;
        private ButtonWidget _btnFmsMinus;
        private ButtonWidget _btnFmsPlus;
        private ButtonWidget _btnSubmitSurvey;
        private ButtonWidget _btnAbortSurvey;

        // ExitConfirm refs
        private TextMesh _exitConfirmBodyText;
        private ButtonWidget _btnExitConfirm;
        private ButtonWidget _btnExitCancel;

        // ExitSummary refs
        private TextMesh _exitSummaryBodyText;
        private ButtonWidget _btnRestartSession;
        private ButtonWidget _btnSummaryQuit;

        // VR Laser pointer
        private LineRenderer _vrLaserLine;
        private GameObject _vrHitDot;
        private Material _laserMat;

        // State
        private BoardScreen _activeScreen = BoardScreen.Hidden;
        private bool _isVisible;
        private StudyDataLogger.SubjectiveTrialResponse _draft = StudyDataLogger.SubjectiveTrialResponse.CreateDefault();
        private int _surveyTrialNum = 1;
        private int _surveyTotalTrials = 2;
        private float _washoutRemainingSec;
        private bool _requireWashoutComplete;
        private bool _canSubmitNow = true;
        private int _fmsSafetyThreshold = 12;

        private int _focusRow;
        private int _focusActionCol;
        private Collider _hoveredCollider;
        private bool _pointerOverBoard;
        private SliderKind _activeDragSlider = SliderKind.None;

        private bool _wasStickVertical;
        private bool _wasStickHorizontal;
        private bool _wasTriggerPressed;
        private bool _wasPrimaryPressed;

        private static readonly Color HeaderTextColor = new Color(0.78f, 0.96f, 0.87f, 1f);
        private static readonly Color SubHeaderColor = new Color(0.84f, 0.91f, 0.92f, 1f);
        private static readonly Color NormalRowColor = new Color(0.93f, 0.96f, 0.97f, 1f);
        private static readonly Color ActiveRowColor = new Color(0.62f, 0.98f, 0.80f, 1f);
        private static readonly Color WarningColor = new Color(1.0f, 0.56f, 0.34f, 1f);
        private static readonly Color FooterColor = new Color(0.76f, 0.84f, 0.86f, 1f);

        private void Awake()
        {
            ResolveFallbackReferences();
            BuildBoardHierarchy();
            Hide();
        }

        private void OnDestroy()
        {
            CleanupRuntimeMaterials();
            if (_vrLaserLine != null)
            {
                if (Application.isPlaying) Destroy(_vrLaserLine.gameObject);
                else DestroyImmediate(_vrLaserLine.gameObject);
            }
            if (_vrHitDot != null)
            {
                if (Application.isPlaying) Destroy(_vrHitDot);
                else DestroyImmediate(_vrHitDot);
            }
        }

        private void ResolveFallbackReferences()
        {
            if (headCamera == null) headCamera = Camera.main;
            if (headCamera == null) headCamera = FindFirstObjectByType<Camera>();
            if (rightHandAnchor == null || leftHandAnchor == null)
            {
                StudyEnvironmentRig rig = FindFirstObjectByType<StudyEnvironmentRig>();
                if (rig != null)
                {
                    if (headCamera == null) headCamera = rig.headCamera;
                    if (rightHandAnchor == null) rightHandAnchor = rig.rightHandAnchor;
                    if (leftHandAnchor == null) leftHandAnchor = rig.leftHandAnchor;
                }
            }
        }

        public void EnsureBoardBuilt()
        {
            if (boardRoot != null && _headerText != null && _surveyGroup != null && _startMenuGroup != null)
            {
                return;
            }
            BuildBoardHierarchy();
        }

        public void BuildBoardHierarchy()
        {
            Transform existing = transform.Find("QuestionnaireBoard");
            if (existing != null)
            {
                if (Application.isPlaying) Destroy(existing.gameObject);
                else DestroyImmediate(existing.gameObject);
            }
            if (boardRoot != null)
            {
                if (Application.isPlaying) Destroy(boardRoot);
                else DestroyImmediate(boardRoot);
            }

            CleanupRuntimeMaterials();
            _buttonMap.Clear();
            _sliderMap.Clear();
            _allButtons.Clear();

            CreateMaterials();

            boardRoot = new GameObject("QuestionnaireBoard");
            boardRoot.transform.SetParent(transform, false);

            // Background quad + full-board collider
            GameObject bgQuad = CreateQuad("PanelBackground", boardRoot.transform,
                Vector3.zero, new Vector3(panelSize.x, panelSize.y, 1f),
                panelBackgroundMaterial != null ? panelBackgroundMaterial : _runtimeBgMat);
            BoxCollider bgCol = bgQuad.AddComponent<BoxCollider>();
            bgCol.size = new Vector3(1f, 1f, 0.02f);
            _bgCollider = bgCol;

            // Top accent strip
            CreateQuad("TopAccentBar", boardRoot.transform,
                new Vector3(0f, panelSize.y * 0.5f - 0.014f, -0.002f),
                new Vector3(panelSize.x, 0.028f, 1f),
                panelAccentMaterial != null ? panelAccentMaterial : _runtimeAccentMat);

            _headerText = CreateTextObject("HeaderText", boardRoot.transform,
                new Vector3(0f, panelSize.y * 0.5f - 0.048f, -0.014f),
                TextAnchor.UpperCenter, 44, 0.0086f, HeaderTextColor, FontStyle.Bold);

            _subHeaderText = CreateTextObject("SubHeaderText", boardRoot.transform,
                new Vector3(0f, panelSize.y * 0.5f - 0.118f, -0.014f),
                TextAnchor.UpperCenter, 34, 0.0068f, SubHeaderColor, FontStyle.Normal);

            _footerText = CreateTextObject("FooterText", boardRoot.transform,
                new Vector3(0f, -panelSize.y * 0.5f + 0.045f, -0.014f),
                TextAnchor.LowerCenter, 32, 0.0063f, FooterColor, FontStyle.Italic);

            BuildStartMenuScreen();
            BuildBetweenBlocksScreen();
            BuildSurveyScreen();
            BuildExitConfirmScreen();
            BuildExitSummaryScreen();
            BuildVrLaserRig();

            ShowScreenGroup(BoardScreen.Hidden);
        }

        private void CreateMaterials()
        {
            _spriteShader = Shader.Find("Sprites/Default");
            if (_spriteShader == null) _spriteShader = Shader.Find("Unlit/Color");

            _runtimeBgMat = CreateMat(new Color(0.07f, 0.10f, 0.13f, 0.94f), 2950);
            _runtimeAccentMat = CreateMat(new Color(0.28f, 0.70f, 0.55f, 0.96f), 2952);
            _rowHighlightMat = CreateMat(new Color(0.20f, 0.45f, 0.36f, 0.28f), 2953);
            _trackMat = CreateMat(new Color(0.18f, 0.23f, 0.28f, 0.95f), 2955);
            _fillNormalMat = CreateMat(new Color(0.26f, 0.75f, 0.56f, 0.95f), 2957);
            _fillWarnMat = CreateMat(new Color(0.92f, 0.38f, 0.24f, 0.95f), 2957);
            _knobMat = CreateMat(new Color(0.92f, 0.98f, 0.95f, 1.0f), 2959);

            _btnNormalMat = CreateMat(new Color(0.16f, 0.21f, 0.26f, 0.95f), 2955);
            _btnHoverMat = CreateMat(new Color(0.25f, 0.33f, 0.40f, 0.98f), 2955);
            _btnSelectedMat = CreateMat(new Color(0.22f, 0.64f, 0.48f, 0.98f), 2955);
            _btnPrimaryMat = CreateMat(new Color(0.19f, 0.58f, 0.44f, 0.98f), 2955);
            _btnPrimaryHoverMat = CreateMat(new Color(0.26f, 0.72f, 0.55f, 1.0f), 2955);
            _btnDangerMat = CreateMat(new Color(0.56f, 0.20f, 0.20f, 0.95f), 2955);
            _btnDangerHoverMat = CreateMat(new Color(0.74f, 0.26f, 0.26f, 1.0f), 2955);
            _btnDisabledMat = CreateMat(new Color(0.20f, 0.22f, 0.24f, 0.65f), 2955);
            _laserMat = CreateMat(new Color(0.45f, 0.96f, 0.78f, 0.92f), 3010);
        }

        private Material CreateMat(Color color, int renderQueue)
        {
            if (_spriteShader == null) return null;
            Material m = new Material(_spriteShader)
            {
                color = color,
                renderQueue = renderQueue
            };
            _runtimeMaterials.Add(m);
            return m;
        }

        private void CleanupRuntimeMaterials()
        {
            for (int i = 0; i < _runtimeMaterials.Count; i++)
            {
                Material m = _runtimeMaterials[i];
                if (m == null) continue;
                if (Application.isPlaying) Destroy(m);
                else DestroyImmediate(m);
            }
            _runtimeMaterials.Clear();
        }

        private void BuildStartMenuScreen()
        {
            _startMenuGroup = new GameObject("Screen_StartMenu");
            _startMenuGroup.transform.SetParent(boardRoot.transform, false);

            CreateTextObject("ModeLabel", _startMenuGroup.transform,
                new Vector3(-0.88f, 0.34f, -0.014f),
                TextAnchor.UpperLeft, 36, 0.0072f, ActiveRowColor, FontStyle.Bold).text = "Modus wählen:";

            string[] modeLabels =
            {
                "Quick Audio\n(2x ~2 Min)",
                "Echtzeit Audio\n(2x ~9 Min)",
                "Vollstudie 3x2\n(6x ~27 Min)",
                "Quick Visual\n(2x ~2 Min)"
            };
            float[] modeX = { -0.66f, -0.22f, 0.22f, 0.66f };
            for (int i = 0; i < 4; i++)
            {
                _modeButtons[i] = CreateButton($"ModeBtn_{i}", _startMenuGroup.transform,
                    new Vector3(modeX[i], 0.19f, -0.005f), new Vector2(0.41f, 0.145f),
                    modeLabels[i], 26, WidgetKind.ModeButton, i);
            }

            _startInfoText = CreateTextObject("StartInfoText", _startMenuGroup.transform,
                new Vector3(-0.88f, 0.04f, -0.014f),
                TextAnchor.UpperLeft, 34, 0.0068f, NormalRowColor, FontStyle.Normal);

            _startBtn = CreateButton("StartSessionBtn", _startMenuGroup.transform,
                new Vector3(-0.24f, -0.37f, -0.005f), new Vector2(0.86f, 0.12f),
                "Testlauf starten", 38, WidgetKind.StartSessionButton, 0);

            _startQuitBtn = CreateButton("StartQuitBtn", _startMenuGroup.transform,
                new Vector3(0.54f, -0.37f, -0.005f), new Vector2(0.52f, 0.12f),
                "Beenden", 36, WidgetKind.QuitAppButton, 0);
        }

        private void BuildBetweenBlocksScreen()
        {
            _betweenBlocksGroup = new GameObject("Screen_BetweenBlocks");
            _betweenBlocksGroup.transform.SetParent(boardRoot.transform, false);

            _betweenBodyText = CreateTextObject("BetweenBodyText", _betweenBlocksGroup.transform,
                new Vector3(0f, 0.24f, -0.014f),
                TextAnchor.UpperCenter, 36, 0.0072f, NormalRowColor, FontStyle.Normal);

            _startBlockBtn = CreateButton("StartBlockBtn", _betweenBlocksGroup.transform,
                new Vector3(-0.24f, -0.34f, -0.005f), new Vector2(0.88f, 0.125f),
                "Block starten", 38, WidgetKind.StartBlockButton, 0);

            _betweenAbortBtn = CreateButton("BetweenAbortBtn", _betweenBlocksGroup.transform,
                new Vector3(0.54f, -0.34f, -0.005f), new Vector2(0.54f, 0.125f),
                "Abbrechen (Exit)", 34, WidgetKind.AbortButton, 0);
        }

        private void BuildSurveyScreen()
        {
            _surveyGroup = new GameObject("Screen_InterBlockSurvey");
            _surveyGroup.transform.SetParent(boardRoot.transform, false);

            GameObject hlQuad = CreateQuad("ActiveRowHighlight", _surveyGroup.transform,
                new Vector3(0f, 0.355f, -0.003f), new Vector3(1.82f, 0.132f, 1f), _rowHighlightMat);
            _surveyRowHighlight = hlQuad.transform;

            _surveyRowLabels = new TextMesh[5];

            // Row 0: 2AFC
            _surveyRowLabels[0] = CreateTextObject("RowLabel_0", _surveyGroup.transform,
                new Vector3(-0.88f, 0.415f, -0.014f),
                TextAnchor.UpperLeft, 34, 0.0068f, NormalRowColor, FontStyle.Normal);
            _btn2AfcYes = CreateButton("Btn2AfcYes", _surveyGroup.transform,
                new Vector3(-0.34f, 0.328f, -0.005f), new Vector2(0.52f, 0.068f),
                "JA — Echt", 32, WidgetKind.TwoAfcYesButton, 1);
            _btn2AfcNo = CreateButton("Btn2AfcNo", _surveyGroup.transform,
                new Vector3(0.32f, 0.328f, -0.005f), new Vector2(0.62f, 0.068f),
                "NEIN — Verändert", 32, WidgetKind.TwoAfcNoButton, 0);

            // Row 1: Perceived HR Slider (30..140 BPM)
            _surveyRowLabels[1] = CreateTextObject("RowLabel_1", _surveyGroup.transform,
                new Vector3(-0.88f, 0.265f, -0.014f),
                TextAnchor.UpperLeft, 34, 0.0068f, NormalRowColor, FontStyle.Normal);
            _btnHrMinus = CreateButton("BtnHrMinus", _surveyGroup.transform,
                new Vector3(-0.79f, 0.185f, -0.005f), new Vector2(0.14f, 0.062f),
                "-5", 32, WidgetKind.HrStepButton, -5);
            _hrSlider = CreateSlider("HrSlider", _surveyGroup.transform,
                new Vector3(-0.02f, 0.185f, -0.005f), 1.24f, 30f, 140f, 1f,
                SliderKind.PerceivedHr, WidgetKind.HrSliderTrack);
            _btnHrPlus = CreateButton("BtnHrPlus", _surveyGroup.transform,
                new Vector3(0.75f, 0.185f, -0.005f), new Vector2(0.14f, 0.062f),
                "+5", 32, WidgetKind.HrStepButton, 5);

            string[] hrTicks = { "30", "60", "90", "115", "140 BPM" };
            for (int t = 0; t < hrTicks.Length; t++)
            {
                float nx = t / (float)(hrTicks.Length - 1);
                float tx = Mathf.Lerp(-0.62f, 0.58f, nx);
                CreateTextObject($"HrTick_{t}", _surveyGroup.transform,
                    new Vector3(tx, 0.142f, -0.014f),
                    TextAnchor.UpperCenter, 26, 0.0052f, FooterColor, FontStyle.Normal).text = hrTicks[t];
            }

            // Row 2: SAM Valence (1..9)
            _surveyRowLabels[2] = CreateTextObject("RowLabel_2", _surveyGroup.transform,
                new Vector3(-0.88f, 0.098f, -0.014f),
                TextAnchor.UpperLeft, 34, 0.0068f, NormalRowColor, FontStyle.Normal);
            for (int v = 1; v <= 9; v++)
            {
                float bx = Mathf.Lerp(-0.74f, 0.74f, (v - 1) / 8f);
                _valenceButtons[v - 1] = CreateButton($"ValBtn_{v}", _surveyGroup.transform,
                    new Vector3(bx, 0.025f, -0.005f), new Vector2(0.156f, 0.062f),
                    v.ToString(), 32, WidgetKind.SamValenceButton, v);
            }

            // Row 3: SAM Arousal (1..9)
            _surveyRowLabels[3] = CreateTextObject("RowLabel_3", _surveyGroup.transform,
                new Vector3(-0.88f, -0.052f, -0.014f),
                TextAnchor.UpperLeft, 34, 0.0068f, NormalRowColor, FontStyle.Normal);
            for (int a = 1; a <= 9; a++)
            {
                float bx = Mathf.Lerp(-0.74f, 0.74f, (a - 1) / 8f);
                _arousalButtons[a - 1] = CreateButton($"AroBtn_{a}", _surveyGroup.transform,
                    new Vector3(bx, -0.125f, -0.005f), new Vector2(0.156f, 0.062f),
                    a.ToString(), 32, WidgetKind.SamArousalButton, a);
            }

            // Row 4: FMS Discomfort (0..20)
            _surveyRowLabels[4] = CreateTextObject("RowLabel_4", _surveyGroup.transform,
                new Vector3(-0.88f, -0.202f, -0.014f),
                TextAnchor.UpperLeft, 34, 0.0068f, NormalRowColor, FontStyle.Normal);
            _btnFmsMinus = CreateButton("BtnFmsMinus", _surveyGroup.transform,
                new Vector3(-0.79f, -0.275f, -0.005f), new Vector2(0.14f, 0.062f),
                "-", 32, WidgetKind.FmsStepButton, -1);
            _fmsSlider = CreateSlider("FmsSlider", _surveyGroup.transform,
                new Vector3(-0.02f, -0.275f, -0.005f), 1.24f, 0f, 20f, 1f,
                SliderKind.FmsDiscomfort, WidgetKind.FmsSliderTrack);
            _btnFmsPlus = CreateButton("BtnFmsPlus", _surveyGroup.transform,
                new Vector3(0.75f, -0.275f, -0.005f), new Vector2(0.14f, 0.062f),
                "+", 32, WidgetKind.FmsStepButton, 1);

            // Row 5: Action buttons
            _btnSubmitSurvey = CreateButton("BtnSubmitSurvey", _surveyGroup.transform,
                new Vector3(-0.24f, -0.415f, -0.005f), new Vector2(0.96f, 0.098f),
                "Antworten speichern & weiter", 34, WidgetKind.SubmitSurveyButton, 0);
            _btnAbortSurvey = CreateButton("BtnAbortSurvey", _surveyGroup.transform,
                new Vector3(0.56f, -0.415f, -0.005f), new Vector2(0.52f, 0.098f),
                "Abbrechen (Exit)", 32, WidgetKind.AbortButton, 0);
        }

        private void BuildExitConfirmScreen()
        {
            _exitConfirmGroup = new GameObject("Screen_ExitConfirm");
            _exitConfirmGroup.transform.SetParent(boardRoot.transform, false);

            _exitConfirmBodyText = CreateTextObject("ExitConfirmBodyText", _exitConfirmGroup.transform,
                new Vector3(0f, 0.22f, -0.014f),
                TextAnchor.UpperCenter, 36, 0.0072f, NormalRowColor, FontStyle.Normal);

            _btnExitConfirm = CreateButton("BtnExitConfirm", _exitConfirmGroup.transform,
                new Vector3(-0.36f, -0.32f, -0.005f), new Vector2(0.76f, 0.125f),
                "Ja, sicher beenden & speichern", 32, WidgetKind.ExitConfirmButton, 0);

            _btnExitCancel = CreateButton("BtnExitCancel", _exitConfirmGroup.transform,
                new Vector3(0.46f, -0.32f, -0.005f), new Vector2(0.72f, 0.125f),
                "Zurück zum Testlauf", 34, WidgetKind.ExitCancelButton, 0);
        }

        private void BuildExitSummaryScreen()
        {
            _exitSummaryGroup = new GameObject("Screen_ExitSummary");
            _exitSummaryGroup.transform.SetParent(boardRoot.transform, false);

            _exitSummaryBodyText = CreateTextObject("ExitSummaryBodyText", _exitSummaryGroup.transform,
                new Vector3(-0.86f, 0.30f, -0.014f),
                TextAnchor.UpperLeft, 32, 0.0064f, NormalRowColor, FontStyle.Normal);

            _btnRestartSession = CreateButton("BtnRestartSession", _exitSummaryGroup.transform,
                new Vector3(-0.26f, -0.39f, -0.005f), new Vector2(0.84f, 0.115f),
                "Neuen Testlauf starten", 36, WidgetKind.RestartSessionButton, 0);

            _btnSummaryQuit = CreateButton("BtnSummaryQuit", _exitSummaryGroup.transform,
                new Vector3(0.52f, -0.39f, -0.005f), new Vector2(0.54f, 0.115f),
                "Beenden", 36, WidgetKind.QuitAppButton, 0);
        }

        private void BuildVrLaserRig()
        {
            GameObject laserGo = new GameObject("BoardVRLaser");
            laserGo.transform.SetParent(transform, false);
            _vrLaserLine = laserGo.AddComponent<LineRenderer>();
            _vrLaserLine.useWorldSpace = true;
            _vrLaserLine.positionCount = 2;
            _vrLaserLine.startWidth = 0.0045f;
            _vrLaserLine.endWidth = 0.002f;
            _vrLaserLine.shadowCastingMode = ShadowCastingMode.Off;
            _vrLaserLine.receiveShadows = false;
            if (_laserMat != null) _vrLaserLine.sharedMaterial = _laserMat;
            _vrLaserLine.enabled = false;

            _vrHitDot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _vrHitDot.name = "BoardVRHitDot";
            Collider dotCol = _vrHitDot.GetComponent<Collider>();
            if (dotCol != null)
            {
                if (Application.isPlaying) Destroy(dotCol);
                else DestroyImmediate(dotCol);
            }
            _vrHitDot.transform.SetParent(transform, false);
            _vrHitDot.transform.localScale = Vector3.one * 0.022f;
            MeshRenderer mr = _vrHitDot.GetComponent<MeshRenderer>();
            if (_laserMat != null) mr.sharedMaterial = _laserMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            _vrHitDot.SetActive(false);
        }

        private ButtonWidget CreateButton(
            string name,
            Transform parent,
            Vector3 localPos,
            Vector2 size,
            string text,
            int fontSize,
            WidgetKind kind,
            int intArg)
        {
            GameObject root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = localPos;

            GameObject quad = CreateQuad("Bg", root.transform, Vector3.zero, new Vector3(size.x, size.y, 1f), _btnNormalMat);
            MeshRenderer mr = quad.GetComponent<MeshRenderer>();

            BoxCollider col = root.AddComponent<BoxCollider>();
            col.size = new Vector3(size.x, size.y, 0.022f);

            TextMesh label = CreateTextObject("Label", root.transform,
                new Vector3(0f, 0f, -0.009f),
                TextAnchor.MiddleCenter, fontSize, 0.0064f, NormalRowColor, FontStyle.Bold);
            label.text = text;

            ButtonWidget bw = new ButtonWidget
            {
                Root = root,
                BgRenderer = mr,
                Label = label,
                Collider = col,
                Kind = kind,
                IntArg = intArg
            };
            _buttonMap[col] = bw;
            _allButtons.Add(bw);
            return bw;
        }

        private SliderWidget CreateSlider(
            string name,
            Transform parent,
            Vector3 localPos,
            float trackWidth,
            float minVal,
            float maxVal,
            float stepVal,
            SliderKind sliderKind,
            WidgetKind widgetKind)
        {
            GameObject root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = localPos;

            BoxCollider col = root.AddComponent<BoxCollider>();
            col.size = new Vector3(trackWidth + 0.04f, 0.082f, 0.024f);

            CreateQuad("Track", root.transform, Vector3.zero, new Vector3(trackWidth, 0.026f, 1f), _trackMat);
            GameObject fillGo = CreateQuad("Fill", root.transform, new Vector3(0f, 0f, -0.002f), new Vector3(trackWidth * 0.5f, 0.026f, 1f), _fillNormalMat);
            GameObject knobGo = CreateQuad("Knob", root.transform, new Vector3(0f, 0f, -0.004f), new Vector3(0.032f, 0.056f, 1f), _knobMat);

            SliderWidget sw = new SliderWidget
            {
                Kind = sliderKind,
                HitRoot = root.transform,
                HitCollider = col,
                FillTransform = fillGo.transform,
                FillRenderer = fillGo.GetComponent<MeshRenderer>(),
                KnobTransform = knobGo.transform,
                KnobRenderer = knobGo.GetComponent<MeshRenderer>(),
                TrackWidth = trackWidth,
                MinValue = minVal,
                MaxValue = maxVal,
                StepValue = stepVal
            };
            _sliderMap[col] = sw;
            return sw;
        }

        private static GameObject CreateQuad(string name, Transform parent, Vector3 localPos, Vector3 localScale, Material mat)
        {
            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = name;
            Collider c = quad.GetComponent<Collider>();
            if (c != null)
            {
                if (Application.isPlaying) Destroy(c);
                else DestroyImmediate(c);
            }
            quad.transform.SetParent(parent, false);
            quad.transform.localPosition = localPos;
            quad.transform.localScale = localScale;
            MeshRenderer mr = quad.GetComponent<MeshRenderer>();
            if (mat != null) mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return quad;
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

        // =====================================================================
        // Public Screen API (called by StudySessionManager)
        // =====================================================================

        public void SetVisible(bool visible)
        {
            _isVisible = visible;
            EnsureBoardBuilt();
            if (boardRoot != null && boardRoot.activeSelf != visible)
            {
                boardRoot.SetActive(visible);
            }
            if (!visible)
            {
                _hoveredCollider = null;
                _pointerOverBoard = false;
                _activeDragSlider = SliderKind.None;
                SetVrLaserActive(false, Vector3.zero, Vector3.zero, false);
            }
        }

        public void Hide()
        {
            _activeScreen = BoardScreen.Hidden;
            ShowScreenGroup(BoardScreen.Hidden);
            SetVisible(false);
        }

        public void ShowStartMenu(StudyRunMode selectedMode, string participantId, string orderSummary, string sensorStatusText)
        {
            EnsureBoardBuilt();
            _selectedRunMode = selectedMode;
            _focusRow = 1;
            _focusActionCol = 0;

            _headerText.text = "VR Herzfrequenz-Studie — Testlauf & Setup";
            _subHeaderText.text = $"Proband: {participantId}  |  Ablauf: {orderSummary}  |  Sensor: {sensorStatusText}";

            string modeDesc = selectedMode switch
            {
                StudyRunMode.AudioTestRun_Quick => "Audio-Testlauf (Kurz): 2 Blöcke (Normal 0% & +20% verblindet)\nPro Block: 10 s Baseline -> 30 s Sound-Feedback -> Umfrage -> Exit",
                StudyRunMode.AudioTestRun_RealTime => "Audio-Testlauf (Echtzeit): 2 Blöcke (Normal 0% & +20% verblindet)\nPro Block: 30 s Baseline -> 180 s Sound-Feedback -> Umfrage (60 s)",
                StudyRunMode.VisualTestRun_Quick => "Visueller Testlauf (Kurz): 2 Blöcke (Normal 0% & +20% verblindet)\nPro Block: 10 s Baseline -> 30 s Peripherer Puls -> Umfrage -> Exit",
                _ => "Vollstudie 3x2 (Williams Latin Square): 6 Blöcke (Visual / Audio / Haptic)\nPro Block: 30 s Baseline -> 180 s Feedback -> Umfrage (60 s)"
            };
            _startInfoText.text =
                $"{modeDesc}\n\n" +
                "Während Baseline und Feedback bleibt die Waldlichtung frei (Board ausgeblendet).\n" +
                "Zwischen den Blöcken erscheint die Umfrage direkt hier vor Ihnen.\n" +
                "Ausstieg jederzeit: [ Abbrechen (Exit) ], Esc (Desktop) oder Menü/B-Taste (VR).";

            _footerText.text = "Klicken / Trigger auf Buttons  |  Tastatur: ↑↓ Auswahl, ←→ Modus, Enter  |  Konsole: Tab / H";

            ShowScreenGroup(BoardScreen.StartMenu);
            RefreshVisualStates();
        }

        public void ShowBetweenBlocks(
            int nextTrialNum,
            int totalTrials,
            FeedbackModality modality,
            float baselineSec,
            float feedbackSec,
            float washoutSec)
        {
            EnsureBoardBuilt();
            _focusRow = 0;
            _focusActionCol = 0;

            string modalityLabel = modality switch
            {
                FeedbackModality.Audio => "Audio-Biofeedback (Herzschlag-Ton)",
                FeedbackModality.Visual => "Visuelles Biofeedback (Peripherer Puls)",
                FeedbackModality.Haptic => "Haptisches Biofeedback (Controller-Vibration)",
                _ => "Baseline"
            };

            _headerText.text = $"Block {nextTrialNum} von {totalTrials} — Bereit?";
            _subHeaderText.text = $"Modalität in diesem Block: {modalityLabel}";
            _betweenBodyText.text =
                "Ablauf dieses Blocks:\n\n" +
                $"1. Baseline ({baselineSec:F0} s): Ruhig in die Waldlichtung blicken (kein Feedback)\n" +
                $"2. Feedback ({feedbackSec:F0} s): Auf das Herzschlag-Feedback achten (Frequenz verblindet)\n" +
                $"3. Zwischenumfrage ({washoutSec:F0} s): Kurze Einschätzung zu Puls, Stimmung & Wohlbefinden\n\n" +
                "Hinweis: Die Herzschlag-Darstellung startet erst nach der Baseline-Phase.";

            _startBlockBtn.Label.text = $"Block {nextTrialNum} starten";
            _footerText.text = "Klicken / Enter / Trigger zum Starten  |  Esc / Abbrechen für sicheren Ausstieg";

            ShowScreenGroup(BoardScreen.BetweenBlocksReady);
            RefreshVisualStates();
        }

        public void ShowSurvey(
            int trialNum,
            int totalTrials,
            FeedbackModality modality,
            float washoutRemainingSec,
            bool requireWashoutComplete,
            int fmsSafetyThreshold,
            StudyDataLogger.SubjectiveTrialResponse initialDraft)
        {
            EnsureBoardBuilt();
            _surveyTrialNum = trialNum;
            _surveyTotalTrials = totalTrials;
            _washoutRemainingSec = Mathf.Max(0f, washoutRemainingSec);
            _requireWashoutComplete = requireWashoutComplete;
            _fmsSafetyThreshold = Mathf.Max(1, fmsSafetyThreshold);
            _canSubmitNow = !requireWashoutComplete || _washoutRemainingSec <= 0.05f;
            _draft = initialDraft;
            _focusRow = 0;
            _focusActionCol = 0;

            _subHeaderText.text = "Bitte bewerten Sie den soeben erlebten Durchgang (ohne Zeitdruck):";
            _footerText.text = "Maus / VR-Laser klicken & ziehen  |  Tastatur: ↑↓ Zeile, ←→ Wert, Enter  |  Esc: Exit";

            UpdateSurveyHeaderAndSubmitLabel();
            ShowScreenGroup(BoardScreen.InterBlockSurvey);
            RefreshVisualStates();
        }

        public void UpdateSurveyTimer(float washoutRemainingSec, bool canSubmitNow)
        {
            if (_activeScreen != BoardScreen.InterBlockSurvey) return;
            _washoutRemainingSec = Mathf.Max(0f, washoutRemainingSec);
            _canSubmitNow = canSubmitNow;
            UpdateSurveyHeaderAndSubmitLabel();
            RefreshActionButtonStyles();
        }

        public void SyncDraftFromExperimenter(StudyDataLogger.SubjectiveTrialResponse updatedDraft)
        {
            _draft = updatedDraft;
            if (_activeScreen == BoardScreen.InterBlockSurvey)
            {
                RefreshVisualStates();
            }
        }

        public void ShowExitConfirm(string title, string message, string confirmLabel, string cancelLabel)
        {
            EnsureBoardBuilt();
            _focusRow = 0;
            _focusActionCol = 1; // Safe default on Cancel/Resume

            _headerText.text = title;
            _subHeaderText.text = "Sicherheits- und Ausstiegsabfrage";
            _exitConfirmBodyText.text = message;
            _btnExitConfirm.Label.text = confirmLabel;
            _btnExitCancel.Label.text = cancelLabel;
            _footerText.text = "Alle bisher erfassten RR-Intervalle, Epochen und Antworten bleiben vollständig gespeichert.";

            ShowScreenGroup(BoardScreen.ExitConfirm);
            RefreshVisualStates();
        }

        public void ShowExitSummary(
            bool completedNormally,
            string statusLabel,
            int completedTrials,
            int totalTrials,
            string summaryLines,
            string savedFolderPath)
        {
            EnsureBoardBuilt();
            _focusRow = 0;
            _focusActionCol = 0;

            _headerText.text = completedNormally ? "Testlauf erfolgreich abgeschlossen!" : "Testlauf sicher beendet (Abbruch)";
            _subHeaderText.text = $"Status: {statusLabel}  |  Abgeschlossene Blöcke: {completedTrials} / {totalTrials}";

            string body = string.IsNullOrWhiteSpace(summaryLines)
                ? "Keine abgeschlossenen Blöcke aufgezeichnet."
                : $"Auflösung (Debriefing):\n{summaryLines}";
            body += $"\n\nGespeicherte CSV/JSON-Daten:\n{savedFolderPath}";
            _exitSummaryBodyText.text = body;
            _footerText.text = "Mit 'Neuen Testlauf starten' gelangen Sie zurück ins Setup-Menü.";

            ShowScreenGroup(BoardScreen.ExitSummary);
            RefreshVisualStates();
        }

        public StudyDataLogger.SubjectiveTrialResponse GetCurrentDraft() => _draft;

        /// <summary>
        /// Programmatic test helper (used by StudyTestRunVerifier) to modify the active survey draft
        /// through the same path as UI interaction and fire OnDraftChanged.
        /// </summary>
        public void SetDraftForTesting(StudyDataLogger.SubjectiveTrialResponse draft)
        {
            _draft = draft;
            RefreshVisualStates();
            OnDraftChanged?.Invoke(_draft);
        }

        private void ShowScreenGroup(BoardScreen screen)
        {
            _activeScreen = screen;
            _activeDragSlider = SliderKind.None;
            _hoveredCollider = null;

            bool showBoard = screen != BoardScreen.Hidden;
            bool wasHidden = !_isVisible;
            if (showBoard && wasHidden && alignToGazeWhenShown)
            {
                AlignBoardToHeadGaze();
            }

            SetVisible(showBoard);

            if (_startMenuGroup != null) _startMenuGroup.SetActive(screen == BoardScreen.StartMenu);
            if (_betweenBlocksGroup != null) _betweenBlocksGroup.SetActive(screen == BoardScreen.BetweenBlocksReady);
            if (_surveyGroup != null) _surveyGroup.SetActive(screen == BoardScreen.InterBlockSurvey);
            if (_exitConfirmGroup != null) _exitConfirmGroup.SetActive(screen == BoardScreen.ExitConfirm);
            if (_exitSummaryGroup != null) _exitSummaryGroup.SetActive(screen == BoardScreen.ExitSummary);
        }

        private void AlignBoardToHeadGaze()
        {
            ResolveFallbackReferences();
            if (headCamera == null) return;

            Vector3 flatFwd = Vector3.ProjectOnPlane(headCamera.transform.forward, Vector3.up);
            if (flatFwd.sqrMagnitude < 0.0001f)
            {
                flatFwd = Vector3.ProjectOnPlane(headCamera.transform.up, Vector3.up);
            }
            if (flatFwd.sqrMagnitude < 0.0001f)
            {
                flatFwd = Vector3.forward;
            }
            flatFwd.Normalize();

            Vector3 headPos = headCamera.transform.position;
            float boardY = Mathf.Clamp(headPos.y + boardHeightOffset, 1.15f, 1.85f);
            transform.position = new Vector3(
                headPos.x + flatFwd.x * boardDistanceMeters,
                boardY,
                headPos.z + flatFwd.z * boardDistanceMeters
            );
            transform.rotation = Quaternion.LookRotation(flatFwd, Vector3.up) * Quaternion.Euler(boardTiltDeg, 0f, 0f);
        }

        // =====================================================================
        // Input Handling (Desktop Mouse + Desktop Keyboard + VR Laser & Stick)
        // =====================================================================

        private void Update()
        {
            if (!_isVisible || _activeScreen == BoardScreen.Hidden) return;

            ResolveFallbackReferences();

            if (XRSettings.isDeviceActive)
            {
                UpdateVrInput();
            }
            else
            {
                SetVrLaserActive(false, Vector3.zero, Vector3.zero, false);
                UpdateDesktopMouseInput();
                UpdateDesktopKeyboardInput();
            }
        }

        private void UpdateDesktopMouseInput()
        {
            bool blockedByOverlay = IsPointerBlockedByOverlay != null && IsPointerBlockedByOverlay();
            if (blockedByOverlay || headCamera == null)
            {
                if (_activeDragSlider == SliderKind.None)
                {
                    SetHoveredCollider(null);
                    _pointerOverBoard = false;
                }
                return;
            }

            Ray ray = headCamera.ScreenPointToRay(Input.mousePosition);
            RaycastAllBoard(ray, out Collider widgetHit, out RaycastHit hitInfo, out bool onBoard);
            _pointerOverBoard = onBoard || widgetHit != null;

            if (_activeDragSlider != SliderKind.None)
            {
                if (Input.GetMouseButton(0))
                {
                    ApplySliderDragFromRay(_activeDragSlider, ray);
                }
                else
                {
                    _activeDragSlider = SliderKind.None;
                }
                return;
            }

            SetHoveredCollider(widgetHit);

            if (Input.GetMouseButtonDown(0) && widgetHit != null)
            {
                HandleColliderPressed(widgetHit, hitInfo);
            }
        }

        private void UpdateDesktopKeyboardInput()
        {
            if (GUIUtility.keyboardControl != 0) return;

            int vDir = 0;
            if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W)) vDir = -1;
            else if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S)) vDir = 1;

            int hDir = 0;
            if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A)) hDir = -1;
            else if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D)) hDir = 1;

            bool confirm = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space);

            if (vDir != 0) MoveFocusVertical(vDir);
            if (hDir != 0) AdjustFocusHorizontal(hDir);
            if (confirm) ActivateFocusedControl();
        }

        private void UpdateVrInput()
        {
            Transform rayOrigin = rightHandAnchor != null ? rightHandAnchor : leftHandAnchor;
            InputDevice rightHand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            bool triggerPressed = rightHand.isValid && rightHand.TryGetFeatureValue(CommonUsages.triggerButton, out bool trig) && trig;
            bool primaryPressed = rightHand.isValid && rightHand.TryGetFeatureValue(CommonUsages.primaryButton, out bool prim) && prim;

            Collider widgetHit = null;
            RaycastHit hitInfo = default;
            bool onBoard = false;

            if (rayOrigin != null)
            {
                Ray ray = new Ray(rayOrigin.position, rayOrigin.forward);
                RaycastAllBoard(ray, out widgetHit, out hitInfo, out onBoard);
                _pointerOverBoard = onBoard || widgetHit != null;

                Vector3 endPt = _pointerOverBoard ? hitInfo.point : (ray.origin + ray.direction * 3.0f);
                SetVrLaserActive(true, ray.origin, endPt, _pointerOverBoard);

                if (_activeDragSlider != SliderKind.None)
                {
                    if (triggerPressed)
                    {
                        ApplySliderDragFromRay(_activeDragSlider, ray);
                    }
                    else
                    {
                        _activeDragSlider = SliderKind.None;
                    }
                }
                else
                {
                    SetHoveredCollider(widgetHit);
                    if (triggerPressed && !_wasTriggerPressed && widgetHit != null)
                    {
                        HandleColliderPressed(widgetHit, hitInfo);
                    }
                }
            }

            if (rightHand.isValid)
            {
                if (rightHand.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 stick))
                {
                    if (Mathf.Abs(stick.y) > 0.65f)
                    {
                        if (!_wasStickVertical)
                        {
                            MoveFocusVertical(stick.y < 0f ? 1 : -1);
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
                            AdjustFocusHorizontal(stick.x > 0f ? 1 : -1);
                            _wasStickHorizontal = true;
                        }
                    }
                    else
                    {
                        _wasStickHorizontal = false;
                    }
                }

                bool triggerFallbackActivate = triggerPressed && !_wasTriggerPressed && widgetHit == null;
                bool primaryActivate = primaryPressed && !_wasPrimaryPressed;
                if (triggerFallbackActivate || primaryActivate)
                {
                    ActivateFocusedControl();
                }
            }

            _wasTriggerPressed = triggerPressed;
            _wasPrimaryPressed = primaryPressed;
        }

        private void RaycastAllBoard(Ray ray, out Collider bestWidgetCol, out RaycastHit bestWidgetHit, out bool hitBoard)
        {
            bestWidgetCol = null;
            bestWidgetHit = default;
            hitBoard = false;

            RaycastHit[] hits = Physics.RaycastAll(ray, 12f);
            float bestDist = float.MaxValue;
            float boardDist = float.MaxValue;

            for (int i = 0; i < hits.Length; i++)
            {
                Collider c = hits[i].collider;
                if (c == null) continue;

                if (_buttonMap.ContainsKey(c) || _sliderMap.ContainsKey(c))
                {
                    if (hits[i].distance < bestDist)
                    {
                        bestDist = hits[i].distance;
                        bestWidgetCol = c;
                        bestWidgetHit = hits[i];
                    }
                }
                else if (c == _bgCollider && hits[i].distance < boardDist)
                {
                    boardDist = hits[i].distance;
                    hitBoard = true;
                    if (bestWidgetCol == null)
                    {
                        bestWidgetHit = hits[i];
                    }
                }
            }
        }

        private void HandleColliderPressed(Collider col, RaycastHit hitInfo)
        {
            if (_sliderMap.TryGetValue(col, out SliderWidget slider))
            {
                _activeDragSlider = slider.Kind;
                _focusRow = slider.Kind == SliderKind.PerceivedHr ? 1 : 4;
                ApplySliderValueFromWorldPoint(slider, hitInfo.point);
                return;
            }

            if (_buttonMap.TryGetValue(col, out ButtonWidget btn) && !btn.Disabled)
            {
                ActivateButtonWidget(btn);
            }
        }

        private void ApplySliderDragFromRay(SliderKind kind, Ray ray)
        {
            SliderWidget slider = kind == SliderKind.PerceivedHr ? _hrSlider : _fmsSlider;
            if (slider == null || slider.HitRoot == null) return;

            Plane boardPlane = new Plane(-slider.HitRoot.forward, slider.HitRoot.position);
            if (boardPlane.Raycast(ray, out float enter))
            {
                ApplySliderValueFromWorldPoint(slider, ray.GetPoint(enter));
            }
        }

        private void ApplySliderValueFromWorldPoint(SliderWidget slider, Vector3 worldPt)
        {
            Vector3 local = slider.HitRoot.InverseTransformPoint(worldPt);
            float halfW = slider.TrackWidth * 0.5f;
            float norm = Mathf.InverseLerp(-halfW, halfW, local.x);
            int val = Mathf.RoundToInt(Mathf.Lerp(slider.MinValue, slider.MaxValue, norm));

            bool changed = false;
            if (slider.Kind == SliderKind.PerceivedHr)
            {
                val = Mathf.Clamp(val, 30, 140);
                if (_draft.perceivedHrBpm != val)
                {
                    _draft.perceivedHrBpm = val;
                    changed = true;
                }
            }
            else if (slider.Kind == SliderKind.FmsDiscomfort)
            {
                val = Mathf.Clamp(val, 0, 20);
                if (_draft.fmsSickness != val)
                {
                    _draft.fmsSickness = val;
                    changed = true;
                }
            }

            if (changed)
            {
                RefreshVisualStates();
                OnDraftChanged?.Invoke(_draft);
            }
        }

        private void ActivateButtonWidget(ButtonWidget btn)
        {
            switch (btn.Kind)
            {
                case WidgetKind.ModeButton:
                    _selectedRunMode = (StudyRunMode)btn.IntArg;
                    _focusRow = 0;
                    RefreshVisualStates();
                    OnRunModeSelected?.Invoke(_selectedRunMode);
                    break;

                case WidgetKind.StartSessionButton:
                    OnStartSessionRequested?.Invoke();
                    break;

                case WidgetKind.QuitAppButton:
                    OnQuitApplicationRequested?.Invoke();
                    break;

                case WidgetKind.StartBlockButton:
                    OnStartNextBlockRequested?.Invoke();
                    break;

                case WidgetKind.AbortButton:
                    OnAbortRequested?.Invoke();
                    break;

                case WidgetKind.TwoAfcYesButton:
                    _focusRow = 0;
                    SetDraftMatched(true);
                    break;

                case WidgetKind.TwoAfcNoButton:
                    _focusRow = 0;
                    SetDraftMatched(false);
                    break;

                case WidgetKind.HrStepButton:
                    _focusRow = 1;
                    AdjustPerceivedHr(btn.IntArg);
                    break;

                case WidgetKind.SamValenceButton:
                    _focusRow = 2;
                    SetValence(btn.IntArg);
                    break;

                case WidgetKind.SamArousalButton:
                    _focusRow = 3;
                    SetArousal(btn.IntArg);
                    break;

                case WidgetKind.FmsStepButton:
                    _focusRow = 4;
                    AdjustFms(btn.IntArg);
                    break;

                case WidgetKind.SubmitSurveyButton:
                    if (_canSubmitNow)
                    {
                        OnResponseSubmitted?.Invoke(_draft);
                    }
                    break;

                case WidgetKind.ExitConfirmButton:
                    OnExitConfirmed?.Invoke();
                    break;

                case WidgetKind.ExitCancelButton:
                    OnExitCancelled?.Invoke();
                    break;

                case WidgetKind.RestartSessionButton:
                    OnRestartRequested?.Invoke();
                    break;
            }
        }

        // =====================================================================
        // Keyboard / Thumbstick Navigation Helpers
        // =====================================================================

        private void MoveFocusVertical(int delta)
        {
            switch (_activeScreen)
            {
                case BoardScreen.StartMenu:
                    _focusRow = (_focusRow + (delta > 0 ? 1 : 1)) % 2;
                    break;
                case BoardScreen.InterBlockSurvey:
                    _focusRow = (_focusRow + delta + 6) % 6;
                    break;
                default:
                    _focusRow = 0;
                    break;
            }
            RefreshVisualStates();
        }

        private void AdjustFocusHorizontal(int delta)
        {
            switch (_activeScreen)
            {
                case BoardScreen.StartMenu:
                    if (_focusRow == 0)
                    {
                        int nextMode = ((int)_selectedRunMode + delta + 4) % 4;
                        _selectedRunMode = (StudyRunMode)nextMode;
                        OnRunModeSelected?.Invoke(_selectedRunMode);
                    }
                    else
                    {
                        _focusActionCol = (_focusActionCol + delta + 2) % 2;
                    }
                    break;

                case BoardScreen.BetweenBlocksReady:
                case BoardScreen.ExitConfirm:
                case BoardScreen.ExitSummary:
                    _focusActionCol = (_focusActionCol + delta + 2) % 2;
                    break;

                case BoardScreen.InterBlockSurvey:
                    switch (_focusRow)
                    {
                        case 0:
                            SetDraftMatched(!_draft.matchedRealHeartbeat);
                            return;
                        case 1:
                            AdjustPerceivedHr(delta * 2);
                            return;
                        case 2:
                            SetValence(_draft.samValence + delta);
                            return;
                        case 3:
                            SetArousal(_draft.samArousal + delta);
                            return;
                        case 4:
                            AdjustFms(delta);
                            return;
                        case 5:
                            _focusActionCol = (_focusActionCol + delta + 2) % 2;
                            break;
                    }
                    break;
            }
            RefreshVisualStates();
        }

        private void ActivateFocusedControl()
        {
            switch (_activeScreen)
            {
                case BoardScreen.StartMenu:
                    if (_focusRow == 0)
                    {
                        _focusRow = 1;
                        _focusActionCol = 0;
                        RefreshVisualStates();
                    }
                    else
                    {
                        if (_focusActionCol == 0) OnStartSessionRequested?.Invoke();
                        else OnQuitApplicationRequested?.Invoke();
                    }
                    break;

                case BoardScreen.BetweenBlocksReady:
                    if (_focusActionCol == 0) OnStartNextBlockRequested?.Invoke();
                    else OnAbortRequested?.Invoke();
                    break;

                case BoardScreen.InterBlockSurvey:
                    if (_focusRow == 0)
                    {
                        SetDraftMatched(!_draft.matchedRealHeartbeat);
                    }
                    else if (_focusRow < 5)
                    {
                        _focusRow++;
                        RefreshVisualStates();
                    }
                    else
                    {
                        if (_focusActionCol == 0)
                        {
                            if (_canSubmitNow) OnResponseSubmitted?.Invoke(_draft);
                        }
                        else
                        {
                            OnAbortRequested?.Invoke();
                        }
                    }
                    break;

                case BoardScreen.ExitConfirm:
                    if (_focusActionCol == 0) OnExitConfirmed?.Invoke();
                    else OnExitCancelled?.Invoke();
                    break;

                case BoardScreen.ExitSummary:
                    if (_focusActionCol == 0) OnRestartRequested?.Invoke();
                    else OnQuitApplicationRequested?.Invoke();
                    break;
            }
        }

        // =====================================================================
        // Draft Mutations & Visual State Sync
        // =====================================================================

        private void SetDraftMatched(bool matched)
        {
            if (_draft.matchedRealHeartbeat == matched) return;
            _draft.matchedRealHeartbeat = matched;
            RefreshVisualStates();
            OnDraftChanged?.Invoke(_draft);
        }

        private void AdjustPerceivedHr(int delta)
        {
            int next = Mathf.Clamp(_draft.perceivedHrBpm + delta, 30, 140);
            if (_draft.perceivedHrBpm == next) return;
            _draft.perceivedHrBpm = next;
            RefreshVisualStates();
            OnDraftChanged?.Invoke(_draft);
        }

        private void SetValence(int val)
        {
            int next = Mathf.Clamp(val, 1, 9);
            if (_draft.samValence == next) return;
            _draft.samValence = next;
            RefreshVisualStates();
            OnDraftChanged?.Invoke(_draft);
        }

        private void SetArousal(int val)
        {
            int next = Mathf.Clamp(val, 1, 9);
            if (_draft.samArousal == next) return;
            _draft.samArousal = next;
            RefreshVisualStates();
            OnDraftChanged?.Invoke(_draft);
        }

        private void AdjustFms(int delta)
        {
            int next = Mathf.Clamp(_draft.fmsSickness + delta, 0, 20);
            if (_draft.fmsSickness == next) return;
            _draft.fmsSickness = next;
            RefreshVisualStates();
            OnDraftChanged?.Invoke(_draft);
        }

        private void UpdateSurveyHeaderAndSubmitLabel()
        {
            int mins = Mathf.FloorToInt(_washoutRemainingSec / 60f);
            int secs = Mathf.FloorToInt(_washoutRemainingSec % 60f);
            _headerText.text = $"Block {_surveyTrialNum} / {_surveyTotalTrials} — Zwischenumfrage & Ruhepause ({mins:00}:{secs:00})";

            if (_btnSubmitSurvey != null)
            {
                _btnSubmitSurvey.Disabled = !_canSubmitNow;
                if (!_canSubmitNow)
                {
                    _btnSubmitSurvey.Label.text = $"Bitte noch {Mathf.CeilToInt(_washoutRemainingSec)} s ruhen...";
                }
                else
                {
                    _btnSubmitSurvey.Label.text = _surveyTrialNum >= _surveyTotalTrials
                        ? "Speichern & Testlauf abschließen"
                        : "Antworten speichern & weiter";
                }
            }
        }

        private void RefreshVisualStates()
        {
            if (_activeScreen == BoardScreen.StartMenu)
            {
                for (int i = 0; i < _modeButtons.Length; i++)
                {
                    _modeButtons[i].Selected = (int)_selectedRunMode == i;
                }
                _startBtn.Selected = (_focusRow == 1 && _focusActionCol == 0);
                _startQuitBtn.Selected = (_focusRow == 1 && _focusActionCol == 1);
            }
            else if (_activeScreen == BoardScreen.BetweenBlocksReady)
            {
                _startBlockBtn.Selected = _focusActionCol == 0;
                _betweenAbortBtn.Selected = _focusActionCol == 1;
            }
            else if (_activeScreen == BoardScreen.ExitConfirm)
            {
                _btnExitConfirm.Selected = _focusActionCol == 0;
                _btnExitCancel.Selected = _focusActionCol == 1;
            }
            else if (_activeScreen == BoardScreen.ExitSummary)
            {
                _btnRestartSession.Selected = _focusActionCol == 0;
                _btnSummaryQuit.Selected = _focusActionCol == 1;
            }
            else if (_activeScreen == BoardScreen.InterBlockSurvey)
            {
                RefreshSurveyVisuals();
            }

            RefreshAllButtonMaterials();
        }

        private void RefreshSurveyVisuals()
        {
            float[] rowHighlightY = { 0.355f, 0.205f, 0.055f, -0.095f, -0.245f, -0.415f };
            if (_surveyRowHighlight != null)
            {
                _surveyRowHighlight.localPosition = new Vector3(0f, rowHighlightY[Mathf.Clamp(_focusRow, 0, 5)], -0.003f);
            }

            bool fmsWarn = _draft.fmsSickness >= _fmsSafetyThreshold;
            _surveyRowLabels[0].text = "1. Passte das Feedback zu Ihrem eigenen Herzschlag?";
            _surveyRowLabels[1].text = $"2. Geschätzter eigener Puls (30–140 BPM):  {_draft.perceivedHrBpm} BPM";
            _surveyRowLabels[2].text = $"3. Stimmung / Valenz (1 unangenehm – 9 angenehm):  {_draft.samValence} / 9";
            _surveyRowLabels[3].text = $"4. Aufregung / Arousal (1 ruhig – 9 sehr aufgeregt):  {_draft.samArousal} / 9";
            _surveyRowLabels[4].text = fmsWarn
                ? $"5. Unwohlsein / Übelkeit FMS:  {_draft.fmsSickness} / 20  [!] Sicherheitshinweis aktiv"
                : $"5. Unwohlsein / Übelkeit FMS (0 kein – 20 stark):  {_draft.fmsSickness} / 20";

            for (int i = 0; i < 5; i++)
            {
                bool active = _focusRow == i;
                Color c = (i == 4 && fmsWarn) ? WarningColor : (active ? ActiveRowColor : NormalRowColor);
                _surveyRowLabels[i].color = c;
                _surveyRowLabels[i].fontStyle = active ? FontStyle.Bold : FontStyle.Normal;
            }

            _btn2AfcYes.Selected = _draft.matchedRealHeartbeat;
            _btn2AfcNo.Selected = !_draft.matchedRealHeartbeat;

            for (int v = 0; v < 9; v++)
            {
                _valenceButtons[v].Selected = _draft.samValence == (v + 1);
            }
            for (int a = 0; a < 9; a++)
            {
                _arousalButtons[a].Selected = _draft.samArousal == (a + 1);
            }

            UpdateSliderVisual(_hrSlider, _draft.perceivedHrBpm, warning: false);
            UpdateSliderVisual(_fmsSlider, _draft.fmsSickness, warning: fmsWarn);

            RefreshActionButtonStyles();
        }

        private void RefreshActionButtonStyles()
        {
            if (_btnSubmitSurvey == null || _btnAbortSurvey == null) return;
            _btnSubmitSurvey.Selected = (_focusRow == 5 && _focusActionCol == 0);
            _btnAbortSurvey.Selected = (_focusRow == 5 && _focusActionCol == 1);
        }

        private void UpdateSliderVisual(SliderWidget slider, float val, bool warning)
        {
            if (slider == null) return;
            float norm = Mathf.InverseLerp(slider.MinValue, slider.MaxValue, val);
            float fillW = Mathf.Max(0.01f, slider.TrackWidth * norm);
            float leftEdge = -slider.TrackWidth * 0.5f;

            slider.FillTransform.localScale = new Vector3(fillW, 0.026f, 1f);
            slider.FillTransform.localPosition = new Vector3(leftEdge + fillW * 0.5f, 0f, -0.002f);
            slider.FillRenderer.sharedMaterial = warning ? _fillWarnMat : _fillNormalMat;

            float knobX = Mathf.Lerp(leftEdge, -leftEdge, norm);
            slider.KnobTransform.localPosition = new Vector3(knobX, 0f, -0.004f);
        }

        private void SetHoveredCollider(Collider next)
        {
            if (_hoveredCollider == next) return;
            _hoveredCollider = next;
            RefreshAllButtonMaterials();
        }

        private void RefreshAllButtonMaterials()
        {
            for (int i = 0; i < _allButtons.Count; i++)
            {
                ButtonWidget bw = _allButtons[i];
                if (bw == null || bw.BgRenderer == null) continue;

                bool hovered = _hoveredCollider != null && _hoveredCollider == bw.Collider;
                Material mat;
                if (bw.Disabled)
                {
                    mat = _btnDisabledMat;
                }
                else if (bw.Kind == WidgetKind.AbortButton || bw.Kind == WidgetKind.ExitConfirmButton)
                {
                    mat = hovered ? _btnDangerHoverMat : _btnDangerMat;
                }
                else if (bw.Kind == WidgetKind.StartSessionButton || bw.Kind == WidgetKind.StartBlockButton ||
                         bw.Kind == WidgetKind.SubmitSurveyButton || bw.Kind == WidgetKind.RestartSessionButton)
                {
                    mat = (hovered || bw.Selected) ? _btnPrimaryHoverMat : _btnPrimaryMat;
                }
                else if (bw.Selected)
                {
                    mat = _btnSelectedMat;
                }
                else
                {
                    mat = hovered ? _btnHoverMat : _btnNormalMat;
                }

                if (mat != null)
                {
                    bw.BgRenderer.sharedMaterial = mat;
                }
            }
        }

        private void SetVrLaserActive(bool active, Vector3 start, Vector3 end, bool showDot)
        {
            if (_vrLaserLine != null)
            {
                _vrLaserLine.enabled = active;
                if (active)
                {
                    _vrLaserLine.SetPosition(0, start);
                    _vrLaserLine.SetPosition(1, end);
                }
            }
            if (_vrHitDot != null)
            {
                _vrHitDot.SetActive(active && showDot);
                if (active && showDot)
                {
                    _vrHitDot.transform.position = end;
                }
            }
        }
    }
}
