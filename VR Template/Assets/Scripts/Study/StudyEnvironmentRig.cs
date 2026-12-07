using UnityEngine;
using UnityEngine.XR;

namespace VRHeartbeatStudy
{
    public enum PostureMode
    {
        Seated = 0,
        Standing = 1
    }

    public enum VRTurnMode
    {
        PhysicalOnly = 0,
        SnapTurn = 1,
        SmoothTurn = 2
    }

    /// <summary>
    /// First-person VR participant rig and desktop preview controller for the
    /// seated/standing zero-locomotion Forest Clearing study environment.
    /// Rotates the full StudyPlayerRig root for 360-degree turning (Desktop & VR)
    /// while keeping head pitch local on Main Camera.
    /// </summary>
    public class StudyEnvironmentRig : MonoBehaviour
    {
        [Header("Posture & Ergonomics")]
        public PostureMode postureMode = PostureMode.Seated;
        public float seatedEyeHeight = 1.25f;
        public float standingEyeHeight = 1.65f;

        [Header("First-Person Avatar Visibility")]
        public bool showFirstPersonBody = true;
        public bool showStylizedHands = true;

        [Header("Desktop Preview Controls (Non-XR Only)")]
        public bool allowDesktopMouseLook = true;
        public float mouseSensitivity = 0.25f;
        public float desktopDragYawMultiplier = 1.6f;
        public float keyboardTurnSpeed = 75f;
        [Range(30f, 88f)]
        public float desktopPitchLimit = 78f;

        [Header("VR 360° Turning (XR Only)")]
        public VRTurnMode vrTurnMode = VRTurnMode.SnapTurn;
        [Range(15f, 90f)]
        public float vrSnapTurnAngle = 45f;
        [Range(20f, 150f)]
        public float vrSmoothTurnSpeed = 65f;

        [Header("Rig References")]
        public Transform trackingOrigin;
        public Camera headCamera;
        public Transform leftHandAnchor;
        public Transform rightHandAnchor;
        public Transform firstPersonBody;
        public Transform gazeForwardReference;
        public InVRQuestionnaireDisplay questionnaireDisplay;

        public float CurrentEyeHeight => postureMode == PostureMode.Seated ? seatedEyeHeight : standingEyeHeight;
        public float CurrentBodyYaw => _bodyYaw;

        private float _bodyYaw;
        private float _desktopPitch;
        private float _smoothedBodyYaw;
        private bool _freeLookActive;
        private bool _wasDragging;
        private Vector3 _lastMousePos;
        private bool _externalViewOverride;
        private bool _wasVrSnapTurnActive;

        private static readonly System.Collections.Generic.List<XRInputSubsystem> s_InputSubsystems =
            new System.Collections.Generic.List<XRInputSubsystem>();
        private bool _floorOriginApplied;

        private void Awake()
        {
            AutoResolveReferences();
            ApplyRigStateImmediate();
        }

        private void Start()
        {
            ApplyRigStateImmediate();
        }

        private void OnEnable()
        {
            Application.onBeforeRender += OnBeforeRenderXR;
        }

        private void OnDisable()
        {
            Application.onBeforeRender -= OnBeforeRenderXR;
        }

        /// <summary>
        /// OpenXR (XR Plug-in Management) does not move the camera by itself: apply the HMD pose
        /// explicitly. Runs in Update and again right before rendering to keep head latency minimal.
        /// </summary>
        private void OnBeforeRenderXR()
        {
            if (!XRSettings.isDeviceActive) return;
            UpdateXRHeadPose();
            UpdateXRHandAnchors();
        }

