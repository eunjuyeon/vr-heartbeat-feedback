using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

namespace VRHeartbeatStudy
{
    /// <summary>
    /// Standalone, environment-isolated fullscreen study UI for both Desktop and Meta Quest 3S VR.
    /// Hides the forest clearing and avatar body while active so the menu and inter-block survey
    /// appear as a crisp, high-contrast, distraction-free screen without external UI/TMP packages.
    /// Supports 5 screens: StartMenu, BetweenBlocksReady, InterBlockSurvey, ExitConfirm, ExitSummary.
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

        private const float DesignWidth = 2.16f;
        private const float DesignHeight = 1.36f;

        [Header("Panel Appearance")]
        public Material panelBackgroundMaterial;
        public Material panelAccentMaterial;
        public Shader crispFontShader;
        public Vector2 panelSize = new Vector2(DesignWidth, DesignHeight);

        [Header("Interaction References")]
        public Camera headCamera;
        public Transform rightHandAnchor;
        public Transform leftHandAnchor;
        public GameObject environmentRoot;

        [Header("Fullscreen & Isolated Mode")]
        public bool isolateFromEnvironmentWhenShown = true;
        public bool desktopFullscreenCameraLock = true;
        public float desktopFullscreenDistance = 1.65f;
        public float vrTheaterDistance = 1.65f;
        public float vrTheaterScale = 0.8f;
        public float vrRecenterAngleThresholdDeg = 52f;
        public Color isolatedBackdropColor = new Color(0.045f, 0.062f, 0.088f, 1f);

        [Header("Gaze-Aligned Placement (VR Theater)")]
        public bool alignToGazeWhenShown = true;
        public float boardDistanceMeters = 1.65f;
        public float boardHeightOffset = 0.0f;
        public float boardTiltDeg = 2f;

        /// <summary>
        /// Optional callback supplied by StudySessionManager to prevent mouse clicks on
        /// desktop IMGUI overlays from clicking through to the fullscreen board.
        /// </summary>
        public Func<bool> IsPointerBlockedByOverlay;

        public bool IsVisible => _isVisible;
        public BoardScreen ActiveScreen => _activeScreen;
        public bool IsPointerOverBoardOrDragging => _isVisible && (_pointerOverBoard || _activeDragSlider != SliderKind.None);
        public bool IsEnvironmentIsolated => _isolationActive;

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

        private Transform _contentRoot;
        private GameObject _fullscreenBackdrop;

        private Shader _spriteShader;
        private Material _fullscreenBackdropMat;
        private Material _outerBorderMat;
        private Material _runtimeBgMat;
        private Material _runtimeAccentMat;
        private Material _dividerMat;
        private Material _infoCardMat;
        private Material _rowCardMat;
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
        private Material _laserMat;
        private Material _crispFontMat;
        private Font _studyFont;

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
        private readonly ButtonWidget[] _modeButtons = new ButtonWidget[5];
        private ButtonWidget _startBtn;
        private ButtonWidget _startQuitBtn;
        private StudyRunMode _selectedRunMode = StudyRunMode.AudioTestRun_Quick;

        // BetweenBlocks refs
        private TextMesh _betweenBodyText;
        private ButtonWidget _startBlockBtn;
        private ButtonWidget _betweenAbortBtn;

        // Survey refs
        private Transform _surveyRowHighlight;
        private MeshRenderer _surveyRowHighlightRenderer;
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

        // Environment isolation snapshot
        private bool _isolationActive;
        private GameObject _cachedEnvironmentRoot;
        private bool _savedEnvWasActive;
        private Camera _savedCameraRef;
        private CameraClearFlags _savedCameraClearFlags;
        private Color _savedCameraBgColor;
        private bool _savedFogEnabled;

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

        private static readonly Color HeaderTextColor = new Color(0.84f, 0.99f, 0.92f, 1f);
        private static readonly Color SubHeaderColor = new Color(0.76f, 0.86f, 0.91f, 1f);
        private static readonly Color NormalRowColor = new Color(0.94f, 0.97f, 0.98f, 1f);
        private static readonly Color ActiveRowColor = new Color(0.56f, 0.98f, 0.78f, 1f);
        private static readonly Color WarningColor = new Color(1.0f, 0.56f, 0.34f, 1f);
        private static readonly Color FooterColor = new Color(0.68f, 0.78f, 0.83f, 1f);
        private static readonly Color TickLabelColor = new Color(0.72f, 0.81f, 0.86f, 1f);

        private void Awake()
        {
            ResolveFallbackReferences();
            BuildBoardHierarchy();
            Hide();
        }

        private void OnEnable()
        {
            Font.textureRebuilt += HandleFontTextureRebuilt;
        }

        private void OnDisable()
        {
            Font.textureRebuilt -= HandleFontTextureRebuilt;
            ExitIsolatedMode();
        }

        private void OnDestroy()
        {
            Font.textureRebuilt -= HandleFontTextureRebuilt;
            ExitIsolatedMode();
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
            if (_cachedEnvironmentRoot == null)
            {
                _cachedEnvironmentRoot = environmentRoot != null ? environmentRoot : GameObject.Find("ForestEnvironment");
            }
        }

