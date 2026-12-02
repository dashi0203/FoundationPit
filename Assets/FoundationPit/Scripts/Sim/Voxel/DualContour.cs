using System;
using System.Collections.Generic;

namespace FoundationPit.Sim.Voxel
{
    /// <summary>网格算法的中间结果：共享顶点 + 顶点法线（场的梯度，朝外）。</summary>
    public sealed class SurfaceMesh
    {
        public readonly List<V3> P = new List<V3>();
        public readonly List<V3> N = new List<V3>();
        public readonly List<int> T = new List<int>();
    }

    /// <summary>
    /// Dual Contouring：每个跨过表面的格子放一个顶点，位置按各条边上的交点和法线求最小二乘（QEF），
    /// 所以平面和平面相交的地方会落在棱线上 —— 岩块的锐边、节理面、台阶都是直的，不会像体素那样一级级的，
    /// 也不会像 Marching Cubes 那样被磨圆。
    /// 分块的场（IPieceField）跨块时：交点要么落在某一块自己的面上，要么正好在两块的分界面（节理面）上，
    /// 后者的法线就是节理面的法线。
    /// 区块拼接：每条边只属于一个区块（起点在 [0, n) 内），格子顶点按世界坐标算，相邻区块算出来一样，缝是对齐的。
    /// 三角形绕向和 GreedyMesher 一致：cross(b − a, c − a) 朝外。
    /// </summary>
    public static class DualContour
    {
        [ThreadStatic] static float[] sVal;
        [ThreadStatic] static long[] sPiece;
        [ThreadStatic] static int[] sVidx;