        /// <summary>
        /// Requests a floor-level tracking origin so the tracked head height is the participant's
        /// real eye height (seated or standing) rather than 0 m at the startup head position.
        /// </summary>
        private void EnsureFloorTrackingOrigin()
        {
            if (_floorOriginApplied) return;
            SubsystemManager.GetSubsystems(s_InputSubsystems);
            for (int i = 0; i < s_InputSubsystems.Count; i++)
            {
                XRInputSubsystem subsystem = s_InputSubsystems[i];
                if (subsystem == null || !subsystem.running) continue;
                if ((subsystem.GetSupportedTrackingOriginModes() & TrackingOriginModeFlags.Floor) != 0 &&
                    subsystem.TrySetTrackingOriginMode(TrackingOriginModeFlags.Floor))
                {
                    _floorOriginApplied = true;
                }
            }
        }

        private void UpdateXRHeadPose()
        {
            if (headCamera == null) return;
            InputDevice head = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
            if (!head.isValid) head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            if (!head.isValid) return;

            Transform cam = headCamera.transform;
            if (head.TryGetFeatureValue(CommonUsages.centerEyePosition, out Vector3 pos) ||
                head.TryGetFeatureValue(CommonUsages.devicePosition, out pos))
            {
                cam.localPosition = pos;
            }
            if (head.TryGetFeatureValue(CommonUsages.centerEyeRotation, out Quaternion rot) ||
                head.TryGetFeatureValue(CommonUsages.deviceRotation, out rot))
            {
                cam.localRotation = rot;
            }
        }

        private void AutoResolveReferences()
        {
            if (trackingOrigin == null) trackingOrigin = transform.Find("TrackingOrigin");
            if (headCamera == null) headCamera = GetComponentInChildren<Camera>();
            if (leftHandAnchor == null && trackingOrigin != null) leftHandAnchor = trackingOrigin.Find("LeftHandAnchor");
            if (rightHandAnchor == null && trackingOrigin != null) rightHandAnchor = trackingOrigin.Find("RightHandAnchor");
            if (firstPersonBody == null) firstPersonBody = transform.Find("FirstPersonBody");
            if (gazeForwardReference == null && trackingOrigin != null) gazeForwardReference = trackingOrigin.Find("GazeForwardReference");
            if (questionnaireDisplay == null) questionnaireDisplay = FindFirstObjectByType<InVRQuestionnaireDisplay>();
        }

        public void SetPosture(PostureMode mode)
        {
            postureMode = mode;
            if (!XRSettings.isDeviceActive && trackingOrigin != null)
            {
                trackingOrigin.localPosition = new Vector3(0f, CurrentEyeHeight, 0f);
            }
        }

        public void RecenterView()
        {
            _bodyYaw = 0f;
            _desktopPitch = 0f;
            _smoothedBodyYaw = 0f;
            _externalViewOverride = false;
            transform.rotation = Quaternion.identity;
            if (!XRSettings.isDeviceActive && headCamera != null)
            {
                headCamera.transform.localRotation = Quaternion.identity;
            }
        }

        /// <summary>
        /// Sets explicit desktop preview look angles (useful for scripted verification or calibration).
        /// </summary>
        public void SetDesktopViewAngles(float yawDeg, float pitchDeg)
        {
            _bodyYaw = yawDeg;
            _desktopPitch = Mathf.Clamp(pitchDeg, -desktopPitchLimit, desktopPitchLimit);
            _smoothedBodyYaw = yawDeg;
            _externalViewOverride = true;
            transform.rotation = Quaternion.Euler(0f, _bodyYaw, 0f);
            if (!XRSettings.isDeviceActive && headCamera != null)
            {
                headCamera.transform.localRotation = Quaternion.Euler(_desktopPitch, 0f, 0f);
            }
            UpdateFirstPersonBodyAndGaze(immediate: true);
            UpdateDesktopHandAnchors();
        }

        public void SetAvatarVisibility(bool showBody, bool showHands)
        {
            showFirstPersonBody = showBody;
            showStylizedHands = showHands;
            SyncAvatarVisibility();
        }

