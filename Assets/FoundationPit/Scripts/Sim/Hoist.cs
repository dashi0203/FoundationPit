using System;
using System.Collections.Generic;

namespace FoundationPit.Sim
{
    public enum HoistEventKind { Bell, ClipStop, EndStop, Trip, RopeDamaged, RopeSnapped, Jolt, StopPressed, Reset, Power, Crash, Jog, Knock }

    public struct HoistEvent
    {
        public HoistEventKind Kind;
        public int Corner;
        public float Amount;
    }

    /// <summary>
    /// 提升机：地面上四台稳车各收放一根钢缆，吊着平台的四个角；平台上的控制台遥控它们。
    ///
    /// 角的编号和图 2 一致（护栏门一侧为前，站在护栏门口面朝平台里时的左右；控制台在 −X 边，也就是 2 号 / 3 号这一侧）：
    ///   0 = 1 号缆 左前 (+x, +z)   1 = 2 号缆 右前 (−x, +z)
    ///   2 = 3 号缆 右后 (−x, −z)   3 = 4 号缆 左后 (+x, −z)
    ///
    /// 物理（全部是闭式公式 + 两个阻尼弹簧，不用物理引擎）：
    ///  - 四角张力：F = W/4 · (1 + cx·x/a² + cz·z/a²)，W 含平台自重、货、控制台、站在平台上的玩家；
    ///  - 钢缆刚度 k = EA / L，L = 放出的缆长 + 天轮高度 → 越深越"软"：同样的偏心越深越斜、装重货沉得越多；
    ///  - 稳车负荷 = 角张力 × 动载系数 + 吊着的那段钢缆的自重 → 越深越重，越往上越轻；
    ///  - 竖直弹跳：平台在钢缆上是一个弹簧振子，稳车加减速、急停都会让它上下弹；
    ///  - 倾斜：目标倾斜由四角伸长量差算出来，实际倾斜用阻尼弹簧追它，再叠加起停冲击和风层扰动。
    ///
    /// 控制（5 个操作件）：电源闸刀 Power、主令手柄 Gear（−3..3，有卡槽，0 挡抱闸）、
    /// 上行 / 下行限位夹、微调手轮（一圈 0.5 m，连续跟随）、安全制动 STOP（拍下急停，拧一下复位）。
    /// </summary>
    public sealed class Hoist
    {
        // ---- 数值 ----
        public const float G = 9.81f;
        public const float RatedLoad = 5000f;     // 每台稳车的额定负荷（N）
        public const float YellowLoad = 0.85f;    // 表盘黄区起点：开始积热
        public const float RedLoad = 1.30f;       // 红区：立刻跳闸，钢缆受伤
        public const float RopeEA = 3.0e5f;       // 每根钢缆的 EA（N）——故意取软一点，让深处的倾斜和下沉看得见
        public const float RopeKgPerM = 1.5f;
        public const float MotorAccel = 0.8f;     // m/s²
        public const float ServiceBrake = 1.0f;   // 工作制动的基础减速度
        public const float SafetyBrake = 5.0f;    // 安全制动
        public const float JogSpeed = 0.3f;     // 手轮跟随的最快速度（m/s，轻载）；越重越慢
        public const float JogPerTurn = 0.5f;   // 手轮一圈 = 0.5 m
        public const float JogLead = JogPerTurn * 0.25f; // 摇柄最多领先平台 1/4 圈，再往前就摇不动
        public const float BellDistance = 10f;
        public const float HeatRate = 0.37f;     // 3 挡、负荷 1.0：约 10 s 跳闸；1 挡约 36 s
        static readonly float[] GearSpeed = { 0f, 0.5f, 1.4f, 3.0f };
        // 发热按每秒算，低挡跑得慢，所以低挡的系数要小得多，保证每米积的热更少（1 挡能熬过 3 挡过不去的那一段）
        static readonly float[] GearHeat = { 0f, 0.15f, 0.6f, 1.8f };

        public static readonly float[] CornerX = { +1.5f, -1.5f, -1.5f, +1.5f };
        public static readonly float[] CornerZ = { +1.5f, +1.5f, -1.5f, -1.5f };
        public static readonly string[] CornerName = { "front-left (1)", "front-right (2)", "rear-right (3)", "rear-left (4)" };

