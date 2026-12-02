using System.Collections;
using UnityEngine;
using UnityEngine.UIElements;
using DG.Tweening;
using MatchDefense.UI;
using MatchDefense.Defense;
using MatchDefense.Tutorial;

namespace MatchDefense.Lobby
{
    public class LobbyStoreController
    {
        private const string HideClass = "hide";

        private readonly MonoBehaviour _runner;
        private readonly string _tutorialGuaranteedUnitId;
        private readonly bool _freeGachaDuringTutorial;

        private VisualElement _pageRoot;
        private Button _drawButton;
        private Label _costLabel;
        private Label _statusLabel;

        private VisualElement _resultOverlay;
        private VisualElement _anticipationBox;
        private VisualElement _flashOverlay;
        private VisualElement _resultCard;
        private VisualElement _resultGlow;
        private VisualElement _resultUnitImage;
        private Label _resultBadgeLabel;
        private Label _resultUnitNameLabel;
        private Label _resultStackLabel;
        private Button _resultCloseBtn;

        private bool _isAnimating;
        private bool _wasTutorialDraw;
        private Tween _glowRotateTween;

        // Isolated 3D 360-degree drag-to-rotate preview studio
        private GameObject _previewStageRoot;
        private Transform _previewPivot;
        private Camera _previewCamera;
        private RenderTexture _previewRT;
        private bool _isDragging3D;
        private int _drag3DPointerId = -1;
        private Vector2 _lastDrag3DPos;
        private float _previewYaw;
        private float _previewPitch = 10f;
        private Coroutine _previewSpinCoroutine;

        public LobbyStoreController(MonoBehaviour coroutineRunner, string tutorialGuaranteedUnitId, bool freeGachaDuringTutorial)
        {
            _runner = coroutineRunner;
            _tutorialGuaranteedUnitId = tutorialGuaranteedUnitId;
            _freeGachaDuringTutorial = freeGachaDuringTutorial;
        }

        public void Bind(VisualElement storePageRoot)
        {
            Unbind();
            _pageRoot = storePageRoot;
            if (_pageRoot == null) return;

            _drawButton = _pageRoot.Q<Button>("gacha-draw-btn");
            _costLabel = _pageRoot.Q<Label>("gacha-cost-label");
            _statusLabel = _pageRoot.Q<Label>("store-status-label");

            _resultOverlay = _pageRoot.Q<VisualElement>("gacha-result-overlay");
            _anticipationBox = _pageRoot.Q<VisualElement>("gacha-anticipation-box");
            _flashOverlay = _pageRoot.Q<VisualElement>("gacha-flash");
            _resultCard = _pageRoot.Q<VisualElement>("gacha-result-card");
            _resultGlow = _pageRoot.Q<VisualElement>("gacha-result-glow");
            _resultUnitImage = _pageRoot.Q<VisualElement>("gacha-result-icon");
            _resultBadgeLabel = _pageRoot.Q<Label>("gacha-result-badge");
            _resultUnitNameLabel = _pageRoot.Q<Label>("gacha-result-name");
            _resultStackLabel = _pageRoot.Q<Label>("gacha-result-stack");
            _resultCloseBtn = _pageRoot.Q<Button>("gacha-result-close-btn");

            if (_drawButton != null) _drawButton.clicked += OnDrawClicked;
            if (_resultCloseBtn != null) _resultCloseBtn.clicked += OnCloseResultClicked;

            if (_resultUnitImage != null)
            {
                _resultUnitImage.pickingMode = PickingMode.Position;
                _resultUnitImage.RegisterCallback<PointerDownEvent>(OnPreviewPointerDown);
                _resultUnitImage.RegisterCallback<PointerMoveEvent>(OnPreviewPointerMove);
                _resultUnitImage.RegisterCallback<PointerUpEvent>(OnPreviewPointerUp);
                _resultUnitImage.RegisterCallback<PointerCancelEvent>(OnPreviewPointerCancel);
            }

            if (ProgramManager.Instance != null)
                ProgramManager.Instance.OnCoinsChanged += HandleCoinsChanged;

            if (UIManager.Instance != null)
                UIManager.Instance.OnLanguageChanged += RefreshUI;

            RefreshUI();
        }

