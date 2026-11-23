using UnityEngine;
using UnityEngine.XR;

namespace VRHeartbeatStudy
{
    public enum PostureMode
    {
        Seated = 0,
        Standing = 1
    }

    /// <summary>
    /// First-person VR participant rig and desktop preview controller for the
    /// seated/standing zero-locomotion Forest Clearing study environment.
    /// Supports Quest 3S native XR tracking and mouse/keyboard desktop preview.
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
        public float keyboardTurnSpeed = 55f;
        [Range(30f, 88f)]
        public float desktopPitchLimit = 78f;

        [Header("Rig References")]
        public Transform trackingOrigin;
        public Camera headCamera;
        public Transform leftHandAnchor;
        public Transform rightHandAnchor;
        public Transform firstPersonBody;
        public Transform gazeForwardReference;
        public InVRQuestionnaireDisplay questionnaireDisplay;

        public float CurrentEyeHeight => postureMode == PostureMode.Seated ? seatedEyeHeight : standingEyeHeight;

        private float _desktopYaw;
        private float _desktopPitch;
        private float _smoothedBodyYaw;
        private bool _freeLookActive;
        private bool _wasDragging;
        private Vector3 _lastMousePos;
        private bool _externalViewOverride;

        private void Awake()
        {
            AutoResolveReferences();
            ApplyRigStateImmediate();
        }

        private void Start()
        {
            ApplyRigStateImmediate();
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
            _desktopYaw = 0f;
            _desktopPitch = 0f;
            _smoothedBodyYaw = 0f;
            _externalViewOverride = false;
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
            _desktopYaw = yawDeg;
            _desktopPitch = Mathf.Clamp(pitchDeg, -desktopPitchLimit, desktopPitchLimit);
            _smoothedBodyYaw = yawDeg;
            _externalViewOverride = true;
            if (!XRSettings.isDeviceActive && headCamera != null)
            {
                headCamera.transform.localRotation = Quaternion.Euler(_desktopPitch, _desktopYaw, 0f);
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
                if (trackingOrigin != null)
                    trackingOrigin.localPosition = new Vector3(0f, CurrentEyeHeight, 0f);
                if (headCamera != null)
                    headCamera.transform.localRotation = Quaternion.Euler(_desktopPitch, _desktopYaw, 0f);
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
                if (trackingOrigin != null && trackingOrigin.localPosition != Vector3.zero)
                {
                    trackingOrigin.localPosition = Vector3.zero;
                }
                UpdateXRHandAnchors();
            }
            else
            {
                UpdateDesktopControls();
                if (trackingOrigin != null)
                {
                    Vector3 targetPos = new Vector3(0f, CurrentEyeHeight, 0f);
                    trackingOrigin.localPosition = Vector3.Lerp(trackingOrigin.localPosition, targetPos, Time.deltaTime * 10f);
                }
                if (headCamera != null)
                {
                    headCamera.transform.localRotation = Quaternion.Euler(_desktopPitch, _desktopYaw, 0f);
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

            bool boardVisible = questionnaireDisplay != null && questionnaireDisplay.IsVisible;
            if (!boardVisible && !typingInGui)
            {
                // Arrow-key look for effortless keyboard inspection (yields when 3D board is active)
                float dt = Time.deltaTime;
                if (Input.GetKey(KeyCode.LeftArrow)) _desktopYaw -= keyboardTurnSpeed * dt;
                if (Input.GetKey(KeyCode.RightArrow)) _desktopYaw += keyboardTurnSpeed * dt;
                if (Input.GetKey(KeyCode.UpArrow)) _desktopPitch -= keyboardTurnSpeed * 0.7f * dt;
                if (Input.GetKey(KeyCode.DownArrow)) _desktopPitch += keyboardTurnSpeed * 0.7f * dt;
            }

            if (_freeLookActive)
            {
                _desktopYaw += Input.GetAxis("Mouse X") * mouseSensitivity * 8f;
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
                        _desktopYaw += delta.x * mouseSensitivity;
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
            Quaternion bodyYawRot = Quaternion.Euler(0f, _smoothedBodyYaw, 0f);
            bool seated = postureMode == PostureMode.Seated;
            float handY = seated ? -0.46f : -0.60f;
            float handZ = seated ? 0.34f : 0.25f;
            float handX = seated ? 0.23f : 0.27f;

            if (leftHandAnchor != null)
            {
                leftHandAnchor.localPosition = bodyYawRot * new Vector3(-handX, handY, handZ);
                leftHandAnchor.localRotation = bodyYawRot * Quaternion.Euler(14f, 12f, -10f);
            }
            if (rightHandAnchor != null)
            {
                rightHandAnchor.localPosition = bodyYawRot * new Vector3(handX, handY, handZ);
                rightHandAnchor.localRotation = bodyYawRot * Quaternion.Euler(14f, -12f, 10f);
            }
        }

        private void UpdateFirstPersonBodyAndGaze(bool immediate)
        {
            if (headCamera == null) return;

            float headYaw = headCamera.transform.eulerAngles.y;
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
            if (firstPersonBody != null && firstPersonBody.gameObject.activeSelf != showFirstPersonBody)
            {
                firstPersonBody.gameObject.SetActive(showFirstPersonBody);
            }
            if (leftHandAnchor != null && leftHandAnchor.gameObject.activeSelf != showStylizedHands)
            {
                leftHandAnchor.gameObject.SetActive(showStylizedHands);
            }
            if (rightHandAnchor != null && rightHandAnchor.gameObject.activeSelf != showStylizedHands)
            {
                rightHandAnchor.gameObject.SetActive(showStylizedHands);
            }
        }
    }
}
