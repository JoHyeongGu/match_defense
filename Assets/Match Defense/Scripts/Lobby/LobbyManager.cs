using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using DG.Tweening;
using MatchDefense.UI;
using MatchDefense.Tutorial;

namespace MatchDefense.Lobby
{
    [Serializable]
    public class LobbySubStageVisual
    {
        public Vector3 stageObjectPosition;
        public Vector3 stageObjectEulerAngles;
        public int loopState = 0;
        public string enterAnimationTrigger;
        public float enterAnimationDuration = 3.0f;
    }

    [Serializable]
    public class LobbyMainStageVisual
    {
        public GameObject stageObject;
        public Color backgroundColor = new Color(0.95f, 0.86f, 0.75f, 1f);
        public List<LobbySubStageVisual> subStages = new List<LobbySubStageVisual>();
    }

    public class LobbyManager : MonoBehaviour
    {
        [Header("<color=yellow>UI</color>")]
        [SerializeField] private PanelRenderer panelRenderer;
        [SerializeField] private VisualTreeAsset storePageUxml;
        [SerializeField] private VisualTreeAsset inventoryPageUxml;
        [SerializeField] private VisualTreeAsset questPageUxml;
        [SerializeField] private VisualTreeAsset settingsPopupUxml;

        [Header("<color=yellow>Lobby Stages</color>")]
        [SerializeField] private Camera lobbyCamera;
        [SerializeField] private List<LobbyMainStageVisual> lobbyStages = new List<LobbyMainStageVisual>();

        [Header("<color=yellow>Transition</color>")]
        [SerializeField] private float loopCrossFadeDuration = 0.35f;
        [SerializeField] private float worldSlideDistance = 22f;
        [SerializeField] private float worldSlideDuration = 0.75f;

        [Header("<color=yellow>Tutorial Gacha</color>")]
        [SerializeField] private string tutorialGuaranteedUnitId = "baguette";
        [SerializeField] private bool freeGachaDuringTutorial = true;

        [Header("<color=yellow>Exhibition Coming Soon</color>")]
        [SerializeField] private bool onlyStageOnePlayable = true;
        [SerializeField] private Sprite comingSoonLeftSprite;
        [SerializeField] private Sprite comingSoonRightSprite;

        private int uiVersion = -1;
        private VisualElement _rootElement;
        private LocalizedLabel _stageTitleLabel;
        private VisualElement _coinPill;
        private Label _coinLabel;
        private Button _playButton;
        private VisualElement _comingSoonBanner;
        private VisualElement _comingSoonLeftImg;
        private VisualElement _comingSoonRightImg;
        private VisualElement _demoToast;
        private Label _demoToastLabel;
        private Sequence _demoToastSeq;
        private Label _skipHintLabel;
        private Tween _skipHintPulseTween;
        private Button _skipButton;
        private Button _settingButton;
        private PageScroll m_PageScroll;

        private int _selectedMainStageIndex = 0;
        private int _selectedSubStageIndex = 0;
        private int _lastPreviewSubStageIndex = -1;
        private bool _isEnteringStage = false;
        private bool _isTransitioningWorld = false;
        private bool _isStageAreaDragging = false;
        private int _stageAreaPointerId = -1;
        private Coroutine _playCoroutine;

        private Transform _activeStageTransform;
        private Animator _activeStageAnimator;
        private readonly Dictionary<int, GameObject> _spawnedStageObjects = new Dictionary<int, GameObject>();
        private static readonly int LoopStateHash = Animator.StringToHash("LoopState");
        private int _currentLoopState = -1;

        private SettingsPopupController _settingsPopup;
        private LobbyStoreController _storeController;
        private LobbyInventoryController _inventoryController;
        private LobbyQuestController _questController;

        private void Awake()
        {
            Time.timeScale = 1f;
            if (lobbyCamera == null) lobbyCamera = Camera.main;

            _settingsPopup = new SettingsPopupController(isPlaySceneMode: false);
            _storeController = new LobbyStoreController(this, tutorialGuaranteedUnitId, freeGachaDuringTutorial);
            _inventoryController = new LobbyInventoryController();
            _questController = new LobbyQuestController();
        }

        private void OnEnable()
        {
            InitializeUI();
            if (ProgramManager.Instance != null)
            {
                ProgramManager.Instance.OnCoinsChanged += HandleCoinsChanged;
                ProgramManager.Instance.OnStageProgressChanged += RefreshStageSelectItems;
            }
            if (TutorialManager.Instance != null)
                TutorialManager.Instance.OnTutorialFinished += HandleLobbyTutorialFinished;
        }

        private void OnDisable()
        {
            _demoToastSeq?.Kill();
            ShowSkipHint(false);
            DestroyUI();
            if (ProgramManager.Instance != null)
            {
                ProgramManager.Instance.OnCoinsChanged -= HandleCoinsChanged;
                ProgramManager.Instance.OnStageProgressChanged -= RefreshStageSelectItems;
            }
            if (TutorialManager.Instance != null)
                TutorialManager.Instance.OnTutorialFinished -= HandleLobbyTutorialFinished;
        }

        private void Start()
        {
            StartCoroutine(StartRoutine());
        }