        public void Unbind()
        {
            Cleanup3DPreview();
            _glowRotateTween?.Kill();

            if (_drawButton != null) _drawButton.clicked -= OnDrawClicked;
            if (_resultCloseBtn != null) _resultCloseBtn.clicked -= OnCloseResultClicked;

            if (_resultUnitImage != null)
            {
                _resultUnitImage.UnregisterCallback<PointerDownEvent>(OnPreviewPointerDown);
                _resultUnitImage.UnregisterCallback<PointerMoveEvent>(OnPreviewPointerMove);
                _resultUnitImage.UnregisterCallback<PointerUpEvent>(OnPreviewPointerUp);
                _resultUnitImage.UnregisterCallback<PointerCancelEvent>(OnPreviewPointerCancel);
            }

            if (ProgramManager.Instance != null)
                ProgramManager.Instance.OnCoinsChanged -= HandleCoinsChanged;

            if (UIManager.Instance != null)
                UIManager.Instance.OnLanguageChanged -= RefreshUI;

            _pageRoot = null;
        }

        public void RefreshUI()
        {
            if (_pageRoot == null || ProgramManager.Instance == null) return;

            bool isTutorialGacha = IsTutorialGachaStep();
            int cost = ProgramManager.Instance.GachaCostCoins;
            bool isFree = isTutorialGacha && _freeGachaDuringTutorial;
            bool canAfford = isFree || ProgramManager.Instance.Coins >= cost;

            if (_costLabel != null)
                _costLabel.text = isFree ? GetText("store_free", "FREE") : $"{cost:N0}";

            if (_drawButton != null)
                _drawButton.SetEnabled(canAfford && !_isAnimating);

            if (_statusLabel != null)
            {
                _statusLabel.text = canAfford
                    ? GetText("store_ready_msg", "Draw a random unit!")
                    : GetText("store_not_enough_coins", "Not enough coins.");
            }
        }

        private void HandleCoinsChanged(int coins) => RefreshUI();

        private bool IsTutorialGachaStep()
        {
            return TutorialManager.Instance != null
                && TutorialManager.Instance.IsTutorialRunning
                && TutorialManager.Instance.CurrentStep != null
                && TutorialManager.Instance.CurrentStep.completionTrigger == TutorialCompletionTrigger.GachaDrawn;
        }

        private void OnDrawClicked()
        {
            if (_isAnimating || ProgramManager.Instance == null) return;

            _wasTutorialDraw = IsTutorialGachaStep();
            string guaranteedId = _wasTutorialDraw
                ? (string.IsNullOrEmpty(_tutorialGuaranteedUnitId) ? "strawberryjam" : _tutorialGuaranteedUnitId)
                : null;
            bool isFree = _wasTutorialDraw && (_freeGachaDuringTutorial || ProgramManager.Instance.Coins < ProgramManager.Instance.GachaCostCoins);

            GachaResult result = ProgramManager.Instance.DrawUnitGacha(guaranteedId, isFree);
            if (!result.success || result.unit == null)
            {
                RefreshUI();
                return;
            }

            if (_wasTutorialDraw)
                TutorialManager.Instance?.SetOverlayHiddenTemporarily(true);

            _runner.StartCoroutine(PlayGachaPresentationRoutine(result));
        }

