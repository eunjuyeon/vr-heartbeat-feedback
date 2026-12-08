using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

namespace VRHeartbeatStudy
{
    public enum PointerHandPreference
    {
        AutoEitherHand = 0,
        RightOrFallback = 1,
        LeftOrFallback = 2
    }

    /// <summary>
    /// Controller-pointer target fixation side task situated in StudyAnchors/FutureTask_GazeZone.
    /// Spawns calm, non-pulsing light points within the forward clearing arc; the participant aims
    /// a Meta Quest 3S controller pointer (or desktop pointer) at the active point for 3.0 seconds
    /// until it completes, fades away, and spawns at a new location.
    /// Intentionally silent, non-haptic, and non-heartbeat-rhythmic so biofeedback conditions
    /// (Visual / Audio / Haptic) remain uncontaminated.
    /// </summary>
    public class ControllerPointerTargetTask : MonoBehaviour
    {
        private enum TargetLifecycleState
        {
            Inactive = 0,
            VisibleActive = 1,
            Completing = 2,
            WaitingRespawn = 3
        }

        private const int RingSegments = 48;
        private const int DiscSegments = 36;
        private const float SpawnAnimDurationSec = 0.22f;
        private const float CompleteAnimDurationSec = 0.25f;

        [Header("Task Activation & Timing")]
        public bool enableTask = true;
        public bool activeDuringBaseline = true;
        public bool activeDuringFeedback = true;
        [Range(0.5f, 6.0f)]
        [Tooltip("Required continuous pointer hold time (seconds) to complete each target.")]
        public float dwellDurationSec = 3.0f;
        [Tooltip("Short grace window (seconds) absorbing natural hand micro-tremor without losing dwell progress.")]
        [Range(0f, 0.4f)]
        public float aimLossGraceSec = 0.14f;
        [Tooltip("Progress decay speed (seconds of dwell lost per second) once grace window expires.")]
        [Range(0.25f, 4.0f)]
        public float dwellDecayPerSec = 1.25f;
        [Tooltip("Calm pause (seconds) after one target fades out before the next target appears.")]
        [Range(0f, 3.0f)]
        public float respawnDelaySec = 0.65f;

        [Header("Spatial Zone Geometry (FutureTask_GazeZone)")]
        public float arcRadius = 6.0f;
        [Range(10f, 38f)]
        public float horizontalHalfAngleDeg = 28f;
        public float minElevationDeg = -4f;
        public float maxElevationDeg = 14f;
        [Range(5f, 35f)]
        public float minAngularSeparationDeg = 16f;
        public bool alignArcToHeadOnTrialStart = true;
        [Range(30f, 150f)]
        public float recenterIfTurnedAwayDeg = 72f;

        [Header("Target Visuals & Forgiving Hit Volume")]
        public float targetVisualRadius = 0.14f;
        [Tooltip("Generous invisible hit radius (meters at 6 m) for comfortable 3 s holding with Quest controllers.")]
        public float targetHitRadius = 0.25f;
        public Color idleCoreColor = new Color(0.96f, 0.90f, 0.70f, 0.95f);
        public Color aimedCoreColor = new Color(0.28f, 0.92f, 0.82f, 1.0f);
        public Color completeFlashColor = new Color(0.75f, 1.0f, 0.92f, 1.0f);
        public Color backingRingColor = new Color(0.06f, 0.10f, 0.14f, 0.62f);
        public Color progressRingColor = new Color(0.24f, 0.95f, 0.84f, 0.95f);
        public Color progressTrackColor = new Color(0.92f, 0.96f, 1.0f, 0.28f);
        [Tooltip("Serialized sprite/unlit shader reference so Quest Android builds never strip it.")]
        public Shader targetShader;

        [Header("Controller Pointer & Laser")]
        public PointerHandPreference handPreference = PointerHandPreference.AutoEitherHand;
        public bool usePointerAimPose = true;
        [Range(-60f, 60f)]
        public float gripRayPitchOffsetDeg = 14f;
        public float maxRayDistance = 8.5f;
        public bool showDesktopPreviewLaser = true;
        public Color laserIdleColor = new Color(0.65f, 0.84f, 0.98f, 0.55f);
        public Color laserAimedColor = new Color(0.28f, 0.96f, 0.82f, 0.92f);

        [Header("Scene References (Auto-Resolved If Null)")]
        public Camera headCamera;
        public Transform leftHandAnchor;
        public Transform rightHandAnchor;
        public InVRQuestionnaireDisplay questionnaireDisplay;
        public StudyDataLogger dataLogger;
        public StudyZoneGizmo zoneGizmo;

        [Header("Testing / Determinism")]
        public bool useDeterministicSeed = false;
        public int deterministicSeed = 42071;