        private IEnumerator StartRoutine()
        {
            Time.timeScale = 1f;

            if (_rootElement != null)
                _rootElement.style.opacity = 1f;

            if (ProgramManager.Instance != null)
            {
                bool hasWorldTransition = ProgramManager.Instance.ConsumePendingWorldTransition(out int fromMain, out int toMain);
                if (hasWorldTransition)
                {
                    _selectedMainStageIndex = fromMain;
                    _selectedSubStageIndex = 0;
                    ActivateMainStageInstant(fromMain);
                }
                else
                {
                    _selectedMainStageIndex = ProgramManager.Instance.CurrentMainStageIndex;
                    _selectedSubStageIndex = ProgramManager.Instance.CurrentSubStageIndex;
                    ActivateMainStageInstant(_selectedMainStageIndex);
                }

                RefreshStageSelectItems();
                ApplyStageTransformForProgress(_selectedSubStageIndex);
                UpdatePlayButtonImmediate(_selectedSubStageIndex);

                ProgramManager.Instance.FadeScreen(off: true, duration: 0f);
                yield return new WaitForSecondsRealtime(0.25f);
                ProgramManager.Instance.FadeScreen(off: false, duration: 0.6f);

                if (hasWorldTransition)
                {
                    yield return new WaitForSecondsRealtime(0.25f);
                    yield return TransitionMainStageWorldRoutine(fromMain, toMain, targetSubStage: 0);
                }
                else
                {
                    int pendingSub = ProgramManager.Instance.ConsumePendingLobbySubStageIndex();
                    if (pendingSub >= 0 && m_PageScroll != null)
                    {
                        yield return new WaitForSecondsRealtime(0.2f);
                        m_PageScroll.GoToPage(pendingSub, animate: true);
                    }
                }

                bool runLobbyTutorial = ProgramManager.Instance.ConsumePendingLobbyTutorial();
                if (runLobbyTutorial && TutorialManager.Instance != null)
                {
                    yield return new WaitForSecondsRealtime(0.45f);
                    TutorialManager.Instance.OnTutorialFinished -= HandleLobbyTutorialFinished;
                    TutorialManager.Instance.OnTutorialFinished += HandleLobbyTutorialFinished;
                    TutorialManager.Instance.TryStartTutorial("lobby_gacha_equip");
                }
            }
            else
            {
                ActivateMainStageInstant(_selectedMainStageIndex);
                ApplyStageTransformForProgress(_selectedSubStageIndex);
            }
        }

        #region Lobby Stage Visuals & World Transition
        private LobbyMainStageVisual GetMainVisual(int mainIndex)
        {
            if (lobbyStages == null || lobbyStages.Count == 0) return null;
            return lobbyStages[Mathf.Clamp(mainIndex, 0, lobbyStages.Count - 1)];
        }

        private LobbySubStageVisual GetSubVisual(int mainIndex, int subIndex)
        {
            LobbyMainStageVisual main = GetMainVisual(mainIndex);
            if (main == null || main.subStages == null || main.subStages.Count == 0) return null;
            return main.subStages[Mathf.Clamp(subIndex, 0, main.subStages.Count - 1)];
        }

        private GameObject ResolveOrSpawnMainStageObject(int mainIndex)
        {
            if (_spawnedStageObjects.TryGetValue(mainIndex, out GameObject cached) && cached != null)
                return cached;

            LobbyMainStageVisual mainVisual = GetMainVisual(mainIndex);
            GameObject sourceObj = mainVisual?.stageObject;
            if (sourceObj == null) return null;

            GameObject instance = sourceObj.scene.IsValid()
                ? sourceObj
                : Instantiate(sourceObj);

            _spawnedStageObjects[mainIndex] = instance;
            return instance;
        }

        private void BindActiveStageObject(GameObject stageObj)
        {
            _activeStageTransform = stageObj != null ? stageObj.transform : null;
            _activeStageAnimator = stageObj != null ? stageObj.GetComponentInChildren<Animator>(true) : null;
        }

        private void ActivateMainStageInstant(int mainIndex)
        {
            if (lobbyStages != null)
            {
                for (int i = 0; i < lobbyStages.Count; i++)
                {
                    GameObject obj = lobbyStages[i]?.stageObject;
                    if (obj != null && obj.scene.IsValid())
                        obj.SetActive(i == mainIndex);
                }
            }

            foreach (var kv in _spawnedStageObjects)
            {
                if (kv.Value != null)
                    kv.Value.SetActive(kv.Key == mainIndex);
            }

            GameObject activeObj = ResolveOrSpawnMainStageObject(mainIndex);
            if (activeObj != null) activeObj.SetActive(true);
            BindActiveStageObject(activeObj);

            LobbyMainStageVisual mainVisual = GetMainVisual(mainIndex);
            if (lobbyCamera != null && mainVisual != null)
                lobbyCamera.backgroundColor = mainVisual.backgroundColor;

            MainStageConfig mainCfg = ProgramManager.Instance?.GetMainStageConfig(mainIndex);
            if (_stageTitleLabel != null && mainCfg != null && !string.IsNullOrEmpty(mainCfg.titleLocalizationKey))
                _stageTitleLabel.LocalizationKey = mainCfg.titleLocalizationKey;

            _currentLoopState = -1;
        }

        public void SwitchMainStageWorld(int targetMainIndex, int targetSubStage = 0)
        {
            if (_isTransitioningWorld || _isEnteringStage) return;
            if (ProgramManager.Instance != null && !ProgramManager.Instance.IsMainStageUnlocked(targetMainIndex)) return;
            if (targetMainIndex == _selectedMainStageIndex) return;

            StartCoroutine(TransitionMainStageWorldRoutine(_selectedMainStageIndex, targetMainIndex, targetSubStage));
        }

