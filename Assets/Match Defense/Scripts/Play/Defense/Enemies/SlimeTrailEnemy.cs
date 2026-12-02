using System.Collections.Generic;
using UnityEngine;
using DG.Tweening;

namespace MatchDefense.Defense
{
    public class SlimeTrailEnemy : Enemy
    {
        [Header("<color=yellow>Slime Trail</color>")]
        [SerializeField] private float dropInterval = 0.8f;
        [SerializeField] private float zoneRadius = 1.25f;
        [SerializeField] private float zoneDuration = 5.5f;
        [SerializeField] private float hasteMultiplier = 1.6f;
        [SerializeField] private Color slimeColor = new Color(0.95f, 0.86f, 0.16f, 0.85f);
        [SerializeField] private Material slimeMaterial;

        private float _dropTimer;

        private class SlimePuddle
        {
            public GameObject visual;
            public Vector3 position;
            public float sqrRadius;
            public float haste;
            public float remainingTime;
            public bool fadingOut;
            public readonly HashSet<Enemy> boosted = new HashSet<Enemy>();
        }

        private class SlimeTrailRunner : MonoBehaviour
        {
            private static SlimeTrailRunner _instance;
            private readonly List<SlimePuddle> _puddles = new List<SlimePuddle>();
            private readonly List<Enemy> _removeBuf = new List<Enemy>();
            private float _checkTimer;

            private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
            private static readonly int ColorId = Shader.PropertyToID("_Color");

            public static void SpawnPuddle(Vector3 pos, float radius, float duration, float haste, Color color, Material mat)
            {
                if (_instance == null)
                {
                    var go = new GameObject("[SlimeTrailRunner]");
                    _instance = go.AddComponent<SlimeTrailRunner>();
                }

                GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                visual.name = "SlimePuddle";
                visual.transform.position = pos;
                visual.transform.localScale = Vector3.zero;

                Collider col = visual.GetComponent<Collider>();
                if (col != null) Destroy(col);

                Renderer rend = visual.GetComponent<Renderer>();
                if (rend != null)
                {
                    if (mat != null) rend.sharedMaterial = mat;
                    rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    var block = new MaterialPropertyBlock();
                    rend.GetPropertyBlock(block);
                    block.SetColor(BaseColorId, color);
                    block.SetColor(ColorId, color);
                    rend.SetPropertyBlock(block);
                }

                Vector3 targetScale = new Vector3(radius * 1.8f, 0.06f, radius * 1.8f);
                visual.transform.DOScale(targetScale, 0.25f).SetEase(Ease.OutBack);

                _instance._puddles.Add(new SlimePuddle
                {
                    visual = visual,
                    position = pos,
                    sqrRadius = radius * radius,
                    haste = haste,
                    remainingTime = duration,
                    fadingOut = false
                });
            }

            private void Update()
            {
                if (_puddles.Count == 0) return;

                float dt = Time.deltaTime;
                for (int i = _puddles.Count - 1; i >= 0; i--)
                {
                    SlimePuddle p = _puddles[i];
                    p.remainingTime -= dt;
                    if (!p.fadingOut && p.remainingTime <= 0f)
                    {
                        p.fadingOut = true;
                        ClearPuddleBoosts(p);
                        GameObject vis = p.visual;
                        _puddles.RemoveAt(i);
                        if (vis != null)
                        {
                            vis.transform.DOScale(Vector3.zero, 0.3f)
                                .SetEase(Ease.InBack)
                                .OnComplete(() => Destroy(vis));
                        }
                    }
                }

                _checkTimer -= dt;
                if (_checkTimer <= 0f)
                {
                    _checkTimer = 0.15f;
                    RefreshAllPuddles();
                }
            }

            private void RefreshAllPuddles()
            {
                if (EnemySpawner.Instance == null) return;
                var activeEnemies = EnemySpawner.Instance.ActiveEnemies;

                for (int pIdx = 0; pIdx < _puddles.Count; pIdx++)
                {
                    SlimePuddle p = _puddles[pIdx];
                    if (p.fadingOut) continue;

                    for (int i = 0; i < activeEnemies.Count; i++)
                    {
                        Enemy enemy = activeEnemies[i];
                        if (enemy == null || !enemy.IsAlive) continue;

                        Vector3 diff = enemy.transform.position - p.position;
                        diff.y = 0f;
                        bool inside = diff.sqrMagnitude <= p.sqrRadius;

                        if (inside)
                        {
                            if (p.boosted.Add(enemy))
                                enemy.AddSlimeHaste(p, p.haste);
                        }
                        else if (p.boosted.Remove(enemy))
                        {
                            enemy.RemoveSlimeHaste(p);
                        }
                    }

                    _removeBuf.Clear();
                    foreach (Enemy e in p.boosted)
                    {
                        if (e == null || !e.IsAlive)
                            _removeBuf.Add(e);
                    }
                    for (int k = 0; k < _removeBuf.Count; k++)
                        p.boosted.Remove(_removeBuf[k]);
                }
            }

            private void ClearPuddleBoosts(SlimePuddle p)
            {
                foreach (Enemy e in p.boosted)
                {
                    if (e != null) e.RemoveSlimeHaste(p);
                }
                p.boosted.Clear();
            }

            private void OnDestroy()
            {
                for (int i = 0; i < _puddles.Count; i++)
                {
                    ClearPuddleBoosts(_puddles[i]);
                    if (_puddles[i].visual != null) Destroy(_puddles[i].visual);
                }
                _puddles.Clear();
                if (_instance == this) _instance = null;
            }
        }

        protected override void OnEnemyInit()
        {
            _dropTimer = 0.2f;
        }

        protected override void OnEnemyUpdate()
        {
            _dropTimer -= Time.deltaTime;
            if (_dropTimer <= 0f)
            {
                _dropTimer = Mathf.Max(0.25f, dropInterval);
                Vector3 pos = transform.position;
                pos.y += 0.03f;
                Material mat = slimeMaterial != null ? slimeMaterial : (bodyRenderer != null ? bodyRenderer.sharedMaterial : null);
                SlimeTrailRunner.SpawnPuddle(pos, zoneRadius, zoneDuration, hasteMultiplier, slimeColor, mat);
            }
        }
    }
}
