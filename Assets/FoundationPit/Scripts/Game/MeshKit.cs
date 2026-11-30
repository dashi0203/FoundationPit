using System.Collections.Generic;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// 代码拼的简单几何（控制台的控件、天轮、护栏门、钢缆、占位模型）。UV 按真实尺寸（uvScale 米一张贴图）。
    /// </summary>
    public static class MeshKit
    {
        static readonly Dictionary<string, Mesh> cache = new Dictionary<string, Mesh>();

        /// <summary>中心在原点的长方体。</summary>
        public static Mesh Box(Vector3 size, float uvScale = 1f)
        {
            string key = $"box{size.x:F3},{size.y:F3},{size.z:F3},{uvScale:F2}";
            if (cache.TryGetValue(key, out var m)) return m;
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var uv = new List<Vector2>();
            var t = new List<int>();
            Vector3 h = size * 0.5f;
            void Face(Vector3 normal, Vector3 right, Vector3 up, float w, float hgt)
            {
                int b = v.Count;
                Vector3 c = Vector3.Scale(normal, h);
                Vector3 r = right * (w * 0.5f), u = up * (hgt * 0.5f);
                v.Add(c - r - u); v.Add(c - r + u); v.Add(c + r + u); v.Add(c + r - u);
                for (int i = 0; i < 4; i++) n.Add(normal);
                float su = w / uvScale, sv = hgt / uvScale;
                uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(0, sv)); uv.Add(new Vector2(su, sv)); uv.Add(new Vector2(su, 0));
                t.Add(b); t.Add(b + 1); t.Add(b + 2); t.Add(b); t.Add(b + 2); t.Add(b + 3);
            }
            Face(Vector3.forward, Vector3.left, Vector3.up, size.x, size.y);
            Face(Vector3.back, Vector3.right, Vector3.up, size.x, size.y);
            Face(Vector3.right, Vector3.forward, Vector3.up, size.z, size.y);
            Face(Vector3.left, Vector3.back, Vector3.up, size.z, size.y);
            Face(Vector3.up, Vector3.right, Vector3.forward, size.x, size.z);
            Face(Vector3.down, Vector3.left, Vector3.forward, size.x, size.z);
            m = new Mesh { name = key };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            cache[key] = m;
            return m;
        }

        /// <summary>沿局部 Y 轴的圆柱（中心在原点）。capped = 两端封口。</summary>
        public static Mesh Cylinder(float radius, float height, int segments = 12, bool capped = true)
        {
            string key = $"cyl{radius:F3},{height:F3},{segments},{capped}";
            if (cache.TryGetValue(key, out var m)) return m;
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var uv = new List<Vector2>();
            var t = new List<int>();
            float hh = height * 0.5f;
            float circ = 2f * Mathf.PI * radius;
            for (int i = 0; i <= segments; i++)
            {
                float a = i / (float)segments * Mathf.PI * 2f;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                v.Add(d * radius + Vector3.down * hh); n.Add(d); uv.Add(new Vector2(i / (float)segments * circ, 0));
                v.Add(d * radius + Vector3.up * hh); n.Add(d); uv.Add(new Vector2(i / (float)segments * circ, height));
            }
            for (int i = 0; i < segments; i++)
            {
                int b = i * 2;
                t.Add(b); t.Add(b + 1); t.Add(b + 3);
                t.Add(b); t.Add(b + 3); t.Add(b + 2);
            }
            if (capped)
            {
                for (int s = -1; s <= 1; s += 2)
                {
                    int c = v.Count;
                    v.Add(Vector3.up * hh * s); n.Add(Vector3.up * s); uv.Add(Vector2.one * 0.5f);
                    for (int i = 0; i <= segments; i++)
                    {
                        float a = i / (float)segments * Mathf.PI * 2f;
                        var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                        v.Add(d * radius + Vector3.up * hh * s); n.Add(Vector3.up * s); uv.Add(new Vector2(d.x, d.z) * 0.5f + Vector2.one * 0.5f);
                    }
                    for (int i = 0; i < segments; i++)
                    {
                        if (s > 0) { t.Add(c); t.Add(c + i + 2); t.Add(c + i + 1); }
                        else { t.Add(c); t.Add(c + i + 1); t.Add(c + i + 2); }
                    }
                }
            }
            m = new Mesh { name = key };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            cache[key] = m;
            return m;
        }

        /// <summary>沿局部 Y 轴的圆环（手轮、天轮的轮缘）。</summary>
        public static Mesh Torus(float radius, float tube, int segments = 20, int sides = 6)
        {
            string key = $"tor{radius:F3},{tube:F3},{segments},{sides}";
            if (cache.TryGetValue(key, out var m)) return m;
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var uv = new List<Vector2>();
            var t = new List<int>();
            for (int i = 0; i <= segments; i++)
            {
                float a = i / (float)segments * Mathf.PI * 2f;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                for (int j = 0; j <= sides; j++)
                {
                    float b = j / (float)sides * Mathf.PI * 2f;
                    var nn = d * Mathf.Cos(b) + Vector3.up * Mathf.Sin(b);
                    v.Add(d * radius + nn * tube); n.Add(nn); uv.Add(new Vector2(i / (float)segments, j / (float)sides));
                }
            }
            int row = sides + 1;
            for (int i = 0; i < segments; i++)
                for (int j = 0; j < sides; j++)
                {
                    int a = i * row + j, b = a + row;
                    t.Add(a); t.Add(a + 1); t.Add(b + 1);
                    t.Add(a); t.Add(b + 1); t.Add(b);
                }
            m = new Mesh { name = key };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            cache[key] = m;
            return m;
        }

        /// <summary>一块朝 +Z 的四边形（贴图、表盘、计数器数字），中心在原点。uv 区域可选。</summary>
        public static Mesh Quad(float w, float h, Rect uvRect)
        {
            var m = new Mesh { name = "quad" };
            m.SetVertices(new List<Vector3> { new Vector3(w / 2, -h / 2, 0), new Vector3(w / 2, h / 2, 0), new Vector3(-w / 2, h / 2, 0), new Vector3(-w / 2, -h / 2, 0) });
            m.SetNormals(new List<Vector3> { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward });
            m.SetUVs(0, new List<Vector2> { new Vector2(uvRect.xMin, uvRect.yMin), new Vector2(uvRect.xMin, uvRect.yMax), new Vector2(uvRect.xMax, uvRect.yMax), new Vector2(uvRect.xMax, uvRect.yMin) });
            // 朝 +Z 看过来（从 +Z 一侧看是正面）：cross(b−a, c−a) 要朝 +Z
            m.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            m.RecalculateBounds();
            return m;
        }

        public static GameObject Make(string name, Mesh mesh, Material mat, Transform parent, Vector3 localPos, Quaternion localRot, bool collider = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            if (collider)
            {
                var b = mesh.bounds;
                var bc = go.AddComponent<BoxCollider>();
                bc.center = b.center;
                bc.size = Vector3.Max(b.size, Vector3.one * 0.01f);
            }
            return go;
        }

        public static GameObject MakeBox(string name, Vector3 size, Material mat, Transform parent, Vector3 localPos, bool collider = true, float uvScale = 1f) =>
            Make(name, Box(size, uvScale), mat, parent, localPos, Quaternion.identity, collider);
    }

    /// <summary>
    /// 美术模型：Resources/FoundationPit/Models/{id}.fbx。材质按名字换成 PSX 材质（同名贴图）。
    /// 模型还没做 / 加载失败时，用给定尺寸的盒子占位（原点在底面中心），游戏照样能跑。
    /// </summary>
    public static class Models
    {
        static readonly Dictionary<string, GameObject> prefabs = new Dictionary<string, GameObject>();

        public static bool Has(string id) => Load(id) != null;

        static GameObject Load(string id)
        {
            if (prefabs.TryGetValue(id, out var p)) return p;
            p = Resources.Load<GameObject>("FoundationPit/Models/" + id);
            prefabs[id] = p;
            return p;
        }

        public static GameObject Spawn(string id, Transform parent, Vector3 localPos, Quaternion localRot, Vector3 placeholderSize, Color placeholderColor)
        {
            var prefab = Load(id);
            GameObject go;
            if (prefab != null)
            {
                go = Object.Instantiate(prefab, parent, false);
                go.name = id;
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++) mats[i] = Mats.ForImported(mats[i]);
                    r.sharedMaterials = mats;
                }
            }
            else
            {
                go = new GameObject(id + " (placeholder)");
                go.transform.SetParent(parent, false);
                MeshKit.MakeBox("box", placeholderSize, Mats.Solid(placeholderColor), go.transform, new Vector3(0, placeholderSize.y * 0.5f, 0), false);
            }
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            return go;
        }

        /// <summary>给模型加一个包住全部网格的盒子碰撞体（大致就行）。</summary>
        public static BoxCollider AddBoundsCollider(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return null;
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            var bc = go.AddComponent<BoxCollider>();
            bc.center = go.transform.InverseTransformPoint(b.center);
            var s = go.transform.InverseTransformVector(b.size);
            bc.size = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
            return bc;
        }

        /// <summary>给模型的每个网格加 MeshCollider（建筑、井架这类要能走上去、挡住人的）。</summary>
        public static void AddMeshColliders(GameObject go)
        {
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
            {
                if (mf.sharedMesh == null || mf.GetComponent<Collider>() != null) continue;
                var mc = mf.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
            }
        }

        public static void SetShadows(GameObject go, bool cast)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>())
                r.shadowCastingMode = cast ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }
}