        private IEnumerator TransitionMainStageWorldRoutine(int fromMain, int toMain, int targetSubStage)
        {
            _isTransitioningWorld = true;
            UpdatePlayButtonImmediate(targetSubStage);

            float dir = toMain > fromMain ? 1f : -1f;
            GameObject fromObj = ResolveOrSpawnMainStageObject(fromMain);
            GameObject toObj = ResolveOrSpawnMainStageObject(toMain);
            LobbyMainStageVisual nextVisual = GetMainVisual(toMain);
            LobbySubStageVisual nextSubVisual = GetSubVisual(toMain, targetSubStage);

            Vector3 targetPos = nextSubVisual != null ? nextSubVisual.stageObjectPosition : Vector3.zero;
            Quaternion targetRot = nextSubVisual != null ? Quaternion.Euler(nextSubVisual.stageObjectEulerAngles) : Quaternion.identity;

            Sequence seq = DOTween.Sequence().SetUpdate(true);

            if (fromObj != null)
            {
                Vector3 fromPos = fromObj.transform.position;
                seq.Join(fromObj.transform.DOMoveX(fromPos.x - dir * worldSlideDistance, worldSlideDuration).SetEase(Ease.InOutCubic));
            }

            if (toObj != null && toObj != fromObj)
            {
                toObj.transform.position = new Vector3(targetPos.x + dir * worldSlideDistance, targetPos.y, targetPos.z);
                toObj.transform.rotation = targetRot;
                toObj.SetActive(true);
                seq.Join(toObj.transform.DOMoveX(targetPos.x, worldSlideDuration).SetEase(Ease.OutCubic));
            }

            if (lobbyCamera != null && nextVisual != null)
                seq.Join(lobbyCamera.DOColor(nextVisual.backgroundColor, worldSlideDuration).SetEase(Ease.InOutSine));

            yield return seq.WaitForCompletion();

            if (fromObj != null && fromObj != toObj)
                fromObj.SetActive(false);

            _selectedMainStageIndex = toMain;
            _selectedSubStageIndex = targetSubStage;
            _currentLoopState = -1;
            BindActiveStageObject(toObj);
            ProgramManager.Instance?.SelectStage(_selectedMainStageIndex, _selectedSubStageIndex);

            RefreshStageSelectItems();
            if (m_PageScroll != null)
                m_PageScroll.GoToPage(targetSubStage, animate: false);

            ApplyStageTransformForProgress(targetSubStage);
            _isTransitioningWorld = false;
            HandlePageSettled(targetSubStage);
        }
        #endregion

        #region UI
        private void InitializeUI()
        {
            if (panelRenderer != null)
                panelRenderer.RegisterUIReloadCallback(OnUIReload);
        }

        private void DestroyUI()
        {
            if (panelRenderer != null)
                panelRenderer.UnregisterUIReloadCallback(OnUIReload);

            UnbindEvents();
            CleanupPages();
            _settingsPopup?.Unbind();
            _storeController?.Unbind();
            _inventoryController?.Unbind();
            _questController?.Unbind();
        }

        private void OnUIReload(PanelRenderer panel, VisualElement rootElement, int version)
        {
            if (version == uiVersion && _rootElement != null) return;
            uiVersion = version;

            UnbindEvents();
            CleanupPages();

            _isEnteringStage = false;
            _rootElement = rootElement;
            _rootElement.style.opacity = 1f;

            _stageTitleLabel = rootElement.Q<LocalizedLabel>("stage-title");
            _coinPill = rootElement.Q<VisualElement>("coin-status");
            _coinLabel = rootElement.Q<Label>("coin-label");
            CoinFlyEffect.ApplyCoinSprite(rootElement.Q<VisualElement>("coin-icon"), rootElement.Q<VisualElement>("coin-icon")?.Q<Label>());
            _playButton = rootElement.Q<Button>("play-btn");
            _comingSoonBanner = rootElement.Q<VisualElement>("coming-soon-banner");
            _comingSoonLeftImg = rootElement.Q<VisualElement>("coming-soon-left-img");
            _comingSoonRightImg = rootElement.Q<VisualElement>("coming-soon-right-img");
            ApplyComingSoonSprites();
            _skipButton = rootElement.Q<Button>("skip-btn");
            _settingButton = rootElement.Q<Button>("setting-btn");
            m_PageScroll = rootElement.Q<PageScroll>("sub-stage-scroll");
            if (m_PageScroll != null)
                m_PageScroll.MaxAccessiblePage = onlyStageOnePlayable ? 1 : -1;

            _playButton?.RemoveFromClassList("hide");
            if (_skipButton != null)
            {
                _skipButton.SetEnabled(false);
                _skipButton.pickingMode = PickingMode.Ignore;
            }

            BindEvents();
            InitPages(rootElement);
            _settingsPopup?.Mount(rootElement, settingsPopupUxml);

            RefreshCoinUI();
            RefreshStageSelectItems();
            HandlePageSettled(_selectedSubStageIndex);
        }

