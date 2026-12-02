using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using MatchDefense.UI;
using DG.Tweening;
using MatchDefense.Match;

namespace MatchDefense.Defense
{
    public class Enemy : Character
    {
        protected enum State { Walk, Die }

        [Header("<color=yellow>Stats</color>")]
        [SerializeField] protected float maxHP = 3f;
        protected float currentHP;
        public override bool IsAlive => !isDead && currentHP > 0f;

        [Header("<color=yellow>Enemy Identity</color>")]
        [SerializeField] private string enemyId = "enemy_normal";
        [SerializeField] private string nameLocalizationKey = "enemy_normal_name";
        [SerializeField] private string descLocalizationKey = "enemy_normal_desc";

        [Header("<color=yellow>Move</color>")]
        [SerializeField] private float speed = 1f;
        [SerializeField] private int leakDamage = 1;

        [Header("<color=yellow>Animation & Visual</color>")]
        [SerializeField] private int animIndex = 0;
        [SerializeField] protected Renderer bodyRenderer;

        [Header("<color=yellow>Audio</color>")]
        [SerializeField] protected AudioClip[] attackSfxClips;
        [SerializeField] [Range(0f, 1.5f)] protected float attackSfxVolume = 1f;
        [SerializeField] protected AudioClip[] dieSfxClips;
        [SerializeField] [Range(0f, 1.5f)] protected float dieSfxVolume = 1f;

        [Header("<color=yellow>HP Bar</color>")]
        [SerializeField] private Vector3 hpBarOffset = new Vector3(0, 1.5f, 0);

        public string EnemyId => enemyId;
        public string NameLocalizationKey => nameLocalizationKey;
        public string DescLocalizationKey => descLocalizationKey;
        public float CurrentSpeed => pathTween != null ? runtimeSpeed * pathTween.timeScale : runtimeSpeed;
        public float TraveledDistance { get; private set; }
        public float PathProgress => pathLength > 0.001f ? Mathf.Clamp01(TraveledDistance / pathLength) : 0f;

        public static event Action<Enemy> OnAnyEnemyDied;
        public event Action<Enemy> OnDied;

        protected virtual bool IsBossHpBar => false;
        protected Tween pathTween;
        protected bool isDead;
        protected bool hasReachedGoal;
        protected bool isUntargetable;

        private MaterialPropertyBlock propBlock;
        private Material customVatMaterialInstance;
        private float pathLength;
        private float startProgressOffset;
        private float runtimeSpeed;
        private Vector3 initialMeshScale;

        private float slowMultiplier = 1f;
        private readonly Dictionary<object, float> activeHasteSources = new Dictionary<object, float>();

        private Camera mainCam;
        private VisualElement hpBarRoot;
        private VisualElement hpBarFill;
        private Tween hpFillTween;
        private float hpBarWidth = 74f;
        private float hpBarHeight = 13f;
        private float currentHpFillRatio = 1f;
        private bool isHpBarActive = false;
        private Vector2 lastHpBarPos = new Vector2(-9999f, -9999f);

        private static readonly int CurrentAnimIndexId = Shader.PropertyToID("_CurrentAnimIndex");
        private static readonly int TransitionStartTimeId = Shader.PropertyToID("_TransitionStartTime");
        private static readonly int StartTime0Id = Shader.PropertyToID("_StartTime0");
        private static readonly int StartTime1Id = Shader.PropertyToID("_StartTime1");
        private static readonly int EnableVat0Id = Shader.PropertyToID("_EnableVat0");
        private static readonly int VatLoop0Id = Shader.PropertyToID("_VatLoop0");
        private static readonly int EnableVat1Id = Shader.PropertyToID("_EnableVat1");
        private static readonly int VatLoop1Id = Shader.PropertyToID("_VatLoop1");
        private static readonly int VatAnimFpsId = Shader.PropertyToID("_VatAnimFps");
        private static readonly int VatPosTex0Id = Shader.PropertyToID("_VatPosTex0");
        private static readonly int VatNormTex0Id = Shader.PropertyToID("_VatNormTex0");
        private static readonly int VatPosTex1Id = Shader.PropertyToID("_VatPosTex1");
        private static readonly int VatNormTex1Id = Shader.PropertyToID("_VatNormTex1");

