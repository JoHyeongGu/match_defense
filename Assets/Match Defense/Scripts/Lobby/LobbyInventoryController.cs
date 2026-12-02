using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using MatchDefense.Defense;
using MatchDefense.Tutorial;
using MatchDefense.UI;

namespace MatchDefense.Lobby
{
    public class LobbyInventoryController
    {
        private VisualElement _pageRoot;
        private VisualElement _equipSlotsContainer;
        private VisualElement _ownedGridContainer;

        private VisualElement _detailPanel;
        private VisualElement _detailIcon;
        private Label _detailNameLabel;
        private Label _detailLevelLabel;
        private Label _detailStatsLabel;
        private VisualElement _detailStackFill;
        private Label _detailStackLabel;
        private Button _equipToggleBtn;
        private Button _upgradeBtn;

        private string _selectedUnitId;

        // Drag & drop state (equip from owned grid OR reorder equipped slots)
        private readonly List<VisualElement> _equipSlotElements = new List<VisualElement>();
        private bool _isPointerDown;
        private bool _isDragging;
        private int _dragPointerId = -1;
        private string _dragUnitId;
        private int _dragFromEquipSlot = -1;
        private Vector2 _dragStartPos;
        private VisualElement _dragGhost;

        public void Bind(VisualElement inventoryPageRoot)
        {
            Unbind();
            _pageRoot = inventoryPageRoot;
            if (_pageRoot == null) return;

            _equipSlotsContainer = _pageRoot.Q<VisualElement>("equip-slots-row");
            _ownedGridContainer = _pageRoot.Q<VisualElement>("owned-units-grid");

            ScrollView ownedScroll = _pageRoot.Q<ScrollView>();
            if (ownedScroll != null)
            {
                ownedScroll.verticalScrollerVisibility = ScrollerVisibility.Hidden;
                ownedScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            }

            _detailPanel = _pageRoot.Q<VisualElement>("inven-detail-panel");
            _detailIcon = _pageRoot.Q<VisualElement>("detail-unit-icon");
            _detailNameLabel = _pageRoot.Q<Label>("detail-unit-name");
            _detailLevelLabel = _pageRoot.Q<Label>("detail-unit-level");
            _detailStatsLabel = _pageRoot.Q<Label>("detail-unit-stats");
            _detailStackFill = _pageRoot.Q<VisualElement>("detail-stack-fill");
            _detailStackLabel = _pageRoot.Q<Label>("detail-unit-stack");
            _equipToggleBtn = _pageRoot.Q<Button>("detail-equip-btn");
            _upgradeBtn = _pageRoot.Q<Button>("detail-upgrade-btn");

            if (_equipToggleBtn != null) _equipToggleBtn.clicked += OnEquipToggleClicked;
            if (_upgradeBtn != null) _upgradeBtn.clicked += OnUpgradeClicked;

            _pageRoot.RegisterCallback<PointerMoveEvent>(OnGlobalPointerMove, TrickleDown.TrickleDown);
            _pageRoot.RegisterCallback<PointerUpEvent>(OnGlobalPointerUp, TrickleDown.TrickleDown);
            _pageRoot.RegisterCallback<PointerCancelEvent>(OnGlobalPointerCancel, TrickleDown.TrickleDown);

            if (ProgramManager.Instance != null)
            {
                ProgramManager.Instance.OnInventoryChanged += RefreshAll;
                ProgramManager.Instance.OnCoinsChanged += HandleCoinsChanged;
            }

            if (UIManager.Instance != null)
                UIManager.Instance.OnLanguageChanged += RefreshAll;

            RefreshAll();
        }

        public void Unbind()
        {
            CancelDrag();

            if (_pageRoot != null)
            {
                _pageRoot.UnregisterCallback<PointerMoveEvent>(OnGlobalPointerMove, TrickleDown.TrickleDown);
                _pageRoot.UnregisterCallback<PointerUpEvent>(OnGlobalPointerUp, TrickleDown.TrickleDown);
                _pageRoot.UnregisterCallback<PointerCancelEvent>(OnGlobalPointerCancel, TrickleDown.TrickleDown);
            }

            if (_equipToggleBtn != null) _equipToggleBtn.clicked -= OnEquipToggleClicked;
            if (_upgradeBtn != null) _upgradeBtn.clicked -= OnUpgradeClicked;

            if (ProgramManager.Instance != null)
            {
                ProgramManager.Instance.OnInventoryChanged -= RefreshAll;
                ProgramManager.Instance.OnCoinsChanged -= HandleCoinsChanged;
            }

            if (UIManager.Instance != null)
                UIManager.Instance.OnLanguageChanged -= RefreshAll;

            _equipSlotElements.Clear();
            _pageRoot = null;
        }