        private void BindEvents()
        {
            if (_playButton != null)
                _playButton.clicked += OnPlayClicked;
            if (_skipButton != null)
                _skipButton.clicked += OnSkipClicked;
            if (_settingButton != null)
                _settingButton.clicked += OnSettingClicked;
            if (m_PageScroll != null)
            {
                m_PageScroll.OnScrollProgressChanged += HandleScrollProgress;
                m_PageScroll.OnPageSettled += HandlePageSettled;
            }
            if (_rootElement != null)
            {
                _rootElement.RegisterCallback<PointerDownEvent>(OnStageAreaPointerDown);
                _rootElement.RegisterCallback<PointerMoveEvent>(OnStageAreaPointerMove);
                _rootElement.RegisterCallback<PointerUpEvent>(OnStageAreaPointerUp);
                _rootElement.RegisterCallback<PointerCancelEvent>(OnStageAreaPointerCancel);
            }
        }

        private void UnbindEvents()
        {
            if (_playButton != null)
                _playButton.clicked -= OnPlayClicked;
            if (_skipButton != null)
                _skipButton.clicked -= OnSkipClicked;
            if (_settingButton != null)
                _settingButton.clicked -= OnSettingClicked;
            if (m_PageScroll != null)
            {
                m_PageScroll.OnScrollProgressChanged -= HandleScrollProgress;
                m_PageScroll.OnPageSettled -= HandlePageSettled;
            }
            if (_rootElement != null)
            {
                _rootElement.UnregisterCallback<PointerDownEvent>(OnStageAreaPointerDown);
                _rootElement.UnregisterCallback<PointerMoveEvent>(OnStageAreaPointerMove);
                _rootElement.UnregisterCallback<PointerUpEvent>(OnStageAreaPointerUp);
                _rootElement.UnregisterCallback<PointerCancelEvent>(OnStageAreaPointerCancel);
            }
            _isStageAreaDragging = false;
            _stageAreaPointerId = -1;
        }

        private void OnSettingClicked()
        {
            SoundManager.Instance?.PlaySFX(SfxType.ButtonClick);
            _settingsPopup?.Open();
        }

        private void HandleCoinsChanged(int coins) => RefreshCoinUI();

        private void RefreshCoinUI()
        {
            if (_coinLabel == null || ProgramManager.Instance == null) return;
            _coinLabel.text = $"{ProgramManager.Instance.Coins:N0}";
        }

        private void RefreshStageSelectItems()
        {
            if (m_PageScroll == null || ProgramManager.Instance == null) return;

            MainStageConfig mainCfg = ProgramManager.Instance.GetMainStageConfig(_selectedMainStageIndex);
            if (_stageTitleLabel != null && mainCfg != null && !string.IsNullOrEmpty(mainCfg.titleLocalizationKey))
                _stageTitleLabel.LocalizationKey = mainCfg.titleLocalizationKey;

            List<StageSelect> stageItems = m_PageScroll.Query<StageSelect>().ToList();
            for (int i = 0; i < stageItems.Count; i++)
            {
                stageItems[i].FilledCount = ProgramManager.Instance.GetSubStageStars(_selectedMainStageIndex, i);
                bool unlocked = ProgramManager.Instance.IsSubStageUnlocked(_selectedMainStageIndex, i);
                stageItems[i].style.opacity = unlocked ? 1f : 0.45f;

                SubStageConfig subCfg = ProgramManager.Instance.GetSubStageConfig(_selectedMainStageIndex, i);
                if (subCfg != null && !string.IsNullOrEmpty(subCfg.subTitleLocalizationKey))
                {
                    LocalizedLabel subLabel = stageItems[i].Q<LocalizedLabel>();
                    if (subLabel != null)
                        subLabel.LocalizationKey = subCfg.subTitleLocalizationKey;
                }

                if (onlyStageOnePlayable && i > 1)
                    stageItems[i].style.display = DisplayStyle.None;
                else
                    stageItems[i].style.display = DisplayStyle.Flex;

                bool showDemo = onlyStageOnePlayable
                    && _selectedMainStageIndex == 0
                    && i == 0
                    && ProgramManager.Instance.IsTutorialCompleted("lobby_gacha_equip");
                stageItems[i].SetDemoBadgeVisible(showDemo, animateStamp: false);
            }

            UpdatePlayButtonImmediate(_selectedSubStageIndex);
        }

        private void ApplyComingSoonSprites()
        {
            if (_comingSoonLeftImg != null)
            {
                if (comingSoonLeftSprite != null)
                {
                    _comingSoonLeftImg.style.backgroundImage = new StyleBackground(comingSoonLeftSprite);
                    _comingSoonLeftImg.style.display = DisplayStyle.Flex;
                }
                else
                {
                    _comingSoonLeftImg.style.display = DisplayStyle.None;
                }
            }

            if (_comingSoonRightImg != null)
            {
                if (comingSoonRightSprite != null)
                {
                    _comingSoonRightImg.style.backgroundImage = new StyleBackground(comingSoonRightSprite);
                    _comingSoonRightImg.style.display = DisplayStyle.Flex;
                }
                else
                {
                    _comingSoonRightImg.style.display = DisplayStyle.None;
                }
            }
        }

        private void HandleLobbyTutorialFinished()
        {
            if (!onlyStageOnePlayable) return;
            StartCoroutine(ReturnToStageOneAfterTutorialRoutine());
        }