        public bool IsTaskActive { get; private set; }
        public bool IsPaused { get; private set; }
        public bool HasActiveTarget =>
            IsTaskActive && !IsPaused && _state == TargetLifecycleState.VisibleActive;
        public bool HasVisibleTarget =>
            IsTaskActive && !IsPaused &&
            (_state == TargetLifecycleState.VisibleActive || _state == TargetLifecycleState.Completing);
        public int CurrentTargetIndex => _sessionTargetIndex;
        public bool IsAimedAtTarget { get; private set; }
        public float CurrentDwellSec => _dwellTimer;
        public float CurrentDwellProgress01 => dwellDurationSec > 0.001f ? Mathf.Clamp01(_dwellTimer / dwellDurationSec) : 0f;
        public int TargetsCompletedInTrial { get; private set; }
        public int TargetsCompletedTotal { get; private set; }
        public Vector3 CurrentTargetWorldPosition { get; private set; }
        public float CurrentTargetYawDeg { get; private set; }
        public float CurrentTargetPitchDeg { get; private set; }
        public string ActiveHandLabel { get; private set; } = "Right";

        public event Action<int> OnTargetCompleted;

        private TargetLifecycleState _state = TargetLifecycleState.Inactive;
        private Vector3 _arcPivot;
        private float _arcForwardYawDeg;
        private bool _hasPreviousSpawnAngles;
        private float _prevSpawnYawDeg;
        private float _prevSpawnPitchDeg;

        private int _sessionTargetIndex;
        private float _stateTimer;
        private float _targetSpawnElapsed;
        private float _firstHitElapsedSec = float.NaN;
        private float _dwellTimer;
        private float _missGraceTimer;
        private string _lastHitHandLabel = "Right";

        private XRNode _activeVrNode = XRNode.RightHand;
        private System.Random _rng;

        // Runtime visual hierarchy
        private GameObject _visualRoot;
        private MeshRenderer _backingRenderer;
        private MeshRenderer _coreRenderer;
        private MeshRenderer _trackRingRenderer;
        private MeshRenderer _fillRingRenderer;
        private MeshFilter _fillRingFilter;
        private Mesh _backingDiscMesh;
        private Mesh _trackRingMesh;
        private Mesh _fillRingMesh;
        private SphereCollider _hitCollider;

        private GameObject _laserRoot;
        private LineRenderer _laserLine;
        private GameObject _hitDot;
        private MeshRenderer _hitDotRenderer;

        // Runtime materials (isolated & destroyed cleanly)
        private Material _backingMat;
        private Material _coreMat;
        private Material _trackRingMat;
        private Material _fillRingMat;
        private Material _laserMat;
        private Material _hitDotMat;

        // Pre-allocated mesh buffers for zero-GC radial fill updates
        private Vector3[] _fillVerts;
        private Vector3[] _fillNormals;
        private int[] _fillTris;
        private float _lastRenderedProgress = -1f;

        private void Awake()
        {
            AutoResolveReferences();
            InitRng();
            EnsureVisualsBuilt();
            HideAllVisualsImmediate();
        }

        private void OnDestroy()
        {
            DestroyGameObjectIfCreated(ref _visualRoot);
            DestroyGameObjectIfCreated(ref _laserRoot);
            DestroyMeshIfCreated(ref _backingDiscMesh);
            DestroyMeshIfCreated(ref _trackRingMesh);
            DestroyMeshIfCreated(ref _fillRingMesh);
            DestroyMatIfCreated(ref _backingMat);
            DestroyMatIfCreated(ref _coreMat);
            DestroyMatIfCreated(ref _trackRingMat);
            DestroyMatIfCreated(ref _fillRingMat);
            DestroyMatIfCreated(ref _laserMat);
            DestroyMatIfCreated(ref _hitDotMat);
        }

        public void AutoResolveReferences()
        {
            if (zoneGizmo == null) zoneGizmo = GetComponent<StudyZoneGizmo>();
            if (headCamera == null) headCamera = Camera.main;

            StudyEnvironmentRig rig = FindFirstObjectByType<StudyEnvironmentRig>();
            if (rig != null)
            {
                if (headCamera == null) headCamera = rig.headCamera;
                if (leftHandAnchor == null) leftHandAnchor = rig.leftHandAnchor;
                if (rightHandAnchor == null) rightHandAnchor = rig.rightHandAnchor;
                if (questionnaireDisplay == null) questionnaireDisplay = rig.questionnaireDisplay;
            }

            if (questionnaireDisplay == null) questionnaireDisplay = FindFirstObjectByType<InVRQuestionnaireDisplay>();
            if (dataLogger == null) dataLogger = FindFirstObjectByType<StudyDataLogger>();
            if (targetShader == null) targetShader = FindSupportedShader();
        }

        public void StartTrialTask(bool recenterArc = true)
        {
            AutoResolveReferences();
            EnsureVisualsBuilt();
            InitRng();

            if (!enableTask)
            {
                StopTask("task_disabled");
                return;
            }

            TargetsCompletedInTrial = 0;
            _hasPreviousSpawnAngles = false;
            IsTaskActive = true;
            IsPaused = false;
            IsAimedAtTarget = false;

            if (recenterArc || _arcPivot == Vector3.zero)
            {
                RecenterTaskArc();
            }

            SpawnNextTarget();
        }

        public void StartTaskForPhase(bool recenterArc = true)
        {
            if (IsTaskActive)
            {
                IsPaused = false;
                if (recenterArc) RecenterTaskArc();
                return;
            }
            StartTrialTask(recenterArc);
        }

