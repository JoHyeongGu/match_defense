using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;
using System;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using MatchDefense.Match;

namespace MatchDefense.Defense
{
    public class Unit : Character
    {
        public enum TargetType { Enemy, Ally, Both }

        [Header("<color=yellow>Attack</color>")]
        public float damage = 1f;
        public float cooldown = 1f;
        public float range = 1f;
        [SerializeField] protected TargetType targetType = TargetType.Enemy;
        [SerializeField] protected int atkCount = 1;
        [SerializeField] protected float atkInterval = 0f;
        [Tooltip("Delay for Attack Animation")]
        [SerializeField] protected float hitDelay = 0.3f;
        [Tooltip("Atk Target Count < 0 : Targeting All Characters")]
        [SerializeField] protected int atkTargetCount = 1;

        [Header("<color=yellow>VAT Animation</color>")]
        [SerializeField] protected Renderer bodyRenderer;
        [SerializeField] private Texture2D dieVatPosTex;
        [SerializeField] private Texture2D dieVatNormTex;

        [Header("<color=yellow>Audio</color>")]
        [SerializeField] private AudioClip[] attackSfxClips;
        [SerializeField] [Range(0f, 1.5f)] private float attackSfxVolume = 1f;
        [SerializeField] private AudioClip[] dieSfxClips;
        [SerializeField] [Range(0f, 1.5f)] private float dieSfxVolume = 1f;

        public static event Action<Unit> OnUnitSelected;
        public static Unit CurrentlySelectedUnit { get; private set; }

        public override bool IsAlive => !isDead;
        public Vector2Int GridPos { get; private set; }
        public int UnitLevel { get; private set; } = 1;

        protected readonly List<Character> targets = new();
        protected float _timer;
        private bool isDead;
        private Camera cachedMainCam;

        private int currentAnimSlot = 0;
        private MaterialPropertyBlock propBlock;
        private Material dieMaterialInstance;
        private Coroutine attackCoroutine;
        private Coroutine returnIdleCoroutine;

        private static readonly int CurrentAnimIndexId = Shader.PropertyToID("_CurrentAnimIndex");
        private static readonly int TransitionStartTimeId = Shader.PropertyToID("_TransitionStartTime");
        private static readonly int EnableVat0Id = Shader.PropertyToID("_EnableVat0");
        private static readonly int VatLoop0Id = Shader.PropertyToID("_VatLoop0");
        private static readonly int StartTime0Id = Shader.PropertyToID("_StartTime0");
        private static readonly int EnableVat1Id = Shader.PropertyToID("_EnableVat1");
        private static readonly int VatLoop1Id = Shader.PropertyToID("_VatLoop1");
        private static readonly int StartTime1Id = Shader.PropertyToID("_StartTime1");
        private static readonly int VatAnimFpsId = Shader.PropertyToID("_VatAnimFps");
        private static readonly int VatPosTex0Id = Shader.PropertyToID("_VatPosTex0");
        private static readonly int VatNormTex0Id = Shader.PropertyToID("_VatNormTex0");
        private static readonly int VatPosTex1Id = Shader.PropertyToID("_VatPosTex1");
        private static readonly int VatNormTex1Id = Shader.PropertyToID("_VatNormTex1");

        #region Unity Lifecycle
        protected virtual void Awake()
        {
            propBlock = new MaterialPropertyBlock();

            if (bodyRenderer == null)
                bodyRenderer = GetComponentInChildren<Renderer>(true);

            InitIdleVat();
        }

        private void Start()
        {
            if (UnitBoard.Instance != null)
                GridPos = UnitBoard.Instance.WorldToCell(transform.position);

            if (MatchManager.Instance != null)
                MatchManager.Instance.AddSpawnedUnit(this);
        }

        protected virtual void OnDestroy()
        {
            StopAllCoroutines();
            transform.DOKill();
            if (CurrentlySelectedUnit == this)
            {
                CurrentlySelectedUnit = null;
                OnUnitSelected?.Invoke(null);
            }

            if (dieMaterialInstance != null)
            {
                Destroy(dieMaterialInstance);
                dieMaterialInstance = null;
            }

            if (MatchManager.Instance != null)
                MatchManager.Instance.RemoveSpawnedUnit(this);
        }

