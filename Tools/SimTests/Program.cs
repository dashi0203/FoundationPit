using System;
using System.Collections.Generic;
using FoundationPit.Sim;
using FoundationPit.Sim.Voxel;

// 规则层测试：dotnet run --project Tools/SimTests
static class Program
{
    static int failed, passed;

    static void Check(bool ok, string name, string detail = "")
    {
        if (ok) passed++;
        else failed++;
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name + (detail.Length > 0 ? "  — " + detail : ""));
    }

    const float Dt = 1f / 60f;

    /// <summary>平台停在 depth，放一台车床到指定格子，返回货物和提升机。</summary>
    static (Hoist, PlatformCargo) Setup(float depth, int latheI, int latheJ)
    {
        var h = new Hoist(depth) { Power = true, UpClipDepth = 0f, DownClipDepth = 149f };
        var cargo = new PlatformCargo();
        if (latheI >= 0) cargo.Place(ItemCatalog.Get("lathe"), latheI, latheJ, 0);
        Settle(h, cargo, 3f);
        return (h, cargo);
    }

    static void Settle(Hoist h, PlatformCargo cargo, float seconds, int gear = 0, float draft = 0f)
    {
        h.SetGear(gear);
        for (float t = 0; t < seconds; t += Dt)
        {
            cargo.MassAndCenter(false, 0, 0, out float m, out float cx, out float cz);
            h.Step(Dt, m, cx, cz, draft, t);
        }
    }

    /// <summary>开着某一挡一直跑，直到跳闸 / 停下 / 超时。返回经过的事件。</summary>
    static List<HoistEvent> Run(Hoist h, PlatformCargo cargo, int gear, float maxSeconds, Func<Hoist, bool> stopWhen = null)
    {
        var all = new List<HoistEvent>();
        h.SetGear(gear);
        float t = 0;
        for (; t < maxSeconds; t += Dt)
        {
            cargo.MassAndCenter(false, 0, 0, out float m, out float cx, out float cz);
            h.Step(Dt, m, cx, cz, 0f, t);
            all.AddRange(h.Events);
            if (stopWhen != null && stopWhen(h)) break;
        }
        return all;
    }

    static bool Has(List<HoistEvent> ev, HoistEventKind k) => ev.Exists(e => e.Kind == k);

    static int Main()
    {
        Console.WriteLine("== 平台倾斜和下沉");
        {
            var (deep, _) = Setup(140f, 4, 2);   // 车床放在 +x 一侧
            var (shallow, _) = Setup(5f, 4, 2);
            Check(deep.TargetTiltX > 0.08f, "深处偏心：往重的一侧（+x）明显倾斜", $"tilt {deep.TargetTiltX:F3}");
            Check(shallow.TargetTiltX > 0f && shallow.TargetTiltX < 0.045f, "浅处同样的偏心：几乎不歪", $"tilt {shallow.TargetTiltX:F3}");

            var (empty, cargo) = Setup(140f, -1, 0);
            float before = empty.Depth;
            cargo.Place(ItemCatalog.Get("lathe"), 2, 2, 0);
            Settle(empty, cargo, 6f);
            Check(empty.Depth - before > 0.3f, "深处装上车床，平台往下沉", $"{empty.Depth - before:F2} m");
            var (e2, c2) = Setup(5f, -1, 0);
            float b2 = e2.Depth;
            c2.Place(ItemCatalog.Get("lathe"), 2, 2, 0);
            Settle(e2, c2, 6f);
            Check(e2.Depth - b2 < 0.1f, "浅处装上车床，几乎不沉", $"{e2.Depth - b2:F2} m");
        }

        Console.WriteLine("== 稳车负荷：越往上越轻，偏心的平台跑不快");
        {
            var (h, cargo) = Setup(140f, 2, 2); // 车床在中间：配重好
            float deepLoad = h.MaxLoad;
            var ev = Run(h, cargo, 3, 120f, x => x.Depth < 1f || x.Tripped);
            Check(!h.Tripped, "车床放在中间：3 挡从 140 m 一路开到顶，不跳闸", $"深处负荷 {deepLoad:F2}，到 {h.Depth:F1} m");
            Check(h.MaxLoad < deepLoad - 0.2f, "到了上面负荷明显变小", $"{h.MaxLoad:F2}");

            var (h2, c2) = Setup(140f, 4, 4); // 车床在左前角（+x、+z）
            var ev2 = Run(h2, c2, 3, 120f, x => x.Depth < 1f || x.Tripped);
            Check(h2.Tripped, "车床偏在一角：3 挡开不上去，中途跳闸", $"在 {h2.Depth:F1} m 跳闸");
            Check(h2.TripCorner == 0, "跳闸的是重的那一角（1 号缆，左前）", $"corner {h2.TripCorner}");

            var (h3, c3) = Setup(140f, 4, 4);
            var ev3 = Run(h3, c3, 1, 600f, x => x.Depth < 1f || x.Tripped);
            Check(h3.Depth < 100f, "同样偏心，1 挡能多走很远", $"到 {h3.Depth:F1} m，{(h3.Tripped ? "跳闸" : "没跳闸")}");

            Check(!h2.TwistStop() || AllCool(h2), "跳闸后热量没降下来不能复位");
            Settle(h2, c2, 40f);
            Check(h2.TwistStop() && !h2.Tripped, "冷却以后拧 STOP 复位");
        }

        Console.WriteLine("== 限位夹、铃、零位保护");
        {
            var (h, cargo) = Setup(40f, -1, 0);
            h.SetDownClip(75f);
            var ev = Run(h, cargo, -3, 120f, x => x.ClipCut && Math.Abs(x.WinchSpeed) < 0.001f);
            Check(Has(ev, HoistEventKind.Bell), "到下行夹前 10 m 敲铃");
            Check(Has(ev, HoistEventKind.ClipStop), "碰到下行夹断电停车");
            float overDown = h.Depth - 75f;
            Check(overDown > 0.5f, "3 挡碰夹子会冲过去", $"冲过 {overDown:F2} m");
            var stay = h.Depth;
            Run(h, cargo, -3, 5f);
            Check(Math.Abs(h.Depth - stay) < 0.6f, "手柄没回 0 挡，再推也不走（零位保护）", $"{h.Depth - stay:F2} m");
            Run(h, cargo, 0, 0.1f);
            Run(h, cargo, -1, 3f);
            Check(Math.Abs(h.Depth - stay) < 0.6f, "回 0 以后，继续往下仍被下行夹挡住");
            Run(h, cargo, 0, 0.1f);
            Run(h, cargo, 1, 4f);
            Check(h.Depth < stay - 0.5f, "往上（离开夹子）可以走", $"{h.Depth:F2}");

            // 上行 vs 下行的刹车距离（满载）
            var (hu, cu) = Setup(100f, -1, 0);
            cu.Place(ItemCatalog.Get("lathe"), 2, 2, 0);
            cu.Place(ItemCatalog.Get("radiator"), 0, 4, 0);
            Settle(hu, cu, 3f);
            hu.SetUpClip(60f);
            Run(hu, cu, 3, 120f, x => x.ClipCut && Math.Abs(x.WinchSpeed) < 0.001f);
            float overUp = 60f - hu.Payout;
            var (hd, cd) = Setup(20f, -1, 0);
            cd.Place(ItemCatalog.Get("lathe"), 2, 2, 0);
            cd.Place(ItemCatalog.Get("radiator"), 0, 4, 0);
            Settle(hd, cd, 3f);
            hd.SetDownClip(60f);
            float payoutAtClip = 0f;
            Run(hd, cd, -3, 120f, x => { if (x.ClipCut && payoutAtClip == 0f) payoutAtClip = x.Payout; return x.ClipCut && Math.Abs(x.WinchSpeed) < 0.001f; });
            float overDown2 = hd.Payout - payoutAtClip;
            float overUp2 = overUp;
            Check(overDown2 > overUp2 + 0.5f, "满载：下行冲得比上行远", $"上行 {overUp2:F2} m，下行 {overDown2:F2} m");
        }

        Console.WriteLine("== 终端限位、安全制动、手轮");
        {
            var (h, cargo) = Setup(30f, -1, 0);
            h.SetUpClip(0f);
            var ev = Run(h, cargo, 3, 60f, x => Math.Abs(x.WinchSpeed) < 0.001f && x.ClipCut);
            Check(Has(ev, HoistEventKind.EndStop), "3 挡冲到顶、上行夹设在 0 m：冲过头撞上终端限位，急停");
            var (h1, c1) = Setup(30f, -1, 0);
            h1.SetUpClip(0f);
            var ev1 = Run(h1, c1, 1, 200f, x => Math.Abs(x.WinchSpeed) < 0.001f && x.ClipCut);
            Check(!Has(ev1, HoistEventKind.EndStop), "1 挡到顶：工作制动平稳停下，不撞终端限位");

            var (hs, cs) = Setup(60f, -1, 0);
            Run(hs, cs, -3, 5f);
            float v = Math.Abs(hs.WinchSpeed);
            hs.PressStop();
            float t0 = 0;
            Run(hs, cs, -3, 3f, x => { t0 += Dt; return Math.Abs(x.WinchSpeed) < 0.001f; });
            Check(v > 2f && t0 < 1f, "拍 STOP：一秒内停住", $"{t0:F2} s");
            Run(hs, cs, -3, 2f);
            Check(Math.Abs(hs.WinchSpeed) < 0.001f, "STOP 拍下以后推手柄也不走");
            hs.TwistStop();
            Run(hs, cs, 0, 0.1f);
            Run(hs, cs, -1, 2f);
            Check(Math.Abs(hs.WinchSpeed) > 0.1f, "拧 STOP 复位、手柄回 0 以后能走");

            var (hj, cj) = Setup(50f, -1, 0);
            float d0 = hj.Depth;
            // 两圈，每帧摇一点（摇得比稳车快，摇柄会被挡住，摇进去多少算多少）
            float cranked = 0f;
            for (int i = 0; i < 2000 && cranked < 2f * Hoist.JogPerTurn - 1e-4f; i++)
            {
                cranked += hj.JogBy(Math.Min(0.01f, 2f * Hoist.JogPerTurn - cranked));
                Settle(hj, cj, Dt);
            }
            Settle(hj, cj, 4f);
            Check(Math.Abs((d0 - hj.Depth) - 1f) < 0.05f, "手轮往上摇两圈 = 上升 1 m", $"{d0 - hj.Depth:F2} m");
            Check(Math.Abs(hj.JogBy(1f) - Hoist.JogLead) < 1e-4f && Math.Abs(hj.JogBy(0.1f)) < 1e-4f, "手轮最多领先平台 1/4 圈，再摇摇不动");
            Settle(hj, cj, 3f);
            hj.SetGear(1);
            Check(hj.JogBy(0.1f) == 0f, "手柄不在 0 挡时手轮锁死");
            hj.SetGear(0);
            Settle(hj, cj, 4f);
            hj.PressStop();
            Check(hj.JogBy(-0.1f) == 0f, "拍下 STOP 以后手轮锁死");
            var vib = new Hoist(50f);
            float vmax0 = 0f, vmax3 = 0f;
            for (float t = 0; t < 2f; t += 0.002f) { vib.RunningVibration(t, out _, out float ay0, out _); vmax0 = Math.Max(vmax0, Math.Abs(ay0)); }
            vib.WinchSpeed = 3f;
            for (float t = 0; t < 2f; t += 0.002f) { vib.RunningVibration(t, out _, out float ay3, out _); vmax3 = Math.Max(vmax3, Math.Abs(ay3)); }
            Check(vmax0 == 0f && vmax3 > 1.0f && vmax3 < 2.0f, "开车振动：停着为 0，3 挡约 0.15 g", $"{vmax3 / Hoist.G:F2} g");
            var kh = new Hoist(50f) { Power = true, KnockStrength = 1f };
            var kc = new PlatformCargo();
            int knocks = 0;
            kh.SetGear(3);
            for (float t = 0; t < 10f; t += Dt)
            {
                kc.MassAndCenter(false, 0, 0, out float m, out float cx, out float cz);
                kh.Step(Dt, m, cx, cz, 0f, t);
                foreach (var e in kh.Events) if (e.Kind == HoistEventKind.Knock) knocks++;
            }
            Check(knocks > 10, "咯噔：开 3 挡每走一米左右顿一下", $"{knocks} 下 / 10 s");
            // 稳车不同步：车床偏在 +x 一边，开 2 挡上 40 m → +x 那两角越来越低，平台越开越歪；均衡的货不歪
            float DesyncTilt(int latheI)
            {
                var dh = new Hoist(100f) { Power = true, DesyncRate = 1f, UpClipDepth = 0f };
                var dc = new PlatformCargo();
                dc.Place(ItemCatalog.Get("lathe"), latheI, 2, 0);
                Settle(dh, dc, 3f);
                float tilt0 = dh.TiltX;
                dh.SetGear(2);
                for (float t = 0; t < 30f; t += Dt)
                {
                    dc.MassAndCenter(false, 0, 0, out float m, out float cx, out float cz);
                    dh.Step(Dt, m, cx, cz, 0f, t);
                }
                return dh.TiltX - tilt0;
            }
            float driftOff = DesyncTilt(4), driftMid = DesyncTilt(2);
            Check(driftOff > 0.05f && Math.Abs(driftMid) < driftOff * 0.4f, "稳车不同步：偏载的平台越开越歪（往重的一边），货居中时基本不歪",
                $"偏载 +{driftOff:F3}，居中 {driftMid:F3}");
            var light = new Hoist(50f) { Mass = 600f };
            var heavy = new Hoist(50f) { Mass = 1400f };
            Check(heavy.JogSpeedNow < light.JogSpeedNow * 0.7f, "越重手轮跟得越慢", $"{light.JogSpeedNow:F2} / {heavy.JogSpeedNow:F2} m/s");
        }

        Console.WriteLine("== 冲击和钢缆");
        {
            var (h, cargo) = Setup(140f, 4, 4);
            cargo.Place(ItemCatalog.Get("lathe"), 4, 2, 0);
            Settle(h, cargo, 3f);
            Run(h, cargo, -3, 4f);
            h.PressStop();
            var ev = Run(h, cargo, 0, 3f);
            Check(Has(ev, HoistEventKind.Jolt), "高速急停：平台猛地一顿（冲击事件）");
        }

        Console.WriteLine("== 货物：滑、挡、绑、掉、倒");
        {
            var c = new PlatformCargo();
            var spool = c.Place(ItemCatalog.Get("cable_spool"), 1, 2, 0);
            var crate = c.Place(ItemCatalog.Get("crate"), 1, 3, 0);
            c.ToggleStrap(crate.Uid);
            for (int i = 0; i < 240; i++) c.Step(Dt, 0.36f, 0f, 1f);
            Check(spool.I == 5, "铜缆盘（μ 0.3）在 0.36 的坡上一路滑到护栏", $"I = {spool.I}");
            Check(crate.I == 1, "绑了带子的箱子不动", $"I = {crate.I}");

            var c2 = new PlatformCargo { GateOpen = true };
            var box = c2.Place(ItemCatalog.Get("med_box"), 2, 3, 0);
            bool fell = false;
            for (int i = 0; i < 240 && !fell; i++)
            {
                c2.Step(Dt, 0f, 0.4f, 1f);
                foreach (var e in c2.Events) if (e.Kind == CargoEventKind.FellOff) fell = true;
            }
            Check(fell, "护栏门开着，往前滑的药箱从门洞掉下去");
            var c3 = new PlatformCargo();
            var box3 = c3.Place(ItemCatalog.Get("med_box"), 2, 3, 0);
            for (int i = 0; i < 240; i++) c3.Step(Dt, 0f, 0.4f, 1f);
            Check(c3.Items.Count == 1 && box3.J == 5, "护栏门关着，停在门边");

            var c4 = new PlatformCargo();
            var bed = c4.Place(ItemCatalog.Get("child_bed"), 2, 2, 0); // 2 × 1 格，高 0.8：沿 z 底边只有 0.5 m
            for (int i = 0; i < 30; i++) c4.Step(Dt, 0f, 0.7f, 1f);
            Check(bed.Toppled, "儿童床（底 0.5、高 0.8）在 0.7 的陡坡上倒下", $"toppled {bed.Toppled}, J {bed.J}, D {bed.D}");

            var c5 = new PlatformCargo();
            var inst = c5.Place(ItemCatalog.Get("instrument"), 1, 1, 0);
            c5.Jolt(1.4f);
            Check(inst.Damage > 0.2f, "易碎仪器经不起 1.4 g 的冲击", $"damage {inst.Damage:F2}");

            var c6 = new PlatformCargo();
            Check(!c6.CanPlace(ItemCatalog.Get("crate"), 0, 2, 0) && !c6.CanPlace(ItemCatalog.Get("crate"), 0, 3, 0) && c6.CanPlace(ItemCatalog.Get("crate"), 2, 0, 0),
                "控制台占 −X 边中间两格，后边中间空出来了");
            Check(c6.CanPlace(ItemCatalog.Get("lathe"), 0, 0, 0) && !c6.CanPlace(ItemCatalog.Get("lathe"), 5, 0, 0), "车床（2 × 1）不能伸出平台");
            Check(c6.CanPlace(ItemCatalog.Get("lathe"), 5, 0, 1), "转 90° 以后（1 × 2）可以放在边上");
        }

        Console.WriteLine("== 环境");
        {
            Check(Math.Abs(PitEnvironment.GasDepthAt(2f) - 239f) < 0.01f && Math.Abs(PitEnvironment.GasDepthAt(14f) - 120f) < 0.01f, "毒气：凌晨 2 点退到 239 m，下午 2 点涨到 120 m（256 m 的坑，按原来的比例）");
            Check(PitEnvironment.IceFallAt(12f) == 0f && PitEnvironment.IceFallAt(8f) > 0.8f, "落冰只在早上回暖时");
            var env = new PitEnvironment { Hour = 3f };
            float night = env.DraftAt(50f);
            env.Hour = 15f;
            Check(env.DraftAt(50f) > night + 0.5f && env.DraftAt(63f) > 0.9f && env.DraftAt(30f) == 0f && env.DraftAt(90f) == 0f,
                "风层：两条风巷（50、63 m），下午比凌晨强，巷口上下以外没有");
            var eco = new Economy();
            Check(eco.Deliver(ItemCatalog.Get("instrument"), 0.5f, true) == 20, "损坏一半的仪器卖一半价");
        }

        Console.WriteLine("== 体素");
        {
            // Dual Contouring：一个盒子（棱角要是尖的），一个两块的台阶（交点落在分界面上，法线 = 分界面法线）
            var box = new BoxField();
            var bm = DualContour.Mesh(box, new V3(0, 0, 0), 16, 0.5f);
            Check(bm != null && WindingOutward(bm, new V3(4.1f, 4.2f, 4.15f)), "DC 盒子：三角形绕向朝外（Unity 正面）");
            bool corners = true;
            for (int k = 0; k < 8; k++)
            {
                var cp = new V3(4.1f + ((k & 1) != 0 ? 0.65f : -0.65f), 4.2f + ((k & 2) != 0 ? 0.65f : -0.65f), 4.15f + ((k & 4) != 0 ? 0.65f : -0.65f));
                float best = 9f;
                foreach (var v in bm.P) best = Math.Min(best, (float)Math.Sqrt((v.X - cp.X) * (v.X - cp.X) + (v.Y - cp.Y) * (v.Y - cp.Y) + (v.Z - cp.Z) * (v.Z - cp.Z)));
                if (best > 0.06f) corners = false;
            }
            Check(corners, "DC 盒子：8 个角上都有顶点（锐角保留）");
            var step = new StepField();
            var smesh = DualContour.Mesh(step, new V3(0, 0, 0), 16, 0.5f);
            bool edge = false;
            foreach (var v in smesh.P) if (Math.Abs(v.X - 4.03f) < 0.05f && Math.Abs(v.Y - 3.1f) < 0.05f) edge = true;
            Check(edge, "DC 分块台阶：台阶的棱落在分界面上");

            var pit = new PitVoxels();
            Check(pit.MaterialAt(0f, -38.5f, 33f) == VoxelMat.Air, "B1 的隧道挖开了");
            Check(pit.MaterialAt(0f, -38.5f, 26f) == VoxelMat.Air, "提升线上是空的");
            bool clear = true, beam = false;
            for (float d = 2f; d < 148f; d += 0.5f)
                if (pit.MaterialAt(0f, -d, 29.7f) != VoxelMat.Air && pit.MaterialAt(0f, -d, 29.7f) != VoxelMat.Concrete) clear = false;
            Check(clear, "平台通道：岩块和冰都不伸到净空面（z = 29.9）前面");
            bool iced = true;
            foreach (float px in new[] { 0f, 4f, -6f })
            {
                var first = VoxelMat.Air;
                for (float pz = 26f; pz < 36f && first == VoxelMat.Air; pz += 0.1f) first = pit.MaterialAt(px, -20f, pz);
                if (first != VoxelMat.Ice) iced = false;
            }
            Check(iced, "提升线这一段 20 m 处也被冰盖着（从坑里往北壁看，先碰到的是冰，不单独露出岩石）");
            for (int k = 0; k < 40 && !beam; k++)
            {
                double a = k * Math.PI * 2 / 40;
                for (float r = 27f; r < 36f; r += 0.25f)
                    if (pit.MaterialAt((float)(Math.Cos(a) * r), -104f, (float)(Math.Sin(a) * r)) == VoxelMat.Concrete) { beam = true; break; }
            }
            Check(beam, "104 m 的圈梁在坑壁上露出来（至少一处）");
            Check(pit.MaterialAt(0f, -40.25f, 33f) == VoxelMat.Concrete, "隧道地面是混凝土，高度正好在 B1（40 m）");
            Check(pit.MaterialAt(-34.5f, -60f, 0f) != VoxelMat.Air && pit.MaterialAt(-25f, -60f, 0f) == VoxelMat.Air, "西边坑壁在半径 30 m 左右（岩块 ±1.5 m）");
            Check(pit.MaterialAt(-25f, -100f, 0f) == VoxelMat.Air && pit.MaterialAt(-0.5f, -100f, 26f) == VoxelMat.Air, "深处的坑里和提升线上没有冰");
            Check(pit.MaterialAt(-31.5f, -20f, 0f) == VoxelMat.Ice && pit.MaterialAt(0.5f, -25f, -31.5f) == VoxelMat.Ice, "上面 40 m 整片是冰（20、25 m 处西壁、南壁）");
            int need = 0, tris = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int cx = 0; cx < PitVoxels.ChunkCountX; cx++)
                for (int cy = 0; cy < PitVoxels.ChunkCountY; cy++)
                    for (int cz = 0; cz < PitVoxels.ChunkCountZ; cz++)
                    {
                        if (!pit.ChunkNeeded(cx, cy, cz)) continue;
                        need++;
                        var cm = pit.BuildChunk(cx, cy, cz);
                        if (cm != null) tris += cm.TriangleCount;
                    }
            Check(tris > 1000, $"整个坑：{need} 个区块，{tris} 个三角，用时 {sw.ElapsedMilliseconds} ms");
            Check(tris < 2600000, "三角面数在可接受范围内（256 m 的坑）");
            CheckNormals(pit);
        }

        Console.WriteLine("== 厚雪");
        {
            var snow = new SnowField((x, z) => 0f, (x, z) => x * x + z * z > 900f, (x, z) => (float)Math.Sqrt(x * x + z * z) - 30f);
            snow.AddClear(60f, 55f, 5f, 5f, 0f, 2f, 0.15f);
            float sum = 0f; int cnt = 0;
            for (float x = 40f; x < 120f; x += 3.1f) for (float z = -80f; z < -10f; z += 2.9f) { sum += snow.DepthAt(x, z); cnt++; }
            float avg = sum / cnt;
            Check(avg > 0.5f && avg < 0.8f, $"雪平均厚 0.5–0.8 m", $"{avg:F2} m");
            Check(snow.DepthAt(60f, 55f) < 0.2f && snow.DepthAt(31f, 0f) < 0.3f, "房子周围踩实了，坑沿变薄",
                $"{snow.DepthAt(60f, 55f):F2} / {snow.DepthAt(31f, 0f):F2}");
            float before = snow.DepthAt(80.1f, -40.1f);
            snow.Stamp(80.1f, -40.1f, 0.32f, SnowField.Packed);
            float after = snow.DepthAt(80.1f, -40.1f);
            float rim = snow.DepthAt(80.1f + 0.45f, -40.1f);
            Check(after < SnowField.Packed + 0.1f && rim >= snow.BaseDepth(80.1f + 0.45f, -40.1f) - 0.01f, "踩一脚：中间压到底，旁边挤出一点雪埂", $"{before:F2} → {after:F2}，旁边 {rim:F2}");
            // 块边上的格点相邻块共享：踩在块的交界上，两边读出来一样
            float bx = SnowField.Origin + 20 * SnowField.TileSize, bz = SnowField.Origin + 7 * SnowField.TileSize;
            snow.Stamp(bx, bz, 0.4f, SnowField.Packed);
            float a1 = snow.DepthAtVertex(20, 7, 0, 0), a2 = snow.DepthAtVertex(19, 7, SnowField.TileCells, 0), a3 = snow.DepthAtVertex(19, 6, SnowField.TileCells, SnowField.TileCells);
            Check(Math.Abs(a1 - a2) < 1e-5f && Math.Abs(a1 - a3) < 1e-5f, "块交界上的格点：相邻块读出来一样（雪面不裂缝）");
            for (int k = 0; k < 600; k++) snow.Refill(0.5f, 0.004f);
            Check(Math.Abs(snow.DepthAt(80.1f, -40.1f) - before) < 0.02f, "暴风雪 5 分钟把脚印填平");
            Check(SnowField.WalkFactor(0.05f) > 0.97f && SnowField.WalkFactor(0.6f) < 0.55f && SnowField.WalkFactor(0.6f) > 0.45f, "雪齐膝（0.6 m）走路慢一半，踩实的沟里不慢");
        }

        Console.WriteLine("== 攀冰");
        {
            float zNight = Climber.ZeroLineDepth(4f), zDay = Climber.ZeroLineDepth(16f);
            Check(Math.Abs(zNight - 60f) < 0.01f && Math.Abs(zDay - 30f) < 0.01f, "0 °C 线：凌晨 4 点 60 m，下午 4 点 30 m");
            Check(Climber.Classify(VoxelMat.Ice, 10f, 45f) == IceKind.Brittle && Climber.Classify(VoxelMat.Ice, 30f, 45f) == IceKind.Good
                  && Climber.Classify(VoxelMat.Ice, 43f, 45f) == IceKind.Rotten && Climber.Classify(VoxelMat.Rock, 30f, 45f) == IceKind.Rock,
                "冰的状态：上面硬脆、中间好冰、0 °C 线附近腐冰；岩石弹开");
            var c = new Climber();
            var p0 = new V3(0, 0, 0); var n0 = new V3(0, 0, -1);
            Check(c.Strike(0, p0, n0, IceKind.Good) == StrikeResult.Planted, "好冰：一下就插住");
            int hits = 0; StrikeResult r;
            do { r = c.Strike(1, new V3(0.5f, 0, 0), n0, IceKind.Brittle); hits++; } while (r == StrikeResult.Chipped && hits < 6);
            Check(r == StrikeResult.Planted && hits >= 2 && hits <= 3, "硬脆冰：要打 2–3 下才稳", $"{hits} 下");
            Check(c.Strike(1, new V3(0.5f, 0, 0), n0, IceKind.Rock) == StrikeResult.Bounced && !c.Axes[1].Planted, "岩石：弹开，插不住");
            // 体力：两镐 + 脚踩住掉得慢，一只镐快；背得越重体力条越短、掉得越快
            var a = new Climber(); a.Strike(0, p0, n0, IceKind.Good); a.Strike(1, p0, n0, IceKind.Good); a.FeetSet = true;
            float s0 = a.Stamina; for (int i = 0; i < 100; i++) a.Step(0.1f, true, false);
            float twoAxes = s0 - a.Stamina;
            var b1 = new Climber(); b1.Strike(0, p0, n0, IceKind.Good); b1.FeetSet = true;
            float s1 = b1.Stamina; for (int i = 0; i < 100; i++) b1.Step(0.1f, true, false);
            float oneAxe = s1 - b1.Stamina;
            Check(oneAxe > twoAxes * 3f, "体力：只挂一只镐比两只 + 脚踩住掉得快得多", $"10 s：两只 {twoAxes:F0}，一只 {oneAxe:F0}");
            var heavy = new Climber { CarriedKg = 30f };
            Check(heavy.StaminaMax < 70f && heavy.StaminaMax > 60f, "背 30 kg：体力条短了三成多（PEAK 式）", $"{heavy.StaminaMax:F0}");
            // 腐冰：挂着慢慢滑出，背得重滑得快
            var rot = new Climber(); rot.Strike(0, p0, n0, IceKind.Rotten); rot.Strike(1, p0, n0, IceKind.Good);
            float tRip = 0f; while (rot.Axes[0].Planted && tRip < 60f) { rot.Step(0.05f, true, false); tRip += 0.05f; }
            var rotH = new Climber { CarriedKg = 30f }; rotH.Strike(0, p0, n0, IceKind.Rotten); rotH.Strike(1, p0, n0, IceKind.Good);
            float tRipH = 0f; while (rotH.Axes[0].Planted && tRipH < 60f) { rotH.Step(0.05f, true, false); tRipH += 0.05f; }
            Check(tRip > 2.5f && tRip < 8f && tRipH < tRip * 0.7f, "腐冰：几秒就滑出来，背得重滑得更快", $"空手 {tRip:F1} s，背 30 kg {tRipH:F1} s");
            // 体力耗尽：两只都脱手
            var ex = new Climber(); ex.Strike(0, p0, n0, IceKind.Good); ex.Stamina = 0.5f;
            var ev = Climber.Event.None; for (int i = 0; i < 20 && ev == Climber.Event.None; i++) ev = ex.Step(0.1f, true, false);
            Check(ev == Climber.Event.Exhausted && ex.PlantedCount == 0, "体力掉光：两只镐都脱手");
            var lunge = new Climber(); lunge.Strike(0, p0, n0, IceKind.Good);
            bool one = lunge.TryLunge();
            lunge.Strike(1, p0, n0, IceKind.Good); lunge.Strike(0, p0, n0, IceKind.Good);
            float before = lunge.Stamina;
            Check(!one && lunge.TryLunge() && lunge.PlantedCount == 0 && before - lunge.Stamina >= Climber.LungeCost - 0.01f, "跳起插镐：要两只镐都插着，跳的时候拔出来，花一大截体力");
            var rest = new Climber { Stamina = 10f }; for (int i = 0; i < 30; i++) rest.Step(0.1f, false, true);
            Check(rest.Stamina > 60f, "站在台子上体力回得快", $"3 s 回到 {rest.Stamina:F0}");
        }

        Console.WriteLine("== 背包和翻译表");
        InventoryTests.Run((ok, name, detail) => Check(ok, name, detail));
        Console.WriteLine("== 风和横向晃动");
        SwayTests.Run((ok, name, detail) => Check(ok, name, detail));

        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static bool AllCool(Hoist h)
    {
        for (int c = 0; c < 4; c++) if (h.Heat[c] > 0.7f) return false;
        return true;
    }

    sealed class BoxField : IPieceField
    {
        public float Value(float x, float y, float z, out long piece) { piece = 0; return ValueIn(x, y, z, 0); }
        public float ValueIn(float x, float y, float z, long piece)
        {
            float qx = Math.Abs(x - 4.1f) - 0.65f, qy = Math.Abs(y - 4.2f) - 0.65f, qz = Math.Abs(z - 4.15f) - 0.65f;
            float ox = Math.Max(qx, 0f), oy = Math.Max(qy, 0f), oz = Math.Max(qz, 0f);
            return -((float)Math.Sqrt(ox * ox + oy * oy + oz * oz) + Math.Min(Math.Max(qx, Math.Max(qy, qz)), 0f));
        }
        public V3 SeamNormal(long a, long b) => new V3(0, 1, 0);
    }

    /// <summary>x &lt; 4.03 的一块地面高 2.2 m，另一块 3.1 m：两块之间是跳变。</summary>
    sealed class StepField : IPieceField
    {
        public float Value(float x, float y, float z, out long piece) { piece = x < 4.03f ? 1 : 2; return ValueIn(x, y, z, piece); }
        public float ValueIn(float x, float y, float z, long piece) => (piece == 1 ? 2.2f : 3.1f) - y;
        public V3 SeamNormal(long a, long b) => new V3(1, 0, 0);
    }

    static bool WindingOutward(SurfaceMesh m, V3 c)
    {
        for (int i = 0; i < m.T.Count; i += 3)
        {
            var a = m.P[m.T[i]]; var b = m.P[m.T[i + 1]]; var d = m.P[m.T[i + 2]];
            float ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z, vx = d.X - a.X, vy = d.Y - a.Y, vz = d.Z - a.Z;
            float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            float gx = (a.X + b.X + d.X) / 3f - c.X, gy = (a.Y + b.Y + d.Y) / 3f - c.Y, gz = (a.Z + b.Z + d.Z) / 3f - c.Z;
            if (nx * gx + ny * gy + nz * gz <= 0f) return false;
        }
        return true;
    }

    static void CheckNormals(PitVoxels pit)
    {
        // 抽几个区块看绕向和法线一致（岩石是平面着色，冰是平滑法线，允许和面法线差得多一点）
        int bad = 0, total = 0;
        foreach (var (cx, cy, cz) in new[] { (4, 10, 1), (11, 12, 7), (2, 15, 6), (6, 19, 1) })
        {
            var m = pit.BuildChunk(cx, cy, cz);
            if (m == null) continue;
            foreach (var tris in m.Triangles)
                for (int i = 0; i < tris.Count; i += 3)
                {
                    var a = m.Positions[tris[i]]; var b = m.Positions[tris[i + 1]]; var c = m.Positions[tris[i + 2]];
                    float ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z, vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
                    float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
                    var n = m.Normals[tris[i]];
                    total++;
                    if (nx * n.X + ny * n.Y + nz * n.Z < 0f) bad++;
                }
        }
        Check(total > 0 && bad <= total / 50, $"坑的网格：绕向和法线基本一致（{bad} / {total} 个反的）");
    }

    static bool NormalsMatch(VoxelMesh m)
    {
        foreach (var tris in m.Triangles)
            for (int i = 0; i < tris.Count; i += 3)
            {
                var a = m.Positions[tris[i]]; var b = m.Positions[tris[i + 1]]; var c = m.Positions[tris[i + 2]];
                float ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z, vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
                float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
                var n = m.Normals[tris[i]];
                if (nx * n.X + ny * n.Y + nz * n.Z <= 0f) return false;
            }
        return true;
    }
}
