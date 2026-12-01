using System;

namespace FoundationPit.Sim
{
    /// <summary>侧面隧道吹出来的一股风（风层的来源）。</summary>
    public readonly struct TunnelJet
    {
        public readonly float Depth;      // 隧道口中心的深度（m）
        public readonly float HalfHeight; // 风影响的上下半宽（m）
        public readonly float DirX, DirZ; // 吹到提升线时的水平方向（单位向量）
        public readonly float Speed;      // 风层最强（DraftStrength = 1）时吹到平台的风速（m/s）

        public TunnelJet(float depth, float halfHeight, float dirX, float dirZ, float speed)
        {
            float l = (float)Math.Sqrt(dirX * dirX + dirZ * dirZ);
            Depth = depth;
            HalfHeight = halfHeight;
            DirX = dirX / l;
            DirZ = dirZ / l;
            Speed = speed;
        }
    }

    /// <summary>
    /// 坑里的风（只算提升线这一处的水平风速，m/s）。两个来源：
    ///  1. 地面的风灌进坑口：坑是一个深宽比 2.5 的空腔，地面风只在坑口带起一个大涡，
    ///     往下衰减得很快（空腔流的量级：15 m 衰减到约 40%，60 m 以下只剩一成多）；坑口下面一段阵风最乱。
    ///  2. 侧面隧道（旧通风巷）吹出来的风：井下和地面的温差驱动（烟囱效应），越暖越强，
    ///     只在隧道口上下几米有 —— 这就是"风层"。
    /// 阵风用几层不同周期（2–20 s）的平滑噪声叠出来，和平台横向晃动的固有周期（3–5 s）重叠，所以会有共振。
    /// 坐标和平台局部坐标一致（平台不转 yaw）：+z 指向北壁（护栏门 / 停靠平台一侧）。
    /// 提升线贴着北壁（离墙 3 m，在墙边的边界层里），坑口还有井架挡着，所以地面风再打一个折扣（WallShelter）。
    /// 风巷的位置在 WorldLayout.Vents（40–80 m，稳绳最软的那一段）。
    /// </summary>
    public sealed class PitWind
    {
        public const float CavityDecay = 15f;   // 坑内风速衰减的特征深度（m）
        public const float DeepFraction = 0.12f; // 深处剩下的比例

        public float SurfaceSpeed = 12f;   // 地面平均风速（m/s；暴风雪 12–18）
        public float Gustiness = 0.4f;     // 阵风脉动（相对平均风速）
        public float DirectionDeg = 0f;    // 风吹去的方向：0 = +z（吹向北壁），90 = +x
        public float WallShelter = 0.5f;   // 提升线这里的地面风只剩多少（墙边 + 井架挡风）
        public int Seed = 1;

        /// <summary>风巷：从 WorldLayout.Vents 来，风从巷口斜着吹向提升线（背离坑壁）。</summary>
        public TunnelJet[] Jets = DefaultJets();

        public static TunnelJet[] DefaultJets()
        {
            var v = WorldLayout.Vents;
            var jets = new TunnelJet[v.Length];
            for (int k = 0; k < v.Length; k++)
                jets[k] = new TunnelJet(v[k].Depth, WorldLayout.VentHalfHeight,
                    WorldLayout.HoistX - v[k].X, WorldLayout.HoistZ - WorldLayout.NorthWallZ, WorldLayout.VentSpeed);
            return jets;
        }

        /// <summary>风巷的影响范围 0..1（巷口中心 = 1，上下 1.6 个半宽以外 = 0）。</summary>
        public static float JetWeight(float depth, float jetDepth, float halfHeight)
        {
            float u = (depth - jetDepth) / halfHeight;
            if (Math.Abs(u) > 1.6f) return 0f;
            return (float)Math.Exp(-u * u * 1.5f);
        }

        /// <summary>所有风巷里最强的那个的影响范围 0..1（PitEnvironment.DraftAt、声音、旧的倾斜扰动用）。</summary>
        public static float VentEnvelope(float depth)
        {
            float w = 0f;
            foreach (var v in WorldLayout.Vents) w = Math.Max(w, JetWeight(depth, v.Depth, WorldLayout.VentHalfHeight));
            return w;
        }

        /// <summary>跟着天气走：地面风速随暴风雪慢慢变，风向每天不同（一天里慢慢摆 ±30°）。</summary>
        public void FollowWeather(PitEnvironment env, float t)
        {
            SurfaceSpeed = 3f + 14f * env.BlizzardSlow(t);
            DirectionDeg = 360f * Noise.Hash(env.Day, 77) + 60f * (Noise.Smooth1(t * 0.004f, 43) - 0.5f);
        }

        /// <summary>地面风在某个深度剩下的比例（坑口 = 1）。</summary>
        public static float CavityFactor(float depth)
        {
            if (depth <= 0f) return 1f;
            return DeepFraction + (1f - DeepFraction) * (float)Math.Exp(-depth / CavityDecay);
        }

        /// <summary>阵风噪声，大致在 −1..1。坑口下面（剪切层）更乱。</summary>
        public float Gust(float t, int channel)
        {
            int s = Seed * 101 + channel * 17;
            float g = 0f;
            g += (Noise.Smooth1(t / 1.2f, s + 1) * 2f - 1f) * 0.35f;
            g += (Noise.Smooth1(t / 1.8f, s + 2) * 2f - 1f) * 0.45f;
            g += (Noise.Smooth1(t / 3.0f, s + 3) * 2f - 1f) * 0.5f;
            g += (Noise.Smooth1(t / 7.0f, s + 4) * 2f - 1f) * 0.6f;
            return g;
        }

        /// <summary>
        /// 提升线上某个深度的水平风速（m/s）。draftStrength = PitEnvironment.DraftStrength（0..1，越暖越强）。
        /// </summary>
        public void At(float depth, float t, float draftStrength, out float wx, out float wz)
        {
            wx = wz = 0f;
            // 1. 坑口灌下来的风：顺风分量 + 一半强度的侧向乱流
            float cav = CavityFactor(depth) * WallShelter;
            float shear = 1f + 0.6f * (float)Math.Exp(-Math.Abs(depth - 6f) / 6f); // 坑口下 0–15 m 最乱
            float along = SurfaceSpeed * cav * (1f + Gustiness * shear * Gust(t, 0));
            float across = SurfaceSpeed * cav * Gustiness * shear * 0.5f * Gust(t, 1);
            if (along < 0f) along = 0f;
            double a = DirectionDeg * Math.PI / 180.0;
            float dx = (float)Math.Sin(a), dz = (float)Math.Cos(a);
            wx += along * dx + across * dz;
            wz += along * dz - across * dx;

            // 2. 隧道风：隧道口上下有，中间最强，一阵一阵地喷
            if (Jets == null) return;
            for (int k = 0; k < Jets.Length; k++)
            {
                var j = Jets[k];
                float w = JetWeight(depth, j.Depth, j.HalfHeight);
                if (w <= 0f) continue;
                float puff = 1f + 0.5f * Gust(t * 1.3f, 5 + k);
                float sp = Math.Max(0f, j.Speed * draftStrength * w * puff);
                wx += sp * j.DirX;
                wz += sp * j.DirZ;
            }
        }
    }
}