        private IEnumerator PlayGachaPresentationRoutine(GachaResult result)
        {
            _isAnimating = true;
            RefreshUI();

            if (_resultOverlay != null)
            {
                _resultOverlay.RemoveFromClassList(HideClass);
                _resultOverlay.BringToFront();
            }

            if (_resultCard != null) _resultCard.style.display = DisplayStyle.None;
            if (_resultGlow != null) _resultGlow.style.display = DisplayStyle.None;
            if (_flashOverlay != null)
            {
                _flashOverlay.style.display = DisplayStyle.None;
                _flashOverlay.style.opacity = 0f;
            }

            if (_resultCloseBtn != null)
                _resultCloseBtn.SetEnabled(false);

            // Phase 1: Anticipation box shake
            if (_anticipationBox != null)
            {
                _anticipationBox.style.display = DisplayStyle.Flex;
                _anticipationBox.style.scale = new Scale(new Vector3(0.3f, 0.3f, 1f));
                _anticipationBox.style.rotate = new Rotate(Angle.Degrees(0f));

                SoundManager.Instance?.PlaySFX(SfxType.GachaDrumroll);

                float dur = 1.25f;
                float elapsed = 0f;
                float hapticTimer = 0f;

                while (elapsed < dur)
                {
                    elapsed += Time.unscaledDeltaTime;
                    float t = Mathf.Clamp01(elapsed / dur);
                    float scale = Mathf.Lerp(0.45f, 1.25f, t * t) + Mathf.Sin(elapsed * 42f) * (0.04f + 0.08f * t);
                    float rot = Mathf.Sin(elapsed * (28f + 35f * t)) * (8f + 16f * t);

                    if (_anticipationBox.panel != null)
                    {
                        _anticipationBox.style.scale = new Scale(new Vector3(scale, scale, 1f));
                        _anticipationBox.style.rotate = new Rotate(Angle.Degrees(rot));
                    }

                    hapticTimer += Time.unscaledDeltaTime;
                    if (hapticTimer >= Mathf.Lerp(0.18f, 0.07f, t))
                    {
                        hapticTimer = 0f;
                        CoinFlyEffect.TriggerLightHaptic(15);
                    }

                    yield return null;
                }

                _anticipationBox.style.display = DisplayStyle.None;
            }

            // Phase 2: Reveal flash
            SoundManager.Instance?.PlaySFX(SfxType.GachaReveal);
            CoinFlyEffect.TriggerLightHaptic(35);

            if (_flashOverlay != null)
            {
                _flashOverlay.style.display = DisplayStyle.Flex;
                _flashOverlay.style.opacity = 1f;
                DOVirtual.Float(1f, 0f, 0.38f, a =>
                {
                    if (_flashOverlay != null && _flashOverlay.panel != null)
                        _flashOverlay.style.opacity = a;
                }).SetEase(Ease.OutQuad).SetUpdate(true).OnComplete(() =>
                {
                    if (_flashOverlay != null) _flashOverlay.style.display = DisplayStyle.None;
                });
            }

            // Phase 3: Show 3D 360-degree rotatable unit preview (fallback to 2D sprite if no prefab)
            bool has3D = Setup3DPreview(result.unit);
            if (!has3D && _resultUnitImage != null)
            {
                Sprite sp = result.unit.thumbnailSprite != null
                    ? result.unit.thumbnailSprite
                    : result.unit.itemVisual.defaultSprite;
                _resultUnitImage.style.backgroundImage = sp != null ? new StyleBackground(sp) : StyleKeyword.None;
            }

            if (_resultBadgeLabel != null)
            {
                _resultBadgeLabel.text = result.isNewUnit
                    ? GetText("store_new_unit_badge", "NEW UNIT!")
                    : GetText("store_duplicate_badge", "DUPLICATE! +1");
                _resultBadgeLabel.EnableInClassList("badge--new", result.isNewUnit);
                _resultBadgeLabel.EnableInClassList("badge--dup", !result.isNewUnit);
            }

            if (_resultUnitNameLabel != null)
                _resultUnitNameLabel.text = GetText(result.unit.nameLocalizationKey, result.unit.unitId);

            if (_resultStackLabel != null)
            {
                string unitDesc = !string.IsNullOrEmpty(result.unit.descLocalizationKey)
                    ? GetText(result.unit.descLocalizationKey, string.Empty)
                    : string.Empty;

                if (result.isNewUnit)
                {
                    _resultStackLabel.text = unitDesc;
                }
                else
                {
                    string stackInfo = $"Lv.{result.currentLevel}  ({result.currentStack} / {result.requiredStackForUpgrade})";
                    _resultStackLabel.text = string.IsNullOrEmpty(unitDesc) ? stackInfo : $"{unitDesc}\n{stackInfo}";
                }
            }

            if (_resultGlow != null)
            {
                _resultGlow.style.display = DisplayStyle.Flex;
                _glowRotateTween?.Kill();
                _glowRotateTween = DOVirtual.Float(0f, 360f, 7f, deg =>
                {
                    if (_resultGlow != null && _resultGlow.panel != null)
                        _resultGlow.style.rotate = new Rotate(Angle.Degrees(deg));
                }).SetEase(Ease.Linear).SetLoops(-1).SetUpdate(true);
            }

            if (_resultCard != null)
            {
                _resultCard.style.display = DisplayStyle.Flex;
                _resultCard.style.scale = new Scale(new Vector3(0.25f, 0.25f, 1f));
                DOVirtual.Float(0.25f, 1.0f, 0.36f, s =>
                {
                    if (_resultCard != null && _resultCard.panel != null)
                        _resultCard.style.scale = new Scale(new Vector3(s, s, 1f));
                }).SetEase(Ease.OutBack).SetUpdate(true);
            }

            yield return new WaitForSecondsRealtime(0.4f);

            if (_resultCloseBtn != null)
                _resultCloseBtn.SetEnabled(true);

            _isAnimating = false;
            RefreshUI();
        }