        public void EnsureBoardBuilt()
        {
            if (boardRoot != null && _contentRoot != null && _headerText != null && _surveyGroup != null && _startMenuGroup != null)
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

            // Edge-to-edge solid studio backdrop behind the content card
            _fullscreenBackdrop = CreateQuad("FullscreenBackdrop", boardRoot.transform,
                new Vector3(0f, 0f, 0.025f), new Vector3(4.2f, 2.6f, 1f), _fullscreenBackdropMat);

            // Scaled UI card container
            GameObject contentGo = new GameObject("ContentRoot");
            contentGo.transform.SetParent(boardRoot.transform, false);
            _contentRoot = contentGo.transform;

            // Subtle frame border behind card
            CreateQuad("OuterBorder", _contentRoot,
                new Vector3(0f, 0f, 0.004f), new Vector3(DesignWidth + 0.024f, DesignHeight + 0.024f, 1f),
                _outerBorderMat);

            // Opaque card background + collider
            GameObject bgQuad = CreateQuad("PanelBackground", _contentRoot,
                Vector3.zero, new Vector3(DesignWidth, DesignHeight, 1f),
                _runtimeBgMat);
            BoxCollider bgCol = bgQuad.AddComponent<BoxCollider>();
            bgCol.size = new Vector3(1f, 1f, 0.02f);
            _bgCollider = bgCol;

            // Top accent strip & crisp dividers
            CreateQuad("TopAccentBar", _contentRoot,
                new Vector3(0f, DesignHeight * 0.5f - 0.015f, -0.002f),
                new Vector3(DesignWidth, 0.030f, 1f),
                panelAccentMaterial != null ? panelAccentMaterial : _runtimeAccentMat);

            CreateQuad("HeaderDivider", _contentRoot,
                new Vector3(0f, 0.482f, -0.002f), new Vector3(2.00f, 0.004f, 1f), _dividerMat);

            CreateQuad("FooterDivider", _contentRoot,
                new Vector3(0f, -0.575f, -0.002f), new Vector3(2.00f, 0.004f, 1f), _dividerMat);

            _headerText = CreateTextObject("HeaderText", _contentRoot,
                new Vector3(0f, 0.625f, -0.014f),
                TextAnchor.UpperCenter, 96, 0.0044f, HeaderTextColor, FontStyle.Bold);

            _subHeaderText = CreateTextObject("SubHeaderText", _contentRoot,
                new Vector3(0f, 0.545f, -0.014f),
                TextAnchor.UpperCenter, 76, 0.0035f, SubHeaderColor, FontStyle.Normal);

            _footerText = CreateTextObject("FooterText", _contentRoot,
                new Vector3(0f, -0.640f, -0.014f),
                TextAnchor.LowerCenter, 68, 0.0031f, FooterColor, FontStyle.Italic);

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

            _fullscreenBackdropMat = CreateMat(isolatedBackdropColor, 2945);
            _outerBorderMat = CreateMat(new Color(0.14f, 0.21f, 0.27f, 1f), 2948);
            _runtimeBgMat = CreateMat(new Color(0.065f, 0.092f, 0.125f, 1f), 2950);
            _runtimeAccentMat = CreateMat(new Color(0.22f, 0.74f, 0.56f, 1f), 2952);
            _dividerMat = CreateMat(new Color(0.15f, 0.22f, 0.29f, 1f), 2952);
            _infoCardMat = CreateMat(new Color(0.088f, 0.125f, 0.168f, 1f), 2952);
            _rowCardMat = CreateMat(new Color(0.084f, 0.118f, 0.160f, 1f), 2952);
            _rowHighlightMat = CreateMat(new Color(0.13f, 0.30f, 0.25f, 1f), 2953);
            _trackMat = CreateMat(new Color(0.17f, 0.23f, 0.29f, 1f), 2955);
            _fillNormalMat = CreateMat(new Color(0.24f, 0.76f, 0.56f, 1f), 2957);
            _fillWarnMat = CreateMat(new Color(0.92f, 0.38f, 0.24f, 1f), 2957);
            _knobMat = CreateMat(new Color(0.95f, 0.99f, 0.97f, 1f), 2959);

            _btnNormalMat = CreateMat(new Color(0.14f, 0.19f, 0.25f, 1f), 2955);
            _btnHoverMat = CreateMat(new Color(0.23f, 0.31f, 0.39f, 1f), 2955);
            _btnSelectedMat = CreateMat(new Color(0.18f, 0.62f, 0.46f, 1f), 2955);
            _btnPrimaryMat = CreateMat(new Color(0.16f, 0.56f, 0.42f, 1f), 2955);
            _btnPrimaryHoverMat = CreateMat(new Color(0.22f, 0.70f, 0.53f, 1f), 2955);
            _btnDangerMat = CreateMat(new Color(0.56f, 0.19f, 0.20f, 1f), 2955);
            _btnDangerHoverMat = CreateMat(new Color(0.75f, 0.25f, 0.26f, 1f), 2955);
            _btnDisabledMat = CreateMat(new Color(0.18f, 0.20f, 0.23f, 0.75f), 2955);
            _laserMat = CreateMat(new Color(0.45f, 0.96f, 0.78f, 0.95f), 3010);

            Shader fontShader = crispFontShader != null ? crispFontShader : Shader.Find("Custom/VRStudy/CrispFont");
            if (fontShader != null)
            {
                _crispFontMat = new Material(fontShader) { renderQueue = 3000 };
                _runtimeMaterials.Add(_crispFontMat);
            }
            else
            {
                _crispFontMat = null;
            }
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
            _startMenuGroup.transform.SetParent(_contentRoot, false);

            CreateTextObject("ModeLabel", _startMenuGroup.transform,
                new Vector3(-0.96f, 0.435f, -0.014f),
                TextAnchor.UpperLeft, 76, 0.0036f, ActiveRowColor, FontStyle.Bold).text = "1. Studienmodus wählen:";

            string[] modeLabels =
            {
                "Quick Audio\n(2x ~2 Min)",
                "Echtzeit Audio\n(2x ~9 Min)",
                "Vollstudie 3x2\n(6x ~27 Min)",
                "Quick Visual\n(2x ~2 Min)",
                "Quick Haptik\n(2x ~2 Min)"
            };
            float[] modeX = { -0.784f, -0.392f, 0f, 0.392f, 0.784f };
            for (int i = 0; i < modeLabels.Length; i++)
            {
                _modeButtons[i] = CreateButton($"ModeBtn_{i}", _startMenuGroup.transform,
                    new Vector3(modeX[i], 0.295f, -0.005f), new Vector2(0.372f, 0.165f),
                    modeLabels[i], 64, 0.0029f, WidgetKind.ModeButton, i);
            }

            CreateQuad("StartInfoCard", _startMenuGroup.transform,
                new Vector3(0f, -0.075f, -0.002f), new Vector3(1.96f, 0.44f, 1f), _infoCardMat);

            _startInfoText = CreateTextObject("StartInfoText", _startMenuGroup.transform,
                new Vector3(-0.90f, -0.075f, -0.014f),
                TextAnchor.MiddleLeft, 76, 0.0036f, NormalRowColor, FontStyle.Normal);

            _startBtn = CreateButton("StartSessionBtn", _startMenuGroup.transform,
                new Vector3(-0.33f, -0.445f, -0.005f), new Vector2(1.22f, 0.140f),
                "Testlauf starten", 84, 0.0040f, WidgetKind.StartSessionButton, 0);

            _startQuitBtn = CreateButton("StartQuitBtn", _startMenuGroup.transform,
                new Vector3(0.64f, -0.445f, -0.005f), new Vector2(0.60f, 0.140f),
                "Beenden", 80, 0.0038f, WidgetKind.QuitAppButton, 0);
        }

