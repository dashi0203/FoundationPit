using System;
using FoundationPit.Sim.Voxel;

namespace FoundationPit.Sim
{
    /// <summary>镐打在什么上面。</summary>
    public enum IceKind { None, Rock, Snow, Ice }

    /// <summary>挥一镐的结果。</summary>
    public enum StrikeResult { Planted, Bounced, Sank }

    /// <summary>
    /// 攀冰的规则（2026-12-02 用户试过以后简化：攀爬不能太复杂，重要的决策不该在这里）。
    ///  - 只有一种冰：冰插得住；岩石弹开、雪插不住。没有"硬冰多打几下""好冰 / 腐冰"。
    ///  - 体力条（参考 PEAK）：背得越重越短（重量占掉一截）；挂在墙上就以固定的速度慢慢掉（背得重掉得快），
    ///    挥镐、移动、跳都不另外花；站在台子 / 地上回得快；掉光了两只镐都脱手。
    ///  - 两只镐谁先插进去的记着：两只都插着时按 WASD 移动，先插的那只自动拔出来（交替往上爬）。
    /// </summary>
    public sealed class Climber
    {
        public const float BaseStamina = 100f;
        public const float HangDrain = 0.6f;     // 每秒（空手 100 体力能挂 2 分半钟）
        public const float RestRegen = 20f;

        public sealed class Axe
        {
            public bool Planted;
            public V3 Point, Normal;
            public int Order;                    // 第几个插进去的（越小越早）
        }

        public readonly Axe[] Axes = { new Axe(), new Axe() };
        public float Stamina = BaseStamina;
        public float CarriedKg;
        public bool InfiniteStamina;
        public float DrainScale = 1f;
        int plantCounter;

        /// <summary>背的重量占掉的那一截（PEAK 式）：每 kg 占 1.2%，最多占 70%。</summary>
        public float WeightFraction => Math.Min(0.7f, CarriedKg * 0.012f);
        public float StaminaMax => BaseStamina * (1f - WeightFraction);
        public int PlantedCount => (Axes[0].Planted ? 1 : 0) + (Axes[1].Planted ? 1 : 0);

        public static IceKind Classify(VoxelMat mat)
        {
            switch (mat)
            {
                case VoxelMat.Air: return IceKind.None;
                case VoxelMat.Snow: return IceKind.Snow;
                case VoxelMat.Ice: return IceKind.Ice;
                default: return IceKind.Rock;
            }
        }

        /// <summary>挥一镐打在 point 上：冰插住，岩石弹开，雪 / 空气插不住。</summary>
        public StrikeResult Strike(int hand, V3 point, V3 normal, IceKind kind)
        {
            var a = Axes[hand];
            a.Planted = false;
            if (kind == IceKind.Rock) return StrikeResult.Bounced;
            if (kind != IceKind.Ice) return StrikeResult.Sank;
            a.Planted = true;
            a.Point = point;
            a.Normal = normal;
            a.Order = ++plantCounter;
            return StrikeResult.Planted;
        }

        public void Release(int hand) => Axes[hand].Planted = false;

        public void ReleaseAll() { Release(0); Release(1); }

        /// <summary>两只都插着时，先插进去的那只（要拔的那只）；否则 −1。</summary>
        public int Older => PlantedCount < 2 ? -1 : (Axes[0].Order < Axes[1].Order ? 0 : 1);

        /// <summary>空着的那只手：一只插着就是另一只；都空着返回 −1（由表现层按准星在左还是右选）；都插着返回先插的那只。</summary>
        public int FreeHand
        {
            get
            {
                if (PlantedCount == 2) return Older;
                if (Axes[0].Planted) return 1;
                if (Axes[1].Planted) return 0;
                return -1;
            }
        }

        /// <summary>跳起插镐：两只镐都插着才能跳；跳起的一瞬间两只都拔出来。</summary>
        public bool TryLunge()
        {
            if (PlantedCount < 2) return false;
            ReleaseAll();
            return true;
        }

        public enum Event { None, Exhausted }

        /// <summary>每帧：挂在墙上时体力慢慢掉（背得重掉得快）；站着时回体力。掉光了两只镐都脱手。</summary>
        public Event Step(float dt, bool hanging, bool resting)
        {
            if (hanging && !InfiniteStamina)
            {
                Stamina = Math.Max(0f, Stamina - HangDrain * (1f + CarriedKg / 40f) * DrainScale * dt);
                if (Stamina <= 0f && PlantedCount > 0)
                {
                    ReleaseAll();
                    return Event.Exhausted;
                }
            }
            else if (resting) Stamina = Math.Min(StaminaMax, Stamina + RestRegen * dt);
            if (Stamina > StaminaMax) Stamina = StaminaMax;
            return Event.None;
        }
    }
}
