using System;
using System.Collections.Generic;

namespace FoundationPit.Sim.Voxel
{
    /// <summary>
    /// 分块的标量场：岩体被节理切成一块一块，块和块之间的值是跳变的（台阶 = 节理面）。
    /// 网格算法靠它找锐利的边：同一块里的值连续，跨块时分界面就是节理面。连续的场 piece 一律给 0。
    /// 约定：值 &gt; 0 是实心，&lt; 0 是空气，单位大致是米。
    /// </summary>
    public interface IPieceField
    {
        float Value(float x, float y, float z, out long piece);
        /// <summary>把某一块的公式延伸到这一点（块内连续）。</summary>
        float ValueIn(float x, float y, float z, long piece);
        /// <summary>两块之间分界面的法线（朝向不管）。</summary>
        V3 SeamNormal(long a, long b);
    }

    /// <summary>
    /// 大坑的形状（2026-12-02，见 Docs/PitDesign.md）：全是解析函数，体素和网格都从这里采样。
    ///   - 岩体：坑口 12–17 m 是冻土砂砾滑塌成的漏斗（提升线那边没有）；下面是基岩，每 16–18 m 一道施工台阶往里收，
    ///     整体从 32.5 m 收到 27.5 m 左右；东南有一大片塌方。
    ///   - 基岩按层理（倾 30°）+ 两组近直立的节理切成块，每块凸出 / 凹进不同、块面略倾斜 → 一块块平面的岩壁，台阶上积雪。
    ///   - 冰：叠在岩面外的厚度场，越往上越厚，到 35–70 m 消失（东边大冰瀑最深）；冰柱一条条往下拖，下端分开、变尖。
    ///     冰比岩块厚的地方是光滑的冰面，薄的地方岩块从冰里露出来。
    ///   - 坑口：一半左右的坑沿有冰檐（从地面伸出去的冰顶板）+ 挂下来的冰帘，后面是冰洞；南沿有雪檐。
    /// 坐标：x 东、z 北、y 上，深度 d = −y。
    /// </summary>
    public sealed class PitShape
    {
        public const int Seed = 1931;            // 岩壁：固定（基坑的形状是人挖的，每次一样）
        public const int DefaultIceSeed = 77;    // 冰、雪檐：以后每次下井 / 每天随机（2026-12-02 用户定）
        public readonly int IceSeed;
        public const float R0 = WorldLayout.PitRadius;
        const float TwoPi = (float)(Math.PI * 2);
        const float Circ = TwoPi * R0;

        readonly List<CarveBox> carves;

        // 层理：倾角 30°，倾向 40°；三组节理：走向 15° 直立、105° 倾 80°、倾 60° 的斜裂面
        static readonly V3 Nb = Norm(new V3((float)(Math.Sin(0.52) * Math.Cos(0.70)), (float)Math.Cos(0.52), (float)(Math.Sin(0.52) * Math.Sin(0.70))));
        static readonly V3 N1 = Norm(new V3((float)Math.Cos(0.26), 0f, (float)Math.Sin(0.26)));
        static readonly V3 N2 = Norm(new V3((float)(Math.Cos(1.83) * 0.985), 0.17f, (float)(Math.Sin(1.83) * 0.985)));
        // 第三组：倾 60°（斜着的板状裂面，参考图里那种斜的岩板）
        static readonly V3 N3 = Norm(new V3((float)(Math.Sin(1.05) * Math.Cos(3.84)), (float)Math.Cos(1.05), (float)(Math.Sin(1.05) * Math.Sin(3.84))));
        const float LayerT = 3.2f, S1 = 2.6f, S2 = 3.4f, S3 = 4.1f;

        public static readonly float[] Benches = MakeBenches();
        /// <summary>钢筋混凝土圈梁（开挖时每一层的支护）的深度：每 12 m 一道。</summary>
        public static readonly float[] Rings = MakeRings();

        /// <summary>施工台阶：从 30 m 起每 17 m 一道，到坑底前 10 m。</summary>
        static float[] MakeBenches()
        {
            var l = new List<float>();
            for (float d = 30f; d < WorldLayout.PitDepth - 10f; d += 17f) l.Add((float)Math.Round(d));
            return l.ToArray();
        }

        /// <summary>圈梁：8 m 起每 12 m 一道，到坑底前 4 m。</summary>
        static float[] MakeRings()
        {
            var l = new List<float>();
            for (float d = 8f; d < WorldLayout.PitDepth - 4f; d += 12f) l.Add(d);
            return l.ToArray();
        }
        public const float RingHalfH = 0.45f;

        readonly List<CarveBox> structures = new List<CarveBox>();

        /// <summary>只随角度变的参数，预先按 2048 份做成表（线性插值），采样时不用重复算噪声。</summary>
        sealed class AngleTable
        {
            const int M = 2048;
            readonly float[] v = new float[M + 1];
            public AngleTable(Func<float, float> f)
            {
                for (int i = 0; i < M; i++) v[i] = f((float)i / M);
                v[M] = v[0];
            }
            public float At(float u)
            {
                float x = u * M;
                int i = (int)x;
                if (i < 0) i = 0; else if (i >= M) i = M - 1;
                float t = x - i;
                return v[i] + (v[i + 1] - v[i]) * t;
            }
        }