        private void HandleCoinsChanged(int coins) => RefreshDetailPanel();

        public void RefreshAll()
        {
            if (ProgramManager.Instance == null || _pageRoot == null) return;

            var owned = ProgramManager.Instance.GetAllOwnedUnits();
            bool isEquipTutorial = TutorialManager.Instance != null && TutorialManager.Instance.IsTutorialRunning;

            if (isEquipTutorial)
            {
                for (int i = 0; i < owned.Count; i++)
                {
                    if (!ProgramManager.Instance.IsUnitEquipped(owned[i].unitId))
                    {
                        _selectedUnitId = owned[i].unitId;
                        break;
                    }
                }
            }

            if (string.IsNullOrEmpty(_selectedUnitId) && owned.Count > 0)
                _selectedUnitId = owned[owned.Count - 1].unitId;

            RebuildEquipSlots();
            RebuildOwnedGrid();
            RefreshDetailPanel();
        }

        private void RebuildEquipSlots()
        {
            if (_equipSlotsContainer == null || ProgramManager.Instance == null) return;
            _equipSlotsContainer.Clear();
            _equipSlotElements.Clear();

            IReadOnlyList<string> equippedIds = ProgramManager.Instance.GetEquippedUnitIds();

            for (int i = 0; i < ProgramManager.MaxEquipSlots; i++)
            {
                int slotIndex = i;
                string unitId = i < equippedIds.Count ? equippedIds[i] : string.Empty;
                UnitCatalogEntry entry = ProgramManager.Instance.GetUnitCatalogEntry(unitId);
                OwnedUnitRecord record = ProgramManager.Instance.GetOwnedUnit(unitId);

                VisualElement slot = new VisualElement();
                slot.AddToClassList("inven-equip-slot");
                if (entry == null) slot.AddToClassList("inven-equip-slot--empty");
                if (!string.IsNullOrEmpty(unitId) && unitId == _selectedUnitId)
                {
                    slot.style.borderTopWidth = slot.style.borderBottomWidth =
                        slot.style.borderLeftWidth = slot.style.borderRightWidth = 6f;
                    Color selCol = new Color(1f, 0.85f, 0.30f, 1f);
                    slot.style.borderTopColor = slot.style.borderBottomColor =
                        slot.style.borderLeftColor = slot.style.borderRightColor = selCol;
                }

                if (entry != null)
                {
                    VisualElement icon = new VisualElement { pickingMode = PickingMode.Ignore };
                    icon.AddToClassList("inven-slot-icon");
                    Sprite sp = GetUnitSprite(entry);
                    if (sp != null) icon.style.backgroundImage = new StyleBackground(sp);
                    slot.Add(icon);

                    Label lvLabel = new Label($"Lv.{record?.level ?? 1}") { pickingMode = PickingMode.Ignore };
                    lvLabel.AddToClassList("inven-slot-level");
                    slot.Add(lvLabel);

                    string capturedId = unitId;
                    slot.RegisterCallback<PointerDownEvent>(evt =>
                    {
                        if (evt.button != 0) return;
                        BeginPotentialDrag(evt, capturedId, fromEquipSlot: slotIndex);
                    });
                }
                else
                {
                    Label plusLabel = new Label("+") { pickingMode = PickingMode.Ignore };
                    plusLabel.AddToClassList("inven-slot-plus");
                    slot.Add(plusLabel);

                    slot.RegisterCallback<ClickEvent>(_ =>
                    {
                        if (!string.IsNullOrEmpty(_selectedUnitId))
                        {
                            if (ProgramManager.Instance.EquipUnit(slotIndex, _selectedUnitId))
                            {
                                SoundManager.Instance?.PlaySFX(SfxType.ButtonClick);
                                TutorialManager.Instance?.NotifyUnitEquipped();
                            }
                        }
                    });
                }

                _equipSlotsContainer.Add(slot);
                _equipSlotElements.Add(slot);
            }
        }

