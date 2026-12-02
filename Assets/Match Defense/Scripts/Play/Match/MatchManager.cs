using UnityEngine;
using UnityEngine.UIElements;
using System;
using System.Collections;
using System.Collections.Generic;
using MatchDefense.Defense;

namespace MatchDefense.Match
{
    [Serializable]
    public class MatchUnitData
    {
        public string unitId;
        public GameObject unitPrefab;
        public Sprite thumbnailSprite;
        public ItemVisual itemVisual;
        public float spawnWeight = 1f;
        public int maxCharge = 3;
        public Color sliderColor = Color.yellow;
        public bool isUnlocked = true;
        public int unitLevel = 1;
        public float bonusDamage = 0f;
        public float cooldownMultiplier = 1f;
    }

    public class MatchManager : MonoBehaviour
    {
        [Header("<color=yellow>References</color>")]
        [SerializeField] private PanelRenderer panelRenderer;
        [SerializeField] private Camera mainCamera;
        [SerializeField] private GameManager gameManager;

        [Header("<color=yellow>Store System</color>")]
        [SerializeField] private LayerMask boardLayer;
        [SerializeField] private Color spawnableColor = Color.green;
        [SerializeField] private Color unspawnableColor = Color.red;

        public static MatchManager Instance { get; private set; }

        public event Action<int, int> OnMatchSucceeded;
        public event Action<Unit> OnUnitPlaced;
        public event Action OnPlayWaveButtonPressed;

        public Func<bool> InterceptWaveStart;

        private int uiVersion = -1;
        private MatchUnitData[] activeUnitDatas;
        private MatchBoard boardWidget;
        private StoreBoard storeWidget;

        private void Awake()
        {
            if (Instance == null) Instance = this;
            else Destroy(gameObject);

            if (mainCamera == null) mainCamera = Camera.main;
            updateTurnShakeAction = UpdateTurnShake;
        }

        private void OnEnable()
        {
            if (panelRenderer != null)
                panelRenderer.RegisterUIReloadCallback(OnUIReload);
        }

        private void OnDisable()
        {
            if (panelRenderer != null)
                panelRenderer.UnregisterUIReloadCallback(OnUIReload);

            StopTurnWarningShake();

            if (IsDraggingUnit)
                HandleEndDrag(false);
        }

        private void OnUIReload(PanelRenderer panel, VisualElement rootElement, int version)
        {
            if (version == uiVersion) return;
            uiVersion = version;
            turnShakeTask = null;

            InitPlayButton(rootElement);
            InitTurnCount(rootElement);

            activeUnitDatas = ProgramManager.Instance != null
                ? ProgramManager.Instance.BuildPlaySceneUnitDatas()
                : null;

            boardWidget = rootElement.Q<MatchBoard>();
            storeWidget = rootElement.Q<StoreBoard>();
            boardWidget?.Initialize(this, activeUnitDatas, TriggerHapticAndSound, OnItemMatched, CanDragMatchBoard, PlayTurnWarningShake, ConsumeTurn);
            storeWidget?.Initialize(this, activeUnitDatas, HandleBeginDrag, HandleDrag, HandleEndDrag);
        }

        private void Start() => StartCoroutine(StartRoutine());

        private IEnumerator StartRoutine()
        {
            if (ProgramManager.Instance != null)
            {
                ProgramManager.Instance.FadeScreen(off: true, duration: 0f);
                for (float t = 0f; t < 0.35f; t += Time.unscaledDeltaTime)
                    yield return null;
                ProgramManager.Instance.FadeScreen(off: false, duration: 0.6f);
            }
        }

        private void OnDestroy()
        {
            speedTier = 0;
            GameManager.Instance?.SetSpeedTier(0);
        }

        #region [Match] Core & Tutorial Helpers
        public void SetMatchActive(bool isActive) => boardWidget?.SetMatchActive(isActive);

        public void SetupTutorialLShapeBoard(int targetUnitIndex = 0)
        {
            boardWidget?.SetupTutorialLShapeMatch(targetUnitIndex, lockOtherMoves: true);
        }

        public void ClearTutorialBoardLock()
        {
            boardWidget?.ClearTutorialMoveLock();
        }

