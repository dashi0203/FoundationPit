using System.Collections.Generic;
using FoundationPit.Sim;
using UnityEngine;
using UnityEngine.SceneManagement;
#if UNITY_2023_1_OR_NEWER
using PhysMat = UnityEngine.PhysicsMaterial;
using PhysMatCombine = UnityEngine.PhysicsMaterialCombine;
#else
using PhysMat = UnityEngine.PhysicMaterial;
using PhysMatCombine = UnityEngine.PhysicMaterialCombine;
#endif

namespace FoundationPit.Game
{
    /// <summary>平台上的一件刚体货。</summary>
    public sealed class PhysCargo
    {
        public int Uid;
        public ItemDef Def;
        public float Damage;
        public int StrapGroup = -1;     // ≥ 0 = 被一条绑带锁在甲板上（和同一堆的货一起）
        public int Rot;                 // 放下时的 90° 档（只用来记，之后怎么转由物理决定）
        public Rigidbody Body;          // 在局部物理场景里
        public Transform Visual;        // 在主场景里，挂在平台下面，每帧拷贝 Body 的姿态
        public GameObject StrapMark;
        internal bool wasSleeping;
        internal Vector3 gAtSleep;
        public bool Strapped => StrapGroup >= 0;
    }

    public enum PhysEventKind { Hit, Damaged, FellOut, RailBroken }

    /// <summary>护栏：只有 10 cm 踢脚板（没有护栏，HoistLab 默认）/ 照模型的管子护栏 / 一整圈实心墙（对比用）。</summary>
    public enum RailStyle { ToeOnly, Pipe, Solid }

    /// <summary>一段会断的护栏（两根立柱之间的踢脚板 / 中横杆 / 扶手）：耐久在 Sim.RailPart，碰撞体在局部物理场景，画面挂在平台下面。</summary>
    public sealed class RailSeg
    {
        public RailPart Part;
        public Collider Col;
        public GameObject Visual;
        public Vector3 Center, Size;    // 平台局部坐标
    }

    public struct PhysEvent
    {
        public PhysEventKind Kind;
        public PhysCargo Cargo;
        public RailSeg Rail;            // RailBroken：断的是哪一段
        public float Amount;            // Hit：冲量（N·s）；Damaged：这次的损坏
        public Vector3 Local;           // 平台局部坐标
    }

    /// <summary>挂在主场景的货物画面上（带一个碰撞体：人能站上去、会被挡住、准星打得到），找回是哪件货。</summary>
    public sealed class CargoProxyTag : MonoBehaviour
    {
        public PhysCargo Owner;
    }

    /// <summary>挂在局部物理场景里的刚体上，把碰撞交回 PlatformPhysics。</summary>
    public sealed class CargoBodyTag : MonoBehaviour
    {
        public PhysCargo Owner;
        public PlatformPhysics Sys;
        void OnCollisionEnter(Collision c) => Sys?.OnHit(Owner, c);
        void OnCollisionStay(Collision c) => Sys?.OnStay(Owner, c);
    }

    /// <summary>
    /// 平台上的货：真实刚体，在一个**独立的局部物理场景**里模拟（2026-12-01 用户定，取代"网格是唯一真实的状态"）。
    ///  - 局部场景的坐标 = 平台局部坐标：甲板、护栏、门、控制台在这里永远不动，平台怎么动都不会抖、不会穿模；
    ///  - 平台的运动换成"等效重力"加在每件货上：g_eff = R⁻¹ · (g − a_平台)，再加转动带来的惯性力
    ///    （−ω̇×r − ω×(ω×r) − 2ω×v）；倾斜、竖直弹跳、横向晃动、撞停靠平台的冲击全在里面；
    ///  - 放：拿在手里时按 0.125 m 网格吸附、转 90°，可以叠在别的货顶上；落点用精确重叠检测；松手的那一刻变成刚体，
    ///    之后不会自动吸回网格；
    ///  - 绑带：把一件货和压在它上面的那一堆锁在甲板上（一条带子一堆），解开就恢复自由；
    ///  - 结霜（Frost 0..1）：甲板和货的摩擦变小，暴风雪天没绑的货会溜；
    ///  - 撞击：货砸到甲板 / 护栏的冲量交给 Hoist（弹跳、倾斜、表盘冲击）；易碎货按自己受到的冲击损坏；
    ///  - 停稳了的货睡着以后，只要等效重力没明显变化就不再加力（省事、也不会慢慢蠕动）。
    /// 主场景里只有画面（挂在平台下面）；游戏里接入时，主场景还要给货加碰撞体（人能站上去、挡人）。
    /// </summary>
    public sealed class PlatformPhysics
    {
        public const float Sub = 0.125f;                       // 摆放吸附格
        /// <summary>甲板一边有多少个 0.125 m 小格（3 m = 24，2 m = 16，1.5 m = 12）。</summary>
        public readonly int N;
        public const float MaxStackHeight = 2.2f;              // 叠到头顶上一点为止（木板搭在扶手上再往上放）
        public const int Overhang = 16;                        // 护栏以上最多伸出平台外面 2 m（16 个 0.125 m）；前边（坑壁那面）不能伸
        public const float RailHeight = 1.1f;
        public const int MaxStraps = PlatformCargo.MaxStraps;
        /// <summary>平台半宽（默认 1.5 = 3 × 3 m；HoistLab 可以换小）。</summary>
        public readonly float Half;
        const float Margin = 0.006f;                           // 碰撞盒比吸附格每边小一点，挨着放不会互相挤

        readonly Scene scene;
        readonly PhysicsScene ps;
        readonly Transform view;                               // 主场景里的平台（画面挂在它下面）
        readonly GameObject staticRoot;
        readonly GameObject gateRoot, solidRails, pipeRails, gateSolid, gatePipe, toeRails;
        readonly Transform toeVisuals;
        readonly Collider[] ropeCols = new Collider[4];
        RailStyle style = RailStyle.Pipe;
        public const float ToeHeight = 0.1f;
        readonly Transform railVisuals;
        public readonly List<RailSeg> Rails = new List<RailSeg>();
        readonly Dictionary<Collider, RailSeg> railByCol = new Dictionary<Collider, RailSeg>();
        int railLevel;
        float lastDt = 1f / 120f;
        readonly Rigidbody playerProxy;
        readonly PhysMat deckMat;
        readonly Dictionary<ItemDef, PhysMat> itemMats = new Dictionary<ItemDef, PhysMat>();
        readonly HashSet<Collider> statics = new HashSet<Collider>();
        public readonly List<PhysCargo> Items = new List<PhysCargo>();
        public readonly List<PhysEvent> Events = new List<PhysEvent>();
        readonly Collider[] overlap = new Collider[16];
        readonly RaycastHit[] castHits = new RaycastHit[32];

