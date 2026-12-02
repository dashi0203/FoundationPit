using System;
using System.Collections.Generic;

namespace FoundationPit.Sim
{
    /// <summary>
    /// 地面上的厚雪（2026-12-02）：一张 0.25 m 一格的高度场（雪面离地面多高），人和货踩出沟、旁边挤出一点雪埂，
    /// 下大雪 / 暴风雪时慢慢填回去。地面本身（体素地面 / 地形）还是走路的碰撞面 —— 人踩下去是"陷在雪里"，
    /// 雪越厚走得越慢。纯规则，不引用 Unity；地面高度和"这里有没有地面"由表现层传进来。
    /// 范围：半径 150 m 以内（坑口 + 小镇）；外面的地形自己把雪的厚度加进高度里（接得上）。
    /// 雪的厚度：平均 0.65 m，起伏 ±0.3 m（风吹出来的雪垄），房子、路、井口作业区被踩实 / 清过（0.12–0.2 m），
    /// 坑沿 2 m 内变薄（雪檐另算）。
    /// </summary>
    public sealed class SnowField
    {
        public const float Cell = 0.25f;
        public const int TileCells = 32;               // 一块 8 m
        public const float TileSize = Cell * TileCells;
        public const float Radius = 150f;
        public const float Packed = 0.08f;             // 踩实以后剩多少
        public static readonly int TilesPerSide = (int)Math.Ceiling(Radius * 2f / TileSize);
        public static readonly float Origin = -TilesPerSide * TileSize * 0.5f;

        readonly Func<float, float, float> groundY;
        readonly Func<float, float, bool> hasGround;
        readonly Func<float, float, float> lipDistance;
        sealed class TileData { public float[] Cur, Base; }
        readonly Dictionary<int, TileData> tiles = new Dictionary<int, TileData>();   // 被改过的块：每个格点现在的雪厚 + 原来的
        public readonly HashSet<int> Dirty = new HashSet<int>();
        readonly List<Clear> clears = new List<Clear>();

        struct Clear
        {
            public float X, Z, HalfX, HalfZ, Cos, Sin, Margin, Depth;
        }

        /// <param name="groundY">地面高度（雪下面）。</param>
        /// <param name="hasGround">这一点有没有地面（坑里没有）。</param>
        /// <param name="lipDistance">离坑沿多远（m，坑外为正）。</param>
        public SnowField(Func<float, float, float> groundY, Func<float, float, bool> hasGround, Func<float, float, float> lipDistance)
        {
            this.groundY = groundY;
            this.hasGround = hasGround;
            this.lipDistance = lipDistance;
        }

        /// <summary>一块被清过 / 踩实的地方（房子周围、路、作业区）：旋转的矩形 + 往外渐变的边。</summary>
        public void AddClear(float x, float z, float halfX, float halfZ, float yawDeg, float margin, float depth)
        {
            double a = yawDeg * Math.PI / 180.0;
            clears.Add(new Clear { X = x, Z = z, HalfX = halfX, HalfZ = halfZ, Cos = (float)Math.Cos(a), Sin = (float)Math.Sin(a), Margin = margin, Depth = depth });
        }

        static float Smooth(float a, float b, float v)
        {
            float t = (v - a) / (b - a);
            t = t < 0f ? 0f : (t > 1f ? 1f : t);
            return t * t * (3f - 2f * t);
        }

        /// <summary>没被踩过时的雪厚（m）。</summary>
        public float BaseDepth(float x, float z)
        {
            float n = Noise.Fbm2(x / 23f, z / 23f, 301) - 0.5f;
            float ridge = Noise.Smooth2(x / 6f + z / 11f, z / 5f - x / 13f, 302) - 0.5f;   // 风吹出来的雪垄
            float d = 0.65f + 0.45f * n + 0.25f * ridge;
            foreach (var c in clears)
            {
                float dx = x - c.X, dz = z - c.Z;
                // Unity 绕 Y 转 yaw：局部 x = cos·dx − sin·dz，局部 z = sin·dx + cos·dz
                float lx = Math.Abs(c.Cos * dx - c.Sin * dz) - c.HalfX, lz = Math.Abs(c.Sin * dx + c.Cos * dz) - c.HalfZ;
                float out_ = Math.Max(lx, lz);
                if (out_ < c.Margin) d = Math.Min(d, c.Depth + (d - c.Depth) * Smooth(0f, c.Margin, out_));
            }
            float lip = lipDistance(x, z);
            d *= Smooth(0.3f, 2.5f, lip);
            return Math.Max(0f, Math.Min(d, 1.2f));
        }

