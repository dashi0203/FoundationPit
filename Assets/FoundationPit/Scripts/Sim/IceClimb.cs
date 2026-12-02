using System;
using FoundationPit.Sim.Voxel;

namespace FoundationPit.Sim
{
    /// <summary>镐打在什么上面。</summary>
    public enum IceKind { None, Rock, Snow, Brittle, Good, Rotten }

    /// <summary>挥一镐的结果。</summary>
    public enum StrikeResult { Planted, Chipped, Bounced, Sank, TooTired }

    /// <summary>
    /// 攀冰的规则（2026-12-02，见 Docs/PitDesign.md 4.1）。纯规则，表现层（Game/IceLab）负责打射线、摆身体、出声音。
    ///  - 冰的状态由深度和 0 °C 线决定，0 °C 线随一天的温度在 30–60 m 之间上下（凌晨 4 点最深、下午 4 点最浅）：
    ///      0 °C 线以上 25 m 更冷：硬脆（要打 2–3 下才稳，每下崩下碎冰）；往下到 0 °C 线以上 4 m：好冰（一下就稳）；
    ///      再往下：腐冰（插得进去，但挂着会慢慢滑出来，背得越重越快）。岩石弹开，雪插不住。
    ///  - 体力条（参考 PEAK）：背得越重，体力条越短（重量占掉一截）；挂在冰上一直在掉，两只镐 + 脚踩住掉得最慢，
    ///    只挂一只镐掉得快；挥镐、跳起插镐要花一截；站在台子上 / 地上回得快。掉光了两只镐都脱手。
    /// </summary>
    public sealed class Climber
    {
        public const float BaseStamina = 100f;
        public const float SwingCost = 2.5f, ExtraHitCost = 1.5f, LungeCost = 14f, BounceCost = 3f;
        public const float PullCostPerMeter = 3f;

        public sealed class Axe
        {
            public bool Planted;
            public V3 Point, Normal;
            public IceKind Kind;
            public float Hold = 1f;        // 腐冰：1 → 0 慢慢滑出
            public float Slip;             // 已经往下滑了多少（m，画面用）
            public int HitsLeft;           // 硬脆冰：还要打几下
            public V3 PendingPoint;        // 硬脆冰正在打的那个点（打在别处就重来）
        }

        public readonly Axe[] Axes = { new Axe(), new Axe() };
        public float Stamina = BaseStamina;
        public float CarriedKg;
        public bool FeetSet;               // 冰爪踩住了
        public bool InfiniteStamina;
        public float DrainScale = 1f;
        int seed = 1;

        /// <summary>背的重量占掉的那一截（PEAK 式）：每 kg 占 1.2%，最多占 70%。</summary>
        public float WeightFraction => Math.Min(0.7f, CarriedKg * 0.012f);
        public float StaminaMax => BaseStamina * (1f - WeightFraction);
        public int PlantedCount => (Axes[0].Planted ? 1 : 0) + (Axes[1].Planted ? 1 : 0);
        float Load => 1f + CarriedKg / 40f;

        // ================= 冰的状态 =================

        /// <summary>0 °C 线的深度（m）：凌晨 4 点 60 m，下午 4 点 30 m。</summary>
        public static float ZeroLineDepth(float hour) => 45f + 15f * (float)Math.Cos(2 * Math.PI * (hour - 4f) / 24f);

        public static IceKind Classify(VoxelMat mat, float depth, float zeroLine)
        {
            switch (mat)
            {
                case VoxelMat.Air: return IceKind.None;
                case VoxelMat.Snow: return IceKind.Snow;
                case VoxelMat.Ice:
                    if (depth < zeroLine - 25f) return IceKind.Brittle;
                    if (depth < zeroLine - 4f) return IceKind.Good;
                    return IceKind.Rotten;
                default: return IceKind.Rock;
            }
        }

        // ================= 动作 =================