        private void BuildBetweenBlocksScreen()
        {
            _betweenBlocksGroup = new GameObject("Screen_BetweenBlocks");
            _betweenBlocksGroup.transform.SetParent(_contentRoot, false);

            CreateQuad("BetweenInfoCard", _betweenBlocksGroup.transform,
                new Vector3(0f, 0.06f, -0.002f), new Vector3(1.92f, 0.64f, 1f), _infoCardMat);

            _betweenBodyText = CreateTextObject("BetweenBodyText", _betweenBlocksGroup.transform,
                new Vector3(0f, 0.06f, -0.014f),
                TextAnchor.MiddleCenter, 80, 0.0038f, NormalRowColor, FontStyle.Normal);

            _startBlockBtn = CreateButton("StartBlockBtn", _betweenBlocksGroup.transform,
                new Vector3(-0.33f, -0.43f, -0.005f), new Vector2(1.22f, 0.145f),
                "Block starten", 84, 0.0040f, WidgetKind.StartBlockButton, 0);

            _betweenAbortBtn = CreateButton("BetweenAbortBtn", _betweenBlocksGroup.transform,
                new Vector3(0.64f, -0.43f, -0.005f), new Vector2(0.60f, 0.145f),
                "Abbrechen (Exit)", 76, 0.0036f, WidgetKind.AbortButton, 0);
        }