        private void RebuildOwnedGrid()
        {
            if (_ownedGridContainer == null || ProgramManager.Instance == null) return;
            _ownedGridContainer.Clear();

            IReadOnlyList<OwnedUnitRecord> ownedList = ProgramManager.Instance.GetAllOwnedUnits();
            for (int i = 0; i < ownedList.Count; i++)
            {
                OwnedUnitRecord rec = ownedList[i];
                UnitCatalogEntry entry = ProgramManager.Instance.GetUnitCatalogEntry(rec.unitId);
                if (entry == null) continue;

                bool isEquipped = ProgramManager.Instance.IsUnitEquipped(rec.unitId);
                bool isSelected = rec.unitId == _selectedUnitId;
                int reqStacks = entry.GetRequiredStacksForNextLevel(rec.level);
                bool isMaxLv = rec.level >= entry.maxLevel;

                VisualElement card = new VisualElement();
                card.AddToClassList("inven-unit-card");
                if (isEquipped) card.AddToClassList("inven-unit-card--equipped");
                if (isSelected) card.AddToClassList("inven-unit-card--selected");

                VisualElement icon = new VisualElement { pickingMode = PickingMode.Ignore };
                icon.AddToClassList("inven-card-icon");
                Sprite sp = GetUnitSprite(entry);
                if (sp != null) icon.style.backgroundImage = new StyleBackground(sp);
                card.Add(icon);

                Label lvBadge = new Label($"Lv.{rec.level}") { pickingMode = PickingMode.Ignore };
                lvBadge.AddToClassList("inven-card-level");
                card.Add(lvBadge);

                Label stackBadge = new Label(isMaxLv ? "MAX" : $"{rec.stackCount} / {reqStacks}") { pickingMode = PickingMode.Ignore };
                stackBadge.AddToClassList("inven-card-stack");
                if (!isMaxLv && rec.stackCount >= reqStacks)
                    stackBadge.AddToClassList("inven-card-stack--ready");
                card.Add(stackBadge);

                if (isEquipped)
                {
                    Label eqTag = new Label("E") { pickingMode = PickingMode.Ignore };
                    eqTag.AddToClassList("inven-equipped-badge");
                    card.Add(eqTag);
                }

                string capturedId = rec.unitId;
                card.RegisterCallback<PointerDownEvent>(evt =>
                {
                    if (evt.button != 0) return;
                    BeginPotentialDrag(evt, capturedId, fromEquipSlot: -1);
                });

                _ownedGridContainer.Add(card);
            }
        }

        #region Drag & Drop Equip / Reorder
        private void BeginPotentialDrag(PointerDownEvent evt, string unitId, int fromEquipSlot)
        {
            _isPointerDown = true;
            _isDragging = false;
            _dragPointerId = evt.pointerId;
            _dragUnitId = unitId;
            _dragFromEquipSlot = fromEquipSlot;
            _dragStartPos = evt.position;
        }

        private void OnGlobalPointerMove(PointerMoveEvent evt)
        {
            if (!_isPointerDown || evt.pointerId != _dragPointerId || string.IsNullOrEmpty(_dragUnitId)) return;

            Vector2 pos = evt.position;
            if (!_isDragging)
            {
                if (Vector2.Distance(pos, _dragStartPos) < 18f) return;
                StartDragGhost(_dragUnitId, pos);
                _isDragging = true;
            }

            if (_dragGhost != null)
            {
                Vector2 localPos = _pageRoot.WorldToLocal(pos);
                _dragGhost.style.left = localPos.x - 56f;
                _dragGhost.style.top = localPos.y - 56f;
            }

            HighlightHoveredEquipSlot(pos);
        }

        private void OnGlobalPointerUp(PointerUpEvent evt)
        {
            if (!_isPointerDown || evt.pointerId != _dragPointerId) return;

            bool wasDragging = _isDragging;
            string unitId = _dragUnitId;
            int fromSlot = _dragFromEquipSlot;
            Vector2 dropPos = evt.position;

            CancelDrag();

            if (!wasDragging)
            {
                // Treat as a tap/select
                if (!string.IsNullOrEmpty(unitId))
                {
                    _selectedUnitId = unitId;
                    SoundManager.Instance?.PlaySFX(SfxType.ButtonClick);
                    RefreshAll();
                }
                return;
            }

            int targetSlot = FindEquipSlotUnderPointer(dropPos);
            if (targetSlot >= 0 && ProgramManager.Instance != null && !string.IsNullOrEmpty(unitId))
            {
                if (ProgramManager.Instance.EquipUnit(targetSlot, unitId))
                {
                    _selectedUnitId = unitId;
                    SoundManager.Instance?.PlaySFX(SfxType.UnitPlace);
                    CoinFlyEffect.TriggerLightHaptic(20);
                    TutorialManager.Instance?.NotifyUnitEquipped();
                }
            }
            else if (fromSlot >= 0 && targetSlot < 0 && ProgramManager.Instance != null)
            {
                // Dragging an equipped slot downward out of the equip bar unequips it (if >1 equipped)
                if (_equipSlotsContainer != null && dropPos.y > _equipSlotsContainer.worldBound.yMax + 40f)
                {
                    if (ProgramManager.Instance.UnequipSlot(fromSlot))
                        SoundManager.Instance?.PlaySFX(SfxType.ButtonClick);
                }
            }
        }