        public static SurfaceMesh Mesh(IPieceField f, V3 origin, int n, float cell)
        {
            int P = n + 2;                  // 采样点下标 0..n+1 对应格点 −1..n
            int count = P * P * P;
            if (sVal == null || sVal.Length < count) { sVal = new float[count]; sPiece = new long[count]; }
            var val = sVal;
            var piece = sPiece;
            bool pos = false, neg = false;
            for (int z = 0; z < P; z++)
                for (int y = 0; y < P; y++)
                    for (int x = 0; x < P; x++)
                    {
                        int i = x + P * (y + P * z);
                        float v = f.Value(origin.X + (x - 1) * cell, origin.Y + (y - 1) * cell, origin.Z + (z - 1) * cell, out long pc);
                        val[i] = v;
                        piece[i] = pc;
                        if (v > 0f) pos = true; else neg = true;
                    }
            if (!pos || !neg) return null;

            int C = n + 1;                  // 格子下标 0..n（格子 = 以采样点为最小角）
            int cc = C * C * C;
            if (sVidx == null || sVidx.Length < cc) sVidx = new int[cc];
            var vidx = sVidx;
            var mesh = new SurfaceMesh();
            int[,] corner = { { 0, 0, 0 }, { 1, 0, 0 }, { 0, 1, 0 }, { 1, 1, 0 }, { 0, 0, 1 }, { 1, 0, 1 }, { 0, 1, 1 }, { 1, 1, 1 } };
            int[,] edges = { { 0, 1 }, { 2, 3 }, { 4, 5 }, { 6, 7 }, { 0, 2 }, { 1, 3 }, { 4, 6 }, { 5, 7 }, { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 } };
            var ata = new float[6];
            var atb = new float[3];
            for (int cz = 0; cz < C; cz++)
                for (int cy = 0; cy < C; cy++)
                    for (int cx = 0; cx < C; cx++)
                    {
                        int ci = cx + C * (cy + C * cz);
                        vidx[ci] = -1;
                        int mask = 0;
                        for (int k = 0; k < 8; k++)
                        {
                            int si = (cx + corner[k, 0]) + P * ((cy + corner[k, 1]) + P * (cz + corner[k, 2]));
                            if (val[si] > 0f) mask |= 1 << k;
                        }
                        if (mask == 0 || mask == 255) continue;
                        Array.Clear(ata, 0, 6);
                        Array.Clear(atb, 0, 3);
                        float mx = 0f, my = 0f, mz = 0f;
                        int nc = 0;
                        // 格子中心（世界坐标），QEF 在以格子为单位的局部坐标里解
                        float ox = origin.X + (cx - 0.5f) * cell, oy = origin.Y + (cy - 0.5f) * cell, oz = origin.Z + (cz - 0.5f) * cell;
                        for (int e = 0; e < 12; e++)
                        {
                            int a = edges[e, 0], b = edges[e, 1];
                            bool sa = (mask & (1 << a)) != 0, sb = (mask & (1 << b)) != 0;
                            if (sa == sb) continue;
                            int ia = (cx + corner[a, 0]) + P * ((cy + corner[a, 1]) + P * (cz + corner[a, 2]));
                            int ib = (cx + corner[b, 0]) + P * ((cy + corner[b, 1]) + P * (cz + corner[b, 2]));
                            var pa = new V3(origin.X + (cx + corner[a, 0] - 1) * cell, origin.Y + (cy + corner[a, 1] - 1) * cell, origin.Z + (cz + corner[a, 2] - 1) * cell);
                            var pb = new V3(origin.X + (cx + corner[b, 0] - 1) * cell, origin.Y + (cy + corner[b, 1] - 1) * cell, origin.Z + (cz + corner[b, 2] - 1) * cell);
                            Crossing(f, pa, pb, val[ia], val[ib], piece[ia], piece[ib], cell, out V3 p, out V3 nm);
                            float lx = (p.X - ox) / cell, ly = (p.Y - oy) / cell, lz = (p.Z - oz) / cell;
                            float d = nm.X * lx + nm.Y * ly + nm.Z * lz;
                            ata[0] += nm.X * nm.X; ata[1] += nm.X * nm.Y; ata[2] += nm.X * nm.Z;
                            ata[3] += nm.Y * nm.Y; ata[4] += nm.Y * nm.Z; ata[5] += nm.Z * nm.Z;
                            atb[0] += nm.X * d; atb[1] += nm.Y * d; atb[2] += nm.Z * d;
                            mx += lx; my += ly; mz += lz;
                            nc++;
                        }
                        mx /= nc; my /= nc; mz /= nc;
                        SolveQef(ata, atb, mx, my, mz, out float vx, out float vy, out float vz);
                        vx = Clamp(vx, -0.5f, 0.5f); vy = Clamp(vy, -0.5f, 0.5f); vz = Clamp(vz, -0.5f, 0.5f);
                        var vp = new V3(ox + vx * cell, oy + vy * cell, oz + vz * cell);
                        vidx[ci] = mesh.P.Count;
                        mesh.P.Add(vp);
                        mesh.N.Add(Gradient(f, vp, cell));
                    }

            // 每条跨过表面的边出一个四边形（四个格子的顶点）
            for (int a = 0; a < 3; a++)
            {
                int u = (a + 1) % 3, v = (a + 2) % 3;
                int[] st = { 1, P, P * P };
                int[] cs = { 1, C, C * C };
                for (int gz = 1; gz <= n; gz++)
                    for (int gy = 1; gy <= n; gy++)
                        for (int gx = 1; gx <= n; gx++)
                        {
                            int si = gx + P * (gy + P * gz);
                            bool s0 = val[si] > 0f, s1 = val[si + st[a]] > 0f;
                            if (s0 == s1) continue;
                            int c11 = gx + C * (gy + C * gz);
                            int c00 = c11 - cs[u] - cs[v], c10 = c11 - cs[v], c01 = c11 - cs[u];
                            int v00 = vidx[c00], v10 = vidx[c10], v11 = vidx[c11], v01 = vidx[c01];
                            if (v00 < 0 || v10 < 0 || v11 < 0 || v01 < 0) continue;
                            bool diag = Dist2(mesh.P[v00], mesh.P[v11]) <= Dist2(mesh.P[v10], mesh.P[v01]);
                            var t = mesh.T;
                            if (s0)
                            {
                                if (diag) { t.Add(v00); t.Add(v10); t.Add(v11); t.Add(v00); t.Add(v11); t.Add(v01); }
                                else { t.Add(v00); t.Add(v10); t.Add(v01); t.Add(v10); t.Add(v11); t.Add(v01); }
                            }
                            else
                            {
                                if (diag) { t.Add(v00); t.Add(v11); t.Add(v10); t.Add(v00); t.Add(v01); t.Add(v11); }
                                else { t.Add(v00); t.Add(v01); t.Add(v10); t.Add(v10); t.Add(v01); t.Add(v11); }
                            }
                        }
            }
            return mesh.T.Count == 0 ? null : mesh;
        }

        static float Dist2(V3 a, V3 b)
        {
            float x = a.X - b.X, y = a.Y - b.Y, z = a.Z - b.Z;
            return x * x + y * y + z * z;
        }

        static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);