        // ---- 操作件 ----
        public bool Power;
        public int Gear;                 // + = 上
        public float UpClipDepth = 0f;   // 上行限位夹（深度，m）
        public float DownClipDepth = 40f;// 下行限位夹
        public bool StopLatched;         // 安全制动拍下了

        // ---- 状态 ----
        public float Payout;             // 稳车放出的缆对应的"名义深度"（不含伸长）
        public float WinchSpeed;         // m/s，+ = 往上收
        public float WinchAccel;
        public float Bounce, BounceVel;  // 平台相对静平衡位置往下的位移（m）
        public float DeckAccel;          // 平台竖直加速度（向上为正，m/s²）
        public float TiltX, TiltZ;       // 斜率 tan：+ 表示 +x / +z 一侧低
        float tiltVX, tiltVZ;
        public float TargetTiltX, TargetTiltZ;
        public readonly float[] Tension = new float[4];   // 角张力（N，不含钢缆自重）
        public readonly float[] Stretch = new float[4];   // 伸长量（m）
        public readonly float[] Load = new float[4];      // 稳车负荷 / 额定（表盘读数）
        public readonly float[] Heat = new float[4];      // 0..1，到 1 跳闸
        public readonly float[] RopeDamage = new float[4];
        public readonly bool[] Snapped = new bool[4];
        public bool Tripped;
        public int TripCorner = -1;
        public bool NeedZero;            // 断电以后要把手柄拉回 0 挡才能重新启动（零位保护）
        public bool ClipCut;             // 碰到限位夹断的电
        public bool SafetyBraking;
        float jogTarget = float.NaN;
        readonly float[] redCooldown = new float[4];
        float prevAccel;
        float prevDepth;

        public float Mass;               // 吊着的总质量（kg，不含钢缆）

        /// <summary>平台半宽（m）。吊点在 (±Half, ±Half)。默认 1.5（3 × 3 m）；HoistLab 里可以换成 0.75–1.5 试手感。</summary>
        public float Half = WorldLayout.PlatformHalf;
        public float CornerXAt(int c) => Math.Sign(CornerX[c]) * Half;
        public float CornerZAt(int c) => Math.Sign(CornerZ[c]) * Half;

        /// <summary>
        /// "咯噔"的强度（0 = 关，默认；HoistLab 里调）：钢缆接头 / 卷筒换层过天轮时，平台竖直方向猛地一顿，顺带歪一下。
        /// 每走 0.5–1.4 m 一下，开得越快越密、越重（3 挡约 0.1 m/s 的速度突变）。Events 里是 Knock（Amount = 速度突变 m/s）。
        /// </summary>
        public float KnockStrength;
        float knockTravel, nextKnock = 0.8f;
        int knockCount;
        /// <summary>这一步咯噔造成的平台竖直速度突变（m/s，+ = 往下一顿；没有就是 0）。货要按 −KnockDv / dt 感受到这一下冲击。</summary>
        public float KnockDv { get; private set; }

        /// <summary>
        /// 四台旧稳车不同步的程度（0 = 关，默认；HoistLab 里调）。负荷重的那台转得慢（下放时则溜得快），
        /// 所以重的那一角每走一段就比别的角低一点：每走 1 m，比平均负荷重 100% 的那一角多低 DesyncRate × 3 cm。
        /// 平台因此在路上越开越歪；货往低处滑，那一角更重，越歪越快。纠正只能靠挪重量（让高的那一角变重）。
        /// </summary>
        public float DesyncRate;
        /// <summary>每一角比四角平均低多少（m，不同步累积出来的）。</summary>
        public readonly float[] Lag = new float[4];
        public const float MaxLag = 0.6f;

        /// <summary>四台稳车重新对齐（HoistLab 按钮；游戏里以后可能是停车慢慢对齐）。</summary>
        public void ResyncWinches()
        {
            for (int c = 0; c < 4; c++) Lag[c] = 0f;
        }
        public readonly List<HoistEvent> Events = new List<HoistEvent>();

