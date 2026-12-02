using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using DG.Tweening;
using MatchDefense.Match;

namespace MatchDefense.Defense
{
    public class AssassinEnemy : Enemy
    {
        [Header("<color=yellow>Assassin</color>")]
        [SerializeField] private float triggerProgress = 0.22f;
        [SerializeField] private float warningDuration = 0.4f;
        [SerializeField] private float lungeDuration = 0.35f;

        private bool isLunging;

        protected override void OnEnemyUpdate()
        {
            if (isLunging || PathProgress < triggerProgress) return;

            Unit targetUnit = PickRandomAliveUnit();
            if (targetUnit != null)
                StartCoroutine(LungeRoutine(targetUnit));
        }

        protected override void OnReachedGoal()
        {
            if (isLunging) return;
            base.OnReachedGoal();
        }

        private Unit PickRandomAliveUnit()
        {
            if (MatchManager.Instance == null) return null;
            var units = MatchManager.Instance.SpawnedUnits;
            if (units == null || units.Count == 0) return null;

            List<Unit> candidates = new List<Unit>(units.Count);
            for (int i = 0; i < units.Count; i++)
            {
                if (units[i] != null && units[i].IsAlive)
                    candidates.Add(units[i]);
            }

            if (candidates.Count == 0) return null;
            return candidates[UnityEngine.Random.Range(0, candidates.Count)];
        }

        private IEnumerator LungeRoutine(Unit targetUnit)
        {
            isLunging = true;
            pathTween?.Kill();
            pathTween = null;

            if (targetUnit != null)
            {
                Vector3 lookPos = targetUnit.transform.position;
                lookPos.y = transform.position.y;
                transform.DOLookAt(lookPos, 0.15f);
            }

            transform.DOPunchScale(Vector3.one * 0.35f, warningDuration, 4, 0.5f);
            yield return new WaitForSeconds(warningDuration);

            if (isDead || !IsAlive) yield break;

            if (targetUnit != null && targetUnit.IsAlive)
            {
                Vector3 strikePos = targetUnit.transform.position;
                yield return transform.DOMove(strikePos, lungeDuration)
                    .SetEase(Ease.InBack)
                    .WaitForCompletion();

                if (isDead || !IsAlive) yield break;

                if (targetUnit != null && targetUnit.IsAlive)
                    targetUnit.Kill();
            }

            isDead = true;
            HideHPBar();
            transform.DOScale(0f, 0.2f).SetEase(Ease.InBack).OnComplete(() => Destroy(gameObject));
        }
    }
}