        public virtual void ApplyUpgradeStats(int level, float bonusDamage, float cooldownMultiplier)
        {
            UnitLevel = Mathf.Max(1, level);
            damage = Mathf.Max(0.1f, damage + Mathf.Max(0f, bonusDamage));
            cooldown = Mathf.Max(0.15f, cooldown * Mathf.Clamp(cooldownMultiplier, 0.3f, 1f));
        }

        private void Update()
        {
            if (isDead) return;

            HandleSelection();

            _timer -= Time.deltaTime;

            if (_timer <= 0f && FindTargets())
            {
                _timer = cooldown;
                ExecuteAttack();
            }
        }
        #endregion

        #region Death
        public void Kill() => Die();

        public void RemoveImmediate()
        {
            if (isDead) return;
            isDead = true;

            PlayRandomClip(dieSfxClips, dieSfxVolume);

            if (CurrentlySelectedUnit == this)
            {
                CurrentlySelectedUnit = null;
                OnUnitSelected?.Invoke(null);
            }

            StopAllCoroutines();
            attackCoroutine = null;
            returnIdleCoroutine = null;

            if (MatchManager.Instance != null)
                MatchManager.Instance.RemoveSpawnedUnit(this);

            Collider[] colliders = GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] != null) colliders[i].enabled = false;
            }

            transform.DOKill();
            transform.DOScale(0f, 0.28f).SetEase(Ease.InBack).OnComplete(() =>
            {
                transform.DOKill();
                Destroy(gameObject);
            });
        }

        public override void Attacked(float dmg) => Die();

        protected override void Die()
        {
            if (isDead) return;
            isDead = true;

            if (CurrentlySelectedUnit == this)
            {
                CurrentlySelectedUnit = null;
                OnUnitSelected?.Invoke(null);
            }

            if (attackCoroutine != null)
            {
                StopCoroutine(attackCoroutine);
                attackCoroutine = null;
            }

            if (returnIdleCoroutine != null)
            {
                StopCoroutine(returnIdleCoroutine);
                returnIdleCoroutine = null;
            }

            // Free the occupied grid cell immediately so a new unit can be placed here
            if (MatchManager.Instance != null)
                MatchManager.Instance.RemoveSpawnedUnit(this);

            Collider[] colliders = GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] != null) colliders[i].enabled = false;
            }

            StartCoroutine(DieRoutine());
        }

        private IEnumerator DieRoutine()
        {
            float delay = PlayDieVatAnimation();
            if (delay > 0f)
                yield return new WaitForSeconds(delay);

            transform.DOKill();
            transform.DOScale(0f, 0.45f).SetEase(Ease.InBack).OnComplete(() =>
            {
                transform.DOKill();
                Destroy(gameObject);
            });
        }
        #endregion

        #region VAT Animation
        private void InitIdleVat()
        {
            if (bodyRenderer == null || bodyRenderer.sharedMaterial == null) return;
            if (!bodyRenderer.sharedMaterial.HasProperty(CurrentAnimIndexId)) return;

            currentAnimSlot = 0;
            bodyRenderer.GetPropertyBlock(propBlock);
            propBlock.SetFloat(CurrentAnimIndexId, 0f);
            propBlock.SetFloat(TransitionStartTimeId, -10f);
            propBlock.SetFloat(EnableVat0Id, 1f);
            propBlock.SetFloat(VatLoop0Id, 1f);
            propBlock.SetFloat(StartTime0Id, -UnityEngine.Random.Range(0f, 5f));
            bodyRenderer.SetPropertyBlock(propBlock);
        }

        private void PlayAttackVatAnimation()
        {
            if (isDead || bodyRenderer == null || bodyRenderer.sharedMaterial == null) return;
            Material mat = bodyRenderer.sharedMaterial;
            if (!mat.HasProperty(CurrentAnimIndexId)) return;

            float now = Time.time;
            currentAnimSlot = 1;

            bodyRenderer.GetPropertyBlock(propBlock);
            propBlock.SetFloat(CurrentAnimIndexId, 1f);
            propBlock.SetFloat(TransitionStartTimeId, now);
            propBlock.SetFloat(EnableVat1Id, 1f);
            propBlock.SetFloat(VatLoop1Id, 0f);
            propBlock.SetFloat(StartTime1Id, now);
            bodyRenderer.SetPropertyBlock(propBlock);

            float animDuration = GetVatAnimDuration(mat, 1);
            float multiHitDuration = atkCount > 1 && atkInterval > 0f ? (atkCount - 1) * atkInterval : 0f;
            float waitTime = Mathf.Max(animDuration, multiHitDuration);

            if (returnIdleCoroutine != null)
                StopCoroutine(returnIdleCoroutine);

            if (waitTime > 0f)
                returnIdleCoroutine = StartCoroutine(ReturnToIdleAfterDelay(waitTime));
        }

        private IEnumerator ReturnToIdleAfterDelay(float delay)
        {
            yield return new WaitForSeconds(delay);
            returnIdleCoroutine = null;

            if (isDead || bodyRenderer == null || bodyRenderer.sharedMaterial == null) yield break;
            if (!bodyRenderer.sharedMaterial.HasProperty(CurrentAnimIndexId)) yield break;

            float now = Time.time;
            currentAnimSlot = 0;

            bodyRenderer.GetPropertyBlock(propBlock);
            propBlock.SetFloat(CurrentAnimIndexId, 0f);
            propBlock.SetFloat(TransitionStartTimeId, now);
            propBlock.SetFloat(EnableVat0Id, 1f);
            propBlock.SetFloat(VatLoop0Id, 1f);
            propBlock.SetFloat(StartTime0Id, now);
            bodyRenderer.SetPropertyBlock(propBlock);
        }

        private float PlayDieVatAnimation()
        {
            if (bodyRenderer == null || bodyRenderer.sharedMaterial == null) return 0f;
            if (dieVatPosTex == null) return 0f;
            if (!bodyRenderer.sharedMaterial.HasProperty(CurrentAnimIndexId)) return 0f;

            // Assign die VAT textures to the currently inactive slot (0 -> 1, 1 -> 0) on an instanced material
            int dieSlot = currentAnimSlot == 0 ? 1 : 0;
            dieMaterialInstance = bodyRenderer.material;

            if (dieSlot == 1)
            {
                dieMaterialInstance.SetTexture(VatPosTex1Id, dieVatPosTex);
                if (dieVatNormTex != null) dieMaterialInstance.SetTexture(VatNormTex1Id, dieVatNormTex);
            }
            else
            {
                dieMaterialInstance.SetTexture(VatPosTex0Id, dieVatPosTex);
                if (dieVatNormTex != null) dieMaterialInstance.SetTexture(VatNormTex0Id, dieVatNormTex);
            }

            float now = Time.time;
            currentAnimSlot = dieSlot;

            bodyRenderer.GetPropertyBlock(propBlock);
            propBlock.SetFloat(CurrentAnimIndexId, dieSlot);
            propBlock.SetFloat(TransitionStartTimeId, now);

            if (dieSlot == 1)
            {
                propBlock.SetFloat(EnableVat1Id, 1f);
                propBlock.SetFloat(VatLoop1Id, 0f);
                propBlock.SetFloat(StartTime1Id, now);
            }
            else
            {
                propBlock.SetFloat(EnableVat0Id, 1f);
                propBlock.SetFloat(VatLoop0Id, 0f);
                propBlock.SetFloat(StartTime0Id, now);
            }

            bodyRenderer.SetPropertyBlock(propBlock);

            float fps = dieMaterialInstance.HasProperty(VatAnimFpsId) ? dieMaterialInstance.GetFloat(VatAnimFpsId) : 15f;
            if (fps <= 0.001f) fps = 15f;
            return dieVatPosTex.height / fps;
        }

        private static float GetVatAnimDuration(Material mat, int slot)
        {
            if (mat == null) return 0f;
            int texId = slot == 0 ? VatPosTex0Id : VatPosTex1Id;
            if (!mat.HasProperty(texId)) return 0f;

            float fps = mat.HasProperty(VatAnimFpsId) ? mat.GetFloat(VatAnimFpsId) : 15f;
            if (fps <= 0.001f) fps = 15f;

            Texture vatTex = mat.GetTexture(texId);
            return vatTex != null ? vatTex.height / fps : 0f;
        }
        #endregion

        #region Utils
        protected virtual bool IsInRange(Character character)
        {
            if (character == null || UnitBoard.Instance == null) return false;
            return Vector2.Distance(GridPos, UnitBoard.Instance.WorldToCell(character.transform.position)) < (range + 0.5f);
        }

        private void LookAt(Character target)
        {
            if (target == null) return;
            Vector3 pos = target.transform.position;
            pos.y = transform.position.y;
            transform.DOLookAt(pos, 0.3f).SetEase(Ease.OutQuad);
        }

        private void HandleSelection()
        {
            if (Pointer.current == null || !Pointer.current.press.wasPressedThisFrame) return;
            if (EventSystem.current?.IsPointerOverGameObject() == true) return;
            if (cachedMainCam == null) cachedMainCam = Camera.main;
            if (cachedMainCam == null) return;

            Ray ray = cachedMainCam.ScreenPointToRay(Pointer.current.position.ReadValue());
            bool isHit = Physics.Raycast(ray, out RaycastHit hit);
            bool isSelf = isHit && (hit.transform == transform || hit.transform.IsChildOf(transform));

            if (isSelf)
            {
                CurrentlySelectedUnit = this;
                UnitBoard.Instance?.ShowUnitRange(transform.position, range);
                OnUnitSelected?.Invoke(this);
            }
            else if (!MatchManager.IsDraggingUnit)
            {
                Unit clickedUnit = isHit ? hit.transform.GetComponentInParent<Unit>() : null;
                if (clickedUnit == null && CurrentlySelectedUnit == this)
                {
                    CurrentlySelectedUnit = null;
                    UnitBoard.Instance?.ClearHover();
                    UnitBoard.Instance?.ToggleGridVisibility(false);
                    OnUnitSelected?.Invoke(null);
                }
            }
        }
        #endregion

        #region Attack
        protected virtual void Attack(Character target)
        {
            DOVirtual.DelayedCall(hitDelay, () =>
            {
                if (this != null && IsAlive && target != null && target.IsAlive)
                {
                    target.Attacked(damage);
                }
            }, ignoreTimeScale: false);
        }

        private static void PlayRandomClip(AudioClip[] clips, float volume)
        {
            if (clips == null || clips.Length == 0 || SoundManager.Instance == null) return;
            AudioClip clip = clips[UnityEngine.Random.Range(0, clips.Length)];
            if (clip != null) SoundManager.Instance.PlaySFX(clip, volume);
        }

        private void ExecuteAttack()
        {
            PlayAttackVatAnimation();
            PlayRandomClip(attackSfxClips, attackSfxVolume);
            if (attackCoroutine != null)
                StopCoroutine(attackCoroutine);
            attackCoroutine = StartCoroutine(AttackRoutine());
        }

        private IEnumerator AttackRoutine()
        {
            for (int i = 0; i < atkCount; i++)
            {
                if (this == null || isDead) yield break;

                if (i > 0 && atkInterval > 0f)
                {
                    if (!FindTargets()) break;
                }

                if (targets.Count > 0 && targets[0] != null && targets[0].IsAlive)
                    LookAt(targets[0]);

                foreach (var target in targets)
                {
                    if (target == null || !target.IsAlive) continue;
                    Attack(target);
                }

                if (atkInterval > 0f && i < atkCount - 1)
                    yield return new WaitForSeconds(atkInterval);
            }
            attackCoroutine = null;
        }

        protected virtual bool FindTargets()
        {
            targets.Clear();

            if (targetType == TargetType.Enemy || targetType == TargetType.Both)
            {
                if (EnemySpawner.Instance != null)
                {
                    foreach (var enemy in EnemySpawner.Instance.ActiveEnemies)
                    {
                        if (enemy != null && enemy.IsAlive && IsInRange(enemy))
                            targets.Add(enemy);
                    }
                }
            }

            if (targetType == TargetType.Ally || targetType == TargetType.Both)
            {
                if (MatchManager.Instance != null)
                {
                    foreach (var unit in MatchManager.Instance.SpawnedUnits)
                    {
                        if (unit != null && unit != this && unit.IsAlive && IsInRange(unit))
                            targets.Add(unit);
                    }
                }
            }

            if (targets.Count == 0) return false;

            targets.Sort((a, b) =>
            {
                if (a is Enemy enemyA && b is Enemy enemyB)
                    return enemyB.TraveledDistance.CompareTo(enemyA.TraveledDistance);

                return Vector3.Distance(transform.position, a.transform.position)
                    .CompareTo(Vector3.Distance(transform.position, b.transform.position));
            });

            if (atkTargetCount >= 0 && targets.Count > atkTargetCount)
                targets.RemoveRange(atkTargetCount, targets.Count - atkTargetCount);

            return true;
        }
        #endregion
    }
}
