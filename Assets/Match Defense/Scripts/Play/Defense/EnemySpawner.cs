using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.Serialization;

namespace MatchDefense.Defense
{
    [Serializable]
    public class EnemySpawnWeight
    {
        public GameObject enemyPrefab;
        [Min(0.01f)] public float weight = 1f;
    }

    [Serializable]
    public class WaveEnemyRule
    {
        public int startWave = 1;
        public int endWave = 5;

        [Header("Spawn Pool")]
        public EnemySpawnWeight[] enemyPool;

        [Header("Stat Scaling")]
        [Min(0.1f)] public float hpMultiplier = 1f;
        [Min(0.1f)] public float speedMultiplier = 1f;

        [Header("Optional Wave Override")]
        public int overrideEnemyCount = 0;
        public float overrideSpawnInterval = 0f;

        public bool MatchesWave(int wave)
        {
            if (wave < startWave) return false;
            if (endWave > 0 && wave > endWave) return false;
            return true;
        }
    }

    public class EnemySpawner : MonoBehaviour
    {
        [Header("<color=yellow>Default Spawn Pool</color>")]
        [SerializeField] private EnemySpawnWeight[] defaultEnemyPool;
        [FormerlySerializedAs("enemyPrefab")]
        [SerializeField] private GameObject fallbackEnemyPrefab;

        [Header("<color=yellow>Wave Rules</color>")]
        [SerializeField] private WaveEnemyRule[] waveRules;

        [Header("<color=yellow>Exhibition Showcase Mode</color>")]
        [SerializeField] private WaveEnemyRule[] showcaseWaveRules;
        [Tooltip("Drop all enemy prefabs here in debut order (Normal, Runner, Tanker, Splitter, Assassin, Slime, Boss) for auto showcase waves")]
        [SerializeField] private GameObject[] showcaseAllEnemyPrefabs;
        [SerializeField] private int debutTasteCount = 3;

        [Header("<color=yellow>Endless Scaling</color>")]
        [SerializeField] private float endlessHpGrowthPerWave = 0.08f;
        [SerializeField] private float endlessSpeedGrowthPerWave = 0.015f;

        public static EnemySpawner Instance { get; private set; }
        public readonly List<Enemy> ActiveEnemies = new List<Enemy>();

        public float TotalPathLength { get; private set; }
        public Vector3[] PathWaypoints { get; private set; }

        public event Action<Enemy> OnEnemySpawned;

        private Vector3 spawnPoint;

        private void Awake()
        {
            if (Instance == null) Instance = this;
            else Destroy(gameObject);

            DOTween.SetTweensCapacity(2000, 125);
        }

        private void Start()
        {
            InitPath();
            if (PathWaypoints != null && PathWaypoints.Length > 0)
                spawnPoint = PathWaypoints[0];
        }

        #region Spawn
        public GameObject GetFallbackEnemyPrefab()
        {
            if (fallbackEnemyPrefab != null) return fallbackEnemyPrefab;
            if (defaultEnemyPool != null)
            {
                for (int i = 0; i < defaultEnemyPool.Length; i++)
                {
                    if (defaultEnemyPool[i] != null && defaultEnemyPool[i].enemyPrefab != null)
                        return defaultEnemyPool[i].enemyPrefab;
                }
            }
            return null;
        }

        public Enemy SpawnEnemy() => SpawnEnemyForWave(1, 40);

        private int trackedWaveNumber = -1;
        private int waveSpawnCursor = 0;
        private int waveTotalPlanned = 0;
        private GameObject waveDebutPrefab;
        private int waveDebutRemaining;
        private readonly HashSet<GameObject> debutedPrefabs = new HashSet<GameObject>();

