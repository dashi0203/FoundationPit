using System;
using System.Collections.Generic;

namespace FoundationPit.Sim.Voxel
{
    /// <summary>体素材质。0 = 空气。贴图名在表现层（WorldBuilder / PitPreview）。</summary>
    public enum VoxelMat : byte { Air = 0, Rock = 1, RockDark = 2, Concrete = 3, FrozenSoil = 4, Snow = 5, Ice = 6, RockFrost = 7, Rebar = 8 }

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
    /// 大坑：形状全在 <see cref="PitShape"/>（岩块、冰、雪檐，解析函数）。这里有两件事：
    ///   1. 体素数据层：<see cref="MaterialAt"/> 按 0.5 m 一格给材质，给规则用（能不能爬、哪里是冰、以后改地形）；
    ///   2. 画面 / 碰撞：每个 8 m 区块用 Dual Contouring 出网格（岩石平面着色、锐边；冰平滑着色），按三角形分材质。
    /// 每个停靠层往北挖一条隧道 + 一间房；B2 东边有一个脚手架通过去的壁龛；两条风巷。
    /// </summary>
    public sealed class PitVoxels
    {
        public const float Size = WorldLayout.Cell;   // 0.5 m（体素数据层）
        public const int Chunk = 16;                  // 一个区块 16³ 格 = 8 m
        public const float MeshCell = 0.5f;           // 出网格的采样间距
        public const float RegionMinX = -56f, RegionMaxX = 56f;
        public const float RegionMinZ = -56f, RegionMaxZ = 60f;
        public const float RegionMinY = -WorldLayout.PitDepth - 2f, RegionMaxY = 8f;
        public const float TileMeters = 2f;           // 一张贴图铺 2 m

        public readonly List<CarveBox> Carves = new List<CarveBox>();
        public readonly PitShape Shape;
        readonly PitShape.RockField rockField;
        readonly PitShape.IceField iceField;
        readonly PitShape.CorniceField corniceField;
        readonly PitShape.ConcreteField concreteField;

        /// <param name="iceSeed">冰和雪檐的种子（岩壁固定，冰以后每次随机）。</param>
        public PitVoxels(int iceSeed = PitShape.DefaultIceSeed)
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
            // 风巷先不挖（2026-12-02 用户定：风巷、避难所入口这些"在坑壁上挖出来的"以后手工做；风的规则照旧）
            // B2 东边的壁龛（脚手架走过去）+ 脚手架前面清出来的一条（岩块不许挡住跳板）
            Carves.Add(new CarveBox(8.5f, 12f, -75f, -72.5f, wall - 1f, wall + 3.5f));
            Carves.Add(new CarveBox(1.8f, 12.5f, -77.5f, -72.2f, wall - 2.5f, wall - 0.1f, lined: false));
            Shape = new PitShape(Carves, iceSeed);
            rockField = new PitShape.RockField(Shape);
            iceField = new PitShape.IceField(Shape);
            corniceField = new PitShape.CorniceField(Shape);
            concreteField = new PitShape.ConcreteField(Shape);
        }

        static bool InRegion(float x, float y, float z) =>
            x >= RegionMinX && x <= RegionMaxX && z >= RegionMinZ && z <= RegionMaxZ && y >= RegionMinY;

        /// <summary>岩体的材质（点已经在岩体里）：隧道衬砌 / 停靠层混凝土 / 圈梁 / 漏斗冻土 / 地面雪 / 深处暗岩 / 岩石。</summary>
        VoxelMat RockMaterial(float x, float y, float z)
        {
            float depth = -y;
            foreach (var c in Carves)
                if (c.Lined && c.Near(x, y, z, 0.6f)) return VoxelMat.Concrete;
            if (y > -0.6f) return VoxelMat.Snow;
            float theta = (float)Math.Atan2(z, x);
            if (depth < Shape.FunnelDepth(theta) + 1f && Shape.NorthFade(theta) > 0.3f) return VoxelMat.FrozenSoil;
            // 深处的暗岩（湿）：按整块岩块选，70–110 m 之间越深越多，分界沿着岩块的棱走
            long blk = PitShape.BlockAt(x, y, z);
            float dark = PitShape.SmoothStep(70f, 110f, depth);
            return Noise.Hash((int)(blk ^ (blk >> 29)), PitShape.Seed + 700) < dark ? VoxelMat.RockDark : VoxelMat.Rock;
        }