        #region Unity Lifecycle
        protected virtual void Awake()
        {
            currentHP = maxHP;
            runtimeSpeed = speed;
            mainCam = Camera.main;
            propBlock = new MaterialPropertyBlock();

            if (bodyRenderer == null)
                bodyRenderer = GetComponentInChildren<Renderer>(true);

            if (bodyRenderer != null)
            {
                initialMeshScale = bodyRenderer.transform.localScale;
                bodyRenderer.GetPropertyBlock(propBlock);
                propBlock.SetFloat(StartTime0Id, -UnityEngine.Random.Range(0f, 5f));
                bodyRenderer.SetPropertyBlock(propBlock);
            }

            InitHPBar();
        }

        private void Update()
        {
            if (isDead || hasReachedGoal) return;
            OnEnemyUpdate();
        }

        private void LateUpdate()
        {
            if (!isHpBarActive || hpBarRoot == null) return;
            UpdateHpBarScreenPosition();
        }

        protected virtual void OnDestroy()
        {
            StopAllCoroutines();
            pathTween?.Kill();
            transform.DOKill();

            hpFillTween?.Kill();
            if (customVatMaterialInstance != null)
            {
                Destroy(customVatMaterialInstance);
                customVatMaterialInstance = null;
            }
            if (hpBarRoot != null)
            {
                hpBarRoot.RemoveFromHierarchy();
                hpBarRoot = null;
                hpBarFill = null;
            }

            if (EnemySpawner.Instance != null) EnemySpawner.Instance.RemoveEnemy(this);
        }
        #endregion

        #region Subclass Hooks
        protected virtual void OnEnemyInit() { }
        protected virtual void OnEnemyUpdate() { }
        protected virtual void OnEnemyDied() { }
        protected virtual void OnDieAnimationCompleted() { }

        protected void PlayAttackSfx()
        {
            if (attackSfxClips == null || attackSfxClips.Length == 0 || SoundManager.Instance == null) return;
            AudioClip clip = attackSfxClips[UnityEngine.Random.Range(0, attackSfxClips.Length)];
            if (clip != null) SoundManager.Instance.PlaySFX(clip, attackSfxVolume);
        }

        protected void PlayDieSfx()
        {
            if (SoundManager.Instance == null) return;
            if (dieSfxClips != null && dieSfxClips.Length > 0)
            {
                AudioClip clip = dieSfxClips[UnityEngine.Random.Range(0, dieSfxClips.Length)];
                if (clip != null)
                {
                    SoundManager.Instance.PlaySFX(clip, dieSfxVolume);
                    return;
                }
            }
            SoundManager.Instance.PlaySFX(SfxType.EnemyDie);
        }
        #endregion

        #region Visual & UI Toolkit HP Bar
        protected void HideHPBar()
        {
            if (hpBarRoot != null) hpBarRoot.style.display = DisplayStyle.None;
            isHpBarActive = false;
        }

