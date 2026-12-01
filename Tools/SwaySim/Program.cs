using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FoundationPit.Sim;

// 平台横向晃动的云端模拟（不开 Unity）：dotnet run --project Tools/SwaySim [输出目录]
// 用的是游戏里同一套规则：Hoist（张力 / 倾斜 / 弹跳 / 热量）+ PlatformCargo（滑 / 倒）+ 新的 PitWind / HoistSway。
// 输出 CSV 到 Docs/SwaySim/data/，再用 Tools/SwaySim/plot.py 出图。
static class Program
{
    const float Dt = 1f / 120f;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    sealed class Weather
    {
        public string Name;
        public float Surface, Gust, Draft;
    }

    static readonly Weather Storm = new Weather { Name = "storm", Surface = 14f, Gust = 0.4f, Draft = 1f }; // 游戏里暴风雪最大约 14 m/s
    static readonly Weather Severe = new Weather { Name = "severe", Surface = 18f, Gust = 0.45f, Draft = 1f };
    static readonly Weather Calm = new Weather { Name = "calm", Surface = 4f, Gust = 0.25f, Draft = 0.2f };

    sealed class Rig
    {
        public Hoist H;
        public PlatformCargo Cargo;
        public HoistSway Sway;
        public PitWind Wind;
        public float Draft;
        public float T;
        public int Bumps, Snags, Slides, Topples, Falls, Trips;
        public float MaxBump, Damage0, MaxG;

        public Rig(float depth, bool guided, Weather w, bool loaded, int seed)
        {
            H = new Hoist(depth) { Power = true, UpClipDepth = 0f, DownClipDepth = 149f };
            Cargo = new PlatformCargo();
            if (loaded) Load(Cargo);
            Sway = new HoistSway { Guided = guided };
            Wind = new PitWind { SurfaceSpeed = w.Surface, Gustiness = w.Gust, Seed = seed };
            Draft = w.Draft;
            // 先让钢缆伸长、倾斜稳下来（没风）
            for (int i = 0; i < 600; i++)
            {
                Cargo.MassAndCenter(false, 0, 0, out float m, out float cx, out float cz);
                H.Step(Dt, m, cx, cz, 0f, 0f);
            }
            Damage0 = TotalDamage();
        }

        public float TotalDamage()
        {
            float d = 0f;
            foreach (var it in Cargo.Items) d += it.Damage;
            return d;
        }

        public void Step()
        {
            Cargo.MassAndCenter(false, 0, 0, out float m, out float cx, out float cz);
            H.Step(Dt, m, cx, cz, PitWind.VentEnvelope(H.Depth) * Draft, T); // 和游戏一样：风巷里还有倾斜扰动（PitEnvironment.DraftAt）
            foreach (var e in H.Events) if (e.Kind == HoistEventKind.Trip) Trips++;
            Wind.At(H.Depth, T, Draft, out float wx, out float wz);
            HoistSway.WindArea(Cargo, out float ax, out float az);
            Sway.Step(Dt, H.Depth, H.RopeLength, H.Mass, wx, wz, ax, az);
            foreach (var e in Sway.Events)
            {
                if (e.Kind == SwayEventKind.Snag) Snags++;
                else
                {
                    Bumps++;
                    MaxBump = Math.Max(MaxBump, e.Speed);
                }
                Cargo.Jolt(e.JoltG);
            }
            Sway.EffectiveSlope(H.TiltX, H.TiltZ, out float sx, out float sz);
            Cargo.Step(Dt, sx, sz, 1f + H.DeckAccel / Hoist.G);
            foreach (var e in Cargo.Events)
            {
                if (e.Kind == CargoEventKind.Slid) Slides++;
                else if (e.Kind == CargoEventKind.Toppled) Topples++;
                else if (e.Kind == CargoEventKind.FellOff) Falls++;
            }
            MaxG = Math.Max(MaxG, CargoAccelG);
            T += Dt;
        }

        public float CargoAccelG => (float)Math.Sqrt(Sway.CargoAX * Sway.CargoAX + Sway.CargoAZ * Sway.CargoAZ) / Hoist.G;
    }

