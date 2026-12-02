using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using DG.Tweening;
using MatchDefense.Defense;
using MatchDefense.Match;

namespace MatchDefense.UI
{
    public class PauseController : MonoBehaviour
    {
        private const string HideClass = "hide";
        private const string StarLostClass = "hp-star--lost";
        private const string HpHitClass = "hp-bar-fill--hit";
        private const string ResultStarEmptyClass = "result-star--empty";

        [Header("<color=yellow>References</color>")]
        [SerializeField] private PanelRenderer panelRenderer;
        [SerializeField] private GameManager gameManager;

        [Header("<color=yellow>UI Assets</color>")]
        [SerializeField] private VisualTreeAsset pausePopupAsset;
        [SerializeField] private VisualTreeAsset resultPopupAsset;
        [SerializeField] private Sprite victoryBannerSprite;
        [SerializeField] private Sprite removeUnitIconSprite;

        public static VisualElement EnemyHpLayer { get; private set; }

        private int uiVersion = -1;
        private VisualElement root;

        private VisualElement hpBarBg;
        private VisualElement hpBarFill;
        private VisualElement hpHeart;
        private Label hpText;
        private Label waveText;
        private Label autoTextLabel;
        private Button pauseBtn;

        private readonly VisualElement[] hpTicks = new VisualElement[5];
        private readonly VisualElement[] hpStars = new VisualElement[5];
        private readonly bool[] starActiveState = { true, true, true, true, true };
        private int lastKnownHp = -1;

        private Sequence heartHitSeq;
        private Sequence barShakeSeq;
        private Sequence clearCelebrationSeq;
        private Sequence unitStampSeq;
        private Tween removeBtnPopTween;
        private Sequence starLossToastSeq;
        private VisualElement starLossToast;
        private readonly VisualElement[] starLossIcons = new VisualElement[GameManager.MaxStars];
        private int lastStarCount = GameManager.MaxStars;
        private bool isStarLossToastOpen;

        private SettingsPopupController settingsPopup;

        // Unit Remove Button
        private Button unitRemoveBtn;
        private Unit selectedUnit;

        // Result & Clear Celebration Popup
        private VisualElement resultOverlay;
        private VisualElement resultCoinPill;
        private VisualElement resultCoinIcon;
        private Label resultCoinIconTxt;
        private Label resultCoinLabel;

        private VisualElement endlessChoicePanel;
        private VisualElement resultSuccessImage;
        private Label endlessTitleLabel;
        private readonly VisualElement[] resultStars = new VisualElement[5];
        private VisualElement clearRewardOrigin;
        private Label clearRewardTitleLabel;
        private Label clearRewardAmountLabel;
        private VisualElement resultStampSection;
        private VisualElement resultUnitStampRow;
        private Label resultUnitBonusLabel;
        private Button endlessContinueBtn;
        private Button endlessStopBtn;

        private VisualElement finalResultPanel;
        private Label resultTitleLabel;
        private Label resultWaveLabel;
        private Button resultRetryBtn;
        private Button resultLobbyBtn;

        private bool isBoundToGameManager;
        private Camera cachedMainCam;

        #region Unity Lifecycle
        private void Awake()
        {
            if (panelRenderer == null)
                panelRenderer = GetComponent<PanelRenderer>();

            settingsPopup = new SettingsPopupController(
                isPlaySceneMode: true,
                onCloseRequested: () => ResolveGameManager()?.ResumeGame(),
                onRestartRequested: () => ResolveGameManager()?.RestartStage(),
                onLobbyRequested: () => ResolveGameManager()?.GoToLobby()
            );
        }

        private void OnEnable()
        {
            if (panelRenderer != null)
                panelRenderer.RegisterUIReloadCallback(OnUIReload);

            Unit.OnUnitSelected += HandleUnitSelected;
            if (UIManager.Instance != null)
                UIManager.Instance.OnLanguageChanged += RefreshLocalizedPlayTexts;

            BindGameManager();
        }

        private void Start()
        {
            BindGameManager();
            RefreshAllUI();
        }

        private void LateUpdate()
        {
            if (selectedUnit != null && unitRemoveBtn != null && unitRemoveBtn.style.display == DisplayStyle.Flex)
            {
                if (!selectedUnit.IsAlive)
                {
                    HideUnitRemoveButton();
                    return;
                }
                UpdateUnitRemoveButtonPosition();
            }
        }

        private void OnDisable()
        {
            if (panelRenderer != null)
                panelRenderer.UnregisterUIReloadCallback(OnUIReload);

            Unit.OnUnitSelected -= HandleUnitSelected;
            if (UIManager.Instance != null)
                UIManager.Instance.OnLanguageChanged -= RefreshLocalizedPlayTexts;

            heartHitSeq?.Kill();
            barShakeSeq?.Kill();
            clearCelebrationSeq?.Kill();
            unitStampSeq?.Kill();
            removeBtnPopTween?.Kill();
            starLossToastSeq?.Kill();
            UnbindGameManager();
            UnbindUIEvents();
            EnemyHpLayer = null;
            settingsPopup?.Unbind();
        }
        #endregion

        #region UI Reload & Binding
        private void OnUIReload(PanelRenderer panel, VisualElement rootElement, int version)
        {
            if (version == uiVersion) return;
            uiVersion = version;

            UnbindUIEvents();
            root = rootElement;
            if (root == null) return;

            EnemyHpLayer = root.Q<VisualElement>("enemy-hp-layer");
            if (EnemyHpLayer == null)
            {
                EnemyHpLayer = new VisualElement
                {
                    name = "enemy-hp-layer",
                    pickingMode = PickingMode.Ignore
                };
                EnemyHpLayer.style.position = Position.Absolute;
                EnemyHpLayer.style.left = 0;
                EnemyHpLayer.style.right = 0;
                EnemyHpLayer.style.top = 0;
                EnemyHpLayer.style.bottom = 0;
                root.Insert(0, EnemyHpLayer);
            }

            BindTopHUD();
            MountStarLossToast();
            MountUnitRemoveButton();
            settingsPopup?.Mount(root, pausePopupAsset);
            MountResultPopup();
            BindGameManager();
            RefreshAllUI();
        }