        readonly AngleTable tNorth, tFunnelD, tFunnelA, tIceEnd, tIceFull, tIceTop, tCurtain, tFront, tDc, tSt, tLip, tFall;
        readonly AngleTable[] tBench = new AngleTable[Benches.Length];

        public PitShape(List<CarveBox> carves, int iceSeed = DefaultIceSeed)
        {
            this.carves = carves;
            IceSeed = iceSeed;
            int I = iceSeed * 1000;
            // 停靠层：洞口的混凝土门框 + 伸进岩体的停靠板（把停靠平台和凹凸的岩壁接上）。门框被隧道挖空后剩一圈。
            float wall = WorldLayout.NorthWallZ;
            foreach (var l in WorldLayout.Landings)
            {
                float y = -l.Depth;
                structures.Add(new CarveBox(-2.6f, 2.6f, y - 0.6f, y, wall - 0.1f, wall + 4f));                 // 停靠板
                if (l.Id != "surface") structures.Add(new CarveBox(-2.9f, 2.9f, y - 0.6f, y + 3.9f, wall - 0.1f, wall + 1.2f)); // 门框
            }
            tNorth = new AngleTable(u => SmoothStep(0.52f, 1.05f, Math.Abs(AngDiff(u * TwoPi, (float)(Math.PI / 2)))));
            tFunnelD = new AngleTable(u => 12f + 5f * AngleNoise(u, 22f, Seed + 1));
            tFunnelA = new AngleTable(u => 6f + 5f * AngleNoise(u, 30f, Seed + 2));  // 坑口最宽约 46 m（小镇的路灯在 49 m 外）
            for (int k = 0; k < Benches.Length; k++)
            {
                int kk = k;
                tBench[k] = new AngleTable(u => (0.3f + 1.1f * AngleNoise(u, 9f, Seed + 40 + kk)) * 7f / Benches.Length); // 不管几道，一共往里收约 6 m
            }
            // 冰的参数都用 IceSeed（东边大冰瀑的位置跟着岩壁的冲沟走，固定）
            tFall = new AngleTable(u => Gauss(AngDiff(u * TwoPi, 0.05f), 0.2f));
            tIceFull = new AngleTable(u => 36f + 8f * AngleNoise(u, 14f, I + 59));                      // 这以上整片都是冰
            tIceEnd = new AngleTable(u => 52f + 14f * AngleNoise(u, 16f, I + 60) + 8f * tFall.At(u));    // 冲沟里的冰最深到这
            tIceTop = new AngleTable(u => 1.4f + 1.8f * AngleNoise(u, 11f, I + 62) + 2.5f * tFall.At(u));
            tCurtain = new AngleTable(u => SmoothStep(0.42f, 0.55f, AngleNoise(u, 24f, I + 70)) * tNorth.At(u));
            tFront = new AngleTable(u => R0 + 0.6f + 1.4f * (AngleNoise(u, 7f, I + 71) - 0.5f));
            tDc = new AngleTable(u => 7f + 9f * AngleNoise(u, 10f, I + 72));
            tSt = new AngleTable(u => 1.4f + 1.4f * AngleNoise(u, 5f, I + 74));
            tLip = new AngleTable(u => 2.5f + 3.5f * AngleNoise(u, 8f, I + 80));
        }

        static float U(float theta)
        {
            float u = theta / TwoPi;
            return u < 0f ? u + 1f : u;
        }

        // ================= 工具 =================

        static V3 Norm(V3 v)
        {
            float l = (float)Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
            return new V3(v.X / l, v.Y / l, v.Z / l);
        }