        private IEnumerator ReturnToStageOneAfterTutorialRoutine()
        {
            yield return new WaitForSecondsRealtime(0.45f);
            SwitchPage(-1);
            yield return new WaitForSecondsRealtime(0.55f);

            if (m_PageScroll != null)
                m_PageScroll.GoToPage(0, animate: true);

            yield return new WaitForSecondsRealtime(0.95f);

            StageSelect stageOneItem = m_PageScroll != null ? m_PageScroll.Q<StageSelect>() : null;
            if (stageOneItem != null)
            {
                SoundManager.Instance?.PlaySFX(SfxType.GachaReveal);
                CoinFlyEffect.TriggerLightHaptic(30);
                stageOneItem.SetDemoBadgeVisible(true, animateStamp: true);
            }

            ShowDemoInfoToast();

            yield return new WaitForSecondsRealtime(0.85f);

            if (stageOneItem != null)
                yield return stageOneItem.AnimateDrainStarsToZeroRoutine();

            ProgramManager.Instance?.ResetSubStageStars(0, 0);
        }

        private void ShowDemoInfoToast()
        {
            if (_rootElement == null) return;

            if (_demoToast == null || _demoToast.panel == null)
            {
                _demoToast = new VisualElement { name = "lobby-demo-toast", pickingMode = PickingMode.Ignore };
                _demoToast.style.position = Position.Absolute;
                _demoToast.style.top = Length.Percent(8.5f);
                _demoToast.style.left = Length.Percent(5f);
                _demoToast.style.right = Length.Percent(5f);
                _demoToast.style.paddingTop = _demoToast.style.paddingBottom = 18f;
                _demoToast.style.paddingLeft = _demoToast.style.paddingRight = 24f;
                _demoToast.style.borderTopLeftRadius = _demoToast.style.borderTopRightRadius =
                    _demoToast.style.borderBottomLeftRadius = _demoToast.style.borderBottomRightRadius = 26f;
                _demoToast.style.backgroundColor = new Color(0.22f, 0.12f, 0.06f, 0.95f);
                _demoToast.style.borderTopWidth = _demoToast.style.borderBottomWidth =
                    _demoToast.style.borderLeftWidth = _demoToast.style.borderRightWidth = 4f;
                Color bCol = new Color(0.95f, 0.36f, 0.28f, 0.95f);
                _demoToast.style.borderTopColor = _demoToast.style.borderBottomColor =
                    _demoToast.style.borderLeftColor = _demoToast.style.borderRightColor = bCol;
                _demoToast.style.justifyContent = Justify.Center;
                _demoToast.style.alignItems = Align.Center;

                _demoToastLabel = new Label("") { pickingMode = PickingMode.Ignore };
                _demoToastLabel.style.whiteSpace = WhiteSpace.Normal;
                _demoToastLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
                _demoToastLabel.style.fontSize = 32f;
                _demoToastLabel.style.color = new Color(1f, 0.96f, 0.90f, 1f);
                Font bodyFont = Resources.Load<Font>("Paperlogy/Paperlogy-7Bold");
                if (bodyFont != null) _demoToastLabel.style.unityFont = bodyFont;
                _demoToast.Add(_demoToastLabel);
                _rootElement.Add(_demoToast);
            }

            string msg = UIManager.Instance != null
                ? UIManager.Instance.GetText("lobby_demo_notice")
                : "Demo Version: All enemies appear in this stage!";
            if (string.IsNullOrEmpty(msg) || msg.StartsWith("#"))
                msg = "Demo Version: All enemies appear in this stage!";
            if (_demoToastLabel != null) _demoToastLabel.text = msg;

            _demoToastSeq?.Kill();
            _demoToast.style.display = DisplayStyle.Flex;
            _demoToast.BringToFront();
            _demoToast.style.opacity = 0f;
            _demoToast.style.translate = new Translate(0f, -160f);

            _demoToastSeq = DOTween.Sequence().SetUpdate(true);
            _demoToastSeq.Append(DOVirtual.Float(-160f, 0f, 0.34f, y =>
            {
                if (_demoToast != null && _demoToast.panel != null)
                    _demoToast.style.translate = new Translate(0f, y);
            }).SetEase(Ease.OutBack));
            _demoToastSeq.Join(DOVirtual.Float(0f, 1f, 0.22f, a =>
            {
                if (_demoToast != null && _demoToast.panel != null)
                    _demoToast.style.opacity = a;
            }));
            _demoToastSeq.AppendInterval(6.5f);
            _demoToastSeq.Append(DOVirtual.Float(0f, -160f, 0.28f, y =>
            {
                if (_demoToast != null && _demoToast.panel != null)
                    _demoToast.style.translate = new Translate(0f, y);
            }).SetEase(Ease.InBack));
            _demoToastSeq.Join(DOVirtual.Float(1f, 0f, 0.24f, a =>
            {
                if (_demoToast != null && _demoToast.panel != null)
                    _demoToast.style.opacity = a;
            }));
            _demoToastSeq.OnComplete(() =>
            {
                if (_demoToast != null && _demoToast.panel != null)
                    _demoToast.style.display = DisplayStyle.None;
            });
        }