        private void ApplyRigStateImmediate()
        {
            if (!XRSettings.isDeviceActive)
            {
                transform.rotation = Quaternion.Euler(0f, _bodyYaw, 0f);
                if (trackingOrigin != null)
                    trackingOrigin.localPosition = new Vector3(0f, CurrentEyeHeight, 0f);
                if (headCamera != null)
                    headCamera.transform.localRotation = Quaternion.Euler(_desktopPitch, 0f, 0f);
                UpdateDesktopHandAnchors();
            }
            else if (trackingOrigin != null)
            {
                trackingOrigin.localPosition = Vector3.zero;
            }

            UpdateFirstPersonBodyAndGaze(immediate: true);
            SyncAvatarVisibility();
        }

        private void Update()
        {
            bool xrActive = XRSettings.isDeviceActive;

            if (xrActive)
            {
                EnsureFloorTrackingOrigin();
                // Floor origin: tracked head Y is already the real eye height. Device origin fallback:
                // lift the origin by the configured posture eye height so the head isn't at ground level.
                Vector3 originPos = _floorOriginApplied ? Vector3.zero : new Vector3(0f, CurrentEyeHeight, 0f);
                if (trackingOrigin != null && trackingOrigin.localPosition != originPos)
                {
                    trackingOrigin.localPosition = originPos;
                }
                UpdateXRHeadPose();
                UpdateXRTurnControls();
                UpdateXRHandAnchors();
            }
            else
            {
                UpdateDesktopControls();
                transform.rotation = Quaternion.Euler(0f, _bodyYaw, 0f);
                if (trackingOrigin != null)
                {
                    Vector3 targetPos = new Vector3(0f, CurrentEyeHeight, 0f);
                    trackingOrigin.localPosition = Vector3.Lerp(trackingOrigin.localPosition, targetPos, Time.deltaTime * 10f);
                }
                if (headCamera != null)
                {
                    headCamera.transform.localRotation = Quaternion.Euler(_desktopPitch, 0f, 0f);
                }
                UpdateDesktopHandAnchors();
            }

            UpdateFirstPersonBodyAndGaze(immediate: _externalViewOverride);
            _externalViewOverride = false;
            SyncAvatarVisibility();
        }

        private void UpdateDesktopControls()
        {
            bool typingInGui = GUIUtility.keyboardControl != 0;
            bool boardVisible = questionnaireDisplay != null && questionnaireDisplay.IsVisible;

            if (boardVisible)
            {
                if (_freeLookActive)
                {
                    _freeLookActive = false;
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }
                _wasDragging = false;
                return;
            }

            if (!typingInGui && Input.GetKeyDown(KeyCode.C))
            {
                SetPosture(postureMode == PostureMode.Seated ? PostureMode.Standing : PostureMode.Seated);
            }

            if (!typingInGui && Input.GetKeyDown(KeyCode.R))
            {
                RecenterView();
            }

            if (!allowDesktopMouseLook) return;

            if (!typingInGui && Input.GetKeyDown(KeyCode.L))
            {
                _freeLookActive = !_freeLookActive;
                Cursor.lockState = _freeLookActive ? CursorLockMode.Locked : CursorLockMode.None;
                Cursor.visible = !_freeLookActive;
            }

            float dt = Time.deltaTime;
            if (!typingInGui)
            {
                if (Input.GetKey(KeyCode.Q)) _bodyYaw -= keyboardTurnSpeed * dt;
                if (Input.GetKey(KeyCode.E)) _bodyYaw += keyboardTurnSpeed * dt;
                if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) _bodyYaw -= keyboardTurnSpeed * dt;
                if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) _bodyYaw += keyboardTurnSpeed * dt;
                if (Input.GetKey(KeyCode.UpArrow)) _desktopPitch -= keyboardTurnSpeed * 0.7f * dt;
                if (Input.GetKey(KeyCode.DownArrow)) _desktopPitch += keyboardTurnSpeed * 0.7f * dt;
            }

