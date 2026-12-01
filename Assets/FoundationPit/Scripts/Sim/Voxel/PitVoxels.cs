using System;
using System.Collections.Generic;

namespace FoundationPit.Sim.Voxel
{
    /// <summary>体素材质。0 = 空气。贴图名在表现层（PitTextures）。</summary>
    public enum VoxelMat : byte { Air = 0, Rock = 1, RockDark = 2, Concrete = 3, FrozenSoil = 4, Snow = 5 }

    /// <summary>一段挖空的长方体（隧道 / 房间 / 壁龛），世界坐标（m）。</summary>
    public readonly struct CarveBox
    {
        public readonly float X0, X1, Y0, Y1, Z0, Z1;
        public readonly bool Lined; // 四周 0.6 m 是混凝土

        public CarveBox(float x0, float x1, float y0, float y1, float z0, float z1, bool lined = true)
        {
            X0 = x0; X1 = x1; Y0 = y0; Y1 = y1; Z0 = z0; Z1 = z1; Lined = lined;
        }

        public bool Contains(float x, float y, float z) => x > X0 && x < X1 && y > Y0 && y < Y1 && z > Z0 && z < Z1;

        public bool Near(float x, float y, float z, float m) =>
            x > X0 - m && x < X1 + m && y > Y0 - m && y < Y1 + m && z > Z0 - m && z < Z1 + m;
    }

    /// <summary>
    /// 大坑的体素：0.5 m 一格，只在坑壁、坑口地面、坑底和隧道附近生成（其余区域要么全是空气，要么全是实心）。
    /// 全部是解析函数，不存整块体素；每个区块单独采样、单独合并成网格。
    ///   - 坑壁：半径 30 m 的圆，北边提升线那一段（|x| ≤ 12）是平整的竖直混凝土面；其余是粗糙岩壁（±1.2 m）。
    ///   - 坑口 3 m 内往外塌一点；坑口周围 10 m 是体素地面（顶上一层雪）；更远处由表现层的普通地形接上。
    ///   - 每个停靠层往北挖一条隧道 + 一间房；B2 东边有一个脚手架通过去的壁龛。
    /// </summary>
    public sealed class PitVoxels
    {
        public const float Size = WorldLayout.Cell;   // 0.5 m
        public const int Chunk = 16;                  // 一个区块 16³ 格 = 8 m
        public const float RegionMinX = -44f, RegionMaxX = 48f;
        public const float RegionMinZ = -44f, RegionMaxZ = 60f;
        public const float RegionMinY = -152f, RegionMaxY = 0f;
        const int Seed = 1931;

        public readonly List<CarveBox> Carves = new List<CarveBox>();

        public PitVoxels()
        {
            float wall = WorldLayout.NorthWallZ;
            foreach (var l in WorldLayout.Landings)
            {
                float y = -l.Depth;
                switch (l.Id)
                {
                    case "surface":
                        break;
                    case "base":
                        Carves.Add(new CarveBox(-2f, 2f, y, y + 3f, wall - 1f, wall + 4f));
                        Carves.Add(new CarveBox(-6f, 6f, y, y + 3.5f, wall + 4f, wall + 16f));
                        break;
                    case "core":
                        Carves.Add(new CarveBox(-2f, 2f, y, y + 3.5f, wall - 1f, wall + 7f));
                        break;
                    default:
                        Carves.Add(new CarveBox(-2f, 2f, y, y + 3f, wall - 1f, wall + 6f));
                        Carves.Add(new CarveBox(-5f, 5f, y, y + 3.5f, wall + 6f, wall + 16f));
                        break;
                }
            }
            // 风巷：2.4 × 2.8 m 的旧通风巷，往岩体里挖 12 m（风从这里吹出来）
            foreach (var v in WorldLayout.Vents)
                Carves.Add(new CarveBox(v.X - 1.2f, v.X + 1.2f, -v.Depth - 1.4f, -v.Depth + 1.4f, wall - 1f, wall + 12f));
            // B2 东边的壁龛（脚手架走过去）
            Carves.Add(new CarveBox(8.5f, 12f, -75f, -72.5f, wall - 1f, wall + 3.5f));
        }