    /// <summary>测试用的一车货：车床绑着，别的都没绑。总共约 530 kg。</summary>
    static void Load(PlatformCargo c)
    {
        var lathe = c.Place(ItemCatalog.Get("lathe"), 0, 3, 0);
        lathe.Strapped = true;
        c.Place(ItemCatalog.Get("radiator"), 4, 3, 0);
        c.Place(ItemCatalog.Get("crate"), 1, 5, 0);
        c.Place(ItemCatalog.Get("instrument"), 4, 5, 0);
        c.Place(ItemCatalog.Get("cable_spool"), 0, 1, 0);
        c.Place(ItemCatalog.Get("ration_crate"), 5, 1, 0);
        c.Place(ItemCatalog.Get("child_bed"), 2, 2, 0);
    }

    static string F(float v, int d = 3) => v.ToString("F" + d, Inv);

    static int Main(string[] args)
    {
        string outDir = args.Length > 0 ? args[0] : Path.Combine("Docs", "SwaySim", "data");
        Directory.CreateDirectory(outDir);
        var summary = new StringBuilder();

        // ---- 1. 深度扫描：停在每个深度 120 s，有稳绳 / 无稳绳 × 暴风雪 / 平静 ----
        {
            var sb = new StringBuilder("weather,guided,depth,period_s,wind_ms,max_toward_wall_m,max_abs_m,rms_m,max_cargo_g,bumps,max_bump_ms,snags,slides,topples\n");
            foreach (var w in new[] { Storm, Calm })
                foreach (bool guided in new[] { true, false })
                    for (float d = 0f; d <= 145.01f; d += 2.5f)
                    {
                        var r = new Rig(d, guided, w, true, 7);
                        float maxZ = 0, maxA = 0, sumSq = 0, maxG = 0, windSum = 0;
                        int n = 0;
                        for (float t = 0; t < 120f; t += Dt)
                        {
                            r.Step();
                            if (t < 10f) continue; // 前 10 s 是从静止起振
                            float a = (float)Math.Sqrt(r.Sway.X * r.Sway.X + r.Sway.Z * r.Sway.Z);
                            maxZ = Math.Max(maxZ, r.Sway.Z);
                            maxA = Math.Max(maxA, a);
                            sumSq += a * a;
                            maxG = Math.Max(maxG, r.CargoAccelG);
                            r.Wind.At(r.H.Depth, r.T, r.Draft, out float wx, out float wz);
                            windSum += (float)Math.Sqrt(wx * wx + wz * wz);
                            n++;
                        }
                        float period = r.Sway.NaturalPeriod(r.H.Depth, r.H.RopeLength, r.H.Mass);
                        sb.Append(string.Join(",", w.Name, guided ? 1 : 0, F(d, 1), F(period, 2), F(windSum / n, 2), F(maxZ), F(maxA), F((float)Math.Sqrt(sumSq / n)),
                            F(maxG), r.Bumps, F(r.MaxBump), r.Snags, r.Slides, r.Topples)).Append('\n');
                    }
            File.WriteAllText(Path.Combine(outDir, "sweep.csv"), sb.ToString());
        }

        // ---- 2. 顶站，暴风雪里停 90 s（上下货的时候） ----
        summary.AppendLine("== 顶站暴风雪停 90 s（一车货，车床绑着）");
        {
            var sb = new StringBuilder("weather,guided,t,x,z,cargo_g,wind_z,bump\n");
            foreach (var w in new[] { Storm, Severe })
            foreach (bool guided in new[] { true, false })
            {
                var r = new Rig(0f, guided, w, true, 3);
                for (float t = 0; t < 90f; t += Dt)
                {
                    int b0 = r.Bumps;
                    r.Step();
                    int step = (int)Math.Round(t / Dt);
                    if (step % 6 == 0 || r.Bumps > b0)
                    {
                        r.Wind.At(r.H.Depth, r.T, r.Draft, out _, out float wz);
                        sb.Append(string.Join(",", w.Name, guided ? 1 : 0, F(t, 2), F(r.Sway.X), F(r.Sway.Z), F(r.CargoAccelG), F(wz, 2), r.Bumps > b0 ? 1 : 0)).Append('\n');
                    }
                }
                summary.AppendLine($"  {w.Name} {F(w.Surface, 0)} m/s {(guided ? "有稳绳" : "无稳绳")}: 最大横向加速度 {F(r.MaxG, 3)} g，撞停靠平台 {r.Bumps} 次（最快 {F(r.MaxBump, 2)} m/s），货滑了 {r.Slides} 格、倒 {r.Topples}、掉 {r.Falls}，易碎货新增损坏 {F((r.TotalDamage() - r.Damage0) * 100f, 0)}%");
            }
            File.WriteAllText(Path.Combine(outDir, "top_station.csv"), sb.ToString());
        }

        // ---- 3. 从 B3 车间（110 m）开 2 挡上来，穿过风层和坑口，最后 6 m 换 1 挡靠站，到顶站再停 30 s ----
        summary.AppendLine("== 从 110 m 开 2 挡回顶站（最后 6 m 换 1 挡），再停 30 s（暴风雪、下午风巷最强）");
        {
            var sb = new StringBuilder("guided,t,depth,x,z,cargo_g,slides,bump,snag\n");
            foreach (bool guided in new[] { true, false })
            {
                var r = new Rig(110f, guided, Storm, true, 5);
                r.H.SetGear(2);
                float parked = -1f;
                bool waitingCool = false;
                for (float t = 0; t < 400f; t += Dt)
                {
                    int b0 = r.Bumps, s0 = r.Snags;
                    r.Step();
                    // 像玩家一样处理跳闸：回 0 挡，等凉了拧 STOP 复位，再推回 2 挡
                    if (r.H.Tripped && !waitingCool) { r.H.SetGear(0); waitingCool = true; }
                    if (waitingCool && r.H.TwistStop()) { waitingCool = false; r.H.SetGear(r.H.Depth < 6f ? 1 : 2); }
                    // 快到顶站换 1 挡慢慢靠（2 挡直接碰限位夹要冲过去 0.75 m）
                    if (!waitingCool && parked < 0f && r.H.Gear == 2 && r.H.Depth < 6f) r.H.SetGear(1);
                    if (parked < 0f && r.H.Depth < 0.3f && Math.Abs(r.H.WinchSpeed) < 0.01f) { parked = t; r.H.SetGear(0); }
                    int step = (int)Math.Round(t / Dt);
                    if (step % 6 == 0 || r.Bumps > b0 || r.Snags > s0)
                        sb.Append(string.Join(",", guided ? 1 : 0, F(t, 2), F(r.H.Depth, 2), F(r.Sway.X), F(r.Sway.Z), F(r.CargoAccelG), r.Slides,
                            r.Bumps > b0 ? 1 : 0, r.Snags > s0 ? 1 : 0)).Append('\n');
                    if (parked >= 0f && t - parked > 30f) break;
                }
                summary.AppendLine($"  {(guided ? "有稳绳" : "无稳绳")}: 用时 {F(parked, 0)} s（跳闸 {r.Trips} 次），撞 {r.Bumps} 次，挂住停靠平台 {r.Snags} 次，货滑了 {r.Slides} 格、倒 {r.Topples}、掉 {r.Falls}，易碎货新增损坏 {F((r.TotalDamage() - r.Damage0) * 100f, 0)}%");
            }
            File.WriteAllText(Path.Combine(outDir, "ascent.csv"), sb.ToString());
        }

        // ---- 4. 货怎么摆影响受风：同样暴风雪停在顶站，高的货靠前 / 没有高货 ----
        summary.AppendLine("== 迎风面积（风沿 z 吹，m²）");
        {
            var c = new PlatformCargo();
            HoistSway.WindArea(c, out _, out float a0);
            Load(c);
            HoistSway.WindArea(c, out _, out float a1);
            summary.AppendLine($"  空平台 {F(a0, 2)}，测试这车货 {F(a1, 2)}");
        }

        // ---- 5. 撞一下货会往前溜多远（估算，规则里还没有）：Δv = (1+e)·v，接触 0.06 s 里摩擦能吃掉 μ·g·t，剩下的按 v²/(2μg) 滑 ----
        summary.AppendLine("== 撞击后没绑的货往撞击方向溜多远（cm）");
        foreach (float v in new[] { 0.15f, 0.3f, 0.6f, 0.9f })
        {
            var line = new StringBuilder($"  撞击速度 {F(v, 2)} m/s（冲击 {F((1f + HoistSway.Restitution) * v / (Hoist.G * HoistSway.ContactTime), 1)} g）:");
            foreach (float mu in new[] { 0.3f, 0.35f, 0.45f })
            {
                float dv = (1f + HoistSway.Restitution) * v - mu * Hoist.G * HoistSway.ContactTime;
                float d = dv > 0f ? dv * dv / (2f * mu * Hoist.G) : 0f;
                line.Append($"  μ {F(mu, 2)} → {F(d * 100f, 1)}");
            }
            summary.AppendLine(line.ToString());
        }

        File.WriteAllText(Path.Combine(outDir, "summary.txt"), summary.ToString());
        Console.Write(summary.ToString());
        Console.WriteLine("CSV 写到 " + outDir);
        return 0;
    }
}
