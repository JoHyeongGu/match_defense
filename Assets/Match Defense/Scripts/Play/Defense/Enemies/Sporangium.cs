using UnityEngine;
using DG.Tweening;

namespace MatchDefense.Defense
{
    public class Sporangium : Enemy
    {
        [Header("<color=yellow>Sporangium Split</color>")]
        [SerializeField] private GameObject splitSpawnPrefab;
        [SerializeField] private int splitSpawnCount = 10;

        protected override void OnDieAnimationCompleted()
        {
            if (EnemySpawner.Instance == null || splitSpawnCount <= 0) return;

            GameObject prefab = splitSpawnPrefab != null
                ? splitSpawnPrefab
                : EnemySpawner.Instance.GetFallbackEnemyPrefab();
            if (prefab == null) return;

            float baseProgress = PathProgress;
            for (int i = 0; i < splitSpawnCount; i++)
            {
                float jitter = UnityEngine.Random.Range(-0.032f, 0.032f);
                float spawnProg = Mathf.Clamp(baseProgress + jitter, 0f, 0.96f);
                Enemy child = EnemySpawner.Instance.SpawnEnemyAtProgress(prefab, spawnProg, 0.75f, 1.05f);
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