        public void EnsureTutorialUnitAvailable(int slotIndex = 0)
        {
            storeWidget?.EnsureAtLeastOneUnit(slotIndex);
        }

        private void OnItemMatched(int unitIndex, int matchCount)
        {
            storeWidget?.AddCharge(unitIndex, matchCount);
            ProgramManager.Instance?.AddQuestProgress(QuestType.MatchCount, 1);
            OnMatchSucceeded?.Invoke(unitIndex, matchCount);
        }
        #endregion

        #region [Match] Play
        private Toggle playButton;
        private Toggle doubleBtn;
        private Label doubleOnLabel;
        private Toggle autoToggle;

        private bool isWavePlaying;
        private bool isAutoWave;
        private int speedTier;
        private Coroutine playUiCoroutine;

        private Func<bool> autoContinueCheck;
        private Action wavesCompletedCallback;

        private void InitPlayButton(VisualElement rootElement)
        {
            autoContinueCheck ??= () => isAutoWave;
            wavesCompletedCallback ??= OnWavesCompleted;

            playButton = rootElement.Q<Toggle>("play-btn");
            doubleBtn = rootElement.Q<Toggle>("double-btn");
            doubleOnLabel = rootElement.Q<Label>("double-on-txt");
            autoToggle = rootElement.Q<Toggle>("auto-toggle");

            playButton?.RegisterValueChangedCallback(OnPlayButtonToggled);
            doubleBtn?.RegisterValueChangedCallback(OnDoubleButtonToggled);
            autoToggle?.RegisterValueChangedCallback(OnAutoToggleChanged);

            if (autoToggle != null) isAutoWave = autoToggle.value;
            speedTier = 0;

            SyncWaveButtonState();
            UpdateSpeedButtonVisual();
            ApplyGameSpeed();
        }

        public void OnPlayButtonToggled(ChangeEvent<bool> evt)
        {
            if (evt.newValue)
            {
                if (isWavePlaying) return;

                OnPlayWaveButtonPressed?.Invoke();

                if (InterceptWaveStart != null && InterceptWaveStart.Invoke())
                {
                    playButton?.SetValueWithoutNotify(false);
                    return;
                }

                if (playUiCoroutine != null) StopCoroutine(playUiCoroutine);
                playUiCoroutine = StartCoroutine(PlayRoutine());
            }
            else
            {
                playButton.SetValueWithoutNotify(true);
            }
        }

        private void OnDoubleButtonToggled(ChangeEvent<bool> evt)
        {
            speedTier = (speedTier + 1) % 3;
            UpdateSpeedButtonVisual();
            ApplyGameSpeed();
        }

        private void UpdateSpeedButtonVisual()
        {
            if (doubleBtn != null)
                doubleBtn.SetValueWithoutNotify(speedTier > 0);

            if (doubleOnLabel != null)
                doubleOnLabel.text = speedTier == 2 ? "X4" : "X2";
        }

        private void OnAutoToggleChanged(ChangeEvent<bool> evt) => isAutoWave = evt.newValue;

        private void ApplyGameSpeed() => GameManager.Instance?.SetSpeedTier(isWavePlaying ? speedTier : 0);

        private void SyncWaveButtonState()
        {
            playButton?.EnableInClassList("hide", isWavePlaying);
            playButton?.SetValueWithoutNotify(isWavePlaying);
            doubleBtn?.EnableInClassList("hide", !isWavePlaying);
        }

        private IEnumerator PlayRoutine()
        {
            if (gameManager == null) gameManager = GameManager.Instance;
            if (gameManager == null)
            {
                playButton?.SetValueWithoutNotify(false);
                playUiCoroutine = null;
                yield break;
            }

            isWavePlaying = true;
            ApplyGameSpeed();

            playButton?.AddToClassList("hide");
            gameManager.StartWave(autoContinueCheck, wavesCompletedCallback);

            for (float t = 0f; t < 0.3f; t += Time.unscaledDeltaTime)
                yield return null;

            doubleBtn?.RemoveFromClassList("hide");
            playUiCoroutine = null;
        }