        /// <summary>坑壁到这一点的"里外"：小于 0 在坑里（空气），大于 0 在岩体里。</summary>
        public float WallSdf(float x, float y, float z)
        {
            float depth = -y;
            float flare = Math.Max(0f, 3f - depth) * 0.8f; // 坑口往外塌
            float r = (float)Math.Sqrt(x * x + z * z);
            float theta = (float)Math.Atan2(z, x);
            float arc = theta * WorldLayout.PitRadius;
            float rough = (Noise.Fbm2(arc / 4f, y / 5f, Seed) - 0.5f) * 2.4f + (Noise.Smooth2(arc / 1.3f, y / 1.3f, Seed + 7) - 0.5f) * 0.8f;
            float circle = r - (WorldLayout.PitRadius + rough + flare);
            if (z <= 0f) return circle;
            float ax = Math.Abs(x);
            float plane = z - WorldLayout.NorthWallZ; // 提升线这一段不往外塌：顶站的停靠平台要正好接上地面
            float half = WorldLayout.FlatWallHalfWidth;
            if (ax <= half) return plane;
            if (ax >= half + 5f) return circle;
            float t = (ax - half) / 5f;
            t = t * t * (3f - 2f * t);
            return plane * (1f - t) + circle * t;
        }

        /// <summary>体素中心在 (x, y, z) 的材质。</summary>
        public VoxelMat MaterialAt(float x, float y, float z)
        {
            if (y > RegionMaxY) return VoxelMat.Air;
            float r2 = x * x + z * z;
            bool outside = x < RegionMinX || x > RegionMaxX || z < RegionMinZ || z > RegionMaxZ || y < RegionMinY;
            if (outside || r2 > WorldLayout.VoxelGroundRadius * WorldLayout.VoxelGroundRadius && y < -0.5f)
                return VoxelMat.Rock; // 区域外一律当实心，不出面
            foreach (var c in Carves)
                if (c.Contains(x, y, z)) return VoxelMat.Air;
            float depth = -y;
            float floor = -WorldLayout.PitDepth + (Noise.Smooth2(x / 3f, z / 3f, Seed + 3) - 0.5f) * 1.2f;
            if (y < floor) return depth > 90f ? VoxelMat.RockDark : VoxelMat.Rock;
            if (WallSdf(x, y, z) < 0f) return VoxelMat.Air;
            if (r2 > WorldLayout.VoxelGroundRadius * WorldLayout.VoxelGroundRadius) return VoxelMat.Air; // 地面以上
            // 实心：选材质
            if (y > -0.5f) return VoxelMat.Snow;
            if (depth < 4f) return VoxelMat.FrozenSoil;
            foreach (var c in Carves)
                if (c.Lined && c.Near(x, y, z, 0.6f)) return VoxelMat.Concrete;
            if (z > 0f && Math.Abs(x) <= WorldLayout.FlatWallHalfWidth + 1f) return VoxelMat.Concrete; // 提升线那一段是衬砌
            float band = depth % 40f;
            if (band > 20f && band < 21.5f) return VoxelMat.Concrete; // 环梁
            return depth > 90f ? VoxelMat.RockDark : VoxelMat.Rock;
        }

        public static int ChunkCountX => (int)Math.Ceiling((RegionMaxX - RegionMinX) / (Size * Chunk));
        public static int ChunkCountY => (int)Math.Ceiling((RegionMaxY - RegionMinY) / (Size * Chunk));
        public static int ChunkCountZ => (int)Math.Ceiling((RegionMaxZ - RegionMinZ) / (Size * Chunk));