        static float Dot(V3 a, float x, float y, float z) => a.X * x + a.Y * y + a.Z * z;
        static float Sat(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        public static float SmoothStep(float a, float b, float v)
        {
            float t = Sat((v - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        /// <summary>沿坑壁一圈首尾相接的噪声：u = 角度 / 2π（0..1），y 任意；scale = 一个噪声格多少米。0..1。</summary>
        static float RingNoise(float u, float y, float scaleArc, float scaleY, int seed)
        {
            int period = Math.Max(1, (int)Math.Round(Circ / scaleArc));
            float x = u * period, yy = y / scaleY;
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(yy);
            float fx = x - ix, fy = yy - iy;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            int x0 = ((ix % period) + period) % period, x1 = (x0 + 1) % period;
            float a = Noise.Hash3(x0, iy, 0, seed), b = Noise.Hash3(x1, iy, 0, seed);
            float c = Noise.Hash3(x0, iy + 1, 0, seed), d = Noise.Hash3(x1, iy + 1, 0, seed);
            return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy;
        }

        static float RingFbm(float u, float y, float scaleArc, float scaleY, int seed, int oct)
        {
            float s = 0f, amp = 1f, norm = 0f;
            for (int o = 0; o < oct; o++)
            {
                s += RingNoise(u, y, scaleArc, scaleY, seed + o * 31) * amp;
                norm += amp;
                amp *= 0.5f;
                scaleArc *= 0.5f;
                scaleY *= 0.5f;
            }
            return s / norm;
        }

        /// <summary>只随角度变的噪声（剖面参数用）。</summary>
        static float AngleNoise(float u, float scaleArc, int seed) => RingNoise(u, 0.5f, scaleArc, 1e6f, seed);

        static float AngDiff(float a, float b)
        {
            float d = a - b;
            while (d > Math.PI) d -= TwoPi;
            while (d < -Math.PI) d += TwoPi;
            return d;
        }

        static float Gauss(float x, float w) => (float)Math.Exp(-(x / w) * (x / w));

        // ================= 剖面 =================

        /// <summary>离北边提升线多近：0 = 正对提升线（±30° 内），1 = 远离（60° 外）。</summary>
        public float NorthFade(float theta) => tNorth.At(U(theta));

        public float FunnelDepth(float theta) => tFunnelD.At(U(theta));

        /// <summary>坑壁平均半径（没有岩块的光滑面）。</summary>
        public float WallRadius(float d, float theta)
        {
            float u = U(theta);
            float nf = tNorth.At(u);
            float r = R0 + 2.5f;
            // 漏斗
            float df = tFunnelD.At(u);
            if (d < df)
            {
                float f = tFunnelA.At(u) * nf;
                float t = 1f - Math.Max(0f, d) / df;
                r += f * (float)Math.Pow(t, 1.7) + nf * 1.2f * (RingFbm(u, d, 6f, 4f, Seed + 3, 2) - 0.5f) * 2f * t;
            }
            // 施工台阶：每道往里收（宽 0.3–1.4 m，有的地方塌掉了）
            for (int k = 0; k < Benches.Length; k++)
            {
                if (d <= Benches[k]) break;
                r -= tBench[k].At(u) * Sat((d - Benches[k]) / 0.35f) * nf;   // 提升线那边不收台阶（平台要垂直下去）
            }
            // 大尺度起伏 + 竖向的冲沟（往外凹，冰顺着它流下来）和扶壁（往里凸）
            r += 1.0f * (RingFbm(u, d, 13f, 17f, Seed + 5, 2) - 0.5f) * 2f;
            r += 2.4f * (Gully(u, d) - 0.45f);
            // 东南塌方：一大块凹进去
            float se = Gauss(AngDiff(theta, -0.75f), 0.3f);
            r += 5.5f * se * Gauss(d - 72f, 28f);
            // 提升线背后：岩面至少在 31.8 m（平滑地往里让，不是一刀切）
            float wc = CorridorW(theta);
            if (wc > 0f && r < 31.8f) r += (31.8f - r) * wc;
            return r;
        }

        /// <summary>冲沟：0 = 扶壁（凸），1 = 冲沟（凹）。竖向拉长的噪声，沿坑壁约 11 m 一条。</summary>
        public static float Gully(float u, float d)
        {
            float n = RingNoise(u, d + 7f * RingNoise(u, 0.5f, 30f, 1e6f, Seed + 91), 11f, 45f, Seed + 90);
            return SmoothStep(0.25f, 0.85f, n);
        }

        /// <summary>提升线附近（以正北为中心 ±0.08 rad 满、0.2 rad 外为 0）。</summary>
        static float CorridorW(float theta) => SmoothStep(0.2f, 0.08f, Math.Abs(AngDiff(theta, (float)(Math.PI / 2))));

        /// <summary>岩块起伏的强度：漏斗（冻土）里没有，基岩里满。</summary>
        float BlockAmp(float d, float u)
        {
            float df = tFunnelD.At(u);
            float nf = tNorth.At(u);
            return 1f - nf * (1f - SmoothStep(df - 1f, df + 3f, d));   // 漏斗（冻土）里没有岩块；提升线那边没有漏斗
        }

        /// <summary>提升线的平台通道：|x| &lt; 3 m 内岩块不许伸到 NorthWallZ 前面（只有这一窄条，其余是自然岩壁）。</summary>
        public static bool InHoistCorridor(float x, float z) => z > 10f && Math.Abs(x) < 3f;

        public float FloorY(float x, float z, float r, float theta)
        {
            float rw = WallRadius(WorldLayout.PitDepth - 2f, theta);
            float talus = Math.Max(0f, r - (rw - 9f)) * 0.55f;
            float se = Gauss(AngDiff(theta, -0.75f), 0.35f) * Math.Max(0f, r - 10f) * 0.45f; // 塌方的碎石锥
            float n = (Noise.Smooth2(x / 3f, z / 3f, Seed + 3) - 0.5f) * 1.2f + (Noise.Smooth2(x / 1.1f, z / 1.1f, Seed + 4) - 0.5f) * 0.5f;
            return -WorldLayout.PitDepth + talus + se + n;
        }

        // ================= 岩块 =================

        static long Pack(int i, int j1, int j2, int j3) =>
            ((long)(i + 32768) << 48) | ((long)(j1 + 32768) << 32) | ((long)(j2 + 32768) << 16) | (long)(j3 + 32768);

        static void Unpack(long p, out int i, out int j1, out int j2, out int j3)
        {
            i = (int)((p >> 48) & 0xFFFF) - 32768;
            j1 = (int)((p >> 32) & 0xFFFF) - 32768;
            j2 = (int)((p >> 16) & 0xFFFF) - 32768;
            j3 = (int)(p & 0xFFFF) - 32768;
        }

        /// <summary>层理坐标（层厚 1–4 m 不等）。只依赖 p·Nb，所以分界面的法线就是 Nb。</summary>
        static float LayerCoord(float x, float y, float z)
        {
            float u = Dot(Nb, x, y, z);
            // 扭曲量要小到导数恒为正（以前会折回去，切出很薄的片 → 截图里的黑色薄板）
            return u / LayerT + 0.25f * (float)Math.Sin(u * 0.37f) + 0.08f * (float)Math.Sin(u * 1.13f + 1.7f);
        }

        static void BlockCoords(float x, float y, float z, out float lb, out float c1, out float c2, out float c3, out int i)
        {
            lb = LayerCoord(x, y, z);
            i = (int)Math.Floor(lb);
            c1 = Dot(N1, x, y, z) / S1 + Noise.Hash(i, Seed + 21);
            c2 = Dot(N2, x, y, z) / S2 + Noise.Hash(i, Seed + 22);
            c3 = Dot(N3, x, y, z) / S3 + Noise.Hash(i, Seed + 23);
        }

        public static long BlockAt(float x, float y, float z)
        {
            BlockCoords(x, y, z, out _, out float c1, out float c2, out float c3, out int i);
            return Pack(i, (int)Math.Floor(c1), (int)Math.Floor(c2), (int)Math.Floor(c3));
        }

        /// <summary>三维值噪声（0..1）。</summary>
        static float Noise3(float x, float y, float z, int seed)
        {
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y), iz = (int)Math.Floor(z);
            float fx = x - ix, fy = y - iy, fz = z - iz;
            fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy); fz = fz * fz * (3f - 2f * fz);
            float c000 = Noise.Hash3(ix, iy, iz, seed), c100 = Noise.Hash3(ix + 1, iy, iz, seed);
            float c010 = Noise.Hash3(ix, iy + 1, iz, seed), c110 = Noise.Hash3(ix + 1, iy + 1, iz, seed);
            float c001 = Noise.Hash3(ix, iy, iz + 1, seed), c101 = Noise.Hash3(ix + 1, iy, iz + 1, seed);
            float c011 = Noise.Hash3(ix, iy + 1, iz + 1, seed), c111 = Noise.Hash3(ix + 1, iy + 1, iz + 1, seed);
            float a0 = c000 + (c100 - c000) * fx, a1 = c010 + (c110 - c010) * fx;
            float b0 = c001 + (c101 - c001) * fx, b1 = c011 + (c111 - c011) * fx;
            float a = a0 + (a1 - a0) * fy, b = b0 + (b1 - b0) * fy;
            return a + (b - a) * fz;
        }

        // 块中心的最小二乘：四组平面的法线固定，(Σ n nᵀ)⁻¹ 预先算好
        static readonly float[] CenterInv = InvertNormalMatrix();

        static float[] InvertNormalMatrix()
        {
            V3[] ns = { Nb, N1, N2, N3 };
            double a00 = 0, a01 = 0, a02 = 0, a11 = 0, a12 = 0, a22 = 0;
            foreach (var n in ns)
            {
                a00 += n.X * n.X; a01 += n.X * n.Y; a02 += n.X * n.Z;
                a11 += n.Y * n.Y; a12 += n.Y * n.Z; a22 += n.Z * n.Z;
            }
            double c00 = a11 * a22 - a12 * a12, c01 = a02 * a12 - a01 * a22, c02 = a01 * a12 - a02 * a11;
            double det = a00 * c00 + a01 * c01 + a02 * c02;
            double c11 = a00 * a22 - a02 * a02, c12 = a01 * a02 - a00 * a12, c22 = a00 * a11 - a01 * a01;
            return new[] { (float)(c00 / det), (float)(c01 / det), (float)(c02 / det), (float)(c11 / det), (float)(c12 / det), (float)(c22 / det) };
        }

        /// <summary>块的大致中心（世界坐标）。</summary>
        static V3 BlockCenter(int i, int j1, int j2, int j3)
        {
            // 层理坐标是扭过的：牛顿法解 LayerCoord(u) = i + 0.5
            float u = (i + 0.5f) * LayerT;
            for (int k = 0; k < 3; k++)
            {
                float g = u / LayerT + 0.25f * (float)Math.Sin(u * 0.37f) + 0.08f * (float)Math.Sin(u * 1.13f + 1.7f) - (i + 0.5f);
                float dg = 1f / LayerT + 0.25f * 0.37f * (float)Math.Cos(u * 0.37f) + 0.08f * 1.13f * (float)Math.Cos(u * 1.13f + 1.7f);
                u -= g / dg;
            }
            float t1 = (j1 + 0.5f - Noise.Hash(i, Seed + 21)) * S1;
            float t2 = (j2 + 0.5f - Noise.Hash(i, Seed + 22)) * S2;
            float t3 = (j3 + 0.5f - Noise.Hash(i, Seed + 23)) * S3;
            float bx = Nb.X * u + N1.X * t1 + N2.X * t2 + N3.X * t3;
            float by = Nb.Y * u + N1.Y * t1 + N2.Y * t2 + N3.Y * t3;
            float bz = Nb.Z * u + N1.Z * t1 + N2.Z * t2 + N3.Z * t3;
            var m = CenterInv;
            return new V3(m[0] * bx + m[1] * by + m[2] * bz, m[1] * bx + m[3] * by + m[4] * bz, m[2] * bx + m[4] * by + m[5] * bz);
        }

        /// <summary>
        /// 这一块往坑里凸出多少（m，负数 = 凹进去）；块面是一个略斜的平面。
        /// 主要的起伏按块中心取三维噪声，所以相邻的块高差不大（0.2–0.6 m 的台阶），不会一块凸出去成刺、
        /// 也少有悬空的薄板；每块自己的随机量和倾斜都小。
        /// </summary>
        static float BlockOffset(long piece, float x, float y, float z)
        {
            Unpack(piece, out int i, out int j1, out int j2, out int j3);
            BlockCoords(x, y, z, out float lb, out float c1, out float c2, out float c3, out _);
            var c = BlockCenter(i, j1, j2, j3);
            float big = (Noise3(c.X / 7f, c.Y / 7f, c.Z / 7f, Seed + 200) - 0.5f) * 2.6f
                      + (Noise3(c.X / 2.8f, c.Y / 2.8f, c.Z / 2.8f, Seed + 201) - 0.5f) * 0.9f;
            int jj = j2 * 7919 + j3;
            float layer = (Noise.Hash(i, Seed + 11) - 0.55f) * 0.5f;      // 软层略凹、硬层略凸
            float blk = (Noise.Hash3(i, j1, jj, Seed + 3) - 0.5f) * 0.5f;
            float l1 = c1 - j1 - 0.5f, l2 = c2 - j2 - 0.5f, l3 = c3 - j3 - 0.5f, lu = lb - i - 0.5f;
            float t1 = (Noise.Hash3(i, j1, jj, Seed + 5) - 0.5f) * 1.5f;
            float t2 = (Noise.Hash3(i, j1, jj, Seed + 6) - 0.5f) * 1.5f;
            float t3 = (Noise.Hash3(i, j1, jj, Seed + 7) - 0.5f) * 1.2f;
            float t4 = (Noise.Hash3(i, j1, jj, Seed + 8) - 0.5f) * 1.0f;
            return big + layer + blk + (t1 * l1 * S1 + t2 * l2 * S2 + t4 * l3 * S3 + t3 * lu * LayerT) * 0.2f;
        }

        public static V3 SeamNormalOf(long a, long b)
        {
            Unpack(a, out int ia, out int a1, out int a2, out _);
            Unpack(b, out int ib, out int b1, out int b2, out _);
            if (ia != ib) return Nb;
            if (a1 != b1) return N1;
            if (a2 != b2) return N2;
            return N3;
        }

        // ================= 岩体场 =================

        /// <summary>到盒子的有向距离（外面为正）。</summary>
        static float BoxOutside(in CarveBox c, float x, float y, float z)
        {
            float cx = (c.X0 + c.X1) * 0.5f, cy = (c.Y0 + c.Y1) * 0.5f, cz = (c.Z0 + c.Z1) * 0.5f;
            float qx = Math.Abs(x - cx) - (c.X1 - c.X0) * 0.5f;
            float qy = Math.Abs(y - cy) - (c.Y1 - c.Y0) * 0.5f;
            float qz = Math.Abs(z - cz) - (c.Z1 - c.Z0) * 0.5f;
            float ox = Math.Max(qx, 0f), oy = Math.Max(qy, 0f), oz = Math.Max(qz, 0f);
            return (float)Math.Sqrt(ox * ox + oy * oy + oz * oz) + Math.Min(Math.Max(qx, Math.Max(qy, qz)), 0f);
        }

        /// <summary>
        /// 混凝土（圈梁 + 停靠层的门框、停靠板），单独出网格：和岩石互相穿插，交线由深度缓冲决定（干净的直线，
        /// 不会像按三角形分材质那样一排锯齿）。里面为正。
        /// </summary>
        public float Concrete(float x, float y, float z)
        {
            float d = -y;
            float f = StructureField(x, y, z);
            if (d > 1f)
            {
                float r = (float)Math.Sqrt(x * x + z * z);
                if (r > R0 - 6f && r < R0 + 14f)
                {
                    float theta = (float)Math.Atan2(z, x);
                    float beam = RingBeam(r, U(theta), d, WallRadius(d, theta));
                    if (beam > -5f && InHoistCorridor(x, z)) beam = Math.Min(beam, z - (WorldLayout.NorthWallZ - 0.1f));
                    f = Math.Max(f, beam);
                }
            }
            return Math.Min(f, CarveField(x, y, z));
        }

        /// <summary>停靠层的混凝土（门框、停靠板）：里面为正。</summary>
        public float StructureField(float x, float y, float z)
        {
            float f = -1e6f;
            foreach (var c in structures)
                if (c.Near(x, y, z, 2f)) f = Math.Max(f, -BoxOutside(c, x, y, z));
            return f;
        }

        public bool InStructure(float x, float y, float z)
        {
            foreach (var c in structures)
                if (c.Near(x, y, z, 0.05f)) return true;
            return false;
        }

        /// <summary>
        /// 圈梁：高 0.9 m、厚 1.4 m 的钢筋混凝土带，正面在平均岩面后面 0.25 m —— 岩块凸出来的地方把它挡住，
        /// 凹进去的地方露出来（隐约一层一层的）。断断续续：越浅越残（坑口那几道大多塌了），断口和剥落的地方露钢筋（网格后处理加）。
        /// 里面为正。
        /// </summary>
        public float RingBeam(float r, float u, float d, float rs)
        {
            int k = (int)Math.Round((d - 8f) / 12f);
            if (k < 0 || k >= Rings.Length) return -10f;
            float dk = d - Rings[k];
            if (Math.Abs(dk) > RingHalfH + 0.6f) return -10f;
            float keep = RingNoise(u, k * 17.3f, 7f, 1e6f, Seed + 120 + k) * 0.75f + RingNoise(u, k * 5.1f, 2.2f, 1e6f, Seed + 140 + k) * 0.25f;
            float th = 0.62f - 0.3f * Sat(d / 120f);                     // 浅的残、深的完整
            float presence = (keep - th) * 6f;
            float spall = RingNoise(u, dk + k * 3f, 1.1f, 0.6f, Seed + 160 + k);
            float face = rs + 0.25f + (spall > 0.68f ? (spall - 0.68f) * 2.2f : 0f); // 剥落：表面往里缺一块
            float vert = RingHalfH - Math.Abs(dk) - (spall > 0.8f ? 0.2f : 0f);
            float rad = Math.Min(r - face, rs + 1.65f - r);
            return Math.Min(Math.Min(vert, rad), presence);
        }

        /// <summary>这一点在圈梁里吗（材质用）。</summary>
        public bool InRingBeam(float x, float y, float z)
        {
            float d = -y;
            float r = (float)Math.Sqrt(x * x + z * z);
            float theta = (float)Math.Atan2(z, x);
            return RingBeam(r, U(theta), d, WallRadius(d, theta)) > -0.04f;
        }

        public float CarveField(float x, float y, float z)
        {
            float f = 1e6f;
            foreach (var c in carves)
                if (c.Near(x, y, z, 2f)) f = Math.Min(f, BoxOutside(c, x, y, z));
            return f;
        }

        public float RockIn(float x, float y, float z, long piece)
        {
            float d = -y;
            float r = (float)Math.Sqrt(x * x + z * z);
            float theta = (float)Math.Atan2(z, x);
            float u = U(theta);
            float rs = WallRadius(d, theta);
            float amp = BlockAmp(d, u) * (1f - 0.6f * CorridorW(theta));
            float h = amp > 0f ? amp * BlockOffset(piece, x, y, z) : 0f;
            float fw = r - (rs - h);
            if (InHoistCorridor(x, z)) fw = Math.Min(fw, z - (WorldLayout.NorthWallZ - 0.1f));
            float f = Math.Min(fw, -y);
            // 52 m 外的地面交给地形（体素地面在那里降到 −1.5 m，藏在地形下面，不会从地形的起伏里冒出方块边）
            if (r > WorldLayout.VoxelGroundRadius + 0.5f) f = Math.Min(f, Math.Max(WorldLayout.VoxelGroundRadius + 0.5f - r, -y - 1.5f));
            float floor = FloorY(x, z, r, theta);
            if (z > 10f && Math.Abs(x) < 4f) floor = Math.Min(floor, -WorldLayout.PitDepth); // 提升线底下不堆碎石（平台要下到底部限位）
            f = Math.Max(f, floor - y);
            return Math.Min(f, CarveField(x, y, z));
        }

        public float Rock(float x, float y, float z, out long piece)
        {
            piece = BlockAt(x, y, z);
            return RockIn(x, y, z, piece);
        }

        // ================= 冰 =================


        /// <summary>平滑的 min（k 越大边越圆）。</summary>
        static float SMin(float a, float b, float k)
        {
            float h = Math.Max(k - Math.Abs(a - b), 0f) / k;
            return Math.Min(a, b) - h * h * k * 0.25f;
        }

        /// <summary>冰檐前缘的半径（y 是高度：前缘上下也有起伏，像挂下来的冰）。</summary>
        float LipRadius(float u, float y)
        {
            int I = IceSeed * 1000;
            return FrontRadius(u, -y) + 1.6f * (RingNoise(u, 0.5f, 3.5f, 1e6f, I + 76) - 0.5f) + 0.5f * (RingNoise(u, y, 1.4f, 1.1f, I + 77) - 0.5f);
        }

        /// <summary>冰檐有多少（0..1）：一整圈，只在提升线头上平滑收掉。</summary>
        static float EaveMask(float theta) => SmoothStep(0.12f, 0.32f, Math.Abs(AngDiff(theta, (float)(Math.PI / 2))));

        /// <summary>地面的厚雪铺在哪：岩石地面上，或者冰檐顶上（雪从坑沿翻过去）。</summary>
        public bool SnowGround(float x, float z) => Rock(x, -0.3f, z, out _) > 0f || Ice(x, -0.15f, z) > 0f;

        /// <summary>离坑沿多远（m，坑外为正）：有冰檐的地方从冰檐前缘算，雪在最后 2 m 变薄。</summary>
        public float LipDistance(float x, float z)
        {
            float theta = (float)Math.Atan2(z, x);
            float r = (float)Math.Sqrt(x * x + z * z);
            float rim = WallRadius(0f, theta);
            float m = EaveMask(theta);
            if (m < 0.5f) return r - rim;
            return r - Math.Min(rim, LipRadius(U(theta), 0f) + 0.6f);
        }

        /// <summary>平滑的 max（k 越大边越圆）：冰的各部分接起来没有折痕。</summary>
        static float SMax(float a, float b, float k)
        {
            float h = Math.Max(k - Math.Abs(a - b), 0f) / k;
            return Math.Max(a, b) + h * h * k * 0.25f;
        }

        /// <summary>冰消失的深度（冰柱下端再上下错开 ±7 m）。</summary>
        public float IceEnd(float theta) => tIceEnd.At(U(theta));

        /// <summary>冰檐前缘的半径（冰帘挂在这里）。</summary>
        float FrontRadius(float u, float d) => tFront.At(u) - 2.0f * SmoothStep(5f, -0.5f, d);

        public float Ice(float x, float y, float z)
        {
            float d = -y;
            if (d > 80f || d < -3f) return -10f;
            float r = (float)Math.Sqrt(x * x + z * z);
            float theta = (float)Math.Atan2(z, x);
            float u = U(theta);
            const float nIce = 1f;
            float rs = WallRadius(d, theta);

            // ---- 冰壁：上面约 40 m 整片都是冰（厚 2.6–5 m 以上，比岩块凸出的还厚，岩石只能透过冰隐约看见）；
            //      再往下只剩冲沟里流下来的冰，一条条冰柱宽窄不一、会弯，往下分开变尖，到 52–70 m 消失。
            int I = IceSeed * 1000;
            float colW = 2.2f;
            int period = (int)Math.Round(Circ / colW);
            float ca = u * period + 1.3f * (RingNoise(u, d, 7f, 14f, I + 64) - 0.5f) * 2f;
            int ci = (int)Math.Floor(ca);
            float cf = ca - ci;
            int cw = ((ci % period) + period) % period;
            float full = tIceFull.At(u);
            float tip = tIceEnd.At(u) + (Noise.Hash(cw, I + 61) - 0.5f) * 14f;
            if (d > Math.Max(tip, full + 4f)) return -10f;
            float fall = tFall.At(u);
            float bump = 1f - (2f * cf - 1f) * (2f * cf - 1f);           // 冰柱横截面：中间厚两边薄
            float cwid = 0.5f + Noise.Hash(cw, I + 65);                    // 这一条有多粗
            // 整片冰的厚度
            float tFull = 2.6f + 2.6f * RingFbm(u, d, 9f, 14f, I + 68, 2) + 2.5f * fall;
            float pillar = RingNoise(u, d * 0.3f, 7f, 30f, I + 69);                       // 几米宽的竖向冰柱鼓包（远处能看出明暗）
            tFull += 1.6f * SmoothStep(0.45f, 0.9f, pillar) * Sat(1f - d / (full + 4f));
            tFull *= 0.88f + 0.12f * (float)Math.Sqrt(bump);               // 竖向的流痕（浅）
            // 冲沟里的冰
            float gcover = Math.Max(SmoothStep(0.45f, 0.75f, Gully(u, d)), SmoothStep(0.3f, 0.7f, fall));
            float tg = Sat(1f - Math.Max(0f, d - full + 8f) / Math.Max(tip - full + 8f, 1f));
            float sep = SmoothStep(0.25f, 0.9f, 1f - tg);                   // 越往下越分开
            float tGully = tIceTop.At(u) * 1.6f * gcover * (float)Math.Pow(tg, 0.8);
            tGully *= (1f - sep) + sep * (0.2f + 0.8f * (float)Math.Sqrt(bump)) * cwid;
            float w = SmoothStep(full - 3f, full + 3f, d);
            float T = (tFull * (1f - w) + tGully * w) * nIce;
            T *= 0.8f + 0.4f * RingNoise(u, d, 3.2f, 4.5f, I + 63);       // 鼓包
            T += 0.35f * (RingNoise(u, d, 0.9f, 1.6f, I + 66) - 0.5f) * Sat(T - 0.6f);   // 小的流痕起伏
            if (d < full - 1f) T = Math.Max(T, 2.3f * nIce);                // 整片冰的地方保证盖住岩块
            float wc = CorridorW(theta);                                    // 平台走的那一条：冰被常年蹭薄（平滑变薄，不是竖着切一刀）
            if (wc > 0f) T = T * (1f - wc) + Math.Min(T, rs - (WorldLayout.NorthWallZ + 0.4f)) * wc;
            float f = Math.Min(r - (rs - T), T - 0.6f);                   // 薄于 0.6 m 的不要（网格会碎）
            f = Math.Min(f, Math.Min(-y, rs + 2.5f - r)); // 不高出地面；岩面后面 2.5 m 封口（藏在岩体里）

            // ---- 坑沿：冰檐顶板 + 冰帘（后面是冰洞）
            // 冰檐一整圈都有（2026-12-02：收口要连续），只在提升线头上让开（平滑收掉）
            float mask = EaveMask(theta);
            if (mask > 0.01f && d < 22f)
            {
                float rf = FrontRadius(u, d);
                float rim = WallRadius(0f, theta);
                // 冰帘：厚 1.4–2.8 m，挂到 7–16 m，下端是一根根冰柱
                float dc = tDc.At(u) + (Noise.Hash(cw, I + 73) - 0.5f) * 5f;
                float st = tSt.At(u);
                float sepC = SmoothStep(0.4f, 1f, d / dc);
                float groove = (1f - bump) * (0.25f + 0.9f * sepC);
                float inner = rf + groove;
                float thick = st * ((1f - sepC) + sepC * (0.5f + 0.5f * bump));
                thick *= (float)Math.Sqrt(Sat((dc - d) / 3f));               // 下端越来越细，收成冰柱尖，不是平切
                float shell = Math.Min(r - inner, inner + thick - r);
                shell = Math.Min(shell, thick - 0.8f);
                shell = Math.Min(shell, 0.4f - y);
                // 冰檐顶板：从地面伸到冰帘顶上。截面是圆的（2026-12-02：以前前缘是一整条竖直的平面，上下棱是直角）：
                //   前缘沿坑沿、上下都有起伏；檐顶靠近前缘鼓起一道雪脊；檐底往前缘越来越薄；上下棱用平滑 min 磨圆。
                float lip = LipRadius(u, y);
                float under = -2.3f + 0.9f * (RingNoise(u, r, 4f, 3f, I + 75) - 0.5f) + 1.6f * SmoothStep(lip + 3.5f, lip, r);
                float pillow = 0.9f * RingFbm(u, 0.5f, 6f, 1e6f, I + 78, 2) - 0.2f;           // 沿坑沿高低起伏的雪枕
                float roofTop = 0.45f + (0.35f + pillow) * Gauss(r - (lip + 1.3f), 1.6f) - 0.6f * SmoothStep(rim, rim + 4f, r);   // 雪脊；往外慢慢没进地面
                float roof = SMin(y - under, roofTop - y, 0.9f);
                roof = SMin(roof, r - lip, 1.1f);
                roof = Math.Min(roof, rim + 4f - r);
                float rimIce = SMax(shell, roof, 0.8f) - (1f - mask) * 6f;
                f = SMax(f, rimIce, 0.8f);
            }
            return Math.Min(f, CarveField(x, y, z) - 0.3f);
        }

        // ================= 雪檐（南沿） =================

        static float SouthW(float theta) => Gauss(AngDiff(theta, -(float)(Math.PI / 2)), 0.55f);

        /// <summary>南沿的雪檐：从地面往坑里悬出 3–6 m，上面鼓起来，前缘圆。</summary>
        public float Cornice(float x, float y, float z)
        {
            if (y < -4f || y > 3f) return -10f;
            float theta = (float)Math.Atan2(z, x);
            float ws = SouthW(theta);
            if (ws < 0.08f) return -10f;
            float u = U(theta);
            float r = (float)Math.Sqrt(x * x + z * z);
            float rf = FrontRadius(u, 0f);
            float lip = rf - tLip.At(u) * ws;   // 雪檐前缘
            float rim = WallRadius(0f, theta);
            // 风从南往北吹：外面（迎风）是缓坡，雪脊在前缘后 2 m，前缘圆着悬出去
            float h = 0.4f + 1.8f * ws * (0.8f + 0.4f * RingNoise(u, r, 5f, 4f, IceSeed * 1000 + 81));
            float rc = lip + 2f;
            float top = r < rc ? h * (0.55f + 0.45f * SmoothStep(lip, rc, r)) : h * (1f - SmoothStep(rc, rim + 10f, r));
            float bot = top - (0.4f + 2.5f * SmoothStep(lip, lip + 5f, r));
            float f = Math.Min(top - y, y - bot);
            f = Math.Min(f, r - lip);
            f = Math.Min(f, rim + 10f - r);
            return f;
        }

        // ================= 给网格算法的场 =================

        public sealed class RockField : IPieceField
        {
            readonly PitShape s;
            public RockField(PitShape s) { this.s = s; }
            public float Value(float x, float y, float z, out long piece) => s.Rock(x, y, z, out piece);
            public float ValueIn(float x, float y, float z, long piece) => s.RockIn(x, y, z, piece);
            public V3 SeamNormal(long a, long b) => SeamNormalOf(a, b);
        }

        public sealed class ConcreteField : IPieceField
        {
            readonly PitShape s;
            public ConcreteField(PitShape s) { this.s = s; }
            public float Value(float x, float y, float z, out long piece) { piece = 0; return s.Concrete(x, y, z); }
            public float ValueIn(float x, float y, float z, long piece) => s.Concrete(x, y, z);
            public V3 SeamNormal(long a, long b) => new V3(0f, 1f, 0f);
        }

        public sealed class IceField : IPieceField
        {
            readonly PitShape s;
            public IceField(PitShape s) { this.s = s; }
            public float Value(float x, float y, float z, out long piece) { piece = 0; return s.Ice(x, y, z); }
            public float ValueIn(float x, float y, float z, long piece) => s.Ice(x, y, z);
            public V3 SeamNormal(long a, long b) => new V3(0f, 1f, 0f);
        }

        public sealed class CorniceField : IPieceField
        {
            readonly PitShape s;
            public CorniceField(PitShape s) { this.s = s; }
            public float Value(float x, float y, float z, out long piece) { piece = 0; return s.Cornice(x, y, z); }
            public float ValueIn(float x, float y, float z, long piece) => s.Cornice(x, y, z);
            public V3 SeamNormal(long a, long b) => new V3(0f, 1f, 0f);
        }
    }
}
