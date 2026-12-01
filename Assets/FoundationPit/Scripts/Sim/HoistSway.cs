using System;
using System.Collections.Generic;

namespace FoundationPit.Sim
{
    public enum SwayEventKind { BumpLanding, BumpWall, Snag }

    public struct SwayEvent
    {
        public SwayEventKind Kind;
        public float Speed;   // 撞上去时的法向速度（m/s）；Snag 时是挂住的深度（m）
        public float JoltG;   // 折算成甲板上的冲击（g），给 PlatformCargo.Jolt 用
    }

    /// <summary>
    /// 平台的横向晃动（x、z 两个方向，相对提升线的水平偏移）。纯阻尼弹簧，不用物理引擎：
    ///  - 稳绳：两根从井架绷到坑底重锤的钢丝绳，平台的导向套套在上面。一根两端固定、张力 T 的弦，
    ///    在离上端 a 处的横向刚度 = T·L / (a·(L − a))：越靠近两端越硬，中间最软。
    ///  - 四根提升钢缆本身是个摆：刚度 m·g / 缆长（四根平行，平台平移不转）。缆长变化不改变这个式子（推导见 DevLog）。
    ///  - 风力 F = ½ρ·Cd·A·|w − v|·(w − v)，用相对风速，所以风本身也给阻尼；A 是迎风面积（甲板边 + 护栏 + 货的剪影）。
    ///  - 前边（+z）是北壁：平常离墙 1.5 m；停在停靠层附近时，停靠平台伸出 1.4 m，只剩 0.1 m —— 撞上去有冲击。
    /// 输出：偏移 / 速度 / 加速度；CargoAX/AZ 是给货物规则用的平滑加速度（撞击那一下的尖峰另走 Jolt）。
    /// </summary>
    public sealed class HoistSway
    {
        public const float AirDensity = 1.4f;   // −30 °C 的空气（kg/m³）
        public const float DragCoeff = 1.2f;
        public const int GuideCount = 2;
        public const float GuideTopHeight = WorldLayout.SheaveHeight + 0.4f;      // 稳绳上端在地面以上多高
        public const float GuideLength = GuideTopHeight + WorldLayout.PitDepth - 0.8f;
        public const float ConsoleHeight = 1.2f;
        public const float Restitution = 0.25f;
        public const float ContactTime = 0.06f; // 撞击的接触时间（s）：Δv 折算成 g
        public const float CargoAccelTau = 0.06f;

        /// <summary>平台前边到北壁的距离（m）。</summary>
        public const float WallGap = WorldLayout.NorthWallZ - WorldLayout.HoistZ - WorldLayout.PlatformHalf;
        /// <summary>停在停靠层时，平台前边到停靠平台边的距离（m）。</summary>
        public const float LandingGap = WallGap - WorldLayout.LandingLip;

        public bool Guided = true;
        public float GuideTension = 25000f;  // 每根稳绳的张力（N）；井底重锤约 2.5 t
        public float GuidedDamping = 0.04f;  // 导向套摩擦
        /// <summary>
        /// 导向套卡在稳绳上的静摩擦（N，只在有稳绳时）：合力不超过它，平台就卡着不动；超过了"咔"地滑一截再卡住（动摩擦 = 0.6 倍）。
        /// 让平台一顿一顿地动，而不是平滑地晃（平滑的 0.2–0.5 Hz 摇摆最容易晕车）。0 = 关（默认，旧行为）。
        /// </summary>
        public float SleeveFriction;
        public const float SleeveKinetic = 0.6f;
        bool stuck = true;
        public bool Stuck => stuck;
        public float FreeDamping = 0.01f;

        public float X, Z, VX, VZ;           // 偏移（m）/ 速度（m/s）
        public float AX, AZ;                 // 加速度（m/s²）
        public float CargoAX, CargoAZ;       // 平滑过的加速度（给货物规则）
        public float WindForceX, WindForceZ; // N
        public bool InContact;
        bool prevLanding;
        public readonly List<SwayEvent> Events = new List<SwayEvent>();

