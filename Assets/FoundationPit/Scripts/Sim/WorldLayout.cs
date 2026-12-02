namespace FoundationPit.Sim
{
    /// <summary>
    /// 世界布局的全部数字（和 Docs/Prototype/Spec.md 一致，改了两边同步）。
    /// 深度 = 地表以下多少米（正数）；世界高度 y = −深度。
    /// </summary>
    public static class WorldLayout
    {
        public const float Cell = 0.5f;          // 大格 / 体素
        public const float PitRadius = 30f;      // 坑壁半径
        public const float PitDepth = 256f;      // 坑底深度（2026-12-02 用户定：150 → 256 m）
        public const float VoxelGroundRadius = 52f; // 坑口周围这一圈地面是体素（漏斗最宽到 47 m，南沿雪檐再往外 10 m 没进地面）

        // 提升线（平台中心）
        public const float HoistX = 0f;
        public const float HoistZ = 27f;
        public const float NorthWallZ = 30f;     // 提升线的净空面：平台通道（|x| < 3 m）里岩块不伸到这前面；停靠板、门框从这里往岩体里做。
                                                 // 2026-12-02 起北壁不再是一整面平的混凝土，是自然岩壁 + 圈梁（PitShape）
        public const float SheaveHeight = 22f;   // 天轮高度（地面以上）

        // 平台
        public const float PlatformHalf = 1.5f;  // 3 m × 3 m
        public const int GridSize = 6;           // 6 × 6 大格
        public const float LandingLip = 1.4f;    // 停靠平台从坑壁伸出的长度

        // 稳车房（正面朝井架）
        public const float WinchHouseZ = 47f;

        // 停靠层
        public static readonly Landing[] Landings =
        {
            new Landing("surface", "Surface station", 0f),
            new Landing("base", "Shallow base", 12f),
            new Landing("b1", "B1 Dormitory", 40f),
            new Landing("b2", "B2 Hospital", 75f),
            new Landing("b3", "B3 Workshop", 110f),
            new Landing("core", "Core residential gate", 250f),
        };

        public const float TopEndStopDepth = -1.0f;    // 顶部终端限位（平台冲过顶站 1 m 就急停）
        public const float BottomEndStopDepth = 255.0f; // 底部终端限位
        public const float MinDepth = -2.5f;           // 物理上能到的最高 / 最低
        public const float MaxDepth = 255.6f;

        // 环境
        public const float GasHighDepth = 120f;  // 下午毒气最高时的表面深度（按比例：70 / 150 → 120 / 256）
        public const float GasLowDepth = 239f;   // 凌晨最低（2026-12-02 按原来的比例跟着坑加深：140 / 150 → 239 / 256；核心居住区大门 250 m 一直在毒气里，和以前一样）
        public const float IceSourceDepth = 55f; // 冰挂源头
        public const float IceSourceX = 1.2f;

        // 风层 = 北壁上的旧通风巷口往外吹的风（井下和地面的温差驱动，越暖越强）。
        // 放在 40–80 m：稳绳在中段最软，同样的风在这里晃得最厉害；毒气最高涨到 70 m，下午回程要先穿毒气再穿风巷。
        public static readonly Vent[] Vents =
        {
            new Vent(50f, -5f),  // 口在提升线西边 5 m
            new Vent(63f, 4.5f), // 口在提升线东边 4.5 m
        };
        public const float VentHalfHeight = 4f;   // 风影响到巷口上下多远（m）
        public const float VentSpeed = 11f;       // 最暖的时候吹到平台的风速（m/s）
    }

    public readonly struct Vent
    {
        public readonly float Depth; // 巷口中心深度
        public readonly float X;     // 巷口在北壁上的 x

        public Vent(float depth, float x)
        {
            Depth = depth;
            X = x;
        }
    }

    public readonly struct Landing
    {
        public readonly string Id;
        public readonly string Name;
        public readonly float Depth;

        public Landing(string id, string name, float depth)
        {
            Id = id;
            Name = name;
            Depth = depth;
        }
    }
}