        /// <summary>这个区块里可能有可见的面吗（粗判，判错只会多算，不会漏）。</summary>
        public bool ChunkNeeded(int cx, int cy, int cz)
        {
            float span = Size * Chunk;
            float x0 = RegionMinX + cx * span, x1 = x0 + span;
            float y0 = RegionMinY + cy * span, y1 = y0 + span;
            float z0 = RegionMinZ + cz * span, z1 = z0 + span;
            float nx = Clamp(0f, x0, x1), nz = Clamp(0f, z0, z1);
            float rmin = (float)Math.Sqrt(nx * nx + nz * nz);
            float fx = Math.Max(Math.Abs(x0), Math.Abs(x1)), fz = Math.Max(Math.Abs(z0), Math.Abs(z1));
            float rmax = (float)Math.Sqrt(fx * fx + fz * fz);
            if (rmin > WorldLayout.VoxelGroundRadius + 1f) return false;
            if (y1 >= -1f) return true;                                         // 坑口地面
            if (y0 <= -WorldLayout.PitDepth + 2f && rmin < WorldLayout.PitRadius + 4f) return true; // 坑底
            if (rmin < WorldLayout.PitRadius + 4.5f && rmax > WorldLayout.PitRadius - 3.5f) return true; // 坑壁（含北边平整段）
            foreach (var c in Carves)
                if (c.X1 + 1f > x0 && c.X0 - 1f < x1 && c.Y1 + 1f > y0 && c.Y0 - 1f < y1 && c.Z1 + 1f > z0 && c.Z0 - 1f < z1) return true;
            return false;
        }

        static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);

        /// <summary>按体素下标取材质（下标 0 对应区域最小角）。</summary>
        public VoxelMat At(int ix, int iy, int iz) =>
            MaterialAt(RegionMinX + (ix + 0.5f) * Size, RegionMinY + (iy + 0.5f) * Size, RegionMinZ + (iz + 0.5f) * Size);