        private void BuildSurveyScreen()
        {
            _surveyGroup = new GameObject("Screen_InterBlockSurvey");
            _surveyGroup.transform.SetParent(_contentRoot, false);

            float[] rowCardY = { 0.375f, 0.205f, 0.035f, -0.135f, -0.305f };
            for (int r = 0; r < rowCardY.Length; r++)
            {
                CreateQuad($"RowCard_{r}", _surveyGroup.transform,
                    new Vector3(0f, rowCardY[r], -0.002f), new Vector3(1.98f, 0.156f, 1f), _rowCardMat);
            }

            GameObject hlQuad = CreateQuad("ActiveRowHighlight", _surveyGroup.transform,
                new Vector3(0f, 0.375f, -0.003f), new Vector3(1.98f, 0.156f, 1f), _rowHighlightMat);
            _surveyRowHighlight = hlQuad.transform;
            _surveyRowHighlightRenderer = hlQuad.GetComponent<MeshRenderer>();

            _surveyRowLabels = new TextMesh[5];

            // Row 0: 2AFC
            _surveyRowLabels[0] = CreateTextObject("RowLabel_0", _surveyGroup.transform,
                new Vector3(-0.94f, 0.438f, -0.014f),
                TextAnchor.UpperLeft, 76, 0.0035f, NormalRowColor, FontStyle.Normal);
            _btn2AfcYes = CreateButton("Btn2AfcYes", _surveyGroup.transform,
                new Vector3(-0.38f, 0.342f, -0.005f), new Vector2(0.62f, 0.074f),
                "JA — Echt", 74, 0.0035f, WidgetKind.TwoAfcYesButton, 1);
            _btn2AfcNo = CreateButton("Btn2AfcNo", _surveyGroup.transform,
                new Vector3(0.34f, 0.342f, -0.005f), new Vector2(0.68f, 0.074f),
                "NEIN — Verändert", 74, 0.0035f, WidgetKind.TwoAfcNoButton, 0);

            // Row 1: Perceived HR Slider (30..140 BPM)
            _surveyRowLabels[1] = CreateTextObject("RowLabel_1", _surveyGroup.transform,
                new Vector3(-0.94f, 0.272f, -0.014f),
                TextAnchor.UpperLeft, 76, 0.0035f, NormalRowColor, FontStyle.Normal);
            _btnHrMinus = CreateButton("BtnHrMinus", _surveyGroup.transform,
                new Vector3(-0.85f, 0.194f, -0.005f), new Vector2(0.15f, 0.062f),
                "-5", 72, 0.0034f, WidgetKind.HrStepButton, -5);
            _hrSlider = CreateSlider("HrSlider", _surveyGroup.transform,
                new Vector3(-0.02f, 0.194f, -0.005f), 1.36f, 30f, 140f, 1f,
                SliderKind.PerceivedHr, WidgetKind.HrSliderTrack);
            _btnHrPlus = CreateButton("BtnHrPlus", _surveyGroup.transform,
                new Vector3(0.81f, 0.194f, -0.005f), new Vector2(0.15f, 0.062f),
                "+5", 72, 0.0034f, WidgetKind.HrStepButton, 5);

            CreateSliderTicks(_surveyGroup.transform, "HrTick", new[] { "30", "60", "90", "115", "140 BPM" }, -0.70f, 0.66f, 0.152f);

            // Row 2: SAM Valence (1..9)
            _surveyRowLabels[2] = CreateTextObject("RowLabel_2", _surveyGroup.transform,
                new Vector3(-0.94f, 0.098f, -0.014f),
                TextAnchor.UpperLeft, 76, 0.0035f, NormalRowColor, FontStyle.Normal);
            for (int v = 1; v <= 9; v++)
            {
                float bx = Mathf.Lerp(-0.82f, 0.82f, (v - 1) / 8f);
                _valenceButtons[v - 1] = CreateButton($"ValBtn_{v}", _surveyGroup.transform,
                    new Vector3(bx, 0.002f, -0.005f), new Vector2(0.175f, 0.068f),
                    v.ToString(), 74, 0.0035f, WidgetKind.SamValenceButton, v);
            }

            // Row 3: SAM Arousal (1..9)
            _surveyRowLabels[3] = CreateTextObject("RowLabel_3", _surveyGroup.transform,
                new Vector3(-0.94f, -0.072f, -0.014f),
                TextAnchor.UpperLeft, 76, 0.0035f, NormalRowColor, FontStyle.Normal);
            for (int a = 1; a <= 9; a++)
            {
                float bx = Mathf.Lerp(-0.82f, 0.82f, (a - 1) / 8f);
                _arousalButtons[a - 1] = CreateButton($"AroBtn_{a}", _surveyGroup.transform,
                    new Vector3(bx, -0.168f, -0.005f), new Vector2(0.175f, 0.068f),
                    a.ToString(), 74, 0.0035f, WidgetKind.SamArousalButton, a);
            }

            // Row 4: FMS Discomfort (0..20)
            _surveyRowLabels[4] = CreateTextObject("RowLabel_4", _surveyGroup.transform,
                new Vector3(-0.94f, -0.238f, -0.014f),
                TextAnchor.UpperLeft, 76, 0.0035f, NormalRowColor, FontStyle.Normal);
            _btnFmsMinus = CreateButton("BtnFmsMinus", _surveyGroup.transform,
                new Vector3(-0.85f, -0.316f, -0.005f), new Vector2(0.15f, 0.062f),
                "-", 74, 0.0035f, WidgetKind.FmsStepButton, -1);
            _fmsSlider = CreateSlider("FmsSlider", _surveyGroup.transform,
                new Vector3(-0.02f, -0.316f, -0.005f), 1.36f, 0f, 20f, 1f,
                SliderKind.FmsDiscomfort, WidgetKind.FmsSliderTrack);
            _btnFmsPlus = CreateButton("BtnFmsPlus", _surveyGroup.transform,
                new Vector3(0.81f, -0.316f, -0.005f), new Vector2(0.15f, 0.062f),
                "+", 74, 0.0035f, WidgetKind.FmsStepButton, 1);

            CreateSliderTicks(_surveyGroup.transform, "FmsTick", new[] { "0 kein", "5 leicht", "10 mäßig", "15 stark", "20 extrem" }, -0.70f, 0.66f, -0.358f);

            // Row 5: Action buttons
            _btnSubmitSurvey = CreateButton("BtnSubmitSurvey", _surveyGroup.transform,
                new Vector3(-0.33f, -0.475f, -0.005f), new Vector2(1.22f, 0.115f),
                "Antworten speichern & weiter", 78, 0.0037f, WidgetKind.SubmitSurveyButton, 0);
            _btnAbortSurvey = CreateButton("BtnAbortSurvey", _surveyGroup.transform,
                new Vector3(0.64f, -0.475f, -0.005f), new Vector2(0.60f, 0.115f),
                "Abbrechen (Exit)", 74, 0.0035f, WidgetKind.AbortButton, 0);
        }

