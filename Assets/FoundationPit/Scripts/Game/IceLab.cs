using System.Collections.Generic;
using FoundationPit.Sim;
using FoundationPit.Sim.Voxel;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// IceLab：攀冰实验场景（2026-12-02）。在 Unity 里新建一个空场景、存成 "IceLab"，按 Play 就进这里（GameRoot.Boot 按场景名分流）。
    /// 只生成坑东边大冰瀑那一段（x 10–50、z ±18、坑沿到 76 m），30 m 和 52 m 各搭一块落脚的木台子，76 m 一张安全网。
    /// 规则在 Sim/IceClimb.cs；这里打射线、摆身体（SkinnedBody：手 IK 到镐上、冰爪踩冰面）、出声音。
    /// 操作（2026-12-02 用户试过以后简化，攀爬不能太复杂）：
    ///   只用左键：空着的那只手的镐一直跟着准星（镐尖指着要砍的地方），按一下挥过去砍进去；两只都插着时按左键，先插的那只拔出来重砍。
    ///   WASD：在插着的镐够得着的范围里移动身体和镜头（上下左右，贴着冰面）；两只都插着时一按 WASD，先插的那只自动拔出来。
    ///   松开 W 身体慢慢往下坠到手臂吊直。空格：跳起插镐（两只都插着时），空中按左键插住。C：松手。镐打在顶上的平面时按 W 翻上去。
    ///   掉下去的前 0.6 秒按左键能自救插镐。Tab：放出鼠标操作面板。
    /// 攀爬胶囊（2026-12-02 用户提的）：挂墙时身体（躯干 + 头）套一个胶囊，胶囊始终不进冰（推出来），平时轻轻吸在冰面上；
    /// 身体沿高度 / 左右往冰面打 8 条射线拟合一个平面，躯干转到和这个平面平行 —— 反斜坡（冰往外悬）时整个人后仰，
    /// 正斜坡时前倾。镜头在胶囊中线前面一点，所以镜头离冰面 ≈ 胶囊半径 − WallBackOffset（不会再贴着冰）。
    /// </summary>
    public sealed class IceLab : MonoBehaviour
    {
        enum Mode { Loading, Walk, Hang, Lunge, Fall }

        const float X0 = 10f, X1 = 50f, Z0 = -18f, Z1 = 18f, YMin = -76f;
        // 调试参数：Play 时在 Hierarchy 里选中 IceLab，在 Inspector 里改（2026-12-02 用户：面板点不动就放 Inspector）
        [Header("Feel (edit in the Inspector while playing)")]
        [Range(60f, 110f)] public float Fov = 85f;                 // 视野
        [Range(0.8f, 2.2f)] public float Reach = 1.4f;             // 出手范围：准星离肩多远还能砍（手臂 + 镐实际约 1.1 m）
        [Range(0.3f, 1.2f)] public float ArmLen = 0.6f;            // 挂着时肩离握点最远（手臂长，镐柄另算）
        [Range(0f, 45f)] public float LeanMax = 22f;               // 往下看时上身最多往后让多少度（弓背）
        [Range(0.15f, 0.6f)] public float SwingTime = 0.32f;       // 挥一下多久（前一半往后摆）
        [Range(0.1f, 0.8f)] public float WindupBack = 0.45f;       // 往后摆多远
        [Range(0f, 0.5f)] public float AltDelay = 0.18f;           // 两次挥镐之间至少隔多久（左右手交替）
        [Range(0.1f, 0.6f)] public float HeadClearance = 0.3f;     // 举着等的时候镐头至少离冰面多远
        [Header("Climb capsule (keeps the body off the ice, torso parallel to it)")]
        [Range(0.3f, 0.9f)] public float CapsuleRadius = 0.55f;    // 胶囊半径 = 身体中线离冰面最近多远
        [Range(0f, 0.4f)] public float WallBackOffset = 0.12f;     // 镜头在身体中线前面多远（镜头离冰面 ≈ 半径 − 这个；身体在镜头后面，低头不穿模）
        [Range(0f, 70f)] public float MaxOverhang = 45f;           // 反斜坡最多后仰多少度
        [Range(0f, 60f)] public float MaxSlab = 35f;               // 正斜坡最多前倾多少度
        [Range(0.5f, 12f)] public float TiltRate = 4f;             // 躯干转到和冰面平行有多快
        [Range(0f, 15f)] public float WallPull = 5f;               // 胶囊吸向冰面有多快（0 = 只靠手臂拉）
        public bool ShowCapsule;                                   // 画出胶囊（调试用）
        [Header("Stamina")]
        [Range(0f, 40f)] public float CarriedKg = 0f;
        public bool InfiniteStamina;
        [Range(0.25f, 2f)] public float DrainScale = 1f;
        const float ShoulderUp = 1.42f, ShoulderSide = 0.2f;
        // 胶囊沿身体轴（从脚底量）：下端在骨盆、上端在头顶附近；镜头在 EyeUp
        const float CapsuleBottom = 0.8f, CapsuleTop = 1.7f, EyeUp = 1.62f, CapsuleSkin = 0.03f, FitCenter = 1.2f;
        static readonly float[] FitS = { 0.3f, 0.9f, 1.5f, 2.1f };
        CapsuleCollider capsule;
        Transform capsuleVis;
        readonly Collider[] overlapBuf = new Collider[32];
        float lastSwingStart = -9f, pendingSwing = -9f;
        Transform aimMarker;
        Material markGood, markBad;

        WorldBuilder world;
        AudioBank audio;
        PlayerRig player;
        SkinnedBody body;
        readonly Climber climber = new Climber();
        Mode mode = Mode.Loading;

        readonly float[] swingT = { -1f, -1f };
        readonly bool[] swingHit = new bool[2];
        readonly Vector3[] swingPoint = new Vector3[2], swingNormal = new Vector3[2], swingStart = new Vector3[2];
        readonly IceKind[] swingKind = new IceKind[2];
        readonly Vector3[] handNow = new Vector3[2];
        readonly Transform[] axeVis = new Transform[2];
        Vector3 wallN = Vector3.left;          // 冰面法线（三维，指向人；倾斜限制在 MaxOverhang / MaxSlab 以内）
        Vector3 bodyUp = Vector3.up;           // 挂墙时身体的"上"：世界上方投到冰面上（躯干平行于冰面）
        Vector3 climbPos;                      // 挂墙时身体的根（脚底，在身体轴上）
        Vector3 lungeVel;
        float lungeT, fallT;
        Vector3 footL, footR;
        bool cursorFree;
        // 准星
        bool aimHit, aimInReach;
        Vector3 aimPoint, aimNormal;
        IceKind aimKind;
        int aimHand = 1;
        readonly List<string> log = new List<string>();
        readonly List<(GameObject go, float t)> chips = new List<(GameObject, float)>();
        Vector3 spawnRim, spawnDeck30, spawnDeck52;
        Material iceChipMat;

        // ---------------- 搭场景 ----------------

        void Start()
        {
#if UNITY_2023_1_OR_NEWER
            foreach (var c in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) c.gameObject.SetActive(false);
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None)) l.gameObject.SetActive(false);
#else
            foreach (var c in Object.FindObjectsOfType<Camera>()) c.gameObject.SetActive(false);
            foreach (var l in Object.FindObjectsOfType<Light>()) l.gameObject.SetActive(false);