        public bool InRegion(float x, float z) => x * x + z * z < Radius * Radius;

        public static int TileKey(int tx, int tz) => tx * 4096 + tz;

        static void TileOf(float x, float z, out int tx, out int tz)
        {
            tx = (int)Math.Floor((x - Origin) / TileSize);
            tz = (int)Math.Floor((z - Origin) / TileSize);
        }

        float[] GetTile(int tx, int tz, bool create)
        {
            int key = TileKey(tx, tz);
            if (tiles.TryGetValue(key, out var t)) return t.Cur;
            if (!create) return null;
            int n = TileCells + 1;
            var a = new float[n * n];
            float x0 = Origin + tx * TileSize, z0 = Origin + tz * TileSize;
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                    a[i + j * n] = BaseDepth(x0 + i * Cell, z0 + j * Cell);
            tiles[key] = new TileData { Cur = a, Base = (float[])a.Clone() };
            return a;
        }

        public bool IsModified(int tx, int tz) => tiles.ContainsKey(TileKey(tx, tz));

        /// <summary>格点 (i, j) 的雪厚（块的格点 0..32，相邻块共享边上的格点：两边都写）。</summary>
        public float DepthAtVertex(int tx, int tz, int i, int j)
        {
            var a = GetTile(tx, tz, false);
            if (a != null) return a[i + j * (TileCells + 1)];
            return BaseDepth(Origin + tx * TileSize + i * Cell, Origin + tz * TileSize + j * Cell);
        }

        /// <summary>任意一点的雪厚（双线性）。</summary>
        public float DepthAt(float x, float z)
        {
            if (!InRegion(x, z)) return 0f;
            TileOf(x, z, out int tx, out int tz);
            var a = GetTile(tx, tz, false);
            if (a == null) return BaseDepth(x, z);
            float fx = (x - Origin - tx * TileSize) / Cell, fz = (z - Origin - tz * TileSize) / Cell;
            int i = Math.Min((int)fx, TileCells - 1), j = Math.Min((int)fz, TileCells - 1);
            float u = fx - i, v = fz - j;
            int n = TileCells + 1;
            return (a[i + j * n] * (1 - u) + a[i + 1 + j * n] * u) * (1 - v) + (a[i + (j + 1) * n] * (1 - u) + a[i + 1 + (j + 1) * n] * u) * v;
        }

        public float SurfaceY(float x, float z) => groundY(x, z) + DepthAt(x, z);

        /// <summary>
        /// 踩 / 压：半径 radius 内的雪压到 floor（中间最深、边上渐变），压掉的雪一部分挤到外面一圈（雪埂）。
        /// floor 是"离地面多高"。返回压掉了多少（m³，给声音用）。
        /// </summary>
        public float Stamp(float x, float z, float radius, float floor)
        {
            if (!InRegion(x, z) || !hasGround(x, z)) return 0f;
            float outer = radius * 1.7f;
            float removed = 0f;
            int i0 = (int)Math.Floor((x - outer - Origin) / Cell), i1 = (int)Math.Ceiling((x + outer - Origin) / Cell);
            int j0 = (int)Math.Floor((z - outer - Origin) / Cell), j1 = (int)Math.Ceiling((z + outer - Origin) / Cell);
            // 先压
            for (int gj = j0; gj <= j1; gj++)
                for (int gi = i0; gi <= i1; gi++)
                {
                    float px = Origin + gi * Cell, pz = Origin + gj * Cell;
                    float d = (float)Math.Sqrt((px - x) * (px - x) + (pz - z) * (pz - z));
                    if (d > radius) continue;
                    float target = floor + (1f - Smooth(radius, radius * 0.45f, d)) * 0.25f;   // 沟底中间最深
                    float cur = Get(gi, gj);
                    if (cur > target) { removed += (cur - target) * Cell * Cell; Set(gi, gj, target); }
                }
            if (removed <= 0f) return 0f;
            // 挤出来的雪：25% 堆到外面一圈，不超过原来的雪厚 + 0.15 m
            float ringArea = (float)(Math.PI * (outer * outer - radius * radius));
            float add = removed * 0.25f / Math.Max(ringArea, 0.01f);
            for (int gj = j0; gj <= j1; gj++)
                for (int gi = i0; gi <= i1; gi++)
                {
                    float px = Origin + gi * Cell, pz = Origin + gj * Cell;
                    float d = (float)Math.Sqrt((px - x) * (px - x) + (pz - z) * (pz - z));
                    if (d <= radius || d > outer) continue;
                    float cap = BaseAt(gi, gj) + 0.15f;
                    float cur = Get(gi, gj);
                    if (cur < cap) Set(gi, gj, Math.Min(cap, cur + add * 2f * (1f - (d - radius) / (outer - radius))));
                }
            return removed;
        }

