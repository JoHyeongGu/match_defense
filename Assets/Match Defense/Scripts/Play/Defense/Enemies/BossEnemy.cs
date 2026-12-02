using UnityEngine;
using DG.Tweening;

namespace MatchDefense.Defense
{
    public class BossEnemy : Enemy
    {
        [Header("<color=yellow>Boss Summon</color>")]
        [SerializeField] private GameObject summonPrefab;
        [SerializeField] private int summonCount = 2;
        [SerializeField] private float summonInterval = 4.5f;

        protected override bool IsBossHpBar => true;
        private float _summonTimer;

        protected override void OnEnemyInit()
        {
            _summonTimer = summonInterval;
        }

        protected override void OnEnemyUpdate()
        {
            _summonTimer -= Time.deltaTime;
            if (_summonTimer <= 0f)
            {
                _summonTimer = Mathf.Max(1.5f, summonInterval);
                SummonMinions();
            }
        }

        private void SummonMinions()
        {
            if (EnemySpawner.Instance == null || summonCount <= 0) return;
            GameObject prefab = summonPrefab != null
                ? summonPrefab
                : EnemySpawner.Instance.GetFallbackEnemyPrefab();
            if (prefab == null) return;

            float baseProgress = PathProgress;
            for (int i = 0; i < summonCount; i++)
            {
                float jitter = UnityEngine.Random.Range(-0.025f, 0.025f);
                float spawnProg = Mathf.Clamp(baseProgress + jitter, 0f, 0.96f);
                Enemy child = EnemySpawner.Instance.SpawnEnemyAtProgress(prefab, spawnProg, 0.85f, 1.05f);
                if (child != null)
                {
                    Vector3 targetScale = child.transform.localScale;
                    child.transform.localScale = Vector3.zero;
                    child.transform.DOScale(targetScale, 0.22f).SetEase(Ease.OutBack);
                }
            }
        }
    }
}