        public Hoist(float startDepth)
        {
            Payout = startDepth;
            prevDepth = startDepth;
        }

        /// <summary>测量轮读数：平台甲板的实际深度。</summary>
        public float Depth => Payout + AvgStretch + Bounce;

        public float AvgStretch => (Stretch[0] + Stretch[1] + Stretch[2] + Stretch[3]) * 0.25f;

        public float RopeLength => Math.Max(1f, Payout + WorldLayout.SheaveHeight);

        public float RopeStiffness => RopeEA / RopeLength;

        public bool Motoring { get; private set; }

        public float MaxLoad
        {
            get
            {
                float m = 0f;
                for (int c = 0; c < 4; c++) if (!Snapped[c]) m = Math.Max(m, Load[c]);
                return m;
            }
        }

        // ---- 操作 ----
        public void SetPower(bool on)
        {
            if (Power == on) return;
            Power = on;
            if (!on) NeedZero = true;
            Events.Add(new HoistEvent { Kind = HoistEventKind.Power, Amount = on ? 1 : 0 });
        }

        public void SetGear(int g)
        {
            Gear = Math.Max(-3, Math.Min(3, g));
            if (Gear == 0)
            {
                NeedZero = false;
                ClipCut = false;
            }
        }

        public void PressStop()
        {
            if (StopLatched) return;
            StopLatched = true;
            NeedZero = true;
            Events.Add(new HoistEvent { Kind = HoistEventKind.StopPressed });
        }

        /// <summary>顺时针拧 STOP：复位安全制动；跳闸的话，所有稳车都凉到 0.7 以下才能复位。</summary>
        public bool TwistStop()
        {
            bool did = false;
            if (StopLatched)
            {
                StopLatched = false;
                did = true;
            }
            if (Tripped)
            {
                bool cool = true;
                for (int c = 0; c < 4; c++) if (!Snapped[c] && Heat[c] > 0.7f) cool = false;
                if (cool)
                {
                    Tripped = false;
                    TripCorner = -1;
                    did = true;
                }
            }
            if (did) Events.Add(new HoistEvent { Kind = HoistEventKind.Reset });
            return did;
        }

        /// <summary>
        /// 手轮能不能摇：手柄 0 挡、有电、没急停 / 跳闸、稳车停稳了。摇不动的时候手轮是锁死的。
        /// （手轮接的是自整角机：地面稳车跟着手轮的转角走，手上就是纯手摇的感觉。）
        /// </summary>
        public bool JogEngaged => Gear == 0 && PowerAvailable && Math.Abs(WinchSpeed) < 0.05f;

        /// <summary>手轮跟随的速度（m/s）：轻载 0.3，越重越慢（摇柄越沉），最慢 0.12。</summary>
        public float JogSpeedNow => JogSpeed * Clamp(900f / Math.Max(1f, Mass), 0.4f, 1f);

        /// <summary>
        /// 摇手轮：meters > 0 = 往上（顺时针）。平台连续跟着走，摇柄最多领先平台 JogLead（1/4 圈）。
        /// 返回实际摇进去的量：锁死、顶到限位夹、领先太多时收不下 → 表现层的手轮就转不过去。
        /// </summary>
        public float JogBy(float meters)
        {
            if (meters == 0f || !JogEngaged) return 0f;
            float depth = Depth;
            if ((meters > 0f && BlockedUp(depth)) || (meters < 0f && BlockedDown(depth))) return 0f;
            float baseP = float.IsNaN(jogTarget) ? Payout : jogTarget;
            float t = Clamp(baseP - meters, Payout - JogLead, Payout + JogLead);
            float accepted = baseP - t;
            if (Math.Abs(accepted) < 1e-6f) return 0f;
            jogTarget = t;
            return accepted;
        }