#endif
            QualitySettings.vSyncCount = 1;
            Application.targetFrameRate = 120;
            PsxGlobals.Init();
            audio = new AudioBank(transform);

            var sun = new GameObject("IceLabSun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.Euler(55f, -60f, 0f);
            sun.intensity = 0.9f;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.5f, 0.53f, 0.58f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.fogDensity = 0.012f;
            RenderSettings.fogColor = new Color(0.6f, 0.64f, 0.7f);

            world = new WorldBuilder(transform);
            float span = PitVoxels.Size * PitVoxels.Chunk;
            world.StartVoxels((cx, cy, cz) =>
            {
                float x0 = PitVoxels.RegionMinX + cx * span, y0 = PitVoxels.RegionMinY + cy * span, z0 = PitVoxels.RegionMinZ + cz * span;
                return x0 + span > X0 && x0 < X1 && z0 + span > Z0 && z0 < Z1 && y0 + span > YMin;
            });

            player = PlayerRig.Create(transform, new Vector3(20f, -28f, 0f), 90f);
            player.Cam.backgroundColor = RenderSettings.fogColor;
            player.SetSuspended(true);              // 坑还没挖好，先悬着
            player.ControlEnabled = false;
            body = new SkinnedBody(transform);
            if (!body.Valid) Log(Loc.T("recycler_skinned.fbx is missing: no body."));
            iceChipMat = Mats.Transparent(new Color(0.85f, 0.92f, 1f, 0.8f), Mats.Texture("tex_ice_wall"));
            for (int h = 0; h < 2; h++) axeVis[h] = MakeAxe(h == 0 ? "AxeL" : "AxeR");
            // 攀爬胶囊：只拿来做几何查询（ComputePenetration），设成触发器 —— 不挡东西，射线（忽略触发器）也打不到它
            capsule = new GameObject("ClimbCapsule").AddComponent<CapsuleCollider>();
            capsule.transform.SetParent(transform, false);
            capsule.isTrigger = true;
            capsule.direction = 1;
            var vis = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Destroy(vis.GetComponent<Collider>());
            vis.name = "ClimbCapsuleVis";
            vis.transform.SetParent(transform, false);
            vis.GetComponent<Renderer>().sharedMaterial = Mats.Transparent(new Color(0.3f, 0.85f, 1f, 0.22f));
            capsuleVis = vis.transform;
            capsuleVis.gameObject.SetActive(false);
            Log(Loc.T("IceLab: digging the ice wall…"));
        }

        void OnDestroy() => PsxGlobals.Shutdown();

        Transform MakeAxe(string name)
        {
            var root = new GameObject(name).transform;
            root.SetParent(transform, false);
            var steel = Mats.Textured("tex_steel_dark", new Color(0.25f, 0.25f, 0.27f));
            var grip = Mats.Solid(new Color(0.55f, 0.15f, 0.1f));
            // 原点 = 握的地方（柄的下端），+Y = 柄朝镐头，+Z = 镐尖朝前
            MeshKit.MakeBox("Shaft", new Vector3(0.03f, 0.5f, 0.035f), steel, root, new Vector3(0f, 0.25f, 0f), false);
            MeshKit.MakeBox("Grip", new Vector3(0.036f, 0.12f, 0.04f), grip, root, new Vector3(0f, 0.05f, 0f), false);
            MeshKit.MakeBox("Pick", new Vector3(0.02f, 0.03f, 0.2f), steel, root, new Vector3(0f, 0.5f, 0.11f), false);
            MeshKit.MakeBox("Adze", new Vector3(0.045f, 0.02f, 0.08f), steel, root, new Vector3(0f, 0.505f, -0.05f), false);
            return root;
        }

        /// <summary>坑挖好以后：两块木台子（30 m、52 m，从坑里伸到冰面前）、一张安全网，三个重生点。</summary>
        void BuildDecks()
        {
            var wood = Mats.Textured("tex_wood_planks", new Color(0.45f, 0.36f, 0.25f));
            foreach (float d in new[] { 30f, 52f })
            {
                float wallX = 32f;
                foreach (float z in new[] { -4f, 0f, 4f })
                    if (Physics.Raycast(new Vector3(12f, -d + 0.6f, z), Vector3.right, out var hit, 30f, ~0, QueryTriggerInteraction.Ignore))
                        wallX = Mathf.Min(wallX, hit.point.x);
                float x0 = 12f, x1 = wallX - 0.1f;
                MeshKit.MakeBox("Deck" + d, new Vector3(x1 - x0, 0.2f, 12f), wood, transform, new Vector3((x0 + x1) * 0.5f, -d - 0.1f, 0f), true);
                var spawn = new Vector3(x1 - 1.3f, -d + 0.05f, 0f);
                if (d < 40f) spawnDeck30 = spawn; else spawnDeck52 = spawn;
            }
            MeshKit.MakeBox("SafetyNet", new Vector3(26f, 0.1f, 36f), Mats.Solid(new Color(0.2f, 0.25f, 0.2f)), transform, new Vector3(21f, YMin + 1f, 0f), true);
            spawnRim = new Vector3(46f, 1f, 0f);
            if (Physics.Raycast(new Vector3(46f, 10f, 0f), Vector3.down, out var g, 30f, ~0, QueryTriggerInteraction.Ignore)) spawnRim = g.point + Vector3.up * 0.05f;
        }

        void Spawn(Vector3 p, float yaw)
        {
            for (int h = 0; h < 2; h++) swingT[h] = -1f;
            climber.ReleaseAll();
            player.SetSuspended(false);
            player.Teleport(p, yaw);
            mode = Mode.Walk;
        }

        // ---------------- 每帧 ----------------

        void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (mode == Mode.Loading)
            {
                world.PumpVoxels(16f);
                if (world.VoxelsDone)
                {
                    Physics.SyncTransforms();
                    BuildDecks();
                    Physics.SyncTransforms();
                    Spawn(spawnDeck30, 90f);
                    player.ControlEnabled = true;
                    SetCursor(false);
                    Log(Loc.T("Ready. Face the ice and swing with LMB."));
                }
                return;
            }
            // 鼠标：Tab 切换，按住 Alt 临时放出来。每帧都设一遍（编辑器的 Game 窗口会改回去；HoistLab 也是这样）
            if (GameInput.InventoryDown) cursorFree = !cursorFree;
            bool free = cursorFree || GameInput.AltHeld;
            Cursor.lockState = free ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = free;
            player.ControlEnabled = !free;

            climber.CarriedKg = CarriedKg;
            climber.InfiniteStamina = InfiniteStamina;
            climber.DrainScale = DrainScale;
            player.BaseFov = Fov;
            if (GameInput.FKeyDown(5)) { Spawn(spawnRim, -90f); Log(Loc.T("Back to the rim.")); }
            if (GameInput.FKeyDown(6)) { Spawn(spawnDeck30, 90f); Log(Loc.T("Back to the 30 m deck.")); }
            if (GameInput.FKeyDown(7)) { Spawn(spawnDeck52, 90f); Log(Loc.T("Back to the 52 m deck.")); }
            if (GameInput.FKeyDown(8)) { climber.Stamina = climber.StaminaMax; Log(Loc.T("Stamina refilled.")); }

            UpdateAim();
            if (player.ControlEnabled && GameInput.PrimaryDown)
            {
                if (mode == Mode.Lunge || (mode == Mode.Fall && fallT < 0.6f)) QuickStrike();
                else if (mode == Mode.Walk || mode == Mode.Hang) pendingSwing = Time.time;   // 先排队，隔够 AltDelay 再挥
            }
            if (Time.time - pendingSwing < 0.45f && Time.time - lastSwingStart >= AltDelay && (mode == Mode.Walk || mode == Mode.Hang))
            {
                if (StartSwing()) { pendingSwing = -9f; lastSwingStart = Time.time; }
            }
            UpdateMarker();
            for (int h = 0; h < 2; h++)
            {
                if (swingT[h] < 0f) continue;
                swingT[h] += dt / SwingTime;
                if (swingT[h] >= 1f) { swingT[h] = -1f; Resolve(h); }
            }

            switch (mode)
            {
                case Mode.Walk: climber.Step(dt, false, player.Grounded); break;
                case Mode.Hang: StepHang(dt); break;
                case Mode.Lunge: StepLunge(dt); break;
                case Mode.Fall: fallT += dt; break;
            }
            player.Tick(dt);
            if (mode == Mode.Fall && player.Grounded)
            {
                mode = Mode.Walk;
                if (player.LastFallDistance > 1.5f) Landed(player.LastFallDistance);
            }
            UpdateBody(dt);
            UpdateAxes();
            UpdateCapsuleVis();
            for (int i = chips.Count - 1; i >= 0; i--)
                if (Time.time - chips[i].t > 5f) { Destroy(chips[i].go); chips.RemoveAt(i); }
        }

        void SetCursor(bool free)
        {
            cursorFree = free;
            Cursor.lockState = free ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = free;
        }

        bool OnWall => mode == Mode.Hang || mode == Mode.Lunge;
        /// <summary>身体朝哪：挂墙时朝冰面（三维，反斜坡时往上斜），走路时跟镜头的水平方向。</summary>
        Vector3 Facing => OnWall ? -wallN : player.Facing;
        Vector3 BodyUp => OnWall ? bodyUp : Vector3.up;
        /// <summary>身体的根（脚底）：挂墙时是 climbPos，走路时在镜头后面 0.2 m（低头不穿模）。肩膀按这个算。</summary>
        Vector3 BodyPos => OnWall ? climbPos : player.transform.position - player.Facing * 0.2f;
        Vector3 Right => Vector3.Cross(BodyUp, Facing).normalized;
        Vector3 ShoulderOffset(int h) => BodyUp * ShoulderUp + Right * (h == 0 ? -ShoulderSide : ShoulderSide);
        Vector3 Shoulder(int h) => BodyPos + ShoulderOffset(h);
        Vector3 AxePoint(int h) { var a = climber.Axes[h]; return new Vector3(a.Point.X, a.Point.Y, a.Point.Z); }
        Vector3 AxeNormal(int h) { var a = climber.Axes[h]; return new Vector3(a.Normal.X, a.Normal.Y, a.Normal.Z); }

        bool Raycast(Vector3 from, Vector3 dir, float range, out RaycastHit best)
        {
            best = default;
            var hits = Physics.RaycastAll(from, dir, range, ~0, QueryTriggerInteraction.Ignore);
            float bd = float.MaxValue;
            foreach (var hit in hits)
            {
                if (Ignored(hit.collider)) continue;
                if (hit.distance < bd) { bd = hit.distance; best = hit; }
            }
            return bd < float.MaxValue;
        }

        bool Ignored(Collider c) =>
            c == capsule || c.isTrigger || c.name == "Chip" || c.transform.IsChildOf(player.transform) || (body.Valid && c.transform.IsChildOf(body.Root));

        IceKind KindAt(Vector3 point, Vector3 normal)
        {
            foreach (float depth in new[] { 0.08f, 0.25f })
            {
                var p = point - normal * depth;
                var mat = world.Voxels.MaterialAt(p.x, p.y, p.z);
                if (mat != VoxelMat.Air) return Climber.Classify(mat);
            }
            return IceKind.Rock;   // 台子、安全网之类的
        }

        /// <summary>下一镐用哪只手：一只插着就是另一只，都插着就是先插的那只，都空着按准星在身体左边还是右边。</summary>
        int NextHand()
        {
            int f = climber.FreeHand;
            if (f >= 0) return f;
            if (!aimHit) return 1;
            return Vector3.Dot(aimPoint - BodyPos, Right) >= 0f ? 1 : 0;
        }

        void UpdateAim()
        {
            var cam = player.Cam.transform;
            aimHit = Raycast(cam.position, cam.forward, 2.6f, out var hit);
            if (aimHit) { aimPoint = hit.point; aimNormal = hit.normal; aimKind = KindAt(hit.point, hit.normal); }
            aimHand = NextHand();
            aimInReach = aimHit && Vector3.Distance(aimPoint, Shoulder(aimHand)) < Reach;
        }

        // ---------------- 挥镐 ----------------

        bool StartSwing()
        {
            int h = aimHand;
            if (swingT[h] >= 0f) return false;
            if (mode == Mode.Hang && climber.Axes[h].Planted)
            {
                if (climber.PlantedCount < 2) return false;   // 不会把唯一挂着的那只拔掉
                climber.Release(h);                     // 两只都插着：先插的那只拔出来重砍
            }
            swingHit[h] = aimHit && aimInReach;
            if (swingHit[h])
            {
                swingPoint[h] = aimPoint;
                swingNormal[h] = aimNormal;
                swingKind[h] = aimKind;
            }
            else swingPoint[h] = player.Cam.transform.position + player.Cam.transform.forward * 0.9f;
            swingStart[h] = handNow[h];
            sG[h] = fG[h]; sU[h] = fU[h]; sF[h] = fF[h];
            swingT[h] = 0f;
            return true;
        }

        /// <summary>落点示意：准星打到的地方一个小方块，绿 = 冰、够得着；红 = 够不着或插不住。</summary>
        void UpdateMarker()
        {
            if (aimMarker == null)
            {
                markGood = Mats.Solid(new Color(0.35f, 1f, 0.45f));
                markBad = Mats.Solid(new Color(1f, 0.3f, 0.25f));
                aimMarker = MeshKit.MakeBox("AimMarker", new Vector3(0.07f, 0.07f, 0.006f), markGood, transform, Vector3.zero, false).transform;
                MeshKit.MakeBox("Cross", new Vector3(0.16f, 0.012f, 0.004f), markGood, aimMarker, Vector3.zero, false);
            }
            bool show = aimHit && (OnWall || mode == Mode.Walk) && player.ControlEnabled;
            aimMarker.gameObject.SetActive(show);
            if (!show) return;
            bool good = aimInReach && aimKind == IceKind.Ice;
            foreach (var r in aimMarker.GetComponentsInChildren<Renderer>()) r.sharedMaterial = good ? markGood : markBad;
            aimMarker.SetPositionAndRotation(aimPoint + aimNormal * 0.012f, Quaternion.LookRotation(-aimNormal));
        }

        /// <summary>跳起来 / 掉下去的一瞬间插镐：不挥，直接判定。</summary>
        void QuickStrike()
        {
            if (!aimHit || !aimInReach) return;
            int h = aimHand;
            swingHit[h] = true;
            swingPoint[h] = aimPoint;
            swingNormal[h] = aimNormal;
            swingKind[h] = aimKind;
            Resolve(h);
        }

        void Resolve(int h)
        {
            if (!swingHit[h]) { audio.Play("slide", swingPoint[h], 0.2f, 1.6f); return; }
            var p = swingPoint[h];
            var n = swingNormal[h];
            var r = climber.Strike(h, new V3(p.x, p.y, p.z), new V3(n.x, n.y, n.z), swingKind[h]);
            switch (r)
            {
                case StrikeResult.Planted:
                    audio.Play("knife", p, 0.9f, 1.3f + Random.Range(-0.08f, 0.08f));
                    audio.Play("ice", p, 0.4f, 1.4f);
                    Decal(p, n);
                    Chips(p, n, 2);
                    if (!OnWall) EnterHang(n);
                    else if (mode == Mode.Lunge) mode = Mode.Hang;
                    break;
                case StrikeResult.Bounced:
                    audio.Play("clunk", p, 0.8f, 2.2f);
                    break;
                case StrikeResult.Sank:
                    audio.Play("slide", p, 0.4f, 1.8f);
                    break;
            }
        }

        void EnterHang(Vector3 n)
        {
            // 先按水平的墙面挂上去（身体在镜头后 0.2 m，和走路时一样），之后胶囊拟合冰面慢慢转平行
            var hn = Vector3.ProjectOnPlane(n, Vector3.up);
            wallN = hn.sqrMagnitude > 0.01f ? hn.normalized : -player.Facing;
            bodyUp = Vector3.up;
            climbPos = player.transform.position - player.Facing * 0.2f;
            player.SetSuspended(true);
            mode = Mode.Hang;
            climbPos = Depenetrate(climbPos);
            SyncRig();
        }

        void StartFall(float vy)
        {
            climber.ReleaseAll();
            // 人物控制器是竖着的：正斜坡上镜头正下方可能已经在冰里了，先往外挪到空的地方
            var p = player.transform.position;
            var away = Vector3.ProjectOnPlane(wallN, Vector3.up);
            away = away.sqrMagnitude > 1e-4f ? away.normalized : -player.Facing;
            for (int i = 0; i < 12 && RigBlocked(p); i++) p += away * 0.1f;
            player.SetSuspendedPosition(p);
            player.SetSuspended(false);
            player.Launch(vy);
            mode = Mode.Fall;
            fallT = 0f;
        }

        bool RigBlocked(Vector3 p)
        {
            int n = Physics.OverlapCapsuleNonAlloc(p + Vector3.up * 0.28f, p + Vector3.up * (PlayerRig.StandHeight - 0.28f), 0.26f, overlapBuf, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (!Ignored(overlapBuf[i])) return true;
            return false;
        }

        // ---------------- 攀爬胶囊 ----------------

        void CapsuleEnds(Vector3 pos, Vector3 up, out Vector3 a, out Vector3 b)
        {
            a = pos + up * CapsuleBottom;
            b = pos + up * CapsuleTop;
        }

        /// <summary>把胶囊从冰 / 岩石里推出来（每轮只用推得最多的那一个碰撞体，区块边上两块网格不会推两遍）。</summary>
        Vector3 Depenetrate(Vector3 pos)
        {
            capsule.radius = CapsuleRadius;
            capsule.height = CapsuleTop - CapsuleBottom + 2f * CapsuleRadius;
            capsule.center = Vector3.zero;
            var rot = Quaternion.FromToRotation(Vector3.up, bodyUp);
            for (int it = 0; it < 4; it++)
            {
                CapsuleEnds(pos, bodyUp, out var a, out var b);
                int n = Physics.OverlapCapsuleNonAlloc(a, b, CapsuleRadius, overlapBuf, ~0, QueryTriggerInteraction.Ignore);
                var push = Vector3.zero;
                float best = 0f;
                var mid = (a + b) * 0.5f;
                for (int i = 0; i < n; i++)
                {
                    var c = overlapBuf[i];
                    if (Ignored(c)) continue;
                    if (Physics.ComputePenetration(capsule, mid, rot, c, c.transform.position, c.transform.rotation, out var dir, out float dist) && dist > best)
                    {
                        best = dist;
                        push = dir * dist;
                    }
                }
                if (best < 1e-4f) break;
                pos += push;
            }
            return pos;
        }

        /// <summary>胶囊轻轻吸向冰面（沿 −法线扫过去，停在差 CapsuleSkin 的地方）。手臂拉不到的时候（比如反斜坡下面）也贴着冰。</summary>
        Vector3 Attract(Vector3 pos, float dt)
        {
            if (WallPull <= 0f) return pos;
            CapsuleEnds(pos, bodyUp, out var a, out var b);
            var hits = Physics.CapsuleCastAll(a, b, CapsuleRadius, -wallN, 1f, ~0, QueryTriggerInteraction.Ignore);
            float bd = float.MaxValue;
            foreach (var hit in hits)
                if (hit.distance > 0f && !Ignored(hit.collider) && hit.distance < bd) bd = hit.distance;
            if (bd == float.MaxValue || bd <= CapsuleSkin) return pos;
            return pos - wallN * (bd - CapsuleSkin) * (1f - Mathf.Exp(-dt * WallPull));
        }

        /// <summary>
        /// 冰面拟合：沿身体轴 4 个高度（脚、骨盆、胸、头顶上面）× 左右各一条射线打到冰面，
        /// 最小二乘拟合 d = a + b·s + c·r（s 沿身体往上，r 往右，d 沿法线），得到冰面的法线。
        /// b、c 加一点岭回归（往 0 拉 = 保持现在的朝向），只打到一行 / 一列也不会算飞。
        /// </summary>
        bool FitWall(Vector3 pos, out Vector3 n)
        {
            n = wallN;
            var up = bodyUp;
            var r = Right;
            const double ridge = 0.05;
            double c0 = 0, cs = 0, cr = 0, css = ridge, crr = ridge, csr = 0, sd = 0, ssd = 0, srd = 0;
            int cnt = 0;
            foreach (float s in FitS)
                foreach (float rr in new[] { -0.3f, 0.3f })
                {
                    var o = pos + up * s + r * rr + wallN * 0.1f;
                    if (!Raycast(o, -wallN, CapsuleRadius + 1.3f, out var hit)) continue;
                    double d = Vector3.Dot(hit.point - pos, wallN);
                    cnt++; c0 += 1; cs += s; cr += rr; css += s * s; crr += rr * rr; csr += s * rr; sd += d; ssd += s * d; srd += rr * d;
                }
            if (cnt < 2) return false;
            // 解 3×3 正规方程（克拉默法则）
            double Det(double a1, double a2, double a3, double b1, double b2, double b3, double d1, double d2, double d3) =>
                a1 * (b2 * d3 - b3 * d2) - a2 * (b1 * d3 - b3 * d1) + a3 * (b1 * d2 - b2 * d1);
            double D = Det(c0, cs, cr, cs, css, csr, cr, csr, crr);
            if (System.Math.Abs(D) < 1e-9) return false;
            double B = Det(c0, sd, cr, cs, ssd, csr, cr, srd, crr) / D;
            double C = Det(c0, cs, sd, cs, css, ssd, cr, csr, srd) / D;
            n = (r * (float)-C + up * (float)-B + wallN).normalized;
            return true;
        }

        /// <summary>法线的倾斜限制在 [−MaxOverhang, MaxSlab]（正 = 法线朝上 = 正斜坡）。</summary>
        Vector3 ClampTilt(Vector3 n)
        {
            var hz = new Vector3(n.x, 0f, n.z);
            if (hz.sqrMagnitude < 1e-4f) hz = new Vector3(wallN.x, 0f, wallN.z);
            if (hz.sqrMagnitude < 1e-4f) hz = -player.Facing;
            hz.Normalize();
            float ang = Mathf.Asin(Mathf.Clamp(n.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
            ang = Mathf.Clamp(ang, -MaxOverhang, MaxSlab) * Mathf.Deg2Rad;
            return (hz * Mathf.Cos(ang) + Vector3.up * Mathf.Sin(ang)).normalized;
        }

        /// <summary>躯干慢慢转到和拟合出来的冰面平行（绕身体中间转，头和脚都不会猛地甩）。</summary>
        Vector3 Orient(Vector3 pos, float dt)
        {
            if (!FitWall(pos, out var n)) return pos;
            var center = pos + bodyUp * FitCenter;
            wallN = ClampTilt(Vector3.Slerp(wallN, ClampTilt(n), 1f - Mathf.Exp(-dt * TiltRate)));
            var up = Vector3.ProjectOnPlane(Vector3.up, wallN);
            bodyUp = up.sqrMagnitude > 1e-4f ? up.normalized : bodyUp;
            return center - bodyUp * FitCenter;
        }

        /// <summary>人物（镜头）跟着身体：镜头在身体轴 EyeUp 高、往冰面那边 WallBackOffset。</summary>
        void SyncRig()
        {
            var eye = climbPos + bodyUp * EyeUp - wallN * WallBackOffset;
            player.SetSuspendedPosition(eye - Vector3.up * PlayerRig.StandEye);
        }

        void UpdateCapsuleVis()
        {
            bool show = ShowCapsule && OnWall;
            capsuleVis.gameObject.SetActive(show);
            if (!show) return;
            CapsuleEnds(climbPos, bodyUp, out var a, out var b);
            capsuleVis.SetPositionAndRotation((a + b) * 0.5f, Quaternion.FromToRotation(Vector3.up, bodyUp));
            // 内置胶囊：高 2、半径 0.5
            capsuleVis.localScale = new Vector3(CapsuleRadius * 2f, (CapsuleTop - CapsuleBottom + 2f * CapsuleRadius) * 0.5f, CapsuleRadius * 2f);
        }

        void Landed(float dist)
        {
            audio.Play("thud", player.transform.position, Mathf.Clamp01(dist / 8f), 0.8f);
            // 三级兜底（见 PitDesign 4.3）：实验场景里只报告结果
            if (dist < 3.5f) Log(Loc.F("Fell {0} m — fine.", dist.ToString("F1")));
            else if (dist < 12f) Log(Loc.F("Fell {0} m — hurt (would limp, drop what's in hand).", dist.ToString("F1")));
            else Log(Loc.F("Fell {0} m — in the game: wake up at home, cargo lost.", dist.ToString("F1")));
        }

        // ---------------- 挂在墙上 ----------------

        void StepHang(float dt)
        {
            var move = player.ControlEnabled ? GameInput.Move : Vector2.zero;
            bool moving = move.sqrMagnitude > 0.04f;
            if (player.ControlEnabled)
            {
                if (GameInput.JumpDown)
                {
                    if (climber.TryLunge()) { mode = Mode.Lunge; lungeT = 0f; lungeVel = bodyUp * 3.3f - wallN * 0.2f; audio.Play("slide", player.transform.position, 0.3f, 1.4f); return; }
                    Log(Loc.T("Need both axes in to lunge."));
                }
                if (GameInput.Crouch) { StartFall(0f); Log(Loc.T("Let go.")); return; }
                // 翻上去：有一只镐打在顶上的平面
                for (int h = 0; h < 2; h++)
                {
                    if (climber.Axes[h].Planted && climber.Axes[h].Normal.Y > 0.5f && move.y > 0.5f)
                    {
                        var flatIn = Vector3.ProjectOnPlane(-wallN, Vector3.up).normalized;
                        var top = AxePoint(h) + Vector3.up * 0.05f + flatIn * 0.5f;
                        climber.ReleaseAll();
                        player.SetSuspended(false);
                        player.Teleport(top, Mathf.Atan2(flatIn.x, flatIn.z) * Mathf.Rad2Deg);
                        mode = Mode.Walk;
                        Log(Loc.T("Climbed over."));
                        return;
                    }
                }
                // 两只都插着、一按 WASD：先插的那只拔出来
                if (moving && climber.PlantedCount == 2 && swingT[0] < 0f && swingT[1] < 0f)
                {
                    int old = climber.Older;
                    climber.Release(old);
                    audio.Play("slide", AxePoint(old), 0.25f, 1.5f);
                }
            }
            // 身体：WASD 贴着冰面（沿身体的上 / 右）挪；不按 W 时慢慢往下坠到手臂吊直
            var root = climbPos;
            var vel = (Right * move.x + bodyUp * move.y) * 0.9f;
            if (move.y < 0.2f) vel -= bodyUp * 0.5f;
            root += vel * dt;
            // 躯干转到和冰面平行（胶囊沿身体打射线拟合冰面），再吸向冰面
            root = Orient(root, dt);
            root = Attract(root, dt);
            // 约束：每只插着的镐，同侧的肩到镐头不超过手臂 + 镐柄；肩最高拉到镐头下面 0.4 m（沿身体的上）。
            // 每轮最后把胶囊推出冰面 —— 胶囊说了算，人永远不进冰
            for (int it = 0; it < 3; it++)
            {
                for (int h = 0; h < 2; h++)
                {
                    if (!climber.Axes[h].Planted) continue;
                    var head = AxePoint(h);
                    var sh = root + ShoulderOffset(h);
                    float above = Vector3.Dot(sh - head, bodyUp) + 0.4f;
                    if (above > 0f) { root -= bodyUp * above; sh = root + ShoulderOffset(h); }
                    var v = sh - head;
                    if (v.magnitude > ArmLen + AxeLen) root += head + v.normalized * (ArmLen + AxeLen) - sh;
                }
                root = Depenetrate(root);
            }
            climbPos = root;
            SyncRig();
            footL = Foot(root, -1f);
            footR = Foot(root, +1f);
            if (climber.Step(dt, true, false) == Climber.Event.Exhausted) Log(Loc.T("No strength left — you let go."));
            if (climber.PlantedCount == 0 && swingT[0] < 0f && swingT[1] < 0f) StartFall(0f);
        }

        /// <summary>冰爪：从身体轴上脚的高度往冰面打射线，踩在冰面上（画面用）。身体离冰面远了，膝盖朝冰面弯。</summary>
        Vector3 Foot(Vector3 root, float side)
        {
            var origin = root + bodyUp * 0.35f + Right * (0.13f * side) + wallN * 0.1f;
            if (Raycast(origin, -wallN, CapsuleRadius + 0.6f, out var hit)) return hit.point + wallN * 0.12f + bodyUp * 0.06f;
            return root + bodyUp * 0.1f + Right * (0.13f * side) - wallN * 0.1f;   // 脚踩空了，悬着
        }

        void StepLunge(float dt)
        {
            lungeT += dt;
            lungeVel += Vector3.down * 9.81f * dt;
            var p = Depenetrate(climbPos + lungeVel * dt);
            climbPos = p;
            SyncRig();
            footL = p + bodyUp * 0.1f - Right * 0.13f - wallN * 0.15f;
            footR = p + bodyUp * 0.1f + Right * 0.13f - wallN * 0.15f;
            if (lungeT > 0.85f && climber.PlantedCount == 0) { StartFall(lungeVel.y); Log(Loc.T("Missed the lunge.")); }
        }

        // ---------------- 身体、镐 ----------------
        // 每只镐用三样东西描述：握点 G、柄的方向 U（握点 → 镐头）、镐尖大致朝哪 F。交给 SkinnedBody：手先顺着前臂，
        // 再最小地转到柄对上 U、镐尖对上 F（手腕和柄的角度由 IK 决定，不是固定 90°）。插着的镐：镐头在冰里，柄指向肩膀那边。

        readonly Vector3[] fG = new Vector3[2], fU = { Vector3.up, Vector3.up }, fF = { Vector3.forward, Vector3.forward };
        readonly Vector3[] sG = new Vector3[2], sU = new Vector3[2], sF = new Vector3[2];   // 挥之前
        bool frameInit;
        const float AxeLen = 0.5f;   // 握点到镐头

        static Quaternion AxeRot(Vector3 up, Vector3 pick)
        {
            var f = Vector3.ProjectOnPlane(pick, up);
            if (f.sqrMagnitude < 1e-5f) f = Vector3.ProjectOnPlane(Vector3.forward, up);
            return Quaternion.LookRotation(f.normalized, up.normalized);
        }

        /// <summary>插在 head 的镐：柄从镐头指向肩膀那边（手吊在镐下面，顺着拉的方向）。</summary>
        void PlantedFrame(int h, Vector3 head, Vector3 n, out Vector3 g, out Vector3 u, out Vector3 f)
        {
            var toShoulder = Shoulder(h) + Vector3.up * 0.1f - head;
            var dir = toShoulder.sqrMagnitude > 1e-4f ? toShoulder.normalized : (Vector3.down + n * 0.4f).normalized;
            dir = Vector3.Slerp(dir, (Vector3.down + n * 0.4f).normalized, 0.25f);
            g = head + dir * AxeLen;
            u = -dir;
            f = -n;
        }

        void RestFrame(int h, out Vector3 g, out Vector3 u, out Vector3 f)
        {
            var sh = Shoulder(h);
            var face = Facing;
            if (climber.Axes[h].Planted) { PlantedFrame(h, AxePoint(h), AxeNormal(h), out g, out u, out f); return; }
            bool aiming = h == aimHand && (OnWall || (aimHit && aimInReach));
            if (aiming)
            {
                // 举着镐，跟着准星：握点在头边上往准星那边伸一点，柄朝上略往后仰，镐尖指着准星
                // 握点在头边上、往后拉一点，柄往后仰 —— 镐头离冰面至少 HeadClearance，不会还没砸就穿进冰里
                var toward = aimHit ? (aimPoint - sh) : player.Cam.transform.forward;
                g = sh + BodyUp * 0.15f - face * 0.18f + Vector3.ProjectOnPlane(toward, BodyUp).normalized * 0.06f + Right * (h == 0 ? -0.08f : 0.08f);
                u = (BodyUp * 0.75f - face * 0.6f).normalized;
                var head = g + u * AxeLen;
                if (Raycast(head - face * 0.3f, face, 1.2f, out var wh))
                {
                    float gap = Vector3.Dot(head - wh.point, -face);
                    if (gap < HeadClearance) g -= face * (HeadClearance - gap);
                }
                f = aimHit ? aimPoint - (g + u * AxeLen) : player.Cam.transform.forward;
                return;
            }
            if (OnWall)
            {
                g = sh + BodyUp * 0.1f - face * 0.08f + Right * (h == 0 ? -0.12f : 0.12f);
                u = BodyUp;
                f = face;
                return;
            }
            // 走路：镐握在身侧，柄朝前上，镐尖朝前
            g = sh + Vector3.down * 0.5f + face * 0.12f + Right * (h == 0 ? -0.04f : 0.04f);
            u = (Vector3.up + face * 0.6f).normalized;
            f = face;
        }

        void UpdateBody(float dt)
        {
            if (!body.Valid || !body.HasGrip) return;
            var hands = new FirstPersonBody.HandTargets { Weight = 1f, HasAxe = true, HasLeft = true, HasRight = true };
            float k = 1f - Mathf.Exp(-dt * 16f);
            for (int h = 0; h < 2; h++)
            {
                RestFrame(h, out var g, out var u, out var f);
                if (swingT[h] >= 0f)
                {
                    // 挥：从挥之前的样子 → 举到头后上方（镐头朝后）→ 砸到插点上
                    var sh = Shoulder(h);
                    var wg = sh + BodyUp * (0.25f + WindupBack * 0.5f) - Facing * WindupBack;   // 往后上方摆得远，行程长
                    var wu = (-Facing * 0.9f + BodyUp * 0.3f).normalized;
                    var wf = BodyUp;
                    Vector3 hg, hu, hf;
                    if (swingHit[h]) PlantedFrame(h, swingPoint[h], swingNormal[h], out hg, out hu, out hf);
                    else { hg = swingPoint[h] - BodyUp * 0.4f; hu = BodyUp; hf = Facing; }
                    float t = swingT[h];
                    if (t < 0.5f) { float q = Smooth(t / 0.5f); g = Vector3.Lerp(sG[h], wg, q); u = Vector3.Slerp(sU[h], wu, q); f = Vector3.Slerp(sF[h], wf, q); }
                    else { float q = Smooth((t - 0.5f) / 0.5f); q *= q; g = Vector3.Lerp(wg, hg, q); u = Vector3.Slerp(wu, hu, q); f = Vector3.Slerp(wf, hf, q); }
                    fG[h] = g; fU[h] = u.normalized; fF[h] = f;
                }
                else if (!frameInit) { fG[h] = g; fU[h] = u.normalized; fF[h] = f; }
                else
                {
                    fG[h] = Vector3.Lerp(fG[h], g, k);
                    fU[h] = Vector3.Slerp(fU[h], u.normalized, k).normalized;
                    fF[h] = Vector3.Slerp(fF[h], f, k);
                }
                handNow[h] = fG[h];
                var head = fG[h] + fU[h] * AxeLen;
                if (h == 0) { hands.Left = fG[h]; hands.AxeHeadLeft = head; hands.AxePickLeft = fF[h]; }
                else { hands.Right = fG[h]; hands.AxeHeadRight = head; hands.AxePickRight = fF[h]; }
            }
            frameInit = true;
            float lean = 0f;
            if (OnWall)
            {
                hands.HasFacing = true;
                hands.Facing = Facing;
                hands.HasRootPose = true;                          // 躯干平行于冰面（反斜坡后仰、正斜坡前倾）
                hands.RootPos = climbPos;
                hands.RootRot = Quaternion.LookRotation(Facing, bodyUp);
                hands.HasFeet = true;
                hands.FootLeft = footL;
                hands.FootRight = footR;
                // 弓背：往下看得越多，上身越往后让（离开冰面），才看得到脚下
                float lookDown = Mathf.Clamp01((-player.Cam.transform.forward.y - 0.15f) / 0.6f);
                lean = -(8f + LeanMax * lookDown);
            }
            // 挂墙时身体的根直接给（climbPos，镜头在它前面 WallBackOffset）；走路时身体在镜头后 0.2 m
            body.Update(dt, player, 0.2f, player.CrouchAmount, lean, hands);
        }

        static float Smooth(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }

        /// <summary>镐的画面：插着的镐头在冰里、柄指向实际的拳头；没插的画在拳头里（按手骨现在的位置）。</summary>
        void UpdateAxes()
        {
            for (int h = 0; h < 2; h++)
            {
                Vector3 p; Quaternion r;
                bool grip = body.Valid && body.HasGrip;
                if (climber.Axes[h].Planted && swingT[h] < 0f)
                {
                    var head = AxePoint(h);
                    Vector3 fist = fG[h];
                    if (grip) body.GripPose(h == 0, out fist, out _);
                    var u = (head - fist).sqrMagnitude > 1e-4f ? (head - fist).normalized : Vector3.up;
                    r = AxeRot(u, -AxeNormal(h));
                    p = head - u * AxeLen;
                }
                else if (grip) body.GripPose(h == 0, out p, out r);
                else { p = fG[h]; r = AxeRot(fU[h], fF[h]); }
                axeVis[h].SetPositionAndRotation(p, r);
            }
        }

        void Decal(Vector3 p, Vector3 n)
        {
            var d = MeshKit.MakeBox("Hit", new Vector3(0.06f, 0.06f, 0.01f), Mats.Solid(new Color(0.2f, 0.3f, 0.38f)), transform, p + n * 0.005f, false);
            d.transform.rotation = Quaternion.LookRotation(n);
            chips.Add((d, Time.time + 25f));
        }

        void Chips(Vector3 p, Vector3 n, int count)
        {
            for (int i = 0; i < count; i++)
            {
                float s = Random.Range(0.04f, 0.09f);
                var c = MeshKit.MakeBox("Chip", new Vector3(s, s * 0.6f, s), iceChipMat, transform, p + n * 0.06f, true);
                var rb = c.AddComponent<Rigidbody>();
                rb.mass = 0.2f;
                var v = n * Random.Range(1f, 2.2f) + Random.insideUnitSphere * 0.8f;
#if UNITY_6000_0_OR_NEWER
                rb.linearVelocity = v;
#else
                rb.velocity = v;
#endif
                chips.Add((c, Time.time));
            }
        }

        void Log(string s)
        {
            log.Add(s);
            if (log.Count > 6) log.RemoveAt(0);
        }

        // ---------------- 界面 ----------------

        void OnGUI()
        {
            float k = Mathf.Max(0.75f, Screen.height / 1080f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(k, k, 1f));
            float W = Screen.width / k, H = 1080f;
            var bold = new GUIStyle(GUI.skin.label) { fontSize = 18, alignment = TextAnchor.MiddleCenter };
            if (mode == Mode.Loading)
            {
                GUI.Label(new Rect(0, H * 0.45f, W, 40), Loc.F("Digging the pit… {0}%", (world.VoxelProgress * 100f).ToString("F0")), bold);
                return;
            }
            // 准星：绿 = 冰、够得着；红 = 够不着或插不住
            bool good = aimHit && aimInReach && aimKind == IceKind.Ice;
            var cross = new GUIStyle(bold);
            cross.normal.textColor = !aimHit ? Color.white : (good ? new Color(0.55f, 1f, 0.6f) : new Color(1f, 0.45f, 0.4f));
            GUI.Label(new Rect(W * 0.5f - 10, H * 0.5f - 12, 20, 24), "+", cross);
            if (aimHit && aimKind != IceKind.Ice)
            {
                var st = new GUIStyle(bold) { fontSize = 16 };
                st.normal.textColor = cross.normal.textColor;
                GUI.Label(new Rect(0, H * 0.5f + 16, W, 26), aimKind == IceKind.Rock ? Loc.T("Rock — the axe bounces off") : Loc.T("Snow — no hold"), st);
            }
            // 体力条（PEAK 式：重量占掉右边一截）
            float bw = 460f, bh = 16f, bx = W * 0.5f - bw * 0.5f, by = H - 70f;
            DrawRect(new Rect(bx - 2, by - 2, bw + 4, bh + 4), new Color(0f, 0f, 0f, 0.55f));
            float wf = climber.WeightFraction;
            if (wf > 0f) DrawRect(new Rect(bx + bw * (1f - wf), by, bw * wf, bh), new Color(0.45f, 0.2f, 0.14f, 0.95f));
            float frac = climber.Stamina / Climber.BaseStamina;
            DrawRect(new Rect(bx, by, bw * frac, bh), frac < 0.25f ? new Color(1f, 0.55f, 0.3f) : new Color(0.92f, 0.94f, 0.96f));
            var small = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleCenter };
            GUI.Label(new Rect(bx, by - 24, bw, 20), Loc.F("Stamina {0} / {1}", climber.Stamina.ToString("F0"), climber.StaminaMax.ToString("F0")), small);
            // 提示
            string hint = mode switch
            {
                Mode.Walk => Loc.T("LMB: swing an axe into the ice"),
                Mode.Hang => Loc.T("LMB: swing the free axe · WASD: move (pulls out the first axe) · Space: lunge · C: let go · W at the top: climb over"),
                Mode.Lunge => Loc.T("Now! LMB to stick an axe"),
                _ => Loc.T("Falling — LMB to try to catch the ice"),
            };
            GUI.Label(new Rect(0, H - 44, W, 24), hint, small);
            // 面板（深色底；Tab 或按住 Alt 放出鼠标才能点）
            DrawRect(new Rect(6, 6, 372, 700), new Color(0.07f, 0.08f, 0.09f, 0.88f));
            GUILayout.BeginArea(new Rect(14, 12, 356, 690));
            GUILayout.Label(Loc.T("IceLab — Tab or hold Alt: free the mouse"));
            GUILayout.Label(Loc.T("Tuning: select IceLab in the Hierarchy, edit in the Inspector"));
            GUILayout.Label(Loc.F("Carried weight {0} kg", CarriedKg.ToString("F0")));
            GUILayout.Label(Loc.F("Field of view {0}°", Fov.ToString("F0")));
            GUILayout.Label(Loc.F("Swing reach {0} m (arm + axe is about 1.1 m)", Reach.ToString("F2")));
            string ms = mode switch { Mode.Walk => Loc.T("on foot"), Mode.Hang => Loc.T("hanging"), Mode.Lunge => Loc.T("lunging"), _ => Loc.T("falling") };
            GUILayout.Label(Loc.F("Depth {0} m · {1}", (-player.transform.position.y).ToString("F1"), ms));
            GUILayout.Label(Loc.T("F5 rim · F6 deck 30 m · F7 deck 52 m · F8 refill stamina"));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Loc.T("Rim"))) { Spawn(spawnRim, -90f); Log(Loc.T("Back to the rim.")); }
            if (GUILayout.Button(Loc.T("Deck 30 m"))) { Spawn(spawnDeck30, 90f); Log(Loc.T("Back to the 30 m deck.")); }
            if (GUILayout.Button(Loc.T("Deck 52 m"))) { Spawn(spawnDeck52, 90f); Log(Loc.T("Back to the 52 m deck.")); }
            GUILayout.EndHorizontal();
            if (GUILayout.Button(Loc.T("Refill stamina"))) { climber.Stamina = climber.StaminaMax; Log(Loc.T("Stamina refilled.")); }
            GUILayout.Space(6);
            foreach (var l in log) GUILayout.Label(l);
            GUILayout.EndArea();
        }

        static Texture2D white;

        static void DrawRect(Rect r, Color c)
        {
            if (white == null) { white = new Texture2D(1, 1); white.SetPixel(0, 0, Color.white); white.Apply(); }
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, white);
            GUI.color = old;
        }
    }
}
