using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using DG.Tweening;
using MatchDefense.UI;
using MatchDefense.Tutorial;

namespace MatchDefense.Lobby
{
    public class LobbyQuestController
    {
        private VisualElement _pageRoot;
        private VisualElement _lobbyRoot;
        private VisualElement _coinPill;
        private Label _coinLabel;
        private ScrollView _scrollView;
        private VisualElement _questListContainer;
        private bool _isAnimatingClaim;
        private string _newlyUnlockedQuestId;

        public void Bind(
            VisualElement questPageRoot,
            VisualElement lobbyRoot,
            VisualElement coinPill,
            Label coinLabel)
        {
            Unbind();
            _pageRoot = questPageRoot;
            _lobbyRoot = lobbyRoot;
            _coinPill = coinPill;
            _coinLabel = coinLabel;
            if (_pageRoot == null) return;

            _scrollView = _pageRoot.Q<ScrollView>();
            if (_scrollView != null)
            {
                _scrollView.verticalScrollerVisibility = ScrollerVisibility.Hidden;
                _scrollView.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
                _scrollView.touchScrollBehavior = ScrollView.TouchScrollBehavior.Clamped;
            }

            _questListContainer = _pageRoot.Q<VisualElement>("quest-list-container");

            if (ProgramManager.Instance != null)
                ProgramManager.Instance.OnQuestsChanged += HandleQuestsChanged;

            if (UIManager.Instance != null)
                UIManager.Instance.OnLanguageChanged += RefreshAll;

            RefreshAll();
        }

        public void Unbind()
        {
            if (ProgramManager.Instance != null)
                ProgramManager.Instance.OnQuestsChanged -= HandleQuestsChanged;

            if (UIManager.Instance != null)
                UIManager.Instance.OnLanguageChanged -= RefreshAll;

            _isAnimatingClaim = false;
            _newlyUnlockedQuestId = null;
            _pageRoot = null;
            _lobbyRoot = null;
            _coinPill = null;
            _coinLabel = null;
            _scrollView = null;
            _questListContainer = null;
        }

        private void HandleQuestsChanged()
        {
            if (_isAnimatingClaim) return;
            RefreshAll();
        }

        public void RefreshAll()
        {
            if (_questListContainer == null || ProgramManager.Instance == null) return;

            _questListContainer.Clear();
            IReadOnlyList<QuestDefinition> defs = ProgramManager.Instance.QuestDefinitions;
            if (defs == null) return;

            List<QuestDefinition> readyList = new List<QuestDefinition>();
            List<QuestDefinition> ongoingList = new List<QuestDefinition>();
            List<QuestDefinition> claimedList = new List<QuestDefinition>();

            for (int i = 0; i < defs.Count; i++)
            {
                QuestDefinition def = defs[i];
                if (def == null) continue;
                if (!ProgramManager.Instance.IsQuestUnlocked(def)) continue;

                QuestProgressRecord rec = ProgramManager.Instance.GetQuestProgress(def.questId);
                if (rec.isClaimed)
                    claimedList.Add(def);
                else if (rec.currentCount >= def.targetCount)
                    readyList.Add(def);
                else
                    ongoingList.Add(def);
            }

            List<QuestDefinition> ordered = new List<QuestDefinition>(readyList.Count + ongoingList.Count + claimedList.Count);
            ordered.AddRange(readyList);
            ordered.AddRange(ongoingList);
            ordered.AddRange(claimedList);

            bool taggedFirstReady = false;
            for (int i = 0; i < ordered.Count; i++)
            {
                QuestDefinition def = ordered[i];
                QuestProgressRecord rec = ProgramManager.Instance.GetQuestProgress(def.questId);
                bool isCompleted = rec.currentCount >= def.targetCount;
                bool isClaimed = rec.isClaimed;

                VisualElement card = BuildQuestCard(def, rec, isCompleted, isClaimed, ref taggedFirstReady);
                _questListContainer.Add(card);

                if (!string.IsNullOrEmpty(_newlyUnlockedQuestId) && def.questId == _newlyUnlockedQuestId)
                {
                    card.style.translate = new Translate(Length.Percent(100), 0);
                    card.style.opacity = 0f;
                    DOVirtual.Float(100f, 0f, 0.32f, x =>
                    {
                        if (card.panel != null) card.style.translate = new Translate(Length.Percent(x), 0);
                    }).SetEase(Ease.OutCubic).SetUpdate(true);
                    DOVirtual.Float(0f, 1f, 0.25f, a =>
                    {
                        if (card.panel != null) card.style.opacity = a;
                    }).SetUpdate(true);
                }
            }

            _newlyUnlockedQuestId = null;
        }