        /// <summary>体素数据层：(x, y, z) 处是什么（体素中心采样）。</summary>
        public VoxelMat MaterialAt(float x, float y, float z)
        {
            if (y > RegionMaxY) return VoxelMat.Air;
            if (!InRegion(x, y, z)) return VoxelMat.Rock; // 区域外一律当实心
            if (Shape.Concrete(x, y, z) > 0f) return VoxelMat.Concrete;
            if (Shape.Rock(x, y, z, out _) > 0f) return RockMaterial(x, y, z);
            if (Shape.Ice(x, y, z) > 0f) return VoxelMat.Ice;
            if (Shape.Cornice(x, y, z) > 0f) return VoxelMat.Snow;
            return VoxelMat.Air;
        }

        /// <summary>按体素下标取材质（下标 0 对应区域最小角）。</summary>
        public VoxelMat At(int ix, int iy, int iz) =>
            MaterialAt(RegionMinX + (ix + 0.5f) * Size, RegionMinY + (iy + 0.5f) * Size, RegionMinZ + (iz + 0.5f) * Size);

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
            if (y0 > 4f) return false;
            if (y1 >= -4f) return true;                                                     // 坑口地面、冰檐、雪檐
            if (y0 <= -WorldLayout.PitDepth + 14f && rmin < PitShape.R0 + 6f) return true;  // 坑底（含碎石锥）
            float outer = y1 > -22f ? 52f : PitShape.R0 + 12f;                               // 漏斗 / 塌方比较宽
            if (rmin < outer && rmax > PitShape.R0 - 9f) return true;                       // 坑壁（含冰）
            foreach (var c in Carves)
                if (c.X1 + 1f > x0 && c.X0 - 1f < x1 && c.Y1 + 1f > y0 && c.Y0 - 1f < y1 && c.Z1 + 1f > z0 && c.Z0 - 1f < z1) return true;
            return false;
        }

        static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);

        /// <summary>生成一个区块的网格。空区块返回 null。</summary>
        public VoxelMesh BuildChunk(int cx, int cy, int cz)
        {
            float span = Size * Chunk;
            var origin = new V3(RegionMinX + cx * span, RegionMinY + cy * span, RegionMinZ + cz * span);
            int n = (int)Math.Round(span / MeshCell);
            var vm = new VoxelMesh();
            var rock = DualContour.Mesh(rockField, origin, n, MeshCell);
            if (rock != null) { AddRock(vm, rock); AddIcicles(vm, rock, false); }
            var ice = DualContour.Mesh(iceField, origin, n, MeshCell);
            if (ice != null) { AddSmooth(vm, ice, VoxelMat.Ice); AddIcicles(vm, ice, true); }
            var conc = DualContour.Mesh(concreteField, origin, n, MeshCell);
            if (conc != null) AddConcrete(vm, conc);
            var snow = DualContour.Mesh(corniceField, origin, n, MeshCell);
            if (snow != null) AddSmooth(vm, snow, VoxelMat.Snow);
            return vm.VertexCount == 0 ? null : vm;
        }

        // ---------- 网格后处理 ----------

        /// <summary>冷的深度以上，朝上的岩面积雪、斜面带霜。</summary>
        static float SnowLine(float x, float z) => 62f;

        /// <summary>岩石：每个三角形自己的顶点（平面着色，PSX 的块面感），按法线主轴投影贴图，按位置和朝向选材质。</summary>
        void AddRock(VoxelMesh vm, SurfaceMesh sm)
        {
            var t = sm.T;
            for (int i = 0; i < t.Count; i += 3)
            {
                V3 a = sm.P[t[i]], b = sm.P[t[i + 1]], c = sm.P[t[i + 2]];
                float ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z;
                float wx = c.X - a.X, wy = c.Y - a.Y, wz = c.Z - a.Z;
                float nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
                float l = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (l < 1e-8f) continue;
                nx /= l; ny /= l; nz /= l;
                // 材质：在三角形中心往岩体里推 0.15 m 取
                float mx = (a.X + b.X + c.X) / 3f - nx * 0.15f, my = (a.Y + b.Y + c.Y) / 3f - ny * 0.15f, mz = (a.Z + b.Z + c.Z) / 3f - nz * 0.15f;
                var mat = RockMaterial(mx, my, mz);
                if (mat == VoxelMat.Rock || mat == VoxelMat.RockDark || mat == VoxelMat.FrozenSoil)
                {
                    float depth = -my;
                    if (depth < SnowLine(mx, mz))
                    {
                        if (ny > 0.62f) mat = VoxelMat.Snow;
                        else if (ny > 0.38f) mat = VoxelMat.RockFrost;
                    }
                }
                var n = new V3(nx, ny, nz);
                int axis = Math.Abs(ny) > 0.7f ? 1 : (Math.Abs(nx) > Math.Abs(nz) ? 0 : 2);
                int bi = vm.Positions.Count;
                Vert(vm, a, n, axis);
                Vert(vm, b, n, axis);
                Vert(vm, c, n, axis);
                var tri = vm.Triangles[(int)mat];
                tri.Add(bi); tri.Add(bi + 1); tri.Add(bi + 2);
            }
        }

        /// <summary>混凝土：平面着色、按主轴投影贴图；圈梁的断口和剥落面露钢筋头。</summary>
        void AddConcrete(VoxelMesh vm, SurfaceMesh sm)
        {
            var t = sm.T;
            var tri = vm.Triangles[(int)VoxelMat.Concrete];
            for (int i = 0; i < t.Count; i += 3)
            {
                V3 a = sm.P[t[i]], b = sm.P[t[i + 1]], c = sm.P[t[i + 2]];
                var cr = Cross(Sub(b, a), Sub(c, a));
                float l = Len(cr);
                if (l < 1e-8f) continue;
                var n = new V3(cr.X / l, cr.Y / l, cr.Z / l);
                int axis = Math.Abs(n.Y) > 0.7f ? 1 : (Math.Abs(n.X) > Math.Abs(n.Z) ? 0 : 2);
                int bi = vm.Positions.Count;
                Vert(vm, a, n, axis);
                Vert(vm, b, n, axis);
                Vert(vm, c, n, axis);
                tri.Add(bi); tri.Add(bi + 1); tri.Add(bi + 2);
                float mx = (a.X + b.X + c.X) / 3f - n.X * 0.1f, my = (a.Y + b.Y + c.Y) / 3f - n.Y * 0.1f, mz = (a.Z + b.Z + c.Z) / 3f - n.Z * 0.1f;
                if (Math.Abs(n.Y) < 0.5f && !Shape.InStructure(mx, my, mz) && Shape.InRingBeam(mx, my, mz)) Rebars(vm, a, b, c, n, l * 0.5f);
            }
        }

        /// <summary>
        /// 圈梁的钢筋头：断口（面朝沿坑壁的方向）露得多、长，正面剥落的地方偶尔几根短的。每根是 4 棱、两段、往下耷拉的细杆。
        /// </summary>
        void Rebars(VoxelMesh vm, V3 a, V3 b, V3 c, V3 n, float area)
        {
            float cx = (a.X + b.X + c.X) / 3f, cz = (a.Z + b.Z + c.Z) / 3f;
            float rl = (float)Math.Sqrt(cx * cx + cz * cz);
            float radial = Math.Abs((n.X * cx + n.Z * cz) / Math.Max(rl, 1e-3f));   // 1 = 正面，0 = 断口
            float density = radial < 0.55f ? 6f : 0.35f;
            int hx = (int)Math.Floor(cx * 64f), hy = (int)Math.Floor(a.Y * 64f + b.Y * 21f), hz = (int)Math.Floor(cz * 64f);
            int count = (int)Math.Floor(area * density + Noise.Hash3(hx, hy, hz, PitShape.Seed + 600));
            for (int q = 0; q < count; q++)
            {
                float r1 = Noise.Hash3(hx, hy, hz, PitShape.Seed + 601 + q * 5), r2 = Noise.Hash3(hx, hy, hz, PitShape.Seed + 602 + q * 5);
                if (r1 + r2 > 1f) { r1 = 1f - r1; r2 = 1f - r2; }
                var p = new V3(a.X + (b.X - a.X) * r1 + (c.X - a.X) * r2, a.Y + (b.Y - a.Y) * r1 + (c.Y - a.Y) * r2, a.Z + (b.Z - a.Z) * r1 + (c.Z - a.Z) * r2);
                float h = Noise.Hash3(hx, hy, hz, PitShape.Seed + 603 + q * 5);
                float len = radial < 0.55f ? 0.3f + 0.7f * h : 0.12f + 0.3f * h;
                Rod(vm, new V3(p.X - n.X * 0.1f, p.Y - n.Y * 0.1f, p.Z - n.Z * 0.1f), n, len + 0.1f, hx + hy * 7 + hz * 13 + q);
            }
        }

        static void Rod(VoxelMesh vm, V3 start, V3 dir, float len, int seed)
        {
            const float w = 0.022f;
            float droop = 0.15f + 0.5f * Noise.Hash(seed, 21);
            // 两段：先沿法线出去，再往下耷拉
            var mid = new V3(start.X + dir.X * len * 0.55f, start.Y + dir.Y * len * 0.55f, start.Z + dir.Z * len * 0.55f);
            var end = new V3(mid.X + dir.X * len * 0.45f, mid.Y + dir.Y * len * 0.45f - droop * len, mid.Z + dir.Z * len * 0.45f);
            Segment(vm, start, mid, w);
            Segment(vm, mid, end, w * 0.9f);
        }

        static void Segment(VoxelMesh vm, V3 p0, V3 p1, float w)
        {
            var d = Sub(p1, p0);
            float l = Len(d);
            if (l < 1e-4f) return;
            d = new V3(d.X / l, d.Y / l, d.Z / l);
            var up = Math.Abs(d.Y) > 0.9f ? new V3(1f, 0f, 0f) : new V3(0f, 1f, 0f);
            var s = Cross(d, up); float sl = Len(s); s = new V3(s.X / sl * w, s.Y / sl * w, s.Z / sl * w);
            var t = Cross(s, d); float tl = Len(t); t = new V3(t.X / tl * w, t.Y / tl * w, t.Z / tl * w);
            var tri = vm.Triangles[(int)VoxelMat.Rebar];
            V3[] off = { s, t, new V3(-s.X, -s.Y, -s.Z), new V3(-t.X, -t.Y, -t.Z) };
            for (int k = 0; k < 4; k++)
            {
                var o0 = off[k]; var o1 = off[(k + 1) % 4];
                var n = new V3(o0.X + o1.X, o0.Y + o1.Y, o0.Z + o1.Z);
                float nl = Len(n); n = new V3(n.X / nl, n.Y / nl, n.Z / nl);
                int bi = vm.Positions.Count;
                V3[] q = { Add(p0, o0), Add(p0, o1), Add(p1, o1), Add(p1, o0) };
                for (int j = 0; j < 4; j++) { vm.Positions.Add(q[j]); vm.Normals.Add(n); vm.U.Add(j < 2 ? 0f : 1f); vm.V.Add(j == 0 || j == 3 ? 0f : 0.1f); }
                // 外法线 n：cross(b − a, c − a) 要和 n 同向
                var cr = Cross(Sub(q[1], q[0]), Sub(q[2], q[0]));
                if (cr.X * n.X + cr.Y * n.Y + cr.Z * n.Z >= 0f) { tri.Add(bi); tri.Add(bi + 1); tri.Add(bi + 2); tri.Add(bi); tri.Add(bi + 2); tri.Add(bi + 3); }
                else { tri.Add(bi); tri.Add(bi + 2); tri.Add(bi + 1); tri.Add(bi); tri.Add(bi + 3); tri.Add(bi + 2); }
            }
        }

        static V3 Add(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        static void Vert(VoxelMesh vm, V3 p, V3 n, int axis)
        {
            vm.Positions.Add(p);
            vm.Normals.Add(n);
            float u, v;
            if (axis == 1) { u = p.X; v = p.Z; }
            else if (axis == 0) { u = p.Z; v = p.Y; }
            else { u = p.X; v = p.Y; }
            vm.U.Add(u / TileMeters);
            vm.V.Add(v / TileMeters);
        }

        /// <summary>冰 / 雪：共享顶点、平滑法线；贴图沿坑壁一圈展开（u = 弧长，v = 高度），冰的竖纹是连着的。
        /// 冰朝上的面算雪。</summary>
        static void AddSmooth(VoxelMesh vm, SurfaceMesh sm, VoxelMat mat)
        {
            const float circ = (float)(Math.PI * 2 * PitShape.R0);
            float tile = circ / (float)Math.Round(circ / TileMeters); // 一圈正好整数张
            int bi = vm.Positions.Count;
            var us = new float[sm.P.Count];
            for (int i = 0; i < sm.P.Count; i++)
            {
                var p = sm.P[i];
                float th = (float)Math.Atan2(p.Z, p.X);
                us[i] = th * PitShape.R0 / tile;
                vm.Positions.Add(p);
                vm.Normals.Add(sm.N[i]);
                vm.U.Add(us[i]);
                vm.V.Add(p.Y / tile);
            }
            float half = circ / tile * 0.5f;
            var t = sm.T;
            for (int i = 0; i < t.Count; i += 3)
            {
                int ia = t[i], ib = t[i + 1], ic = t[i + 2];
                V3 a = sm.P[ia], b = sm.P[ib], c = sm.P[ic];
                float ny = ((b.Z - a.Z) * (c.X - a.X) - (b.X - a.X) * (c.Z - a.Z));
                float l = Len(Cross(Sub(b, a), Sub(c, a)));
                var m = mat == VoxelMat.Ice && l > 1e-8f && ny / l > 0.62f ? VoxelMat.Snow : mat;
                int ra = bi + ia, rb = bi + ib, rc = bi + ic;
                if (m == VoxelMat.Snow && l > 1e-8f && ny / l > 0.62f)
                {
                    // 朝上的雪面：贴图按水平面投影（沿坑壁展开的话平面上会拉成条纹）
                    ra = DupUV(vm, ra, a.X / tile, a.Z / tile);
                    rb = DupUV(vm, rb, b.X / tile, b.Z / tile);
                    rc = DupUV(vm, rc, c.X / tile, c.Z / tile);
                    var st = vm.Triangles[(int)m];
                    st.Add(ra); st.Add(rb); st.Add(rc);
                    continue;
                }
                // 跨过 θ = ±π 的接缝：这个三角形单独复制顶点，把 u 拉到同一边
                float ua = us[ia], ub = us[ib], uc = us[ic];
                if (Math.Max(ua, Math.Max(ub, uc)) - Math.Min(ua, Math.Min(ub, uc)) > half)
                {
                    ra = Dup(vm, ra, ua < 0f ? ua + half * 2f : ua);
                    rb = Dup(vm, rb, ub < 0f ? ub + half * 2f : ub);
                    rc = Dup(vm, rc, uc < 0f ? uc + half * 2f : uc);
                }
                var tri = vm.Triangles[(int)m];
                tri.Add(ra); tri.Add(rb); tri.Add(rc);
            }
        }

        // ---------- 冰柱 ----------

        /// <summary>
        /// 冰柱（2026-12-02 重写：以前是均匀撒开的一根根圆锥，太假）。真实的冰柱沿滴水的边沿成排长：
        ///   - 找"滴水沿"：一边是朝下的面（檐底）、另一边是朝外 / 朝上的面，而且这条边大致水平；
        ///   - 沿边每 0.1–0.35 m 一根，按噪声成簇、有空当；长度是长尾分布（很多短的连成一条冰边，少数很长）；
        ///   - 下表面别的地方只零星几根；岩石下面只在渗水的几段（噪声）、45 m 以上才有。
        /// 随机数按位置算；边的两个三角形都在这个区块里才生成，所以不会重复。
        /// </summary>
        void AddIcicles(VoxelMesh vm, SurfaceMesh sm, bool onIce)
        {
            var t = sm.T;
            int triCount = t.Count / 3;
            var fn = new V3[triCount];
            for (int i = 0; i < triCount; i++)
            {
                var cr = Cross(Sub(sm.P[t[i * 3 + 1]], sm.P[t[i * 3]]), Sub(sm.P[t[i * 3 + 2]], sm.P[t[i * 3]]));
                float l = Len(cr);
                fn[i] = l < 1e-9f ? new V3(0f, 0f, 0f) : new V3(cr.X / l, cr.Y / l, cr.Z / l);
            }
            float maxDepth = onIce ? 62f : 45f;
            // ---- 滴水沿
            var edges = new Dictionary<long, int>();
            for (int i = 0; i < triCount; i++)
                for (int e = 0; e < 3; e++)
                {
                    int va = t[i * 3 + e], vb = t[i * 3 + (e + 1) % 3];
                    long key = va < vb ? ((long)va << 32) | (uint)vb : ((long)vb << 32) | (uint)va;
                    if (!edges.TryGetValue(key, out int other)) { edges[key] = i; continue; }
                    // 两个三角形：一个是檐底（朝下），另一个不是
                    int down = -1, side = -1;
                    if (fn[i].Y < -0.45f && fn[other].Y > -0.15f) { down = i; side = other; }
                    else if (fn[other].Y < -0.45f && fn[i].Y > -0.15f) { down = other; side = i; }
                    if (down < 0) continue;
                    V3 p0 = sm.P[va], p1 = sm.P[vb];
                    var dv = Sub(p1, p0);
                    float len = Len(dv);
                    if (len < 1e-4f || Math.Abs(dv.Y) > len * 0.5f) continue;   // 太斜的边不是滴水沿
                    float my = (p0.Y + p1.Y) * 0.5f;
                    if (-my > maxDepth || -my < -1.5f) continue;
                    float mx = (p0.X + p1.X) * 0.5f, mz = (p0.Z + p1.Z) * 0.5f;
                    if (!IcicleAllowed(mx, my, mz, onIce)) continue;
                    // 沿边按 0.12 m 一步，成簇：噪声决定这一段密不密、长不长
                    int steps = Math.Max(1, (int)(len / 0.12f));
                    for (int k = 0; k < steps; k++)
                    {
                        float f = (k + 0.5f) / steps;
                        var p = new V3(p0.X + dv.X * f, p0.Y + dv.Y * f, p0.Z + dv.Z * f);
                        int hx = (int)Math.Floor(p.X * 40f), hy = (int)Math.Floor(p.Y * 40f), hz = (int)Math.Floor(p.Z * 40f);
                        float cluster = Noise.Smooth2(p.X / 1.3f + p.Z / 1.7f, p.Y / 2.1f + p.Z / 1.1f, PitShape.Seed + 520);
                        float keep = onIce ? 0.15f + 0.85f * cluster : 0.6f * cluster;
                        if (Noise.Hash3(hx, hy, hz, PitShape.Seed + 521) > keep * 0.75f) continue;
                        float h = Noise.Hash3(hx, hy, hz, PitShape.Seed + 522);
                        float depthK = Math.Max(0f, 1f - (-p.Y) / maxDepth);
                        float lmax = onIce ? 0.8f + 3.6f * cluster * depthK : 0.3f + 1.2f * cluster * depthK;
                        float L = 0.08f + lmax * h * h * h;                        // 长尾：多数短，少数很长
                        Icicle(vm, p, L, hx * 31 + hy * 17 + hz);
                    }
                }
            // ---- 下表面别的地方：零星几根
            for (int i = 0; i < triCount; i++)
            {
                if (fn[i].Y > -0.6f) continue;
                V3 a = sm.P[t[i * 3]], b = sm.P[t[i * 3 + 1]], c = sm.P[t[i * 3 + 2]];
                float cx = (a.X + b.X + c.X) / 3f, cy = (a.Y + b.Y + c.Y) / 3f, cz = (a.Z + b.Z + c.Z) / 3f;
                if (-cy > maxDepth || -cy < -1.5f || !IcicleAllowed(cx, cy, cz, onIce)) continue;
                float area = Len(Cross(Sub(b, a), Sub(c, a))) * 0.5f;
                int hx = (int)Math.Floor(cx * 64f), hy = (int)Math.Floor(cy * 64f), hz = (int)Math.Floor(cz * 64f);
                if (Noise.Hash3(hx, hy, hz, PitShape.Seed + 530) > area * (onIce ? 0.35f : 0.04f)) continue;
                float r1 = Noise.Hash3(hx, hy, hz, PitShape.Seed + 531), r2 = Noise.Hash3(hx, hy, hz, PitShape.Seed + 532);
                if (r1 + r2 > 1f) { r1 = 1f - r1; r2 = 1f - r2; }
                var p = new V3(a.X + (b.X - a.X) * r1 + (c.X - a.X) * r2, a.Y + (b.Y - a.Y) * r1 + (c.Y - a.Y) * r2, a.Z + (b.Z - a.Z) * r1 + (c.Z - a.Z) * r2);
                float h = Noise.Hash3(hx, hy, hz, PitShape.Seed + 533);
                Icicle(vm, p, 0.1f + 0.9f * h * h, hx + hy * 7 + hz * 13);
            }
        }

        bool IcicleAllowed(float x, float y, float z, bool onIce)
        {
            if (z > 10f && Math.Abs(x) < 2.8f) return false;                   // 平台走的那一条（会扎到平台）
            if (Shape.CarveField(x, y, z) < 1.5f) return false;               // 隧道 / 房间顶上不挂
            if (!onIce && Noise.Smooth2(x / 6f + z / 9f, y / 8f, PitShape.Seed + 540) < 0.55f) return false; // 岩石下面：只有渗水的地方
            return true;
        }

        /// <summary>
        /// 一根冰柱：5 棱，细长（长 : 根部直径 ≈ 8–14），每段半径不一样（一节节的），略弯，尖是一个点。
        /// 根部往外张开、埋进冰面 4% 长（至少 5 cm），根部的法线朝下、和檐底一致 —— 看上去是从老冰里长出来的，不是贴上去的。
        /// </summary>
        static void Icicle(VoxelMesh vm, V3 top, float len, int seed)
        {
            const int sides = 5;
            float[] ts = { -0.06f, 0.05f, 0.2f, 0.4f, 0.6f, 0.8f };          // 每一圈在长度上的位置（负 = 埋在冰里）
            float[] flare = { 2.2f, 1.35f, 1f, 1f, 1f, 1f };                // 根部张开
            float[] nUp = { -0.95f, -0.7f, -0.25f, -0.25f, -0.25f, -0.25f }; // 法线的竖直分量：根部朝下，和冰面接上
            int rings = ts.Length;
            float rad = 0.018f + len * (0.035f + 0.025f * Noise.Hash(seed, 10));
            float embed = Math.Max(0.05f, len * 0.06f);
            int bi = vm.Positions.Count;
            float rot = Noise.Hash(seed, 11) * 6.283f;
            float bx = (Noise.Hash(seed, 12) - 0.5f) * 0.18f * len, bz = (Noise.Hash(seed, 13) - 0.5f) * 0.18f * len; // 弯
            for (int ring = 0; ring < rings; ring++)
            {
                float tt = Math.Max(0f, ts[ring]);
                float yy = ring == 0 ? top.Y + embed : top.Y - tt * len;
                float off = tt * tt;
                float ripple = ring < 2 ? 1f : 1f + 0.22f * (Noise.Hash(seed + ring * 7, 15) - 0.5f) * 2f;   // 一节节的
                float rr0 = rad * flare[ring] * (float)Math.Pow(1f - tt, 0.85) * ripple;
                float nh = (float)Math.Sqrt(1f - nUp[ring] * nUp[ring]);
                for (int sIdx = 0; sIdx <= sides; sIdx++)
                {
                    float ang = rot + sIdx * 6.283f / sides;
                    float ca = (float)Math.Cos(ang), sa = (float)Math.Sin(ang);
                    float rr = rr0 * (ring == 0 ? 1f : 0.85f + 0.3f * Noise.Hash(seed + ring * 13 + sIdx % sides, 14));
                    vm.Positions.Add(new V3(top.X + bx * off + ca * rr, yy, top.Z + bz * off + sa * rr));
                    vm.Normals.Add(new V3(ca * nh, nUp[ring], sa * nh));
                    vm.U.Add((float)sIdx / sides * 0.5f);
                    vm.V.Add(yy / TileMeters);
                }
            }
            int tip = vm.Positions.Count;
            vm.Positions.Add(new V3(top.X + bx, top.Y - len, top.Z + bz));
            vm.Normals.Add(new V3(0f, -1f, 0f));
            vm.U.Add(0.25f);
            vm.V.Add((top.Y - len) / TileMeters);
            var tri = vm.Triangles[(int)VoxelMat.Ice];
            int row = sides + 1;
            for (int ring = 0; ring < rings - 1; ring++)
                for (int sIdx = 0; sIdx < sides; sIdx++)
                {
                    int A = bi + ring * row + sIdx, B = A + 1, D = A + row, C = D + 1;
                    tri.Add(A); tri.Add(B); tri.Add(D);
                    tri.Add(B); tri.Add(C); tri.Add(D);
                }
            for (int sIdx = 0; sIdx < sides; sIdx++)
            {
                int A = bi + (rings - 1) * row + sIdx;
                tri.Add(A); tri.Add(A + 1); tri.Add(tip);
            }
        }

        static int DupUV(VoxelMesh vm, int i, float u, float v)
        {
            vm.Positions.Add(vm.Positions[i]);
            vm.Normals.Add(vm.Normals[i]);
            vm.U.Add(u);
            vm.V.Add(v);
            return vm.Positions.Count - 1;
        }

        static int Dup(VoxelMesh vm, int i, float u)
        {
            vm.Positions.Add(vm.Positions[i]);
            vm.Normals.Add(vm.Normals[i]);
            vm.U.Add(u);
            vm.V.Add(vm.V[i]);
            return vm.Positions.Count - 1;
        }

        static V3 Sub(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        static V3 Cross(V3 a, V3 b) => new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        static float Len(V3 a) => (float)Math.Sqrt(a.X * a.X + a.Y * a.Y + a.Z * a.Z);
    }

    public struct V3
    {
        public float X, Y, Z;
        public V3(float x, float y, float z) { X = x; Y = y; Z = z; }
    }

    /// <summary>一个区块的网格数据（纯数据，Unity 侧转成 Mesh）。每种材质一个子网格。</summary>
    public sealed class VoxelMesh
    {
        public const int MaterialCount = 9;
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
}