        private void InitHPBar()
        {
            if (hpBarRoot != null) return;
            VisualElement layer = PauseController.EnemyHpLayer;
            if (layer == null) return;

            bool isBoss = IsBossHpBar;
            hpBarWidth = isBoss ? 128f : 74f;
            hpBarHeight = isBoss ? 18f : 13f;

            hpBarRoot = new VisualElement { pickingMode = PickingMode.Ignore };
            hpBarRoot.style.position = Position.Absolute;
            hpBarRoot.style.width = hpBarWidth;
            hpBarRoot.style.height = hpBarHeight;
            hpBarRoot.style.backgroundColor = new Color(0.32f, 0.10f, 0.08f, 0.92f);
            hpBarRoot.style.borderTopWidth = hpBarRoot.style.borderBottomWidth = hpBarRoot.style.borderLeftWidth = hpBarRoot.style.borderRightWidth = 2.5f;
            Color borderCol = new Color(0.20f, 0.06f, 0.04f, 1f);
            hpBarRoot.style.borderTopColor = hpBarRoot.style.borderBottomColor = hpBarRoot.style.borderLeftColor = hpBarRoot.style.borderRightColor = borderCol;
            hpBarRoot.style.borderTopLeftRadius = hpBarRoot.style.borderTopRightRadius = hpBarRoot.style.borderBottomLeftRadius = hpBarRoot.style.borderBottomRightRadius = hpBarHeight * 0.5f;
            hpBarRoot.style.overflow = Overflow.Hidden;
            hpBarRoot.style.display = DisplayStyle.None;

            hpBarFill = new VisualElement { pickingMode = PickingMode.Ignore };
            hpBarFill.style.position = Position.Absolute;
            hpBarFill.style.left = 0;
            hpBarFill.style.top = 0;
            hpBarFill.style.bottom = 0;
            hpBarFill.style.width = Length.Percent(100f);
            hpBarFill.style.backgroundColor = isBoss
                ? new Color(0.62f, 0.18f, 0.85f, 1f)
                : new Color(0.92f, 0.25f, 0.22f, 1f);
            hpBarRoot.Add(hpBarFill);

            layer.Add(hpBarRoot);
            currentHpFillRatio = 1f;
            isHpBarActive = false;
        }

        private void UpdateHpBarScreenPosition()
        {
            if (hpBarRoot == null || hpBarRoot.panel == null) return;
            if (mainCam == null) mainCam = Camera.main;
            if (mainCam == null || !mainCam.isActiveAndEnabled) return;

            Vector3 worldPos = transform.position + hpBarOffset;
            Vector2 panelPos = RuntimePanelUtils.CameraTransformWorldToPanel(hpBarRoot.panel, worldPos, mainCam);
            if (float.IsNaN(panelPos.x) || float.IsNaN(panelPos.y) || float.IsInfinity(panelPos.x) || float.IsInfinity(panelPos.y))
                return;

            float nextX = panelPos.x - hpBarWidth * 0.5f;
            float nextY = panelPos.y - hpBarHeight * 0.5f;
            if (Mathf.Abs(nextX - lastHpBarPos.x) < 0.6f && Mathf.Abs(nextY - lastHpBarPos.y) < 0.6f)
                return;

            lastHpBarPos.x = nextX;
            lastHpBarPos.y = nextY;
            hpBarRoot.style.left = nextX;
            hpBarRoot.style.top = nextY;
        }
        #endregion

        #region Movement & Speed Modifiers
        public void Init(Vector3[] waypoints, float length, float hpMultiplier = 1f, float speedMultiplier = 1f, float initialProgress = 0f)
        {
            if (waypoints == null || waypoints.Length == 0) return;

            pathLength = Mathf.Max(0.01f, length);
            startProgressOffset = Mathf.Clamp01(initialProgress);
            TraveledDistance = startProgressOffset * pathLength;

            maxHP = Mathf.Max(0.1f, maxHP * Mathf.Max(0.1f, hpMultiplier));
            currentHP = maxHP;
            runtimeSpeed = Mathf.Max(0.1f, speed * Mathf.Max(0.1f, speedMultiplier));

            if (bodyRenderer != null)
            {
                bodyRenderer.GetPropertyBlock(propBlock);
                propBlock.SetFloat(CurrentAnimIndexId, animIndex);
                propBlock.SetFloat(TransitionStartTimeId, -10f);
                bodyRenderer.SetPropertyBlock(propBlock);
            }

            float remainingLength = pathLength * (1f - startProgressOffset);
            pathTween = transform.DOPath(waypoints, runtimeSpeed, PathType.Linear)
                .SetSpeedBased(true)
                .SetEase(Ease.Linear)
                .SetLookAt(0.003f)
                .OnUpdate(() =>
                {
                    if (pathTween != null)
                        TraveledDistance = startProgressOffset * pathLength + pathTween.ElapsedPercentage() * remainingLength;
                })
                .OnComplete(() =>
                {
                    pathTween = null;
                    OnReachedGoal();
                });

            RecalculateSpeedTimeScale();
            OnEnemyInit();
        }