        private void OnWavesCompleted()
        {
            if (playUiCoroutine != null) StopCoroutine(playUiCoroutine);
            playUiCoroutine = StartCoroutine(EndWaveRoutine());
        }

        private IEnumerator EndWaveRoutine()
        {
            isWavePlaying = false;
            ApplyGameSpeed();

            doubleBtn?.AddToClassList("hide");
            for (float t = 0f; t < 0.3f; t += Time.unscaledDeltaTime)
                yield return null;

            playButton?.SetValueWithoutNotify(false);
            playButton?.RemoveFromClassList("hide");
            playUiCoroutine = null;
        }
        #endregion

        #region [Match] Turn
        private const float TurnShakeDuration = 0.5f;
        private const float TurnShakeStrength = 6f;

        private int currentTurn = 5;
        private VisualElement turnCountRect;
        private TextElement turnCountText;
        private IVisualElementScheduledItem turnShakeTask;
        private Action updateTurnShakeAction;
        private float turnShakeElapsed;

        public int CurrentTurn => currentTurn;

        private void InitTurnCount(VisualElement rootElement)
        {
            turnCountRect = rootElement.Q<VisualElement>("turn-count-rect");
            turnCountText = turnCountRect?.Q<TextElement>("turn-count");
            UpdateTurnUI();
            StopTurnWarningShake();
        }

        public void SetTurn(int turn) { currentTurn = Mathf.Max(0, turn); UpdateTurnUI(); }
        public void AddTurn(int amount) { currentTurn = Mathf.Max(0, currentTurn + amount); UpdateTurnUI(); }
        public void ResetTurn(int turn = 5) { currentTurn = Mathf.Max(0, turn); UpdateTurnUI(); }

        private bool CanDragMatchBoard() => currentTurn > 0;

        private void ConsumeTurn()
        {
            if (currentTurn <= 0) return;
            currentTurn--;
            UpdateTurnUI();
        }

        private void UpdateTurnUI()
        {
            if (turnCountText != null) turnCountText.text = $"{currentTurn}";
        }

        private void PlayTurnWarningShake()
        {
            if (turnCountText == null) return;
            turnShakeElapsed = 0f;
            if (turnShakeTask == null)
                turnShakeTask = turnCountText.schedule.Execute(updateTurnShakeAction).Every(16);
            else
                turnShakeTask.Resume();
        }

        private void StopTurnWarningShake()
        {
            turnShakeTask?.Pause();
            if (turnCountText != null)
                turnCountText.style.translate = new Translate(0f, 0f);
        }

        private void UpdateTurnShake()
        {
            if (turnCountText == null) { turnShakeTask?.Pause(); return; }

            turnShakeElapsed += Time.unscaledDeltaTime;
            float t = turnShakeElapsed / TurnShakeDuration;
            if (t >= 1f)
            {
                turnCountText.style.translate = new Translate(0f, 0f);
                turnShakeTask?.Pause();
                return;
            }

            float offsetX = Mathf.Sin(t * Mathf.PI * 6f) * (1f - t) * TurnShakeStrength;
            turnCountText.style.translate = new Translate(offsetX, 0f);
        }
        #endregion

        #region [Match] Sound & Haptics
        private void TriggerHapticAndSound(float delayTime, int matchCount)
        {
            SoundManager.Instance?.PlayMatchComboSFX(matchCount);
            StartCoroutine(DelayedHapticRoutine(delayTime));
        }

        public List<UnplacedUnitBonusEntry> GetUnplacedChargedUnits()
        {
            return storeWidget != null
                ? storeWidget.GetUnplacedUnitsSnapshot()
                : new List<UnplacedUnitBonusEntry>();
        }

        private IEnumerator DelayedHapticRoutine(float delayTime)
        {
            for (float elapsed = 0f; elapsed < delayTime; elapsed += Time.unscaledDeltaTime)
                yield return null;

            MatchDefense.UI.CoinFlyEffect.TriggerLightHaptic(22);
        }
        #endregion

        #region [Store] Unit Spawn
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly Plane GroundPlane = new Plane(Vector3.up, Vector3.zero);

        public static bool IsDraggingUnit { get; private set; }
        public readonly List<Unit> SpawnedUnits = new();