        public void BeginWaveSpawning(int wave, int totalEnemiesInWave)
        {
            trackedWaveNumber = wave;
            waveSpawnCursor = 0;
            waveTotalPlanned = Mathf.Max(1, totalEnemiesInWave);
            waveDebutPrefab = null;
            waveDebutRemaining = 0;

            if (GameManager.Instance != null && GameManager.Instance.IsPostTutorialShowcaseMode
                && showcaseAllEnemyPrefabs != null && showcaseAllEnemyPrefabs.Length > 1
                && wave <= GameManager.Instance.MaxWave)
            {
                List<GameObject> valid = GetValidShowcasePrefabs();
                if (valid.Count > 1)
                {
                    int nonBossCount = valid.Count - 1;
                    bool isFinalBossWave = (wave == GameManager.Instance.MaxWave);

                    if (isFinalBossWave)
                    {
                        waveDebutPrefab = valid[valid.Count - 1];
                        waveDebutRemaining = 1;
                    }
                    else if (wave > 1 && wave % 2 == 1)
                    {
                        int debutIdx = Mathf.Clamp((wave - 1) / 2, 1, nonBossCount - 1);
                        GameObject candidate = valid[debutIdx];
                        if (!debutedPrefabs.Contains(candidate))
                        {
                            debutedPrefabs.Add(candidate);
                            waveDebutPrefab = candidate;
                            waveDebutRemaining = Mathf.Clamp(debutTasteCount, 1, Mathf.Max(1, totalEnemiesInWave / 2));
                        }
                    }
                }
            }
            else if (GameManager.Instance != null && wave > GameManager.Instance.MaxWave)
            {
                // Endless mode: spawn a Boss every 5 endless waves
                List<GameObject> valid = GetValidShowcasePrefabs();
                int extraWaves = wave - GameManager.Instance.MaxWave;
                if (valid.Count > 1 && extraWaves % 5 == 0)
                {
                    waveDebutPrefab = valid[valid.Count - 1];
                    waveDebutRemaining = Mathf.Clamp(1 + extraWaves / 10, 1, 3);
                }
            }
        }

        private List<GameObject> GetValidShowcasePrefabs()
        {
            List<GameObject> valid = new List<GameObject>();
            if (showcaseAllEnemyPrefabs == null) return valid;
            for (int i = 0; i < showcaseAllEnemyPrefabs.Length; i++)
            {
                if (showcaseAllEnemyPrefabs[i] != null) valid.Add(showcaseAllEnemyPrefabs[i]);
            }
            return valid;
        }

        private GameObject GetFirstBasicEnemyPrefab()
        {
            if (defaultEnemyPool != null)
            {
                for (int i = 0; i < defaultEnemyPool.Length; i++)
                {
                    if (defaultEnemyPool[i] != null && defaultEnemyPool[i].enemyPrefab != null)
                        return defaultEnemyPool[i].enemyPrefab;
                }
            }
            if (fallbackEnemyPrefab != null) return fallbackEnemyPrefab;
            if (showcaseAllEnemyPrefabs != null && showcaseAllEnemyPrefabs.Length > 0 && showcaseAllEnemyPrefabs[0] != null)
                return showcaseAllEnemyPrefabs[0];
            return null;
        }

        public Enemy SpawnEnemyForWave(int wave, int targetClearWave = 40)
        {
            if (PathWaypoints == null || PathWaypoints.Length == 0) InitPath();
            if (PathWaypoints == null || PathWaypoints.Length == 0) return null;

            waveSpawnCursor++;

            if (GameManager.Instance != null && GameManager.Instance.IsFirstStageTutorialRun)
            {
                GameObject basicPrefab = GetFirstBasicEnemyPrefab();
                if (basicPrefab == null) return null;
                float tutHpMult = 1f + (wave - 1) * 0.08f;
                return SpawnSpecificEnemy(basicPrefab, tutHpMult, 1f);
            }

            WaveEnemyRule activeRule = FindRuleForWave(wave);
            EnemySpawnWeight[] pool = (activeRule != null && activeRule.enemyPool != null && activeRule.enemyPool.Length > 0)
                ? activeRule.enemyPool
                : defaultEnemyPool;

            GameObject prefab = null;

            // Space out the 3 taste-debut enemies naturally across the wave instead of clumping
            if (waveDebutPrefab != null && waveDebutRemaining > 0 && trackedWaveNumber == wave)
            {
                int stride = Mathf.Max(2, waveTotalPlanned / Mathf.Max(1, waveDebutRemaining + 1));
                int remainingSlots = Mathf.Max(0, waveTotalPlanned - waveSpawnCursor);
                if (waveSpawnCursor % stride == 0 || remainingSlots < waveDebutRemaining)
                {
                    prefab = waveDebutPrefab;
                    waveDebutRemaining--;
                }
            }

            if (prefab == null)
                prefab = PickPrefabFromPool(pool);
            if (prefab == null)
                prefab = fallbackEnemyPrefab;
            if (prefab == null) return null;

            float hpMult = activeRule != null ? activeRule.hpMultiplier : 1f;
            float speedMult = activeRule != null ? activeRule.speedMultiplier : 1f;

            if (wave > targetClearWave)
            {
                int extraWaves = wave - targetClearWave;
                float endlessHpScale = 1f + extraWaves * Mathf.Max(0.12f, endlessHpGrowthPerWave) + extraWaves * extraWaves * 0.004f;
                float endlessSpdScale = Mathf.Min(1.85f, 1f + extraWaves * Mathf.Max(0.015f, endlessSpeedGrowthPerWave));
                hpMult *= endlessHpScale;
                speedMult *= endlessSpdScale;
            }

            return SpawnSpecificEnemy(prefab, hpMult, speedMult);
        }