        /// <summary>生成一个区块的网格（相邻的同材质面合并成大矩形）。空区块返回 null。</summary>
        public VoxelMesh BuildChunk(int cx, int cy, int cz)
        {
            const int S = Chunk;
            const int P = S + 2;
            var grid = new byte[P * P * P];
            int bx = cx * S - 1, by = cy * S - 1, bz = cz * S - 1;
            bool any = false, anyAir = false;
            for (int z = 0; z < P; z++)
                for (int y = 0; y < P; y++)
                    for (int x = 0; x < P; x++)
                    {
                        var m = (byte)At(bx + x, by + y, bz + z);
                        grid[x + P * (y + P * z)] = m;
                        if (x > 0 && y > 0 && z > 0 && x <= S && y <= S && z <= S)
                        {
                            if (m != 0) any = true; else anyAir = true;
                        }
                        else if (m == 0) anyAir = true;
                    }
            if (!any || !anyAir) return null;
            var origin = new V3(RegionMinX + cx * S * Size, RegionMinY + cy * S * Size, RegionMinZ + cz * S * Size);
            var mesh = GreedyMesher.Mesh(grid, S, origin, Size);
            return mesh.VertexCount == 0 ? null : mesh;
        }
    }

    public struct V3
    {
        public float X, Y, Z;
        public V3(float x, float y, float z) { X = x; Y = y; Z = z; }
    }

    /// <summary>一个区块的网格数据（纯数据，Unity 侧转成 Mesh）。每种材质一个子网格。</summary>
    public sealed class VoxelMesh
    {
        public const int MaterialCount = 6;
        public readonly List<V3> Positions = new List<V3>();
        public readonly List<V3> Normals = new List<V3>();
        public readonly List<float> U = new List<float>();
        public readonly List<float> V = new List<float>();
        public readonly List<int>[] Triangles = new List<int>[MaterialCount];
        public int VertexCount => Positions.Count;

        public VoxelMesh()
        {
            for (int i = 0; i < MaterialCount; i++) Triangles[i] = new List<int>();
        }

        public int TriangleCount
        {
            get
            {
                int n = 0;
                foreach (var t in Triangles) n += t.Count / 3;
                return n;
            }
        }
    }

    /// <summary>
    /// 贪心合并：对每个方向的每一层，把"实心、且这一面朝着空气"的同材质格子合并成尽量大的矩形，一个矩形两个三角。
    /// 锯齿状的体素面就这样合并成少量大面。三角形绕向按 Unity 约定（cross(b−a, c−a) 朝外 = 正面）。
    /// </summary>
    public static class GreedyMesher
    {
        public const float TileMeters = 2f; // 一张贴图铺 2 m

        public static VoxelMesh Mesh(byte[] grid, int S, V3 origin, float size)
        {
            int P = S + 2;
            var mesh = new VoxelMesh();
            var mask = new byte[S * S];
            int[] st = { 1, P, P * P };
            for (int a = 0; a < 3; a++)
            {
                int u = (a + 1) % 3, v = (a + 2) % 3;
                for (int s = -1; s <= 1; s += 2)
                {
                    for (int layer = 0; layer < S; layer++)
                    {
                        int n = 0;
                        for (int j = 0; j < S; j++)
                            for (int i = 0; i < S; i++)
                            {
                                int idx = (layer + 1) * st[a] + (i + 1) * st[u] + (j + 1) * st[v];
                                byte m = grid[idx];
                                byte nb = grid[idx + s * st[a]];
                                mask[n++] = m != 0 && nb == 0 ? m : (byte)0;
                            }
                        // 贪心
                        for (int j = 0; j < S; j++)
                            for (int i = 0; i < S;)
                            {
                                byte m = mask[i + j * S];
                                if (m == 0) { i++; continue; }
                                int w = 1;
                                while (i + w < S && mask[i + w + j * S] == m) w++;
                                int h = 1;
                                bool done = false;
                                while (j + h < S && !done)
                                {
                                    for (int k = 0; k < w; k++)
                                        if (mask[i + k + (j + h) * S] != m) { done = true; break; }
                                    if (!done) h++;
                                }
                                Emit(mesh, a, u, v, s, layer, i, j, w, h, m, origin, size);
                                for (int jj = 0; jj < h; jj++)
                                    for (int k = 0; k < w; k++) mask[i + k + (j + jj) * S] = 0;
                                i += w;
                            }
                    }
                }
            }
            return mesh;
        }

        static void Emit(VoxelMesh mesh, int a, int u, int v, int s, int layer, int i, int j, int w, int h, byte mat, V3 origin, float size)
        {
            float plane = layer + (s > 0 ? 1 : 0);
            var c = new V3[4];
            float[] uvU = new float[4], uvV = new float[4];
            int[,] uv = { { i, j }, { i + w, j }, { i + w, j + h }, { i, j + h } };
            float[] o = { origin.X, origin.Y, origin.Z };
            for (int q = 0; q < 4; q++)
            {
                float[] p = new float[3];
                p[a] = plane; p[u] = uv[q, 0]; p[v] = uv[q, 1];
                c[q] = new V3(o[0] + p[0] * size, o[1] + p[1] * size, o[2] + p[2] * size);
                float wu = o[u] + p[u] * size, wv = o[v] + p[v] * size;
                // 竖直面让贴图的 v 沿世界 y，避免岩壁纹理横躺
                if (a == 1) { uvU[q] = wu / TileMeters; uvV[q] = wv / TileMeters; }
                else if (u == 1) { uvU[q] = wv / TileMeters; uvV[q] = wu / TileMeters; }
                else { uvU[q] = wu / TileMeters; uvV[q] = wv / TileMeters; }
            }
            var nrm = new V3(a == 0 ? s : 0, a == 1 ? s : 0, a == 2 ? s : 0);
            int b = mesh.Positions.Count;
            for (int q = 0; q < 4; q++)
            {
                mesh.Positions.Add(c[q]);
                mesh.Normals.Add(nrm);
                mesh.U.Add(uvU[q]);
                mesh.V.Add(uvV[q]);
            }
            var t = mesh.Triangles[mat];
            if (s > 0) { t.Add(b); t.Add(b + 1); t.Add(b + 2); t.Add(b); t.Add(b + 2); t.Add(b + 3); }
            else { t.Add(b); t.Add(b + 2); t.Add(b + 1); t.Add(b); t.Add(b + 3); t.Add(b + 2); }
        }
    }
}