        float BaseAt(int gi, int gj)
        {
            if (gi < 0 || gj < 0) return 0f;
            int tx = Math.Min(gi / TileCells, TilesPerSide - 1), tz = Math.Min(gj / TileCells, TilesPerSide - 1);
            if (tiles.TryGetValue(TileKey(tx, tz), out var t)) return t.Base[(gi - tx * TileCells) + (gj - tz * TileCells) * (TileCells + 1)];
            return BaseDepth(Origin + gi * Cell, Origin + gj * Cell);
        }

        float Get(int gi, int gj)
        {
            int tx = Math.Min(gi / TileCells, TilesPerSide - 1), tz = Math.Min(gj / TileCells, TilesPerSide - 1);
            if (gi < 0 || gj < 0) return 0f;
            var a = GetTile(tx, tz, false);
            int i = gi - tx * TileCells, j = gj - tz * TileCells;
            if (a == null) return BaseDepth(Origin + gi * Cell, Origin + gj * Cell);
            return a[i + j * (TileCells + 1)];
        }

        /// <summary>写一个格点；在块的边上时相邻块共享这个点，一起写。</summary>
        void Set(int gi, int gj, float v)
        {
            if (gi < 0 || gj < 0) return;
            int tx = gi / TileCells, tz = gj / TileCells;
            for (int ox = 0; ox <= 1; ox++)
                for (int oz = 0; oz <= 1; oz++)
                {
                    int bx = tx - ox, bz = tz - oz;
                    int i = gi - bx * TileCells, j = gj - bz * TileCells;
                    if (bx < 0 || bz < 0 || bx >= TilesPerSide || bz >= TilesPerSide || i > TileCells || j > TileCells) continue;
                    if (ox == 1 && i != TileCells) continue;
                    if (oz == 1 && j != TileCells) continue;
                    var a = GetTile(bx, bz, true);
                    a[i + j * (TileCells + 1)] = v;
                    Dirty.Add(TileKey(bx, bz));
                }
        }

        /// <summary>下雪 / 暴风雪把沟慢慢填回去：rate m/s（只填被改过的块，不超过原来的厚度）。</summary>
        public void Refill(float dt, float rate)
        {
            if (rate <= 0f) return;
            int n = TileCells + 1;
            var done = new List<int>();
            foreach (var kv in tiles)
            {
                var a = kv.Value.Cur;
                var bs = kv.Value.Base;
                bool any = false, full = true;
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        float b = bs[i + j * n];
                        float v = a[i + j * n];
                        if (v < b) { a[i + j * n] = Math.Min(b, v + rate * dt); any = true; if (a[i + j * n] < b) full = false; }
                        else if (v > b) { a[i + j * n] = Math.Max(b, v - rate * dt * 0.5f); any = true; if (a[i + j * n] > b) full = false; } // 雪埂也被吹平
                    }
                if (any) Dirty.Add(kv.Key);
                if (full) done.Add(kv.Key);
            }
            foreach (var k in done) tiles.Remove(k);
        }

        /// <summary>雪对走路的影响：1 = 不受影响，雪越厚越慢（齐膝 0.6 m 大约慢一半）。</summary>
        public static float WalkFactor(float depth) => 1f - 0.5f * Smooth(0.1f, 0.6f, depth) - 0.15f * Smooth(0.6f, 1.1f, depth);
    }
}