        public void StopTask(string reason = "phase_end")
        {
            if (_state == TargetLifecycleState.VisibleActive && IsTaskActive)
            {
                dataLogger?.RecordPointerTaskEvent(
                    _sessionTargetIndex,
                    "cancelled",
                    CurrentTargetYawDeg,
                    CurrentTargetPitchDeg,
                    arcRadius,
                    _firstHitElapsedSec,
                    float.NaN,
                    _dwellTimer,
                    _lastHitHandLabel
                );
            }

            IsTaskActive = false;
            IsPaused = false;
            IsAimedAtTarget = false;
            _state = TargetLifecycleState.Inactive;
            _dwellTimer = 0f;
            _missGraceTimer = 0f;
            _firstHitElapsedSec = float.NaN;
            HideAllVisualsImmediate();
        }

        public void SetPaused(bool paused)
        {
            if (!IsTaskActive)
            {
                IsPaused = false;
                return;
            }

            IsPaused = paused;
            if (paused)
            {
                IsAimedAtTarget = false;
                HideAllVisualsImmediate();
            }
            else if (_state == TargetLifecycleState.VisibleActive || _state == TargetLifecycleState.Completing)
            {
                if (_visualRoot != null) _visualRoot.SetActive(true);
                UpdateBillboardTransform();
            }
        }

        public void RecenterTaskArc()
        {
            AutoResolveReferences();

            if (alignArcToHeadOnTrialStart && headCamera != null)
            {
                _arcPivot = headCamera.transform.position;
                Vector3 flatFwd = Vector3.ProjectOnPlane(headCamera.transform.forward, Vector3.up);
                if (flatFwd.sqrMagnitude > 0.0001f)
                {
                    _arcForwardYawDeg = Mathf.Atan2(flatFwd.x, flatFwd.z) * Mathf.Rad2Deg;
                }
                else
                {
                    _arcForwardYawDeg = transform.eulerAngles.y;
                }
            }
            else
            {
                _arcPivot = new Vector3(0f, transform.position.y, 0f);
                _arcForwardYawDeg = transform.eulerAngles.y;
            }
        }

        private void Update()
        {
            if (!IsTaskActive || IsPaused)
            {
                HideAllVisualsImmediate();
                return;
            }

            if (questionnaireDisplay != null && questionnaireDisplay.IsVisible)
            {
                IsAimedAtTarget = false;
                HideAllVisualsImmediate();
                return;
            }

            float dt = Time.unscaledDeltaTime;
            if (dt <= 0f) return;

            if (XRSettings.isDeviceActive)
            {
                StepVrFrame(dt);
            }
            else
            {
                StepDesktopFrame(dt);
            }
        }

        private void StepVrFrame(float dt)
        {
            bool rightValid = XRControllerPointerUtility.TryBuildControllerRay(
                XRNode.RightHand, rightHandAnchor, usePointerAimPose, gripRayPitchOffsetDeg,
                out Ray rightRay, out InputDevice rightDev);
            bool leftValid = XRControllerPointerUtility.TryBuildControllerRay(
                XRNode.LeftHand, leftHandAnchor, usePointerAimPose, gripRayPitchOffsetDeg,
                out Ray leftRay, out InputDevice leftDev);

            bool rightHits = rightValid && IntersectTargetRay(rightRay, out _);
            bool leftHits = leftValid && IntersectTargetRay(leftRay, out _);

            bool rightTrigger = rightDev.isValid && rightDev.TryGetFeatureValue(CommonUsages.triggerButton, out bool rt) && rt;
            bool leftTrigger = leftDev.isValid && leftDev.TryGetFeatureValue(CommonUsages.triggerButton, out bool lt) && lt;

            if (handPreference == PointerHandPreference.RightOrFallback)
            {
                _activeVrNode = rightValid ? XRNode.RightHand : XRNode.LeftHand;
            }
            else if (handPreference == PointerHandPreference.LeftOrFallback)
            {
                _activeVrNode = leftValid ? XRNode.LeftHand : XRNode.RightHand;
            }
            else
            {
                if (_activeVrNode == XRNode.RightHand)
                {
                    if (!rightValid && leftValid) _activeVrNode = XRNode.LeftHand;
                    else if (leftValid && !rightHits && (leftHits || (leftTrigger && !rightTrigger))) _activeVrNode = XRNode.LeftHand;
                }
                else
                {
                    if (!leftValid && rightValid) _activeVrNode = XRNode.RightHand;
                    else if (rightValid && !leftHits && (rightHits || (rightTrigger && !leftTrigger))) _activeVrNode = XRNode.RightHand;
                }
            }

            bool useLeft = _activeVrNode == XRNode.LeftHand && leftValid;
            bool hasRay = useLeft ? leftValid : rightValid;
            Ray activeRay = useLeft ? leftRay : rightRay;
            string handLabel = useLeft ? "Left" : "Right";

            StepTaskWithRay(activeRay, hasRay, dt, handLabel, hasRay ? activeRay.origin : Vector3.zero);
        }

