using System;
using System.Collections.Generic;

namespace FoundationPit.Sim
{
    /// <summary>平台网格上的一件货。I / J 是占格的最小角（I 沿 x，I = 0 是 −x 边 / 控制台一侧；J 沿 z，J = 0 是后边）。</summary>
    public sealed class CargoItem
    {
        public int Uid;
        public ItemDef Def;
        public int I, J;
        public int W, D;          // 当前占格（转过 / 倒下以后会变）
        public float H;           // 当前高度
        public bool Strapped;
        public bool Toppled;
        public float Damage;      // 0..1，卖的时候按 (1 − Damage) 折价
        public float Shake;       // 0..1：快滑 / 快倒了（表现层抖动 + 摩擦声）
        public bool AlongXWhenToppled; // 倒下的方向（表现层转模型用）
        public int ToppleSign;
        internal float timerX, timerZ;

        public float CenterX => -WorldLayout.PlatformHalf + (I + W * 0.5f) * WorldLayout.Cell;
        public float CenterZ => -WorldLayout.PlatformHalf + (J + D * 0.5f) * WorldLayout.Cell;
    }

    public enum CargoEventKind { Slid, Toppled, FellOff, Damaged, Blocked }

    public struct CargoEvent
    {
        public CargoEventKind Kind;
        public int Uid;
        public int Dx, Dz;
        public float Amount;
    }

    /// <summary>
    /// 平台上的货物：6 × 6 个 0.5 m 大格，规则全部离散（网格是唯一真实的状态，物理只负责表现）。
    ///  - tan(倾角) 超过摩擦系数并持续一小会儿 → 往下坡方向滑一格；被别的货或护栏挡住就停；
    ///  - 高瘦的货 tan(倾角) 超过 底边 / 高 → 倒下（占格变成躺着的样子），易碎的会损坏；
    ///  - 护栏门开着、货滑出门洞 → 掉下平台（交给表现层的刚体）；
    ///  - 绑了带子的货不滑也不倒。
    /// 控制台固定在 −X 边中间两格（I = 0，J = 2、3；2026-12-01 从后边转过来，护栏门在操作者右手边）。
    /// </summary>
    public sealed class PlatformCargo
    {
        public const int N = WorldLayout.GridSize;
        public const float SlideDelay = 0.35f;   // 超过阈值以后多久滑一格（s，越陡越快）
        public const int GateI0 = 2, GateI1 = 3;  // 护栏门在前边（J = 5 外侧）的这两格
        public const int MaxStraps = 6;

        public readonly List<CargoItem> Items = new List<CargoItem>();
        public readonly List<CargoEvent> Events = new List<CargoEvent>();
        public bool GateOpen;
        int nextUid = 1;

        public int StrapsUsed
        {
            get
            {
                int n = 0;
                foreach (var it in Items) if (it.Strapped) n++;
                return n;
            }
        }

        public static bool IsConsoleCell(int i, int j) => i == 0 && (j == 2 || j == 3);

        /// <summary>控制台的质心（平台局部 x、z）。</summary>
        public const float ConsoleX = -WorldLayout.PlatformHalf + 0.25f, ConsoleZ = 0f;

        public static float CellCenter(int index) => -WorldLayout.PlatformHalf + (index + 0.5f) * WorldLayout.Cell;

        /// <summary>平台局部坐标 → 格子（不在平台上返回 false）。</summary>
        public static bool LocalToCell(float x, float z, out int i, out int j)
        {
            i = (int)Math.Floor((x + WorldLayout.PlatformHalf) / WorldLayout.Cell);
            j = (int)Math.Floor((z + WorldLayout.PlatformHalf) / WorldLayout.Cell);
            return i >= 0 && i < N && j >= 0 && j < N;
        }

        public static void Footprint(ItemDef def, int rot, out int w, out int d)
        {
            w = rot % 2 == 0 ? def.SizeX : def.SizeZ;
            d = rot % 2 == 0 ? def.SizeZ : def.SizeX;
        }

        public CargoItem ItemAt(int i, int j)
        {
            foreach (var it in Items)
                if (i >= it.I && i < it.I + it.W && j >= it.J && j < it.J + it.D) return it;
            return null;
        }

        public CargoItem Find(int uid)
        {
            foreach (var it in Items) if (it.Uid == uid) return it;
            return null;
        }