        private MatchUnitData currentDragUnitData;
        private GameObject currentDragPrefab;
        private GameObject previewInstance;
        private GameObject previewRangeIndicator;
        private MaterialPropertyBlock previewMpb;
        private readonly List<(Renderer renderer, int matIndex, Color baseColor)> previewTargets = new();
        private UnitBoard activeBoard;
        private Collider lastHitCollider;
        private UnitBoard lastHitBoard;
        private bool canSpawn;
        private bool hasLastPreviewState;
        private bool lastPreviewValid;
        private Vector3 spawnPos;

        [Header("<color=yellow>Mobile Drag UX</color>")]
        [SerializeField] [Range(0f, 0.18f)] private float dragFingerOffsetScreenRatio = 0.05f;
        [SerializeField] private float dragGhostSize = 116f;

        private VisualElement dragGhostElement;
        private Vector2Int lastHoveredCell = new Vector2Int(-999, -999);
        private float currentDragRange = 2f;

        public void ResetStore() => storeWidget?.ResetAllSlots();

        public void AddSpawnedUnit(Unit unit)
        {
            if (unit != null && !SpawnedUnits.Contains(unit))
                SpawnedUnits.Add(unit);
        }

        public void RemoveSpawnedUnit(Unit unit) => SpawnedUnits.Remove(unit);

        private void HandleBeginDrag(MatchUnitData unitData)
        {
            if (unitData == null || unitData.unitPrefab == null || !unitData.isUnlocked) return;

            currentDragUnitData = unitData;
            currentDragPrefab = unitData.unitPrefab;
            IsDraggingUnit = true;
            lastHoveredCell = new Vector2Int(-999, -999);

            // Crisp peel-off haptic + light pickup sound so player immediately feels unit lift off slot
            MatchDefense.UI.CoinFlyEffect.TriggerLightHaptic(24);
            SoundManager.Instance?.PlaySFX(SfxType.TabSwitch, pitch: 1.18f, volumeMultiplier: 0.75f);

            Unit unitComp = currentDragPrefab.GetComponent<Unit>();
            currentDragRange = unitComp != null ? unitComp.range : 2f;

            if (UnitBoard.Instance != null)
            {
                UnitBoard.Instance.ToggleGridVisibility(true);
                UnitBoard.Instance.SetHoverRange(currentDragRange);
            }

            previewInstance = Instantiate(currentDragPrefab);
            Unit previewUnit = previewInstance.GetComponent<Unit>();
            if (previewUnit != null) previewUnit.enabled = false;

            CachePreviewVisuals();
            previewInstance.SetActive(false);

            ShowDragGhost(unitData);
        }

        private void HandleDrag(Vector2 screenPos)
        {
            if (currentDragPrefab == null || mainCamera == null) return;

            // Offset aim point above the user's thumb so the unit & attack range are never hidden under the finger
            float offsetPx = Screen.height * dragFingerOffsetScreenRatio;
            Vector2 aimScreenPos = new Vector2(screenPos.x, Mathf.Min(Screen.height - 2f, screenPos.y + offsetPx));

            Ray ray = mainCamera.ScreenPointToRay(aimScreenPos);
            Vector3 targetPos = Vector3.zero;
            canSpawn = false;
            bool isOverBoard = false;

            if (Physics.Raycast(ray, out RaycastHit hit, 100f, boardLayer))
            {
                isOverBoard = true;
                if (hit.collider != lastHitCollider)
                {
                    lastHitCollider = hit.collider;
                    lastHitBoard = hit.collider.GetComponent<UnitBoard>();
                }

                if (lastHitBoard != null)
                {
                    activeBoard = lastHitBoard;
                    lastHitBoard.UpdateHover(hit.textureCoord);

                    if (lastHitBoard.IsValidSpawnPosition(hit.textureCoord, out Vector3 snappedPos))
                    {
                        targetPos = snappedPos;
                        spawnPos = snappedPos;
                        Vector2Int targetCell = lastHitBoard.WorldToCell(snappedPos);
                        bool isOccupied = false;

                        for (int i = 0; i < SpawnedUnits.Count; i++)
                        {
                            Unit existingUnit = SpawnedUnits[i];
                            if (existingUnit != null && existingUnit.IsAlive && existingUnit.gameObject != previewInstance && existingUnit.GridPos == targetCell)
                            {
                                isOccupied = true;
                                break;
                            }
                        }

                        canSpawn = !isOccupied;

                        if (targetCell != lastHoveredCell)
                        {
                            lastHoveredCell = targetCell;
                            MatchDefense.UI.CoinFlyEffect.TriggerLightHaptic(8);
                        }
                    }
                    else
                    {
                        targetPos = hit.point;
                        lastHoveredCell = new Vector2Int(-999, -999);
                    }

                    lastHitBoard.SetBorderColor(canSpawn ? spawnableColor : unspawnableColor);
                }
            }
            else
            {
                if (activeBoard != null)
                {
                    activeBoard.ClearHover();
                    activeBoard = null;
                }
                lastHoveredCell = new Vector2Int(-999, -999);

                if (GroundPlane.Raycast(ray, out float enter))
                    targetPos = ray.GetPoint(enter);
            }

            UpdateDragGhostPosition(aimScreenPos, showGhost: !isOverBoard);

            if (previewInstance != null)
            {
                if (isOverBoard)
                {
                    if (!previewInstance.activeSelf)
                        previewInstance.SetActive(true);
                    previewInstance.transform.position = targetPos;
                    UpdatePreviewColor(canSpawn);
                }
                else
                {
                    if (previewInstance.activeSelf)
                        previewInstance.SetActive(false);
                }
            }
        }

