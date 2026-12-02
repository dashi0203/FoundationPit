using System.Collections.Generic;
using FoundationPit.Sim;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// 厚雪的画面：SnowField 的高度场分成 8 m 一块的网格。离相机 40 m 内 0.25 m 一格（踩出来的沟看得清），
    /// 外面 1 m 一格；块边往下拖 0.4 m 的裙边，两种精度接缝处不漏缝。没有碰撞体 —— 走路还是踩在雪下面的地面上，
    /// 人"陷在雪里"。被踩过的块每帧重建（只建脏的、离得近的）。
    /// </summary>
    public sealed class SnowView
    {
        public readonly SnowField Field;
        readonly Transform root;
        readonly Material mat;
        readonly System.Func<float, float, float> groundY;
        readonly System.Func<float, float, bool> hasGround;
        readonly Dictionary<int, Tile> tiles = new Dictionary<int, Tile>();
        const float NearDist = 40f;
        float refillTimer, stampTimer;

        sealed class Tile
        {
            public int X, Z;
            public GameObject Go;
            public Mesh Mesh;
            public int Step;          // 1 = 0.25 m，4 = 1 m
            public bool[] Ground;     // 这一精度下每个格点有没有地面（缓存）
            public int GroundStep;
        }

        public SnowView(Transform parent, SnowField field, System.Func<float, float, float> groundY, System.Func<float, float, bool> hasGround)
        {
            Field = field;
            this.groundY = groundY;
            this.hasGround = hasGround;
            root = new GameObject("Snow").transform;
            root.SetParent(parent, false);
            mat = Mats.Textured("tex_snow", new Color(0.86f, 0.88f, 0.92f));
            int n = SnowField.TilesPerSide;
            for (int tz = 0; tz < n; tz++)
                for (int tx = 0; tx < n; tx++)
                {
                    float cx = SnowField.Origin + (tx + 0.5f) * SnowField.TileSize, cz = SnowField.Origin + (tz + 0.5f) * SnowField.TileSize;
                    if (cx * cx + cz * cz > (SnowField.Radius + 6f) * (SnowField.Radius + 6f)) continue;
                    var t = new Tile { X = tx, Z = tz, Step = 4 };
                    tiles[SnowField.TileKey(tx, tz)] = t;
                    Build(t);
                }
        }

        /// <summary>每帧：近处的块换成细网格、脏块重建、下雪填沟、人和散落的货压雪。</summary>
        public void Update(float dt, Vector3 camPos, float blizzard, IEnumerable<Vector3> pressers)
        {
            // 下雪把沟填回去（暴风雪几分钟就填平）
            refillTimer += dt;
            if (refillTimer > 0.5f)
            {
                Field.Refill(refillTimer, 0.0008f + 0.004f * blizzard);
                refillTimer = 0f;
            }
            // 散落的货（静止的）压出坑
            stampTimer += dt;
            if (stampTimer > 0.25f && pressers != null)
            {
                stampTimer = 0f;
                foreach (var p in pressers) Field.Stamp(p.x, p.z, 0.35f, 0.15f);
            }
            int rebuilt = 0;
            foreach (var t in tiles.Values)
            {
                float cx = SnowField.Origin + (t.X + 0.5f) * SnowField.TileSize, cz = SnowField.Origin + (t.Z + 0.5f) * SnowField.TileSize;
                float dx = cx - camPos.x, dz = cz - camPos.z;
                int want = dx * dx + dz * dz < NearDist * NearDist ? 1 : 4;
                bool dirty = Field.Dirty.Contains(SnowField.TileKey(t.X, t.Z));
                if ((want != t.Step || (dirty && want == 1)) && rebuilt < 6)
                {
                    t.Step = want;
                    Build(t);
                    rebuilt++;
                    Field.Dirty.Remove(SnowField.TileKey(t.X, t.Z));
                }
                else if (dirty && want == 4 && rebuilt < 6)
                {
                    Build(t);
                    rebuilt++;
                    Field.Dirty.Remove(SnowField.TileKey(t.X, t.Z));
                }
            }
        }

        void Build(Tile t)
        {
            int cells = SnowField.TileCells / t.Step;
            int n = cells + 1;
            float step = SnowField.Cell * t.Step;
            float x0 = SnowField.Origin + t.X * SnowField.TileSize, z0 = SnowField.Origin + t.Z * SnowField.TileSize;
            if (t.Ground == null || t.GroundStep != t.Step)
            {
                t.Ground = new bool[n * n];
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        float x = x0 + i * step, z = z0 + j * step;
                        t.Ground[i + j * n] = Field.InRegion(x, z) && hasGround(x, z);
                    }
                t.GroundStep = t.Step;
            }
            var pos = new Vector3[n * n];
            var h = new float[n * n];
            bool any = false;
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    float x = x0 + i * step, z = z0 + j * step;
                    float d = Field.DepthAtVertex(t.X, t.Z, i * t.Step, j * t.Step);
                    h[i + j * n] = d;
                    pos[i + j * n] = new Vector3(x, groundY(x, z) + d, z);
                    if (t.Ground[i + j * n]) any = true;
                }
            if (!any)
            {
                if (t.Go != null) t.Go.SetActive(false);
                return;
            }
            var verts = new List<Vector3>(n * n + n * 8);
            var norms = new List<Vector3>(n * n + n * 8);
            var uvs = new List<Vector2>(n * n + n * 8);
            var tris = new List<int>(cells * cells * 6 + cells * 24);
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    var p = pos[i + j * n];
                    float hl = pos[Mathf.Max(i - 1, 0) + j * n].y, hr = pos[Mathf.Min(i + 1, n - 1) + j * n].y;
                    float hd = pos[i + Mathf.Max(j - 1, 0) * n].y, hu = pos[i + Mathf.Min(j + 1, n - 1) * n].y;
                    verts.Add(p);
                    norms.Add(new Vector3(hl - hr, 2f * step, hd - hu).normalized);
                    uvs.Add(new Vector2(p.x, p.z) / 2f);
                }
            for (int j = 0; j < cells; j++)
                for (int i = 0; i < cells; i++)
                {
                    int a = i + j * n, b = a + 1, c = a + n, d = c + 1;
                    if (!t.Ground[a] || !t.Ground[b] || !t.Ground[c] || !t.Ground[d]) continue;
                    // 绕向：cross(b−a, c−a) 朝上
                    tris.Add(a); tris.Add(c); tris.Add(d);
                    tris.Add(a); tris.Add(d); tris.Add(b);
                }
            // 裙边：块的四条边往下拖 0.4 m（两种精度的块接在一起时不漏缝）
            void Skirt(int ia, int ib, Vector3 outward)
            {
                if (!t.Ground[ia] || !t.Ground[ib]) return;
                int s = verts.Count;
                verts.Add(verts[ia]); verts.Add(verts[ib]);
                verts.Add(verts[ia] + Vector3.down * 0.4f); verts.Add(verts[ib] + Vector3.down * 0.4f);
                for (int k = 0; k < 4; k++) { norms.Add(norms[ia]); uvs.Add(uvs[k % 2 == 0 ? ia : ib]); }
                var cr = Vector3.Cross(verts[s + 1] - verts[s], verts[s + 2] - verts[s]);
                if (Vector3.Dot(cr, outward) >= 0f) { tris.Add(s); tris.Add(s + 1); tris.Add(s + 2); tris.Add(s + 1); tris.Add(s + 3); tris.Add(s + 2); }
                else { tris.Add(s); tris.Add(s + 2); tris.Add(s + 1); tris.Add(s + 1); tris.Add(s + 2); tris.Add(s + 3); }
            }
            for (int i = 0; i < cells; i++)
            {
                Skirt(i, i + 1, Vector3.back);
                Skirt(i + cells * n, i + 1 + cells * n, Vector3.forward);
                Skirt(i * n, (i + 1) * n, Vector3.left);
                Skirt(cells + i * n, cells + (i + 1) * n, Vector3.right);
            }
            if (t.Go == null)
            {
                t.Go = new GameObject($"snow {t.X},{t.Z}");
                t.Go.transform.SetParent(root, false);
                t.Mesh = new Mesh { name = t.Go.name };
                t.Go.AddComponent<MeshFilter>().sharedMesh = t.Mesh;
                t.Go.AddComponent<MeshRenderer>().sharedMaterial = mat;
                t.Go.isStatic = false;
            }
            t.Go.SetActive(true);
            t.Mesh.Clear();
            t.Mesh.SetVertices(verts);
            t.Mesh.SetNormals(norms);
            t.Mesh.SetUVs(0, uvs);
            t.Mesh.SetTriangles(tris, 0);
            t.Mesh.RecalculateBounds();
        }
    }
}