        bool Free(int i0, int j0, int w, int d, CargoItem ignore)
        {
            if (i0 < 0 || j0 < 0 || i0 + w > N || j0 + d > N) return false;
            for (int i = i0; i < i0 + w; i++)
                for (int j = j0; j < j0 + d; j++)
                {
                    if (IsConsoleCell(i, j)) return false;
                    var o = ItemAt(i, j);
                    if (o != null && o != ignore) return false;
                }
            return true;
        }

        public bool CanPlace(ItemDef def, int i0, int j0, int rot)
        {
            Footprint(def, rot, out int w, out int d);
            return Free(i0, j0, w, d, null);
        }

        public CargoItem Place(ItemDef def, int i0, int j0, int rot, float damage = 0f)
        {
            if (!CanPlace(def, i0, j0, rot)) return null;
            Footprint(def, rot, out int w, out int d);
            var it = new CargoItem { Uid = nextUid++, Def = def, I = i0, J = j0, W = w, D = d, H = def.Height, Damage = damage };
            Items.Add(it);
            return it;
        }

        public bool Remove(int uid)
        {
            var it = Find(uid);
            if (it == null) return false;
            Items.Remove(it);
            return true;
        }

        public bool ToggleStrap(int uid)
        {
            var it = Find(uid);
            if (it == null) return false;
            if (!it.Strapped && StrapsUsed >= MaxStraps) return false;
            it.Strapped = !it.Strapped;
            return true;
        }

        /// <summary>货物 + 控制台 + 玩家（站在平台上时）的总质量和质心（平台局部坐标）。不含平台自重。</summary>
        public void MassAndCenter(bool playerOn, float playerX, float playerZ, out float mass, out float cx, out float cz)
        {
            mass = ItemCatalog.ConsoleMass;
            double sx = ItemCatalog.ConsoleMass * ConsoleX;
            double sz = ItemCatalog.ConsoleMass * ConsoleZ;
            foreach (var it in Items)
            {
                mass += it.Def.Mass;
                sx += it.Def.Mass * it.CenterX;
                sz += it.Def.Mass * it.CenterZ;
            }
            if (playerOn)
            {
                mass += ItemCatalog.PlayerMass;
                sx += ItemCatalog.PlayerMass * playerX;
                sz += ItemCatalog.PlayerMass * playerZ;
            }
            cx = (float)(sx / mass);
            cz = (float)(sz / mass);
        }

        /// <summary>
        /// 按当前倾斜推进一步。slopeX = tan(绕 z 轴的倾角)，正数表示 +x 一侧低（货往 +x 滑）；slopeZ 同理。
        /// normalFactor = 1 + 竖直加速度 / g（平台往下猛一沉时小于 1，货更容易滑）。
        /// </summary>
        public void Step(float dt, float slopeX, float slopeZ, float normalFactor)
        {
            Events.Clear();
            float nf = Math.Max(0.15f, Math.Min(2f, normalFactor));
            // 下坡方向最前面的先动，给后面的让出位置
            Items.Sort((a, b) => (b.CenterX * slopeX + b.CenterZ * slopeZ).CompareTo(a.CenterX * slopeX + a.CenterZ * slopeZ));
            for (int k = 0; k < Items.Count; k++)
            {
                var it = Items[k];
                if (it.Strapped)
                {
                    it.Shake = 0f;
                    it.timerX = it.timerZ = 0f;
                    continue;
                }
                float mu = it.Def.Friction * nf;
                float ax = Math.Abs(slopeX), az = Math.Abs(slopeZ);
                it.Shake = Clamp01((Math.Max(ax, az) / mu - 0.8f) / 0.2f);

                // 倒：只看陡的那个方向
                if (!it.Toppled)
                {
                    bool alongX = ax >= az;
                    float s = alongX ? ax : az;
                    float tip = (alongX ? it.W : it.D) * WorldLayout.Cell / Math.Max(0.05f, it.H);
                    if (s > tip)
                    {
                        if (TryTopple(it, alongX, Math.Sign(alongX ? slopeX : slopeZ))) { k = -1; Resort(slopeX, slopeZ); continue; }
                    }
                }

                bool moved = false;
                if (ax > mu)
                {
                    it.timerX += dt * ax / mu;
                    if (it.timerX >= SlideDelay)
                    {
                        it.timerX = 0f;
                        moved = TryMove(it, Math.Sign(slopeX), 0);
                    }
                }
                else it.timerX = Math.Max(0f, it.timerX - dt);
                if (!moved && az > mu)
                {
                    it.timerZ += dt * az / mu;
                    if (it.timerZ >= SlideDelay)
                    {
                        it.timerZ = 0f;
                        moved = TryMove(it, 0, Math.Sign(slopeZ));
                    }
                }
                else if (az <= mu) it.timerZ = Math.Max(0f, it.timerZ - dt);
                if (moved && !Items.Contains(it)) k--; // 掉下去了
            }
        }