        private void OnGlobalPointerCancel(PointerCancelEvent evt)
        {
            if (!_isPointerDown || evt.pointerId != _dragPointerId) return;
            CancelDrag();
        }

        private void StartDragGhost(string unitId, Vector2 worldPos)
        {
            if (_pageRoot == null || ProgramManager.Instance == null) return;
            UnitCatalogEntry entry = ProgramManager.Instance.GetUnitCatalogEntry(unitId);
            Sprite sp = GetUnitSprite(entry);

            _dragGhost = new VisualElement { pickingMode = PickingMode.Ignore };
            _dragGhost.style.position = Position.Absolute;
            _dragGhost.style.width = 112f;
            _dragGhost.style.height = 112f;
            _dragGhost.style.borderTopLeftRadius = _dragGhost.style.borderTopRightRadius =
                _dragGhost.style.borderBottomLeftRadius = _dragGhost.style.borderBottomRightRadius = 22f;
            _dragGhost.style.backgroundColor = new Color(0.55f, 0.30f, 0.14f, 0.92f);
            _dragGhost.style.borderTopWidth = _dragGhost.style.borderBottomWidth =
                _dragGhost.style.borderLeftWidth = _dragGhost.style.borderRightWidth = 4f;
            Color gold = new Color(1f, 0.84f, 0.32f, 1f);
            _dragGhost.style.borderTopColor = _dragGhost.style.borderBottomColor =
                _dragGhost.style.borderLeftColor = _dragGhost.style.borderRightColor = gold;

            if (sp != null)
            {
                _dragGhost.style.backgroundImage = new StyleBackground(sp);
                _dragGhost.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Contain);
            }

            Vector2 localPos = _pageRoot.WorldToLocal(worldPos);
            _dragGhost.style.left = localPos.x - 56f;
            _dragGhost.style.top = localPos.y - 56f;

            _pageRoot.Add(_dragGhost);
        }

        private void HighlightHoveredEquipSlot(Vector2 worldPos)
        {
            int hovered = FindEquipSlotUnderPointer(worldPos);
            for (int i = 0; i < _equipSlotElements.Count; i++)
            {
                if (_equipSlotElements[i] == null) continue;
                _equipSlotElements[i].style.scale = (i == hovered)
                    ? new Scale(new Vector3(1.1f, 1.1f, 1f))
                    : new Scale(Vector3.one);
            }
        }

        private int FindEquipSlotUnderPointer(Vector2 worldPos)
        {
            for (int i = 0; i < _equipSlotElements.Count; i++)
            {
                if (_equipSlotElements[i] != null && _equipSlotElements[i].worldBound.Contains(worldPos))
                    return i;
            }
            return -1;
        }

        private void CancelDrag()
        {
            _isPointerDown = false;
            _isDragging = false;
            _dragPointerId = -1;
            _dragUnitId = null;
            _dragFromEquipSlot = -1;

            if (_dragGhost != null)
            {
                _dragGhost.RemoveFromHierarchy();
                _dragGhost = null;
            }

            for (int i = 0; i < _equipSlotElements.Count; i++)
            {
                if (_equipSlotElements[i] != null)
                    _equipSlotElements[i].style.scale = new Scale(Vector3.one);
            }
        }
        #endregion