        static V3 Lerp(V3 a, V3 b, float t) => new V3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);

        /// <summary>朝外（指向空气）的单位法线：−∇f，在点所在那一块里求。</summary>
        public static V3 Gradient(IPieceField f, V3 p, float cell)
        {
            f.Value(p.X, p.Y, p.Z, out long pc);
            return GradientIn(f, p, pc, cell);
        }

        static V3 GradientIn(IPieceField f, V3 p, long pc, float cell)
        {
            float h = cell * 0.08f;
            float gx = f.ValueIn(p.X + h, p.Y, p.Z, pc) - f.ValueIn(p.X - h, p.Y, p.Z, pc);
            float gy = f.ValueIn(p.X, p.Y + h, p.Z, pc) - f.ValueIn(p.X, p.Y - h, p.Z, pc);
            float gz = f.ValueIn(p.X, p.Y, p.Z + h, pc) - f.ValueIn(p.X, p.Y, p.Z - h, pc);
            float l = (float)Math.Sqrt(gx * gx + gy * gy + gz * gz);
            if (l < 1e-6f) return new V3(0f, 1f, 0f);
            return new V3(-gx / l, -gy / l, -gz / l);
        }

        /// <summary>在一块的连续公式里找根（二分 + 最后线性插值）。</summary>
        static float Root(IPieceField f, V3 a, V3 b, long pc, float t0, float t1, float v0, float v1)
        {
            for (int k = 0; k < 6; k++)
            {
                float tm = (t0 + t1) * 0.5f;
                var pm = Lerp(a, b, tm);
                float vm = f.ValueIn(pm.X, pm.Y, pm.Z, pc);
                if ((vm > 0f) == (v0 > 0f)) { t0 = tm; v0 = vm; } else { t1 = tm; v1 = vm; }
            }
            float den = v0 - v1;
            return Math.Abs(den) < 1e-9f ? (t0 + t1) * 0.5f : t0 + (t1 - t0) * (v0 / den);
        }

        static void Crossing(IPieceField f, V3 a, V3 b, float va, float vb, long pa, long pb, float cell, out V3 p, out V3 n)
        {
            if (pa == pb)
            {
                float t = Root(f, a, b, pa, 0f, 1f, va, vb);
                p = Lerp(a, b, t);
                n = GradientIn(f, p, pa, cell);
                return;
            }
            // 找两块的分界点
            float lo = 0f, hi = 1f;
            for (int k = 0; k < 8; k++)
            {
                float tm = (lo + hi) * 0.5f;
                var pm = Lerp(a, b, tm);
                f.Value(pm.X, pm.Y, pm.Z, out long pc);
                if (pc == pa) lo = tm; else hi = tm;
            }
            float tb = (lo + hi) * 0.5f;
            var q = Lerp(a, b, tb);
            float qa = f.ValueIn(q.X, q.Y, q.Z, pa), qb = f.ValueIn(q.X, q.Y, q.Z, pb);
            if ((qa > 0f) != (va > 0f))
            {
                float t = Root(f, a, b, pa, 0f, tb, va, qa);
                p = Lerp(a, b, t);
                n = GradientIn(f, p, pa, cell);
            }
            else if ((qb > 0f) != (vb > 0f))
            {
                float t = Root(f, a, b, pb, tb, 1f, qb, vb);
                p = Lerp(a, b, t);
                n = GradientIn(f, p, pb, cell);
            }
            else
            {
                // 交点正好在节理面上：法线 = 节理面法线，朝空气那边
                p = q;
                var s = f.SeamNormal(pa, pb);
                float dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
                float dir = s.X * dx + s.Y * dy + s.Z * dz;
                bool towardB = va > 0f; // a 端是实心 → 外法线指向 b
                if ((dir > 0f) != towardB) s = new V3(-s.X, -s.Y, -s.Z);
                n = s;
            }
        }

        /// <summary>解 (AᵀA + λI) x = Aᵀb + λ m（以质心为偏置，平的地方顶点落在质心）。</summary>
        static void SolveQef(float[] ata, float[] atb, float mx, float my, float mz, out float x, out float y, out float z)
        {
            const float lambda = 0.05f;
            double a00 = ata[0] + lambda, a01 = ata[1], a02 = ata[2], a11 = ata[3] + lambda, a12 = ata[4], a22 = ata[5] + lambda;
            // 右边：Aᵀb − AᵀA m + λ m − λ m … 用偏移形式：x = m + (AᵀA + λI)⁻¹ (Aᵀb − AᵀA m)
            double rx = atb[0] - (ata[0] * mx + ata[1] * my + ata[2] * mz);
            double ry = atb[1] - (ata[1] * mx + ata[3] * my + ata[4] * mz);
            double rz = atb[2] - (ata[2] * mx + ata[4] * my + ata[5] * mz);
            double c00 = a11 * a22 - a12 * a12, c01 = a02 * a12 - a01 * a22, c02 = a01 * a12 - a02 * a11;
            double det = a00 * c00 + a01 * c01 + a02 * c02;
            if (Math.Abs(det) < 1e-12) { x = mx; y = my; z = mz; return; }
            double c11 = a00 * a22 - a02 * a02, c12 = a01 * a02 - a00 * a12, c22 = a00 * a11 - a01 * a01;
            x = (float)(mx + (c00 * rx + c01 * ry + c02 * rz) / det);
            y = (float)(my + (c01 * rx + c11 * ry + c12 * rz) / det);
            z = (float)(mz + (c02 * rx + c12 * ry + c22 * rz) / det);
        }
    }
}