        private bool HandleEndDrag(bool confirmSpawn)
        {
            if (currentDragPrefab == null) return false;

            IsDraggingUnit = false;

            if (UnitBoard.Instance != null)
                UnitBoard.Instance.ToggleGridVisibility(false);

            if (activeBoard != null)
            {
                activeBoard.ClearHover();
                activeBoard = null;
            }

            bool spawned = false;
            if (confirmSpawn && canSpawn)
            {
                GameObject instance = Instantiate(currentDragPrefab, spawnPos, Quaternion.identity);
                Unit unitComp = instance.GetComponent<Unit>();
                if (unitComp != null && currentDragUnitData != null)
                {
                    unitComp.ApplyUpgradeStats(
                        currentDragUnitData.unitLevel,
                        currentDragUnitData.bonusDamage,
                        currentDragUnitData.cooldownMultiplier);
                }
                spawned = true;
                SoundManager.Instance?.PlaySFX(SfxType.UnitPlace);
                ProgramManager.Instance?.AddQuestProgress(QuestType.PlaceUnit, 1);
                OnUnitPlaced?.Invoke(unitComp);
            }

            HideDragGhost();

            if (previewInstance != null) Destroy(previewInstance);
            previewInstance = null;
            previewRangeIndicator = null;
            previewTargets.Clear();
            lastHitCollider = null;
            lastHitBoard = null;
            hasLastPreviewState = false;
            canSpawn = false;
            currentDragPrefab = null;
            currentDragUnitData = null;

            return spawned;
        }