        private void OnCloseResultClicked()
        {
            SoundManager.Instance?.PlaySFX(SfxType.ButtonClick);
            Cleanup3DPreview();
            _glowRotateTween?.Kill();
            _resultOverlay?.AddToClassList(HideClass);

            if (_wasTutorialDraw)
            {
                _wasTutorialDraw = false;
                TutorialManager.Instance?.SetOverlayHiddenTemporarily(false);
                TutorialManager.Instance?.NotifyGachaDrawn();
            }
        }

        #region Unit Model Preview
        private bool Setup3DPreview(UnitCatalogEntry entry)
        {
            Cleanup3DPreview();
            if (entry == null || _resultUnitImage == null) return false;

            GameObject modelPrefab = entry.unitPrefab;
            if (modelPrefab == null) return false;

            _previewRT = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32);
            _previewRT.antiAliasing = 2;
            _previewRT.Create();

            _previewStageRoot = new GameObject("[Gacha3DPreviewStudio]");
            _previewStageRoot.SetActive(false);
            _previewStageRoot.transform.position = new Vector3(0f, -500f, 0f);

            GameObject pivotObj = new GameObject("Pivot");
            pivotObj.transform.SetParent(_previewStageRoot.transform, false);
            _previewPivot = pivotObj.transform;

            GameObject model = Object.Instantiate(modelPrefab, _previewPivot);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;