        private void UpdatePlayButtonImmediate(int subStageIndex)
        {
            if (_playButton == null) return;

            bool isComingSoon = onlyStageOnePlayable && (_selectedMainStageIndex > 0 || subStageIndex > 0);
            if (isComingSoon)
            {
                _playButton.AddToClassList("hide");
                _playButton.SetEnabled(false);
                _comingSoonBanner?.RemoveFromClassList("hide");
                return;
            }

            _comingSoonBanner?.AddToClassList("hide");
            _playButton.RemoveFromClassList("hide");

            bool unlocked = ProgramManager.Instance == null
                || ProgramManager.Instance.IsSubStageUnlocked(_selectedMainStageIndex, subStageIndex);
            _playButton.SetEnabled(unlocked);
            _playButton.EnableInClassList("play-btn--locked", !unlocked);
        }

        private IEnumerator FadePanelRoutine(float from, float to, float duration)
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                if (_rootElement != null)
                    _rootElement.style.opacity = Mathf.Lerp(from, to, elapsed / duration);
                yield return null;
            }

            if (_rootElement != null)
                _rootElement.style.opacity = to;
        }
        #endregion

        #region Play & Stage Enter Animation
        private void OnPlayClicked()
        {
            if (_isEnteringStage || _isTransitioningWorld) return;
            if (ProgramManager.Instance != null && !ProgramManager.Instance.IsSubStageUnlocked(_selectedMainStageIndex, _selectedSubStageIndex))
                return;

            _isEnteringStage = true;
            UpdatePlayButtonImmediate(_selectedSubStageIndex);

            if (_playCoroutine != null) StopCoroutine(_playCoroutine);
            _playCoroutine = StartCoroutine(PlayRoutine(_selectedMainStageIndex, _selectedSubStageIndex));
        }

        private void OnSkipClicked()
        {
            if (!_isEnteringStage) return;
            if (_skipButton != null)
            {
                _skipButton.SetEnabled(false);
                _skipButton.pickingMode = PickingMode.Ignore;
            }

            if (_playCoroutine != null) StopCoroutine(_playCoroutine);
            StartCoroutine(SkipAnimationRoutine(_selectedMainStageIndex, _selectedSubStageIndex));
        }

        private IEnumerator PlayRoutine(int mainIndex, int subIndex)
        {
            SubStageConfig subCfg = ProgramManager.Instance?.GetSubStageConfig(mainIndex, subIndex);
            LobbySubStageVisual subVisual = GetSubVisual(mainIndex, subIndex);
            ProgramManager.Instance?.SelectStage(mainIndex, subIndex);

            if (_activeStageAnimator != null && subVisual != null && !string.IsNullOrEmpty(subVisual.enterAnimationTrigger))
                _activeStageAnimator.SetTrigger(subVisual.enterAnimationTrigger);

            _playButton?.AddToClassList("hide");

            yield return FadePanelRoutine(1f, 0f, 0.5f);

            bool isFirstEverPlay = ProgramManager.Instance != null
                && mainIndex == 0
                && subIndex == 0
                && !ProgramManager.Instance.IsTutorialCompleted("stage_1_intro");

            if (!isFirstEverPlay)
            {
                if (_skipButton != null)
                {
                    _skipButton.SetEnabled(true);
                    _skipButton.pickingMode = PickingMode.Position;
                }
                ShowSkipHint(true);
            }

            float waitDuration = subVisual != null ? Mathf.Max(0.2f, subVisual.enterAnimationDuration) : 3.0f;
            yield return new WaitForSecondsRealtime(waitDuration);

            ShowSkipHint(false);
            yield return LoadTargetStageSceneRoutine(subCfg);
        }

        private IEnumerator SkipAnimationRoutine(int mainIndex, int subIndex)
        {
            ShowSkipHint(false);

            // Stop stage Animator so no remaining Animation Events can fire SFX during fade-out
            if (_activeStageAnimator != null)
                _activeStageAnimator.enabled = false;

            // Stop any AudioSources attached to the stage cutscene hierarchy
            if (_activeStageTransform != null)
            {
                AudioSource[] stageSources = _activeStageTransform.GetComponentsInChildren<AudioSource>(true);
                for (int i = 0; i < stageSources.Length; i++)
                {
                    if (stageSources[i] != null) stageSources[i].Stop();
                }
            }

            SoundManager.Instance?.StopAllSFX();

            SubStageConfig subCfg = ProgramManager.Instance?.GetSubStageConfig(mainIndex, subIndex);
            yield return LoadTargetStageSceneRoutine(subCfg);
        }

        private void ShowSkipHint(bool visible)
        {
            _skipHintPulseTween?.Kill();
            _skipHintPulseTween = null;

            if (!visible)
            {
                if (_skipHintLabel != null && _skipHintLabel.panel != null)
                    _skipHintLabel.style.display = DisplayStyle.None;
                return;
            }

            VisualElement host = _rootElement != null ? (_rootElement.parent ?? _rootElement) : null;
            if (host == null) return;

            if (_skipHintLabel == null || _skipHintLabel.panel == null)
            {
                _skipHintLabel = new Label("") { name = "lobby-skip-hint", pickingMode = PickingMode.Ignore };
                _skipHintLabel.style.position = Position.Absolute;
                _skipHintLabel.style.bottom = Length.Percent(6f);
                _skipHintLabel.style.left = Length.Percent(6f);
                _skipHintLabel.style.right = Length.Percent(6f);
                _skipHintLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
                _skipHintLabel.style.fontSize = 34f;
                _skipHintLabel.style.color = new Color(1f, 1f, 1f, 1f);
                _skipHintLabel.style.unityTextOutlineWidth = 0f;
                _skipHintLabel.style.unityTextOutlineColor = Color.clear;
                _skipHintLabel.style.textShadow = new StyleTextShadow(new TextShadow
                {
                    offset = new Vector2(0f, 3f),
                    blurRadius = 8f,
                    color = new Color(0f, 0f, 0f, 0.85f)
                });
                Font paperFont = Resources.Load<Font>("Paperlogy/Paperlogy-7Bold");
                if (paperFont != null) _skipHintLabel.style.unityFont = paperFont;
                host.Add(_skipHintLabel);
            }

            string hint = UIManager.Instance != null
                ? UIManager.Instance.GetText("lobby_tap_skip_anim")
                : "Tap screen to skip animation";
            if (string.IsNullOrEmpty(hint) || hint.StartsWith("#"))
                hint = "Tap screen to skip animation";

            _skipHintLabel.text = hint;
            _skipHintLabel.style.display = DisplayStyle.Flex;
            _skipHintLabel.BringToFront();
            _skipHintLabel.style.opacity = 1f;

            _skipHintPulseTween = DOVirtual.Float(1f, 0.25f, 1.05f, a =>
            {
                if (_skipHintLabel != null && _skipHintLabel.panel != null)
                    _skipHintLabel.style.opacity = a;
            }).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetUpdate(true);
        }

        private IEnumerator LoadTargetStageSceneRoutine(SubStageConfig subCfg)
        {
            ProgramManager.Instance?.FadeScreen(off: true, duration: 0.6f);
            yield return new WaitForSecondsRealtime(0.65f);

            string targetScene = (subCfg != null && !string.IsNullOrEmpty(subCfg.sceneName)) ? subCfg.sceneName : "Play";

            if (!Application.CanStreamedLevelBeLoaded(targetScene))
            {
                Debug.LogWarning($"[LobbyManager] Scene '{targetScene}' is not in Build Settings. Falling back to 'Play'.");
                targetScene = "Play";
            }

            AsyncOperation sceneLoad = SceneManager.LoadSceneAsync(targetScene);
            while (sceneLoad != null && !sceneLoad.isDone)
                yield return null;
        }
        #endregion

        #region Stage Drag, Rotate & Loop Animation
        private void OnStageAreaPointerDown(PointerDownEvent evt)
        {
            if (evt.button != 0 || _isEnteringStage || _isTransitioningWorld || _currentPageIndex >= 0) return;
            if (m_PageScroll == null || evt.target != _rootElement) return;

            _isStageAreaDragging = true;
            _stageAreaPointerId = evt.pointerId;
            _rootElement.CapturePointer(evt.pointerId);
            m_PageScroll.BeginExternalDrag(evt.position.x);
        }

        private void OnStageAreaPointerMove(PointerMoveEvent evt)
        {
            if (!_isStageAreaDragging || evt.pointerId != _stageAreaPointerId) return;
            m_PageScroll?.UpdateExternalDrag(evt.position.x);
        }

        private void OnStageAreaPointerUp(PointerUpEvent evt)
        {
            if (!_isStageAreaDragging || evt.pointerId != _stageAreaPointerId) return;
            _isStageAreaDragging = false;
            if (_rootElement != null && _rootElement.HasPointerCapture(evt.pointerId))
                _rootElement.ReleasePointer(evt.pointerId);
            _stageAreaPointerId = -1;
            m_PageScroll?.EndExternalDrag(evt.position.x);
        }

        private void OnStageAreaPointerCancel(PointerCancelEvent evt)
        {
            if (!_isStageAreaDragging || evt.pointerId != _stageAreaPointerId) return;
            _isStageAreaDragging = false;
            if (_rootElement != null && _rootElement.HasPointerCapture(evt.pointerId))
                _rootElement.ReleasePointer(evt.pointerId);
            _stageAreaPointerId = -1;
            m_PageScroll?.EndExternalDrag(evt.position.x);
        }

        private void HandleScrollProgress(float progress)
        {
            int nearestSub = Mathf.Max(0, Mathf.RoundToInt(progress));
            if (nearestSub != _lastPreviewSubStageIndex)
            {
                SetStageLoopState(nearestSub + 1);
                _lastPreviewSubStageIndex = nearestSub;
                UpdatePlayButtonImmediate(nearestSub);
            }

            if (_isTransitioningWorld) return;
            ApplyStageTransformForProgress(progress);
        }

        private void ApplyStageTransformForProgress(float progress)
        {
            if (_activeStageTransform == null) return;

            LobbyMainStageVisual mainVisual = GetMainVisual(_selectedMainStageIndex);
            if (mainVisual == null || mainVisual.subStages == null || mainVisual.subStages.Count == 0) return;

            int count = mainVisual.subStages.Count;
            int startIndex = Mathf.Clamp(Mathf.FloorToInt(progress), 0, count - 1);
            int endIndex = Mathf.Clamp(startIndex + 1, 0, count - 1);
            float t = Mathf.Clamp01(progress - startIndex);

            LobbySubStageVisual startVisual = mainVisual.subStages[startIndex];
            LobbySubStageVisual endVisual = mainVisual.subStages[endIndex];
            if (startVisual == null || endVisual == null) return;

            _activeStageTransform.position = Vector3.Lerp(startVisual.stageObjectPosition, endVisual.stageObjectPosition, t);
            _activeStageTransform.rotation = Quaternion.Slerp(
                Quaternion.Euler(startVisual.stageObjectEulerAngles),
                Quaternion.Euler(endVisual.stageObjectEulerAngles),
                t
            );
        }

        private void HandlePageSettled(int pageIndex)
        {
            _selectedSubStageIndex = Mathf.Max(0, pageIndex);
            _lastPreviewSubStageIndex = _selectedSubStageIndex;
            ProgramManager.Instance?.SelectStage(_selectedMainStageIndex, _selectedSubStageIndex);

            LobbySubStageVisual subVisual = GetSubVisual(_selectedMainStageIndex, _selectedSubStageIndex);
            int targetLoopState = (subVisual != null && subVisual.loopState > 0)
                ? subVisual.loopState
                : (_selectedSubStageIndex + 1);
            SetStageLoopState(targetLoopState);

            UpdatePlayButtonImmediate(_selectedSubStageIndex);
        }

        private void SetStageLoopState(int stateValue)
        {
            if (_activeStageAnimator == null || _currentLoopState == stateValue) return;
            _currentLoopState = stateValue;
            _activeStageAnimator.SetInteger(LoopStateHash, stateValue);
        }
        #endregion

        #region Store, Inventory & Quest
        private int _currentPageIndex = -1;
        private VisualElement pagesContainer;
        private VisualElement[] _pages;
        private Button _stageButton;
        private Button _storeButton;
        private Button _inventoryButton;
        private Button _questButton;

        private void OnStageTabClicked() => SwitchPage(-1);
        private void OnStoreTabClicked() => SwitchPage(0);
        private void OnInventoryTabClicked() => SwitchPage(1);
        private void OnQuestTabClicked() => SwitchPage(2);

        public void InitPages(VisualElement rootElement)
        {
            _currentPageIndex = -1;
            VisualTreeAsset[] pageTemplates = { storePageUxml, inventoryPageUxml, questPageUxml };
            _pages = new VisualElement[pageTemplates.Length];
            pagesContainer = rootElement.Q<VisualElement>("pages");
            pagesContainer?.Clear();

            for (int i = 0; i < pageTemplates.Length; i++)
            {
                if (pageTemplates[i] == null || pagesContainer == null) continue;

                VisualElement pageInstance = pageTemplates[i].Instantiate();
                pageInstance.AddToClassList("page");
                pageInstance.style.display = DisplayStyle.None;
                pageInstance.SetEnabled(false);
                pageInstance.RegisterCallback<TransitionEndEvent>(evt =>
                {
                    if (!pageInstance.ClassListContains("page--active"))
                    {
                        pageInstance.style.display = DisplayStyle.None;
                        pageInstance.SetEnabled(false);
                    }
                });

                pagesContainer.Add(pageInstance);
                _pages[i] = pageInstance;
            }

            if (_pages.Length > 0 && _pages[0] != null)
                _storeController?.Bind(_pages[0]);

            if (_pages.Length > 1 && _pages[1] != null)
                _inventoryController?.Bind(_pages[1]);

            if (_pages.Length > 2 && _pages[2] != null)
                _questController?.Bind(_pages[2], _rootElement, _coinPill, _coinLabel);

            _stageButton = rootElement.Q<Button>("stage-btn");
            _storeButton = rootElement.Q<Button>("store-btn");
            _inventoryButton = rootElement.Q<Button>("inven-btn");
            _questButton = rootElement.Q<Button>("quest-btn");

            if (_stageButton != null) _stageButton.clicked += OnStageTabClicked;
            if (_storeButton != null) _storeButton.clicked += OnStoreTabClicked;
            if (_inventoryButton != null) _inventoryButton.clicked += OnInventoryTabClicked;
            if (_questButton != null) _questButton.clicked += OnQuestTabClicked;
        }

        public void CleanupPages()
        {
            if (_stageButton != null) _stageButton.clicked -= OnStageTabClicked;
            if (_storeButton != null) _storeButton.clicked -= OnStoreTabClicked;
            if (_inventoryButton != null) _inventoryButton.clicked -= OnInventoryTabClicked;
            if (_questButton != null) _questButton.clicked -= OnQuestTabClicked;
        }

        public void SwitchPage(int targetIndex)
        {
            if (targetIndex == _currentPageIndex) return;
            SoundManager.Instance?.PlaySFX(SfxType.TabSwitch);

            if (_currentPageIndex >= 0 && _currentPageIndex < _pages.Length && _pages[_currentPageIndex] != null)
            {
                var prevPage = _pages[_currentPageIndex];
                prevPage.RemoveFromClassList("page--active");
                prevPage.pickingMode = PickingMode.Ignore;
            }

            if (targetIndex >= 0 && targetIndex < _pages.Length && _pages[targetIndex] != null)
            {
                var nextPage = _pages[targetIndex];
                nextPage.style.display = DisplayStyle.Flex;
                nextPage.SetEnabled(true);
                nextPage.pickingMode = PickingMode.Position;
                nextPage.schedule.Execute(() =>
                {
                    nextPage.AddToClassList("page--active");
                });

                if (targetIndex == 0) _storeController?.RefreshUI();
                else if (targetIndex == 1) _inventoryController?.RefreshAll();
                else if (targetIndex == 2) _questController?.RefreshAll();
            }

            _currentPageIndex = targetIndex;
        }
        #endregion
    }
}
