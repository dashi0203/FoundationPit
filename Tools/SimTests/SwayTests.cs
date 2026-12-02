using System;
using FoundationPit.Sim;

// 坑里的风和平台横向晃动
static class SwayTests
{
    const float Dt = 1f / 120f;

    /// <summary>平台停在 depth（不动稳车），给定风，跑 seconds 秒，返回最大偏移和撞击次数。</summary>
    static (float maxAbs, float maxZ, int bumps, HoistSway sway) Park(float depth, bool guided, float surface, float draft, float seconds)
    {
        var h = new Hoist(depth) { Power = true };
        var cargo = new PlatformCargo();
        var sway = new HoistSway { Guided = guided };
        var wind = new PitWind { SurfaceSpeed = surface, Seed = 7 };
        float maxAbs = 0f, maxZ = -9f;
        int bumps = 0;
        for (float t = 0; t < seconds; t += Dt)
        {
            cargo.MassAndCenter(false, 0, 0, out float m, out float cx, out float cz);
            h.Step(Dt, m, cx, cz, 0f, t);
            wind.At(h.Depth, t, draft, out float wx, out float wz);
            HoistSway.WindArea(cargo, out float ax, out float az);
            sway.Step(Dt, h.Depth, h.RopeLength, h.Mass, wx, wz, ax, az);
            foreach (var e in sway.Events) if (e.Kind != SwayEventKind.Snag) bumps++;
            maxAbs = Math.Max(maxAbs, (float)Math.Sqrt(sway.X * sway.X + sway.Z * sway.Z));
            maxZ = Math.Max(maxZ, sway.Z);
        }
        return (maxAbs, maxZ, bumps, sway);
    }

    /// <summary>下午停在 depth 120 s（车床绑着偏在 +x 一边，铜缆盘 / 仪器 / 周转箱没绑），倾斜扰动 + 横向晃动都算，数滑了几格。</summary>
    static int SlidesParked(float depth)
    {
        var h = new Hoist(depth) { Power = true };
        var c = new PlatformCargo();
        c.Place(ItemCatalog.Get("lathe"), 4, 2, 0).Strapped = true;
        c.Place(ItemCatalog.Get("cable_spool"), 2, 3, 0);
        c.Place(ItemCatalog.Get("instrument"), 2, 4, 0);
        c.Place(ItemCatalog.Get("crate"), 1, 3, 0);
        var sway = new HoistSway();
        var wind = new PitWind { SurfaceSpeed = 14f, Seed = 7 };
        var env = new PitEnvironment { Hour = 15f };
        int slides = 0;
        for (float t = 0; t < 120f; t += Dt)
        {
            c.MassAndCenter(false, 0, 0, out float m, out float cx, out float cz);
            h.Step(Dt, m, cx, cz, env.DraftAt(h.Depth), t);
            wind.At(h.Depth, t, env.DraftStrength, out float wx, out float wz);
            HoistSway.WindArea(c, out float ax, out float az);
            sway.Step(Dt, h.Depth, h.RopeLength, h.Mass, wx, wz, ax, az);
            sway.EffectiveSlope(h.TiltX, h.TiltZ, out float sx, out float sz);
            c.Step(Dt, sx, sz, 1f + h.DeckAccel / Hoist.G);
            foreach (var e in c.Events) if (e.Kind == CargoEventKind.Slid) slides++;
        }
        return slides;
    }

