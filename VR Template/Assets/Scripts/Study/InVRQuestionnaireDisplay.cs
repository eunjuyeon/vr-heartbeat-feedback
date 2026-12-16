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
            QuestionBinaryButton = 6,
            QuestionSliderStepButton = 7,
            QuestionLikertButton = 8,
            QuestionChoiceButton = 9,
            SurveyPrevPageButton = 10,
            SurveyNextPageButton = 11,
            SubmitSurveyButton = 12,
            ExitConfirmButton = 13,
            ExitCancelButton = 14,
            RestartSessionButton = 15,
            ParticipantStepButton = 16,
            LanguageButton = 17
        }

        private sealed class ButtonWidget
        {
            public GameObject Root;
            public MeshRenderer BgRenderer;
            public TextMesh Label;
            public Collider Collider;
            public WidgetKind Kind;
            public int QuestionIndex = -1;
            public int IntArg;
            public bool Selected;
            public bool Disabled;
        }

        private sealed class SliderWidget
        {
            public int QuestionIndex = -1;
            public int SlotIndex;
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

        private sealed class SurveyRowWidget
        {
            public int QuestionIndex;
            public int PageIndex;
            public int SlotIndex;
            public float RowY;
            public float CardHeight;
            public QuestionDefinition Definition;
            public GameObject Root;
            public TextMesh Label;
            public ButtonWidget BinaryYesBtn;
            public ButtonWidget BinaryNoBtn;
            public SliderWidget Slider;
            public ButtonWidget SliderMinusBtn;
            public ButtonWidget SliderPlusBtn;
            public readonly List<ButtonWidget> OptionButtons = new List<ButtonWidget>();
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
        public bool IsPointerOverBoardOrDragging => _isVisible && (_pointerOverBoard || _activeDragSlider != null);
        public bool IsEnvironmentIsolated => _isolationActive;
        public QuestionnaireConfig ActiveQuestionnaireConfig => _surveyConfig ?? QuestionnaireConfigLoader.ActiveConfig;
        public int SurveyQuestionCount => _surveyRows.Count;
        public int SurveyPageCount => GetSurveyPageCount();
        public int CurrentSurveyPage => _currentSurveyPage;

        public event Action<StudyRunMode> OnRunModeSelected;
        public event Action<int> OnParticipantStepRequested;
        public event Action<StudyLanguage> OnLanguageSelected;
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
        private readonly List<GameObject> _panelChromeObjects = new List<GameObject>(8);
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
        private TextMesh _startParticipantValueText;
        private TextMesh _startSensorText;
        private TextMesh _startInfoText;
        private ButtonWidget _btnParticipantMinus;
        private ButtonWidget _btnParticipantPlus;
        private ButtonWidget _btnLangDe;
        private ButtonWidget _btnLangEn;
        private readonly ButtonWidget[] _modeButtons = new ButtonWidget[5];
        private ButtonWidget _startBtn;
        private ButtonWidget _startQuitBtn;
        private StudyRunMode _selectedRunMode = StudyRunMode.FullStudy_4x2;
        private StudyLanguage _language = StudyLanguage.German;
        private string _setupIpHint = "<Quest-IP>:5005";
        private bool _isInitialParticipantWelcome;

        // BetweenBlocks refs (minimal centered Start button + 2 s controller-hold bar)
        [Header("Participant Start Button Hold")]
        [Tooltip("Seconds the participant can hold a controller button (Trigger / A / X / Grip) to start.")]
        public float startHoldDurationSec = 2.0f;

        private TextMesh _betweenBodyText;
        private ButtonWidget _startBlockBtn;
        private ButtonWidget _betweenAbortBtn;
        private GameObject _startHoldFillBg;
        private Transform _startHoldFillQuad;
        private float _startHoldElapsed;
        private bool _startHoldTriggered;
        private const float StartHoldBarWidth = 0.80f;

        public float StartHoldProgress01 => startHoldDurationSec > 0.001f
            ? Mathf.Clamp01(_startHoldElapsed / startHoldDurationSec)
            : 0f;

        // Survey refs (built dynamically from questionnaire_config.json)
        private QuestionnaireConfig _surveyConfig;
        private readonly List<SurveyRowWidget> _surveyRows = new List<SurveyRowWidget>();
        private readonly List<ButtonWidget> _surveyButtons = new List<ButtonWidget>();
        private readonly List<SliderWidget> _surveySliders = new List<SliderWidget>();
        private readonly List<ButtonWidget> _visibleSurveyActionButtons = new List<ButtonWidget>(4);
        private Transform _surveyRowHighlight;
        private MeshRenderer _surveyRowHighlightRenderer;
        private ButtonWidget _btnSurveyPrevPage;
        private ButtonWidget _btnSurveyNextPage;
        private ButtonWidget _btnSubmitSurvey;
        private ButtonWidget _btnAbortSurvey;
        private int _currentSurveyPage;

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
        private StudyDataLogger.SubjectiveTrialResponse _draft;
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
        private SliderWidget _activeDragSlider;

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
            _surveyConfig = QuestionnaireConfigLoader.ActiveConfig;
            _draft = StudyDataLogger.SubjectiveTrialResponse.CreateDefault(_surveyConfig);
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
            _panelChromeObjects.Clear();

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
            GameObject outerBorder = CreateQuad("OuterBorder", _contentRoot,
                new Vector3(0f, 0f, 0.004f), new Vector3(DesignWidth + 0.024f, DesignHeight + 0.024f, 1f),
                _outerBorderMat);
            _panelChromeObjects.Add(outerBorder);

            // Opaque card background + collider
            GameObject bgQuad = CreateQuad("PanelBackground", _contentRoot,
                Vector3.zero, new Vector3(DesignWidth, DesignHeight, 1f),
                _runtimeBgMat);
            BoxCollider bgCol = bgQuad.AddComponent<BoxCollider>();
            bgCol.size = new Vector3(1f, 1f, 0.02f);
            _bgCollider = bgCol;
            _panelChromeObjects.Add(bgQuad);

            // Top accent strip & crisp dividers
            GameObject topAccent = CreateQuad("TopAccentBar", _contentRoot,
                new Vector3(0f, DesignHeight * 0.5f - 0.015f, -0.002f),
                new Vector3(DesignWidth, 0.030f, 1f),
                panelAccentMaterial != null ? panelAccentMaterial : _runtimeAccentMat);
            _panelChromeObjects.Add(topAccent);

            GameObject headerDiv = CreateQuad("HeaderDivider", _contentRoot,
                new Vector3(0f, 0.482f, -0.002f), new Vector3(2.00f, 0.004f, 1f), _dividerMat);
            _panelChromeObjects.Add(headerDiv);

            GameObject footerDiv = CreateQuad("FooterDivider", _contentRoot,
                new Vector3(0f, -0.575f, -0.002f), new Vector3(2.00f, 0.004f, 1f), _dividerMat);
            _panelChromeObjects.Add(footerDiv);

            _headerText = CreateTextObject("HeaderText", _contentRoot,
                new Vector3(0f, 0.625f, -0.014f),
                TextAnchor.UpperCenter, 96, 0.0044f, HeaderTextColor, FontStyle.Bold);
            _panelChromeObjects.Add(_headerText.gameObject);

            _subHeaderText = CreateTextObject("SubHeaderText", _contentRoot,
                new Vector3(0f, 0.545f, -0.014f),
                TextAnchor.UpperCenter, 76, 0.0035f, SubHeaderColor, FontStyle.Normal);
            _panelChromeObjects.Add(_subHeaderText.gameObject);

            _footerText = CreateTextObject("FooterText", _contentRoot,
                new Vector3(0f, -0.640f, -0.014f),
                TextAnchor.LowerCenter, 68, 0.0031f, FooterColor, FontStyle.Italic);
            _panelChromeObjects.Add(_footerText.gameObject);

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

            // Row 1: Participant 1-16 (left) & Language DE/EN (right)
            CreateTextObject("ParticipantLabel", _startMenuGroup.transform,
                new Vector3(-0.96f, 0.445f, -0.014f),
                TextAnchor.UpperLeft, 72, 0.0034f, ActiveRowColor, FontStyle.Bold).text = "1. Teilnehmer (1–16):";

            _btnParticipantMinus = CreateButton("BtnParticipantMinus", _startMenuGroup.transform,
                new Vector3(-0.84f, 0.345f, -0.005f), new Vector2(0.18f, 0.095f),
                "-", 86, 0.0040f, WidgetKind.ParticipantStepButton, -1);

            _startParticipantValueText = CreateTextObject("ParticipantValueText", _startMenuGroup.transform,
                new Vector3(-0.50f, 0.345f, -0.014f),
                TextAnchor.MiddleCenter, 82, 0.0039f, HeaderTextColor, FontStyle.Bold);
            _startParticipantValueText.text = "P01  (1 / 16)";

            _btnParticipantPlus = CreateButton("BtnParticipantPlus", _startMenuGroup.transform,
                new Vector3(-0.16f, 0.345f, -0.005f), new Vector2(0.18f, 0.095f),
                "+", 86, 0.0040f, WidgetKind.ParticipantStepButton, 1);

            CreateTextObject("LanguageLabel", _startMenuGroup.transform,
                new Vector3(0.08f, 0.445f, -0.014f),
                TextAnchor.UpperLeft, 72, 0.0034f, ActiveRowColor, FontStyle.Bold).text = "2. Sprache / Language:";

            _btnLangDe = CreateButton("BtnLangDe", _startMenuGroup.transform,
                new Vector3(0.31f, 0.345f, -0.005f), new Vector2(0.40f, 0.095f),
                "Deutsch", 74, 0.0035f, WidgetKind.LanguageButton, (int)StudyLanguage.German);

            _btnLangEn = CreateButton("BtnLangEn", _startMenuGroup.transform,
                new Vector3(0.75f, 0.345f, -0.005f), new Vector2(0.40f, 0.095f),
                "English", 74, 0.0035f, WidgetKind.LanguageButton, (int)StudyLanguage.English);

            // Row 2: Study Mode (4x2 Full Study default + 4 Quick test runs)
            CreateTextObject("ModeLabel", _startMenuGroup.transform,
                new Vector3(-0.96f, 0.258f, -0.014f),
                TextAnchor.UpperLeft, 72, 0.0034f, ActiveRowColor, FontStyle.Bold).text = "3. Studienmodus:";

            string[] modeLabels =
            {
                "Vollstudie 4x2\n(8 Blöcke)",
                "Quick Visual\n(2 Blöcke)",
                "Quick Audio\n(2 Blöcke)",
                "Quick Haptik\n(2 Blöcke)",
                "Quick Kombi\n(2 Blöcke)"
            };
            StudyRunMode[] modeValues =
            {
                StudyRunMode.FullStudy_4x2,
                StudyRunMode.VisualTestRun_Quick,
                StudyRunMode.AudioTestRun_Quick,
                StudyRunMode.HapticTestRun_Quick,
                StudyRunMode.CombinedTestRun_Quick
            };
            float[] modeX = { -0.784f, -0.392f, 0f, 0.392f, 0.784f };
            for (int i = 0; i < modeLabels.Length; i++)
            {
                _modeButtons[i] = CreateButton($"ModeBtn_{i}", _startMenuGroup.transform,
                    new Vector3(modeX[i], 0.145f, -0.005f), new Vector2(0.372f, 0.138f),
                    modeLabels[i], 62, 0.0028f, WidgetKind.ModeButton, (int)modeValues[i]);
            }

            CreateQuad("StartInfoCard", _startMenuGroup.transform,
                new Vector3(0f, -0.155f, -0.002f), new Vector3(1.96f, 0.38f, 1f), _infoCardMat);

            _startSensorText = CreateTextObject("StartSensorText", _startMenuGroup.transform,
                new Vector3(-0.90f, -0.005f, -0.014f),
                TextAnchor.UpperLeft, 72, 0.0034f, WarningColor, FontStyle.Bold);

            _startInfoText = CreateTextObject("StartInfoText", _startMenuGroup.transform,
                new Vector3(-0.90f, -0.068f, -0.014f),
                TextAnchor.UpperLeft, 70, 0.0033f, NormalRowColor, FontStyle.Normal);

            _startBtn = CreateButton("StartSessionBtn", _startMenuGroup.transform,
                new Vector3(-0.33f, -0.445f, -0.005f), new Vector2(1.22f, 0.140f),
                "Umgebung laden (An Teilnehmer)", 78, 0.0037f, WidgetKind.StartSessionButton, 0);

            _startQuitBtn = CreateButton("StartQuitBtn", _startMenuGroup.transform,
                new Vector3(0.64f, -0.445f, -0.005f), new Vector2(0.60f, 0.140f),
                "Beenden", 78, 0.0037f, WidgetKind.QuitAppButton, 0);
        }

        private void BuildBetweenBlocksScreen()
        {
            _betweenBlocksGroup = new GameObject("Screen_BetweenBlocks");
            _betweenBlocksGroup.transform.SetParent(_contentRoot, false);

            // Minimal centered floating Start button (no study design / procedure info for participants)
            _startBlockBtn = CreateButton("StartBlockBtn", _betweenBlocksGroup.transform,
                new Vector3(0f, 0.04f, -0.005f), new Vector2(0.88f, 0.25f),
                "Start", 104, 0.0052f, WidgetKind.StartBlockButton, 0);

            // 2-second controller-hold progress bar embedded along the bottom of the Start button
            _startHoldFillBg = CreateQuad("StartHoldBarBg", _betweenBlocksGroup.transform,
                new Vector3(0f, -0.062f, -0.012f), new Vector3(StartHoldBarWidth, 0.024f, 1f), _trackMat);

            GameObject holdFillGo = CreateQuad("StartHoldBarFill", _betweenBlocksGroup.transform,
                new Vector3(-StartHoldBarWidth * 0.5f, -0.062f, -0.015f), new Vector3(0.0001f, 0.024f, 1f), _fillNormalMat);
            _startHoldFillQuad = holdFillGo.transform;

            _betweenBodyText = CreateTextObject("BetweenBodyText", _betweenBlocksGroup.transform,
                new Vector3(0f, -0.175f, -0.014f),
                TextAnchor.MiddleCenter, 68, 0.0033f, HeaderTextColor, FontStyle.Normal);

            // Keep abort button widget instantiated (hidden on minimal participant Start screen)
            _betweenAbortBtn = CreateButton("BetweenAbortBtn", _betweenBlocksGroup.transform,
                new Vector3(0.64f, -0.43f, -0.005f), new Vector2(0.60f, 0.145f),
                "Abbrechen (Exit)", 76, 0.0036f, WidgetKind.AbortButton, 0);
            _betweenAbortBtn.Root.SetActive(false);
        }

        public void SetQuestionnaireConfig(QuestionnaireConfig config)
        {
            _surveyConfig = config ?? QuestionnaireConfigLoader.ActiveConfig;
            _surveyConfig.Normalize();
            _currentSurveyPage = 0;

            if (_contentRoot != null)
            {
                RebuildSurveyScreen();
                if (_activeScreen == BoardScreen.InterBlockSurvey)
                {
                    _draft.EnsureInitialized(_surveyConfig);
                    _subHeaderText.text = _surveyConfig.subHeader;
                    UpdateSurveyHeaderAndSubmitLabel();
                    RefreshVisualStates();
                }
            }
        }

        public void ReloadQuestionnaireConfig()
        {
            SetQuestionnaireConfig(QuestionnaireConfigLoader.Load(forceReload: true));
        }

        private void ClearSurveyWidgets()
        {
            for (int i = 0; i < _surveyButtons.Count; i++)
            {
                ButtonWidget bw = _surveyButtons[i];
                if (bw != null)
                {
                    if (bw.Collider != null) _buttonMap.Remove(bw.Collider);
                    _allButtons.Remove(bw);
                }
            }
            _surveyButtons.Clear();

            for (int i = 0; i < _surveySliders.Count; i++)
            {
                SliderWidget sw = _surveySliders[i];
                if (sw != null && sw.HitCollider != null)
                {
                    _sliderMap.Remove(sw.HitCollider);
                }
            }
            _surveySliders.Clear();
            _surveyRows.Clear();
            _visibleSurveyActionButtons.Clear();
            _activeDragSlider = null;
            _hoveredCollider = null;
        }

        private void RebuildSurveyScreen()
        {
            ClearSurveyWidgets();
            if (_surveyGroup != null)
            {
                if (Application.isPlaying) Destroy(_surveyGroup);
                else DestroyImmediate(_surveyGroup);
                _surveyGroup = null;
            }

            BuildSurveyScreen();
            if (_surveyGroup != null)
            {
                _surveyGroup.SetActive(_activeScreen == BoardScreen.InterBlockSurvey);
            }
        }

        private void BuildSurveyScreen()
        {
            ClearSurveyWidgets();
            if (_surveyConfig == null)
            {
                _surveyConfig = QuestionnaireConfigLoader.ActiveConfig;
            }

            _surveyGroup = new GameObject("Screen_InterBlockSurvey");
            _surveyGroup.transform.SetParent(_contentRoot, false);

            int totalQ = _surveyConfig != null && _surveyConfig.questions != null ? _surveyConfig.questions.Count : 0;
            int perPage = _surveyConfig != null ? _surveyConfig.EffectiveItemsPerPage : 5;

            float rowStartY = perPage >= 6 ? 0.392f : 0.375f;
            float rowStepY = perPage >= 6 ? 0.144f : 0.170f;
            float cardHeight = perPage >= 6 ? 0.134f : 0.156f;
            float labelOffsetY = perPage >= 6 ? 0.056f : 0.064f;
            float controlOffsetY = perPage >= 6 ? -0.014f : -0.018f;
            float tickOffsetY = perPage >= 6 ? -0.050f : -0.056f;

            GameObject hlQuad = CreateQuad("ActiveRowHighlight", _surveyGroup.transform,
                new Vector3(0f, rowStartY, -0.003f), new Vector3(1.98f, cardHeight, 1f), _rowHighlightMat);
            _surveyRowHighlight = hlQuad.transform;
            _surveyRowHighlightRenderer = hlQuad.GetComponent<MeshRenderer>();

            for (int qIdx = 0; qIdx < totalQ; qIdx++)
            {
                QuestionDefinition q = _surveyConfig.questions[qIdx];
                if (q == null) continue;

                int pageIndex = qIdx / perPage;
                int slotIndex = qIdx % perPage;
                float rowY = rowStartY - slotIndex * rowStepY;

                GameObject rowRoot = new GameObject($"SurveyRow_{qIdx}_{q.id}");
                rowRoot.transform.SetParent(_surveyGroup.transform, false);

                CreateQuad("RowCard", rowRoot.transform,
                    new Vector3(0f, rowY, -0.002f), new Vector3(1.98f, cardHeight, 1f), _rowCardMat);

                TextMesh rowLabel = CreateTextObject($"RowLabel_{qIdx}", rowRoot.transform,
                    new Vector3(-0.94f, rowY + labelOffsetY, -0.014f),
                    TextAnchor.UpperLeft, perPage >= 6 ? 70 : 76, perPage >= 6 ? 0.0032f : 0.0035f,
                    NormalRowColor, FontStyle.Normal);

                SurveyRowWidget rowWidget = new SurveyRowWidget
                {
                    QuestionIndex = qIdx,
                    PageIndex = pageIndex,
                    SlotIndex = slotIndex,
                    RowY = rowY,
                    CardHeight = cardHeight,
                    Definition = q,
                    Root = rowRoot,
                    Label = rowLabel
                };

                float ctrlY = rowY + controlOffsetY;
                float btnScaleH = perPage >= 6 ? 0.86f : 1.0f;

                switch (q.ParsedType)
                {
                    case QuestionInputType.Binary:
                    {
                        float bH = 0.074f * btnScaleH;
                        rowWidget.BinaryYesBtn = CreateSurveyButton($"BtnYes_{qIdx}", rowRoot.transform,
                            new Vector3(-0.38f, ctrlY - 0.015f, -0.005f), new Vector2(0.62f, bH),
                            q.yesLabel, 74, 0.0035f, WidgetKind.QuestionBinaryButton, qIdx, 1);
                        rowWidget.BinaryNoBtn = CreateSurveyButton($"BtnNo_{qIdx}", rowRoot.transform,
                            new Vector3(0.34f, ctrlY - 0.015f, -0.005f), new Vector2(0.68f, bH),
                            q.noLabel, 74, 0.0035f, WidgetKind.QuestionBinaryButton, qIdx, 0);
                        break;
                    }

                    case QuestionInputType.Slider:
                    {
                        float bH = 0.062f * btnScaleH;
                        rowWidget.SliderMinusBtn = CreateSurveyButton($"BtnMinus_{qIdx}", rowRoot.transform,
                            new Vector3(-0.85f, ctrlY + 0.007f, -0.005f), new Vector2(0.15f, bH),
                            q.minusLabel, 72, 0.0034f, WidgetKind.QuestionSliderStepButton, qIdx, -Mathf.Max(1, q.buttonStep));

                        SliderWidget slider = CreateSlider($"Slider_{qIdx}", rowRoot.transform,
                            new Vector3(-0.02f, ctrlY + 0.007f, -0.005f), 1.36f, q.min, q.max, Mathf.Max(1, q.step),
                            qIdx, slotIndex);
                        _surveySliders.Add(slider);
                        rowWidget.Slider = slider;

                        rowWidget.SliderPlusBtn = CreateSurveyButton($"BtnPlus_{qIdx}", rowRoot.transform,
                            new Vector3(0.81f, ctrlY + 0.007f, -0.005f), new Vector2(0.15f, bH),
                            q.plusLabel, 72, 0.0034f, WidgetKind.QuestionSliderStepButton, qIdx, Mathf.Max(1, q.buttonStep));

                        if (q.ticks != null && q.ticks.Length > 0)
                        {
                            CreateSliderTicks(rowRoot.transform, $"Tick_{qIdx}", q.ticks, -0.70f, 0.66f, rowY + tickOffsetY);
                        }
                        break;
                    }

                    case QuestionInputType.Choice:
                    {
                        string[] opts = q.options ?? new[] { "Option 1", "Option 2" };
                        int count = opts.Length;
                        float totalSpan = 1.84f;
                        float gap = 0.024f;
                        float btnW = Mathf.Clamp((totalSpan - (count - 1) * gap) / Mathf.Max(1, count), 0.16f, 0.64f);
                        float bH = 0.068f * btnScaleH;
                        float spanUsed = count * btnW + (count - 1) * gap;
                        float startX = -spanUsed * 0.5f + btnW * 0.5f;
                        int fontSize = count <= 4 ? 70 : (count <= 6 ? 62 : 56);
                        float charSize = count <= 4 ? 0.0032f : (count <= 6 ? 0.0028f : 0.0025f);

                        for (int c = 0; c < count; c++)
                        {
                            float bx = startX + c * (btnW + gap);
                            ButtonWidget optBtn = CreateSurveyButton($"ChoiceBtn_{qIdx}_{c}", rowRoot.transform,
                                new Vector3(bx, ctrlY - 0.015f, -0.005f), new Vector2(btnW, bH),
                                opts[c], fontSize, charSize, WidgetKind.QuestionChoiceButton, qIdx, c);
                            rowWidget.OptionButtons.Add(optBtn);
                        }
                        break;
                    }

                    default: // Likert
                    {
                        int count = Mathf.Max(1, q.max - q.min + 1);
                        float totalSpan = 1.80f;
                        float gap = 0.022f;
                        float btnW = Mathf.Clamp((totalSpan - (count - 1) * gap) / count, 0.115f, 0.24f);
                        float bH = 0.068f * btnScaleH;
                        float spanUsed = count * btnW + (count - 1) * gap;
                        float startX = -spanUsed * 0.5f + btnW * 0.5f;

                        for (int k = 0; k < count; k++)
                        {
                            int val = q.min + k;
                            float bx = count == 1 ? 0f : (startX + k * (btnW + gap));
                            ButtonWidget likertBtn = CreateSurveyButton($"LikertBtn_{qIdx}_{val}", rowRoot.transform,
                                new Vector3(bx, ctrlY - 0.015f, -0.005f), new Vector2(btnW, bH),
                                val.ToString(), 74, 0.0035f, WidgetKind.QuestionLikertButton, qIdx, val);
                            rowWidget.OptionButtons.Add(likertBtn);
                        }
                        break;
                    }
                }

                _surveyRows.Add(rowWidget);
            }

            // Bottom Action Bar (dynamically positioned based on single-page vs multi-page)
            string prevLbl = _surveyConfig != null ? _surveyConfig.prevPageButtonLabel : "← Zurück";
            string nextLbl = _surveyConfig != null ? _surveyConfig.nextPageButtonLabel : "Weiter →";
            string submitLbl = _surveyConfig != null ? _surveyConfig.submitButtonLabel : "Antworten speichern & weiter";
            string abortLbl = _surveyConfig != null ? _surveyConfig.abortButtonLabel : "Abbrechen (Exit)";

            _btnSurveyPrevPage = CreateSurveyButton("BtnSurveyPrevPage", _surveyGroup.transform,
                new Vector3(-0.71f, -0.475f, -0.005f), new Vector2(0.46f, 0.115f),
                prevLbl, 74, 0.0035f, WidgetKind.SurveyPrevPageButton, -1, 0);

            _btnSurveyNextPage = CreateSurveyButton("BtnSurveyNextPage", _surveyGroup.transform,
                new Vector3(-0.33f, -0.475f, -0.005f), new Vector2(1.22f, 0.115f),
                nextLbl, 78, 0.0037f, WidgetKind.SurveyNextPageButton, -1, 0);

            _btnSubmitSurvey = CreateSurveyButton("BtnSubmitSurvey", _surveyGroup.transform,
                new Vector3(-0.33f, -0.475f, -0.005f), new Vector2(1.22f, 0.115f),
                submitLbl, 78, 0.0037f, WidgetKind.SubmitSurveyButton, -1, 0);

            _btnAbortSurvey = CreateSurveyButton("BtnAbortSurvey", _surveyGroup.transform,
                new Vector3(0.64f, -0.475f, -0.005f), new Vector2(0.60f, 0.115f),
                abortLbl, 74, 0.0035f, WidgetKind.AbortButton, -1, 0);

            UpdateSurveyPageVisibility();
        }

        private ButtonWidget CreateSurveyButton(
            string name,
            Transform parent,
            Vector3 localPos,
            Vector2 size,
            string text,
            int fontSize,
            float charSize,
            WidgetKind kind,
            int questionIndex,
            int intArg)
        {
            ButtonWidget bw = CreateButton(name, parent, localPos, size, text, fontSize, charSize, kind, intArg);
            bw.QuestionIndex = questionIndex;
            _surveyButtons.Add(bw);
            return bw;
        }

        private static void ConfigureButtonLayout(ButtonWidget bw, float x, float width)
        {
            if (bw == null || bw.Root == null) return;
            Vector3 pos = bw.Root.transform.localPosition;
            bw.Root.transform.localPosition = new Vector3(x, pos.y, pos.z);
            if (bw.BgRenderer != null)
            {
                Vector3 s = bw.BgRenderer.transform.localScale;
                bw.BgRenderer.transform.localScale = new Vector3(width, s.y, s.z);
            }
            if (bw.Collider is BoxCollider box)
            {
                box.size = new Vector3(width, box.size.y, box.size.z);
            }
        }

        private int GetSurveyPageCount()
        {
            int perPage = _surveyConfig != null ? _surveyConfig.EffectiveItemsPerPage : 5;
            return Mathf.Max(1, Mathf.CeilToInt(_surveyRows.Count / (float)perPage));
        }

        private int GetVisibleRowCountOnCurrentPage()
        {
            int count = 0;
            for (int i = 0; i < _surveyRows.Count; i++)
            {
                if (_surveyRows[i].PageIndex == _currentSurveyPage) count++;
            }
            return count;
        }

        private SurveyRowWidget GetSurveyRowForSlot(int slotIndex)
        {
            for (int i = 0; i < _surveyRows.Count; i++)
            {
                if (_surveyRows[i].PageIndex == _currentSurveyPage && _surveyRows[i].SlotIndex == slotIndex)
                {
                    return _surveyRows[i];
                }
            }
            return null;
        }

        private void UpdateSurveyPageVisibility()
        {
            int pageCount = GetSurveyPageCount();
            _currentSurveyPage = Mathf.Clamp(_currentSurveyPage, 0, pageCount - 1);

            for (int i = 0; i < _surveyRows.Count; i++)
            {
                SurveyRowWidget row = _surveyRows[i];
                if (row.Root != null)
                {
                    row.Root.SetActive(row.PageIndex == _currentSurveyPage);
                }
            }

            _visibleSurveyActionButtons.Clear();
            bool hasPrev = pageCount > 1 && _currentSurveyPage > 0;
            bool hasNext = pageCount > 1 && _currentSurveyPage < pageCount - 1;

            if (_btnSurveyPrevPage != null) _btnSurveyPrevPage.Root.SetActive(hasPrev);
            if (_btnSurveyNextPage != null) _btnSurveyNextPage.Root.SetActive(hasNext);
            if (_btnSubmitSurvey != null) _btnSubmitSurvey.Root.SetActive(!hasNext);
            if (_btnAbortSurvey != null) _btnAbortSurvey.Root.SetActive(true);

            if (!hasPrev)
            {
                if (hasNext)
                {
                    ConfigureButtonLayout(_btnSurveyNextPage, -0.33f, 1.22f);
                    ConfigureButtonLayout(_btnAbortSurvey, 0.64f, 0.60f);
                    _visibleSurveyActionButtons.Add(_btnSurveyNextPage);
                    _visibleSurveyActionButtons.Add(_btnAbortSurvey);
                }
                else
                {
                    ConfigureButtonLayout(_btnSubmitSurvey, -0.33f, 1.22f);
                    ConfigureButtonLayout(_btnAbortSurvey, 0.64f, 0.60f);
                    _visibleSurveyActionButtons.Add(_btnSubmitSurvey);
                    _visibleSurveyActionButtons.Add(_btnAbortSurvey);
                }
            }
            else
            {
                ConfigureButtonLayout(_btnSurveyPrevPage, -0.71f, 0.46f);
                ConfigureButtonLayout(_btnAbortSurvey, 0.70f, 0.48f);
                _visibleSurveyActionButtons.Add(_btnSurveyPrevPage);

                if (hasNext)
                {
                    ConfigureButtonLayout(_btnSurveyNextPage, -0.02f, 0.82f);
                    _visibleSurveyActionButtons.Add(_btnSurveyNextPage);
                }
                else
                {
                    ConfigureButtonLayout(_btnSubmitSurvey, -0.02f, 0.82f);
                    _visibleSurveyActionButtons.Add(_btnSubmitSurvey);
                }
                _visibleSurveyActionButtons.Add(_btnAbortSurvey);
            }

            if (hasNext && _btnSurveyNextPage != null && _btnSurveyNextPage.Label != null)
            {
                string nextBase = _surveyConfig != null ? _surveyConfig.nextPageButtonLabel : "Weiter →";
                _btnSurveyNextPage.Label.text = $"{nextBase} (Seite {_currentSurveyPage + 2}/{pageCount})";
            }
        }

        private void CreateSliderTicks(Transform parent, string prefix, string[] labels, float xMin, float xMax, float y)
        {
            if (labels == null || labels.Length == 0) return;
            for (int t = 0; t < labels.Length; t++)
            {
                float nx = labels.Length == 1 ? 0.5f : (t / (float)(labels.Length - 1));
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
            int questionIndex,
            int slotIndex)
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
                QuestionIndex = questionIndex,
                SlotIndex = slotIndex,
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

        public void SetLanguage(StudyLanguage language)
        {
            _language = language;
        }

        public void SetVisible(bool visible)
        {
            SetVisible(visible, isolateEnvironment: true);
        }

        private void SetVisible(bool visible, bool isolateEnvironment)
        {
            _isVisible = visible;
            EnsureBoardBuilt();
            if (boardRoot != null && boardRoot.activeSelf != visible)
            {
                boardRoot.SetActive(visible);
            }
            if (_fullscreenBackdrop != null)
            {
                _fullscreenBackdrop.SetActive(visible && isolateEnvironment && isolateFromEnvironmentWhenShown);
            }
            if (visible)
            {
                if (isolateEnvironment)
                {
                    EnterIsolatedMode();
                }
                else
                {
                    ExitIsolatedMode();
                }
            }
            else
            {
                _hoveredCollider = null;
                _pointerOverBoard = false;
                _activeDragSlider = null;
                SetVrLaserActive(false, Vector3.zero, Vector3.zero, false);
                ExitIsolatedMode();
            }
        }

        public void Hide()
        {
            _isInitialParticipantWelcome = false;
            _activeScreen = BoardScreen.Hidden;
            ShowScreenGroup(BoardScreen.Hidden);
            SetVisible(false);
        }

        public void ShowStartMenu(
            StudyRunMode selectedMode,
            int participantNumber,
            int maxParticipants,
            string participantId,
            int williamsRowOneBased,
            int williamsRowCount,
            StudyLanguage language,
            string sensorStatusText,
            bool polarConnected,
            string localIpHint)
        {
            EnsureBoardBuilt();
            _selectedRunMode = selectedMode;
            _language = language;
            _isInitialParticipantWelcome = false;
            _setupIpHint = string.IsNullOrWhiteSpace(localIpHint) ? "<Quest-IP>:5005" : localIpHint;
            _focusRow = 1;
            _focusActionCol = 0;

            _headerText.text = "VR Herzfrequenz-Studie — Studienleiter-Setup";
            _subHeaderText.text = $"Teilnehmer: {participantId} ({participantNumber}/{maxParticipants})   |   Williams-Reihe: {williamsRowOneBased}/{williamsRowCount} (verblindet)   |   Sprache: {(language == StudyLanguage.English ? "English" : "Deutsch")}";

            if (_startParticipantValueText != null)
            {
                _startParticipantValueText.text = $"{participantId}  ({participantNumber} / {maxParticipants})";
            }

            UpdateSetupSensorStatus(sensorStatusText, polarConnected);

            string modeDesc = selectedMode switch
            {
                StudyRunMode.FullStudy_4x2 => "Vollstudie 4x2 (8 Blöcke: Visual / Audio / Haptic / Combined × Normal & +20% verblindet)\nPro Block: 30 s Baseline  ->  180 s Feedback  ->  Umfrage (60 s)",
                StudyRunMode.VisualTestRun_Quick => "Visueller Schnelltest: 2 Blöcke (Normal 0% & +20% verblindet)\nPro Block: 10 s Baseline  ->  30 s Peripherer Puls  ->  Umfrage",
                StudyRunMode.AudioTestRun_Quick => "Audio-Schnelltest: 2 Blöcke (Normal 0% & +20% verblindet)\nPro Block: 10 s Baseline  ->  30 s Sound-Feedback  ->  Umfrage",
                StudyRunMode.HapticTestRun_Quick => "Haptik-Schnelltest: 2 Blöcke (Normal 0% & +20% verblindet)\nPro Block: 10 s Baseline  ->  30 s Controller-Vibration  ->  Umfrage",
                StudyRunMode.CombinedTestRun_Quick => "Kombi-Schnelltest: 2 Blöcke (Visual + Audio + Haptic gleichzeitig)\nPro Block: 10 s Baseline  ->  30 s Kombi-Feedback  ->  Umfrage",
                StudyRunMode.AudioTestRun_RealTime => "Audio-Echtzeit-Test: 2 Blöcke (Normal 0% & +20% verblindet)\nPro Block: 30 s Baseline  ->  180 s Sound-Feedback  ->  Umfrage (60 s)",
                _ => "Vollstudie 4x2 (8 Blöcke)"
            };
            _startInfoText.text =
                $"{modeDesc}\n\n" +
                "• Nach Klick auf 'Umgebung laden' erscheint die Waldlichtung — dann Headset an Teilnehmer übergeben.\n" +
                "• Der Teilnehmer startet dort selbstständig, sobald er bereit ist.";

            _startBtn.Label.text = "Umgebung laden (An Teilnehmer)";
            _startQuitBtn.Label.text = "Beenden";
            _footerText.text = selectedMode == StudyRunMode.FullStudy_4x2
                ? "Trigger / Maus zum Auswählen   |   Bridge: python polar_udp_bridge.py --ip <Quest-IP>"
                : "Trigger / Maus zum Auswählen   |   Test-Konsole: Tab / H   |   Bridge: python polar_udp_bridge.py --ip <Quest-IP>";

            ShowScreenGroup(BoardScreen.StartMenu);
            RefreshVisualStates();
        }

        public void UpdateSetupSensorStatus(string sensorStatusText, bool polarConnected)
        {
            if (_startSensorText == null) return;
            _startSensorText.text = $"Polar Sensor: {sensorStatusText}   |   Quest UDP: {_setupIpHint}";
            _startSensorText.color = polarConnected ? ActiveRowColor : WarningColor;
        }

        public void ShowBetweenBlocks(
            int nextTrialNum,
            int totalTrials,
            FeedbackModality modality,
            float baselineSec,
            float feedbackSec,
            float washoutSec,
            bool isInitialParticipantWelcome = false)
        {
            EnsureBoardBuilt();
            _isInitialParticipantWelcome = isInitialParticipantWelcome;
            _focusRow = 0;
            _focusActionCol = 0;
            ResetStartHoldState();
            bool en = _language == StudyLanguage.English;

            // Blinded participant screen: zero study design, modality, or procedure details.
            // Just a centered Start button (clickable or 2 s controller button hold) inside the forest clearing.
            _headerText.text = string.Empty;
            _subHeaderText.text = string.Empty;
            _footerText.text = string.Empty;
            _startBlockBtn.Label.text = "Start";
            _betweenBodyText.text = en
                ? "Click Start or hold controller button for 2 s"
                : "Start anklicken oder Controller-Taste 2 s gedrückt halten";
            if (_betweenAbortBtn != null && _betweenAbortBtn.Root != null)
            {
                _betweenAbortBtn.Root.SetActive(false);
            }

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
            _isInitialParticipantWelcome = false;
            _surveyTrialNum = trialNum;
            _surveyTotalTrials = totalTrials;
            _washoutRemainingSec = Mathf.Max(0f, washoutRemainingSec);
            _requireWashoutComplete = requireWashoutComplete;
            _fmsSafetyThreshold = Mathf.Max(1, fmsSafetyThreshold);
            _canSubmitNow = !requireWashoutComplete || _washoutRemainingSec <= 0.05f;
            _draft = initialDraft.Clone();
            _draft.EnsureInitialized(ActiveQuestionnaireConfig);
            _currentSurveyPage = 0;
            _focusRow = 0;
            _focusActionCol = 0;
            bool en = _language == StudyLanguage.English;

            UpdateSurveyPageVisibility();

            _subHeaderText.text = ActiveQuestionnaireConfig.subHeader;
            _footerText.text = en
                ? "VR Laser / Mouse click & drag   |   Keyboard: ↑↓ Row, ←→ Value, Enter   |   B / Esc: Exit"
                : "Maus / VR-Laser klicken & ziehen   |   Tastatur: ↑↓ Zeile, ←→ Wert, Enter   |   Esc / B-Taste: Exit";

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
            _draft = updatedDraft.Clone();
            _draft.EnsureInitialized(ActiveQuestionnaireConfig);
            if (_activeScreen == BoardScreen.InterBlockSurvey)
            {
                RefreshVisualStates();
            }
        }

        public void ShowExitConfirm(string title, string message, string confirmLabel, string cancelLabel)
        {
            EnsureBoardBuilt();
            _isInitialParticipantWelcome = false;
            _focusRow = 0;
            _focusActionCol = 1; // Safe default on Cancel/Resume
            bool en = _language == StudyLanguage.English;

            _headerText.text = title;
            _subHeaderText.text = string.Empty;
            _exitConfirmBodyText.text = message;
            _btnExitConfirm.Label.text = confirmLabel;
            _btnExitCancel.Label.text = cancelLabel;
            _footerText.text = en
                ? "You can stop at any time."
                : "Sie können jederzeit abbrechen.";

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
            _isInitialParticipantWelcome = false;
            _focusRow = 0;
            _focusActionCol = 0;
            bool en = _language == StudyLanguage.English;

            // Blinded participant completion screen (no block breakdown, conditions, or internal file paths)
            _headerText.text = completedNormally
                ? (en ? "Thank You!" : "Vielen Dank!")
                : (en ? "Session Ended" : "Beendet");
            _subHeaderText.text = string.Empty;

            _exitSummaryBodyText.anchor = TextAnchor.MiddleCenter;
            _exitSummaryBodyText.alignment = TextAlignment.Center;
            _exitSummaryBodyText.transform.localPosition = new Vector3(0f, 0.04f, -0.014f);
            _exitSummaryBodyText.text = completedNormally
                ? (en
                    ? "The session is complete.\n\nPlease remove the VR headset and hand it back."
                    : "Der Durchgang ist abgeschlossen.\n\nBitte nehmen Sie die VR-Brille ab und geben Sie sie zurück.")
                : (en
                    ? "The session has ended.\n\nPlease remove the VR headset and hand it back."
                    : "Der Durchgang wurde beendet.\n\nBitte nehmen Sie die VR-Brille ab und geben Sie sie zurück.");
            _btnRestartSession.Label.text = en ? "Back to Setup" : "Zurück zum Setup";
            _btnSummaryQuit.Label.text = en ? "Quit" : "Beenden";
            _footerText.text = string.Empty;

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
            _draft = draft.Clone();
            _draft.EnsureInitialized(ActiveQuestionnaireConfig);
            RefreshVisualStates();
            OnDraftChanged?.Invoke(_draft);
        }

        private void ShowScreenGroup(BoardScreen screen)
        {
            _activeScreen = screen;
            _activeDragSlider = null;
            _hoveredCollider = null;
            if (screen != BoardScreen.BetweenBlocksReady)
            {
                ResetStartHoldState();
            }

            bool showBoard = screen != BoardScreen.Hidden;
            bool wasHidden = !_isVisible;
            // Participant Start button floats cleanly inside the forest clearing (never isolates environment)
            bool isMinimalStartScreen = screen == BoardScreen.BetweenBlocksReady;
            bool isolateEnv = !isMinimalStartScreen;

            SetVisible(showBoard, isolateEnvironment: isolateEnv);

            for (int i = 0; i < _panelChromeObjects.Count; i++)
            {
                if (_panelChromeObjects[i] != null)
                {
                    _panelChromeObjects[i].SetActive(!isMinimalStartScreen);
                }
            }

            if (showBoard)
            {
                AlignAndScaleBoard(forceRecenterVr: wasHidden);
            }

            if (_startMenuGroup != null) _startMenuGroup.SetActive(screen == BoardScreen.StartMenu);
            if (_betweenBlocksGroup != null) _betweenBlocksGroup.SetActive(isMinimalStartScreen);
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
                if (_activeDragSlider == null)
                {
                    SetHoveredCollider(null);
                    _pointerOverBoard = false;
                }
                return;
            }

            Ray ray = headCamera.ScreenPointToRay(Input.mousePosition);
            RaycastAllBoard(ray, out Collider widgetHit, out RaycastHit hitInfo, out bool onBoard);
            _pointerOverBoard = onBoard || widgetHit != null;

            if (_activeDragSlider != null)
            {
                if (Input.GetMouseButton(0))
                {
                    ApplySliderDragFromRay(_activeDragSlider, ray);
                }
                else
                {
                    _activeDragSlider = null;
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

            if (_activeScreen == BoardScreen.BetweenBlocksReady)
            {
                // Desktop / Unity Editor live preview of the 2-second controller-hold Start mechanism
                bool holdKey = Input.GetKey(KeyCode.Space) || Input.GetKey(KeyCode.Return) || Input.GetKey(KeyCode.KeypadEnter);
                StepStartHold(holdKey, Time.unscaledDeltaTime);
                return;
            }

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

                if (_activeDragSlider != null)
                {
                    if (triggerPressed)
                    {
                        ApplySliderDragFromRay(_activeDragSlider, ray);
                    }
                    else
                    {
                        _activeDragSlider = null;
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

                bool isStartHoldScreen = _activeScreen == BoardScreen.BetweenBlocksReady;
                if (!isStartHoldScreen)
                {
                    bool triggerFallbackActivate = triggerPressed && !_wasTriggerPressed && widgetHit == null;
                    bool primaryActivate = primaryPressed && !_wasPrimaryPressed;
                    if (triggerFallbackActivate || primaryActivate)
                    {
                        ActivateFocusedControl();
                    }
                }
            }

            if (_activeScreen == BoardScreen.BetweenBlocksReady)
            {
                // On the minimal participant Start screen, holding any controller button (Left or Right)
                // for 2 seconds starts cleanly without requiring laser aim or right-hand dominance.
                InputDevice leftHand = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
                bool rightGrip = rightHand.isValid && rightHand.TryGetFeatureValue(CommonUsages.gripButton, out bool rg) && rg;
                bool leftTrig = leftHand.isValid && leftHand.TryGetFeatureValue(CommonUsages.triggerButton, out bool lt) && lt;
                bool leftPrim = leftHand.isValid && leftHand.TryGetFeatureValue(CommonUsages.primaryButton, out bool lp) && lp;
                bool leftGrip = leftHand.isValid && leftHand.TryGetFeatureValue(CommonUsages.gripButton, out bool lg) && lg;
                bool anyHoldPressed = triggerPressed || primaryPressed || rightGrip || leftTrig || leftPrim || leftGrip;
                StepStartHold(anyHoldPressed, Time.unscaledDeltaTime);
            }

            _wasTriggerPressed = triggerPressed;
            _wasPrimaryPressed = primaryPressed;
        }

        /// <summary>
        /// Deterministic test helper for verifying the 2-second controller-hold start mechanism.
        /// </summary>
        public void StepStartHoldForTesting(bool held, float dt)
        {
            if (_activeScreen != BoardScreen.BetweenBlocksReady) return;
            StepStartHold(held, dt);
        }

        private void ResetStartHoldState()
        {
            _startHoldElapsed = 0f;
            _startHoldTriggered = false;
            UpdateStartHoldVisuals();
        }

        private void StepStartHold(bool held, float dt)
        {
            if (_startHoldTriggered) return;

            float duration = Mathf.Max(0.25f, startHoldDurationSec);
            if (held)
            {
                _startHoldElapsed = Mathf.Min(duration, _startHoldElapsed + Mathf.Max(0f, dt));
                UpdateStartHoldVisuals();
                if (_startHoldElapsed >= duration)
                {
                    _startHoldTriggered = true;
                    OnStartNextBlockRequested?.Invoke();
                }
            }
            else if (_startHoldElapsed > 0f)
            {
                _startHoldElapsed = 0f;
                UpdateStartHoldVisuals();
            }
        }

        private void UpdateStartHoldVisuals()
        {
            float p = StartHoldProgress01;
            if (_startHoldFillQuad != null)
            {
                float w = Mathf.Max(0.0001f, StartHoldBarWidth * p);
                _startHoldFillQuad.localScale = new Vector3(w, 0.024f, 1f);
                _startHoldFillQuad.localPosition = new Vector3(-StartHoldBarWidth * 0.5f + w * 0.5f, -0.062f, -0.015f);
            }
            if (_startBlockBtn != null && _startBlockBtn.Label != null && _activeScreen == BoardScreen.BetweenBlocksReady)
            {
                if (p > 0.01f && p < 1f)
                {
                    float rem = Mathf.Max(0.1f, startHoldDurationSec - _startHoldElapsed);
                    _startBlockBtn.Label.text = $"Start  ({rem:F1} s)";
                }
                else
                {
                    _startBlockBtn.Label.text = "Start";
                }
            }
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
                _activeDragSlider = slider;
                _focusRow = slider.SlotIndex;
                ApplySliderValueFromWorldPoint(slider, hitInfo.point);
                return;
            }

            if (_buttonMap.TryGetValue(col, out ButtonWidget btn) && !btn.Disabled)
            {
                ActivateButtonWidget(btn);
            }
        }

        private void ApplySliderDragFromRay(SliderWidget slider, Ray ray)
        {
            if (slider == null || slider.HitRoot == null) return;

            Plane boardPlane = new Plane(-slider.HitRoot.forward, slider.HitRoot.position);
            if (boardPlane.Raycast(ray, out float enter))
            {
                ApplySliderValueFromWorldPoint(slider, ray.GetPoint(enter));
            }
        }

        private void ApplySliderValueFromWorldPoint(SliderWidget slider, Vector3 worldPt)
        {
            if (slider == null || slider.QuestionIndex < 0 || slider.QuestionIndex >= _surveyRows.Count) return;

            QuestionDefinition q = _surveyRows[slider.QuestionIndex].Definition;
            if (q == null) return;

            Vector3 local = slider.HitRoot.InverseTransformPoint(worldPt);
            float halfW = slider.TrackWidth * 0.5f;
            float norm = Mathf.InverseLerp(-halfW, halfW, local.x);
            float rawVal = Mathf.Lerp(slider.MinValue, slider.MaxValue, norm);
            int step = Mathf.Max(1, Mathf.RoundToInt(slider.StepValue));
            int snapped = Mathf.RoundToInt((rawVal - slider.MinValue) / step) * step + Mathf.RoundToInt(slider.MinValue);
            int val = Mathf.Clamp(snapped, q.min, q.max);

            SetQuestionInt(q, val);
        }

        private void ActivateButtonWidget(ButtonWidget btn)
        {
            switch (btn.Kind)
            {
                case WidgetKind.ParticipantStepButton:
                    OnParticipantStepRequested?.Invoke(btn.IntArg);
                    break;

                case WidgetKind.LanguageButton:
                    _language = (StudyLanguage)btn.IntArg;
                    RefreshVisualStates();
                    OnLanguageSelected?.Invoke(_language);
                    break;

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

                case WidgetKind.QuestionBinaryButton:
                    if (TryGetSurveyRow(btn.QuestionIndex, out SurveyRowWidget binRow))
                    {
                        _focusRow = binRow.SlotIndex;
                        SetQuestionBool(binRow.Definition, btn.IntArg != 0);
                    }
                    break;

                case WidgetKind.QuestionSliderStepButton:
                    if (TryGetSurveyRow(btn.QuestionIndex, out SurveyRowWidget stepRow))
                    {
                        _focusRow = stepRow.SlotIndex;
                        AdjustQuestionInt(stepRow.Definition, btn.IntArg);
                    }
                    break;

                case WidgetKind.QuestionLikertButton:
                    if (TryGetSurveyRow(btn.QuestionIndex, out SurveyRowWidget likertRow))
                    {
                        _focusRow = likertRow.SlotIndex;
                        SetQuestionInt(likertRow.Definition, btn.IntArg);
                    }
                    break;

                case WidgetKind.QuestionChoiceButton:
                    if (TryGetSurveyRow(btn.QuestionIndex, out SurveyRowWidget choiceRow))
                    {
                        _focusRow = choiceRow.SlotIndex;
                        SetQuestionChoiceIndex(choiceRow.Definition, btn.IntArg);
                    }
                    break;

                case WidgetKind.SurveyPrevPageButton:
                    ChangeSurveyPage(-1);
                    break;

                case WidgetKind.SurveyNextPageButton:
                    ChangeSurveyPage(1);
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

        private bool TryGetSurveyRow(int questionIndex, out SurveyRowWidget row)
        {
            if (questionIndex >= 0 && questionIndex < _surveyRows.Count)
            {
                row = _surveyRows[questionIndex];
                return row != null && row.Definition != null;
            }
            row = null;
            return false;
        }

        public void ChangeSurveyPage(int delta)
        {
            int pageCount = GetSurveyPageCount();
            int next = Mathf.Clamp(_currentSurveyPage + delta, 0, pageCount - 1);
            if (next == _currentSurveyPage) return;

            _currentSurveyPage = next;
            _focusRow = 0;
            _focusActionCol = 0;
            _activeDragSlider = null;
            _hoveredCollider = null;

            UpdateSurveyPageVisibility();
            UpdateSurveyHeaderAndSubmitLabel();
            RefreshVisualStates();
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
                {
                    int rowCount = GetVisibleRowCountOnCurrentPage() + 1; // +1 for action bar
                    _focusRow = (_focusRow + delta + rowCount) % rowCount;
                    break;
                }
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
                        int curIdx = 0;
                        for (int i = 0; i < modeCount; i++)
                        {
                            if (_modeButtons[i] != null && _modeButtons[i].IntArg == (int)_selectedRunMode)
                            {
                                curIdx = i;
                                break;
                            }
                        }
                        int nextIdx = (curIdx + delta + modeCount) % modeCount;
                        _selectedRunMode = (StudyRunMode)_modeButtons[nextIdx].IntArg;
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
                {
                    int visibleRows = GetVisibleRowCountOnCurrentPage();
                    if (_focusRow < visibleRows)
                    {
                        SurveyRowWidget row = GetSurveyRowForSlot(_focusRow);
                        if (row != null && row.Definition != null)
                        {
                            AdjustQuestionHorizontally(row.Definition, delta);
                            return;
                        }
                    }
                    else
                    {
                        int actionCount = Mathf.Max(1, _visibleSurveyActionButtons.Count);
                        _focusActionCol = (_focusActionCol + delta + actionCount) % actionCount;
                    }
                    break;
                }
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
                {
                    int visibleRows = GetVisibleRowCountOnCurrentPage();
                    if (_focusRow < visibleRows)
                    {
                        SurveyRowWidget row = GetSurveyRowForSlot(_focusRow);
                        if (row != null && row.Definition != null && row.Definition.ParsedType == QuestionInputType.Binary)
                        {
                            SetQuestionBool(row.Definition, !_draft.GetBool(row.Definition));
                        }
                        else
                        {
                            _focusRow++;
                            RefreshVisualStates();
                        }
                    }
                    else if (_visibleSurveyActionButtons.Count > 0)
                    {
                        int idx = Mathf.Clamp(_focusActionCol, 0, _visibleSurveyActionButtons.Count - 1);
                        ButtonWidget actionBtn = _visibleSurveyActionButtons[idx];
                        if (actionBtn != null && !actionBtn.Disabled)
                        {
                            ActivateButtonWidget(actionBtn);
                        }
                    }
                    break;
                }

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

        private void AdjustQuestionHorizontally(QuestionDefinition q, int delta)
        {
            switch (q.ParsedType)
            {
                case QuestionInputType.Binary:
                    SetQuestionBool(q, !_draft.GetBool(q));
                    break;
                case QuestionInputType.Slider:
                    AdjustQuestionInt(q, delta * Mathf.Max(1, q.keyboardStep));
                    break;
                case QuestionInputType.Choice:
                {
                    int count = q.options != null ? q.options.Length : 0;
                    if (count > 0)
                    {
                        int cur = q.GetChoiceIndex(_draft.GetString(q));
                        int next = Mathf.Clamp(cur + delta, 0, count - 1);
                        SetQuestionChoiceIndex(q, next);
                    }
                    break;
                }
                default:
                    AdjustQuestionInt(q, delta);
                    break;
            }
        }

        private void SetQuestionBool(QuestionDefinition q, bool val)
        {
            if (q == null) return;
            if (_draft.GetBool(q) == val && _draft.answers != null && _draft.answers.ContainsKey(q.id)) return;
            _draft.SetBool(q, val);
            RefreshVisualStates();
            OnDraftChanged?.Invoke(_draft);
        }

        private void SetQuestionInt(QuestionDefinition q, int val)
        {
            if (q == null) return;
            int next = Mathf.Clamp(val, q.min, q.max);
            if (_draft.GetInt(q) == next && _draft.answers != null && _draft.answers.ContainsKey(q.id)) return;
            _draft.SetInt(q, next);
            RefreshVisualStates();
            OnDraftChanged?.Invoke(_draft);
        }

        private void AdjustQuestionInt(QuestionDefinition q, int delta)
        {
            if (q == null) return;
            SetQuestionInt(q, _draft.GetInt(q) + delta);
        }

        private void SetQuestionChoiceIndex(QuestionDefinition q, int index)
        {
            if (q == null || q.options == null || q.options.Length == 0) return;
            int clamped = Mathf.Clamp(index, 0, q.options.Length - 1);
            string next = q.options[clamped];
            if (string.Equals(_draft.GetString(q), next, StringComparison.Ordinal) &&
                _draft.answers != null && _draft.answers.ContainsKey(q.id))
            {
                return;
            }
            _draft.SetString(q, next);
            RefreshVisualStates();
            OnDraftChanged?.Invoke(_draft);
        }

        private int GetEffectiveWarningThreshold(QuestionDefinition q)
        {
            if (q == null) return 0;
            if (q.safetyWarningThreshold > 0) return q.safetyWarningThreshold;
            if (q.NormalizedRole == "fms_safety") return _fmsSafetyThreshold;
            return 0;
        }

        private void UpdateSurveyHeaderAndSubmitLabel()
        {
            int mins = Mathf.FloorToInt(_washoutRemainingSec / 60f);
            int secs = Mathf.FloorToInt(_washoutRemainingSec % 60f);
            int pageCount = GetSurveyPageCount();
            bool en = _language == StudyLanguage.English;
            string pageTag = pageCount > 1
                ? (en ? $" (Page {_currentSurveyPage + 1}/{pageCount})" : $" (Seite {_currentSurveyPage + 1}/{pageCount})")
                : string.Empty;
            _headerText.text = en
                ? (!_canSubmitNow ? $"Short Questions{pageTag}  ({mins:00}:{secs:00})" : $"Short Questions{pageTag}")
                : (!_canSubmitNow ? $"Kurze Fragen{pageTag}  ({mins:00}:{secs:00})" : $"Kurze Fragen{pageTag}");

            if (_btnSubmitSurvey != null)
            {
                _btnSubmitSurvey.Disabled = !_canSubmitNow;
                if (!_canSubmitNow)
                {
                    _btnSubmitSurvey.Label.text = en
                        ? $"Please rest {Mathf.CeilToInt(_washoutRemainingSec)} s more..."
                        : $"Bitte noch {Mathf.CeilToInt(_washoutRemainingSec)} s ruhen...";
                }
                else
                {
                    QuestionnaireConfig cfg = ActiveQuestionnaireConfig;
                    _btnSubmitSurvey.Label.text = _surveyTrialNum >= _surveyTotalTrials
                        ? cfg.submitLastTrialButtonLabel
                        : cfg.submitButtonLabel;
                }
            }
        }

        private void RefreshVisualStates()
        {
            if (_activeScreen == BoardScreen.StartMenu)
            {
                if (_btnLangDe != null) _btnLangDe.Selected = _language == StudyLanguage.German;
                if (_btnLangEn != null) _btnLangEn.Selected = _language == StudyLanguage.English;
                for (int i = 0; i < _modeButtons.Length; i++)
                {
                    if (_modeButtons[i] != null)
                    {
                        _modeButtons[i].Selected = _modeButtons[i].IntArg == (int)_selectedRunMode;
                    }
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
            int visibleRows = GetVisibleRowCountOnCurrentPage();
            int clampedRow = Mathf.Clamp(_focusRow, 0, visibleRows);

            if (_surveyRowHighlight != null && _surveyRowHighlightRenderer != null)
            {
                if (clampedRow < visibleRows)
                {
                    SurveyRowWidget activeRow = GetSurveyRowForSlot(clampedRow);
                    if (activeRow != null)
                    {
                        _surveyRowHighlight.localPosition = new Vector3(0f, activeRow.RowY, -0.003f);
                        _surveyRowHighlight.localScale = new Vector3(1.98f, activeRow.CardHeight, 1f);
                        _surveyRowHighlightRenderer.enabled = true;
                    }
                    else
                    {
                        _surveyRowHighlightRenderer.enabled = false;
                    }
                }
                else
                {
                    _surveyRowHighlightRenderer.enabled = false;
                }
            }

            for (int i = 0; i < _surveyRows.Count; i++)
            {
                SurveyRowWidget row = _surveyRows[i];
                if (row == null || row.Definition == null || row.PageIndex != _currentSurveyPage) continue;

                QuestionDefinition q = row.Definition;
                bool active = clampedRow == row.SlotIndex;
                int warnThreshold = GetEffectiveWarningThreshold(q);
                bool isWarn = warnThreshold > 0 &&
                              (q.ParsedType == QuestionInputType.Slider || q.ParsedType == QuestionInputType.Likert) &&
                              _draft.GetInt(q) >= warnThreshold;

                string rawVal = _draft.GetRawValue(q);
                string formattedVal = q.FormatValueForRowHeader(rawVal);
                string numberPrefix = $"{row.QuestionIndex + 1}. {q.prompt}";
                if (string.IsNullOrEmpty(formattedVal))
                {
                    row.Label.text = numberPrefix;
                }
                else
                {
                    string warnTag = isWarn ? "   [!] Sicherheitshinweis aktiv" : string.Empty;
                    row.Label.text = $"{numberPrefix}:   {formattedVal}{warnTag}";
                }

                row.Label.color = isWarn ? WarningColor : (active ? ActiveRowColor : NormalRowColor);
                row.Label.fontStyle = active ? FontStyle.Bold : FontStyle.Normal;

                switch (q.ParsedType)
                {
                    case QuestionInputType.Binary:
                    {
                        bool val = _draft.GetBool(q);
                        if (row.BinaryYesBtn != null) row.BinaryYesBtn.Selected = val;
                        if (row.BinaryNoBtn != null) row.BinaryNoBtn.Selected = !val;
                        break;
                    }
                    case QuestionInputType.Slider:
                    {
                        int val = _draft.GetInt(q);
                        UpdateSliderVisual(row.Slider, val, warning: isWarn);
                        break;
                    }
                    case QuestionInputType.Choice:
                    {
                        int selectedIdx = q.GetChoiceIndex(_draft.GetString(q));
                        for (int c = 0; c < row.OptionButtons.Count; c++)
                        {
                            row.OptionButtons[c].Selected = c == selectedIdx;
                        }
                        break;
                    }
                    default: // Likert
                    {
                        int val = _draft.GetInt(q);
                        for (int k = 0; k < row.OptionButtons.Count; k++)
                        {
                            row.OptionButtons[k].Selected = row.OptionButtons[k].IntArg == val;
                        }
                        break;
                    }
                }
            }

            RefreshActionButtonStyles();
        }

        private void RefreshActionButtonStyles()
        {
            int visibleRows = GetVisibleRowCountOnCurrentPage();
            bool focusOnActions = _focusRow >= visibleRows;
            int actionIdx = _visibleSurveyActionButtons.Count > 0
                ? Mathf.Clamp(_focusActionCol, 0, _visibleSurveyActionButtons.Count - 1)
                : -1;

            if (_btnSurveyPrevPage != null) _btnSurveyPrevPage.Selected = false;
            if (_btnSurveyNextPage != null) _btnSurveyNextPage.Selected = false;
            if (_btnSubmitSurvey != null) _btnSubmitSurvey.Selected = false;
            if (_btnAbortSurvey != null) _btnAbortSurvey.Selected = false;

            if (focusOnActions && actionIdx >= 0 && actionIdx < _visibleSurveyActionButtons.Count)
            {
                ButtonWidget sel = _visibleSurveyActionButtons[actionIdx];
                if (sel != null) sel.Selected = true;
            }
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
                         bw.Kind == WidgetKind.SubmitSurveyButton || bw.Kind == WidgetKind.SurveyNextPageButton ||
                         bw.Kind == WidgetKind.RestartSessionButton)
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
