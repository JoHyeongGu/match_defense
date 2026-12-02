using System.Collections.Generic;
using UnityEngine;
using DG.Tweening;

namespace MatchDefense.Defense
{
    public class Blob : Enemy
    {
        [Header("<color=yellow>Blob Slime Trail</color>")]
        [SerializeField] private float dropDistance = 0.72f;
        [SerializeField] private float zoneRadius = 1.15f;
        [SerializeField] private float zoneDuration = 5.0f;
        [SerializeField] private float hasteMultiplier = 1.5f;
        [SerializeField] private float groundOffsetY = 0.06f;
        [SerializeField] private Color slimeColor = new Color(0.98f, 0.88f, 0.18f, 0.65f);
        [SerializeField] private Material slimeMaterial;

        private Vector3 _lastDropPos;
        private bool _hasDroppedFirst;

        private class SlimeNode
        {
            public Transform visual;
            public Vector3 position;
            public float sqrRadius;
            public float haste;
            public float expireTime;
            public readonly HashSet<Enemy> boosted = new HashSet<Enemy>();
        }

        private class SlimeTrailRunner : MonoBehaviour
        {
            private static SlimeTrailRunner _instance;
            private static Mesh _sharedDiscMesh;
            private static Material _sharedDefaultMat;

            private readonly Queue<SlimeNode> _activeQueue = new Queue<SlimeNode>(64);
            private readonly List<SlimeNode> _activeList = new List<SlimeNode>(64);
            private readonly Stack<Transform> _visualPool = new Stack<Transform>(64);
            private readonly List<Enemy> _removeBuf = new List<Enemy>(16);
            private float _checkTimer;

            private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
            private static readonly int ColorId = Shader.PropertyToID("_Color");
            private static readonly int ProgressId = Shader.PropertyToID("_Progress");
            private static readonly int StartPosId = Shader.PropertyToID("_StartPos");
            private static readonly int EndPosId = Shader.PropertyToID("_EndPos");

            public static void SpawnNode(Vector3 pos, float yOffset, float radius, float duration, float haste, Color color, Material customMat)
            {
                if (_instance == null)
                {
                    var go = new GameObject("[SlimeTrailRunner]");
                    _instance = go.AddComponent<SlimeTrailRunner>();
                }

                Transform vis = _instance.RentVisual(color, customMat);
                Vector3 placedPos = new Vector3(pos.x, pos.y + yOffset, pos.z);
                vis.position = placedPos;
                vis.rotation = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);
                vis.localScale = Vector3.zero;
                vis.gameObject.SetActive(true);

                // Configure StickySyrupFlow (JamFlow_URP) mask so progress=1 covers the full disc while keeping animated ripples
                MeshRenderer mr = vis.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    var block = new MaterialPropertyBlock();
                    mr.GetPropertyBlock(block);
                    block.SetColor(BaseColorId, color);
                    block.SetColor(ColorId, color);
                    block.SetFloat(ProgressId, 1.0f);
                    block.SetVector(StartPosId, new Vector4(placedPos.x, placedPos.y + 5f, placedPos.z, 0f));
                    block.SetVector(EndPosId, new Vector4(placedPos.x, placedPos.y - 5f, placedPos.z, 0f));
                    mr.SetPropertyBlock(block);
                }

                float diameter = radius * 1.9f;
                vis.DOKill();
                vis.DOScale(new Vector3(diameter, 1f, diameter), 0.22f).SetEase(Ease.OutBack);

                var node = new SlimeNode
                {
                    visual = vis,
                    position = pos,
                    sqrRadius = radius * radius,
                    haste = haste,
                    expireTime = Time.time + Mathf.Max(0.5f, duration)
                };

                _instance._activeQueue.Enqueue(node);
                _instance._activeList.Add(node);
            }

            private Transform RentVisual(Color color, Material customMat)
            {
                if (_visualPool.Count > 0)
                {
                    Transform pooled = _visualPool.Pop();
                    if (pooled != null)
                    {
                        MeshRenderer pmr = pooled.GetComponent<MeshRenderer>();
                        if (pmr != null && customMat != null)
                            pmr.sharedMaterial = customMat;
                        return pooled;
                    }
                }

                if (_sharedDiscMesh == null)
                    _sharedDiscMesh = BuildHorizontalDiscMesh(18);

                if (_sharedDefaultMat == null && customMat == null)
                {
                    Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
                    if (sh == null) sh = Shader.Find("Unlit/Color");
                    if (sh == null) sh = Shader.Find("Sprites/Default");
                    _sharedDefaultMat = new Material(sh);
                    if (_sharedDefaultMat.HasProperty("_Surface"))
                    {
                        _sharedDefaultMat.SetFloat("_Surface", 1f);
                        _sharedDefaultMat.SetFloat("_Blend", 0f);
                        _sharedDefaultMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                        _sharedDefaultMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                        _sharedDefaultMat.SetInt("_ZWrite", 0);
                        _sharedDefaultMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                    }
                    _sharedDefaultMat.SetColor(BaseColorId, color);
                    _sharedDefaultMat.SetColor(ColorId, color);
                }

                GameObject go = new GameObject("SlimeTrailNode");
                go.transform.SetParent(transform, false);
                MeshFilter mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = _sharedDiscMesh;

                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = customMat != null ? customMat : _sharedDefaultMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;

                return go.transform;
            }