        /// <summary>挥一镐打在 point 上。体力不够挥不动。</summary>
        public StrikeResult Strike(int hand, V3 point, V3 normal, IceKind kind)
        {
            var a = Axes[hand];
            if (!InfiniteStamina && Stamina < SwingCost) return StrikeResult.TooTired;
            Spend(SwingCost);
            a.Planted = false;
            switch (kind)
            {
                case IceKind.Rock:
                    Spend(BounceCost);
                    return StrikeResult.Bounced;
                case IceKind.Snow:
                case IceKind.None:
                    return StrikeResult.Sank;
                case IceKind.Brittle:
                    // 同一个点（20 cm 内）接着打才算；第一下决定要打几下（2 或 3）
                    if (a.HitsLeft <= 0 || Dist(a.PendingPoint, point) > 0.2f)
                    {
                        a.HitsLeft = Rand() < 0.35f ? 3 : 2;
                        a.PendingPoint = point;
                    }
                    a.HitsLeft--;
                    if (a.HitsLeft > 0) { Spend(ExtraHitCost); return StrikeResult.Chipped; }
                    break;
            }
            a.Planted = true;
            a.Point = point;
            a.Normal = normal;
            a.Kind = kind;
            a.Hold = 1f;
            a.Slip = 0f;
            a.HitsLeft = 0;
            return StrikeResult.Planted;
        }

        public void Release(int hand)
        {
            Axes[hand].Planted = false;
            Axes[hand].HitsLeft = 0;
        }

        public void ReleaseAll() { Release(0); Release(1); }

        /// <summary>跳起插镐：两只镐都插着、体力够才能跳；跳起的一瞬间两只镐都拔出来。</summary>
        public bool TryLunge()
        {
            if (PlantedCount < 2) return false;
            if (!InfiniteStamina && Stamina < LungeCost) return false;
            Spend(LungeCost);
            ReleaseAll();
            return true;
        }

        /// <summary>把身体往上拉了 meters（双镐挂着、新的一镐打在高处）。</summary>
        public void Pull(float meters)
        {
            if (meters > 0f) Spend(meters * PullCostPerMeter * Load);
        }

        public enum Event { None, Ripped0, Ripped1, Exhausted }

        /// <summary>
        /// 每帧：挂着时掉体力、腐冰慢慢滑出；不挂着（站在台子上）时回体力。
        /// 返回这一帧发生的事（镐滑脱 / 体力耗尽，两只都脱手）。
        /// </summary>
        public Event Step(float dt, bool hanging, bool resting)
        {
            var ev = Event.None;
            if (hanging)
            {
                int n = PlantedCount;
                float drain = n >= 2 ? 1.2f : (n == 1 ? 6f : 0f);
                if (n > 0 && !FeetSet) drain += 2f;
                for (int i = 0; i < 2; i++) if (Axes[i].Planted && Axes[i].Kind == IceKind.Rotten) drain += 1.2f;
                Spend(drain * Load * dt);
                // 腐冰：挂着就在滑（一只镐挂全身重量滑得更快）
                for (int i = 0; i < 2; i++)
                {
                    var a = Axes[i];
                    if (!a.Planted || a.Kind != IceKind.Rotten) continue;
                    a.Hold -= dt * 0.22f * Load * (n == 1 ? 1.8f : 1f);
                    a.Slip = (1f - Math.Max(0f, a.Hold)) * 0.15f;
                    if (a.Hold <= 0f) { a.Planted = false; ev = i == 0 ? Event.Ripped0 : Event.Ripped1; }
                }
                if (!InfiniteStamina && Stamina <= 0f && PlantedCount > 0)
                {
                    ReleaseAll();
                    ev = Event.Exhausted;
                }
            }
            else if (resting)
            {
                Stamina = Math.Min(StaminaMax, Stamina + 18f * dt);
            }
            if (Stamina > StaminaMax) Stamina = StaminaMax;
            return ev;
        }

        void Spend(float v)
        {
            if (InfiniteStamina) return;
            Stamina = Math.Max(0f, Stamina - v * DrainScale);
        }

        float Rand()
        {
            seed = seed * 1103515245 + 12345;
            return ((seed >> 8) & 0xFFFF) / 65535f;
        }

        static float Dist(V3 a, V3 b)
        {
            float x = a.X - b.X, y = a.Y - b.Y, z = a.Z - b.Z;
            return (float)Math.Sqrt(x * x + y * y + z * z);
        }
    }
}
