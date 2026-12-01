using System.Collections.Generic;
using FoundationPit.Sim;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// 提升系统的画面：井架、稳车房、天轮、四根钢缆、两根稳绳 + 井底重锤、控制电缆，
    /// 以及平台本身（模型 + 程序碰撞体 + 护栏门 + 控制台 + 探照灯）。平台位置和倾斜每帧从 Hoist 读。
    /// 世界布局见 WorldLayout / Docs/Prototype/Spec.md。
    /// </summary>
    public sealed class HoistView
    {
        public readonly Transform Platform;
        public readonly ConsoleView Console;
        public readonly Collider Deck;
        public Transform Gate { get; private set; }
        readonly Collider gateCollider;
        readonly Hoist hoist;
        readonly PlatformCargo cargo;
        readonly LineRenderer[] ropes = new LineRenderer[4];
        readonly LineRenderer[] guides = new LineRenderer[2];
        /// <summary>平台的横向晃动（GameRoot 建好以后塞进来；null = 不晃）。</summary>
        public HoistSway Sway;
        readonly LineRenderer cable;
        readonly Transform[] sheaves = new Transform[4];
        readonly Vector3[] drumPos = new Vector3[4];
        readonly Light[] floods = new Light[2];
        float gateAngle;
        float sheaveSpin;

        static readonly float[] DrumX = { 3f, -3f, -1f, 1f }; // 角 0..3 接哪台稳车（世界 x）

        public static Vector3 HoistBase => new Vector3(WorldLayout.HoistX, 0f, WorldLayout.HoistZ);

        /// <summary>平台半宽（默认 1.5 = 3 × 3 m；HoistLab 可以换小）。前边（护栏门）到坑壁的距离保持不变：小平台的中心往坑壁挪 ZShift。</summary>
        public readonly float Half;
        public readonly float ZShift;

        public HoistView(Transform world, Hoist hoist, PlatformCargo cargo, AudioBank audio, float half = WorldLayout.PlatformHalf)
        {
            this.hoist = hoist;
            this.cargo = cargo;
            Half = half;
            ZShift = WorldLayout.PlatformHalf - half;

            // ---- 井架 ----
            if (Models.Has("headframe"))
            {
                var hf = Models.Spawn("headframe", world, HoistBase, Quaternion.identity, Vector3.one, Color.gray);
                Models.AddMeshColliders(hf);
            }
            else BuildPlaceholderHeadframe(world);

            // ---- 稳车房：正面朝井架（世界 −Z） ----
            var wh = Models.Spawn("winch_house", world, new Vector3(0f, 0f, WorldLayout.WinchHouseZ), Quaternion.Euler(0f, 180f, 0f), new Vector3(12f, 6f, 8f), new Color(0.45f, 0.44f, 0.4f));
            if (!Models.Has("winch_house")) wh.transform.GetChild(0).localPosition = new Vector3(0f, 3f, -4f);
            Models.AddMeshColliders(wh);
            for (int c = 0; c < 4; c++) drumPos[c] = new Vector3(DrumX[c], 1.9f, WorldLayout.WinchHouseZ + 3f);

            // ---- 天轮 ----
            var steel = Mats.Solid(new Color(0.36f, 0.35f, 0.33f));
            var sheaveMat = Mats.Solid(new Color(0.3f, 0.28f, 0.25f));
            for (int c = 0; c < 4; c++)
            {
                var t = new GameObject("Sheave" + c).transform;
                t.SetParent(world, false);
                t.position = SheaveCenter(c);
                MeshKit.Make("Rim", MeshKit.Torus(0.45f, 0.05f, 20, 5), sheaveMat, t, Vector3.zero, Quaternion.Euler(0f, 0f, 90f));
                for (int s = 0; s < 3; s++)
                {
                    var sp = new GameObject("Spoke").transform;
                    sp.SetParent(t, false);
                    sp.localRotation = Quaternion.Euler(s * 60f, 0f, 0f);
                    MeshKit.MakeBox("b", new Vector3(0.04f, 0.9f, 0.05f), sheaveMat, sp, Vector3.zero, false);
                }
                MeshKit.Make("Axle", MeshKit.Cylinder(0.06f, 0.3f, 8), steel, t, Vector3.zero, Quaternion.Euler(0f, 0f, 90f));
                sheaves[c] = t;
            }

            // ---- 钢缆 / 稳绳 / 控制电缆 ----
            var ropeMat = Mats.Solid(new Color(0.22f, 0.21f, 0.2f));
            for (int c = 0; c < 4; c++) ropes[c] = MakeLine(world, "Rope" + c, ropeMat, 0.032f, 7);
            for (int g = 0; g < 2; g++)
            {
                guides[g] = MakeLine(world, "GuideRope" + g, ropeMat, 0.026f, 3);
                float x = g == 0 ? Half + 0.25f : -Half - 0.25f;
                float gz = WorldLayout.HoistZ + ZShift;
                guides[g].SetPosition(0, new Vector3(x, WorldLayout.SheaveHeight + 0.4f, gz));
                guides[g].SetPosition(1, new Vector3(x, -WorldLayout.PitDepth + 0.8f, gz));
                guides[g].SetPosition(2, new Vector3(x, -WorldLayout.PitDepth + 0.8f, gz));
                var w = MeshKit.MakeBox("GuideWeight" + g, new Vector3(0.6f, 0.9f, 0.6f), Mats.Solid(new Color(0.3f, 0.3f, 0.32f)), world, new Vector3(x, -WorldLayout.PitDepth + 0.45f, gz), true);
            }
            cable = MakeLine(world, "ControlCable", Mats.Solid(new Color(0.08f, 0.09f, 0.08f)), 0.02f, 4);
            MeshKit.Make("CableReel", MeshKit.Cylinder(0.6f, 0.5f, 14), Mats.Solid(new Color(0.35f, 0.3f, 0.22f)), world, new Vector3(3.5f, 0.7f, WorldLayout.WinchHouseZ - 2f), Quaternion.Euler(0f, 0f, 90f), true);

            // ---- 平台 ----
            Platform = new GameObject("Platform").transform;
            Platform.SetParent(world, false);
            var rb = Platform.gameObject.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.interpolation = RigidbodyInterpolation.None;
            if (Mathf.Approximately(Half, WorldLayout.PlatformHalf) && Models.Has("platform")) Models.Spawn("platform", Platform, Vector3.zero, Quaternion.identity, Vector3.one, Color.gray);
            else BuildPlaceholderPlatform(Platform, Half); // 模型是 3 × 3 的；别的尺寸用代码拼甲板

            var invisible = (Material)null;
            float side = 2f * Half, frontRun = Half - 0.5f;
            Deck = AddCollider(Platform, "DeckCollider", new Vector3(side, 0.25f, side), new Vector3(0f, -0.125f, 0f), invisible);
            AddCollider(Platform, "RailBack", new Vector3(side, 1.1f, 0.06f), new Vector3(0f, 0.55f, -Half), invisible);
            AddCollider(Platform, "RailLeft", new Vector3(0.06f, 1.1f, side), new Vector3(Half, 0.55f, 0f), invisible);
            AddCollider(Platform, "RailRight", new Vector3(0.06f, 1.1f, side), new Vector3(-Half, 0.55f, 0f), invisible);
            AddCollider(Platform, "RailFrontL", new Vector3(frontRun, 1.1f, 0.06f), new Vector3(0.5f + frontRun * 0.5f, 0.55f, Half), invisible);
            AddCollider(Platform, "RailFrontR", new Vector3(frontRun, 1.1f, 0.06f), new Vector3(-0.5f - frontRun * 0.5f, 0.55f, Half), invisible);

            // 护栏门：铰链在 x = +0.5，往外（停靠平台那边）转 90° 打开，不占甲板；碰撞体一直开着（开着也能对准它关上）
            Gate = new GameObject("Gate").transform;
            Gate.SetParent(Platform, false);
            Gate.localPosition = new Vector3(0.5f, 0f, Half);
            var yellow = Mats.Solid(new Color(0.78f, 0.62f, 0.12f));
            MeshKit.MakeBox("Rail1", new Vector3(1f, 0.05f, 0.05f), yellow, Gate, new Vector3(-0.5f, 0.55f, 0f), false);
            MeshKit.MakeBox("Rail2", new Vector3(1f, 0.05f, 0.05f), yellow, Gate, new Vector3(-0.5f, 1.07f, 0f), false);
            MeshKit.MakeBox("Post", new Vector3(0.05f, 1.1f, 0.05f), yellow, Gate, new Vector3(-0.98f, 0.55f, 0f), false);
            MeshKit.MakeBox("Toe", new Vector3(1f, 0.1f, 0.012f), yellow, Gate, new Vector3(-0.5f, 0.06f, 0f), false); // 踢脚板：关着门小货也不会从门底下溜出去
            MeshKit.MakeBox("Hinge", new Vector3(0.06f, 1.1f, 0.06f), Mats.Solid(new Color(0.3f, 0.3f, 0.3f)), Gate, new Vector3(0f, 0.55f, 0f), false);
            var gc = Gate.gameObject.AddComponent<BoxCollider>();
            gc.center = new Vector3(-0.5f, 0.55f, 0f);
            gc.size = new Vector3(1f, 1.1f, 0.08f);
            gateCollider = gc;

            Console = new ConsoleView(Platform, hoist, audio);
            Console.Root.localPosition = new Vector3(WorldLayout.PlatformHalf - Half, 0f, 0f); // 控制台贴着 −X 边（它自己的坐标是按 3 × 3 写的）

            // 探照灯：后边两角高处，照向坑壁 / 停靠层；控制台上一盏小灯
            for (int i = 0; i < 2; i++)
            {
                float x = i == 0 ? Half - 0.15f : -Half + 0.15f;
                // 灯柱立在甲板框架外侧（不占甲板格子、不靠护栏撑着），从框架底一直到 2.3 m
                MeshKit.MakeBox("FloodPole" + i, new Vector3(0.06f, 2.55f, 0.06f), Mats.Solid(new Color(0.3f, 0.3f, 0.3f)), Platform, new Vector3(x, 1.025f, -Half - 0.05f), false);
                var head = MeshKit.MakeBox("FloodHead" + i, new Vector3(0.25f, 0.2f, 0.18f), Mats.Emissive(new Color(0.2f, 0.2f, 0.2f), new Color(1f, 0.9f, 0.7f) * 1.5f), Platform, new Vector3(x, 2.35f, -Half + 0.02f), false);
                var lg = new GameObject("Flood" + i);
                lg.transform.SetParent(Platform, false);
                lg.transform.localPosition = new Vector3(x, 2.35f, -1.3f);
                lg.transform.localRotation = Quaternion.LookRotation(new Vector3(-x * 0.3f, -0.9f, 3f));
                var l = lg.AddComponent<Light>();
                l.type = LightType.Spot;
                l.spotAngle = 75f;
                l.range = 18f;
                l.intensity = 3f;
                l.color = new Color(1f, 0.9f, 0.72f);
                l.shadows = LightShadows.None;
                floods[i] = l;
            }
            var down = new GameObject("UnderLight");
            down.transform.SetParent(Platform, false);
            down.transform.localPosition = new Vector3(0f, -0.4f, 0f);
            down.transform.localRotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            var dl = down.AddComponent<Light>();
            dl.type = LightType.Spot;
            dl.spotAngle = 60f;
            dl.range = 30f;
            dl.intensity = 1.6f;
            dl.color = new Color(1f, 0.85f, 0.65f);
            var cl = new GameObject("ConsoleLamp");
            cl.transform.SetParent(Platform, false);
            cl.transform.localPosition = new Vector3(0f, 1.9f, -0.7f);
            var pl = cl.AddComponent<Light>();
            pl.type = LightType.Point;
            pl.range = 2.6f;
            pl.intensity = 1.1f;
            pl.color = new Color(1f, 0.85f, 0.6f);

            // ---- 停靠平台 ----
            foreach (var l in WorldLayout.Landings) BuildLanding(world, l);

            Update(0f, 0f);
        }

        Vector3 SheaveCenter(int c) =>
            new Vector3(WorldLayout.HoistX + Mathf.Sign(Hoist.CornerX[c]) * Half, WorldLayout.SheaveHeight + 0.25f, WorldLayout.HoistZ + ZShift + Mathf.Sign(Hoist.CornerZ[c]) * Half + 0.45f);

        static LineRenderer MakeLine(Transform parent, string name, Material m, float width, int points)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = m;
            lr.widthMultiplier = width;
            lr.positionCount = points;
            lr.useWorldSpace = true;
            lr.numCapVertices = 0;
            lr.generateLightingData = true;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return lr;
        }

        static Collider AddCollider(Transform parent, string name, Vector3 size, Vector3 center, Material visible)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var bc = go.AddComponent<BoxCollider>();
            bc.center = center;
            bc.size = size;
            return bc;
        }

        void BuildLanding(Transform world, Landing l)
        {
            float y = -l.Depth;
            var root = new GameObject("Landing_" + l.Id).transform;
            root.SetParent(world, false);
            root.position = new Vector3(0f, y, WorldLayout.NorthWallZ);
            root.rotation = Quaternion.Euler(0f, 180f, 0f); // 局部 +Z（停靠平台伸出的方向）= 世界 −Z（坑里）
            bool b2 = l.Id == "b2"; // B2 东边要接脚手架：不用模型、东边不装栏杆
            if (l.Depth > 0.1f && Models.Has("landing") && !b2)
            {
                var m = Models.Spawn("landing", root, Vector3.zero, Quaternion.identity, Vector3.one, Color.gray);
                Models.AddMeshColliders(m);
            }
            else
            {
                var steelMat = Mats.Textured("tex_checker_plate", new Color(0.35f, 0.34f, 0.32f));
                MeshKit.MakeBox("Lip", new Vector3(4f, 0.1f, WorldLayout.LandingLip), steelMat, root, new Vector3(0f, -0.05f, WorldLayout.LandingLip * 0.5f), false, 1f);
                var rail = Mats.Solid(new Color(0.7f, 0.56f, 0.12f));
                MeshKit.MakeBox("RailL", new Vector3(0.05f, 1.0f, WorldLayout.LandingLip), rail, root, new Vector3(2f, 0.5f, WorldLayout.LandingLip * 0.5f), true);
                if (!b2) MeshKit.MakeBox("RailR", new Vector3(0.05f, 1.0f, WorldLayout.LandingLip), rail, root, new Vector3(-2f, 0.5f, WorldLayout.LandingLip * 0.5f), true);
                if (l.Depth > 0.1f)
                {
                    var conc = Mats.Textured("tex_concrete_wall", new Color(0.5f, 0.5f, 0.48f));
                    MeshKit.MakeBox("FrameTop", new Vector3(4.6f, 0.5f, 0.6f), conc, root, new Vector3(0f, 3.25f, -0.1f), true);
                    MeshKit.MakeBox("FrameL", new Vector3(0.3f, 3f, 0.6f), conc, root, new Vector3(2.15f, 1.5f, -0.1f), true);
                    MeshKit.MakeBox("FrameR", new Vector3(0.3f, 3f, 0.6f), conc, root, new Vector3(-2.15f, 1.5f, -0.1f), true);
                }
            }
            // 停靠平台的走面：不管模型是什么样，都有一块可靠的碰撞体
            var floor = new GameObject("LipFloor").AddComponent<BoxCollider>();
            floor.transform.SetParent(root, false);
            floor.center = new Vector3(0f, -0.05f, WorldLayout.LandingLip * 0.5f - 0.05f);
            floor.size = new Vector3(l.Id == "b2" || l.Depth < 0.1f ? 3.9f : 3.0f, 0.1f, WorldLayout.LandingLip + 0.1f); // 模型的走面宽 3 m；B2 / 顶站是代码拼的 4 m 宽
            if (l.Depth > 0.1f)
            {
                // 洞口里一盏灯
                var lg = new GameObject("LandingLight");
                lg.transform.SetParent(root, false);
                lg.transform.localPosition = new Vector3(0f, 2.6f, -1.5f);
                var lt = lg.AddComponent<Light>();
                lt.type = LightType.Point;
                lt.range = 9f;
                lt.intensity = l.Id == "core" ? 0f : 0.9f;
                lt.color = new Color(1f, 0.78f, 0.5f);
                if (Models.Has("wall_lamp")) Models.Spawn("wall_lamp", root, new Vector3(1.6f, 2.5f, -0.45f), Quaternion.identity, Vector3.one * 0.2f, Color.gray);
            }
        }

        static void BuildPlaceholderHeadframe(Transform world)
        {
            var steel = Mats.Solid(new Color(0.4f, 0.38f, 0.34f));
            var root = new GameObject("headframe (placeholder)").transform;
            root.SetParent(world, false);
            root.position = HoistBase;
            // 四条竖腿立在坑口北边的地面上，顶上一根悬臂梁伸到提升线上方
            for (int i = 0; i < 4; i++)
            {
                float x = i % 2 == 0 ? -4.5f : 4.5f;
                float z = i < 2 ? 6f : 14f;
                MeshKit.MakeBox("Leg" + i, new Vector3(0.4f, 22f, 0.4f), steel, root, new Vector3(x, 11f, z), true);
            }
            MeshKit.MakeBox("TopBeamL", new Vector3(0.5f, 0.6f, 17f), steel, root, new Vector3(-2.2f, 21.7f, 5.5f), true);
            MeshKit.MakeBox("TopBeamR", new Vector3(0.5f, 0.6f, 17f), steel, root, new Vector3(2.2f, 21.7f, 5.5f), true);
            MeshKit.MakeBox("CrossBeam", new Vector3(9.4f, 0.5f, 0.5f), steel, root, new Vector3(0f, 21.7f, 10f), true);
        }

        static void BuildPlaceholderPlatform(Transform p, float h)
        {
            float side = 2f * h, fr = h - 0.5f;
            MeshKit.MakeBox("Deck", new Vector3(side, 0.25f, side), Mats.Textured("tex_checker_plate", new Color(0.38f, 0.37f, 0.35f)), p, new Vector3(0f, -0.125f, 0f), false, 0.5f);
            var y = Mats.Solid(new Color(0.75f, 0.6f, 0.12f));
            MeshKit.MakeBox("RailBack", new Vector3(side, 0.05f, 0.05f), y, p, new Vector3(0f, 1.08f, -h), false);
            MeshKit.MakeBox("RailLeft", new Vector3(0.05f, 0.05f, side), y, p, new Vector3(h, 1.08f, 0f), false);
            MeshKit.MakeBox("RailRight", new Vector3(0.05f, 0.05f, side), y, p, new Vector3(-h, 1.08f, 0f), false);
            MeshKit.MakeBox("RailFrontL", new Vector3(fr, 0.05f, 0.05f), y, p, new Vector3(0.5f + fr * 0.5f, 1.08f, h), false);
            MeshKit.MakeBox("RailFrontR", new Vector3(fr, 0.05f, 0.05f), y, p, new Vector3(-0.5f - fr * 0.5f, 1.08f, h), false);
            for (int i = 0; i < 4; i++)
                MeshKit.MakeBox("Post" + i, new Vector3(0.07f, 1.1f, 0.07f), y, p, new Vector3(Mathf.Sign(Hoist.CornerX[i]) * h, 0.55f, Mathf.Sign(Hoist.CornerZ[i]) * h), false);
            // 0.5 m 一格的黄线（从边往里画，2 × 2 就是 4 × 4 格）
            var grid = Mats.Solid(new Color(0.8f, 0.66f, 0.15f));
            int n = Mathf.RoundToInt(side / 0.5f);
            for (int i = 1; i < n; i++)
            {
                float o = -h + i * 0.5f;
                MeshKit.MakeBox("GridX" + i, new Vector3(0.015f, 0.003f, side), grid, p, new Vector3(o, 0.002f, 0f), false);
                MeshKit.MakeBox("GridZ" + i, new Vector3(side, 0.003f, 0.015f), grid, p, new Vector3(0f, 0.002f, o), false);
            }
        }

        /// <summary>
        /// 藏掉平台模型自带的护栏和角柱（材质 tex_paint_yellow 那一份；没有模型时是占位的 Rail* / Post* 盒子），
        /// 换成 PlatformPhysics 按段搭的、会断的护栏。护栏门和控制台不动。人用的护栏碰撞体（AddCollider 的）也不动。
        /// </summary>
        public void HideModelRails()
        {
            var inv = Mats.Invisible();
            foreach (var r in Platform.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r.transform.IsChildOf(Console.Root) || r.transform.IsChildOf(Gate) || UnderRailVisuals(r.transform)) continue;
                var ms = r.sharedMaterials;
                bool any = false;
                for (int i = 0; i < ms.Length; i++)
                    if (ms[i] != null && ms[i].name.StartsWith("tex_paint_yellow")) { ms[i] = inv; any = true; }
                if (any) r.sharedMaterials = ms;
            }
            foreach (Transform t in Platform)
                if ((t.name.StartsWith("Rail") || t.name.StartsWith("Post")) && t.GetComponent<Collider>() == null) t.gameObject.SetActive(false);
        }

        /// <summary>PlatformPhysics 自己搭的护栏（RailVisuals 下面）也是黄漆，不能一起藏掉。</summary>
        static bool UnderRailVisuals(Transform t)
        {
            for (; t != null; t = t.parent) if (t.name == "RailVisuals") return true;
            return false;
        }

        /// <summary>吊缆挂在哪：有护栏时在角柱顶（1.1 m）；没有护栏时在甲板四角外侧的吊耳上。</summary>
        public Vector3 CornerWorld(int c) => Platform.TransformPoint(HasRails
            ? new Vector3(Mathf.Sign(Hoist.CornerX[c]) * Half, 1.1f, Mathf.Sign(Hoist.CornerZ[c]) * Half)
            : new Vector3(Mathf.Sign(Hoist.CornerX[c]) * (Half + 0.05f), 0.05f, Mathf.Sign(Hoist.CornerZ[c]) * (Half + 0.05f)));

        public bool HasRails { get; private set; } = true;

        /// <summary>
        /// 没有护栏（HoistLab 的"只有踢脚板"）：关掉人用的护栏碰撞体（不然是一圈看不见的墙）和护栏门，吊缆改挂在甲板四角外侧。
        /// 平台模型 / 占位盒子的护栏画面由 HideModelRails 藏掉。
        /// </summary>
        public void SetRails(bool on)
        {
            HasRails = on;
            foreach (Transform t in Platform)
                if (t.name.StartsWith("Rail") && t.GetComponent<Collider>() != null) t.GetComponent<Collider>().enabled = on;
            Gate.gameObject.SetActive(on);
        }

        public void SetGate(bool open)
        {
            cargo.GateOpen = open;
            gateCollider.enabled = true; // 以前开门时关掉碰撞体，结果准星打不到门、关不上（2026-12-01 修）
        }

        public void Update(float dt, float time)
        {
            // 平台位置 / 倾斜：TiltX > 0 = +x 一侧低（绕 z 轴负转），TiltZ > 0 = +z 一侧低（绕 x 轴正转）
            float sx = Sway != null ? Sway.X : 0f, sz = Sway != null ? Sway.Z : 0f;
            Platform.position = new Vector3(WorldLayout.HoistX + sx, -hoist.Depth, WorldLayout.HoistZ + ZShift + sz);
            Platform.rotation = Quaternion.Euler(Mathf.Atan(hoist.TiltZ) * Mathf.Rad2Deg, 0f, -Mathf.Atan(hoist.TiltX) * Mathf.Rad2Deg);

            gateAngle = Mathf.MoveTowards(gateAngle, cargo.GateOpen ? 90f : 0f, dt * 220f); // + = 往外开
            Gate.localRotation = Quaternion.Euler(0f, gateAngle, 0f);

            // 稳绳：有导向时从井架经过平台的导向套折一下再到井底重锤；断开导向（开发者菜单）时笔直
            for (int g = 0; g < 2; g++)
            {
                float gx = g == 0 ? Half + 0.25f : -Half - 0.25f;
                var top = new Vector3(gx, WorldLayout.SheaveHeight + 0.4f, WorldLayout.HoistZ + ZShift);
                var bottom = new Vector3(gx, -WorldLayout.PitDepth + 0.8f, WorldLayout.HoistZ + ZShift);
                bool through = Sway != null && Sway.Guided;
                guides[g].SetPosition(0, top);
                guides[g].SetPosition(1, through ? Platform.TransformPoint(new Vector3(gx, 0.3f, 0f)) : Vector3.Lerp(top, bottom, 0.5f));
                guides[g].SetPosition(2, bottom);
            }

            sheaveSpin += hoist.WinchSpeed * dt / 0.45f * Mathf.Rad2Deg;
            for (int c = 0; c < 4; c++)
            {
                sheaves[c].rotation = Quaternion.Euler(sheaveSpin, 0f, 0f);
                var s = SheaveCenter(c);
                var lr = ropes[c];
                if (hoist.Snapped[c])
                {
                    // 断了：上半截从天轮垂下来一段，下半截挂在平台角上
                    lr.positionCount = 7;
                    lr.SetPosition(0, drumPos[c]);
                    lr.SetPosition(1, new Vector3(DrumX[c] * 0.9f, 2.6f, WorldLayout.WinchHouseZ));
                    lr.SetPosition(2, s + new Vector3(0f, 0.32f, 0.32f));
                    lr.SetPosition(3, s + new Vector3(0f, 0.45f, 0f));
                    lr.SetPosition(4, s + new Vector3(0f, 0.32f, -0.32f));
                    lr.SetPosition(5, s + new Vector3(0f, -6f, -0.45f));
                    lr.SetPosition(6, s + new Vector3(0.4f, -9f, -0.6f));
                    continue;
                }
                lr.SetPosition(0, drumPos[c]);
                lr.SetPosition(1, new Vector3(DrumX[c] * 0.9f, 2.6f, WorldLayout.WinchHouseZ));
                lr.SetPosition(2, s + new Vector3(0f, 0.32f, 0.32f));
                lr.SetPosition(3, s + new Vector3(0f, 0.45f, 0f));
                lr.SetPosition(4, s + new Vector3(0f, 0.32f, -0.32f));
                lr.SetPosition(5, s + new Vector3(0f, 0f, -0.45f));
                lr.SetPosition(6, CornerWorld(c));
            }
            cable.SetPosition(0, new Vector3(3.5f, 1.3f, WorldLayout.WinchHouseZ - 2f));
            cable.SetPosition(1, new Vector3(0.6f, WorldLayout.SheaveHeight + 0.6f, WorldLayout.HoistZ + 0.8f));
            cable.SetPosition(2, new Vector3(0.6f, WorldLayout.SheaveHeight + 0.2f, WorldLayout.HoistZ - 0.9f));
            cable.SetPosition(3, Console.Root.TransformPoint(new Vector3(0.3f, 1.6f, -1.4f))); // 接到控制台顶上

        }
    }
}