        /// <summary>竖着穿过平台上方的东西（吊缆、稳绳、灯柱、控制电缆）。</summary>
        static bool IsThinObstacle(Collider c) => c.name.StartsWith("Rope") || c.name.StartsWith("Lamp");
        int nextUid = 1, nextStrap = 1;
        Quaternion prevRot = Quaternion.identity;
        Vector3 prevOmega;
        bool hasPrev;
        float frost;

        /// <summary>上一步的等效重力（平台局部坐标，m/s²）。</summary>
        public Vector3 GEff { get; private set; } = new Vector3(0f, -Hoist.G, 0f);

        public PlatformPhysics(Transform platformView, string sceneName = "PlatformPhysics", float half = WorldLayout.PlatformHalf)
        {
            Half = half;
            N = Mathf.RoundToInt(2f * half / Sub);
            view = platformView;
            scene = SceneManager.CreateScene(sceneName + "_" + Random.Range(0, 1 << 30), new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            ps = scene.GetPhysicsScene();

            deckMat = NewMat("Deck", 1f);
            staticRoot = new GameObject("PlatformStatic");
            SceneManager.MoveGameObjectToScene(staticRoot, scene);
            // 甲板（上表面 y = 0）
            AddStatic("Deck", new Vector3(0f, -0.125f, 0f), new Vector3(2f * Half + 0.2f, 0.25f, 2f * Half + 0.2f));
            // 护栏：照平台模型（Tools/ArtGen/assets_core.py 的 railing）—— 管子：踢脚板 0.1 m、中横杆 0.55 m、扶手 1.1 m，
            // 立柱每 0.75 m；中间是空的，矮的货可能翻过踢脚板从中横杆底下掉出去，叠高的从两根横杆之间 / 扶手上面滑出去。
            // 内表面正好在 ±1.5（吸附格贴边也不会和护栏挤）。SolidRails = true 换回一整圈实心墙（对比用）。
            // 画面也由这里按段搭（会断的那几段要能单独藏起来）；平台模型自己的护栏用 HoistView.HideModelRails 藏掉
            railVisuals = new GameObject("RailVisuals").transform;
            railVisuals.SetParent(view, false);
            pipeRails = Group("PipeRails");
            PipeRun(pipeRails, 0, new Vector3(-Half, 0f, -Half), new Vector3(Half, 0f, -Half), Vector3.back, true, true);
            PipeRun(pipeRails, 1, new Vector3(Half, 0f, -Half), new Vector3(Half, 0f, Half), Vector3.right, false, true);
            PipeRun(pipeRails, 2, new Vector3(-Half, 0f, -Half), new Vector3(-Half, 0f, Half), Vector3.left, false, true);
            PipeRun(pipeRails, 3, new Vector3(0.52f, 0f, Half), new Vector3(Half, 0f, Half), Vector3.forward, true, false);
            PipeRun(pipeRails, 4, new Vector3(-Half, 0f, Half), new Vector3(-0.52f, 0f, Half), Vector3.forward, false, true);
            solidRails = Group("SolidRails");
            const float t = 0.06f, h = RailHeight;
            AddStatic("RailBack", new Vector3(0f, h * 0.5f, -Half - t * 0.5f), new Vector3(2f * Half + 2f * t, h, t), solidRails);
            AddStatic("RailLeft", new Vector3(Half + t * 0.5f, h * 0.5f, 0f), new Vector3(t, h, 2f * Half + 2f * t), solidRails);
            AddStatic("RailRight", new Vector3(-Half - t * 0.5f, h * 0.5f, 0f), new Vector3(t, h, 2f * Half + 2f * t), solidRails);
            AddStatic("RailFrontL", new Vector3(1f + t * 0.5f, h * 0.5f, Half + t * 0.5f), new Vector3(1f + t, h, t), solidRails);
            AddStatic("RailFrontR", new Vector3(-1f - t * 0.5f, h * 0.5f, Half + t * 0.5f), new Vector3(1f + t, h, t), solidRails);
            // 护栏门：和 HoistView 的门一样，横杆 0.55 / 1.07 m + 踢脚板
            gateRoot = Group("Gate");
            gatePipe = Group("GatePipe", gateRoot);
            AddStatic("GateToe", new Vector3(0f, 0.06f, Half + 0.006f), new Vector3(1f, 0.1f, 0.012f), gatePipe);
            AddStatic("GateMid", new Vector3(0f, 0.55f, Half + 0.025f), new Vector3(1f, 0.05f, 0.05f), gatePipe);
            AddStatic("GateTop", new Vector3(0f, 1.07f, Half + 0.025f), new Vector3(1f, 0.05f, 0.05f), gatePipe);
            gateSolid = Group("GateSolid", gateRoot);
            AddStatic("Gate", new Vector3(0f, h * 0.5f, Half + t * 0.5f), new Vector3(1f, h, t), gateSolid);
            // 只有踢脚板：一圈 10 cm 高的挡板（连前边也是，没有门），人一步就跨过去
            toeRails = Group("ToeRails");
            toeVisuals = new GameObject("ToeVisuals").transform;
            toeVisuals.SetParent(view, false);
            foreach (var (c, sz) in new[]
            {
                (new Vector3(0f, 0.06f, -Half - 0.006f), new Vector3(2f * Half + 0.024f, ToeHeight, 0.012f)),
                (new Vector3(0f, 0.06f, Half + 0.006f), new Vector3(2f * Half + 0.024f, ToeHeight, 0.012f)),
                (new Vector3(Half + 0.006f, 0.06f, 0f), new Vector3(0.012f, ToeHeight, 2f * Half)),
                (new Vector3(-Half - 0.006f, 0.06f, 0f), new Vector3(0.012f, ToeHeight, 2f * Half)),
            })
            {
                AddStatic("ToeBoard", c, sz, toeRails);
                MeshKit.MakeBox("ToeBoard", sz, RailMat, toeVisuals, c, false);
            }
            // 控制台：−X 边中间（PlatformCargo.IsConsoleCell 同一个位置）
            AddStatic("Console", new Vector3(-Half + 0.225f, 0.72f, 0f), new Vector3(0.45f, 1.44f, 1.0f));
            // 平台上方竖着穿过的东西：伸出去的木板和叠高的货不能压过去（会被挡住）
            for (int c = 0; c < 4; c++) // 四角吊缆：从吊耳一直往上
                ropeCols[c] = AddStatic("RopeCorner", Vector3.zero, new Vector3(0.05f, 6f, 0.05f)); // 位置跟着护栏样式（PlaceRopes）
            for (int sgn = -1; sgn <= 1; sgn += 2) // 稳绳：左右两边中点外侧，从上到下贯穿
            {
                AddStatic("RopeGuide", new Vector3(sgn * (Half + 0.25f), 3f, 0f), new Vector3(0.04f, 8f, 0.04f));
                // 后边两角的灯柱：立在甲板框架外侧（不占甲板格子），从框架底一直到 2.3 m（和 HoistView 一致）
                AddStatic("LampPole", new Vector3(sgn * (Half - 0.15f), 1.025f, -Half - 0.05f), new Vector3(0.06f, 2.55f, 0.06f));
                AddStatic("LampHead", new Vector3(sgn * (Half - 0.15f), 2.35f, -Half + 0.02f), new Vector3(0.25f, 0.2f, 0.18f));
            }
            AddStatic("RopeCable", new Vector3(-Half + 0.1f, 1.6f + 2.4f, -0.3f), new Vector3(0.03f, 4.8f, 0.03f)); // 控制电缆：从控制台顶上往上
            Style = RailStyle.Pipe; // 默认照模型的管子护栏（HoistLab 会换成只有踢脚板）

            // 站在平台上的人（运动学胶囊）：滑过来的货会被人挡住
            var p = new GameObject("PlayerProxy");
            SceneManager.MoveGameObjectToScene(p, scene);
            var cap = p.AddComponent<CapsuleCollider>();
            // 从脚底往上 0.15 m 才开始：人站在箱子上时胶囊不会插进箱子里把它挤开；侧面照样挡住滑过来的货
            cap.radius = 0.27f;
            cap.height = 1.6f;
            cap.center = new Vector3(0f, 0.95f, 0f);
            playerProxy = p.AddComponent<Rigidbody>();
            playerProxy.isKinematic = true;
            playerProxy.position = new Vector3(0f, -50f, 0f);
        }

        GameObject Group(string name, GameObject parent = null)
        {
            var g = new GameObject(name);
            g.transform.SetParent((parent != null ? parent : staticRoot).transform, false);
            return g;
        }

        Material RailMat => Mats.Textured("tex_paint_yellow", new Color(0.78f, 0.62f, 0.12f), railLevel == 0 ? 1f : (railLevel == 1 ? 0.7f : 0.5f));

        /// <summary>
        /// 一段管子护栏（a → b 沿甲板边，outward = 往外）：每 0.75 m 一根立柱（不会断），立柱之间每一跨的
        /// 扶手 / 中横杆 / 踢脚板各是一段 RailSeg（会断）。都放在边线外侧，内表面正好在 ±1.5。
        /// </summary>
        void PipeRun(GameObject parent, int side, Vector3 a, Vector3 b, Vector3 outward, bool postA, bool postB)
        {
            const float post = 0.045f, rail = 0.045f, mid = 0.036f, toe = 0.1f, toeT = 0.012f;
            var d = b - a;
            float len = d.magnitude;
            bool alongX = Mathf.Abs(d.x) > Mathf.Abs(d.z);
            Vector3 Size(float l, float hgt, float thick) => alongX ? new Vector3(l, hgt, thick) : new Vector3(thick, hgt, l);
            int n = Mathf.Max(1, Mathf.RoundToInt(len / 0.75f));
            float spanLen = len / n;
            for (int k = 0; k < n; k++)
            {
                var c = a + d * ((k + 0.5f) / n);
                AddRail(parent, side, k, RailPartKind.Top, c + outward * (rail * 0.5f) + Vector3.up * (RailHeight - rail * 0.5f), Size(spanLen, rail, rail));
                AddRail(parent, side, k, RailPartKind.Mid, c + outward * (rail * 0.5f) + Vector3.up * (RailHeight * 0.5f), Size(spanLen - post, mid, mid));
                AddRail(parent, side, k, RailPartKind.Toe, c + outward * (toeT * 0.5f) + Vector3.up * (toe * 0.5f + 0.01f), Size(spanLen - post, toe, toeT));
            }
            for (int i = 0; i <= n; i++)
            {
                if ((i == 0 && !postA) || (i == n && !postB)) continue;
                bool corner = (i == 0 || i == n) && !(side >= 3 && ((side == 3 && i == 0) || (side == 4 && i == n)));
                float pw = corner ? 0.06f : post;
                var p = a + d * (i / (float)n) + outward * (pw * 0.5f);
                AddStatic("Post", p + Vector3.up * (RailHeight * 0.5f), new Vector3(pw, RailHeight, pw), parent);
                MeshKit.MakeBox("Post", new Vector3(pw, RailHeight, pw), RailMat, railVisuals, p + Vector3.up * (RailHeight * 0.5f), false);
            }
        }

        void AddRail(GameObject parent, int side, int span, RailPartKind kind, Vector3 center, Vector3 size)
        {
            var col = AddStatic(kind.ToString(), center, size, parent);
            var seg = new RailSeg
            {
                Part = new RailPart { Kind = kind, Side = side, Span = span },
                Col = col,
                Visual = MeshKit.MakeBox("Rail" + kind, size, RailMat, railVisuals, center, false),
                Center = center,
                Size = size,
            };
            Rails.Add(seg);
            railByCol[col] = seg;
        }

        /// <summary>这个碰撞体是不是一段会断的护栏（准星显示耐久用）。</summary>
        public RailSeg RailAt(Collider c) => c != null && railByCol.TryGetValue(c, out var seg) ? seg : null;

        /// <summary>护栏等级：0 旧的锈管子，1 加固，2 钢板网（见 RailRules）。换等级不回血，要修就 RepairRails。</summary>
        public int RailLevel
        {
            get => railLevel;
            set
            {
                railLevel = Mathf.Clamp(value, 0, RailRules.MaxLevel);
                var m = RailMat;
                foreach (Transform t in railVisuals)
                    foreach (var r in t.GetComponentsInChildren<Renderer>(true)) r.sharedMaterial = m;
            }
        }

        public int RailsBroken
        {
            get
            {
                int n = 0;
                foreach (var r in Rails) if (r.Part.Broken) n++;
                return n;
            }
        }

        /// <summary>全部修好（满耐久、碰撞体和画面都回来）。</summary>
        public void RepairRails()
        {
            foreach (var r in Rails)
            {
                r.Part.Health = 1f;
                r.Col.enabled = true;
                r.Visual.SetActive(true);
            }
        }

        void BreakRail(RailSeg seg)
        {
            seg.Col.enabled = false;
            seg.Visual.SetActive(false);
            Events.Add(new PhysEvent { Kind = PhysEventKind.RailBroken, Rail = seg, Local = seg.Center });
        }

        Collider AddStatic(string name, Vector3 center, Vector3 size, GameObject parent = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent((parent != null ? parent : staticRoot).transform, false);
            go.transform.localPosition = center;
            var bc = go.AddComponent<BoxCollider>();
            bc.size = size;
            bc.sharedMaterial = deckMat;
            statics.Add(bc);
            return bc;
        }

        static PhysMat NewMat(string name, float mu)
        {
            return new PhysMat(name)
            {
                staticFriction = mu,
                dynamicFriction = mu * 0.85f,
                bounciness = 0.05f,
                frictionCombine = PhysMatCombine.Minimum,
                bounceCombine = PhysMatCombine.Minimum,
            };
        }

        // ---------------- 状态 ----------------

        public bool GateOpen
        {
            get => !gateRoot.activeSelf;
            set => gateRoot.SetActive(!value);
        }

        /// <summary>护栏样式。ToeOnly = 没有护栏，只有一圈 10 cm 踢脚板（没有门、货靠边就真的会掉下去，2026-12-01 用户定试这个）。</summary>
        public RailStyle Style
        {
            get => style;
            set
            {
                style = value;
                solidRails.SetActive(value == RailStyle.Solid);
                pipeRails.SetActive(value == RailStyle.Pipe);
                toeRails.SetActive(value == RailStyle.ToeOnly);
                gateRoot.SetActive(value != RailStyle.ToeOnly);
                gateSolid.SetActive(value == RailStyle.Solid);
                gatePipe.SetActive(value == RailStyle.Pipe);
                railVisuals.gameObject.SetActive(value != RailStyle.ToeOnly);
                toeVisuals.gameObject.SetActive(value == RailStyle.ToeOnly);
                PlaceRopes();
            }
        }

        public bool HasRails => style != RailStyle.ToeOnly;

        /// <summary>吊缆：有护栏时挂在角柱顶（1.1 m）往上；没有护栏时挂在甲板四角外侧的吊耳上（不挡角上的格子）。</summary>
        void PlaceRopes()
        {
            for (int c = 0; c < 4; c++)
            {
                float sx = Mathf.Sign(Hoist.CornerX[c]), sz = Mathf.Sign(Hoist.CornerZ[c]);
                var col = (BoxCollider)ropeCols[c];
                if (HasRails) col.transform.localPosition = new Vector3(sx * Half, 1.1f + 3f, sz * Half);
                else col.transform.localPosition = new Vector3(sx * (Half + 0.05f), 0.05f + 3.5f, sz * (Half + 0.05f));
                col.size = new Vector3(0.05f, HasRails ? 6f : 7f, 0.05f);
            }
        }

        /// <summary>旧接口：true = 实心护栏。</summary>
        public bool SolidRails
        {
            get => style == RailStyle.Solid;
            set => Style = value ? RailStyle.Solid : RailStyle.Pipe;
        }

        /// <summary>甲板结霜 0..1：摩擦系数乘 1 → 0.45（铜缆盘 0.30 → 0.14）。</summary>
        public float Frost
        {
            get => frost;
            set
            {
                frost = Mathf.Clamp01(value);
                float k = FrictionScale;
                deckMat.staticFriction = k;
                deckMat.dynamicFriction = k * 0.85f;
                foreach (var kv in itemMats)
                {
                    kv.Value.staticFriction = kv.Key.Friction * k;
                    kv.Value.dynamicFriction = kv.Key.Friction * k * 0.85f;
                }
            }
        }

        public float FrictionScale => Mathf.Lerp(1f, 0.45f, frost);

        public int StrapsUsed
        {
            get
            {
                var groups = new HashSet<int>();
                foreach (var c in Items) if (c.StrapGroup >= 0) groups.Add(c.StrapGroup);
                return groups.Count;
            }
        }

        /// <summary>站在平台上的人（平台局部坐标）；不在平台上传 null。</summary>
        public void SetPlayer(Vector3? local)
        {
            playerProxy.MovePosition(local ?? new Vector3(0f, -50f, 0f));
        }

        PhysCargo weightOn;
        Vector3 weightAt;
        float weightMass;

        /// <summary>人站在某件货上（木板、箱子）：下一步把人的体重按等效重力压在那一点上（站到木板伸出去的那头，它就会翘）。null = 没站在货上。</summary>
        public void PlayerWeight(PhysCargo c, Vector3 localPoint, float mass)
        {
            weightOn = c;
            weightAt = localPoint;
            weightMass = mass;
        }

        /// <summary>主场景的碰撞体 → 是哪件货（不是货返回 null）。</summary>
        public static PhysCargo FromProxy(Collider c) => c != null ? c.GetComponentInParent<CargoProxyTag>()?.Owner : null;

        /// <summary>拿在手上的那份画面（没有碰撞体，挂在 parent 下面，原点在底面中心）。</summary>
        public Transform MakeHandVisual(ItemDef def, Transform parent) => BuildVisual(def, Vector3.zero, Quaternion.identity, parent);

        // ---------------- 放 / 拿 ----------------

        public static void Footprint(ItemDef def, int rot, out int w, out int d)
        {
            int sx = def.SubSizeX, sz = def.SubSizeZ; // 0.125 m 一格
            w = rot % 2 == 0 ? sx : sz;
            d = rot % 2 == 0 ? sz : sx;
        }

        /// <summary>
        /// 拿着货对准平台（aim = 平台局部坐标里准星打中的点）：吸附到 0.125 m 网格，往下找落脚面（甲板或别的货的顶），
        /// 检查会不会撞到别的东西。pos = 放下以后底面中心，rotation = 90° 档。返回 false 时 pos 仍然给出（画红色线框）。
        /// </summary>
        public bool PlacementPose(ItemDef def, int rot, Vector3 aim, out Vector3 pos, out Quaternion rotation, out string why) =>
            PlacementPose(def, rot * 90f, aim, out pos, out rotation, out why);

        /// <summary>
        /// 拿着货对准平台（aim = 平台局部坐标里准星打中的点），yawDeg = 朝向（R 点一下转 90°，按住慢慢转）。
        /// 朝向是 90° 的倍数时按 0.125 m 网格让边对齐；别的角度时中心对齐到 0.125 m（斜着架到扶手上用）。
        /// 往下找落脚面（甲板、扶手、别的货的顶），检查会不会撞到别的东西。pos = 放下以后底面中心。
        /// 返回 false 时 pos / rotation 仍然给出（画红色线框）。
        /// </summary>
        public bool PlacementPose(ItemDef def, float yawDeg, Vector3 aim, out Vector3 pos, out Quaternion rotation, out string why)
        {
            yawDeg = Mathf.Repeat(yawDeg, 360f);
            float ex = def.SubSizeX * Sub * 0.5f, ez = def.SubSizeZ * Sub * 0.5f; // 货自己坐标里的半长 / 半宽
            float cx, cz;
            float snapped = Mathf.Round(yawDeg / 90f) * 90f;
            if (Mathf.Abs(yawDeg - snapped) < 0.5f)
            {
                yawDeg = snapped;
                int rot = Mathf.RoundToInt(snapped / 90f) % 4;
                Footprint(def, rot, out int w, out int d);
                int i0 = Mathf.Clamp(Mathf.RoundToInt((aim.x + Half) / Sub - w * 0.5f), -Overhang, N - w + Overhang);
                int j0 = Mathf.Clamp(Mathf.RoundToInt((aim.z + Half) / Sub - d * 0.5f), -Overhang, N - d);
                cx = -Half + (i0 + w * 0.5f) * Sub;
                cz = -Half + (j0 + d * 0.5f) * Sub;
            }
            else
            {
                cx = Mathf.Round((aim.x + Half) / Sub) * Sub - Half;
                cz = Mathf.Round((aim.z + Half) / Sub) * Sub - Half;
            }
            rotation = Quaternion.Euler(0f, yawDeg, 0f);
            // 转过以后四个角的范围：前边（坑壁那面）不能伸出去，别的边最多伸出 2 m —— 超了就往回挪
            float rx = 0f, rz = 0f;
            for (int k = 0; k < 4; k++)
            {
                var corner = rotation * new Vector3((k & 1) == 0 ? -ex : ex, 0f, (k & 2) == 0 ? -ez : ez);
                rx = Mathf.Max(rx, Mathf.Abs(corner.x));
                rz = Mathf.Max(rz, Mathf.Abs(corner.z));
            }
            float lim = Half + Overhang * Sub;
            cx = Mathf.Clamp(cx, -lim + rx, lim - rx);
            cz = Mathf.Clamp(cz, -lim + rz, Half - rz);
            bool inside = cx - rx >= -Half - 0.001f && cx + rx <= Half + 0.001f && cz - rz >= -Half - 0.001f && cz + rz <= Half + 0.001f;

            var half = new Vector3(ex - Margin * 2f, 0.004f, ez - Margin * 2f);
            // 从准星打中的那个面稍上一点往下找落脚面（瞄木板底下的甲板就放甲板上，塞得进木板下面；瞄箱子顶就叠上去）。
            // 之前是从 3 m 高处往下找，第一个碰到的面就是落点，上面架了木板以后底下怎么都放不进去（2026-12-01 用户反馈）。
            // 想"从上面扔下去叠到最高处"就把 aim.y 给高（一键装车 / 叠周转箱这么用）。
            float top = Mathf.Min(aim.y + 0.06f, MaxStackHeight + 0.5f);
            float baseY = 0f;
            why = null;
            // 往下找落脚面：吊缆、稳绳、灯柱、控制电缆是竖着穿过的，不能当落脚面，也不能挡住它下面的格子
            // （之前第一个碰到灯柱就判"挡住了"，灯柱下面的角怎么都放不了 —— 2026-12-01 用户反馈）；真撞不撞到它们由下面的重叠检测管
            int nh = ps.BoxCast(new Vector3(cx, top, cz), half, Vector3.down, castHits, rotation, top + 0.5f, ~0, QueryTriggerInteraction.Ignore);
            bool rest = false;
            RaycastHit hit = default;
            for (int k = 0; k < nh; k++)
            {
                var hc = castHits[k].collider;
                if (hc == null || IsThinObstacle(hc) || castHits[k].distance <= 0f) continue;
                if (!rest || castHits[k].distance < hit.distance) { hit = castHits[k]; rest = true; }
            }
            if (rest)
            {
                baseY = top - half.y - hit.distance;
                if (hit.collider == playerProxy.GetComponent<Collider>()) why = Loc.T("Someone is standing there");
                else if (hit.collider.name == "Console") why = Loc.T("Can't put it on that");
                // 护栏（扶手、立柱、门）可以当支撑：木板就是搭在扶手上的
            }
            pos = new Vector3(cx, baseY + 0.003f, cz);
            if (why != null) return false;
            if (!rest) { why = Loc.T("Nothing to rest it on"); return false; }
            // 伸出平台外面：有护栏时要在护栏以上；没有护栏时只要不贴着甲板（踢脚板以上，比如木板架在箱子上）
            if (!inside && baseY < (HasRails ? RailHeight : ToeHeight) - 0.02f) { why = Loc.T(HasRails ? "Outside the platform: only above the rails" : "Outside the platform: it needs something to rest on"); return false; }
            if (baseY + def.Height > MaxStackHeight) { why = Loc.T("Stacked too high"); return false; }
            // 精确重叠：放下以后的盒子（略缩一点）和任何东西都不能相交
            var boxHalf = new Vector3(ex - Margin * 2f, def.Height * 0.5f - 0.004f, ez - Margin * 2f);
            int n = ps.OverlapBox(pos + Vector3.up * (def.Height * 0.5f + 0.002f), boxHalf, overlap, rotation, ~0, QueryTriggerInteraction.Ignore);
            if (n > 0)
            {
                for (int k = 0; k < n; k++)
                    if (IsThinObstacle(overlap[k])) { why = Loc.T("A rope or the lamp post is in the way"); return false; }
                why = Loc.T("No room there");
                return false;
            }
            return true;
        }

        /// <summary>在平台局部坐标生成一件刚体货（放下、刷出来、从地上推 / 掉上来都走这里）。</summary>
        public PhysCargo Spawn(ItemDef def, Vector3 pos, Quaternion rotation, float damage = 0f, Vector3 velocity = default, int rot = 0)
        {
            var c = new PhysCargo { Uid = nextUid++, Def = def, Damage = damage, Rot = rot };
            var go = new GameObject("Phys_" + def.Id);
            SceneManager.MoveGameObjectToScene(go, scene);
            go.transform.SetPositionAndRotation(pos, rotation);
            float sx = def.SubSizeX * Sub, sz = def.SubSizeZ * Sub;
            switch (def.Shape)
            {
                case ItemShape.CylinderUpright:
                case ItemShape.CylinderLying:
                {
                    // 圆柱：凸网格碰撞体挂在子物体上（网格以中心为原点、轴沿 y）。立着的能站稳也能被推倒，躺着的会滚
                    bool lying = def.Shape == ItemShape.CylinderLying;
                    float r = (lying ? Mathf.Min(sz, def.Height) : Mathf.Min(sx, sz)) * 0.5f - Margin;
                    float len = lying ? sx - Margin * 2f : def.Height;
                    var cg = new GameObject("Cyl");
                    cg.transform.SetParent(go.transform, false);
                    cg.transform.localPosition = new Vector3(0f, lying ? r : def.Height * 0.5f, 0f);
                    cg.transform.localRotation = lying ? Quaternion.Euler(0f, 0f, 90f) : Quaternion.identity;
                    var mc = cg.AddComponent<MeshCollider>();
                    mc.sharedMesh = MeshKit.Cylinder(r, len, 12);
                    mc.convex = true;
                    mc.sharedMaterial = MatFor(def);
                    break;
                }
                default:
                {
                    var bc = go.AddComponent<BoxCollider>();
                    bc.size = new Vector3(sx - Margin * 2f, def.Height, sz - Margin * 2f);
                    bc.center = new Vector3(0f, def.Height * 0.5f, 0f);
                    bc.sharedMaterial = MatFor(def);
                    break;
                }
            }
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = def.Mass;
            rb.useGravity = false;                    // 重力自己加（等效重力）
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative; // 绑带时会切成运动学，Speculative 两种都支持
            rb.solverIterations = 12;                 // 叠放更稳
            rb.maxDepenetrationVelocity = 1.5f;       // 万一挤在一起，慢慢分开，不弹飞
            SetVelocity(rb, velocity);
            rb.position = pos;
            rb.rotation = rotation;
            go.AddComponent<CargoBodyTag>().Owner = c;
            go.GetComponent<CargoBodyTag>().Sys = this;
            c.Body = rb;

            c.Visual = BuildVisual(def, pos, rotation, view);
            // 主场景里也要一个碰撞体：人能站上去、走路会被挡住、准星打得到（跟着画面走，挂在平台的运动学刚体下面）
            var proxy = c.Visual.gameObject.AddComponent<BoxCollider>();
            proxy.size = new Vector3(def.SubSizeX * Sub - Margin * 2f, def.Height, def.SubSizeZ * Sub - Margin * 2f);
            proxy.center = new Vector3(0f, def.Height * 0.5f, 0f);
            c.Visual.gameObject.AddComponent<CargoProxyTag>().Owner = c;
            Items.Add(c);
            Physics.SyncTransforms(); // 同一帧里接着放下一件时，射线 / 重叠检测要看得见这件
            return c;
        }

        /// <summary>货的画面：有模型用模型（尺寸和刚体一致的旧货），新的小件 / 木板 / 圆柱用代码拼。</summary>
        Transform BuildVisual(ItemDef def, Vector3 pos, Quaternion rotation, Transform parent)
        {
            float sx = def.SubSizeX * Sub, sz = def.SubSizeZ * Sub;
            var col = ItemColors.For(def);
            if (def.Shape == ItemShape.Box && def.SubX == 0 && Models.Has(def.Id))
            {
                var mt = Models.Spawn(def.Id, parent, pos, rotation, new Vector3(sx, def.Height, sz) * 0.94f, col).transform;
                foreach (var mc in mt.GetComponentsInChildren<Collider>()) Object.Destroy(mc); // 模型自带的碰撞体不要（碰撞体按刚体尺寸另加）
                return mt;
            }
            var root = new GameObject("Item_" + def.Id).transform;
            root.SetParent(parent, false);
            root.localPosition = pos;
            root.localRotation = rotation;
            var m = Mats.Solid(col);
            switch (def.Shape)
            {
                case ItemShape.CylinderUpright:
                {
                    float r = Mathf.Min(sx, sz) * 0.5f - Margin;
                    MeshKit.Make("body", MeshKit.Cylinder(r, def.Height, 12), m, root, new Vector3(0f, def.Height * 0.5f, 0f), Quaternion.identity);
                    // 一圈深色的箍，看得出在转
                    MeshKit.Make("band", MeshKit.Cylinder(r + 0.004f, 0.03f, 12), Mats.Solid(Dark(col, 0.6f)), root, new Vector3(0f, def.Height * 0.7f, 0f), Quaternion.identity);
                    break;
                }
                case ItemShape.CylinderLying:
                {
                    float r = Mathf.Min(sz, def.Height) * 0.5f - Margin;
                    MeshKit.Make("body", MeshKit.Cylinder(r, sx - Margin * 2f, 10), m, root, new Vector3(0f, r, 0f), Quaternion.Euler(0f, 0f, 90f));
                    MeshKit.MakeBox("stripe", new Vector3(sx * 0.9f, 0.01f, 0.012f), Mats.Solid(Dark(col, 0.55f)), root, new Vector3(0f, r * 2f, 0f), false);
                    break;
                }
                default:
                    MeshKit.MakeBox("body", new Vector3(sx, def.Height, sz) * 0.97f, m, root, new Vector3(0f, def.Height * 0.5f, 0f), false);
                    break;
            }
            return root;
        }

        static Color Dark(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, 1f);

        PhysMat MatFor(ItemDef def)
        {
            if (!itemMats.TryGetValue(def, out var m))
            {
                m = NewMat(def.Id, def.Friction * FrictionScale);
                itemMats[def] = m;
            }
            return m;
        }

        /// <summary>拿走一件（拿到手上 / 删掉）。返回它的画面（调用方决定销毁还是接着用）。</summary>
        public Transform Remove(PhysCargo c, bool destroyVisual = true)
        {
            if (c.Strapped) ReleaseStrap(c.StrapGroup);
            Items.Remove(c);
            if (c.Body != null) Object.Destroy(c.Body.gameObject);
            if (c.StrapMark != null) Object.Destroy(c.StrapMark);
            var v = c.Visual;
            if (destroyVisual && v != null) Object.Destroy(v.gameObject);
            return v;
        }

        public void Clear()
        {
            for (int k = Items.Count - 1; k >= 0; k--) Remove(Items[k]);
        }

        /// <summary>在平台局部坐标里打射线（准星）：打中货返回货，打中甲板 / 护栏返回 null（hit 照样给）。</summary>
        public bool Raycast(Vector3 origin, Vector3 dir, float maxDist, out RaycastHit hit, out PhysCargo cargo)
        {
            cargo = null;
            if (!ps.Raycast(origin, dir, out hit, maxDist, ~0, QueryTriggerInteraction.Ignore)) return false;
            var tag = hit.collider.GetComponentInParent<CargoBodyTag>();
            if (tag != null) cargo = tag.Owner;
            return true;
        }

        /// <summary>推（以后人推重货用）：把水平速度推到 desired（平台局部），不往回拉。</summary>
        public void Push(PhysCargo c, Vector3 desired)
        {
            if (c.Strapped || c.Body == null) return;
            c.Body.WakeUp();
            var v = GetVelocity(c.Body);
            desired.y = v.y;
            SetVelocity(c.Body, Vector3.MoveTowards(v, desired, 0.5f));
        }

        // ---------------- 绑带 ----------------

        /// <summary>绑 / 解：绑的时候把压在这件货上面的整堆一起锁住（一条带子）。返回 false = 带子用完了。</summary>
        public bool ToggleStrap(PhysCargo c)
        {
            if (c.Strapped) { ReleaseStrap(c.StrapGroup); return true; }
            if (StrapsUsed >= MaxStraps) return false;
            int g = nextStrap++;
            var stack = new List<PhysCargo> { c };
            // 往上找：投影和下面那件重叠、底面在它顶面附近的，一层一层加进来
            for (int k = 0; k < stack.Count; k++)
            {
                var b = BoundsOf(stack[k]);
                foreach (var o in Items)
                {
                    if (stack.Contains(o) || o.Strapped) continue;
                    var ob = BoundsOf(o);
                    bool overlapXZ = ob.min.x < b.max.x - 0.02f && ob.max.x > b.min.x + 0.02f && ob.min.z < b.max.z - 0.02f && ob.max.z > b.min.z + 0.02f;
                    if (overlapXZ && ob.min.y > b.max.y - 0.08f && ob.min.y < b.max.y + 0.08f) stack.Add(o);
                }
            }
            foreach (var s in stack)
            {
                s.StrapGroup = g;
                SetVelocity(s.Body, Vector3.zero);
                s.Body.angularVelocity = Vector3.zero;
                s.Body.isKinematic = true;
            }
            // 画一条黄带子：从这堆最高处绕下来（挂在最底下那件的画面上）
            var top = BoundsOf(c);
            foreach (var s in stack) top.Encapsulate(BoundsOf(s));
            var mark = new GameObject("Strap");
            mark.transform.SetParent(view, false);
            var m = Mats.Solid(new Color(0.85f, 0.7f, 0.1f));
            MeshKit.MakeBox("over", new Vector3(top.size.x + 0.03f, 0.02f, 0.05f), m, mark.transform, new Vector3(top.center.x, top.max.y + 0.01f, top.center.z), false);
            MeshKit.MakeBox("a", new Vector3(0.02f, top.size.y + 0.02f, 0.05f), m, mark.transform, new Vector3(top.max.x + 0.012f, top.center.y, top.center.z), false);
            MeshKit.MakeBox("b", new Vector3(0.02f, top.size.y + 0.02f, 0.05f), m, mark.transform, new Vector3(top.min.x - 0.012f, top.center.y, top.center.z), false);
            c.StrapMark = mark;
            return true;
        }

        void ReleaseStrap(int g)
        {
            foreach (var s in Items)
            {
                if (s.StrapGroup != g) continue;
                s.StrapGroup = -1;
                s.Body.isKinematic = false;
                s.Body.WakeUp();
                if (s.StrapMark != null) { Object.Destroy(s.StrapMark); s.StrapMark = null; }
            }
        }

        static Bounds BoundsOf(PhysCargo c) => c.Body.GetComponentInChildren<Collider>().bounds;

        // ---------------- 汇总给 Hoist ----------------

        /// <summary>货 + 控制台 + 站在平台上的人 的总质量和水平质心（平台局部；不含平台自重）。和 PlatformCargo.MassAndCenter 一样的口径。</summary>
        public void MassAndCenter(bool playerOn, float playerX, float playerZ, out float mass, out float cx, out float cz)
        {
            mass = ItemCatalog.ConsoleMass;
            double sx = ItemCatalog.ConsoleMass * (-Half + 0.25f), sz = 0.0; // 控制台在 −X 边中间
            foreach (var c in Items)
            {
                var p = c.Body.worldCenterOfMass;
                mass += c.Def.Mass;
                sx += c.Def.Mass * p.x;
                sz += c.Def.Mass * p.z;
            }
            if (playerOn)
            {
                mass += ItemCatalog.PlayerMass;
                sx += ItemCatalog.PlayerMass * playerX;
                sz += ItemCatalog.PlayerMass * playerZ;
            }
            cx = (float)(sx / mass);
            cz = (float)(sz / mass);
        }

        /// <summary>迎风面积（m²），口径同 HoistSway.WindArea：每 0.125 m 一条，取最高点（甲板以上、不低于护栏的 35%）。</summary>
        public void WindArea(out float areaX, out float areaZ)
        {
            var colX = new float[N];
            var colZ = new float[N];
            // 控制台：−X 边中间（x 方向 0.45 m 宽 → 第 0..3 条；z 方向 1 m → 第 8..15 条）
            for (int k = 0; k < 4; k++) colX[k] = 1.44f;                                     // 控制台 x 方向 0.45 m
            for (int k = Bin(-0.5f); k < Bin(0.5f); k++) colZ[k] = 1.44f;                    // z 方向 1 m
            foreach (var c in Items)
            {
                var b = BoundsOf(c);
                float top = Mathf.Max(0f, b.max.y);
                for (int k = Bin(b.min.x); k <= Bin(b.max.x); k++) colX[k] = Mathf.Max(colX[k], top);
                for (int k = Bin(b.min.z); k <= Bin(b.max.z); k++) colZ[k] = Mathf.Max(colZ[k], top);
            }
            float side = 2f * Half;
            float baseArea = side * 0.25f + side * RailHeight * 0.35f;
            areaX = areaZ = baseArea;
            for (int k = 0; k < N; k++)
            {
                areaZ += Sub * colX[k] * 0.65f;
                areaX += Sub * colZ[k] * 0.65f;
            }
        }

        int Bin(float v) => Mathf.Clamp(Mathf.FloorToInt((v + Half) / Sub), 0, N - 1);

        // ---------------- 推进 ----------------

        /// <summary>
        /// 推进一步。platformRot = 平台在世界里的旋转（倾斜）；platformAccel = 平台在世界里的加速度
        /// （横向 = HoistSway.AX / AZ，竖直 = Hoist.DeckAccel）。之后看 Events（撞击、损坏、掉出平台）。
        /// </summary>
        public void Step(float dt, Quaternion platformRot, Vector3 platformAccel)
        {
            Events.Clear();
            if (dt <= 0f) return;
            var inv = Quaternion.Inverse(platformRot);
            var g = inv * (new Vector3(0f, -Hoist.G, 0f) - platformAccel);
            GEff = g;

            // 角速度（世界）→ 平台局部；角加速度用差分（倾斜本身是阻尼弹簧，很平滑；断缆那一下会有尖峰，这是对的）
            Vector3 omega = Vector3.zero, omegaDot = Vector3.zero;
            if (hasPrev)
            {
                var dq = platformRot * Quaternion.Inverse(prevRot);
                dq.ToAngleAxis(out float ang, out Vector3 axis);
                if (ang > 180f) ang -= 360f;
                if (!float.IsNaN(axis.x) && Mathf.Abs(ang) > 1e-5f) omega = inv * (axis * (ang * Mathf.Deg2Rad / dt));
                omegaDot = Vector3.ClampMagnitude((omega - prevOmega) / dt, 200f);
            }
            prevRot = platformRot;
            prevOmega = omega;
            hasPrev = true;

            // 人站在某件货上：把体重压在那一点
            if (weightOn != null && Items.Contains(weightOn) && !weightOn.Body.isKinematic)
            {
                weightOn.Body.WakeUp();
                weightOn.Body.AddForceAtPosition(g * weightMass, weightAt, ForceMode.Force);
            }
            weightOn = null;

            foreach (var c in Items)
            {
                var rb = c.Body;
                if (rb.isKinematic) continue;
                if (rb.IsSleeping())
                {
                    // 睡着的货：等效重力没明显变化（< 0.03 g）、平台没在转，就让它接着睡
                    if (!c.wasSleeping) { c.wasSleeping = true; c.gAtSleep = g; }
                    if ((g - c.gAtSleep).sqrMagnitude < 0.3f * 0.3f && omega.sqrMagnitude < 0.0004f) continue;
                    rb.WakeUp();
                }
                c.wasSleeping = false;
                var r = rb.worldCenterOfMass;
                var v = GetVelocity(rb);
                var a = g - Vector3.Cross(omegaDot, r) - Vector3.Cross(omega, Vector3.Cross(omega, r)) - 2f * Vector3.Cross(omega, v);
                rb.AddForce(a, ForceMode.Acceleration);
            }

            lastDt = dt;
            ps.Simulate(dt);

            // 掉出平台（门洞 / 护栏上方 / 断缆以后翻出去）
            for (int k = Items.Count - 1; k >= 0; k--)
            {
                var c = Items[k];
                var p = c.Body.worldCenterOfMass;
                if (Mathf.Abs(p.x) > Half + 0.25f || Mathf.Abs(p.z) > Half + 0.25f || p.y < -0.6f)
                    Events.Add(new PhysEvent { Kind = PhysEventKind.FellOut, Cargo = c, Local = p });
            }
        }

        /// <summary>每帧：把刚体的姿态拷到画面上（画面挂在平台下面，平台局部坐标 = 局部物理场景的坐标）。</summary>
        public void SyncVisuals()
        {
            foreach (var c in Items)
            {
                if (c.Visual == null) continue;
                c.Visual.localPosition = c.Body.position;
                c.Visual.localRotation = c.Body.rotation;
            }
        }

        /// <summary>货掉出平台以后的世界速度：平台速度 + 平台旋转后的局部速度。</summary>
        public Vector3 WorldVelocity(PhysCargo c, Quaternion platformRot, Vector3 platformVelocity) => platformVelocity + platformRot * GetVelocity(c.Body);

        // ---------------- 碰撞 ----------------

        internal void OnHit(PhysCargo c, Collision col)
        {
            if (c == null || !Items.Contains(c)) return;
            float j = col.impulse.magnitude;
            if (j <= 0f) return;
            float dv = j / Mathf.Max(1f, c.Def.Mass);
            var p = col.contactCount > 0 ? col.GetContact(0).point : c.Body.worldCenterOfMass;
            // 砸在甲板 / 护栏 / 控制台上的冲量传给平台（货砸货的最后也会传下去，但只在碰到静止部分时算一次）
            if (statics.Contains(col.collider)) Events.Add(new PhysEvent { Kind = PhysEventKind.Hit, Cargo = c, Amount = j, Local = p });
            // 撞在会断的护栏上
            if (railByCol.TryGetValue(col.collider, out var seg) && RailRules.Impact(seg.Part, j, railLevel)) BreakRail(seg);
            // 损坏：易碎货 Δv > 1.2 m/s 开始坏，别的货 > 3 m/s 才有一点
            float dmg = c.Def.Fragile ? (dv - 1.2f) * 0.35f : (dv - 3f) * 0.04f;
            if (dmg > 0.005f)
            {
                c.Damage = Mathf.Clamp01(c.Damage + dmg);
                Events.Add(new PhysEvent { Kind = PhysEventKind.Damaged, Cargo = c, Amount = dmg, Local = p });
            }
        }

        /// <summary>货一直压着护栏：这一步的冲量 / 步长 = 力。</summary>
        internal void OnStay(PhysCargo c, Collision col)
        {
            if (c == null || !railByCol.TryGetValue(col.collider, out var seg) || seg.Part.Broken) return;
            float f = col.impulse.magnitude / Mathf.Max(1e-4f, lastDt);
            if (RailRules.Load(seg.Part, f, lastDt, railLevel)) BreakRail(seg);
        }

        public void Destroy()
        {
            Clear();
            if (scene.IsValid()) SceneManager.UnloadSceneAsync(scene);
        }

        // ---------------- Unity 版本差异 ----------------

        public static Vector3 GetVelocity(Rigidbody rb)
        {
#if UNITY_6000_0_OR_NEWER
            return rb.linearVelocity;
#else
            return rb.velocity;
#endif
        }

        public static void SetVelocity(Rigidbody rb, Vector3 v)
        {
            if (rb.isKinematic) return;
#if UNITY_6000_0_OR_NEWER
            rb.linearVelocity = v;
#else
            rb.velocity = v;
#endif
        }
    }