            // Disable gameplay scripts & colliders BEFORE activating so Unit.Awake/Start never execute
            MonoBehaviour[] scripts = model.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < scripts.Length; i++)
            {
                if (scripts[i] != null) scripts[i].enabled = false;
            }
            Collider[] cols = model.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null) cols[i].enabled = false;
            }
            Rigidbody[] rbs = model.GetComponentsInChildren<Rigidbody>(true);
            for (int i = 0; i < rbs.Length; i++)
            {
                if (rbs[i] != null)
                {
                    rbs[i].isKinematic = true;
                    rbs[i].useGravity = false;
                }
            }

            // Activate studio so mesh matrices are ready
            _previewStageRoot.SetActive(true);

            // Compute mesh bounds in _previewPivot local space and account for foot-pivot VAT models
            Bounds localBounds = CalculateMeshLocalBounds(model, _previewPivot);
            float yCenterOffset = Mathf.Max(0.85f, localBounds.center.y);
            model.transform.localPosition = new Vector3(-localBounds.center.x, -yCenterOffset, -localBounds.center.z);

            float radius = Mathf.Max(1.15f, localBounds.extents.magnitude);
            float fov = 34f;
            float halfFovRad = fov * 0.5f * Mathf.Deg2Rad;
            float fitDistance = Mathf.Max(5.4f, (radius / Mathf.Sin(halfFovRad)) * 1.55f);

            GameObject camObj = new GameObject("PreviewCamera");
            camObj.transform.SetParent(_previewStageRoot.transform, false);
            camObj.transform.localPosition = new Vector3(0f, radius * 0.25f, -fitDistance);
            camObj.transform.LookAt(_previewPivot.position);

            _previewCamera = camObj.AddComponent<Camera>();
            _previewCamera.clearFlags = CameraClearFlags.SolidColor;
            _previewCamera.backgroundColor = new Color(0.22f, 0.12f, 0.06f, 1f);
            _previewCamera.fieldOfView = fov;
            _previewCamera.nearClipPlane = Mathf.Max(0.05f, fitDistance * 0.05f);
            _previewCamera.farClipPlane = Mathf.Max(80f, fitDistance * 6f);
            _previewCamera.cullingMask = ~0;
            _previewCamera.targetTexture = _previewRT;

            GameObject keyLightObj = new GameObject("PreviewKeyLight");
            keyLightObj.transform.SetParent(_previewStageRoot.transform, false);
            keyLightObj.transform.rotation = Quaternion.Euler(35f, -35f, 0f);
            Light keyLight = keyLightObj.AddComponent<Light>();
            keyLight.type = LightType.Directional;
            keyLight.intensity = 1.35f;
            keyLight.color = new Color(1f, 0.96f, 0.90f, 1f);

            GameObject fillLightObj = new GameObject("PreviewFillLight");
            fillLightObj.transform.SetParent(_previewStageRoot.transform, false);
            fillLightObj.transform.rotation = Quaternion.Euler(-15f, 145f, 0f);
            Light fillLight = fillLightObj.AddComponent<Light>();
            fillLight.type = LightType.Directional;
            fillLight.intensity = 0.55f;
            fillLight.color = new Color(0.86f, 0.92f, 1f, 1f);

            _previewYaw = 180f;
            _previewPitch = 10f;
            _previewPivot.localRotation = Quaternion.Euler(_previewPitch, _previewYaw, 0f);

            _previewCamera.Render();
            _resultUnitImage.style.backgroundImage = Background.FromRenderTexture(_previewRT);
            _previewSpinCoroutine = _runner.StartCoroutine(AutoSpin3DPreviewRoutine());
            return true;
        }

        private IEnumerator AutoSpin3DPreviewRoutine()
        {
            while (_previewPivot != null)
            {
                if (!_isDragging3D)
                {
                    _previewYaw += 28f * Time.unscaledDeltaTime;
                    _previewPivot.localRotation = Quaternion.Euler(_previewPitch, _previewYaw, 0f);
                }
                yield return null;
            }
        }

        private static Bounds CalculateMeshLocalBounds(GameObject go, Transform referencePivot)
        {
            bool hasBounds = false;
            Bounds result = new Bounds(Vector3.zero, Vector3.zero);
            Matrix4x4 pivotWorldToLocal = referencePivot.worldToLocalMatrix;

            MeshFilter[] meshFilters = go.GetComponentsInChildren<MeshFilter>(false);
            for (int i = 0; i < meshFilters.Length; i++)
            {
                MeshFilter mf = meshFilters[i];
                if (mf == null || mf.sharedMesh == null) continue;
                MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || !mr.enabled) continue;

                EncapsulateMeshBounds(ref result, ref hasBounds, mf.sharedMesh.bounds, pivotWorldToLocal * mf.transform.localToWorldMatrix);
            }

            SkinnedMeshRenderer[] skinnedRenderers = go.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            for (int i = 0; i < skinnedRenderers.Length; i++)
            {
                SkinnedMeshRenderer smr = skinnedRenderers[i];
                if (smr == null || !smr.enabled || smr.sharedMesh == null) continue;

                EncapsulateMeshBounds(ref result, ref hasBounds, smr.sharedMesh.bounds, pivotWorldToLocal * smr.transform.localToWorldMatrix);
            }

            return hasBounds ? result : new Bounds(Vector3.zero, Vector3.one);
        }

        private static void EncapsulateMeshBounds(ref Bounds target, ref bool hasBounds, Bounds meshBounds, Matrix4x4 toPivotMatrix)
        {
            Vector3 c = meshBounds.center;
            Vector3 e = meshBounds.extents;

            for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                Vector3 localCorner = c + new Vector3(e.x * sx, e.y * sy, e.z * sz);
                Vector3 pt = toPivotMatrix.MultiplyPoint3x4(localCorner);
                if (!hasBounds)
                {
                    target = new Bounds(pt, Vector3.zero);
                    hasBounds = true;
                }
                else
                {
                    target.Encapsulate(pt);
                }
            }
        }

        private void OnPreviewPointerDown(PointerDownEvent evt)
        {
            if (_previewPivot == null || evt.button != 0) return;
            _isDragging3D = true;
            _drag3DPointerId = evt.pointerId;
            _lastDrag3DPos = evt.position;
            _resultUnitImage?.CapturePointer(evt.pointerId);
            evt.StopPropagation();
        }

        private void OnPreviewPointerMove(PointerMoveEvent evt)
        {
            if (!_isDragging3D || evt.pointerId != _drag3DPointerId || _previewPivot == null) return;
            Vector2 delta = (Vector2)evt.position - _lastDrag3DPos;
            _lastDrag3DPos = evt.position;

            _previewYaw -= delta.x * 0.55f;
            _previewPitch = Mathf.Clamp(_previewPitch + delta.y * 0.35f, -35f, 45f);
            _previewPivot.localRotation = Quaternion.Euler(_previewPitch, _previewYaw, 0f);
            evt.StopPropagation();
        }

        private void OnPreviewPointerUp(PointerUpEvent evt)
        {
            if (!_isDragging3D || evt.pointerId != _drag3DPointerId) return;
            _isDragging3D = false;
            if (_resultUnitImage != null && _resultUnitImage.HasPointerCapture(evt.pointerId))
                _resultUnitImage.ReleasePointer(evt.pointerId);
            _drag3DPointerId = -1;
            evt.StopPropagation();
        }

        private void OnPreviewPointerCancel(PointerCancelEvent evt)
        {
            if (!_isDragging3D || evt.pointerId != _drag3DPointerId) return;
            _isDragging3D = false;
            _drag3DPointerId = -1;
        }

        private void Cleanup3DPreview()
        {
            _isDragging3D = false;
            _drag3DPointerId = -1;

            if (_previewSpinCoroutine != null && _runner != null)
            {
                _runner.StopCoroutine(_previewSpinCoroutine);
                _previewSpinCoroutine = null;
            }

            if (_resultUnitImage != null)
                _resultUnitImage.style.backgroundImage = StyleKeyword.None;

            if (_previewCamera != null)
                _previewCamera.targetTexture = null;

            if (_previewStageRoot != null)
            {
                Object.Destroy(_previewStageRoot);
                _previewStageRoot = null;
                _previewPivot = null;
                _previewCamera = null;
            }

            if (_previewRT != null)
            {
                _previewRT.Release();
                Object.Destroy(_previewRT);
                _previewRT = null;
            }
        }
        #endregion

        private static string GetText(string key, string fallback)
        {
            if (UIManager.Instance == null) return fallback;
            string t = UIManager.Instance.GetText(key);
            return string.IsNullOrEmpty(t) || t.StartsWith("#") ? fallback : t;
        }
    }
}