            if (_freeLookActive)
            {
                _bodyYaw += Input.GetAxis("Mouse X") * mouseSensitivity * 8f;
                _desktopPitch -= Input.GetAxis("Mouse Y") * mouseSensitivity * 8f;
            }
            else
            {
                bool pointerOnBoard = questionnaireDisplay != null && questionnaireDisplay.IsPointerOverBoardOrDragging;
                bool pointerOnGui = questionnaireDisplay != null &&
                    questionnaireDisplay.IsPointerBlockedByOverlay != null &&
                    questionnaireDisplay.IsPointerBlockedByOverlay();

                bool leftDragAllowed = Input.GetMouseButton(0) && GUIUtility.hotControl == 0 && !pointerOnBoard && !pointerOnGui;
                bool dragging = Input.GetMouseButton(1) || leftDragAllowed;
                if (dragging)
                {
                    Vector3 mousePos = Input.mousePosition;
                    if (_wasDragging)
                    {
                        Vector3 delta = mousePos - _lastMousePos;
                        _bodyYaw += delta.x * mouseSensitivity * desktopDragYawMultiplier;
                        _desktopPitch -= delta.y * mouseSensitivity;
                    }
                    _lastMousePos = mousePos;
                    _wasDragging = true;
                }
                else
                {
                    _wasDragging = false;
                }
            }