    /// <summary>货的占位颜色（模型缺失时的盒子）。</summary>
    public static class ItemColors
    {
        public static Color For(ItemDef d)
        {
            switch (d.Id)
            {
                case "lathe": return new Color(0.3f, 0.4f, 0.33f);
                case "radiator": return new Color(0.42f, 0.4f, 0.38f);
                case "instrument": return new Color(0.5f, 0.48f, 0.4f);
                case "cable_spool": return new Color(0.6f, 0.38f, 0.2f);
                case "ration_crate": return new Color(0.55f, 0.45f, 0.3f);
                case "med_box": return new Color(0.75f, 0.75f, 0.7f);
                case "child_bed": return new Color(0.35f, 0.42f, 0.5f);
                case "board":
                case "long_board": return new Color(0.55f, 0.42f, 0.27f);
                case "sandbag": return new Color(0.52f, 0.48f, 0.36f);
                case "steel_pipe": return new Color(0.4f, 0.42f, 0.44f);
                case "gas_cylinder": return new Color(0.25f, 0.4f, 0.6f);
                case "oil_drum": return new Color(0.5f, 0.2f, 0.15f);
                case "tinned_food": return new Color(0.7f, 0.68f, 0.6f);
                case "brass_valve": return new Color(0.72f, 0.58f, 0.25f);
                case "firebricks": return new Color(0.62f, 0.35f, 0.25f);
                case "mine_lamp": return new Color(0.85f, 0.8f, 0.4f);
                case "typewriter": return new Color(0.2f, 0.22f, 0.22f);
                default: return new Color(0.45f, 0.45f, 0.42f);
            }
        }
    }
}