        private void ShowDragGhost(MatchUnitData unitData)
        {
            HideDragGhost();
            if (storeWidget == null || storeWidget.panel == null || unitData == null) return;

            VisualElement root = storeWidget.panel.visualTree;
            if (root == null) return;

            Sprite sp = unitData.thumbnailSprite != null
                ? unitData.thumbnailSprite
                : unitData.itemVisual.defaultSprite;

            dragGhostElement = new VisualElement { name = "unit-drag-ghost", pickingMode = PickingMode.Ignore };
            dragGhostElement.style.position = Position.Absolute;
            dragGhostElement.style.width = dragGhostSize;
            dragGhostElement.style.height = dragGhostSize;
            dragGhostElement.style.borderTopLeftRadius = dragGhostElement.style.borderTopRightRadius =
                dragGhostElement.style.borderBottomLeftRadius = dragGhostElement.style.borderBottomRightRadius = dragGhostSize * 0.5f;
            dragGhostElement.style.backgroundColor = new Color(0.24f, 0.13f, 0.06f, 0.90f);
            dragGhostElement.style.borderTopWidth = dragGhostElement.style.borderBottomWidth =
                dragGhostElement.style.borderLeftWidth = dragGhostElement.style.borderRightWidth = 5f;
            Color rim = new Color(1f, 0.84f, 0.34f, 0.96f);
            dragGhostElement.style.borderTopColor = dragGhostElement.style.borderBottomColor =
                dragGhostElement.style.borderLeftColor = dragGhostElement.style.borderRightColor = rim;
            dragGhostElement.style.justifyContent = Justify.Center;
            dragGhostElement.style.alignItems = Align.Center;
            dragGhostElement.style.display = DisplayStyle.None;

            if (sp != null)
            {
                VisualElement img = new VisualElement { pickingMode = PickingMode.Ignore };
                img.style.width = Length.Percent(78f);
                img.style.height = Length.Percent(78f);
                img.style.backgroundImage = new StyleBackground(sp);
                img.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Contain);
                img.style.backgroundRepeat = new BackgroundRepeat(Repeat.NoRepeat, Repeat.NoRepeat);
                img.style.backgroundPositionX = new BackgroundPosition(BackgroundPositionKeyword.Center);
                img.style.backgroundPositionY = new BackgroundPosition(BackgroundPositionKeyword.Center);
                dragGhostElement.Add(img);
            }

            root.Add(dragGhostElement);
        }

        private void UpdateDragGhostPosition(Vector2 aimScreenPos, bool showGhost)
        {
            if (dragGhostElement == null || dragGhostElement.panel == null) return;

            if (!showGhost)
            {
                dragGhostElement.style.display = DisplayStyle.None;
                return;
            }

            Vector2 panelPos = RuntimePanelUtils.ScreenToPanel(
                dragGhostElement.panel,
                new Vector2(aimScreenPos.x, Screen.height - aimScreenPos.y)
            );
            if (float.IsNaN(panelPos.x) || float.IsNaN(panelPos.y)) return;

            dragGhostElement.style.display = DisplayStyle.Flex;
            dragGhostElement.BringToFront();
            dragGhostElement.style.left = panelPos.x - dragGhostSize * 0.5f;
            dragGhostElement.style.top = panelPos.y - dragGhostSize * 0.5f;
        }

        private void HideDragGhost()
        {
            if (dragGhostElement != null)
            {
                dragGhostElement.RemoveFromHierarchy();
                dragGhostElement = null;
            }
        }

        private void CachePreviewVisuals()
        {
            previewRangeIndicator = null;
            previewTargets.Clear();
            hasLastPreviewState = false;

            if (previewInstance == null) return;

            foreach (Transform child in previewInstance.transform)
            {
                if (child.localScale.y <= 0.5f)
                {
                    previewRangeIndicator = child.gameObject;
                    break;
                }
            }

            Renderer[] renderers = previewInstance.GetComponentsInChildren<Renderer>();
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (previewRangeIndicator != null && r.gameObject == previewRangeIndicator) continue;

                Material[] sharedMats = r.sharedMaterials;
                for (int j = 0; j < sharedMats.Length; j++)
                {
                    Material mat = sharedMats[j];
                    if (mat != null && mat.HasProperty(BaseColorId))
                        previewTargets.Add((r, j, mat.GetColor(BaseColorId)));
                }
            }
        }

        private void UpdatePreviewColor(bool isValid)
        {
            if (hasLastPreviewState && lastPreviewValid == isValid) return;
            hasLastPreviewState = true;
            lastPreviewValid = isValid;

            if (previewRangeIndicator != null)
                previewRangeIndicator.SetActive(isValid);

            previewMpb ??= new MaterialPropertyBlock();
            for (int i = 0; i < previewTargets.Count; i++)
            {
                var (r, matIndex, baseColor) = previewTargets[i];
                if (r == null) continue;

                Color c = baseColor;
                c.a = isValid ? 1f : 0.4f;
                if (!isValid) c.r = Mathf.Min(c.r + 0.3f, 1f);

                r.GetPropertyBlock(previewMpb, matIndex);
                previewMpb.SetColor(BaseColorId, c);
                r.SetPropertyBlock(previewMpb, matIndex);
            }
        }
        #endregion
    }
}