        private void CreateSliderTicks(Transform parent, string prefix, string[] labels, float xMin, float xMax, float y)
        {
            for (int t = 0; t < labels.Length; t++)
            {
                float nx = t / (float)(labels.Length - 1);
                float tx = Mathf.Lerp(xMin, xMax, nx);
                CreateTextObject($"{prefix}_{t}", parent,
                    new Vector3(tx, y, -0.014f),
                    TextAnchor.UpperCenter, 60, 0.0029f, TickLabelColor, FontStyle.Normal).text = labels[t];
            }
        }

        private void BuildExitConfirmScreen()
        {
            _exitConfirmGroup = new GameObject("Screen_ExitConfirm");
            _exitConfirmGroup.transform.SetParent(_contentRoot, false);

            CreateQuad("ExitConfirmCard", _exitConfirmGroup.transform,
                new Vector3(0f, 0.05f, -0.002f), new Vector3(1.84f, 0.56f, 1f), _infoCardMat);

            _exitConfirmBodyText = CreateTextObject("ExitConfirmBodyText", _exitConfirmGroup.transform,
                new Vector3(0f, 0.05f, -0.014f),
                TextAnchor.MiddleCenter, 82, 0.0039f, NormalRowColor, FontStyle.Normal);

            _btnExitConfirm = CreateButton("BtnExitConfirm", _exitConfirmGroup.transform,
                new Vector3(-0.48f, -0.42f, -0.005f), new Vector2(0.92f, 0.145f),
                "Ja, sicher beenden & speichern", 74, 0.0035f, WidgetKind.ExitConfirmButton, 0);

            _btnExitCancel = CreateButton("BtnExitCancel", _exitConfirmGroup.transform,
                new Vector3(0.48f, -0.42f, -0.005f), new Vector2(0.88f, 0.145f),
                "Zurück zum Testlauf", 76, 0.0036f, WidgetKind.ExitCancelButton, 0);
        }

        private void BuildExitSummaryScreen()
        {
            _exitSummaryGroup = new GameObject("Screen_ExitSummary");
            _exitSummaryGroup.transform.SetParent(_contentRoot, false);

            CreateQuad("ExitSummaryCard", _exitSummaryGroup.transform,
                new Vector3(0f, 0.04f, -0.002f), new Vector3(1.96f, 0.72f, 1f), _infoCardMat);

            _exitSummaryBodyText = CreateTextObject("ExitSummaryBodyText", _exitSummaryGroup.transform,
                new Vector3(-0.92f, 0.35f, -0.014f),
                TextAnchor.UpperLeft, 68, 0.0032f, NormalRowColor, FontStyle.Normal);

            _btnRestartSession = CreateButton("BtnRestartSession", _exitSummaryGroup.transform,
                new Vector3(-0.33f, -0.45f, -0.005f), new Vector2(1.22f, 0.135f),
                "Neuen Testlauf starten", 80, 0.0038f, WidgetKind.RestartSessionButton, 0);

            _btnSummaryQuit = CreateButton("BtnSummaryQuit", _exitSummaryGroup.transform,
                new Vector3(0.64f, -0.45f, -0.005f), new Vector2(0.60f, 0.135f),
                "Beenden", 80, 0.0038f, WidgetKind.QuitAppButton, 0);
        }

        private void BuildVrLaserRig()
        {
            GameObject laserGo = new GameObject("BoardVRLaser");
            laserGo.transform.SetParent(transform, false);
            _vrLaserLine = laserGo.AddComponent<LineRenderer>();
            _vrLaserLine.useWorldSpace = true;
            _vrLaserLine.positionCount = 2;
            _vrLaserLine.startWidth = 0.0055f;
            _vrLaserLine.endWidth = 0.0025f;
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
            _vrHitDot.transform.localScale = Vector3.one * 0.026f;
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
            float charSize,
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
                TextAnchor.MiddleCenter, fontSize, charSize, NormalRowColor, FontStyle.Bold);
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
            col.size = new Vector3(trackWidth + 0.04f, 0.092f, 0.024f);

            CreateQuad("Track", root.transform, Vector3.zero, new Vector3(trackWidth, 0.030f, 1f), _trackMat);
            GameObject fillGo = CreateQuad("Fill", root.transform, new Vector3(0f, 0f, -0.002f), new Vector3(trackWidth * 0.5f, 0.030f, 1f), _fillNormalMat);
            GameObject knobGo = CreateQuad("Knob", root.transform, new Vector3(0f, 0f, -0.004f), new Vector3(0.036f, 0.058f, 1f), _knobMat);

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