            _desktopPitch = Mathf.Clamp(_desktopPitch, -desktopPitchLimit, desktopPitchLimit);
        }

        private void UpdateXRTurnControls()
        {
            if (vrTurnMode == VRTurnMode.PhysicalOnly)
            {
                _wasVrSnapTurnActive = false;
                return;
            }

            float turnX = 0f;
            InputDevice leftHand = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            if (leftHand.isValid && leftHand.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 leftStick))
            {
                if (Mathf.Abs(leftStick.x) > 0.15f)
                {
                    turnX = leftStick.x;
                }
            }

            bool boardVisible = questionnaireDisplay != null && questionnaireDisplay.IsVisible;
            if (Mathf.Approximately(turnX, 0f) && !boardVisible)
            {
                InputDevice rightHand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
                if (rightHand.isValid && rightHand.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 rightStick))
                {
                    turnX = rightStick.x;
                }
            }

            if (vrTurnMode == VRTurnMode.SnapTurn)
            {
                if (Mathf.Abs(turnX) > 0.65f)
                {
                    if (!_wasVrSnapTurnActive)
                    {
                        PivotRigAroundHead(Mathf.Sign(turnX) * vrSnapTurnAngle);
                        _wasVrSnapTurnActive = true;
                    }
                }
                else
                {
                    _wasVrSnapTurnActive = false;
                }
            }
            else if (vrTurnMode == VRTurnMode.SmoothTurn)
            {
                _wasVrSnapTurnActive = false;
                if (Mathf.Abs(turnX) > 0.20f)
                {
                    PivotRigAroundHead(turnX * vrSmoothTurnSpeed * Time.deltaTime);
                }
            }
        }

        private void PivotRigAroundHead(float deltaYawDeg)
        {
            Vector3 pivot = headCamera != null ? headCamera.transform.position : transform.position;
            transform.RotateAround(pivot, Vector3.up, deltaYawDeg);
            _bodyYaw = transform.eulerAngles.y;
        }

        private void UpdateXRHandAnchors()
        {
            UpdateSingleXRHand(XRNode.LeftHand, leftHandAnchor);
            UpdateSingleXRHand(XRNode.RightHand, rightHandAnchor);
        }

        private static void UpdateSingleXRHand(XRNode node, Transform anchor)
        {
            if (anchor == null) return;
            InputDevice device = InputDevices.GetDeviceAtXRNode(node);
            if (!device.isValid) return;

            if (device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 pos))
            {
                anchor.localPosition = pos;
            }
            if (device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion rot))
            {
                anchor.localRotation = rot;
            }
        }

        private void UpdateDesktopHandAnchors()
        {
            bool seated = postureMode == PostureMode.Seated;
            float handY = seated ? -0.46f : -0.60f;
            float handZ = seated ? 0.34f : 0.25f;
            float handX = seated ? 0.23f : 0.27f;

            if (leftHandAnchor != null)
            {
                leftHandAnchor.localPosition = new Vector3(-handX, handY, handZ);
                leftHandAnchor.localRotation = Quaternion.Euler(14f, 12f, -10f);
            }
            if (rightHandAnchor != null)
            {
                rightHandAnchor.localPosition = new Vector3(handX, handY, handZ);
                rightHandAnchor.localRotation = Quaternion.Euler(14f, -12f, 10f);
            }
        }

        private void UpdateFirstPersonBodyAndGaze(bool immediate)
        {
            if (headCamera == null) return;

            if (!XRSettings.isDeviceActive)
            {
                _smoothedBodyYaw = _bodyYaw;
                if (firstPersonBody != null)
                {
                    firstPersonBody.localPosition = new Vector3(0f, CurrentEyeHeight - 0.22f, -0.05f);
                    firstPersonBody.localRotation = Quaternion.identity;
                }
                if (gazeForwardReference != null)
                {
                    gazeForwardReference.localPosition = Vector3.zero;
                    gazeForwardReference.localRotation = Quaternion.identity;
                }
                return;
            }

            Vector3 flatFwd = Vector3.ProjectOnPlane(headCamera.transform.forward, Vector3.up);
            if (flatFwd.sqrMagnitude < 0.0001f)
            {
                flatFwd = Vector3.ProjectOnPlane(headCamera.transform.up, Vector3.up);
            }
            float headYaw = flatFwd.sqrMagnitude > 0.0001f
                ? Mathf.Atan2(flatFwd.x, flatFwd.z) * Mathf.Rad2Deg
                : transform.eulerAngles.y;

            _smoothedBodyYaw = immediate
                ? headYaw
                : Mathf.LerpAngle(_smoothedBodyYaw, headYaw, Time.deltaTime * 6f);

            Quaternion flatBodyRot = Quaternion.Euler(0f, _smoothedBodyYaw, 0f);

            if (firstPersonBody != null)
            {
                Vector3 headWorld = headCamera.transform.position;
                Vector3 backOffset = flatBodyRot * new Vector3(0f, 0f, -0.05f);
                firstPersonBody.position = new Vector3(headWorld.x + backOffset.x, headWorld.y - 0.22f, headWorld.z + backOffset.z);
                firstPersonBody.rotation = flatBodyRot;
            }

            if (gazeForwardReference != null)
            {
                gazeForwardReference.position = headCamera.transform.position;
                gazeForwardReference.rotation = flatBodyRot;
            }
        }

        private void SyncAvatarVisibility()
        {
            bool isolateUi = questionnaireDisplay != null && questionnaireDisplay.IsVisible;
            bool bodyVisible = showFirstPersonBody && !isolateUi;
            bool handsVisible = showStylizedHands && !isolateUi;

            if (firstPersonBody != null && firstPersonBody.gameObject.activeSelf != bodyVisible)
            {
                firstPersonBody.gameObject.SetActive(bodyVisible);
            }
            SetHandMeshesVisible(leftHandAnchor, handsVisible);
            SetHandMeshesVisible(rightHandAnchor, handsVisible);
        }

        private static void SetHandMeshesVisible(Transform handAnchor, bool visible)
        {
            if (handAnchor == null) return;
            if (!handAnchor.gameObject.activeSelf)
            {
                handAnchor.gameObject.SetActive(true);
            }
            for (int i = 0; i < handAnchor.childCount; i++)
            {
                GameObject child = handAnchor.GetChild(i).gameObject;
                if (child.activeSelf != visible)
                {
                    child.SetActive(visible);
                }
            }
        }
    }
}