        private void BindTopHUD()
        {
            hpBarBg = root.Q<VisualElement>("hp-bar-bg");
            hpBarFill = root.Q<VisualElement>("hp-bar-fill");
            hpHeart = root.Q<VisualElement>("hp-heart");
            hpText = root.Q<Label>("hp-text");
            waveText = root.Q<Label>("wave-text");
            autoTextLabel = root.Q<Label>("auto-txt");
            pauseBtn = root.Q<Button>("pause-btn");

            for (int i = 0; i < 5; i++)
            {
                hpTicks[i] = root.Q<VisualElement>($"hp-tick-{i}");
                hpStars[i] = root.Q<VisualElement>($"hp-star-{i}");
                starActiveState[i] = true;
            }

            ApplyStarThresholdPositions();

            if (pauseBtn != null)
                pauseBtn.clicked += OnPauseButtonClicked;
        }

        private void MountUnitRemoveButton()
        {
            unitRemoveBtn = root.Q<Button>("unit-remove-btn");
            if (unitRemoveBtn == null)
            {
                unitRemoveBtn = new Button { name = "unit-remove-btn" };
                unitRemoveBtn.AddToClassList("unit-remove-btn");
                unitRemoveBtn.style.position = Position.Absolute;
                unitRemoveBtn.style.width = 112f;
                unitRemoveBtn.style.height = 112f;
                unitRemoveBtn.style.borderTopLeftRadius = unitRemoveBtn.style.borderTopRightRadius =
                    unitRemoveBtn.style.borderBottomLeftRadius = unitRemoveBtn.style.borderBottomRightRadius = 56f;
                unitRemoveBtn.style.borderTopWidth = unitRemoveBtn.style.borderBottomWidth =
                    unitRemoveBtn.style.borderLeftWidth = unitRemoveBtn.style.borderRightWidth = 6f;
                Color borderCol = new Color(1f, 0.90f, 0.84f, 1f);
                unitRemoveBtn.style.borderTopColor = unitRemoveBtn.style.borderBottomColor =
                    unitRemoveBtn.style.borderLeftColor = unitRemoveBtn.style.borderRightColor = borderCol;
                unitRemoveBtn.style.backgroundColor = new Color(0.84f, 0.22f, 0.18f, 0.96f);
                unitRemoveBtn.style.justifyContent = Justify.Center;
                unitRemoveBtn.style.alignItems = Align.Center;
                unitRemoveBtn.style.paddingTop = unitRemoveBtn.style.paddingBottom =
                    unitRemoveBtn.style.paddingLeft = unitRemoveBtn.style.paddingRight = 0f;
                unitRemoveBtn.style.marginTop = unitRemoveBtn.style.marginBottom =
                    unitRemoveBtn.style.marginLeft = unitRemoveBtn.style.marginRight = 0f;
                unitRemoveBtn.style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(50));

                if (removeUnitIconSprite != null)
                {
                    VisualElement iconEl = new VisualElement { pickingMode = PickingMode.Ignore };
                    iconEl.style.width = Length.Percent(62f);
                    iconEl.style.height = Length.Percent(62f);
                    iconEl.style.backgroundImage = new StyleBackground(removeUnitIconSprite);
                    iconEl.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Contain);
                    iconEl.style.backgroundRepeat = new BackgroundRepeat(Repeat.NoRepeat, Repeat.NoRepeat);
                    iconEl.style.backgroundPositionX = new BackgroundPosition(BackgroundPositionKeyword.Center);
                    iconEl.style.backgroundPositionY = new BackgroundPosition(BackgroundPositionKeyword.Center);
                    unitRemoveBtn.Add(iconEl);
                    unitRemoveBtn.text = string.Empty;
                }
                else
                {
                    unitRemoveBtn.text = "X";
                    unitRemoveBtn.style.fontSize = 52f;
                    unitRemoveBtn.style.color = new Color(1f, 0.96f, 0.92f, 1f);
                    Font boldFont = Resources.Load<Font>("Hakgyoansim Dunggeunmiso TTF B");
                    if (boldFont != null) unitRemoveBtn.style.unityFont = boldFont;
                }

                unitRemoveBtn.style.display = DisplayStyle.None;
                root.Add(unitRemoveBtn);
            }