            private void ReturnVisual(Transform vis)
            {
                if (vis == null) return;
                vis.DOKill();
                vis.gameObject.SetActive(false);
                _visualPool.Push(vis);
            }

            private void Update()
            {
                if (_activeQueue.Count == 0) return;

                float now = Time.time;

                while (_activeQueue.Count > 0 && now >= _activeQueue.Peek().expireTime)
                {
                    SlimeNode expired = _activeQueue.Dequeue();
                    _activeList.Remove(expired);
                    ClearNodeBoosts(expired);

                    Transform vis = expired.visual;
                    if (vis != null)
                    {
                        vis.DOKill();
                        vis.DOScale(Vector3.zero, 0.25f)
                            .SetEase(Ease.InQuad)
                            .OnComplete(() => ReturnVisual(vis));
                    }
                }

                _checkTimer -= Time.deltaTime;
                if (_checkTimer <= 0f)
                {
                    _checkTimer = 0.15f;
                    RefreshHaste();
                }
            }

            private void RefreshHaste()
            {
                if (EnemySpawner.Instance == null || _activeList.Count == 0) return;
                var activeEnemies = EnemySpawner.Instance.ActiveEnemies;

                for (int n = 0; n < _activeList.Count; n++)
                {
                    SlimeNode node = _activeList[n];

                    for (int i = 0; i < activeEnemies.Count; i++)
                    {
                        Enemy enemy = activeEnemies[i];
                        if (enemy == null || !enemy.IsAlive) continue;

                        float dx = enemy.transform.position.x - node.position.x;
                        float dz = enemy.transform.position.z - node.position.z;
                        bool inside = (dx * dx + dz * dz) <= node.sqrRadius;

                        if (inside)
                        {
                            if (node.boosted.Add(enemy))
                                enemy.AddSlimeHaste(node, node.haste);
                        }
                        else if (node.boosted.Remove(enemy))
                        {
                            enemy.RemoveSlimeHaste(node);
                        }
                    }

                    _removeBuf.Clear();
                    foreach (Enemy tracked in node.boosted)
                    {
                        if (tracked == null || !tracked.IsAlive)
                            _removeBuf.Add(tracked);
                    }
                    for (int r = 0; r < _removeBuf.Count; r++)
                        node.boosted.Remove(_removeBuf[r]);
                }
            }

            private void ClearNodeBoosts(SlimeNode node)
            {
                foreach (Enemy e in node.boosted)
                {
                    if (e != null) e.RemoveSlimeHaste(node);
                }
                node.boosted.Clear();
            }

            private void OnDestroy()
            {
                for (int i = 0; i < _activeList.Count; i++)
                    ClearNodeBoosts(_activeList[i]);
                _activeQueue.Clear();
                _activeList.Clear();
                _visualPool.Clear();
                if (_instance == this) _instance = null;
            }

            // Upward-facing (+Y normal) XZ disc mesh so Cull Back shaders render 100% visible from top-down camera
            private static Mesh BuildHorizontalDiscMesh(int segments)
            {
                Mesh mesh = new Mesh { name = "SlimeHorizontalDiscMesh" };
                Vector3[] verts = new Vector3[segments + 1];
                Vector3[] normals = new Vector3[segments + 1];
                Vector2[] uvs = new Vector2[segments + 1];
                int[] tris = new int[segments * 3];

                verts[0] = Vector3.zero;
                normals[0] = Vector3.up;
                uvs[0] = new Vector2(0.5f, 0.5f);

                for (int i = 0; i < segments; i++)
                {
                    float ang = (i / (float)segments) * Mathf.PI * 2f;
                    float x = Mathf.Cos(ang) * 0.5f;
                    float z = Mathf.Sin(ang) * 0.5f;
                    verts[i + 1] = new Vector3(x, 0f, z);
                    normals[i + 1] = Vector3.up;
                    uvs[i + 1] = new Vector2(x + 0.5f, z + 0.5f);

                    // Clockwise in XZ = front-facing toward +Y in Unity left-handed coords
                    tris[i * 3] = 0;
                    tris[i * 3 + 1] = (i == segments - 1) ? 1 : i + 2;
                    tris[i * 3 + 2] = i + 1;
                }

                mesh.vertices = verts;
                mesh.normals = normals;
                mesh.uv = uvs;
                mesh.triangles = tris;
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        protected override void OnEnemyInit()
        {
            _hasDroppedFirst = false;
            _lastDropPos = transform.position;
        }

        protected override void OnEnemyUpdate()
        {
            Vector3 pos = transform.position;
            if (!_hasDroppedFirst)
            {
                _hasDroppedFirst = true;
                _lastDropPos = pos;
                DropSlime(pos);
                return;
            }

            float dx = pos.x - _lastDropPos.x;
            float dz = pos.z - _lastDropPos.z;
            float minDist = Mathf.Max(0.25f, dropDistance);
            if (dx * dx + dz * dz >= minDist * minDist)
            {
                _lastDropPos = pos;
                DropSlime(pos);
            }
        }

        private void DropSlime(Vector3 pos)
        {
            SlimeTrailRunner.SpawnNode(pos, groundOffsetY, zoneRadius, zoneDuration, hasteMultiplier, slimeColor, slimeMaterial);
        }
    }
}