        void Resort(float slopeX, float slopeZ) =>
            Items.Sort((a, b) => (b.CenterX * slopeX + b.CenterZ * slopeZ).CompareTo(a.CenterX * slopeX + a.CenterZ * slopeZ));

        bool LeavesThroughGate(CargoItem it, int dx, int dz)
        {
            if (!GateOpen || dz <= 0 || it.J + it.D != N) return false;
            return it.I >= GateI0 && it.I + it.W - 1 <= GateI1;
        }

        bool TryMove(CargoItem it, int dx, int dz)
        {
            int ni = it.I + dx, nj = it.J + dz;
            if (Free(ni, nj, it.W, it.D, it))
            {
                it.I = ni;
                it.J = nj;
                Events.Add(new CargoEvent { Kind = CargoEventKind.Slid, Uid = it.Uid, Dx = dx, Dz = dz });
                return true;
            }
            if (LeavesThroughGate(it, dx, dz))
            {
                Items.Remove(it);
                Events.Add(new CargoEvent { Kind = CargoEventKind.FellOff, Uid = it.Uid, Dx = dx, Dz = dz });
                return true;
            }
            Events.Add(new CargoEvent { Kind = CargoEventKind.Blocked, Uid = it.Uid, Dx = dx, Dz = dz });
            return false;
        }

        bool TryTopple(CargoItem it, bool alongX, int sign)
        {
            if (sign == 0) return false;
            int hc = Math.Max(1, (int)Math.Ceiling(it.H / WorldLayout.Cell - 0.01f));
            int w = alongX ? hc : it.W;
            int d = alongX ? it.D : hc;
            float newH = (alongX ? it.W : it.D) * WorldLayout.Cell;
            // 绕下坡一边的底棱倒下：躺下以后从原来下坡那一格往外铺；放不下就往回挪，还放不下就算靠住了
            for (int back = 0; back < hc; back++)
            {
                int i0 = it.I, j0 = it.J;
                if (alongX) i0 = sign > 0 ? it.I + it.W - 1 - back : it.I - hc + 1 + back;
                else j0 = sign > 0 ? it.J + it.D - 1 - back : it.J - hc + 1 + back;
                if (Free(i0, j0, w, d, it))
                {
                    it.I = i0; it.J = j0; it.W = w; it.D = d; it.H = newH;
                    it.Toppled = true;
                    it.AlongXWhenToppled = alongX;
                    it.ToppleSign = sign;
                    float dmg = it.Def.Fragile ? 0.5f : 0.1f;
                    it.Damage = Clamp01(it.Damage + dmg);
                    Events.Add(new CargoEvent { Kind = CargoEventKind.Toppled, Uid = it.Uid, Dx = alongX ? sign : 0, Dz = alongX ? 0 : sign, Amount = dmg });
                    return true;
                }
            }
            return false;
        }

        /// <summary>急停、落冰之类的冲击（单位 g）。没绑的易碎货超过 0.6 g 开始损坏。</summary>
        public void Jolt(float g)
        {
            if (g < 0.6f) return;
            foreach (var it in Items)
            {
                if (!it.Def.Fragile) continue;
                float dmg = (g - 0.6f) * (it.Strapped ? 0.15f : 0.4f);
                if (dmg <= 0.01f) continue;
                it.Damage = Clamp01(it.Damage + dmg);
                Events.Add(new CargoEvent { Kind = CargoEventKind.Damaged, Uid = it.Uid, Amount = dmg });
            }
        }

        /// <summary>落冰砸中某一格。</summary>
        public CargoItem HitCell(int i, int j, float energy)
        {
            var it = ItemAt(i, j);
            if (it == null) return null;
            float dmg = energy * (it.Def.Fragile ? 0.6f : 0.08f);
            it.Damage = Clamp01(it.Damage + dmg);
            Events.Add(new CargoEvent { Kind = CargoEventKind.Damaged, Uid = it.Uid, Amount = dmg });
            return it;
        }

        static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}