        /// <summary>两根稳绳合起来的横向刚度（N/m）。depth = 平台甲板深度。</summary>
        public static float GuideStiffness(float depth, float tension)
        {
            float a = depth + GuideTopHeight;
            a = Math.Max(0.5f, Math.Min(GuideLength - 0.5f, a));
            return GuideCount * tension * GuideLength / (a * (GuideLength - a));
        }

        public float Stiffness(float depth, float ropeLength, float mass)
        {
            float k = mass * Hoist.G / Math.Max(1f, ropeLength);
            if (Guided) k += GuideStiffness(depth, GuideTension);
            return k;
        }

        public float NaturalPeriod(float depth, float ropeLength, float mass) =>
            2f * (float)Math.PI * (float)Math.Sqrt(mass / Stiffness(depth, ropeLength, mass));

        /// <summary>前边（+z）能走多远：停靠层附近被停靠平台挡住，别处是坑壁。</summary>
        public static float FrontClearance(float depth, out bool landing)
        {
            foreach (var l in WorldLayout.Landings)
            {
                // 平台从护栏顶（甲板以上 1.1 m）到甲板底（−0.25 m）和停靠平台的走面（厚 0.1 m）上下重叠
                if (depth > l.Depth - 0.25f && depth < l.Depth + 1.2f)
                {
                    landing = true;
                    return LandingGap;
                }
            }
            landing = false;
            return WallGap;
        }

        /// <summary>
        /// 迎风面积（m²）。areaX = 风沿 x 吹时挡风的面积（货在 yz 平面上的剪影），areaZ 同理。
        /// 甲板边 0.25 m 高；护栏是管子，按 35% 实心算；货按每一列最高的那件算剪影（只算露在甲板以上的）。
        /// </summary>
        public static void WindArea(PlatformCargo cargo, out float areaX, out float areaZ)
        {
            const int N = PlatformCargo.N;
            float side = 2f * WorldLayout.PlatformHalf;
            float baseArea = side * 0.25f + side * 1.1f * 0.35f;
            var colX = new float[N]; // 沿 x 方向每一列（按 i）的最高点 → 迎 z 向风
            var colZ = new float[N];
            colX[0] = ConsoleHeight;           // 控制台在 −X 边中间（I = 0，J = 2、3）
            colZ[2] = colZ[3] = ConsoleHeight;
            if (cargo != null)
                foreach (var it in cargo.Items)
                {
                    for (int i = it.I; i < it.I + it.W; i++) colX[i] = Math.Max(colX[i], it.H);
                    for (int j = it.J; j < it.J + it.D; j++) colZ[j] = Math.Max(colZ[j], it.H);
                }
            areaZ = baseArea;
            areaX = baseArea;
            for (int k = 0; k < N; k++)
            {
                // 护栏挡住的那 35% 不重复算
                areaZ += WorldLayout.Cell * colX[k] * 0.65f;
                areaX += WorldLayout.Cell * colZ[k] * 0.65f;
            }
        }