        private void RefreshDetailPanel()
        {
            if (_detailPanel == null || ProgramManager.Instance == null) return;

            UnitCatalogEntry entry = ProgramManager.Instance.GetUnitCatalogEntry(_selectedUnitId);
            OwnedUnitRecord rec = ProgramManager.Instance.GetOwnedUnit(_selectedUnitId);
            if (entry == null || rec == null)
            {
                _detailPanel.style.display = DisplayStyle.None;
                return;
            }

            _detailPanel.style.display = DisplayStyle.Flex;

            if (_detailIcon != null)
            {
                Sprite sp = GetUnitSprite(entry);
                _detailIcon.style.backgroundImage = sp != null ? new StyleBackground(sp) : StyleKeyword.None;
            }

            if (_detailNameLabel != null)
                _detailNameLabel.text = GetText(entry.nameLocalizationKey, entry.unitId);

            if (_detailLevelLabel != null)
                _detailLevelLabel.text = $"Lv.{rec.level} / {entry.maxLevel}";

            if (_detailStatsLabel != null)
            {
                float baseDmg = 1f;
                float baseCd = 1f;
                if (entry.unitPrefab != null && entry.unitPrefab.TryGetComponent(out Unit prefabUnit))
                {
                    baseDmg = prefabUnit.damage;
                    baseCd = prefabUnit.cooldown;
                }

                float finalDmg = baseDmg + Mathf.Max(0, rec.level - 1) * entry.bonusDamagePerLevel;
                float cdMult = Mathf.Clamp(1f - Mathf.Max(0, rec.level - 1) * entry.cooldownReduceRatePerLevel, 0.4f, 1f);
                float finalCd = Mathf.Max(0.15f, baseCd * cdMult);
                float atkPerSec = 1f / finalCd;

                string atkLabel = GetText("stat_atk", "ATK");
                string spdLabel = GetText("stat_atk_spd", "ATK SPD");
                _detailStatsLabel.text = $"{atkLabel} {finalDmg:0.0}  |  {spdLabel} {atkPerSec:0.00}/s";
            }

            int reqStacks = entry.GetRequiredStacksForNextLevel(rec.level);
            int coinCost = entry.GetUpgradeCoinCost(rec.level);
            bool isMaxLevel = rec.level >= entry.maxLevel;

            float stackRatio = isMaxLevel ? 1f : Mathf.Clamp01((float)rec.stackCount / Mathf.Max(1, reqStacks));
            if (_detailStackFill != null)
            {
                _detailStackFill.style.width = Length.Percent(stackRatio * 100f);
                _detailStackFill.EnableInClassList("detail-stack-bar-fill--ready", !isMaxLevel && rec.stackCount >= reqStacks);
            }

            if (_detailStackLabel != null)
            {
                _detailStackLabel.text = isMaxLevel
                    ? "MAX LEVEL"
                    : $"{rec.stackCount} / {reqStacks}";
            }

            bool isEquipped = ProgramManager.Instance.IsUnitEquipped(_selectedUnitId);
            if (_equipToggleBtn != null)
            {
                _equipToggleBtn.text = isEquipped
                    ? GetText("inven_unequip", "UNEQUIP")
                    : GetText("inven_equip", "EQUIP");
                _equipToggleBtn.EnableInClassList("detail-btn--unequip", isEquipped);
            }

            if (_upgradeBtn != null)
            {
                bool canUpgrade = ProgramManager.Instance.CanUpgradeUnit(_selectedUnitId);
                _upgradeBtn.SetEnabled(canUpgrade);
                _upgradeBtn.text = isMaxLevel
                    ? "MAX"
                    : $"{GetText("inven_upgrade", "UPGRADE")} ({coinCost:N0})";
            }
        }

        private void OnEquipToggleClicked()
        {
            if (ProgramManager.Instance == null || string.IsNullOrEmpty(_selectedUnitId)) return;

            int equippedSlot = ProgramManager.Instance.GetEquippedSlotIndex(_selectedUnitId);
            if (equippedSlot >= 0)
            {
                if (ProgramManager.Instance.UnequipSlot(equippedSlot))
                    SoundManager.Instance?.PlaySFX(SfxType.ButtonClick);
            }
            else
            {
                int emptySlot = ProgramManager.Instance.FindFirstEmptyEquipSlot();
                int targetSlot = emptySlot >= 0 ? emptySlot : (ProgramManager.MaxEquipSlots - 1);
                if (ProgramManager.Instance.EquipUnit(targetSlot, _selectedUnitId))
                {
                    SoundManager.Instance?.PlaySFX(SfxType.ButtonClick);
                    TutorialManager.Instance?.NotifyUnitEquipped();
                }
            }
        }

        private void OnUpgradeClicked()
        {
            if (ProgramManager.Instance == null || string.IsNullOrEmpty(_selectedUnitId)) return;
            if (ProgramManager.Instance.TryUpgradeUnit(_selectedUnitId))
                SoundManager.Instance?.PlaySFX(SfxType.UpgradeSuccess);
        }

        private static Sprite GetUnitSprite(UnitCatalogEntry entry)
        {
            if (entry == null) return null;
            return entry.thumbnailSprite != null ? entry.thumbnailSprite : entry.itemVisual.defaultSprite;
        }

        private static string GetText(string key, string fallback)
        {
            if (UIManager.Instance == null) return fallback;
            string t = UIManager.Instance.GetText(key);
            return string.IsNullOrEmpty(t) || t.StartsWith("#") ? fallback : t;
        }
    }
}