    public static void Run(Action<bool, string, string> check)
    {
        check(PitWind.CavityFactor(0f) == 1f && PitWind.CavityFactor(15f) < 0.5f && PitWind.CavityFactor(100f) < 0.15f,
            "风：坑口最大，往下衰减很快", $"15 m {PitWind.CavityFactor(15f):F2}  100 m {PitWind.CavityFactor(100f):F2}");

        var w = new PitWind { SurfaceSpeed = 12f };
        w.At(50f, 10f, 1f, out float jx, out float jz);
        w.At(50f, 10f, 0f, out float cx0, out float cz0);
        w.At(85f, 10f, 1f, out float ox, out float oz);
        check(jz < cz0 - 1f && Math.Abs(ox) + Math.Abs(oz) < Math.Abs(jx) + Math.Abs(jz),
            "风：风层是风巷吹出来的风，越暖越强，背离坑壁吹", $"50 m 暖 ({jx:F1},{jz:F1})  冷 ({cx0:F1},{cz0:F1})  85 m ({ox:F1},{oz:F1})");

        float kTop = HoistSway.GuideStiffness(0f, 25000f), kMid = HoistSway.GuideStiffness(WorldLayout.PitDepth * 0.5f, 25000f), kBottom = HoistSway.GuideStiffness(WorldLayout.PitDepth - 5f, 25000f);
        check(kTop > kMid * 1.1f && kBottom > kMid * 1.5f, "稳绳：两端硬、中间软", $"{kTop:F0} / {kMid:F0} / {kBottom:F0} N/m");

        var empty = new PlatformCargo();
        HoistSway.WindArea(empty, out _, out float a0);
        empty.Place(ItemCatalog.Get("lathe"), 2, 4, 0);
        HoistSway.WindArea(empty, out _, out float a1);
        check(a1 > a0 + 0.3f, "迎风面积：高的货挡风", $"{a0:F2} → {a1:F2} m²");

        var near = Park(5f, true, 14f, 1f, 60f);
        var band = Park(50f, true, 14f, 1f, 60f);
        var deep = Park(100f, true, 14f, 1f, 60f);
        check(near.maxAbs < 0.25f, "有稳绳：坑口稳绳硬、又贴着墙，暴风雪里也只晃一点", $"{near.maxAbs:F2} m");
        check(band.maxAbs > near.maxAbs * 2f && band.maxAbs > 0.4f, "有稳绳：中段风巷那一段晃得最厉害", $"{band.maxAbs:F2} m");
        check(deep.maxAbs < 0.05f, "有稳绳：风巷以下几乎不晃", $"{deep.maxAbs:F3} m");
        var bandCold = Park(50f, true, 14f, 0f, 60f);
        check(band.maxAbs > bandCold.maxAbs * 3f, "有稳绳：风巷只在暖的时候吹", $"{bandCold.maxAbs:F3} → {band.maxAbs:F3} m");
        var free = Park(5f, false, 14f, 0f, 60f);
        check(free.maxAbs > near.maxAbs * 3f, "没有稳绳：同样的风晃得多得多", $"{free.maxAbs:F2} m，撞 {free.bumps} 次");

        int offVent = SlidesParked(30f), atVent = SlidesParked(50f);
        check(offVent == 0 && atVent > 0, "风巷前停着、车床偏在一边：没绑的货会滑；风巷外不滑", $"30 m {offVent} 格，50 m {atVent} 格");

        // 护栏耐久
        var mid = new RailPart { Kind = RailPartKind.Mid };
        check(!RailRules.Impact(mid, 25f * 1.2f, 0) && mid.Health == 1f, "护栏：周转箱撞一下不伤", "");
        check(RailRules.Impact(mid, 320f * 0.8f * 1.2f, 0), "护栏：车床撞上去，旧护栏的中横杆一下就断", "");
        var midL1 = new RailPart { Kind = RailPartKind.Mid };
        check(!RailRules.Impact(midL1, 320f * 0.8f * 1.2f, 1) && midL1.Health > 0.5f, "护栏：加固过的扛得住", $"{midL1.Health:F2}");
        var toe = new RailPart { Kind = RailPartKind.Toe };
        int hits = 0;
        while (!toe.Broken && hits < 50) { RailRules.Impact(toe, 60f, 0); hits++; }
        check(toe.Broken && hits > 2, "护栏：一下一下磕也会断", $"{hits} 下");
        var top = new RailPart { Kind = RailPartKind.Top };
        bool brokeLight = false, brokeHeavy = false;
        for (int i = 0; i < 600; i++) brokeLight |= RailRules.Load(top, 500f, 1f / 120f, 0);
        var top2 = new RailPart { Kind = RailPartKind.Top };
        for (int i = 0; i < 600; i++) brokeHeavy |= RailRules.Load(top2, 1500f, 1f / 120f, 0);
        check(!brokeLight && brokeHeavy, "护栏：压着不超过屈服力不坏，压到两倍 5 s 内断", "");

        // 导向套粘滑：风小不动，风大一顿一顿地动
        var still = new HoistSway { SleeveFriction = 300f };
        for (int i = 0; i < 240; i++) still.Step(Dt, 50f, 72f, 1000f, 0f, 5f, 3f, 3f);     // 5 m/s：约 60 N
        var jerk = new HoistSway { SleeveFriction = 300f };
        int stops = 0; bool was = true;
        for (int i = 0; i < 1200; i++)
        {
            float gust = 14f + 6f * (float)Math.Sin(i * Dt * 2.0);                           // 14 ± 6 m/s：约 450–1000 N
            jerk.Step(Dt, 50f, 72f, 1000f, 0f, gust, 3f, 3f);
            if (jerk.Stuck && !was) stops++;
            was = jerk.Stuck;
        }
        check(still.X == 0f && still.Z == 0f && jerk.Z > 0.05f && stops >= 2, "导向套粘滑：风小卡着不动，风大一顿一顿地动", $"停了 {stops} 次，偏 {jerk.Z:F2} m");

        var s = new HoistSway { CargoAX = 0.981f * 2f };
        s.EffectiveSlope(0f, 0f, out float sx, out _);
        check(Math.Abs(sx + 0.2f) < 1e-4f, "等效坡度：平台往 +x 加速，货觉得被往 −x 推", $"{sx:F3}");
    }
}
