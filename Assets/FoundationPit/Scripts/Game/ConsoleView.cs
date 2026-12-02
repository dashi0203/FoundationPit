using System.Collections.Generic;
using FoundationPit.Sim;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// 平台上的控制台（图 3）：代码拼几何，贴图由美术做（tex_console_paint、tex_gauge_face、tex_digits…）。
    /// 控制台在平台 −X 边中间（占 I = 0，J = 2、3 两格），面板朝 +X（朝平台中心）。玩家面对它时朝 −X，护栏门在玩家右手边（+Z）。
    /// 下面的坐标都是控制台自己的局部坐标（Root）：按"控制台在 −Z 边、面板朝 +Z"写的，Root 绕平台中心转 90° 放到 −X 边（2026-12-01 用户定）。
    /// 局部 −Z = 平台 −X（玩家面朝的方向），局部 −X = 平台 +Z（玩家的右手边）。
    /// 面板坐标 (u, v)：u 向玩家的右为正（= −x），v 是离甲板的高度。
    ///
    /// 5 个操作件：① 电源闸刀 ② 主令手柄 ③ 限位夹（右侧立柱上，蓝 = 上行、红 = 下行）④ 微调手轮 ⑤ 安全制动 STOP。
    /// 仪表：2 × 2 稳车表盘（左后 4 / 右后 3 / 左前 1 / 右前 2）+ 热量灯、机械深度计数器、电源灯、立柱深度指示器、铅锤。
    ///
    /// 面板是斜的（像操作台）：绕下沿往后仰 PanelTilt，下沿在甲板上 PanelBottom 高；面板上的东西都按 (u, v, dz) 摆在这个斜面上，
    /// v 是"没仰之前"的高度（下沿 = 0.81），dz 是离开面板表面的距离（沿斜面的法线）。右边的立柱是竖直的，单独摆。
    ///
    /// 操作（直接对着机器，没有特写镜头；手够得着才能操作，见 FirstPersonBody.CanReach）：
    ///   闸刀：上下拖或点一下 · 主令手柄：上下拖，松手落到最近的挡；滚轮一格一挡
    ///   手轮：绕圈拖（顺时针 = 往上），一圈 = 0.5 m，平台连续跟着走，每 1/10 圈（5 cm）咔一声；摇得比稳车快就摇不动；
    ///         手柄不在 0 挡 / 没电 / 急停 / 跳闸时锁死；滚轮一格 = 1/10 圈 · 限位夹：上下拖，滚轮 0.5 m 一格
    ///   STOP：点一下拍下；拍下以后（或跳闸以后）再点一下 = 顺时针拧复位
    /// </summary>
    public sealed class ConsoleView
    {
        public enum Control { None, Knife, Lever, Wheel, Stop, UpClip, DownClip }

        public const float PanelZ = -1.115f;
        public const float PanelTilt = 20f;      // 面板往后仰的角度（顶上离人远、下沿近，表盘朝着眼睛）
        const float PanelV0 = 0.81f;             // 面板下沿在 v 坐标里的值
        public const float PanelBottom = 0.91f;  // 面板下沿离甲板的高度（下排控件大约在手肘高度）
        public const float ColumnX = -0.53f;
        public const float ColumnTop = 1.55f, ColumnBottom = 0.85f; // 0 m 和坑底（256 m）的高度（深处的夹子低，要蹲下或站到右边去够）
        public const float LeverDegPerGear = 12f;
        public const float WheelTickDeg = 36f; // 每 1/10 圈（5 cm）咔一声
        /// <summary>给玩家的提示（手轮锁死时说为什么）；GameRoot 接到 HUD。</summary>
        public System.Action<string> Message;
        float wheelTickAccum, wheelLockedTime = -10f;

        public readonly Transform Root;
        readonly Hoist hoist;
        readonly AudioBank audio;
        readonly Dictionary<Collider, Control> controls = new Dictionary<Collider, Control>();
        readonly Transform[] needles = new Transform[4];
        readonly float[] needleAngle = new float[4];
        readonly Material[] lamps = new Material[4];
        readonly Material[] digits = new Material[5];
        Material powerLamp;
        Transform knife, lever, wheel, stopCap, upClip, downClip, pointer, plumb;
        Transform knifeGrip, leverGrip, wheelGrip, upGrip, downGrip; // 手要握的位置（第一人称身体的手跟着它们）
        float knifeAngle = 100f, leverAngle, wheelAngle, stopTwist;
        float plumbAngleX, plumbAngleZ;

        // 拖动
        public Control Hover { get; private set; }
        public Control Active { get; private set; }
        float dragAccum;
        float wheelLastScreenAngle;
        float leverDragAngle;

        // 表盘顺序：图 3 的 2 × 2（左上、右上、左下、右下）对应的角 —— 一张小地图：站在控制台前看过去，
        // 上排 = 远处（控制台这一边，−X），左右 = 玩家的左右（右手边是护栏门 +Z）
        //   左上 3 号（−x, −z）  右上 2 号（−x, +z）
        //   左下 4 号（+x, −z）  右下 1 号（+x, +z）
        static readonly int[] GaugeCorner = { 2, 1, 3, 0 };
        static readonly float[] GaugeU = { -0.310f, -0.120f, -0.310f, -0.120f };
        static readonly float[] GaugeV = { 1.324f, 1.324f, 1.180f, 1.180f };

        public ConsoleView(Transform platform, Hoist hoist, AudioBank audio)
        {
            this.hoist = hoist;
            this.audio = audio;
            Root = new GameObject("Console").transform;
            Root.SetParent(platform, false);
            Root.localRotation = Quaternion.Euler(0f, 90f, 0f); // 绕平台中心转 90°：从后边（−Z）转到 −X 边
            Build();
        }

        /// <summary>面板的旋转：绕 X 往后仰（面板的"上"转向 −Z，法线转向上方和玩家）。</summary>
        public static readonly Quaternion PanelRot = Quaternion.Euler(-PanelTilt, 0f, 0f);

        /// <summary>面板坐标 → 控制台局部坐标。</summary>
        static Vector3 P(float u, float v, float dz = 0f) => new Vector3(-u, PanelBottom, PanelZ) + PanelRot * new Vector3(0f, v - PanelV0, dz);
        static readonly Quaternion FaceOut = Quaternion.identity;                 // 朝 +Z 的面片（父节点自己的坐标里）
        static readonly Quaternion AxisZ = Quaternion.Euler(90f, 0f, 0f);         // 把圆柱 / 圆环的 Y 轴转到 Z
        static readonly Quaternion PanelFace = PanelRot;                          // 贴在斜面板上的面片
        static readonly Quaternion PanelAxisZ = PanelRot * AxisZ;                 // 垂直于斜面板的圆柱 / 圆环

        /// <summary>斜面板上的盒子（挂在 Root 下、跟着面板仰）。</summary>
        GameObject PanelBox(string name, Vector3 size, Material mat, float u, float v, float dz, bool collider = false, float uvScale = 1f)
        {
            var go = MeshKit.MakeBox(name, size, mat, Root, P(u, v, dz), collider, uvScale);
            go.transform.localRotation = PanelRot;
            return go;
        }

        Material Paint => Mats.Textured("tex_console_paint", new Color(0.42f, 0.48f, 0.4f));
        static Material Bakelite => Mats.Solid(new Color(0.08f, 0.08f, 0.08f));
        static Material Steel => Mats.Solid(new Color(0.62f, 0.63f, 0.64f));

        GameObject Plate(string tex, float u, float v, float w, float h, Color fallback, float dz = 0.002f)
        {
            return MeshKit.Make(tex, MeshKit.Quad(w, h, new Rect(0, 0, 1, 1)), Mats.Textured(tex, fallback), Root, P(u, v, dz), PanelFace);
        }

        void AddControl(GameObject go, Control c, Vector3 size, Vector3 center)
        {
            var bc = go.AddComponent<BoxCollider>();
            bc.size = size;
            bc.center = center;
            controls[bc] = c;
        }

        void Build()
        {
            // 机身
            // 底座：前面和面板下沿齐，后面一直到平台后边；面板仰过去以后底下的三角空当由底座后半截挡住
            MeshKit.MakeBox("Pedestal", new Vector3(1.0f, PanelBottom, 0.42f), Paint, Root, new Vector3(0f, PanelBottom * 0.5f, -1.29f), true, 0.5f);
            MeshKit.MakeBox("PedestalBack", new Vector3(1.0f, 0.62f, 0.04f), Paint, Root, new Vector3(0f, PanelBottom + 0.31f, -1.48f), true, 0.5f);
            for (int side = -1; side <= 1; side += 2)
                MeshKit.Make("Cheek", SideCheek(), Paint, Root, new Vector3(side * 0.495f, 0f, 0f), Quaternion.identity);
            PanelBox("Panel", new Vector3(0.98f, 0.72f, 0.08f), Paint, 0f, 1.17f, -0.04f, true, 0.5f);
            PanelBox("Divider", new Vector3(0.9f, 0.004f, 0.004f), Mats.Solid(new Color(0.25f, 0.3f, 0.24f)), 0f, 1.057f, 0.002f);
            PanelBox("DividerV", new Vector3(0.004f, 0.37f, 0.004f), Mats.Solid(new Color(0.25f, 0.3f, 0.24f)), 0.013f, 1.25f, 0.002f);
            Plate("tex_plate_title", 0f, 1.47f, 0.44f, 0.034f, new Color(0.82f, 0.83f, 0.84f));

            // A：平台平面铭牌 + 2 × 2 稳车表盘 + 热量灯
            Plate("tex_plate_plan", -0.2145f, 1.25f, 0.41f, 0.364f, new Color(0.8f, 0.81f, 0.82f));
            var face = Mats.Textured("tex_gauge_face", new Color(0.95f, 0.93f, 0.86f));
            for (int g = 0; g < 4; g++)
            {
                float u = GaugeU[g], v = GaugeV[g];
                MeshKit.Make("Gauge" + g, MeshKit.Quad(0.106f, 0.106f, new Rect(0, 0, 1, 1)), face, Root, P(u, v, 0.006f), PanelFace);
                MeshKit.Make("Bezel" + g, MeshKit.Torus(0.054f, 0.006f, 20, 5), Bakelite, Root, P(u, v, 0.007f), PanelAxisZ);
                var pivot = new GameObject("Needle" + g).transform;
                pivot.SetParent(Root, false);
                pivot.localPosition = P(u, v, 0.009f);
                MeshKit.MakeBox("n", new Vector3(0.004f, 0.044f, 0.002f), Mats.Solid(new Color(0.1f, 0.08f, 0.06f)), pivot, new Vector3(0f, 0.018f, 0f), false);
                MeshKit.Make("hub", MeshKit.Cylinder(0.005f, 0.004f, 8), Bakelite, pivot, new Vector3(0, 0, 0.001f), AxisZ);
                needles[g] = pivot;
                needleAngle[g] = -135f;
                var lamp = Mats.Emissive(new Color(0.35f, 0.22f, 0.04f), Color.black);
                lamps[g] = lamp;
                MeshKit.Make("Lamp" + g, MeshKit.Cylinder(0.011f, 0.012f, 10), lamp, Root, P(u + 0.055f, v - 0.06f, 0.006f), PanelAxisZ);
                MeshKit.Make("LampRing" + g, MeshKit.Torus(0.012f, 0.003f, 10, 4), Bakelite, Root, P(u + 0.055f, v - 0.06f, 0.008f), PanelAxisZ);
            }

            // B：机械深度计数器
            PanelBox("Counter", new Vector3(0.383f, 0.12f, 0.03f), Bakelite, 0.2265f, 1.37f, 0.015f);
            PanelBox("CounterWindow", new Vector3(0.345f, 0.062f, 0.004f), Mats.Solid(new Color(0.14f, 0.14f, 0.14f)), 0.2265f, 1.38f, 0.031f);
            float[] du = { 0.090f, 0.145f, 0.200f, 0.255f, 0.361f };
            for (int d = 0; d < 5; d++)
            {
                var tex = d == 4 ? "tex_digits_red" : "tex_digits";
                var m = new Material(Mats.Textured(tex, d == 4 ? new Color(0.9f, 0.3f, 0.3f) : Color.white));
                m.SetTextureScale("_BaseMap", new Vector2(1f, 1f / 11f));
                digits[d] = m;
                MeshKit.Make("Digit" + d, MeshKit.Quad(0.042f, 0.05f, new Rect(0, 0, 1, 1)), m, Root, P(du[d], 1.38f, 0.034f), PanelFace);
            }
            PanelBox("Dot", new Vector3(0.006f, 0.006f, 0.002f), Mats.Solid(new Color(0.85f, 0.85f, 0.85f)), 0.308f, 1.358f, 0.034f);
            Plate("tex_plate_glubina", 0.2265f, 1.325f, 0.12f, 0.02f, new Color(0.8f, 0.8f, 0.8f), 0.031f);

            // C：电源灯
            powerLamp = Mats.Emissive(new Color(0.08f, 0.25f, 0.1f), Color.black);
            MeshKit.Make("PowerLamp", MeshKit.Cylinder(0.028f, 0.02f, 14), powerLamp, Root, P(0.11f, 1.19f, 0.01f), PanelAxisZ);
            MeshKit.Make("PowerRing", MeshKit.Torus(0.029f, 0.005f, 14, 4), Mats.Solid(new Color(0.1f, 0.2f, 0.1f)), Root, P(0.11f, 1.19f, 0.018f), PanelAxisZ);
            Plate("tex_plate_pitanie", 0.11f, 1.13f, 0.075f, 0.022f, new Color(0.8f, 0.8f, 0.8f));

            // ⑤ STOP
            PanelBox("StopBase", new Vector3(0.18f, 0.18f, 0.03f), Mats.Solid(new Color(0.88f, 0.66f, 0.05f)), 0.31f, 1.205f, 0.015f);
            stopCap = new GameObject("StopCap").transform;
            stopCap.SetParent(Root, false);
            stopCap.localPosition = P(0.31f, 1.205f, 0.05f);
            var cap = MeshKit.Make("Mushroom", MeshKit.Cylinder(0.052f, 0.03f, 18), Mats.Solid(new Color(0.78f, 0.12f, 0.12f)), stopCap, Vector3.zero, AxisZ);
            MeshKit.Make("Stem", MeshKit.Cylinder(0.028f, 0.03f, 12), Mats.Solid(new Color(0.45f, 0.08f, 0.08f)), stopCap, new Vector3(0, 0, -0.025f), AxisZ);
            MeshKit.MakeBox("Mark", new Vector3(0.06f, 0.006f, 0.002f), Mats.Solid(new Color(1f, 0.85f, 0.85f)), stopCap, new Vector3(0, 0.02f, 0.016f), false);
            AddControl(cap, Control.Stop, new Vector3(0.11f, 0.04f, 0.11f), Vector3.zero);
            Plate("tex_plate_stop", 0.31f, 1.095f, 0.065f, 0.022f, new Color(0.8f, 0.8f, 0.8f), 0.031f);

            // ① 电源闸刀
            PanelBox("KnifeBase", new Vector3(0.12f, 0.14f, 0.03f), Mats.Solid(new Color(0.15f, 0.15f, 0.15f)), -0.347f, 0.967f, 0.015f);
            PanelBox("KnifeJaw", new Vector3(0.08f, 0.016f, 0.02f), Mats.Solid(new Color(0.69f, 0.55f, 0.34f)), -0.347f, 0.905f, 0.04f);
            knife = new GameObject("Knife").transform;
            knife.SetParent(Root, false);
            knife.localPosition = P(-0.347f, 0.905f, 0.042f);
            MeshKit.MakeBox("Blade", new Vector3(0.012f, 0.1f, 0.008f), Steel, knife, new Vector3(0f, 0.05f, 0f), false);
            var kh = MeshKit.MakeBox("KnifeHandle", new Vector3(0.055f, 0.022f, 0.024f), Bakelite, knife, new Vector3(0f, 0.105f, 0f), false);
            AddControl(kh, Control.Knife, new Vector3(0.08f, 0.05f, 0.05f), Vector3.zero);
            knifeGrip = kh.transform;
            Plate("tex_plate_vkl", -0.347f, 0.875f, 0.065f, 0.02f, new Color(0.8f, 0.8f, 0.8f));

            // ② 主令手柄（转轴在面板后面，手柄头沿竖槽上下走）
            PanelBox("LeverSlot", new Vector3(0.034f, 0.15f, 0.01f), Mats.Solid(new Color(0.12f, 0.12f, 0.12f)), -0.149f, 0.966f, 0.005f);
            Plate("tex_plate_khod", -0.105f, 0.966f, 0.03f, 0.15f, new Color(0.8f, 0.8f, 0.8f));
            lever = new GameObject("Lever").transform;
            lever.SetParent(Root, false);
            lever.localPosition = P(-0.149f, 0.966f, -0.06f);
            MeshKit.MakeBox("Arm", new Vector3(0.012f, 0.012f, 0.12f), Steel, lever, new Vector3(0f, 0f, 0.06f), false);
            var knob = MeshKit.Make("Knob", MeshKit.Cylinder(0.019f, 0.03f, 12), Bakelite, lever, new Vector3(0f, 0f, 0.125f), AxisZ);
            AddControl(knob, Control.Lever, new Vector3(0.05f, 0.05f, 0.06f), Vector3.zero);
            leverGrip = knob.transform;

            // ④ 微调手轮
            wheel = new GameObject("Wheel").transform;
            wheel.SetParent(Root, false);
            wheel.localPosition = P(0.143f, 0.966f, 0.045f);
            MeshKit.Make("Rim", MeshKit.Torus(0.065f, 0.008f, 24, 6), Bakelite, wheel, Vector3.zero, AxisZ);
            MeshKit.Make("Hub", MeshKit.Cylinder(0.014f, 0.02f, 10), Steel, wheel, Vector3.zero, AxisZ);
            for (int s = 0; s < 3; s++)
            {
                var spoke = new GameObject("Spoke" + s).transform;
                spoke.SetParent(wheel, false);
                spoke.localRotation = Quaternion.Euler(0f, 0f, s * 120f);
                MeshKit.MakeBox("b", new Vector3(0.008f, 0.06f, 0.008f), Bakelite, spoke, new Vector3(0f, 0.032f, 0f), false);
            }
            wheelGrip = MeshKit.Make("Crank", MeshKit.Cylinder(0.009f, 0.03f, 8), Bakelite, wheel, new Vector3(-0.046f, 0.046f, 0.02f), AxisZ).transform;
            AddControl(wheel.gameObject, Control.Wheel, new Vector3(0.15f, 0.15f, 0.04f), Vector3.zero);
            Plate("tex_plate_tochno", 0.143f, 0.875f, 0.07f, 0.02f, new Color(0.8f, 0.8f, 0.8f));

            // 铅锤（可选）
            PanelBox("PlumbBracket", new Vector3(0.08f, 0.01f, 0.03f), Mats.Solid(new Color(0.25f, 0.25f, 0.25f)), 0.363f, 1.035f, 0.015f);
            plumb = new GameObject("Plumb").transform;
            plumb.SetParent(Root, false);
            plumb.localPosition = P(0.363f, 1.03f, 0.03f);
            MeshKit.MakeBox("Chain", new Vector3(0.002f, 0.1f, 0.002f), Steel, plumb, new Vector3(0f, -0.05f, 0f), false);
            MeshKit.Make("Bob", MeshKit.Cylinder(0.012f, 0.03f, 8), Mats.Solid(new Color(0.55f, 0.47f, 0.33f)), plumb, new Vector3(0f, -0.11f, 0f), Quaternion.identity);

            // D：立柱深度指示器 + ③ 限位夹
            MeshKit.MakeBox("Column", new Vector3(0.08f, ColumnTop + 0.05f, 0.06f), Paint, Root, new Vector3(ColumnX, (ColumnTop + 0.05f) * 0.5f, -1.14f), true, 0.5f); // 一直立到甲板上
            MeshKit.Make("ColumnScale", MeshKit.Quad(0.04f, ColumnTop - ColumnBottom, new Rect(0, 0, 1, 1)), Mats.Textured("tex_column_scale", new Color(0.92f, 0.9f, 0.84f)), Root,
                new Vector3(ColumnX, (ColumnTop + ColumnBottom) * 0.5f, -1.108f), FaceOut);
            MeshKit.MakeBox("ColumnCapTop", new Vector3(0.05f, 0.012f, 0.02f), Bakelite, Root, new Vector3(ColumnX, ColumnTop + 0.012f, -1.1f), false);
            MeshKit.MakeBox("ColumnCapBottom", new Vector3(0.05f, 0.012f, 0.02f), Bakelite, Root, new Vector3(ColumnX, ColumnBottom - 0.012f, -1.1f), false);
            upClip = MakeClip("UpClip", new Color(0.25f, 0.43f, 0.71f), Control.UpClip);
            downClip = MakeClip("DownClip", new Color(0.78f, 0.15f, 0.15f), Control.DownClip);
            upGrip = upClip.Find("Grip");
            downGrip = downClip.Find("Grip");
            pointer = MeshKit.MakeBox("Pointer", new Vector3(0.056f, 0.012f, 0.014f), Mats.Solid(new Color(0.84f, 0.7f, 0.29f)), Root, new Vector3(ColumnX, ColumnTop, -1.094f), false).transform;
        }

        /// <summary>
        /// 侧板：盖住斜面板和底座之间的三角空当（从旁边看不进去）。在 YZ 平面里，两面都画。
        /// 四个角：面板下沿前面、面板顶上前面、后墙顶、后墙底。
        /// </summary>
        static Mesh SideCheek()
        {
            var top = P(0f, PanelV0 + 0.72f);
            var pts = new[]
            {
                new Vector3(0f, PanelBottom, PanelZ), new Vector3(0f, top.y, top.z),
                new Vector3(0f, PanelBottom + 0.62f, -1.5f), new Vector3(0f, PanelBottom, -1.5f),
            };
            var v = new Vector3[8];
            var uv = new Vector2[8];
            for (int i = 0; i < 4; i++)
            {
                v[i] = v[i + 4] = pts[i];
                uv[i] = uv[i + 4] = new Vector2(pts[i].z, pts[i].y) * 2f;
            }
            var m = new Mesh { name = "Cheek" };
            m.vertices = v;
            m.uv = uv;
            m.triangles = new[] { 0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6 };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        Transform MakeClip(string name, Color c, Control id)
        {
            var t = new GameObject(name).transform;
            t.SetParent(Root, false);
            MeshKit.MakeBox("Clip", new Vector3(0.05f, 0.012f, 0.016f), Mats.Solid(c), t, Vector3.zero, false);
            MeshKit.MakeBox("Grip", new Vector3(0.018f, 0.024f, 0.022f), Bakelite, t, new Vector3(-0.032f, 0f, 0.004f), false);
            MeshKit.MakeBox("Bell", new Vector3(0.006f, 0.006f, 0.004f), Mats.Solid(c), t, new Vector3(0.03f, 0f, 0f), false);
            AddControl(t.gameObject, id, new Vector3(0.09f, 0.03f, 0.04f), new Vector3(-0.01f, 0f, 0.005f));
            return t;
        }

        /// <summary>控件的握点（世界坐标）和用哪只手：面板左半边（玩家的左边）用左手，右半边用右手。</summary>
        public bool Grip(Control c, out Vector3 pos, out bool leftHand)
        {
            Transform t = null;
            leftHand = false;
            switch (c)
            {
                case Control.Knife: t = knifeGrip; leftHand = true; break;
                case Control.Lever: t = leverGrip; leftHand = true; break;
                case Control.Wheel: t = wheelGrip; break;
                case Control.Stop: t = stopCap; break;
                case Control.UpClip: t = upGrip; break;
                case Control.DownClip: t = downGrip; break;
            }
            // 手掌中心在握点前面一点（沿面板法线朝外；立柱上的夹子朝 +Z）
            bool onColumn = c == Control.UpClip || c == Control.DownClip;
            pos = t != null ? t.position + Root.TransformDirection(onColumn ? Vector3.forward : PanelRot * Vector3.forward) * 0.03f : Vector3.zero;
            return t != null;
        }

        /// <summary>两只手不操作时放在控制台下沿（世界坐标）。</summary>
        public Vector3 RestHand(bool left) => Root.TransformPoint(left ? P(-0.3f, 0.86f, 0.07f) : P(0.22f, 0.86f, 0.07f));

        public static float ColumnY(float depth) => Mathf.Lerp(ColumnTop, ColumnBottom, Mathf.Clamp(depth, 0f, WorldLayout.PitDepth) / WorldLayout.PitDepth);

        public static float ColumnDepth(float y) => Mathf.Clamp((ColumnTop - y) / (ColumnTop - ColumnBottom) * WorldLayout.PitDepth, 0f, WorldLayout.PitDepth);

        public Control Pick(Collider c) => c != null && controls.TryGetValue(c, out var id) ? id : Control.None;

        /// <summary>刚拍过 STOP 这类"点一下"的控件：手伸过去按一下再收回（GameRoot 按它摆手）。</summary>
        public Control TapControl { get; private set; }
        public float TapTime { get; private set; } = -10f;
        /// <summary>拖控件时的虚拟指针（屏幕坐标），从准星出发，跟着鼠标移动。</summary>
        public Vector2 VirtualCursor { get; private set; }

        public void ClearHover()
        {
            if (Active == Control.None) Hover = Control.None;
        }

        /// <summary>
        /// 直接对着机器操作（没有特写镜头）：准星对着控件 aimed；canReach = 这只手够得着；handReady = 手已经伸到了。
        /// 按下左键开始操作（手开始伸过去），手到了以后鼠标的移动才拖动控件；松开结束。拖的时候视角冻结（GameRoot 管）。
        /// </summary>
        public void Interact(Camera cam, float dt, Collider aimed, bool canReach, bool handReady)
        {
            if (Active == Control.None) Hover = aimed != null ? Pick(aimed) : Control.None;

            if (GameInput.PrimaryDown && Active == Control.None && Hover != Control.None && canReach)
            {
                Active = Hover;
                dragAccum = 0f;
                VirtualCursor = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
                switch (Active)
                {
                    case Control.Stop:
                        if (!hoist.StopLatched && !hoist.Tripped) hoist.PressStop();
                        else if (hoist.TwistStop()) stopTwist = 1f;
                        else audio.Play("click", Root.position);
                        audio.Play("clunk", Root.position);
                        TapControl = Control.Stop;
                        TapTime = Time.time;
                        Active = Control.None;
                        break;
                    case Control.Wheel:
                        wheelLastScreenAngle = ScreenAngle(cam, wheel.position, VirtualCursor);
                        break;
                    case Control.Lever:
                        leverDragAngle = hoist.Gear * LeverDegPerGear;
                        break;
                }
            }
            if (Active != Control.None && GameInput.PrimaryHeld)
            {
                var md = GameInput.MouseDelta;
                VirtualCursor = new Vector2(Mathf.Clamp(VirtualCursor.x + md.x, 0f, Screen.width), Mathf.Clamp(VirtualCursor.y + md.y, 0f, Screen.height));
                if (!handReady) md = Vector2.zero; // 手还没握上去：先不动
                switch (Active)
                {
                    case Control.Knife:
                        dragAccum += md.y;
                        if (dragAccum > 25f && !hoist.Power) { hoist.SetPower(true); audio.Play("knife", Root.position); dragAccum = 0f; }
                        if (dragAccum < -25f && hoist.Power) { hoist.SetPower(false); audio.Play("knife", Root.position); dragAccum = 0f; }
                        break;
                    case Control.Lever:
                        leverDragAngle = Mathf.Clamp(leverDragAngle + md.y * 0.35f, -3.3f * LeverDegPerGear, 3.3f * LeverDegPerGear);
                        int g = Mathf.Clamp(Mathf.RoundToInt(leverDragAngle / LeverDegPerGear), -3, 3);
                        if (g != hoist.Gear) { hoist.SetGear(g); audio.Play("notch", Root.position); }
                        break;
                    case Control.Wheel:
                        float a = ScreenAngle(cam, wheel.position, VirtualCursor);
                        float d = Mathf.DeltaAngle(wheelLastScreenAngle, a);
                        wheelLastScreenAngle = a;
                        if (!handReady) break;
                        // 屏幕上顺时针 = 角度变小；指针扫过轮心时角度会跳，一帧最多算 45°
                        if (Mathf.Abs(d) > 0.2f) Crank(Mathf.Clamp(-d, -45f, 45f));
                        break;
                    case Control.UpClip:
                    case Control.DownClip:
                        if (!handReady) break;
                        var ray = cam.ScreenPointToRay(VirtualCursor);
                        var plane = new Plane(Root.TransformDirection(Vector3.forward), Root.TransformPoint(new Vector3(ColumnX, 1f, -1.085f)));
                        if (plane.Raycast(ray, out float enter))
                        {
                            float y = Root.InverseTransformPoint(ray.GetPoint(enter)).y;
                            float depth = Hoist.SnapClip(ColumnDepth(y));
                            float before = Active == Control.UpClip ? hoist.UpClipDepth : hoist.DownClipDepth;
                            if (Active == Control.UpClip) hoist.SetUpClip(depth); else hoist.SetDownClip(depth);
                            if (Mathf.Abs(before - depth) > 0.01f && Mathf.Abs(Mathf.Repeat(depth, 5f)) < 0.01f) audio.Play("tick", Root.position);
                        }
                        break;
                }
            }
            if (GameInput.PrimaryUp || !GameInput.PrimaryHeld) Active = Control.None;

            // 滚轮：精细调（够得着才行；手轻点一下）
            int sc = GameInput.ScrollSteps;
            if (sc != 0 && canReach && Active == Control.None)
            {
                switch (Hover)
                {
                    case Control.Wheel: Crank(sc * WheelTickDeg); break;
                    case Control.Lever: hoist.SetGear(hoist.Gear + sc); audio.Play("notch", Root.position); break;
                    case Control.UpClip: hoist.SetUpClip(hoist.UpClipDepth - sc * 0.5f); audio.Play("tick", Root.position); break;
                    case Control.DownClip: hoist.SetDownClip(hoist.DownClipDepth - sc * 0.5f); audio.Play("tick", Root.position); break;
                }
                if (Hover != Control.None && Hover != Control.Stop) { TapControl = Hover; TapTime = Time.time; }
            }
        }

        /// <summary>摇手轮 deg 度（+ = 顺时针 = 往上）。摇进去多少，手轮就转多少；锁死 / 摇不动时不转。</summary>
        void Crank(float deg)
        {
            if (!hoist.JogEngaged) { WheelLocked(); return; }
            float got = hoist.JogBy(deg / 360f * Hoist.JogPerTurn);
            float gotDeg = got / Hoist.JogPerTurn * 360f;
            if (Mathf.Abs(gotDeg) < 1e-3f) return; // 摇柄领先太多（稳车跟不上）或顶到限位夹
            wheelAngle += gotDeg;
            wheelTickAccum += gotDeg;
            while (Mathf.Abs(wheelTickAccum) >= WheelTickDeg)
            {
                wheelTickAccum -= Mathf.Sign(wheelTickAccum) * WheelTickDeg;
                audio.Play("ratchet", Root.position, 0.45f);
            }
        }

        void WheelLocked()
        {
            if (Time.time - wheelLockedTime < 2f) return;
            wheelLockedTime = Time.time;
            audio.Play("clunk", Root.position, 0.5f, 1.4f);
            string why = hoist.Gear != 0 ? Loc.T("The wheel is locked: bring the lever back to 0.")
                : !hoist.Power ? Loc.T("The wheel is locked: the power is off.")
                : hoist.StopLatched || hoist.Tripped ? Loc.T("The wheel is locked: reset STOP first.")
                : Loc.T("The wheel is locked until the winches have stopped.");
            Message?.Invoke(why);
        }

        static float ScreenAngle(Camera cam, Vector3 world, Vector2 m)
        {
            var c = cam.WorldToScreenPoint(world);
            return Mathf.Atan2(m.y - c.y, m.x - c.x) * Mathf.Rad2Deg;
        }

        /// <summary>每帧按提升机状态更新指针、灯、计数器、手柄位置。</summary>
        public void Refresh(float dt, float time)
        {
            for (int g = 0; g < 4; g++)
            {
                int c = GaugeCorner[g];
                float load = hoist.Snapped[c] ? 0f : hoist.Load[c];
                float target = -135f + 270f * Mathf.Clamp(load, 0f, 1.55f) / 1.5f;
                // 指针有一点惯性和抖动（电机在转时抖得多）
                float jitter = hoist.Motoring ? Mathf.Sin(time * 37f + g * 2f) * 1.2f : 0f;
                needleAngle[g] = Mathf.Lerp(needleAngle[g], target + jitter, 1f - Mathf.Exp(-dt * 6f));
                needles[g].localRotation = PanelRot * Quaternion.Euler(0f, 0f, needleAngle[g]);

                float heat = hoist.Power ? hoist.Heat[c] : 0f;
                float level = heat < 0.05f ? 0f : 0.2f + 0.8f * heat;
                if (heat > 0.8f && !(hoist.Tripped && hoist.TripCorner == c)) level *= (Mathf.Sin(time * 14f) > 0f ? 1f : 0.2f);
                if (hoist.Tripped && hoist.TripCorner == c) level = 1.2f;
                if (hoist.Snapped[c]) level = Mathf.Sin(time * 4f) > 0 ? 1.2f : 0f;
                Mats.SetEmission(lamps[g], new Color(1f, 0.62f, 0.1f) * (level * 2.5f));
            }
            Mats.SetEmission(powerLamp, hoist.Power ? new Color(0.3f, 1f, 0.35f) * 1.6f : Color.black);

            // 计数器：4 位米 + 1 位红色小数（0.1 m）
            float depth = Mathf.Max(0f, hoist.Depth);
            float tenths = depth * 10f;
            float[] pos = new float[5];
            float rest = tenths;
            float carry = Mathf.Repeat(rest, 10f); // 最低位连续转
            pos[4] = carry;
            float frac = carry > 9f ? carry - 9f : 0f; // 进位：最后 0.1 那段带着上一位一起转
            long whole = (long)Mathf.Floor(tenths / 10f);
            for (int d = 3; d >= 0; d--)
            {
                long digit = whole % 10;
                pos[d] = digit + frac;
                frac = digit == 9 ? frac : 0f;
                whole /= 10;
            }
            for (int d = 0; d < 5; d++)
                digits[d].SetTextureOffset("_BaseMap", new Vector2(0f, 1f - (pos[d] + 1f) / 11f));

            // 立柱：指针、两个夹子
            pointer.localPosition = new Vector3(ColumnX, ColumnY(hoist.Depth), -1.094f);
            upClip.localPosition = new Vector3(ColumnX + 0.004f, ColumnY(hoist.UpClipDepth), -1.088f);
            downClip.localPosition = new Vector3(ColumnX + 0.004f, ColumnY(hoist.DownClipDepth), -1.088f);

            // 手柄 / 闸刀 / 手轮 / STOP
            float leverTarget = Active == Control.Lever ? leverDragAngle : hoist.Gear * LeverDegPerGear;
            leverAngle = Mathf.Lerp(leverAngle, leverTarget, 1f - Mathf.Exp(-dt * 18f));
            lever.localRotation = PanelRot * Quaternion.Euler(-leverAngle, 0f, 0f);
            knifeAngle = Mathf.MoveTowards(knifeAngle, hoist.Power ? 0f : 100f, dt * 600f);
            knife.localRotation = PanelRot * Quaternion.Euler(knifeAngle, 0f, 0f);
            wheel.localRotation = PanelRot * Quaternion.Euler(0f, 0f, wheelAngle);
            stopTwist = Mathf.MoveTowards(stopTwist, 0f, dt * 3f);
            stopCap.localPosition = P(0.31f, 1.205f, hoist.StopLatched ? 0.036f : 0.05f);
            stopCap.localRotation = PanelRot * Quaternion.Euler(0f, 0f, stopTwist * 40f);

            // 铅锤：总是指向世界的正下方，带一点摆
            var localDown = Root.InverseTransformDirection(Vector3.down); // 铅锤挂在 Root 下，按控制台自己的坐标算
            float tx = Mathf.Atan2(-localDown.z, -localDown.y) * Mathf.Rad2Deg;
            float tz = Mathf.Atan2(localDown.x, -localDown.y) * Mathf.Rad2Deg;
            plumbAngleX = Mathf.Lerp(plumbAngleX, tx, 1f - Mathf.Exp(-dt * 4f));
            plumbAngleZ = Mathf.Lerp(plumbAngleZ, tz, 1f - Mathf.Exp(-dt * 4f));
            plumb.localRotation = Quaternion.Euler(plumbAngleX, 0f, plumbAngleZ);
        }
    }
}
