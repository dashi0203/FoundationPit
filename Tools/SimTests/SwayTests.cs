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

    public static void Run(Action<bool, string, string> check)
    {
        check(PitWind.CavityFactor(0f) == 1f && PitWind.CavityFactor(15f) < 0.5f && PitWind.CavityFactor(100f) < 0.15f,
            "风：坑口最大，往下衰减很快", $"15 m {PitWind.CavityFactor(15f):F2}  100 m {PitWind.CavityFactor(100f):F2}");

        var w = new PitWind { SurfaceSpeed = 12f };
        w.At(93f, 10f, 1f, out float jx, out float jz);
        w.At(93f, 10f, 0f, out float cx0, out float cz0);
        w.At(60f, 10f, 1f, out float ox, out float oz);
        check(jz < cz0 - 1f && Math.Abs(ox) + Math.Abs(oz) < Math.Abs(jx) + Math.Abs(jz),
            "风：风层是隧道吹出来的风，越暖越强，背离坑壁吹", $"93 m 暖 ({jx:F1},{jz:F1})  冷 ({cx0:F1},{cz0:F1})  60 m ({ox:F1},{oz:F1})");

        float kTop = HoistSway.GuideStiffness(0f, 25000f), kMid = HoistSway.GuideStiffness(63f, 25000f), kBottom = HoistSway.GuideStiffness(145f, 25000f);
        check(kTop > kMid * 1.1f && kBottom > kMid * 1.5f, "稳绳：两端硬、中间软", $"{kTop:F0} / {kMid:F0} / {kBottom:F0} N/m");

        var empty = new PlatformCargo();
        HoistSway.WindArea(empty, out _, out float a0);
        empty.Place(ItemCatalog.Get("lathe"), 0, 3, 0);
        HoistSway.WindArea(empty, out _, out float a1);
        check(a1 > a0 + 0.3f, "迎风面积：高的货挡风", $"{a0:F2} → {a1:F2} m²");

        var top = Park(0f, true, 12f, 0f, 60f);
        check(top.maxZ <= HoistSway.LandingGap + 1e-4f && top.bumps > 0, "有稳绳：暴风雪里停在顶站，一下一下撞停靠平台", $"撞 {top.bumps} 次");
        var near = Park(5f, true, 12f, 0f, 60f);
        check(near.maxAbs > 0.1f && near.maxAbs < 0.8f, "有稳绳：坑口下面晃几十厘米", $"{near.maxAbs:F2} m");
        var deep = Park(60f, true, 12f, 0f, 60f);
        check(deep.maxAbs < 0.05f, "有稳绳：60 m 以下几乎不晃", $"{deep.maxAbs:F3} m");
        var free = Park(5f, false, 12f, 0f, 60f);
        check(free.maxZ >= HoistSway.WallGap - 1e-4f && free.bumps > 0, "没有稳绳：坑口下面被吹到撞坑壁", $"{free.maxAbs:F2} m，撞 {free.bumps} 次");
        var jet = Park(93f, true, 12f, 1f, 60f);
        var jetCold = Park(93f, true, 12f, 0f, 60f);
        check(jet.maxAbs > jetCold.maxAbs * 3f, "有稳绳：风层里晃得比冷的时候多", $"{jetCold.maxAbs:F3} → {jet.maxAbs:F3} m");

        var s = new HoistSway { CargoAX = 0.981f * 2f };
        s.EffectiveSlope(0f, 0f, out float sx, out _);
        check(Math.Abs(sx + 0.2f) < 1e-4f, "等效坡度：平台往 +x 加速，货觉得被往 −x 推", $"{sx:F3}");
    }
}