        /// <summary>
        /// 推进一步。mass = 吊着的总质量（Hoist.Mass）；ropeLength = Hoist.RopeLength；wind = PitWind.At 的风速。
        /// </summary>
        public void Step(float dt, float depth, float ropeLength, float mass, float windX, float windZ, float areaX, float areaZ)
        {
            Events.Clear();
            if (dt <= 0f) return;
            mass = Math.Max(100f, mass);
            float rx = windX - VX, rz = windZ - VZ;
            float r = (float)Math.Sqrt(rx * rx + rz * rz);
            float q = 0.5f * AirDensity * DragCoeff * r;
            WindForceX = q * areaX * rx;
            WindForceZ = q * areaZ * rz;

            float k = Stiffness(depth, ropeLength, mass);
            float zeta = Guided ? GuidedDamping : FreeDamping;
            float c = 2f * zeta * (float)Math.Sqrt(k * mass);
            float oldVX = VX, oldVZ = VZ;
            float fx = WindForceX - k * X - c * VX, fz = WindForceZ - k * Z - c * VZ;
            float fs = Guided ? SleeveFriction : 0f;
            if (fs > 0f)
            {
                // 导向套的粘滑：卡着时合力不够就不动；滑起来以后受动摩擦，速度过零（或很小、合力又不够）就重新卡住
                float fmag = (float)Math.Sqrt(fx * fx + fz * fz);
                if (stuck && fmag <= fs)
                {
                    VX = VZ = 0f;
                }
                else
                {
                    stuck = false;
                    float v = (float)Math.Sqrt(VX * VX + VZ * VZ);
                    float kx, kz;
                    if (v > 1e-3f) { kx = -VX / v; kz = -VZ / v; }
                    else { kx = -fx / Math.Max(1e-3f, fmag); kz = -fz / Math.Max(1e-3f, fmag); }
                    float fk = fs * SleeveKinetic;
                    float nvx = VX + (fx + kx * fk) / mass * dt, nvz = VZ + (fz + kz * fk) / mass * dt;
                    // 摩擦把速度拉过零 → 卡住
                    if (nvx * VX + nvz * VZ < 0f || ((float)Math.Sqrt(nvx * nvx + nvz * nvz) < 0.01f && fmag <= fs))
                    {
                        nvx = nvz = 0f;
                        stuck = true;
                    }
                    VX = nvx;
                    VZ = nvz;
                }
            }
            else
            {
                VX += fx / mass * dt;
                VZ += fz / mass * dt;
            }
            X += VX * dt;
            Z += VZ * dt;

            // 前边撞墙 / 停靠平台
            float clr = FrontClearance(depth, out bool landing);
            InContact = false;
            if (landing && !prevLanding && Z > clr + 0.02f)
            {
                // 偏着开进停靠层：护栏 / 甲板边从上面或下面挂到停靠平台的边上（竖直方向的碰撞，这里只记一笔）
                float overlap = Z - clr;
                Events.Add(new SwayEvent { Kind = SwayEventKind.Snag, Speed = overlap, JoltG = Math.Min(2f, 0.4f + 6f * overlap) }); // 挂得越深磕得越狠（粗估）
                VZ = Math.Min(VZ, 0f);
                oldVZ = VZ;
            }
            prevLanding = landing;
            if (Z > clr)
            {
                Z = clr;
                InContact = true;
                if (VZ > 0f)
                {
                    float dv = (1f + Restitution) * VZ;
                    if (VZ > 0.03f)
                        Events.Add(new SwayEvent
                        {
                            Kind = landing ? SwayEventKind.BumpLanding : SwayEventKind.BumpWall,
                            Speed = VZ,
                            JoltG = dv / (Hoist.G * ContactTime),
                        });
                    VZ = -Restitution * VZ;
                    // 撞击的速度突变不进平滑加速度（另走 Jolt），免得一个尖峰把高的货直接放倒
                    oldVZ = VZ;
                }
            }
            AX = (VX - oldVX) / dt;
            AZ = (VZ - oldVZ) / dt;
            float f = 1f - (float)Math.Exp(-dt / CargoAccelTau);
            CargoAX += (AX - CargoAX) * f;
            CargoAZ += (AZ - CargoAZ) * f;
        }

        /// <summary>货物规则用的等效坡度：平台往 +x 加速，货在平台上觉得被往 −x 推。</summary>
        public void EffectiveSlope(float tiltX, float tiltZ, out float slopeX, out float slopeZ)
        {
            slopeX = tiltX - CargoAX / Hoist.G;
            slopeZ = tiltZ - CargoAZ / Hoist.G;
        }
    }
}