        public void SetMoveSpeed(float slowMulti = 1.0f)
        {
            slowMultiplier = Mathf.Clamp(slowMulti, 0.1f, 3f);
            RecalculateSpeedTimeScale();
        }

        public void AddSlimeHaste(object source, float hasteMulti)
        {
            if (source == null) return;
            activeHasteSources[source] = Mathf.Max(1f, hasteMulti);
            RecalculateSpeedTimeScale();
        }

        public void RemoveSlimeHaste(object source)
        {
            if (source == null) return;
            if (activeHasteSources.Remove(source))
                RecalculateSpeedTimeScale();
        }

        private void RecalculateSpeedTimeScale()
        {
            if (!IsAlive || pathTween == null) return;

            float maxHaste = 1f;
            foreach (float val in activeHasteSources.Values)
            {
                if (val > maxHaste) maxHaste = val;
            }

            pathTween.timeScale = Mathf.Clamp(slowMultiplier * maxHaste, 0.1f, 4f);
        }

        protected virtual void OnReachedGoal()
        {
            if (isDead || hasReachedGoal) return;
            hasReachedGoal = true;

            GameManager.Instance?.TakeDamage(leakDamage);
            Destroy(gameObject);
        }
        #endregion

        #region Damage & Death
        public override void Attacked(float damage)
        {
            if (!IsAlive) return;

            float hpRatio = Mathf.Clamp01((currentHP - damage) / maxHP);

            if (hpBarRoot == null)
                InitHPBar();

            if (!isHpBarActive && hpBarRoot != null)
            {
                isHpBarActive = true;
                hpBarRoot.style.display = DisplayStyle.Flex;
                UpdateHpBarScreenPosition();
            }

            if (hpBarFill != null)
            {
                hpFillTween?.Kill();
            if (customVatMaterialInstance != null)
            {
                Destroy(customVatMaterialInstance);
                customVatMaterialInstance = null;
            }
                hpFillTween = DOTween.To(
                    () => currentHpFillRatio,
                    v =>
                    {
                        currentHpFillRatio = v;
                        if (hpBarFill != null)
                            hpBarFill.style.width = Length.Percent(v * 100f);
                    },
                    hpRatio,
                    0.18f
                ).SetEase(Ease.OutQuad);
            }

            if (bodyRenderer != null)
            {
                bodyRenderer.transform.DOKill(true);
                bodyRenderer.transform.DOPunchScale(new Vector3(0.25f, -0.18f, 0.25f), 0.15f, 2, 0.5f);
            }

            currentHP -= damage;
            if (currentHP <= 0f) Die();
        }

        protected override void Die()
        {
            if (isDead) return;
            isDead = true;

            MatchManager.Instance?.AddTurn(1);
            PlayDieSfx();

            pathTween?.Kill();
            pathTween = null;

            OnEnemyDied();
            HideHPBar();

            OnDied?.Invoke(this);
            ProgramManager.Instance?.AddQuestProgress(QuestType.KillEnemy, 1);
            OnAnyEnemyDied?.Invoke(this);

            StartCoroutine(DieRoutine());
        }

        private IEnumerator DieRoutine()
        {
            float delay = SetAnimation(State.Die);
            if (delay > 0f) yield return new WaitForSeconds(delay);

            OnDieAnimationCompleted();

            transform.DOScale(0f, 0.45f).SetEase(Ease.InBack).OnComplete(() =>
            {
                transform.DOKill();
                Destroy(gameObject);
            });
        }

        public void SetTutorialHP(float hp = 0.1f)
        {
            maxHP = Mathf.Max(0.01f, hp);
            currentHP = maxHP;
        }
        #endregion

