using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using DG.Tweening;
using MatchDefense.Defense;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace MatchDefense
{
    [ExecuteAlways]
    [RequireComponent(typeof(Camera))]
    public class CameraController : MonoBehaviour
    {
        [Header("<color=yellow>Target Field & UI Safe Area</color>")]
        [SerializeField] private Renderer targetBoard;
        [SerializeField] [Range(0.35f, 1.5f)] private float distanceMultiplier = 0.72f;
        [SerializeField] private float extraPadding = 0.2f;
        [SerializeField] [Range(0f, 0.35f)] private float topUiRatio = 0.085f;
        [SerializeField] [Range(0f, 0.75f)] private float bottomUiRatio = 0.58f;
        [SerializeField] [Range(0f, 0.2f)] private float horizontalMargin = 0.04f;

        [Header("<color=yellow>Orbit Rotation</color>")]
        [SerializeField] private float orbitYawSensitivity = 160f;
        [SerializeField] private float orbitPitchSensitivity = 90f;
        [SerializeField] private float minPitch = 28f;
        [SerializeField] private float maxPitch = 80f;

        [Header("<color=yellow>Zoom Spring Arm</color>")]
        [SerializeField] [Range(0.2f, 0.9f)] private float minZoomRatio = 0.35f;
        [SerializeField] private float wheelZoomStep = 0.14f;
        [SerializeField] private float pinchZoomSensitivity = 1.6f;

        [Header("<color=yellow>Pan & Smoothing</color>")]
        [SerializeField] private Vector2 panLimitX = new Vector2(-5f, 5f);
        [SerializeField] private Vector2 panLimitZ = new Vector2(-5f, 5f);
        [SerializeField] private float maxZoomOutPanLimit = 2.8f;
        [SerializeField] private bool previewInEditMode = true;
        [SerializeField] private float panSensitivity = 1.1f;
        [SerializeField] private float smoothTime = 0.09f;

        private Camera _cam;
        private int _lastWidth;
        private int _lastHeight;

        private Vector3 _originPivot;
        private float _originYaw;
        private float _originPitch;
        private float _originDistance;

        private Vector3 _targetPivot;
        private float _targetYaw;
        private float _targetPitch;
        private float _targetDistance;

        private Vector3 _currentPivot;
        private float _currentYaw;
        private float _currentPitch;
        private float _currentDistance;

        private Vector3 _pivotVel;
        private float _yawVel;
        private float _pitchVel;
        private float _distVel;

        private bool _touchStartedOnField;
        private bool _mouseStartedOnField;
        private float _minDistance;
        private float _maxDistance;

        private float MinScreenDim => Mathf.Max(1f, Mathf.Min(Screen.width, Screen.height));
        private bool IsZoomedIn => _targetDistance < _maxDistance - (_maxDistance * 0.03f);

        private float VerticalWindowOffsetRatio
        {
            get
            {
                float visibleHeightRatio = Mathf.Max(0.1f, 1f - topUiRatio - bottomUiRatio);
                float windowCenterY = bottomUiRatio + visibleHeightRatio * 0.5f;
                return windowCenterY - 0.5f;
            }
        }

        #region Unity Lifecycle
        private void Awake()
        {
            _cam = GetComponent<Camera>();

            // Disable legacy PlayFieldCameraFitter on the same camera so it never fights the Spring Arm
            PlayFieldCameraFitter legacyFitter = GetComponent<PlayFieldCameraFitter>();
            if (legacyFitter != null)
                legacyFitter.enabled = false;
        }

        private void Start()
        {
            FitAndInitializeSpringArm(resetUserView: true);
        }

        private void OnEnable()
        {
            if (Application.isPlaying)
                EnhancedTouchSupport.Enable();
            else if (previewInEditMode)
                FitAndInitializeSpringArm(resetUserView: true);
        }

        private void OnDisable()
        {
            if (Application.isPlaying)
                EnhancedTouchSupport.Disable();
        }

        private void OnValidate()
        {
            if (!Application.isPlaying && previewInEditMode && isActiveAndEnabled)
                FitAndInitializeSpringArm(resetUserView: true);
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying)
            {
                if (previewInEditMode && _cam != null && (Screen.width != _lastWidth || Screen.height != _lastHeight))
                    FitAndInitializeSpringArm(resetUserView: true);
                return;
            }

            if (Screen.width != _lastWidth || Screen.height != _lastHeight)
                FitAndInitializeSpringArm(resetUserView: false);

            if (Touch.activeTouches.Count > 0)
            {
                _mouseStartedOnField = false;
                HandleTouchInput();
            }
            else
            {
                _touchStartedOnField = false;
                HandleMouseInput();
            }

            CheckAutoRecenter();
            ApplySpringArmTransform();
        }
        #endregion

        #region Visible-Window Spring Arm Auto-Fit
        [ContextMenu("Fit Spring Arm Now")]
        public void FitAndInitializeSpringArm(bool resetUserView = true)
        {
            if (_cam == null) _cam = GetComponent<Camera>();
            if (_cam == null || Screen.width <= 0 || Screen.height <= 0) return;

            _lastWidth = Screen.width;
            _lastHeight = Screen.height;

            if (targetBoard == null && UnitBoard.Instance != null)
                targetBoard = UnitBoard.Instance.GetComponent<Renderer>();

            Vector3 euler = transform.eulerAngles;
            if (resetUserView)
            {
                _originYaw = euler.y;
                float rawPitch = euler.x > 180f ? euler.x - 360f : euler.x;
                _originPitch = Mathf.Clamp(rawPitch, minPitch, maxPitch);
            }

            float aspect = _cam.aspect > 0.01f ? _cam.aspect : (float)Screen.width / Screen.height;
            float visibleHeightRatio = Mathf.Max(0.1f, 1f - topUiRatio - bottomUiRatio);
            float visibleWidthRatio = Mathf.Max(0.1f, 1f - horizontalMargin * 2f);

            if (targetBoard != null)
            {
                Bounds b = targetBoard.bounds;
                _originPivot = b.center;

                float fieldWidth = b.size.x + extraPadding * 2f;
                float fieldDepth = b.size.z + extraPadding * 2f;

                // Account for pitch foreshortening so the board fills the unobstructed top window nicely
                float sinPitch = Mathf.Max(0.35f, Mathf.Sin(_originPitch * Mathf.Deg2Rad));
                float projectedDepth = fieldDepth * sinPitch;

                float reqFrustumHForDepth = projectedDepth / visibleHeightRatio;
                float reqFrustumHForWidth = fieldWidth / (visibleWidthRatio * aspect);
                float frustumHeight = Mathf.Max(reqFrustumHForDepth, reqFrustumHForWidth);

                float halfFovRad = _cam.fieldOfView * 0.5f * Mathf.Deg2Rad;
                _originDistance = ((frustumHeight * 0.5f) / Mathf.Tan(halfFovRad)) * Mathf.Clamp(distanceMultiplier, 0.35f, 1.5f);
            }
            else
            {
                Ray forwardRay = new Ray(transform.position, transform.forward);
                Plane groundPlane = new Plane(Vector3.up, Vector3.zero);
                if (groundPlane.Raycast(forwardRay, out float hitDist) && hitDist > 0.5f && hitDist < 200f)
                {
                    _originPivot = forwardRay.GetPoint(hitDist);
                    _originDistance = hitDist;
                }
                else
                {
                    _originDistance = 14f;
                    _originPivot = Vector3.zero;
                }
            }

            _maxDistance = Mathf.Max(4f, _originDistance);
            _minDistance = Mathf.Max(2f, _maxDistance * Mathf.Clamp(minZoomRatio, 0.2f, 0.9f));

            if (resetUserView)
            {
                _targetPivot = _currentPivot = _originPivot;
                _targetYaw = _currentYaw = _originYaw;
                _targetPitch = _currentPitch = _originPitch;
                _targetDistance = _currentDistance = _maxDistance;
                ApplySpringArmImmediate();
            }
            else
            {
                _targetDistance = Mathf.Clamp(_targetDistance, _minDistance, _maxDistance);
                _currentDistance = Mathf.Clamp(_currentDistance, _minDistance, _maxDistance);
            }
        }
        #endregion

        #region Public API
        public void ResetAndMoveZ(float targetZ, float duration)
        {
            DOTween.To(() => _targetDistance, x => _targetDistance = x, _maxDistance, duration).SetEase(Ease.OutQuad).SetUpdate(true);
            DOTween.To(() => _targetYaw, x => _targetYaw = x, _originYaw, duration).SetEase(Ease.OutQuad).SetUpdate(true);
            DOTween.To(() => _targetPitch, x => _targetPitch = x, _originPitch, duration).SetEase(Ease.OutQuad).SetUpdate(true);
            DOTween.To(() => _originPivot.z, x => _originPivot.z = x, targetZ, duration).SetEase(Ease.OutQuad).SetUpdate(true);
            DOTween.To(() => _targetPivot.x, x => _targetPivot.x = x, _originPivot.x, duration).SetEase(Ease.OutQuad).SetUpdate(true);
            DOTween.To(() => _targetPivot.y, x => _targetPivot.y = x, _originPivot.y, duration).SetEase(Ease.OutQuad).SetUpdate(true);
            DOTween.To(() => _targetPivot.z, x => _targetPivot.z = x, targetZ, duration).SetEase(Ease.OutQuad).SetUpdate(true);
        }

        public void ResetCameraImmediate()
        {
            _targetPivot = _currentPivot = _originPivot;
            _targetYaw = _currentYaw = _originYaw;
            _targetPitch = _currentPitch = _originPitch;
            _targetDistance = _currentDistance = _maxDistance;
            ApplySpringArmImmediate();
        }
        #endregion

        #region Input
        private bool IsPointInFieldArea(Vector2 screenPos, int touchId = -1)
        {
            if (Match.MatchManager.IsDraggingUnit) return false;
            if (screenPos.y < Screen.height * bottomUiRatio) return false;

            if (EventSystem.current != null)
            {
                bool overUi = touchId >= 0
                    ? EventSystem.current.IsPointerOverGameObject(touchId)
                    : EventSystem.current.IsPointerOverGameObject();
                if (overUi) return false;
            }
            return true;
        }

        private void HandleMouseInput()
        {
            if (Match.MatchManager.IsDraggingUnit || Mouse.current == null)
            {
                _mouseStartedOnField = false;
                return;
            }

            Vector2 mousePos = Mouse.current.position.ReadValue();
            bool inField = IsPointInFieldArea(mousePos);

            float scroll = Mouse.current.scroll.ReadValue().y;
            if (inField && Mathf.Abs(scroll) > 0.01f)
            {
                float factor = scroll > 0f ? (1f - wheelZoomStep) : (1f + wheelZoomStep);
                _targetDistance = Mathf.Clamp(_targetDistance * factor, _minDistance, _maxDistance);
            }

            if (Mouse.current.leftButton.wasPressedThisFrame || Mouse.current.rightButton.wasPressedThisFrame)
                _mouseStartedOnField = inField;

            if (!Mouse.current.leftButton.isPressed && !Mouse.current.rightButton.isPressed)
            {
                _mouseStartedOnField = false;
                return;
            }

            if (!_mouseStartedOnField) return;

            Vector2 normDelta = ClampNormDelta(Mouse.current.delta.ReadValue() / MinScreenDim);

            if (Mouse.current.leftButton.isPressed)
                PanPivot(normDelta);

            if (Mouse.current.rightButton.isPressed)
                OrbitPivot(normDelta);
        }

        private void HandleTouchInput()
        {
            if (Match.MatchManager.IsDraggingUnit)
            {
                _touchStartedOnField = false;
                return;
            }

            var touches = Touch.activeTouches;
            int count = touches.Count;
            if (count == 0)
            {
                _touchStartedOnField = false;
                return;
            }

            if (touches[0].phase == TouchPhase.Began)
                _touchStartedOnField = IsPointInFieldArea(touches[0].screenPosition, touches[0].touchId);

            if (count == 2 && touches[1].phase == TouchPhase.Began)
                _touchStartedOnField = IsPointInFieldArea(touches[0].screenPosition, touches[0].touchId)
                    && IsPointInFieldArea(touches[1].screenPosition, touches[1].touchId);

            if (!_touchStartedOnField) return;

            if (count == 1)
            {
                Touch t = touches[0];
                if (t.phase == TouchPhase.Moved)
                {
                    Vector2 normDelta = ClampNormDelta(t.delta / MinScreenDim);
                    PanPivot(normDelta);
                }
            }
            else if (count >= 2)
            {
                Touch t0 = touches[0];
                Touch t1 = touches[1];

                if (t0.phase == TouchPhase.Began || t1.phase == TouchPhase.Began)
                    return;

                Vector2 t0Prev = t0.screenPosition - t0.delta;
                Vector2 t1Prev = t1.screenPosition - t1.delta;

                float prevDist = Vector2.Distance(t0Prev, t1Prev);
                float currDist = Vector2.Distance(t0.screenPosition, t1.screenPosition);
                float pinchDeltaNorm = Mathf.Clamp((currDist - prevDist) / MinScreenDim, -0.25f, 0.25f);

                if (Mathf.Abs(pinchDeltaNorm) > 0.0025f)
                {
                    float zoomDelta = pinchDeltaNorm * _maxDistance * pinchZoomSensitivity;
                    _targetDistance = Mathf.Clamp(_targetDistance - zoomDelta, _minDistance, _maxDistance);
                }

                Vector2 avgDelta = (t0.delta + t1.delta) * 0.5f;
                Vector2 avgNorm = ClampNormDelta(avgDelta / MinScreenDim);
                if (avgNorm.sqrMagnitude > 0.000004f)
                {
                    OrbitPivot(avgNorm);
                }
            }
        }

        private static Vector2 ClampNormDelta(Vector2 normDelta)
        {
            return new Vector2(
                Mathf.Clamp(normDelta.x, -0.18f, 0.18f),
                Mathf.Clamp(normDelta.y, -0.18f, 0.18f)
            );
        }
        #endregion

        #region Spring Arm Projection Math
        private void PanPivot(Vector2 normDelta)
        {
            Quaternion yawRot = Quaternion.Euler(0f, _targetYaw, 0f);
            Vector3 right = yawRot * Vector3.right;
            Vector3 forward = yawRot * Vector3.forward;

            float worldScale = _targetDistance * panSensitivity;
            Vector3 move = (right * -normDelta.x + forward * -normDelta.y) * worldScale;
            _targetPivot += move;

            float minX = IsZoomedIn ? panLimitX.x : Mathf.Max(panLimitX.x, -maxZoomOutPanLimit);
            float maxX = IsZoomedIn ? panLimitX.y : Mathf.Min(panLimitX.y, maxZoomOutPanLimit);
            float minZ = IsZoomedIn ? panLimitZ.x : Mathf.Max(panLimitZ.x, -maxZoomOutPanLimit);
            float maxZ = IsZoomedIn ? panLimitZ.y : Mathf.Min(panLimitZ.y, maxZoomOutPanLimit);
            _targetPivot.x = Mathf.Clamp(_targetPivot.x, _originPivot.x + minX, _originPivot.x + maxX);
            _targetPivot.z = Mathf.Clamp(_targetPivot.z, _originPivot.z + minZ, _originPivot.z + maxZ);
            _targetPivot.y = _originPivot.y;
        }

        private void OrbitPivot(Vector2 normDelta)
        {
            _targetYaw += normDelta.x * orbitYawSensitivity;
            _targetPitch = Mathf.Clamp(_targetPitch - normDelta.y * orbitPitchSensitivity, minPitch, maxPitch);
        }

        private void CheckAutoRecenter()
        {
            if (_targetDistance >= _maxDistance - 0.05f)
            {
                _targetYaw = _originYaw;
                _targetPitch = _originPitch;
                _targetPivot.x = Mathf.Clamp(_targetPivot.x, _originPivot.x - maxZoomOutPanLimit, _originPivot.x + maxZoomOutPanLimit);
                _targetPivot.z = Mathf.Clamp(_targetPivot.z, _originPivot.z - maxZoomOutPanLimit, _originPivot.z + maxZoomOutPanLimit);
            }
        }

        private void ApplySpringArmTransform()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            if (dt <= 0f) return;

            float st = Mathf.Max(0.01f, smoothTime);
            _currentPivot = Vector3.SmoothDamp(_currentPivot, _targetPivot, ref _pivotVel, st, Mathf.Infinity, dt);
            _currentYaw = Mathf.SmoothDampAngle(_currentYaw, _targetYaw, ref _yawVel, st, Mathf.Infinity, dt);
            _currentPitch = Mathf.SmoothDampAngle(_currentPitch, _targetPitch, ref _pitchVel, st, Mathf.Infinity, dt);
            _currentDistance = Mathf.SmoothDamp(_currentDistance, _targetDistance, ref _distVel, st, Mathf.Infinity, dt);

            ApplySpringArmImmediate();
        }

        private void ApplySpringArmImmediate()
        {
            Quaternion rot = Quaternion.Euler(_currentPitch, _currentYaw, 0f);
            Vector3 forward = rot * Vector3.forward;
            Vector3 up = rot * Vector3.up;

            // Shift camera down along its local Up axis so _currentPivot ALWAYS projects
            // to the exact vertical center of the unobstructed 3D strip above the bottom UI!
            float halfFovRad = (_cam != null ? _cam.fieldOfView : 60f) * 0.5f * Mathf.Deg2Rad;
            float frustumHeight = 2f * _currentDistance * Mathf.Tan(halfFovRad);
            Vector3 uiWindowOffset = up * (-VerticalWindowOffsetRatio * frustumHeight);

            Vector3 desiredPos = _currentPivot - forward * _currentDistance + uiWindowOffset;
            transform.SetPositionAndRotation(desiredPos, rot);
        }
        #endregion
    }
}