        private TextMesh CreateTextObject(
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
            bool leftAligned = anchor == TextAnchor.UpperLeft || anchor == TextAnchor.MiddleLeft || anchor == TextAnchor.LowerLeft;
            tm.alignment = leftAligned ? TextAlignment.Left : TextAlignment.Center;
            tm.fontSize = fontSize;
            tm.characterSize = charSize;
            tm.color = color;
            tm.fontStyle = style;

            if (_studyFont == null && tm.font != null)
            {
                _studyFont = tm.font;
            }
            if (_crispFontMat != null)
            {
                MeshRenderer mr = go.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    mr.sharedMaterial = _crispFontMat;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }
                SyncFontTexture();
            }
            return tm;
        }

        private void HandleFontTextureRebuilt(Font rebuiltFont)
        {
            if (rebuiltFont != null && (_studyFont == null || rebuiltFont == _studyFont))
            {
                _studyFont = rebuiltFont;
                SyncFontTexture();
            }
        }

        private void SyncFontTexture()
        {
            if (_crispFontMat == null || _studyFont == null || _studyFont.material == null) return;
            Texture tex = _studyFont.material.mainTexture;
            if (tex != null && _crispFontMat.mainTexture != tex)
            {
                _crispFontMat.mainTexture = tex;
            }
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
            if (visible)
            {
                EnterIsolatedMode();
            }
            else
            {
                _hoveredCollider = null;
                _pointerOverBoard = false;
                _activeDragSlider = SliderKind.None;
                SetVrLaserActive(false, Vector3.zero, Vector3.zero, false);
                ExitIsolatedMode();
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
            _subHeaderText.text = $"Proband: {participantId}   |   Ablauf: {orderSummary}   |   Sensor: {sensorStatusText}";

            string modeDesc = selectedMode switch
            {
                StudyRunMode.AudioTestRun_Quick => "Audio-Testlauf (Kurz): 2 Blöcke (Normal 0% & +20% verblindet)\nPro Block: 10 s Baseline  ->  30 s Sound-Feedback  ->  Umfrage  ->  Exit",
                StudyRunMode.AudioTestRun_RealTime => "Audio-Testlauf (Echtzeit): 2 Blöcke (Normal 0% & +20% verblindet)\nPro Block: 30 s Baseline  ->  180 s Sound-Feedback  ->  Umfrage (60 s)",
                StudyRunMode.VisualTestRun_Quick => "Visueller Testlauf (Kurz): 2 Blöcke (Normal 0% & +20% verblindet)\nPro Block: 10 s Baseline  ->  30 s Peripherer Puls  ->  Umfrage  ->  Exit",
                StudyRunMode.HapticTestRun_Quick => "Haptischer Testlauf (Kurz): 2 Blöcke (Normal 0% & +20% verblindet)\nPro Block: 10 s Baseline  ->  30 s Controller-Herzschlag  ->  Umfrage  ->  Exit\nBitte beide Controller locker in den Händen halten.",
                _ => "Vollstudie 3x2 (Williams Latin Square): 6 Blöcke (Visual / Audio / Haptic)\nPro Block: 30 s Baseline  ->  180 s Feedback  ->  Umfrage (60 s)"
            };
            _startInfoText.text =
                $"{modeDesc}\n\n" +
                "• Während Baseline und Feedback befinden Sie sich in der ruhigen Waldlichtung.\n" +
                "• Nebenaufgabe: Zeigen Sie mit dem Controller-Pointer ca. 3 s auf erscheinende Lichtpunkte.\n" +
                "• Nach jedem Block öffnet sich diese Vollbild-Umfrage automatisch separat.\n" +
                "• Sicherer Ausstieg jederzeit: [ Abbrechen ], Esc (Desktop) oder Menü/B-Taste (VR).";

            _footerText.text = "Klicken / Trigger auf Buttons   |   Tastatur: ↑↓ Auswahl, ←→ Modus, Enter   |   Konsole: Tab / H";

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
                $"1. Baseline ({baselineSec:F0} s):  Ruhig in die Waldlichtung blicken (kein Feedback)\n" +
                $"2. Feedback ({feedbackSec:F0} s):  Auf das Herzschlag-Feedback achten (Frequenz verblindet)\n" +
                "    • Nebenaufgabe: Mit dem Controller-Pointer 3 s auf erscheinende Lichtpunkte zeigen\n" +
                $"3. Zwischenumfrage ({washoutSec:F0} s):  Kurze Einschätzung zu Puls, Stimmung & Wohlbefinden\n\n" +
                "Hinweis: Sobald Sie starten, wird die Waldlichtung eingeblendet.";

            _startBlockBtn.Label.text = $"Block {nextTrialNum} starten";
            _footerText.text = "Klicken / Enter / Trigger zum Starten   |   Esc / B-Taste / Abbrechen: Ausstieg";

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
            _footerText.text = "Maus / VR-Laser klicken & ziehen   |   Tastatur: ↑↓ Zeile, ←→ Wert, Enter   |   Esc / B-Taste: Exit";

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
            _subHeaderText.text = $"Status: {statusLabel}   |   Abgeschlossene Blöcke: {completedTrials} / {totalTrials}";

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

            SetVisible(showBoard);

            if (showBoard)
            {
                AlignAndScaleBoard(forceRecenterVr: wasHidden);
            }

            if (_startMenuGroup != null) _startMenuGroup.SetActive(screen == BoardScreen.StartMenu);
            if (_betweenBlocksGroup != null) _betweenBlocksGroup.SetActive(screen == BoardScreen.BetweenBlocksReady);
            if (_surveyGroup != null) _surveyGroup.SetActive(screen == BoardScreen.InterBlockSurvey);
            if (_exitConfirmGroup != null) _exitConfirmGroup.SetActive(screen == BoardScreen.ExitConfirm);
            if (_exitSummaryGroup != null) _exitSummaryGroup.SetActive(screen == BoardScreen.ExitSummary);
        }

        // =====================================================================
        // Isolated Studio Mode & Fullscreen Frustum Alignment
        // =====================================================================

        private void EnterIsolatedMode()
        {
            if (_isolationActive || !isolateFromEnvironmentWhenShown) return;
            ResolveFallbackReferences();

            if (_cachedEnvironmentRoot != null)
            {
                _savedEnvWasActive = _cachedEnvironmentRoot.activeSelf;
                if (_savedEnvWasActive)
                {
                    _cachedEnvironmentRoot.SetActive(false);
                }
            }

            _savedFogEnabled = RenderSettings.fog;
            RenderSettings.fog = false;

            if (headCamera != null)
            {
                _savedCameraRef = headCamera;
                _savedCameraClearFlags = headCamera.clearFlags;
                _savedCameraBgColor = headCamera.backgroundColor;
                headCamera.clearFlags = CameraClearFlags.SolidColor;
                headCamera.backgroundColor = isolatedBackdropColor;
            }

            if (_fullscreenBackdropMat != null)
            {
                _fullscreenBackdropMat.color = isolatedBackdropColor;
            }

            _isolationActive = true;
        }

        private void ExitIsolatedMode()
        {
            if (!_isolationActive) return;

            if (_cachedEnvironmentRoot != null && _cachedEnvironmentRoot.activeSelf != _savedEnvWasActive)
            {
                _cachedEnvironmentRoot.SetActive(_savedEnvWasActive);
            }

            RenderSettings.fog = _savedFogEnabled;

            if (_savedCameraRef != null)
            {
                _savedCameraRef.clearFlags = _savedCameraClearFlags;
                _savedCameraRef.backgroundColor = _savedCameraBgColor;
            }

            _isolationActive = false;
        }

        private void AlignAndScaleBoard(bool forceRecenterVr)
        {
            ResolveFallbackReferences();
            if (headCamera == null) return;

            if (!XRSettings.isDeviceActive && desktopFullscreenCameraLock)
            {
                float d = Mathf.Max(0.8f, desktopFullscreenDistance);
                transform.position = headCamera.transform.position + headCamera.transform.forward * d;
                transform.rotation = headCamera.transform.rotation;

                float fov = Mathf.Clamp(headCamera.fieldOfView, 30f, 110f);
                float aspect = Mathf.Clamp(headCamera.aspect, 0.75f, 3.0f);
                float viewH = 2f * d * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
                float viewW = viewH * aspect;

                if (_fullscreenBackdrop != null)
                {
                    _fullscreenBackdrop.transform.localScale = new Vector3(viewW * 1.25f, viewH * 1.25f, 1f);
                }
                if (_contentRoot != null)
                {
                    float scale = Mathf.Min((viewW * 0.96f) / DesignWidth, (viewH * 0.95f) / DesignHeight);
                    _contentRoot.localScale = Vector3.one * scale;
                }
                return;
            }

            // VR Theater Mode (or Desktop gaze-aligned fallback when camera lock disabled)
            bool needsRecenter = forceRecenterVr;
            if (!needsRecenter && alignToGazeWhenShown)
            {
                Vector3 camFlat = Vector3.ProjectOnPlane(headCamera.transform.forward, Vector3.up);
                Vector3 boardFlat = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
                if (camFlat.sqrMagnitude > 0.0001f && boardFlat.sqrMagnitude > 0.0001f)
                {
                    float yawDelta = Vector3.Angle(camFlat.normalized, boardFlat.normalized);
                    if (yawDelta > vrRecenterAngleThresholdDeg)
                    {
                        needsRecenter = true;
                    }
                }
            }

            if (needsRecenter && alignToGazeWhenShown)
            {
                AlignBoardToHeadGaze();
            }

            if (_fullscreenBackdrop != null)
            {
                _fullscreenBackdrop.transform.localScale = new Vector3(10f, 7f, 1f);
            }
            if (_contentRoot != null)
            {
                float s = XRSettings.isDeviceActive ? Mathf.Max(0.5f, vrTheaterScale) : 1.0f;
                _contentRoot.localScale = Vector3.one * s;
            }
        }

        private void AlignBoardToHeadGaze()
        {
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

            float dist = XRSettings.isDeviceActive ? Mathf.Max(1.0f, vrTheaterDistance) : Mathf.Max(1.0f, boardDistanceMeters);
            Vector3 headPos = headCamera.transform.position;
            float boardY = Mathf.Clamp(headPos.y + boardHeightOffset, 1.05f, 1.85f);
            transform.position = new Vector3(
                headPos.x + flatFwd.x * dist,
                boardY,
                headPos.z + flatFwd.z * dist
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

        private void LateUpdate()
        {
            if (!_isVisible || _activeScreen == BoardScreen.Hidden) return;
            SyncFontTexture();
            AlignAndScaleBoard(forceRecenterVr: false);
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

        [Header("VR Laser Aim")]
        [Tooltip("Use the controller's OpenXR aim/pointer pose (same ray as the Quest system menu) instead of " +
                 "the grip pose, so a relaxed wrist points straight at the board.")]
        public bool usePointerAimPose = true;
        [Tooltip("Fallback only (no pointer pose exposed): extra downward pitch applied to the grip pose ray.")]
        [Range(-60f, 60f)]
        public float gripRayPitchOffsetDeg = 0f;

        private static readonly List<InputFeatureUsage> s_UsageScratch = new List<InputFeatureUsage>();
        private string _pointerUsageDeviceName;
        private InputFeatureUsage<Vector3> _pointerPosUsage;
        private InputFeatureUsage<Quaternion> _pointerRotUsage;
        private bool _hasPointerUsages;

        /// <summary>
        /// Resolves the OpenXR aim pose usages ("PointerPosition"/"PointerRotation") once per device.
        /// </summary>
        private bool ResolvePointerUsages(InputDevice device)
        {
            if (!device.isValid) return false;
            if (_pointerUsageDeviceName == device.name) return _hasPointerUsages;

            _pointerUsageDeviceName = device.name;
            _hasPointerUsages = false;
            bool hasPos = false;
            bool hasRot = false;
            s_UsageScratch.Clear();
            if (device.TryGetFeatureUsages(s_UsageScratch))
            {
                for (int i = 0; i < s_UsageScratch.Count; i++)
                {
                    InputFeatureUsage u = s_UsageScratch[i];
                    string n = u.name.ToLowerInvariant();
                    if (!n.Contains("pointer") && !n.Contains("aim")) continue;
                    if (!hasPos && u.type == typeof(Vector3) && n.Contains("position"))
                    {
                        _pointerPosUsage = u.As<Vector3>();
                        hasPos = true;
                    }
                    else if (!hasRot && u.type == typeof(Quaternion) && n.Contains("rotation"))
                    {
                        _pointerRotUsage = u.As<Quaternion>();
                        hasRot = true;
                    }
                }
            }
            _hasPointerUsages = hasPos && hasRot;
            Debug.Log($"[InVRQuestionnaireDisplay] Laser aim source for '{device.name}': " +
                      (_hasPointerUsages ? $"pointer pose ({_pointerPosUsage.name}/{_pointerRotUsage.name})" : "grip pose fallback"));
            return _hasPointerUsages;
        }

        private Ray BuildControllerRay(InputDevice hand, Transform gripAnchor)
        {
            Transform space = gripAnchor.parent;
            if (usePointerAimPose && ResolvePointerUsages(hand) &&
                hand.TryGetFeatureValue(_pointerPosUsage, out Vector3 pPos) &&
                hand.TryGetFeatureValue(_pointerRotUsage, out Quaternion pRot))
            {
                Vector3 worldPos = space != null ? space.TransformPoint(pPos) : pPos;
                Quaternion worldRot = space != null ? space.rotation * pRot : pRot;
                return new Ray(worldPos, worldRot * Vector3.forward);
            }

            Vector3 dir = Quaternion.AngleAxis(gripRayPitchOffsetDeg, gripAnchor.right) * gripAnchor.forward;
            return new Ray(gripAnchor.position, dir);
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
                Ray ray = BuildControllerRay(rightHand, rayOrigin);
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
                    _focusRow = (_focusRow + delta + 2) % 2;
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
                        int modeCount = _modeButtons.Length;
                        int nextMode = ((int)_selectedRunMode + delta + modeCount) % modeCount;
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
            float[] rowHighlightY = { 0.375f, 0.205f, 0.035f, -0.135f, -0.305f, -0.475f };
            int clampedRow = Mathf.Clamp(_focusRow, 0, 5);
            if (_surveyRowHighlight != null)
            {
                _surveyRowHighlight.localPosition = new Vector3(0f, rowHighlightY[clampedRow], -0.003f);
                _surveyRowHighlight.localScale = new Vector3(1.98f, clampedRow == 5 ? 0.132f : 0.156f, 1f);
            }
            if (_surveyRowHighlightRenderer != null)
            {
                _surveyRowHighlightRenderer.enabled = clampedRow < 5;
            }

            bool fmsWarn = _draft.fmsSickness >= _fmsSafetyThreshold;
            _surveyRowLabels[0].text = "1. Passte das Feedback zu Ihrem eigenen Herzschlag?";
            _surveyRowLabels[1].text = $"2. Geschätzter eigener Puls (30–140 BPM):   {_draft.perceivedHrBpm} BPM";
            _surveyRowLabels[2].text = $"3. Stimmung / Valenz (1 unangenehm – 9 angenehm):   {_draft.samValence} / 9";
            _surveyRowLabels[3].text = $"4. Aufregung / Arousal (1 ruhig – 9 sehr aufgeregt):   {_draft.samArousal} / 9";
            _surveyRowLabels[4].text = fmsWarn
                ? $"5. Unwohlsein / Übelkeit (FMS):   {_draft.fmsSickness} / 20   [!] Sicherheitshinweis aktiv"
                : $"5. Unwohlsein / Übelkeit (FMS):   {_draft.fmsSickness} / 20";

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

            slider.FillTransform.localScale = new Vector3(fillW, 0.030f, 1f);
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