        private VisualElement BuildQuestCard(
            QuestDefinition def,
            QuestProgressRecord rec,
            bool isCompleted,
            bool isClaimed,
            ref bool taggedFirstReady)
        {
            VisualElement card = new VisualElement();
            card.AddToClassList("quest-card");
            if (isClaimed) card.AddToClassList("quest-card--claimed");
            else if (isCompleted) card.AddToClassList("quest-card--ready");

            VisualElement leftCol = new VisualElement();
            leftCol.AddToClassList("quest-left-col");

            Label titleLabel = new Label(GetText(def.titleLocalizationKey, def.fallbackTitle));
            titleLabel.AddToClassList("quest-item-title");
            leftCol.Add(titleLabel);

            VisualElement progressBg = new VisualElement();
            progressBg.AddToClassList("quest-progress-bg");

            float ratio = def.targetCount > 0 ? Mathf.Clamp01((float)rec.currentCount / def.targetCount) : 1f;
            VisualElement progressFill = new VisualElement();
            progressFill.AddToClassList("quest-progress-fill");
            progressFill.style.width = Length.Percent(ratio * 100f);
            progressBg.Add(progressFill);

            Label progressText = new Label($"{Mathf.Min(rec.currentCount, def.targetCount)} / {def.targetCount}");
            progressText.AddToClassList("quest-progress-text");
            progressBg.Add(progressText);

            leftCol.Add(progressBg);
            card.Add(leftCol);

            VisualElement rightCol = new VisualElement();
            rightCol.AddToClassList("quest-right-col");

            Label rewardLabel = new Label($"+{def.rewardCoins:N0}");
            rewardLabel.AddToClassList("quest-reward-label");
            rightCol.Add(rewardLabel);

            string capturedId = def.questId;
            Button claimBtn = new Button();
            claimBtn.AddToClassList("quest-claim-btn");

            if (isClaimed)
            {
                claimBtn.text = GetText("quest_claimed", "DONE");
                claimBtn.AddToClassList("quest-claim-btn--done");
                claimBtn.SetEnabled(false);
            }
            else if (isCompleted)
            {
                claimBtn.text = GetText("quest_claim", "CLAIM");
                claimBtn.AddToClassList("quest-claim-btn--ready");
                if (!taggedFirstReady)
                {
                    claimBtn.name = "quest-claim-ready-btn";
                    taggedFirstReady = true;
                }
                claimBtn.SetEnabled(true);
                claimBtn.clicked += () => OnClaimClicked(capturedId, card, claimBtn);
            }
            else
            {
                claimBtn.text = GetText("quest_in_progress", "ONGOING");
                claimBtn.AddToClassList("quest-claim-btn--locked");
                claimBtn.SetEnabled(false);
            }

            rightCol.Add(claimBtn);
            card.Add(rightCol);
            return card;
        }

        private void OnClaimClicked(string questId, VisualElement card, Button claimBtn)
        {
            if (_isAnimatingClaim || ProgramManager.Instance == null) return;

            int beforeCoins = ProgramManager.Instance.Coins;
            Vector2 startPos = claimBtn != null ? claimBtn.worldBound.center : new Vector2(540f, 960f);

            _isAnimatingClaim = true;
            if (!ProgramManager.Instance.TryClaimQuestReward(questId, out int reward, notifyCoinsImmediately: false))
            {
                _isAnimatingClaim = false;
                return;
            }

            _newlyUnlockedQuestId = FindNextUnlockedQuestId(questId);
            TutorialManager.Instance?.NotifyQuestClaimed();

            int afterCoins = ProgramManager.Instance.Coins;
            SoundManager.Instance?.PlaySFX(SfxType.QuestClaim);

            int coinParticles = Mathf.Clamp(reward / 40, 6, 14);
            CoinFlyEffect.Play(
                root: _lobbyRoot,
                startPos: startPos,
                targetCoinPill: _coinPill,
                coinLabel: _coinLabel,
                fromCoins: beforeCoins,
                toCoins: afterCoins,
                visualCoinCount: coinParticles
            );

            // Slide claimed card out to the right, then rebuild list with new quest sliding in from the right
            if (card != null && card.panel != null)
            {
                claimBtn?.SetEnabled(false);
                Sequence seq = DOTween.Sequence().SetUpdate(true);
                seq.Append(DOVirtual.Float(0f, 115f, 0.28f, x =>
                {
                    if (card.panel != null) card.style.translate = new Translate(Length.Percent(x), 0);
                }).SetEase(Ease.InBack));
                seq.Join(DOVirtual.Float(1f, 0f, 0.22f, a =>
                {
                    if (card.panel != null) card.style.opacity = a;
                }));
                seq.OnComplete(() =>
                {
                    _isAnimatingClaim = false;
                    RefreshAll();
                });
            }
            else
            {
                _isAnimatingClaim = false;
                RefreshAll();
            }
        }

        private static string FindNextUnlockedQuestId(string claimedQuestId)
        {
            if (ProgramManager.Instance == null) return null;
            IReadOnlyList<QuestDefinition> defs = ProgramManager.Instance.QuestDefinitions;
            if (defs == null) return null;

            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i] != null && defs[i].prerequisiteQuestId == claimedQuestId)
                    return defs[i].questId;
            }
            return null;
        }

        private static string GetText(string key, string fallback)
        {
            if (UIManager.Instance == null) return fallback;
            string t = UIManager.Instance.GetText(key);
            return string.IsNullOrEmpty(t) || t.StartsWith("#") ? fallback : t;
        }
    }
}