        public Enemy SpawnSpecificEnemy(GameObject prefab, float hpMultiplier = 1f, float speedMultiplier = 1f)
        {
            return SpawnEnemyAtProgress(prefab, 0f, hpMultiplier, speedMultiplier);
        }

        public Enemy SpawnEnemyAtProgress(GameObject prefab, float startProgress, float hpMultiplier = 1f, float speedMultiplier = 1f)
        {
            if (prefab == null) return null;
            if (PathWaypoints == null || PathWaypoints.Length == 0) InitPath();
            if (PathWaypoints == null || PathWaypoints.Length == 0) return null;

            Vector3[] subPath = BuildRemainingWaypoints(startProgress, out Vector3 startPos);
            GameObject obj = Instantiate(prefab, startPos, Quaternion.identity);
            Enemy enemy = obj.GetComponent<Enemy>();
            if (enemy != null)
            {
                ActiveEnemies.Add(enemy);
                enemy.Init(subPath, TotalPathLength, hpMultiplier, speedMultiplier, startProgress);
                OnEnemySpawned?.Invoke(enemy);
            }
            return enemy;
        }

        private Vector3[] BuildRemainingWaypoints(float progress, out Vector3 startPos)
        {
            if (progress <= 0.001f || PathWaypoints.Length < 2 || TotalPathLength <= 0.001f)
            {
                startPos = PathWaypoints[0];
                return PathWaypoints;
            }

            float targetDist = Mathf.Clamp01(progress) * TotalPathLength;
            float accum = 0f;
            List<Vector3> remaining = new List<Vector3>(PathWaypoints.Length);

            for (int i = 0; i < PathWaypoints.Length - 1; i++)
            {
                Vector3 a = PathWaypoints[i];
                Vector3 b = PathWaypoints[i + 1];
                float segLen = Vector3.Distance(a, b);

                if (accum + segLen >= targetDist)
                {
                    float t = segLen > 0.0001f ? (targetDist - accum) / segLen : 0f;
                    startPos = Vector3.Lerp(a, b, t);
                    remaining.Add(startPos);
                    for (int j = i + 1; j < PathWaypoints.Length; j++)
                        remaining.Add(PathWaypoints[j]);
                    return remaining.ToArray();
                }

                accum += segLen;
            }

            startPos = PathWaypoints[PathWaypoints.Length - 1];
            return new[] { startPos };
        }

        private WaveEnemyRule[] autoShowcaseRules;

        private WaveEnemyRule[] GetActiveWaveRules()
        {
            if (GameManager.Instance != null && GameManager.Instance.IsPostTutorialShowcaseMode)
            {
                if (showcaseWaveRules != null && showcaseWaveRules.Length > 0)
                    return showcaseWaveRules;

                if (showcaseAllEnemyPrefabs != null && showcaseAllEnemyPrefabs.Length > 0)
                {
                    if (autoShowcaseRules == null)
                        autoShowcaseRules = BuildAutoShowcaseRules(showcaseAllEnemyPrefabs, GameManager.Instance.MaxWave);
                    return autoShowcaseRules;
                }
            }
            return waveRules;
        }