        /// <summary>
        /// 开车时的振动（平台局部 x / y / z 的加速度，m/s²）：钢缆过天轮、导向套擦稳绳。越快越抖：3 挡约 0.15 g 竖直、0.05 g 横向，
        /// 几赫兹到十几赫兹。振幅只有零点几毫米，看不出来，但会让货在斜甲板上一点一点往低处挪（振动蠕动）。停车时为 0。
        /// </summary>
        public void RunningVibration(float t, out float ax, out float ay, out float az)
        {
            float v = Math.Abs(WinchSpeed) + (float.IsNaN(jogTarget) ? 0f : JogSpeed * 0.5f);
            float a = 0.5f * v;
            const double Tau = 2.0 * Math.PI;
            ay = a * (float)(0.6 * Math.Sin(Tau * 8.3 * t) + 0.4 * Math.Sin(Tau * 12.7 * t + 1.3));
            ax = 0.33f * a * (float)(0.6 * Math.Sin(Tau * 5.1 * t + 0.4) + 0.4 * Math.Sin(Tau * 9.7 * t + 2.2));
            az = 0.33f * a * (float)(0.6 * Math.Sin(Tau * 6.3 * t + 2.9) + 0.4 * Math.Sin(Tau * 11.3 * t + 0.7));
        }

        /// <summary>手轮还领先平台多少（m，+ = 往上）；0 = 跟上了。</summary>
        public float JogPending => float.IsNaN(jogTarget) ? 0f : Payout - jogTarget;

        public static float SnapClip(float depth) => (float)Math.Round(Math.Max(0f, Math.Min(WorldLayout.PitDepth, depth)) / 0.5f) * 0.5f;

        public void SetUpClip(float depth) => UpClipDepth = SnapClip(depth);

        public void SetDownClip(float depth) => DownClipDepth = SnapClip(depth);

        /// <summary>落冰砸中平台：冲击（单位 g 的量级）和偏到一边的倾斜。</summary>
        public void Impact(float strength, float localX, float localZ)
        {
            BounceVel += strength * 0.8f;
            tiltVX += strength * 0.05f * Math.Sign(localX);
            tiltVZ += strength * 0.05f * Math.Sign(localZ);
        }

        bool PowerAvailable => Power && !Tripped && !StopLatched;

        bool BlockedUp(float depth) => depth <= UpClipDepth + 0.02f || depth <= WorldLayout.TopEndStopDepth + 0.02f;

        bool BlockedDown(float depth) => depth >= DownClipDepth - 0.02f || depth >= WorldLayout.BottomEndStopDepth - 0.02f;