        #region VAT Animation
        protected float PlayCustomVatAnimation(Texture2D posTex, Texture2D normTex, bool loop = false)
        {
            if (bodyRenderer == null || bodyRenderer.sharedMaterial == null) return 0f;
            if (posTex == null) return 0f;
            if (!bodyRenderer.sharedMaterial.HasProperty(CurrentAnimIndexId)) return 0f;

            // Assign custom VAT textures to the currently inactive slot (0 -> 1, 1 -> 0) on an instanced material
            int targetSlot = animIndex == 0 ? 1 : 0;
            if (customVatMaterialInstance == null)
                customVatMaterialInstance = bodyRenderer.material;

            if (targetSlot == 1)
            {
                customVatMaterialInstance.SetTexture(VatPosTex1Id, posTex);
                if (normTex != null) customVatMaterialInstance.SetTexture(VatNormTex1Id, normTex);
            }
            else
            {
                customVatMaterialInstance.SetTexture(VatPosTex0Id, posTex);
                if (normTex != null) customVatMaterialInstance.SetTexture(VatNormTex0Id, normTex);
            }

            float now = Time.time;
            animIndex = targetSlot;

            bodyRenderer.GetPropertyBlock(propBlock);
            propBlock.SetFloat(CurrentAnimIndexId, targetSlot);
            propBlock.SetFloat(TransitionStartTimeId, now);

            if (targetSlot == 1)
            {
                propBlock.SetFloat(EnableVat1Id, 1f);
                propBlock.SetFloat(VatLoop1Id, loop ? 1f : 0f);
                propBlock.SetFloat(StartTime1Id, now);
            }
            else
            {
                propBlock.SetFloat(EnableVat0Id, 1f);
                propBlock.SetFloat(VatLoop0Id, loop ? 1f : 0f);
                propBlock.SetFloat(StartTime0Id, now);
            }

            bodyRenderer.SetPropertyBlock(propBlock);

            float fps = customVatMaterialInstance.HasProperty(VatAnimFpsId)
                ? customVatMaterialInstance.GetFloat(VatAnimFpsId)
                : 15f;
            if (fps <= 0.001f) fps = 15f;

            return posTex.height / fps;
        }

        protected float SetAnimation(State state)
        {
            int targetAnim = (int)state;
            if (animIndex == targetAnim || bodyRenderer == null) return 0f;

            animIndex = targetAnim;

            Material mat = bodyRenderer.sharedMaterial;
            if (mat == null || !mat.HasProperty(CurrentAnimIndexId))
                return 0f;

            float shaderTime = Time.time;

            bodyRenderer.GetPropertyBlock(propBlock);
            propBlock.SetFloat(CurrentAnimIndexId, targetAnim);
            propBlock.SetFloat(TransitionStartTimeId, shaderTime);

            if (targetAnim == 0)
            {
                propBlock.SetFloat(StartTime0Id, shaderTime);
            }
            else
            {
                propBlock.SetFloat(EnableVat1Id, 1f);
                propBlock.SetFloat(VatLoop1Id, 0f);
                propBlock.SetFloat(StartTime1Id, shaderTime);
            }

            bodyRenderer.SetPropertyBlock(propBlock);

            return GetAnimDuration(targetAnim);
        }

        private float GetAnimDuration(int index)
        {
            if (bodyRenderer == null || bodyRenderer.sharedMaterial == null) return 0f;

            Material mat = bodyRenderer.sharedMaterial;
            int texID = index == 0 ? VatPosTex0Id : VatPosTex1Id;
            if (!mat.HasProperty(texID)) return 0f;

            float fps = mat.HasProperty(VatAnimFpsId) ? mat.GetFloat(VatAnimFpsId) : 15.0f;
            if (fps <= 0.001f) fps = 15.0f;

            Texture vatTex = mat.GetTexture(texID);
            return vatTex != null ? vatTex.height / fps : 0f;
        }
        #endregion
    }
}