        private static WaveEnemyRule[] BuildAutoShowcaseRules(GameObject[] prefabs, int totalWaves)
        {
            List<GameObject> valid = new List<GameObject>();
            for (int i = 0; i < prefabs.Length; i++)
            {
                if (prefabs[i] != null) valid.Add(prefabs[i]);
            }
            if (valid.Count == 0) return null;

            int waves = Mathf.Max(6, totalWaves);
            // Extra rule at the end (endWave = 0 => matches all endless waves > waves!) with all non-boss enemies mixed evenly
            WaveEnemyRule[] rules = new WaveEnemyRule[waves + 1];
            int nonBossCount = valid.Count > 1 ? valid.Count - 1 : 1;

            for (int w = 1; w <= waves; w++)
            {
                // On debut odd waves (3, 5, 7...), the 3 debut enemies are injected by BeginWaveSpawning;
                // the background pool stays with already-established enemies (mostly basic enemies) for gentle ramp!
                bool isDebutWave = (w > 1 && w % 2 == 1 && (w - 1) / 2 < nonBossCount);
                int establishedCount = isDebutWave
                    ? Mathf.Clamp((w - 1) / 2, 1, nonBossCount)
                    : Mathf.Clamp(1 + (w - 1) / 2, 1, nonBossCount);

                List<EnemySpawnWeight> pool = new List<EnemySpawnWeight>();
                for (int t = 0; t < establishedCount; t++)
                {
                    // Basic enemy (index 0) remains the main backbone so waves feel fair and readable
                    float weight = (t == 0) ? 2.8f : 1.0f;
                    pool.Add(new EnemySpawnWeight { enemyPrefab = valid[t], weight = weight });
                }

                rules[w - 1] = new WaveEnemyRule
                {
                    startWave = w,
                    endWave = w,
                    enemyPool = pool.ToArray(),
                    hpMultiplier = 1f + (w - 1) * 0.10f,
                    speedMultiplier = 1f + (w - 1) * 0.015f
                };
            }

            // Endless Mode catch-all rule: all non-boss enemy varieties evenly mixed
            List<EnemySpawnWeight> endlessPool = new List<EnemySpawnWeight>();
            for (int t = 0; t < nonBossCount; t++)
            {
                float weight = (t == 0) ? 1.5f : 1.0f;
                endlessPool.Add(new EnemySpawnWeight { enemyPrefab = valid[t], weight = weight });
            }

            rules[waves] = new WaveEnemyRule
            {
                startWave = waves + 1,
                endWave = 0,
                enemyPool = endlessPool.ToArray(),
                hpMultiplier = 1f + waves * 0.10f,
                speedMultiplier = 1f + waves * 0.015f
            };

            return rules;
        }

        public WaveEnemyRule FindRuleForWave(int wave)
        {
            WaveEnemyRule[] activeRules = GetActiveWaveRules();
            if (activeRules == null) return null;
            for (int i = activeRules.Length - 1; i >= 0; i--)
            {
                if (activeRules[i] != null && activeRules[i].MatchesWave(wave))
                    return activeRules[i];
            }
            return null;
        }

        private GameObject PickPrefabFromPool(EnemySpawnWeight[] pool)
        {
            if (pool == null || pool.Length == 0) return null;

            float totalWeight = 0f;
            for (int i = 0; i < pool.Length; i++)
            {
                if (pool[i] != null && pool[i].enemyPrefab != null)
                    totalWeight += Mathf.Max(0.01f, pool[i].weight);
            }

            if (totalWeight <= 0f) return null;

            float roll = UnityEngine.Random.Range(0f, totalWeight);
            float sum = 0f;
            for (int i = 0; i < pool.Length; i++)
            {
                if (pool[i] == null || pool[i].enemyPrefab == null) continue;
                sum += Mathf.Max(0.01f, pool[i].weight);
                if (roll <= sum) return pool[i].enemyPrefab;
            }

            return pool[pool.Length - 1].enemyPrefab;
        }

        public void RemoveEnemy(Enemy enemy)
        {
            ActiveEnemies.Remove(enemy);
        }
        #endregion

        #region Path
        private void InitPath()
        {
            if (UnitBoard.Instance == null) return;

            PathWaypoints = UnitBoard.Instance.GetPathWaypoints();
            TotalPathLength = 0f;

            if (PathWaypoints != null && PathWaypoints.Length > 0)
            {
                spawnPoint = PathWaypoints[0];
                for (int i = 0; i < PathWaypoints.Length - 1; i++)
                    TotalPathLength += Vector3.Distance(PathWaypoints[i], PathWaypoints[i + 1]);
            }
        }
        #endregion
    }
}