        private void StepDesktopFrame(float dt)
        {
            AutoResolveReferences();

            bool blockedByOverlay = questionnaireDisplay != null &&
                                    questionnaireDisplay.IsPointerBlockedByOverlay != null &&
                                    questionnaireDisplay.IsPointerBlockedByOverlay();

            if (blockedByOverlay || headCamera == null)
            {
                StepTaskWithRay(default, hasValidRay: false, dt, "DesktopMouse", Vector3.zero);
                return;
            }

            Ray ray = Cursor.lockState == CursorLockMode.Locked
                ? headCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f))
                : headCamera.ScreenPointToRay(Input.mousePosition);

            bool drawPreviewLaser = showDesktopPreviewLaser && rightHandAnchor != null;
            Vector3 laserOrigin = drawPreviewLaser ? rightHandAnchor.position : ray.origin;

            StepTaskWithRay(ray, hasValidRay: true, dt, "DesktopMouse", laserOrigin, showLaser: drawPreviewLaser);
        }

        /// <summary>
        /// Deterministic per-step update usable both by live XR/Desktop frames and automated EditMode verification.
        /// </summary>
        public void StepTaskWithRay(
            Ray ray,
            bool hasValidRay,
            float dt,
            string handLabel = "Right")
        {
            StepTaskWithRay(ray, hasValidRay, dt, handLabel, ray.origin, showLaser: hasValidRay);
        }

        private void StepTaskWithRay(
            Ray ray,
            bool hasValidRay,
            float dt,
            string handLabel,
            Vector3 laserOrigin,
            bool showLaser = true)
        {
            if (!IsTaskActive || IsPaused) return;
            EnsureVisualsBuilt();

            dt = Mathf.Max(0f, dt);
            ActiveHandLabel = string.IsNullOrEmpty(handLabel) ? "Right" : handLabel;

            Vector3 hitPoint = Vector3.zero;
            bool aimed = false;

            if (_state == TargetLifecycleState.VisibleActive)
            {
                _stateTimer += dt;
                _targetSpawnElapsed += dt;

                aimed = hasValidRay && IntersectTargetRay(ray, out hitPoint);
                IsAimedAtTarget = aimed;

                if (aimed)
                {
                    _lastHitHandLabel = ActiveHandLabel;
                    if (float.IsNaN(_firstHitElapsedSec))
                    {
                        _firstHitElapsedSec = _targetSpawnElapsed;
                    }
                    _missGraceTimer = 0f;
                    _dwellTimer += dt;
                }
                else
                {
                    _missGraceTimer += dt;
                    if (_missGraceTimer > aimLossGraceSec)
                    {
                        _dwellTimer = Mathf.Max(0f, _dwellTimer - dwellDecayPerSec * dt);
                    }
                }

                if (_dwellTimer >= dwellDurationSec)
                {
                    CompleteActiveTarget();
                }
                else
                {
                    UpdateActiveTargetVisuals(aimed);
                }
            }
            else if (_state == TargetLifecycleState.Completing)
            {
                IsAimedAtTarget = false;
                _stateTimer += dt;
                float t = Mathf.Clamp01(_stateTimer / CompleteAnimDurationSec);
                UpdateCompletingTargetVisuals(t);
                if (_stateTimer >= CompleteAnimDurationSec)
                {
                    float overflow = _stateTimer - CompleteAnimDurationSec;
                    EnterWaitingRespawn(overflow);
                }
            }
            else if (_state == TargetLifecycleState.WaitingRespawn)
            {
                IsAimedAtTarget = false;
                _stateTimer += dt;
                if (_visualRoot != null && _visualRoot.activeSelf)
                {
                    _visualRoot.SetActive(false);
                }
                if (_stateTimer >= respawnDelaySec)
                {
                    MaybeRecenterIfTurnedAway();
                    SpawnNextTarget();
                }
            }

            UpdateLaserVisuals(hasValidRay && showLaser, laserOrigin, ray, aimed, hitPoint);
        }

        private void CompleteActiveTarget()
        {
            _dwellTimer = dwellDurationSec;
            IsAimedAtTarget = false;
            TargetsCompletedInTrial++;
            TargetsCompletedTotal++;

            dataLogger?.RecordPointerTaskEvent(
                _sessionTargetIndex,
                "completed",
                CurrentTargetYawDeg,
                CurrentTargetPitchDeg,
                arcRadius,
                _firstHitElapsedSec,
                _targetSpawnElapsed,
                dwellDurationSec,
                _lastHitHandLabel
            );

            _state = TargetLifecycleState.Completing;
            _stateTimer = 0f;
            UpdateCompletingTargetVisuals(0f);
            OnTargetCompleted?.Invoke(TargetsCompletedInTrial);
        }

        private void EnterWaitingRespawn(float carriedTimeSec = 0f)
        {
            if (carriedTimeSec >= respawnDelaySec || respawnDelaySec <= 0.001f)
            {
                MaybeRecenterIfTurnedAway();
                SpawnNextTarget();
                return;
            }

            _state = TargetLifecycleState.WaitingRespawn;
            _stateTimer = Mathf.Max(0f, carriedTimeSec);
            if (_visualRoot != null) _visualRoot.SetActive(false);
        }

        private void MaybeRecenterIfTurnedAway()
        {
            if (!alignArcToHeadOnTrialStart || headCamera == null) return;
            Vector3 flatFwd = Vector3.ProjectOnPlane(headCamera.transform.forward, Vector3.up);
            if (flatFwd.sqrMagnitude <= 0.0001f) return;

            float camYaw = Mathf.Atan2(flatFwd.x, flatFwd.z) * Mathf.Rad2Deg;
            if (Mathf.Abs(Mathf.DeltaAngle(_arcForwardYawDeg, camYaw)) >= recenterIfTurnedAwayDeg)
            {
                RecenterTaskArc();
                _hasPreviousSpawnAngles = false;
            }
        }

        private void SpawnNextTarget()
        {
            EnsureVisualsBuilt();
            SyncBoundsFromGizmoIfValid();

            float halfYaw = Mathf.Max(4f, horizontalHalfAngleDeg);
            float minPitch = Mathf.Min(minElevationDeg, maxElevationDeg);
            float maxPitch = Mathf.Max(minElevationDeg, maxElevationDeg);

            float chosenYaw = 0f;
            float chosenPitch = 0.5f * (minPitch + maxPitch);
            float bestScore = -1f;

            const int candidateSamples = 18;
            for (int attempt = 0; attempt < candidateSamples; attempt++)
            {
                float candYaw = NextRange(-halfYaw, halfYaw);
                float candPitch = NextRange(minPitch, maxPitch);

                if (!_hasPreviousSpawnAngles)
                {
                    chosenYaw = candYaw;
                    chosenPitch = candPitch;
                    break;
                }

                float dy = candYaw - _prevSpawnYawDeg;
                float dp = candPitch - _prevSpawnPitchDeg;
                float angDist = Mathf.Sqrt(dy * dy + dp * dp);
                if (angDist >= minAngularSeparationDeg)
                {
                    chosenYaw = candYaw;
                    chosenPitch = candPitch;
                    break;
                }

                if (angDist > bestScore)
                {
                    bestScore = angDist;
                    chosenYaw = candYaw;
                    chosenPitch = candPitch;
                }
            }

            _prevSpawnYawDeg = chosenYaw;
            _prevSpawnPitchDeg = chosenPitch;
            _hasPreviousSpawnAngles = true;

            CurrentTargetYawDeg = chosenYaw;
            CurrentTargetPitchDeg = chosenPitch;

            Vector3 dir = Quaternion.Euler(-chosenPitch, _arcForwardYawDeg + chosenYaw, 0f) * Vector3.forward;
            CurrentTargetWorldPosition = _arcPivot + dir * Mathf.Max(1.5f, arcRadius);

            _sessionTargetIndex++;
            _state = TargetLifecycleState.VisibleActive;
            _stateTimer = 0f;
            _targetSpawnElapsed = 0f;
            _firstHitElapsedSec = float.NaN;
            _dwellTimer = 0f;
            _missGraceTimer = 0f;
            IsAimedAtTarget = false;

            if (_visualRoot != null)
            {
                _visualRoot.SetActive(true);
                _visualRoot.transform.position = CurrentTargetWorldPosition;
                UpdateBillboardTransform();
            }
            if (_hitCollider != null)
            {
                _hitCollider.radius = targetHitRadius;
            }

            _lastRenderedProgress = -1f;
            UpdateActiveTargetVisuals(aimed: false);

            dataLogger?.RecordPointerTaskEvent(
                _sessionTargetIndex,
                "spawn",
                CurrentTargetYawDeg,
                CurrentTargetPitchDeg,
                arcRadius,
                float.NaN,
                float.NaN,
                0f,
                ActiveHandLabel
            );
        }

        private bool IntersectTargetRay(Ray ray, out Vector3 hitPoint)
        {
            hitPoint = Vector3.zero;
            if (!HasVisibleTarget || _state != TargetLifecycleState.VisibleActive) return false;
            if (ray.direction.sqrMagnitude < 1e-6f) return false;

            Vector3 dir = ray.direction.normalized;
            Vector3 oc = ray.origin - CurrentTargetWorldPosition;
            float b = Vector3.Dot(oc, dir);
            float r = Mathf.Max(0.05f, targetHitRadius);
            float c = Vector3.Dot(oc, oc) - r * r;
            float disc = b * b - c;
            if (disc < 0f) return false;

            float sqrtDisc = Mathf.Sqrt(disc);
            float t = -b - sqrtDisc;
            if (t < 0f) t = -b + sqrtDisc;
            if (t < 0f || t > maxRayDistance) return false;

            hitPoint = ray.origin + dir * t;
            return true;
        }

        private void UpdateActiveTargetVisuals(bool aimed)
        {
            if (_visualRoot == null) return;
            _visualRoot.transform.position = CurrentTargetWorldPosition;
            UpdateBillboardTransform();

            float spawnScale = Mathf.SmoothStep(0.35f, 1f, Mathf.Clamp01(_stateTimer / SpawnAnimDurationSec));
            float aimScale = aimed ? 1.10f : 1.0f;
            _visualRoot.transform.localScale = Vector3.one * (spawnScale * aimScale);

            if (_coreMat != null)
            {
                _coreMat.color = Color.Lerp(idleCoreColor, aimedCoreColor, aimed ? 1f : 0f);
            }
            if (_backingMat != null)
            {
                Color bg = backingRingColor;
                bg.a = aimed ? Mathf.Clamp01(backingRingColor.a + 0.14f) : backingRingColor.a;
                _backingMat.color = bg;
            }
            if (_trackRingMat != null)
            {
                _trackRingMat.color = progressTrackColor;
            }
            if (_fillRingMat != null)
            {
                _fillRingMat.color = progressRingColor;
            }

            UpdateProgressFillMesh(CurrentDwellProgress01);
        }

        private void UpdateCompletingTargetVisuals(float t01)
        {
            if (_visualRoot == null) return;
            _visualRoot.transform.position = CurrentTargetWorldPosition;
            UpdateBillboardTransform();

            float scale = Mathf.Lerp(1.16f, 0.05f, t01 * t01);
            _visualRoot.transform.localScale = Vector3.one * scale;
            float alpha = 1f - t01;

            if (_coreMat != null)
            {
                Color c = completeFlashColor;
                c.a *= alpha;
                _coreMat.color = c;
            }
            if (_backingMat != null)
            {
                Color c = backingRingColor;
                c.a *= alpha;
                _backingMat.color = c;
            }
            if (_trackRingMat != null)
            {
                Color c = progressTrackColor;
                c.a *= alpha;
                _trackRingMat.color = c;
            }
            if (_fillRingMat != null)
            {
                Color c = completeFlashColor;
                c.a *= alpha;
                _fillRingMat.color = c;
            }

            UpdateProgressFillMesh(1f);
        }

        private void UpdateBillboardTransform()
        {
            if (_visualRoot == null) return;
            Vector3 lookRef = headCamera != null ? headCamera.transform.position : _arcPivot;
            Vector3 awayFromCam = CurrentTargetWorldPosition - lookRef;
            if (awayFromCam.sqrMagnitude > 0.0001f)
            {
                _visualRoot.transform.rotation = Quaternion.LookRotation(awayFromCam.normalized, Vector3.up);
            }
        }

        private void UpdateLaserVisuals(bool showLaser, Vector3 origin, Ray ray, bool aimed, Vector3 hitPoint)
        {
            if (_laserLine != null)
            {
                _laserLine.enabled = showLaser;
                if (showLaser)
                {
                    Vector3 endPoint = aimed
                        ? hitPoint
                        : (ray.origin + ray.direction.normalized * Mathf.Min(maxRayDistance, arcRadius));
                    _laserLine.SetPosition(0, origin);
                    _laserLine.SetPosition(1, endPoint);
                    if (_laserMat != null)
                    {
                        _laserMat.color = aimed ? laserAimedColor : laserIdleColor;
                    }
                }
            }

            if (_hitDot != null)
            {
                bool showDot = showLaser && aimed;
                _hitDot.SetActive(showDot);
                if (showDot)
                {
                    _hitDot.transform.position = hitPoint;
                    if (_hitDotMat != null)
                    {
                        _hitDotMat.color = laserAimedColor;
                    }
                }
            }
        }

        private void HideAllVisualsImmediate()
        {
            if (_visualRoot != null && _visualRoot.activeSelf)
            {
                _visualRoot.SetActive(false);
            }
            if (_laserLine != null)
            {
                _laserLine.enabled = false;
            }
            if (_hitDot != null && _hitDot.activeSelf)
            {
                _hitDot.SetActive(false);
            }
        }

        private void EnsureVisualsBuilt()
        {
            if (_visualRoot != null && _laserRoot != null) return;

            Shader shader = targetShader != null ? targetShader : FindSupportedShader();
            _backingMat = CreateRuntimeMaterial(shader, backingRingColor, 3002);
            _coreMat = CreateRuntimeMaterial(shader, idleCoreColor, 3004);
            _trackRingMat = CreateRuntimeMaterial(shader, progressTrackColor, 3005);
            _fillRingMat = CreateRuntimeMaterial(shader, progressRingColor, 3006);
            _laserMat = CreateRuntimeMaterial(shader, laserIdleColor, 3008);
            _hitDotMat = CreateRuntimeMaterial(shader, laserAimedColor, 3009);

            // Target Root
            _visualRoot = new GameObject("PointerTargetVisualRoot");
            _visualRoot.transform.SetParent(transform, false);

            // Soft dark circular halo disc behind orb for high sky/foliage contrast
            GameObject backingGo = new GameObject("BackingDisc");
            backingGo.transform.SetParent(_visualRoot.transform, false);
            backingGo.transform.localPosition = new Vector3(0f, 0f, 0.02f);
            _backingDiscMesh = BuildDiscMesh("PointerBackingDiscMesh", targetVisualRadius * 1.90f, DiscSegments);
            backingGo.AddComponent<MeshFilter>().sharedMesh = _backingDiscMesh;
            _backingRenderer = backingGo.AddComponent<MeshRenderer>();
            _backingRenderer.sharedMaterial = _backingMat;
            _backingRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _backingRenderer.receiveShadows = false;

            // Calm central light orb (no heartbeat modulation)
            GameObject coreGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            coreGo.name = "CoreOrb";
            RemovePrimitiveCollider(coreGo);
            coreGo.transform.SetParent(_visualRoot.transform, false);
            coreGo.transform.localScale = Vector3.one * (targetVisualRadius * 2f);
            _coreRenderer = coreGo.GetComponent<MeshRenderer>();
            _coreRenderer.sharedMaterial = _coreMat;
            _coreRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _coreRenderer.receiveShadows = false;

            // Forgiving raycast hit volume (trigger-only so nothing collides physically)
            GameObject hitGo = new GameObject("HitVolume");
            hitGo.transform.SetParent(_visualRoot.transform, false);
            _hitCollider = hitGo.AddComponent<SphereCollider>();
            _hitCollider.isTrigger = true;
            _hitCollider.radius = targetHitRadius;

            // Track ring (360 deg outline)
            float innerR = targetVisualRadius * 1.30f;
            float outerR = targetVisualRadius * 1.66f;
            GameObject trackGo = new GameObject("ProgressTrackRing");
            trackGo.transform.SetParent(_visualRoot.transform, false);
            trackGo.transform.localPosition = new Vector3(0f, 0f, -0.01f);
            _trackRingMesh = BuildFullRingMesh("PointerProgressTrackMesh", innerR, outerR, RingSegments);
            trackGo.AddComponent<MeshFilter>().sharedMesh = _trackRingMesh;
            _trackRingRenderer = trackGo.AddComponent<MeshRenderer>();
            _trackRingRenderer.sharedMaterial = _trackRingMat;
            _trackRingRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _trackRingRenderer.receiveShadows = false;

            // Dynamic dwell fill ring (clockwise from 12 o'clock)
            GameObject fillGo = new GameObject("ProgressFillRing");
            fillGo.transform.SetParent(_visualRoot.transform, false);
            fillGo.transform.localPosition = new Vector3(0f, 0f, -0.016f);
            _fillRingMesh = new Mesh { name = "PointerProgressFillMesh" };
            _fillRingMesh.MarkDynamic();
            InitFillBuffers();
            _fillRingFilter = fillGo.AddComponent<MeshFilter>();
            _fillRingFilter.sharedMesh = _fillRingMesh;
            _fillRingRenderer = fillGo.AddComponent<MeshRenderer>();
            _fillRingRenderer.sharedMaterial = _fillRingMat;
            _fillRingRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _fillRingRenderer.receiveShadows = false;

            // Controller pointer laser & hit dot
            _laserRoot = new GameObject("PointerLaserRoot");
            _laserRoot.transform.SetParent(transform, false);
            _laserLine = _laserRoot.AddComponent<LineRenderer>();
            _laserLine.useWorldSpace = true;
            _laserLine.positionCount = 2;
            _laserLine.startWidth = 0.0045f;
            _laserLine.endWidth = 0.0022f;
            _laserLine.shadowCastingMode = ShadowCastingMode.Off;
            _laserLine.receiveShadows = false;
            _laserLine.sharedMaterial = _laserMat;
            _laserLine.enabled = false;

            _hitDot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _hitDot.name = "PointerHitDot";
            RemovePrimitiveCollider(_hitDot);
            _hitDot.transform.SetParent(_laserRoot.transform, false);
            _hitDot.transform.localScale = Vector3.one * 0.028f;
            _hitDotRenderer = _hitDot.GetComponent<MeshRenderer>();
            _hitDotRenderer.sharedMaterial = _hitDotMat;
            _hitDotRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _hitDotRenderer.receiveShadows = false;
            _hitDot.SetActive(false);

            UpdateProgressFillMesh(0f);
        }

        private void InitFillBuffers()
        {
            int vertCount = (RingSegments + 1) * 2;
            _fillVerts = new Vector3[vertCount];
            _fillNormals = new Vector3[vertCount];
            _fillTris = new int[RingSegments * 6];
            for (int i = 0; i < vertCount; i++)
            {
                _fillNormals[i] = -Vector3.forward;
            }
        }

        private void UpdateProgressFillMesh(float progress01)
        {
            if (_fillRingMesh == null || _fillRingRenderer == null) return;
            progress01 = Mathf.Clamp01(progress01);

            if (Mathf.Abs(progress01 - _lastRenderedProgress) < 0.002f) return;
            _lastRenderedProgress = progress01;

            if (progress01 <= 0.002f)
            {
                _fillRingRenderer.enabled = false;
                return;
            }

            _fillRingRenderer.enabled = true;
            float innerR = targetVisualRadius * 1.26f;
            float outerR = targetVisualRadius * 1.72f;

            int activeSegs = Mathf.Clamp(Mathf.CeilToInt(progress01 * RingSegments), 1, RingSegments);
            float totalAngle = progress01 * Mathf.PI * 2f;

            for (int i = 0; i <= activeSegs; i++)
            {
                float frac = (float)i / activeSegs;
                float angle = Mathf.PI * 0.5f - frac * totalAngle;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);

                int vIdx = i * 2;
                _fillVerts[vIdx] = new Vector3(cos * innerR, sin * innerR, 0f);
                _fillVerts[vIdx + 1] = new Vector3(cos * outerR, sin * outerR, 0f);
            }

            int triCount = activeSegs * 6;
            for (int i = 0; i < RingSegments * 6; i++)
            {
                _fillTris[i] = 0;
            }
            for (int i = 0; i < activeSegs; i++)
            {
                int v0 = i * 2;
                int v1 = v0 + 1;
                int v2 = v0 + 2;
                int v3 = v0 + 3;
                int tIdx = i * 6;
                // Winding facing -Z toward viewer
                _fillTris[tIdx + 0] = v0;
                _fillTris[tIdx + 1] = v1;
                _fillTris[tIdx + 2] = v2;
                _fillTris[tIdx + 3] = v1;
                _fillTris[tIdx + 4] = v3;
                _fillTris[tIdx + 5] = v2;
            }

            _fillRingMesh.Clear();
            _fillRingMesh.vertices = _fillVerts;
            _fillRingMesh.normals = _fillNormals;
            _fillRingMesh.SetTriangles(_fillTris, 0, triCount, 0);
            _fillRingMesh.RecalculateBounds();
        }

        private static Mesh BuildDiscMesh(string meshName, float radius, int segments)
        {
            Mesh mesh = new Mesh { name = meshName };
            Vector3[] verts = new Vector3[segments + 1];
            Vector3[] normals = new Vector3[segments + 1];
            int[] tris = new int[segments * 3];

            verts[0] = Vector3.zero;
            normals[0] = -Vector3.forward;

            for (int i = 0; i < segments; i++)
            {
                float angle = Mathf.PI * 2f * i / segments;
                verts[i + 1] = new Vector3(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius, 0f);
                normals[i + 1] = -Vector3.forward;

                int next = (i + 1) % segments;
                tris[i * 3 + 0] = 0;
                tris[i * 3 + 1] = next + 1;
                tris[i * 3 + 2] = i + 1;
            }

            mesh.vertices = verts;
            mesh.normals = normals;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildFullRingMesh(string meshName, float innerR, float outerR, int segments)
        {
            Mesh mesh = new Mesh { name = meshName };
            Vector3[] verts = new Vector3[(segments + 1) * 2];
            Vector3[] normals = new Vector3[(segments + 1) * 2];
            int[] tris = new int[segments * 6];

            for (int i = 0; i <= segments; i++)
            {
                float angle = Mathf.PI * 0.5f - (float)i / segments * Mathf.PI * 2f;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);

                int vIdx = i * 2;
                verts[vIdx] = new Vector3(cos * innerR, sin * innerR, 0f);
                verts[vIdx + 1] = new Vector3(cos * outerR, sin * outerR, 0f);
                normals[vIdx] = -Vector3.forward;
                normals[vIdx + 1] = -Vector3.forward;
            }

            for (int i = 0; i < segments; i++)
            {
                int v0 = i * 2;
                int v1 = v0 + 1;
                int v2 = v0 + 2;
                int v3 = v0 + 3;
                int tIdx = i * 6;
                tris[tIdx + 0] = v0;
                tris[tIdx + 1] = v1;
                tris[tIdx + 2] = v2;
                tris[tIdx + 3] = v1;
                tris[tIdx + 4] = v3;
                tris[tIdx + 5] = v2;
            }

            mesh.vertices = verts;
            mesh.normals = normals;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        private void SyncBoundsFromGizmoIfValid()
        {
            if (zoneGizmo == null || zoneGizmo.zoneType != ZoneType.FutureGazeTaskArc) return;
            if (zoneGizmo.gazeArcRadius > 1.5f) arcRadius = zoneGizmo.gazeArcRadius;
            horizontalHalfAngleDeg = Mathf.Min(horizontalHalfAngleDeg, zoneGizmo.horizontalHalfAngleDeg);
        }

        private void InitRng()
        {
            _rng = useDeterministicSeed
                ? new System.Random(deterministicSeed)
                : new System.Random(Environment.TickCount ^ GetInstanceID());
        }

        private float NextRange(float min, float max)
        {
            if (_rng == null) InitRng();
            return Mathf.Lerp(min, max, (float)_rng.NextDouble());
        }

        private static Shader FindSupportedShader()
        {
            Shader s = Shader.Find("Sprites/Default");
            if (s != null) return s;
            s = Shader.Find("Unlit/Transparent");
            if (s != null) return s;
            return Shader.Find("Unlit/Color");
        }

        private static Material CreateRuntimeMaterial(Shader shader, Color color, int renderQueue)
        {
            if (shader == null) return null;
            Material m = new Material(shader)
            {
                color = color,
                renderQueue = renderQueue
            };
            return m;
        }

        private static void RemovePrimitiveCollider(GameObject go)
        {
            Collider c = go.GetComponent<Collider>();
            if (c == null) return;
            if (Application.isPlaying) Destroy(c);
            else DestroyImmediate(c);
        }

        private static void DestroyGameObjectIfCreated(ref GameObject go)
        {
            if (go == null) return;
            if (Application.isPlaying) Destroy(go);
            else DestroyImmediate(go);
            go = null;
        }

        private static void DestroyMeshIfCreated(ref Mesh mesh)
        {
            if (mesh == null) return;
            if (Application.isPlaying) Destroy(mesh);
            else DestroyImmediate(mesh);
            mesh = null;
        }

        private static void DestroyMatIfCreated(ref Material mat)
        {
            if (mat == null) return;
            if (Application.isPlaying) Destroy(mat);
            else DestroyImmediate(mat);
            mat = null;
        }
    }
}