            unitRemoveBtn.clicked += OnRemoveSelectedUnitClicked;
        }

        private void ApplyStarThresholdPositions()
        {
            for (int i = 0; i < GameManager.MaxStars; i++)
            {
                float pct = GameManager.GetStarThreshold(i) * 100f;
                if (hpTicks[i] != null) hpTicks[i].style.left = Length.Percent(pct);
                if (hpStars[i] != null) hpStars[i].style.left = Length.Percent(pct);
            }
        }

        private void MountResultPopup()
        {
            if (resultPopupAsset == null) return;

            resultOverlay = root.Q<VisualElement>("result-overlay");
            if (resultOverlay == null)
            {
                TemplateContainer container = resultPopupAsset.Instantiate();
                container.style.position = Position.Absolute;
                container.style.left = 0;
                container.style.right = 0;
                container.style.top = 0;
                container.style.bottom = 0;
                container.pickingMode = PickingMode.Ignore;
                root.Add(container);
                resultOverlay = container.Q<VisualElement>("result-overlay");
            }

            if (resultOverlay == null) return;

            resultCoinPill = resultOverlay.Q<VisualElement>("result-coin-pill");
            resultCoinIcon = resultOverlay.Q<VisualElement>("result-coin-icon");
            resultCoinIconTxt = resultOverlay.Q<Label>("result-coin-icon-txt");
            resultCoinLabel = resultOverlay.Q<Label>("result-coin-label");
            CoinFlyEffect.ApplyCoinSprite(resultCoinIcon, resultCoinIconTxt);

            endlessChoicePanel = resultOverlay.Q<VisualElement>("endless-choice-panel");
            resultSuccessImage = resultOverlay.Q<VisualElement>("result-success-image");
            endlessTitleLabel = resultOverlay.Q<Label>("endless-title");
            clearRewardOrigin = resultOverlay.Q<VisualElement>("clear-reward-origin");
            clearRewardTitleLabel = resultOverlay.Q<Label>("clear-reward-title");
            clearRewardAmountLabel = resultOverlay.Q<Label>("clear-reward-amount");
            resultStampSection = resultOverlay.Q<VisualElement>("result-stamp-section");
            resultUnitStampRow = resultOverlay.Q<VisualElement>("result-unit-stamp-row");
            resultUnitBonusLabel = resultOverlay.Q<Label>("result-unit-bonus-label");
            endlessContinueBtn = resultOverlay.Q<Button>("endless-continue-btn");
            endlessStopBtn = resultOverlay.Q<Button>("endless-stop-btn");

            for (int i = 0; i < 5; i++)
                resultStars[i] = resultOverlay.Q<VisualElement>($"result-star-{i}");

            if (resultSuccessImage != null)
            {
                if (victoryBannerSprite != null)
                {
                    resultSuccessImage.style.backgroundImage = new StyleBackground(victoryBannerSprite);
                    resultSuccessImage.style.display = DisplayStyle.Flex;
                }
                else
                {
                    resultSuccessImage.style.display = DisplayStyle.None;
                }
            }

            finalResultPanel = resultOverlay.Q<VisualElement>("final-result-panel");
            resultTitleLabel = resultOverlay.Q<Label>("result-title");
            resultWaveLabel = resultOverlay.Q<Label>("result-wave-label");
            resultRetryBtn = resultOverlay.Q<Button>("result-retry-btn");
            resultLobbyBtn = resultOverlay.Q<Button>("result-lobby-btn");

            if (endlessContinueBtn != null) endlessContinueBtn.clicked += OnEndlessContinueClicked;
            if (endlessStopBtn != null) endlessStopBtn.clicked += OnClearExitClicked;
            if (resultRetryBtn != null) resultRetryBtn.clicked += OnRestartClicked;
            if (resultLobbyBtn != null) resultLobbyBtn.clicked += OnLobbyClicked;

            resultOverlay.AddToClassList(HideClass);
        }

        private void UnbindUIEvents()
        {
            if (pauseBtn != null) pauseBtn.clicked -= OnPauseButtonClicked;
            if (unitRemoveBtn != null) unitRemoveBtn.clicked -= OnRemoveSelectedUnitClicked;
            if (endlessContinueBtn != null) endlessContinueBtn.clicked -= OnEndlessContinueClicked;
            if (endlessStopBtn != null) endlessStopBtn.clicked -= OnClearExitClicked;
            if (resultRetryBtn != null) resultRetryBtn.clicked -= OnRestartClicked;
            if (resultLobbyBtn != null) resultLobbyBtn.clicked -= OnLobbyClicked;
        }
        #endregion

        #region Unit Selection & Remove Button
        private void HandleUnitSelected(Unit unit)
        {
            GameManager gm = ResolveGameManager();
            if (unit == null || !unit.IsAlive || (gm != null && (gm.IsGameOver || gm.IsAwaitingEndlessChoice || gm.IsPaused)))
            {
                HideUnitRemoveButton();
                return;
            }

            selectedUnit = unit;
            if (unitRemoveBtn == null || unitRemoveBtn.panel == null) return;

            unitRemoveBtn.style.display = DisplayStyle.Flex;
            unitRemoveBtn.BringToFront();
            UpdateUnitRemoveButtonPosition();

            removeBtnPopTween?.Kill();
            starLossToastSeq?.Kill();
            unitRemoveBtn.style.scale = new Scale(new Vector3(0.4f, 0.4f, 1f));
            removeBtnPopTween = DOVirtual.Float(0.4f, 1f, 0.18f, s =>
            {
                if (unitRemoveBtn != null && unitRemoveBtn.panel != null)
                    unitRemoveBtn.style.scale = new Scale(new Vector3(s, s, 1f));
            }).SetEase(Ease.OutBack).SetUpdate(true);
        }

        private void UpdateUnitRemoveButtonPosition()
        {
            if (selectedUnit == null || unitRemoveBtn == null || unitRemoveBtn.panel == null || root == null) return;
            if (cachedMainCam == null) cachedMainCam = Camera.main;
            if (cachedMainCam == null || !cachedMainCam.isActiveAndEnabled) return;

            Vector3 worldPos = selectedUnit.transform.position + new Vector3(0f, 1.3f, 0f);
            Vector2 panelPos = RuntimePanelUtils.CameraTransformWorldToPanel(unitRemoveBtn.panel, worldPos, cachedMainCam);
            if (float.IsNaN(panelPos.x) || float.IsNaN(panelPos.y) || float.IsInfinity(panelPos.x) || float.IsInfinity(panelPos.y))
                return;

            float panelW = root.resolvedStyle.width;
            float panelH = root.resolvedStyle.height;
            if (float.IsNaN(panelW) || panelW <= 1f) panelW = 1080f;
            if (float.IsNaN(panelH) || panelH <= 1f) panelH = 1920f;

            float btnSize = 112f;
            float x = Mathf.Clamp(panelPos.x + 48f, 24f, panelW - btnSize - 24f);
            float y = Mathf.Clamp(panelPos.y - btnSize - 18f, panelH * 0.09f, panelH * 0.42f);

            unitRemoveBtn.style.left = x;
            unitRemoveBtn.style.top = y;
        }

        private void HideUnitRemoveButton()
        {
            selectedUnit = null;
            removeBtnPopTween?.Kill();
            starLossToastSeq?.Kill();
            if (unitRemoveBtn != null)
                unitRemoveBtn.style.display = DisplayStyle.None;
        }

        private void OnRemoveSelectedUnitClicked()
        {
            Unit target = selectedUnit;
            HideUnitRemoveButton();
            UnitBoard.Instance?.ClearHover();
            UnitBoard.Instance?.ToggleGridVisibility(false);

            if (target != null && target.IsAlive)
            {
                SoundManager.Instance?.PlaySFX(SfxType.ButtonClick);
                CoinFlyEffect.TriggerLightHaptic(20);
                target.RemoveImmediate();
            }
        }
        #endregion

        #region GameManager Binding
        private GameManager ResolveGameManager()
        {
            if (gameManager == null) gameManager = GameManager.Instance;
            return gameManager;
        }

        private void BindGameManager()
        {
            GameManager gm = ResolveGameManager();
            if (isBoundToGameManager || gm == null) return;

            gm.OnHPChanged += HandleHPChanged;
            gm.OnWaveChanged += HandleWaveChanged;
            gm.OnPauseChanged += HandlePauseChanged;
            gm.OnEndlessChoiceRequested += HandleClearCelebration;
            gm.OnStageResultReady += HandleDefeatOrFinalResult;
            isBoundToGameManager = true;
        }

        private void UnbindGameManager()
        {
            if (!isBoundToGameManager || gameManager == null) return;

            gameManager.OnHPChanged -= HandleHPChanged;
            gameManager.OnWaveChanged -= HandleWaveChanged;
            gameManager.OnPauseChanged -= HandlePauseChanged;
            gameManager.OnEndlessChoiceRequested -= HandleClearCelebration;
            gameManager.OnStageResultReady -= HandleDefeatOrFinalResult;
            isBoundToGameManager = false;
        }

        private void RefreshAllUI()
        {
            GameManager gm = ResolveGameManager();
            if (gm == null) return;

            lastKnownHp = gm.CurrentHP;
            lastStarCount = gm.CalculateCurrentStars();
            ApplyStarThresholdPositions();
            HandleHPChanged(gm.CurrentHP, gm.MaxHP);
            RefreshLocalizedPlayTexts();
            HandlePauseChanged(gm.IsPaused);
        }

        private void RefreshLocalizedPlayTexts()
        {
            if (autoTextLabel != null)
                autoTextLabel.text = GetText("play_auto", "Auto");

            GameManager gm = ResolveGameManager();
            if (gm != null)
                HandleWaveChanged(gm.DisplayWave, gm.MaxWave, gm.IsEndlessMode);
        }
        #endregion

        #region HP Beaker Stars & Clay Hit Feedback
        private void HandleHPChanged(int current, int max)
        {
            bool tookDamage = lastKnownHp >= 0 && current < lastKnownHp;
            lastKnownHp = current;

            if (hpText != null && hpText.panel != null)
                hpText.text = $"HP {current} / {max}";

            float ratio = max > 0 ? Mathf.Clamp01((float)current / max) : 0f;
            if (hpBarFill != null && hpBarFill.panel != null)
                hpBarFill.style.width = Length.Percent(ratio * 100f);

            if (tookDamage && current > 0)
                PlayClayDamageFeedback();

            UpdateBeakerStars(ratio, animateLoss: tookDamage && current > 0);
        }

        private void PlayClayDamageFeedback()
        {
            CoinFlyEffect.TriggerLightHaptic(22);

            if (hpHeart != null && hpHeart.panel != null)
            {
                heartHitSeq?.Kill();
                hpHeart.style.scale = new Scale(Vector3.one);
                hpHeart.style.rotate = new Rotate(Angle.Degrees(0f));

                heartHitSeq = DOTween.Sequence().SetUpdate(true);
                heartHitSeq.Append(DOVirtual.Vector2(Vector2.one, new Vector2(1.34f, 0.70f), 0.08f,
                    v => { if (hpHeart != null && hpHeart.panel != null) hpHeart.style.scale = new Scale(new Vector3(v.x, v.y, 1f)); }).SetEase(Ease.OutQuad));
                heartHitSeq.Join(DOVirtual.Float(0f, -14f, 0.08f,
                    deg => { if (hpHeart != null && hpHeart.panel != null) hpHeart.style.rotate = new Rotate(Angle.Degrees(deg)); }));
                heartHitSeq.Append(DOVirtual.Vector2(new Vector2(1.34f, 0.70f), new Vector2(0.86f, 1.18f), 0.10f,
                    v => { if (hpHeart != null && hpHeart.panel != null) hpHeart.style.scale = new Scale(new Vector3(v.x, v.y, 1f)); }).SetEase(Ease.OutQuad));
                heartHitSeq.Join(DOVirtual.Float(-14f, 10f, 0.10f,
                    deg => { if (hpHeart != null && hpHeart.panel != null) hpHeart.style.rotate = new Rotate(Angle.Degrees(deg)); }));
                heartHitSeq.Append(DOVirtual.Vector2(new Vector2(0.86f, 1.18f), Vector2.one, 0.14f,
                    v => { if (hpHeart != null && hpHeart.panel != null) hpHeart.style.scale = new Scale(new Vector3(v.x, v.y, 1f)); }).SetEase(Ease.OutBack));
                heartHitSeq.Join(DOVirtual.Float(10f, 0f, 0.14f,
                    deg => { if (hpHeart != null && hpHeart.panel != null) hpHeart.style.rotate = new Rotate(Angle.Degrees(deg)); }));
            }

            if (hpBarBg != null && hpBarBg.panel != null)
            {
                barShakeSeq?.Kill();
                hpBarBg.style.translate = new Translate(0f, 0f);
                barShakeSeq = DOTween.Sequence().SetUpdate(true);
                barShakeSeq.Append(DOVirtual.Float(0f, -8f, 0.04f, x => { if (hpBarBg != null && hpBarBg.panel != null) hpBarBg.style.translate = new Translate(x, 0f); }));
                barShakeSeq.Append(DOVirtual.Float(-8f, 7f, 0.05f, x => { if (hpBarBg != null && hpBarBg.panel != null) hpBarBg.style.translate = new Translate(x, 0f); }));
                barShakeSeq.Append(DOVirtual.Float(7f, 0f, 0.06f, x => { if (hpBarBg != null && hpBarBg.panel != null) hpBarBg.style.translate = new Translate(x, 0f); }));
            }

            if (hpBarFill != null && hpBarFill.panel != null)
            {
                hpBarFill.AddToClassList(HpHitClass);
                hpBarFill.schedule.Execute(() =>
                {
                    if (hpBarFill != null && hpBarFill.panel != null)
                        hpBarFill.RemoveFromClassList(HpHitClass);
                }).StartingIn(140);
            }
        }

        private void MountStarLossToast()
        {
            if (root == null) return;
            starLossToast = root.Q<VisualElement>("star-loss-toast");
            if (starLossToast != null)
            {
                for (int i = 0; i < GameManager.MaxStars; i++)
                    starLossIcons[i] = starLossToast.Q<VisualElement>($"star-loss-icon-{i}");
                return;
            }

            starLossToast = new VisualElement { name = "star-loss-toast", pickingMode = PickingMode.Ignore };
            starLossToast.style.position = Position.Absolute;
            starLossToast.style.left = Length.Percent(4f);
            starLossToast.style.top = Length.Percent(7.4f);
            starLossToast.style.flexDirection = FlexDirection.Row;
            starLossToast.style.alignItems = Align.Center;
            starLossToast.style.justifyContent = Justify.Center;
            starLossToast.style.paddingTop = starLossToast.style.paddingBottom = 10f;
            starLossToast.style.paddingLeft = starLossToast.style.paddingRight = 16f;
            starLossToast.style.borderTopLeftRadius = starLossToast.style.borderTopRightRadius =
                starLossToast.style.borderBottomLeftRadius = starLossToast.style.borderBottomRightRadius = 24f;
            starLossToast.style.backgroundColor = new Color(0.16f, 0.08f, 0.05f, 0.90f);
            starLossToast.style.borderTopWidth = starLossToast.style.borderBottomWidth =
                starLossToast.style.borderLeftWidth = starLossToast.style.borderRightWidth = 3f;
            Color bCol = new Color(1f, 0.78f, 0.24f, 0.85f);
            starLossToast.style.borderTopColor = starLossToast.style.borderBottomColor =
                starLossToast.style.borderLeftColor = starLossToast.style.borderRightColor = bCol;
            starLossToast.style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(50));
            starLossToast.style.display = DisplayStyle.None;

            for (int i = 0; i < GameManager.MaxStars; i++)
            {
                VisualElement star = new VisualElement { name = $"star-loss-icon-{i}", pickingMode = PickingMode.Ignore };
                star.AddToClassList("star-loss-icon");
                star.style.width = 48f;
                star.style.height = 48f;
                star.style.marginLeft = 5f;
                star.style.marginRight = 5f;
                star.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Contain);
                star.style.backgroundRepeat = new BackgroundRepeat(Repeat.NoRepeat, Repeat.NoRepeat);
                star.style.backgroundPositionX = new BackgroundPosition(BackgroundPositionKeyword.Center);
                star.style.backgroundPositionY = new BackgroundPosition(BackgroundPositionKeyword.Center);
                star.style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(50));
                starLossToast.Add(star);
                starLossIcons[i] = star;
            }

            root.Add(starLossToast);
        }

        private void UpdateBeakerStars(float hpRatio, bool animateLoss)
        {
            int aliveCount = 0;
            for (int i = 0; i < GameManager.MaxStars; i++)
            {
                bool isAlive = hpRatio >= GameManager.GetStarThreshold(i);
                if (isAlive) aliveCount++;
                starActiveState[i] = isAlive;
            }

            if (animateLoss && aliveCount < lastStarCount)
            {
                PlayStarLossToast(lastStarCount, aliveCount);
            }
            lastStarCount = aliveCount;
        }

        private void PlayStarLossToast(int previousStars, int remainingStars)
        {
            if (starLossToast == null || starLossToast.panel == null) return;

            bool alreadyOpen = isStarLossToastOpen && starLossToast.style.display == DisplayStyle.Flex;
            starLossToastSeq?.Kill();

            isStarLossToastOpen = true;
            starLossToast.style.display = DisplayStyle.Flex;
            starLossToast.BringToFront();
            starLossToast.style.opacity = 1f;
            starLossToast.style.translate = new Translate(0f, 0f);

            Color goldTint = new Color(1f, 0.82f, 0.16f, 1f);
            Color lostTint = new Color(0.14f, 0.10f, 0.08f, 1f);

            for (int i = 0; i < GameManager.MaxStars; i++)
            {
                VisualElement icon = starLossIcons[i];
                if (icon == null) continue;
                bool wasAlive = i < previousStars;
                icon.style.unityBackgroundImageTintColor = wasAlive ? goldTint : lostTint;
                icon.style.opacity = wasAlive ? 1f : 0.65f;
                icon.style.scale = new Scale(wasAlive ? Vector3.one : new Vector3(0.88f, 0.88f, 1f));
            }

            starLossToastSeq = DOTween.Sequence().SetUpdate(true);

            if (!alreadyOpen)
            {
                starLossToast.style.scale = new Scale(new Vector3(0.5f, 0.5f, 1f));
                starLossToastSeq.Append(DOVirtual.Float(0.5f, 1f, 0.14f, s =>
                {
                    if (starLossToast != null && starLossToast.panel != null)
                        starLossToast.style.scale = new Scale(new Vector3(s, s, 1f));
                }).SetEase(Ease.OutBack));
                starLossToastSeq.AppendInterval(0.08f);
            }
            else
            {
                starLossToast.style.scale = new Scale(Vector3.one);
            }

            // Pop each newly lost star from right to left with Ease.InBack into black
            for (int idx = previousStars - 1; idx >= remainingStars; idx--)
            {
                VisualElement lostStar = (idx >= 0 && idx < GameManager.MaxStars) ? starLossIcons[idx] : null;
                if (lostStar == null) continue;

                starLossToastSeq.Append(DOVirtual.Float(1f, 0f, 0.22f, s =>
                {
                    if (lostStar.panel != null)
                        lostStar.style.scale = new Scale(new Vector3(s, s, 1f));
                }).SetEase(Ease.InBack));
                starLossToastSeq.AppendCallback(() =>
                {
                    if (lostStar.panel != null)
                    {
                        lostStar.style.unityBackgroundImageTintColor = lostTint;
                        lostStar.style.opacity = 0.65f;
                    }
                });
                starLossToastSeq.Append(DOVirtual.Float(0f, 0.88f, 0.14f, s =>
                {
                    if (lostStar.panel != null)
                        lostStar.style.scale = new Scale(new Vector3(s, s, 1f));
                }).SetEase(Ease.OutBack));
            }

            // Close right after the star pop finishes
            starLossToastSeq.AppendInterval(0.22f);
            starLossToastSeq.Append(DOVirtual.Float(0f, 1f, 0.20f, t =>
            {
                if (starLossToast != null && starLossToast.panel != null)
                {
                    starLossToast.style.opacity = 1f - t;
                    starLossToast.style.translate = new Translate(0f, t * 18f);
                }
            }).SetEase(Ease.InQuad));
            starLossToastSeq.OnComplete(() =>
            {
                isStarLossToastOpen = false;
                if (starLossToast != null && starLossToast.panel != null)
                    starLossToast.style.display = DisplayStyle.None;
            });
        }

        private static void PlayStarLostHeartbeat(VisualElement star)
        {
            if (star == null || star.panel == null) return;
            Sequence seq = DOTween.Sequence().SetUpdate(true);
            seq.Append(DOVirtual.Float(1f, 1.45f, 0.09f, s => { if (star.panel != null) star.style.scale = new Scale(new Vector3(s, s, 1f)); }).SetEase(Ease.OutQuad));
            seq.Append(DOVirtual.Float(1.45f, 0.78f, 0.09f, s => { if (star.panel != null) star.style.scale = new Scale(new Vector3(s, s, 1f)); }).SetEase(Ease.InQuad));
            seq.Append(DOVirtual.Float(0.78f, 1.15f, 0.07f, s => { if (star.panel != null) star.style.scale = new Scale(new Vector3(s, s, 1f)); }).SetEase(Ease.OutQuad));
            seq.Append(DOVirtual.Float(1.15f, 1f, 0.09f, s => { if (star.panel != null) star.style.scale = new Scale(new Vector3(s, s, 1f)); }).SetEase(Ease.InOutQuad));
        }

        private void HandleWaveChanged(int current, int max, bool isEndless)
        {
            if (waveText == null || waveText.panel == null) return;
            string waveWord = GetText("play_wave", "WAVE");
            string endlessWord = GetText("play_endless", "ENDLESS");
            waveText.text = isEndless ? $"{waveWord} {current} ({endlessWord})" : $"{waveWord} {current} / {max}";
        }

        private void HandlePauseChanged(bool isPaused)
        {
            if (isPaused)
            {
                HideUnitRemoveButton();
                settingsPopup?.Open();
            }
            else
            {
                settingsPopup?.SetVisible(false);
            }
        }
        #endregion

        #region Frameless Stage Clear Celebration & Unplaced Unit Stamp Sequence
        private void HandleClearCelebration(StageRewardSummary summary)
        {
            HideUnitRemoveButton();
            if (resultOverlay == null || resultOverlay.panel == null) return;

            StartCoroutine(ShowClearCelebrationNextFrame(summary));
        }

        private IEnumerator ShowClearCelebrationNextFrame(StageRewardSummary summary)
        {
            yield return null;
            ShowClearCelebrationInternal(summary);
        }

        private void ShowClearCelebrationInternal(StageRewardSummary summary)
        {
            if (resultOverlay == null || resultOverlay.panel == null) return;

            clearCelebrationSeq?.Kill();
            unitStampSeq?.Kill();
            heartHitSeq?.Kill();
            barShakeSeq?.Kill();

            resultOverlay.RemoveFromClassList(HideClass);
            resultOverlay.BringToFront();

            if (endlessChoicePanel != null) endlessChoicePanel.style.display = DisplayStyle.Flex;
            if (finalResultPanel != null) finalResultPanel.style.display = DisplayStyle.None;
            if (resultCoinPill != null) resultCoinPill.style.display = DisplayStyle.Flex;

            CoinFlyEffect.ApplyCoinSprite(resultCoinIcon, resultCoinIconTxt);

            int coinsAfterGrant = ProgramManager.Instance != null ? ProgramManager.Instance.Coins : summary.totalCoins;
            int coinsBeforeClear = Mathf.Max(0, coinsAfterGrant - summary.totalCoins);
            int coinsAfterClearOnly = coinsBeforeClear + summary.clearCoins;

            if (resultCoinLabel != null) resultCoinLabel.text = $"{coinsBeforeClear:N0}";
            if (endlessTitleLabel != null) endlessTitleLabel.text = GetText("result_victory", "STAGE CLEAR!");
            if (clearRewardTitleLabel != null) clearRewardTitleLabel.text = GetText("result_clear_reward", "Clear Reward");
            if (clearRewardAmountLabel != null) clearRewardAmountLabel.text = $"+{summary.clearCoins:N0}";

            if (resultUnitStampRow != null) resultUnitStampRow.Clear();
            bool hasUnplaced = summary.unplacedUnitCount > 0 && summary.unplacedUnits != null && summary.unplacedUnits.Count > 0;
            if (resultStampSection != null)
                resultStampSection.style.display = hasUnplaced ? DisplayStyle.Flex : DisplayStyle.None;
            if (resultUnitBonusLabel != null)
                resultUnitBonusLabel.text = hasUnplaced ? $"+{summary.unplacedUnitBonusCoins:N0}" : string.Empty;

            bool isFirstStageTutorialClear = summary.mainStageIndex == 0
                && summary.subStageIndex == 0
                && ProgramManager.Instance != null
                && !ProgramManager.Instance.IsTutorialCompleted("lobby_gacha_equip");

            if (endlessContinueBtn != null)
            {
                endlessContinueBtn.text = GetText("endless_continue_btn", "CONTINUE");
                endlessContinueBtn.style.display = isFirstStageTutorialClear ? DisplayStyle.None : DisplayStyle.Flex;
            }
            if (endlessStopBtn != null)
            {
                endlessStopBtn.text = GetText("endless_stop_btn", "EXIT");
                endlessStopBtn.style.width = isFirstStageTutorialClear ? Length.Percent(100) : Length.Percent(48);
            }

            if (endlessTitleLabel != null) endlessTitleLabel.style.scale = new Scale(new Vector3(0.4f, 0.4f, 1f));
            if (resultCoinPill != null) resultCoinPill.style.translate = new Translate(260f, 0f);

            for (int i = 0; i < 5; i++)
            {
                if (resultStars[i] == null) continue;
                resultStars[i].AddToClassList(ResultStarEmptyClass);
                resultStars[i].style.scale = new Scale(Vector3.one);
            }

            SoundManager.Instance?.PlaySFX(SfxType.StageClear);

            clearCelebrationSeq = DOTween.Sequence().SetUpdate(true);

            // 1. Pop title & slide in top-right coin pill
            if (endlessTitleLabel != null)
            {
                clearCelebrationSeq.Append(DOVirtual.Float(0.4f, 1.12f, 0.24f,
                    s => { if (endlessTitleLabel.panel != null) endlessTitleLabel.style.scale = new Scale(new Vector3(s, s, 1f)); }).SetEase(Ease.OutBack));
                clearCelebrationSeq.Append(DOVirtual.Float(1.12f, 1f, 0.12f,
                    s => { if (endlessTitleLabel.panel != null) endlessTitleLabel.style.scale = new Scale(new Vector3(s, s, 1f)); }));
            }

            if (resultCoinPill != null)
            {
                clearCelebrationSeq.Join(DOVirtual.Float(260f, 0f, 0.30f,
                    x => { if (resultCoinPill.panel != null) resultCoinPill.style.translate = new Translate(x, 0f); }).SetEase(Ease.OutBack));
            }

            if (resultSuccessImage != null && victoryBannerSprite != null)
            {
                resultSuccessImage.style.scale = new Scale(Vector3.zero);
                clearCelebrationSeq.Join(DOVirtual.Float(0f, 1.12f, 0.26f,
                    s => { if (resultSuccessImage.panel != null) resultSuccessImage.style.scale = new Scale(new Vector3(s, s, 1f)); }).SetEase(Ease.OutBack));
                clearCelebrationSeq.Append(DOVirtual.Float(1.12f, 1f, 0.12f,
                    s => { if (resultSuccessImage.panel != null) resultSuccessImage.style.scale = new Scale(new Vector3(s, s, 1f)); }));
            }

            // 2. Pop large 5 stars left-to-right
            int earned = Mathf.Clamp(summary.starsEarned, 0, 5);
            for (int i = 0; i < earned; i++)
            {
                int starIdx = i;
                clearCelebrationSeq.AppendInterval(0.14f);
                clearCelebrationSeq.AppendCallback(() =>
                {
                    VisualElement star = resultStars[starIdx];
                    if (star == null || star.panel == null) return;
                    star.RemoveFromClassList(ResultStarEmptyClass);
                    CoinFlyEffect.TriggerLightHaptic(22);
                    SoundManager.Instance?.PlaySFX(SfxType.CoinTick, pitch: 0.92f + starIdx * 0.11f, volumeMultiplier: 0.95f);

                    Sequence sSeq = DOTween.Sequence().SetUpdate(true);
                    sSeq.Append(DOVirtual.Float(0.2f, 1.52f, 0.14f, s => { if (star.panel != null) star.style.scale = new Scale(new Vector3(s, s, 1f)); }).SetEase(Ease.OutBack));
                    sSeq.Append(DOVirtual.Float(1.52f, 1f, 0.12f, s => { if (star.panel != null) star.style.scale = new Scale(new Vector3(s, s, 1f)); }).SetEase(Ease.InOutQuad));
                });
            }

            // 3. Fly Clear Reward coins first, then stamp & convert unplaced units
            clearCelebrationSeq.AppendInterval(0.24f);
            clearCelebrationSeq.AppendCallback(() =>
            {
                Vector2 clearStart = clearRewardOrigin != null && clearRewardOrigin.panel != null
                    ? clearRewardOrigin.worldBound.center
                    : new Vector2(540f, 960f);

                if (summary.clearCoins > 0)
                {
                    CoinFlyEffect.Play(
                        resultOverlay,
                        clearStart,
                        resultCoinPill,
                        resultCoinLabel,
                        coinsBeforeClear,
                        coinsAfterClearOnly,
                        visualCoinCount: 10,
                        onComplete: () => PlayUnplacedUnitStampSequence(summary, coinsAfterClearOnly, coinsAfterGrant)
                    );
                }
                else
                {
                    PlayUnplacedUnitStampSequence(summary, coinsAfterClearOnly, coinsAfterGrant);
                }
            });
        }

        private void PlayUnplacedUnitStampSequence(StageRewardSummary summary, int fromCoins, int toCoins)
        {
            if (resultOverlay == null || resultOverlay.panel == null) return;

            if (summary.unplacedUnitCount <= 0 || summary.unplacedUnitBonusCoins <= 0 || summary.unplacedUnits == null || resultUnitStampRow == null)
            {
                if (resultCoinLabel != null) resultCoinLabel.text = $"{toCoins:N0}";
                return;
            }

            resultUnitStampRow.Clear();
            List<Sprite> stampSprites = new List<Sprite>();
            for (int i = 0; i < summary.unplacedUnits.Count; i++)
            {
                UnplacedUnitBonusEntry entry = summary.unplacedUnits[i];
                for (int c = 0; c < entry.count && stampSprites.Count < 16; c++)
                    stampSprites.Add(entry.thumbnailSprite);
            }

            if (stampSprites.Count == 0)
            {
                if (resultCoinLabel != null) resultCoinLabel.text = $"{toCoins:N0}";
                return;
            }

            List<VisualElement> stampElements = new List<VisualElement>(stampSprites.Count);
            for (int i = 0; i < stampSprites.Count; i++)
            {
                VisualElement stamp = new VisualElement { pickingMode = PickingMode.Ignore };
                stamp.AddToClassList("result-unit-stamp");
                if (i > 0) stamp.style.marginLeft = -18f;
                stamp.style.opacity = 0f;
                stamp.style.scale = new Scale(new Vector3(2.2f, 2.2f, 1f));

                if (stampSprites[i] != null)
                {
                    VisualElement thumb = new VisualElement { pickingMode = PickingMode.Ignore };
                    thumb.AddToClassList("result-unit-stamp-img");
                    thumb.style.backgroundImage = new StyleBackground(stampSprites[i]);
                    stamp.Add(thumb);
                }

                resultUnitStampRow.Add(stamp);
                stampElements.Add(stamp);
            }

            unitStampSeq?.Kill();
            unitStampSeq = DOTween.Sequence().SetUpdate(true);

            // Phase A: Stamp thumbnails left-to-right with overlapping horizontal stack
            for (int i = 0; i < stampElements.Count; i++)
            {
                int idx = i;
                VisualElement el = stampElements[idx];
                unitStampSeq.AppendInterval(idx == 0 ? 0.05f : 0.065f);
                unitStampSeq.AppendCallback(() =>
                {
                    if (el == null || el.panel == null) return;
                    el.style.opacity = 1f;
                    SoundManager.Instance?.PlaySFX(SfxType.CoinTick, pitch: 0.90f + Mathf.Min(idx * 0.05f, 0.55f), volumeMultiplier: 0.85f);
                    CoinFlyEffect.TriggerLightHaptic(12);

                    DOVirtual.Float(2.1f, 1f, 0.14f, s =>
                    {
                        if (el.panel != null) el.style.scale = new Scale(new Vector3(s, s, 1f));
                    }).SetEase(Ease.OutBack).SetUpdate(true);
                });
            }

            // Phase B: Transform stamps into coins and fly them into top-right Coin Pill
            unitStampSeq.AppendInterval(0.30f);
            unitStampSeq.AppendCallback(() =>
            {
                if (resultOverlay == null || resultOverlay.panel == null) return;

                for (int i = 0; i < stampElements.Count; i++)
                {
                    VisualElement el = stampElements[i];
                    float delay = i * 0.03f;
                    DOVirtual.DelayedCall(delay, () =>
                    {
                        if (el == null || el.panel == null) return;
                        DOVirtual.Float(1f, 0f, 0.18f, t =>
                        {
                            if (el.panel != null)
                            {
                                el.style.scale = new Scale(new Vector3(t, t, 1f));
                                el.style.opacity = t;
                            }
                        }).SetEase(Ease.InBack).SetUpdate(true);
                    }, ignoreTimeScale: true);
                }

                Vector2 stampOrigin = resultUnitStampRow.panel != null
                    ? resultUnitStampRow.worldBound.center
                    : new Vector2(540f, 1080f);

                int coinVisuals = Mathf.Clamp(stampElements.Count + 4, 6, 16);
                CoinFlyEffect.Play(
                    resultOverlay,
                    stampOrigin,
                    resultCoinPill,
                    resultCoinLabel,
                    fromCoins,
                    toCoins,
                    visualCoinCount: coinVisuals
                );
            });
        }

        private void HandleDefeatOrFinalResult(StageRewardSummary summary)
        {
            HideUnitRemoveButton();
            if (resultOverlay == null || resultOverlay.panel == null) return;
            if (summary.isStageCleared) return;

            // Yield 1 frame via Coroutine (works even when Time.timeScale == 0) to prevent RepaintPanels assert
            StartCoroutine(ShowDefeatNextFrame(summary));
        }

        private IEnumerator ShowDefeatNextFrame(StageRewardSummary summary)
        {
            yield return null;
            ShowDefeatInternal(summary);
        }

        private void ShowDefeatInternal(StageRewardSummary summary)
        {
            if (resultOverlay == null || resultOverlay.panel == null) return;

            heartHitSeq?.Kill();
            barShakeSeq?.Kill();
            clearCelebrationSeq?.Kill();
            unitStampSeq?.Kill();

            resultOverlay.RemoveFromClassList(HideClass);
            resultOverlay.BringToFront();

            if (endlessChoicePanel != null) endlessChoicePanel.style.display = DisplayStyle.None;
            if (resultCoinPill != null) resultCoinPill.style.display = DisplayStyle.None;
            if (finalResultPanel != null)
            {
                finalResultPanel.style.display = DisplayStyle.Flex;
                finalResultPanel.style.scale = new Scale(new Vector3(0.6f, 0.6f, 1f));
                DOVirtual.Float(0.6f, 1f, 0.28f, s =>
                {
                    if (finalResultPanel != null && finalResultPanel.panel != null)
                        finalResultPanel.style.scale = new Scale(new Vector3(s, s, 1f));
                }).SetEase(Ease.OutBack).SetUpdate(true);
            }

            string waveWord = GetText("play_wave", "WAVE");
            if (resultTitleLabel != null)
                resultTitleLabel.text = GetText("result_defeat", "GAME OVER");
            if (resultWaveLabel != null)
                resultWaveLabel.text = $"{waveWord} {summary.reachedWave} / {summary.targetWave}";
            if (resultRetryBtn != null)
                resultRetryBtn.text = GetText("pause_restart", "RETRY");
            if (resultLobbyBtn != null)
                resultLobbyBtn.text = GetText("pause_lobby", "LOBBY");
        }
        #endregion

        #region Input Handlers
        private void OnPauseButtonClicked()
        {
            SoundManager.Instance?.PlaySFX(SfxType.ButtonClick);
            ResolveGameManager()?.PauseGame();
        }

        private void OnEndlessContinueClicked()
        {
            SoundManager.Instance?.PlaySFX(SfxType.ButtonClick);
            clearCelebrationSeq?.Kill();
            unitStampSeq?.Kill();
            resultOverlay?.AddToClassList(HideClass);
            ResolveGameManager()?.ContinueEndlessMode();
        }

        private void OnClearExitClicked()
        {
            SoundManager.Instance?.PlaySFX(SfxType.ButtonClick);
            clearCelebrationSeq?.Kill();
            unitStampSeq?.Kill();
            ResolveGameManager()?.FinishStageAndGoToLobby();
        }

        private void OnRestartClicked()
        {
            SoundManager.Instance?.PlaySFX(SfxType.ButtonClick);
            ResolveGameManager()?.RestartStage();
        }

        private void OnLobbyClicked()
        {
            SoundManager.Instance?.PlaySFX(SfxType.ButtonClick);
            ResolveGameManager()?.GoToLobby();
        }

        private static string GetText(string key, string fallback)
        {
            if (UIManager.Instance == null) return fallback;
            string t = UIManager.Instance.GetText(key);
            return string.IsNullOrEmpty(t) || t.StartsWith("#") ? fallback : t;
        }
        #endregion
    }
}