        /// <summary>
        /// 推进一步。cargoMass / cx / cz 来自 PlatformCargo.MassAndCenter（含控制台和平台上的玩家，不含平台自重）；
        /// draft = 风层扰动强度（0..1，已经乘过"在不在风层里"）；t = 时间（扰动噪声用）。
        /// </summary>
        public void Step(float dt, float cargoMass, float cx, float cz, float draft, float t)
        {
            Events.Clear();
            KnockDv = 0f;
            if (dt <= 0f) return;
            Mass = ItemCatalog.PlatformMass + cargoMass;
            float depthNow = Depth;
            float payoutBefore = Payout;

            // ---- 稳车速度 ----
            int dir = Math.Sign(Gear);
            bool wasMotoring = Motoring;
            bool want = PowerAvailable && !NeedZero && !ClipCut && dir != 0;
            bool blocked = want && ((dir > 0 && BlockedUp(depthNow)) || (dir < 0 && BlockedDown(depthNow)));
            if (blocked)
            {
                want = false;
                if (wasMotoring)
                {
                    // 开着车碰到限位夹：断电，手柄要回 0 才能再启动
                    ClipCut = true;
                    bool endStop = dir > 0 ? depthNow <= WorldLayout.TopEndStopDepth + 0.02f : depthNow >= WorldLayout.BottomEndStopDepth - 0.02f;
                    if (!endStop) Events.Add(new HoistEvent { Kind = HoistEventKind.ClipStop, Amount = dir > 0 ? UpClipDepth : DownClipDepth });
                }
            }
            Motoring = want;
            float oldSpeed = WinchSpeed;
            if (want)
            {
                float target = dir * GearSpeed[Math.Abs(Gear)];
                WinchSpeed = MoveTowards(WinchSpeed, target, MotorAccel * dt);
                jogTarget = float.NaN;
            }
            else
            {
                float decel;
                if (SafetyBraking) decel = SafetyBrake;
                else
                {
                    float heavy = Clamp01(cargoMass / 450f);
                    decel = WinchSpeed > 0f ? ServiceBrake + 0.3f : ServiceBrake - 0.45f * heavy; // 往上停得快，满载往下冲得远
                }
                WinchSpeed = MoveTowards(WinchSpeed, 0f, decel * dt);
                if (Math.Abs(WinchSpeed) < 1e-4f) SafetyBraking = false;

                // 微调手轮：0 挡、有电、停稳了才动
                if (!float.IsNaN(jogTarget) && Gear == 0 && PowerAvailable && Math.Abs(WinchSpeed) < 0.05f)
                {
                    float jogDir = Math.Sign(Payout - jogTarget); // + = 往上
                    if ((jogDir > 0 && BlockedUp(depthNow)) || (jogDir < 0 && BlockedDown(depthNow))) jogTarget = float.NaN;
                    else
                    {
                        float step = Math.Min(Math.Abs(Payout - jogTarget), JogSpeedNow * dt);
                        Payout -= jogDir * step;
                        if (Math.Abs(Payout - jogTarget) < 1e-3f) jogTarget = float.NaN;
                    }
                }
            }
            WinchAccel = (WinchSpeed - oldSpeed) / dt;
            Payout -= WinchSpeed * dt;
            if (KnockStrength > 0f)
            {
                knockTravel += Math.Abs(WinchSpeed) * dt;
                if (knockTravel >= nextKnock)
                {
                    knockTravel = 0f;
                    knockCount++;
                    float h1 = Noise.Hash(knockCount, 991), h2 = Noise.Hash(knockCount, 992), h3 = Noise.Hash(knockCount, 993);
                    nextKnock = 0.5f + 0.9f * h1;
                    float mag = KnockStrength * (0.05f + 0.08f * Math.Abs(WinchSpeed)) * (0.5f + h2); // 3 挡 0.15–0.45 m/s
                    BounceVel += mag;                    // 往下一顿
                    KnockDv = mag;
                    int c = (int)(h3 * 4f) % 4;          // 某一台稳车的缆过天轮：那一角多顿一下
                    tiltVX += mag * 0.12f * Math.Sign(CornerX[c]);
                    tiltVZ += mag * 0.12f * Math.Sign(CornerZ[c]);
                    Events.Add(new HoistEvent { Kind = HoistEventKind.Knock, Corner = c, Amount = mag });
                }
            }
            if (Payout < WorldLayout.MinDepth || Payout > WorldLayout.MaxDepth)
            {
                Payout = Math.Max(WorldLayout.MinDepth, Math.Min(WorldLayout.MaxDepth, Payout));
                if (Math.Abs(WinchSpeed) > 0.2f) Events.Add(new HoistEvent { Kind = HoistEventKind.Crash, Amount = Math.Abs(WinchSpeed) });
                BounceVel += WinchSpeed * 0.8f;
                WinchSpeed = 0f;
            }

            // ---- 张力和伸长 ----
            float k = RopeStiffness;
            float W = Mass * G;
            // 货的质心要和平台自重（在中心）合起来
            cx *= cargoMass / Math.Max(1f, Mass);
            cz *= cargoMass / Math.Max(1f, Mass);
            float a2 = Half * Half;
            int alive = 0;
            for (int c = 0; c < 4; c++) if (!Snapped[c]) alive++;
            float sum = 0f;
            for (int c = 0; c < 4; c++)
            {
                if (Snapped[c]) { Tension[c] = 0f; continue; }
                float f = W / 4f * (1f + cx * CornerXAt(c) / a2 + cz * CornerZAt(c) / a2);
                Tension[c] = Math.Max(0.02f * W, f);
                sum += Tension[c];
            }
            for (int c = 0; c < 4; c++) if (!Snapped[c]) Tension[c] *= W / Math.Max(1f, sum); // 松的缆分走的负荷还给另外几根

            // 稳车不同步：走过的距离 × 负荷偏差 → 重的那一角越来越低（只看差，四角平均保持 0）
            if (DesyncRate > 0f && alive > 0)
            {
                float ds = Math.Abs(Payout - payoutBefore); // 这一步走了多远（开车 + 手轮）
                float mean = W / alive;
                float lagMean = 0f;
                for (int c = 0; c < 4; c++)
                {
                    if (Snapped[c]) continue;
                    Lag[c] += ds * DesyncRate * 0.03f * (Tension[c] / Math.Max(1f, mean) - 1f);
                    lagMean += Lag[c];
                }
                lagMean /= alive;
                for (int c = 0; c < 4; c++) Lag[c] = Snapped[c] ? 0f : Clamp(Lag[c] - lagMean, -MaxLag, MaxLag);
            }

            // 竖直弹跳：b'' = −ω² b − 2ζω b' + 稳车加速度（往上收得猛，平台就往下"坠"一下）
            float omega = (float)Math.Sqrt(alive * k / Math.Max(100f, Mass));
            float zeta = 0.07f;
            float bAcc = -omega * omega * Bounce - 2f * zeta * omega * BounceVel + WinchAccel;
            BounceVel += bAcc * dt;
            Bounce += BounceVel * dt;
            DeckAccel = WinchAccel - bAcc;
            float dyn = Math.Max(0f, 1f + DeckAccel / G);

            float ropeWeight = RopeKgPerM * RopeLength * G;
            for (int c = 0; c < 4; c++)
            {
                if (Snapped[c]) { Stretch[c] = 2.5f; Load[c] = 0f; continue; }
                Stretch[c] = Tension[c] / k;
                Load[c] = (Tension[c] * dyn + ropeWeight) / RatedLoad;
            }

            // ---- 倾斜 ----
            float px = 0.5f * ((Stretch[0] + Stretch[3]) - (Stretch[1] + Stretch[2])) / (2f * Half); // +x 一侧的两角伸长多 → +x 低
            float pz = 0.5f * ((Stretch[0] + Stretch[1]) - (Stretch[2] + Stretch[3])) / (2f * Half);
            // 不同步累积出来的高低差，和伸长量差一样算成倾斜
            px += 0.5f * ((Lag[0] + Lag[3]) - (Lag[1] + Lag[2])) / (2f * Half);
            pz += 0.5f * ((Lag[0] + Lag[1]) - (Lag[2] + Lag[3])) / (2f * Half);
            TargetTiltX = Clamp(px, -0.6f, 0.6f);
            TargetTiltZ = Clamp(pz, -0.6f, 0.6f);
            for (int c = 0; c < 4; c++)
                if (Snapped[c])
                {
                    // 断了一根：平台往断缆的那一角塌下去
                    TargetTiltX += 0.33f * Math.Sign(CornerX[c]);
                    TargetTiltZ += 0.33f * Math.Sign(CornerZ[c]);
                }
            float omegaT = 1.4f + 2.2f * (float)Math.Sqrt(Math.Min(1f, k / (RopeEA / WorldLayout.SheaveHeight)));
            float zetaT = 0.16f;
            // 起停冲击：加速度突变 × 偏心，把平台往重的一边甩
            float jerk = WinchAccel - prevAccel;
            prevAccel = WinchAccel;
            float kick = jerk * 0.04f;
            tiltVX += kick * cx;
            tiltVZ += kick * cz;
            // 风层：两个方向的低频扰动
            float nx = (float)(Math.Sin(t * 1.3) * 0.6 + Math.Sin(t * 2.9 + 1.7) * 0.4);
            float nz = (float)(Math.Sin(t * 1.1 + 0.4) * 0.6 + Math.Sin(t * 3.3 + 2.1) * 0.4);
            float drive = draft * 1.1f; // 风巷的阵风不均匀地打在护栏和货上 —— 玩法上的力度：偏载的平台在峰值时没绑的货会滑（物理上的横向晃动本身晃不走货，见 HoistSway）
            float axX = -omegaT * omegaT * (TiltX - TargetTiltX) - 2f * zetaT * omegaT * tiltVX + drive * nx;
            float axZ = -omegaT * omegaT * (TiltZ - TargetTiltZ) - 2f * zetaT * omegaT * tiltVZ + drive * nz;
            tiltVX += axX * dt;
            tiltVZ += axZ * dt;
            TiltX += tiltVX * dt;
            TiltZ += tiltVZ * dt;

            // 冲击
            float joltG = Math.Abs(DeckAccel) / G;
            if (joltG > 0.6f) Events.Add(new HoistEvent { Kind = HoistEventKind.Jolt, Amount = joltG });

            // ---- 热量 / 跳闸 / 钢缆 ----
            bool working = Motoring && Math.Abs(WinchSpeed) > 0.05f;
            for (int c = 0; c < 4; c++)
            {
                redCooldown[c] = Math.Max(0f, redCooldown[c] - dt);
                if (Snapped[c]) { Heat[c] = 0f; continue; }
                if (working && Load[c] > YellowLoad)
                    Heat[c] += dt * GearHeat[Math.Abs(Gear)] * (Load[c] - YellowLoad) * HeatRate;
                else
                    Heat[c] = Math.Max(0f, Heat[c] - dt * (0.04f + 0.1f * Math.Max(0f, YellowLoad - Load[c])));
                if (Heat[c] >= 1f)
                {
                    Heat[c] = 1f;
                    DoTrip(c);
                }
                if (Load[c] > RedLoad && redCooldown[c] <= 0f && Power)
                {
                    redCooldown[c] = 1.5f;
                    if (RopeDamage[c] >= 0.66f)
                    {
                        Snapped[c] = true;
                        Events.Add(new HoistEvent { Kind = HoistEventKind.RopeSnapped, Corner = c });
                        tiltVX += 0.5f * Math.Sign(CornerX[c]);
                        tiltVZ += 0.5f * Math.Sign(CornerZ[c]);
                    }
                    else
                    {
                        RopeDamage[c] = Math.Min(1f, RopeDamage[c] + 0.34f);
                        Events.Add(new HoistEvent { Kind = HoistEventKind.RopeDamaged, Corner = c, Amount = RopeDamage[c] });
                    }
                    DoTrip(c);
                }
            }

            // ---- 限位夹 / 终端限位 / 铃 ----
            float depth = Depth;
            if (WinchSpeed > 0.01f)
            {
                if (prevDepth - UpClipDepth > BellDistance && depth - UpClipDepth <= BellDistance) Events.Add(new HoistEvent { Kind = HoistEventKind.Bell, Amount = UpClipDepth });
                if (Motoring && depth <= UpClipDepth)
                {
                    ClipCut = true;
                    Events.Add(new HoistEvent { Kind = HoistEventKind.ClipStop, Amount = UpClipDepth });
                }
                if (depth <= WorldLayout.TopEndStopDepth && !SafetyBraking)
                {
                    SafetyBraking = true;
                    ClipCut = true;
                    Events.Add(new HoistEvent { Kind = HoistEventKind.EndStop, Amount = -1 });
                }
            }
            else if (WinchSpeed < -0.01f)
            {
                if (DownClipDepth - prevDepth > BellDistance && DownClipDepth - depth <= BellDistance) Events.Add(new HoistEvent { Kind = HoistEventKind.Bell, Amount = DownClipDepth });
                if (Motoring && depth >= DownClipDepth)
                {
                    ClipCut = true;
                    Events.Add(new HoistEvent { Kind = HoistEventKind.ClipStop, Amount = DownClipDepth });
                }
                if (depth >= WorldLayout.BottomEndStopDepth && !SafetyBraking)
                {
                    SafetyBraking = true;
                    ClipCut = true;
                    Events.Add(new HoistEvent { Kind = HoistEventKind.EndStop, Amount = 1 });
                }
            }
            if (StopLatched && Math.Abs(WinchSpeed) > 0.01f) SafetyBraking = true;
            prevDepth = depth;
        }

        void DoTrip(int c)
        {
            if (Tripped) return;
            Tripped = true;
            TripCorner = c;
            NeedZero = true;
            Events.Add(new HoistEvent { Kind = HoistEventKind.Trip, Corner = c });
        }

        static float MoveTowards(float v, float target, float maxDelta)
        {
            if (Math.Abs(target - v) <= maxDelta) return target;
            return v + Math.Sign(target - v) * maxDelta;
        }

        static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
        static float Clamp01(float v) => Clamp(v, 0f, 1f);
    }
}
