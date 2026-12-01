using System;

namespace FoundationPit.Sim
{
    public enum RailPartKind { Toe, Mid, Top }

    /// <summary>护栏的一段（两根立柱之间的踢脚板 / 中横杆 / 扶手之一）。Health 1 → 0，到 0 就断了。</summary>
    public sealed class RailPart
    {
        public RailPartKind Kind;
        public int Side;     // 0 后、1 左（+x）、2 右（−x）、3 前左、4 前右
        public int Span;     // 这一边的第几跨
        public float Health = 1f;
        public bool Broken => Health <= 0f;
    }

    /// <summary>
    /// 护栏的耐久（2026-12-01 用户定）：货撞上去（冲量）或者一直压着（力）会把它撞弯、压断。
    ///  - 撞：冲量超过门槛才伤，伤 = (J − 门槛) / (一下撞断的冲量 − 门槛)，可以累积（一下一下磕也会断）；
    ///  - 压：力超过屈服力才伤，每秒伤 (F / 屈服 − 1) × 0.6（压到两倍屈服力约 1.7 s 断）；
    ///  - 等级：0 = 旧的锈管子，1 = 加固（× 2.5），2 = 钢板网护栏（× 5）。立柱不会断。
    /// 参考：周转箱 25 kg 以 1 m/s 撞上去约 30 N·s（不伤）；车床 320 kg 以 0.8 m/s 撞上去约 300 N·s（旧护栏的中横杆一下就断）。
    /// </summary>
    public static class RailRules
    {
        public const int MaxLevel = 2;
        public const float PressRate = 0.6f;

        public static float LevelScale(int level) => level <= 0 ? 1f : (level == 1 ? 2.5f : 5f);

        /// <summary>门槛冲量、一下撞断的冲量（N·s）、屈服力（N）。</summary>
        public static void Limits(RailPartKind kind, int level, out float threshold, out float breakImpulse, out float yieldForce)
        {
            float k = LevelScale(level);
            switch (kind)
            {
                case RailPartKind.Toe: threshold = 30f; breakImpulse = 180f; yieldForce = 350f; break;
                case RailPartKind.Mid: threshold = 50f; breakImpulse = 280f; yieldForce = 600f; break;
                default: threshold = 60f; breakImpulse = 320f; yieldForce = 750f; break;
            }
            threshold *= k;
            breakImpulse *= k;
            yieldForce *= k;
        }

        /// <summary>撞了一下。返回 true = 这一下把它撞断了。</summary>
        public static bool Impact(RailPart p, float impulse, int level)
        {
            if (p.Broken) return false;
            Limits(p.Kind, level, out float j0, out float jb, out _);
            if (impulse <= j0) return false;
            p.Health = Math.Max(0f, p.Health - (impulse - j0) / (jb - j0));
            return p.Broken;
        }

        /// <summary>一直压着（force N，持续 dt 秒）。返回 true = 压断了。</summary>
        public static bool Load(RailPart p, float force, float dt, int level)
        {
            if (p.Broken) return false;
            Limits(p.Kind, level, out _, out _, out float fy);
            if (force <= fy) return false;
            p.Health = Math.Max(0f, p.Health - (force / fy - 1f) * PressRate * dt);
            return p.Broken;
        }
    }
}
