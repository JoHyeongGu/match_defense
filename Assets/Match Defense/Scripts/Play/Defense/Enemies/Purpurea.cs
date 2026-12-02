using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using DG.Tweening;
using MatchDefense.Match;

namespace MatchDefense.Defense
{
    public class Purpurea : Enemy
    {
        [Header("<color=yellow>Purpurea Ambush</color>")]
        [SerializeField] private float minWalkProgress = 0.22f;
        [SerializeField] private float detectUnitRadius = 3.5f;
        [SerializeField] private float minAmbushDelay = 0.8f;
        [SerializeField] private float maxAmbushDelay = 2.4f;
        [SerializeField] private float hitDelay = 0.45f;
        [SerializeField] private float dashDuration = 0.16f;

        [Header("<color=yellow>Purpurea VAT Attack</color>")]
        [SerializeField] private Texture2D attackVatPosTex;
        [SerializeField] private Texture2D attackVatNormTex;

        private bool isAmbushing;
        private bool hasScheduledAmbush;
        private float ambushTriggerTimer;

        protected override void OnEnemyInit()
        {
            isAmbushing = false;
            hasScheduledAmbush = false;
            ambushTriggerTimer = 0f;
        }

        protected override void OnEnemyUpdate()
        {
            if (isAmbushing || isDead || PathProgress < minWalkProgress) return;

            Unit nearby = PickRandomNearbyAliveUnit();
            if (nearby == null)
            {
                hasScheduledAmbush = false;
                return;
            }

            if (!hasScheduledAmbush)
            {
                hasScheduledAmbush = true;
                float minD = Mathf.Max(0.05f, minAmbushDelay);
                float maxD = Mathf.Max(minD, maxAmbushDelay);
                ambushTriggerTimer = UnityEngine.Random.Range(minD, maxD);
                return;
            }

            ambushTriggerTimer -= Time.deltaTime;
            if (ambushTriggerTimer <= 0f)
            {
                StartCoroutine(AmbushRoutine(nearby));
            }
        }

        protected override void OnReachedGoal()
        {
            if (isAmbushing) return;
            base.OnReachedGoal();
        }

        private Unit PickRandomNearbyAliveUnit()
        {
            if (MatchManager.Instance == null) return null;
            var units = MatchManager.Instance.SpawnedUnits;
            if (units == null || units.Count == 0) return null;

            float sqrRange = detectUnitRadius * detectUnitRadius;
            List<Unit> candidates = new List<Unit>(units.Count);
            Vector3 myPos = transform.position;

            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || !u.IsAlive) continue;

                Vector3 diff = u.transform.position - myPos;
                diff.y = 0f;
                if (diff.sqrMagnitude <= sqrRange)
                    candidates.Add(u);
            }

            if (candidates.Count == 0) return null;
            return candidates[UnityEngine.Random.Range(0, candidates.Count)];
        }

        private IEnumerator AmbushRoutine(Unit targetUnit)
        {
            isAmbushing = true;
            pathTween?.Kill();
            pathTween = null;

            if (targetUnit != null && targetUnit.IsAlive)
            {
                Vector3 lookPos = targetUnit.transform.position;
                lookPos.y = transform.position.y;
                transform.DOLookAt(lookPos, 0.14f);
            }

            // Assign attack VAT textures to the currently inactive slot (0 -> 1, 1 -> 0) and play
            if (attackVatPosTex != null)
                PlayCustomVatAnimation(attackVatPosTex, attackVatNormTex, loop: false);
            else
                SetAnimation(State.Die);

            if (hitDelay > 0f)
                yield return new WaitForSeconds(hitDelay);

            if (isDead) yield break;

            isUntargetable = true;
            HideHPBar();
            PlayAttackSfx();

            if (targetUnit != null && targetUnit.IsAlive)
            {
                Vector3 strikePos = targetUnit.transform.position;
                yield return transform.DOMove(strikePos, Mathf.Max(0.05f, dashDuration))
                    .SetEase(Ease.InQuad)
                    .WaitForCompletion();

                if (targetUnit != null && targetUnit.IsAlive)
                    targetUnit.Kill();
            }

            isDead = true;
            transform.DOScale(0f, 0.18f).SetEase(Ease.InBack).OnComplete(() => Destroy(gameObject));
        }
    }
}
