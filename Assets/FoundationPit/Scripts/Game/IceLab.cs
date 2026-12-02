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
    /// </summary>
    public sealed class IceLab : MonoBehaviour
    {
        enum Mode { Loading, Walk, Hang, Lunge, Fall }

        const float X0 = 10f, X1 = 50f, Z0 = -18f, Z1 = 18f, YMin = -76f;
        const float SwingTime = 0.24f, Reach = 1.15f;
        const float ArmLen = 0.62f, ShoulderUp = 1.42f, ShoulderSide = 0.2f, ChestGap = 0.45f;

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
        Vector3 wallN = Vector3.left;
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

            UpdateAim();
            if (player.ControlEnabled && GameInput.PrimaryDown)
            {
                if (mode == Mode.Lunge || (mode == Mode.Fall && fallT < 0.6f)) QuickStrike();
                else if (mode == Mode.Walk || mode == Mode.Hang) StartSwing();
            }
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
        Vector3 Facing => OnWall ? -wallN : player.Facing;
        Vector3 Right => Vector3.Cross(Vector3.up, Facing).normalized;
        Vector3 ShoulderOffset(int h) => Vector3.up * ShoulderUp + Right * (h == 0 ? -ShoulderSide : ShoulderSide);
        Vector3 Shoulder(int h) => player.transform.position + ShoulderOffset(h);
        Vector3 AxePoint(int h) { var a = climber.Axes[h]; return new Vector3(a.Point.X, a.Point.Y, a.Point.Z); }
        Vector3 AxeNormal(int h) { var a = climber.Axes[h]; return new Vector3(a.Normal.X, a.Normal.Y, a.Normal.Z); }
        /// <summary>握在镐柄上的手（镐头往下 0.3 m、离冰面 0.12 m）。</summary>
        static Vector3 GripFor(Vector3 point, Vector3 normal) => point - Vector3.up * 0.3f + normal * 0.12f;

        bool Raycast(Vector3 from, Vector3 dir, float range, out RaycastHit best)
        {
            best = default;
            var hits = Physics.RaycastAll(from, dir, range, ~0, QueryTriggerInteraction.Ignore);
            float bd = float.MaxValue;
            foreach (var hit in hits)
            {
                if (hit.collider.transform.IsChildOf(player.transform) || (body.Valid && hit.collider.transform.IsChildOf(body.Root))) continue;
                if (hit.collider.name == "Chip") continue;
                if (hit.distance < bd) { bd = hit.distance; best = hit; }
            }
            return bd < float.MaxValue;
        }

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
            return Vector3.Dot(aimPoint - player.transform.position, Right) >= 0f ? 1 : 0;
        }

        void UpdateAim()
        {
            var cam = player.Cam.transform;
            aimHit = Raycast(cam.position, cam.forward, 2.6f, out var hit);
            if (aimHit) { aimPoint = hit.point; aimNormal = hit.normal; aimKind = KindAt(hit.point, hit.normal); }
            aimHand = NextHand();
            aimInReach = aimHit && Vector3.Distance(GripFor(aimPoint, aimNormal), Shoulder(aimHand)) < ArmLen + 0.12f
                         || aimHit && Vector3.Distance(aimPoint, Shoulder(aimHand)) < Reach;
        }

        // ---------------- 挥镐 ----------------

        void StartSwing()
        {
            int h = aimHand;
            if (swingT[h] >= 0f) return;
            if (mode == Mode.Hang && climber.Axes[h].Planted)
            {
                if (climber.PlantedCount < 2) return;   // 不会把唯一挂着的那只拔掉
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
            swingT[h] = 0f;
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
            var hn = Vector3.ProjectOnPlane(n, Vector3.up);
            wallN = hn.sqrMagnitude > 0.01f ? hn.normalized : -player.Facing;
            player.SetSuspended(true);
            mode = Mode.Hang;
        }

        void StartFall(float vy)
        {
            climber.ReleaseAll();
            player.SetSuspended(false);
            player.Launch(vy);
            mode = Mode.Fall;
            fallT = 0f;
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
            // 墙面法线（水平）：插着的镐的平均，没有的话从胸口往墙里打一条
            var nsum = Vector3.zero;
            for (int h = 0; h < 2; h++) if (climber.Axes[h].Planted) nsum += Vector3.ProjectOnPlane(AxeNormal(h), Vector3.up);
            if (nsum.sqrMagnitude > 0.01f) wallN = Vector3.Slerp(wallN, nsum.normalized, 1f - Mathf.Exp(-dt * 6f));

            var move = player.ControlEnabled ? GameInput.Move : Vector2.zero;
            bool moving = move.sqrMagnitude > 0.04f;
            if (player.ControlEnabled)
            {
                if (GameInput.JumpDown)
                {
                    if (climber.TryLunge()) { mode = Mode.Lunge; lungeT = 0f; lungeVel = Vector3.up * 3.3f - wallN * 0.2f; audio.Play("slide", player.transform.position, 0.3f, 1.4f); return; }
                    Log(Loc.T("Need both axes in to lunge."));
                }
                if (GameInput.Crouch) { StartFall(0f); Log(Loc.T("Let go.")); return; }
                // 翻上去：有一只镐打在顶上的平面
                for (int h = 0; h < 2; h++)
                {
                    if (climber.Axes[h].Planted && climber.Axes[h].Normal.Y > 0.5f && move.y > 0.5f)
                    {
                        var top = AxePoint(h) + Vector3.up * 0.05f - wallN * 0.5f;
                        climber.ReleaseAll();
                        player.SetSuspended(false);
                        player.Teleport(top, Mathf.Atan2(-wallN.x, -wallN.z) * Mathf.Rad2Deg);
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
            // 身体：WASD 贴着冰面上下左右挪；不按 W 时慢慢往下坠到手臂吊直
            var root = player.transform.position;
            var vel = (Right * move.x + Vector3.up * move.y) * 0.9f;
            if (move.y < 0.2f) vel += Vector3.down * 0.5f;
            root += vel * dt;
            // 约束：每只插着的镐，同侧的肩到握点不超过手臂长；肩不能高过握点（最多拉到握点齐肩）
            for (int it = 0; it < 3; it++)
                for (int h = 0; h < 2; h++)
                {
                    if (!climber.Axes[h].Planted) continue;
                    var grip = GripFor(AxePoint(h), AxeNormal(h));
                    var sh = root + ShoulderOffset(h);
                    if (sh.y > grip.y - 0.05f) { root.y -= sh.y - (grip.y - 0.05f); sh = root + ShoulderOffset(h); }
                    var v = sh - grip;
                    if (v.magnitude > ArmLen) root += grip + v.normalized * ArmLen - sh;
                }
            // 贴着冰面：胸口离冰面 ChestGap
            if (Raycast(root + Vector3.up * 1.3f + wallN * 1f, -wallN, 3f, out var wall))
            {
                float gap = Vector3.Dot(root + Vector3.up * 1.3f - wall.point, wallN);
                root += wallN * (ChestGap - gap) * Mathf.Clamp01(dt * 6f);
                if (climber.PlantedCount == 0) wallN = Vector3.ProjectOnPlane(wall.normal, Vector3.up).normalized;
            }
            player.SetSuspendedPosition(root);
            footL = Foot(root, -1f);
            footR = Foot(root, +1f);
            if (climber.Step(dt, true, false) == Climber.Event.Exhausted) Log(Loc.T("No strength left — you let go."));
            if (climber.PlantedCount == 0 && swingT[0] < 0f && swingT[1] < 0f) StartFall(0f);
        }

        /// <summary>冰爪：从脚的位置往墙里打射线，踩在冰面上（画面用）。</summary>
        Vector3 Foot(Vector3 root, float side)
        {
            var origin = root + Vector3.up * 0.25f + Right * (0.13f * side) + wallN * 0.7f;
            if (Raycast(origin, -wallN, 1.4f, out var hit)) return hit.point + wallN * 0.12f + Vector3.up * 0.06f;
            return root + Vector3.up * 0.1f + Right * (0.13f * side) + wallN * 0.1f;   // 脚踩空了，悬着
        }

        void StepLunge(float dt)
        {
            lungeT += dt;
            lungeVel += Vector3.down * 9.81f * dt;
            var p = player.transform.position + lungeVel * dt;
            player.SetSuspendedPosition(p);
            footL = p + Vector3.up * 0.1f - Right * 0.13f + wallN * 0.15f;
            footR = p + Vector3.up * 0.1f + Right * 0.13f + wallN * 0.15f;
            if (lungeT > 0.85f && climber.PlantedCount == 0) { StartFall(lungeVel.y); Log(Loc.T("Missed the lunge.")); }
        }

        // ---------------- 身体、镐 ----------------

        void UpdateBody(float dt)
        {
            if (!body.Valid) return;
            var hands = new FirstPersonBody.HandTargets { Weight = 1f, HasPalm = true, PalmLeft = -Facing, PalmRight = -Facing, Grip = 0.04f };
            for (int h = 0; h < 2; h++)
            {
                Vector3 grip;
                bool has = true;
                var sh = Shoulder(h);
                if (swingT[h] >= 0f)
                {
                    // 挥：先举到头后上方，再砸到点上
                    var windup = sh + Vector3.up * 0.5f - Facing * 0.25f;
                    var hitGrip = swingHit[h] ? GripFor(swingPoint[h], swingNormal[h]) : swingPoint[h] - Vector3.up * 0.3f;
                    float t = swingT[h];
                    grip = t < 0.45f ? Vector3.Lerp(swingStart[h], windup, Smooth(t / 0.45f)) : Vector3.Lerp(windup, hitGrip, Smooth((t - 0.45f) / 0.55f));
                }
                else if (climber.Axes[h].Planted) grip = GripFor(AxePoint(h), AxeNormal(h));
                else if (h == aimHand && (OnWall || (aimHit && aimInReach)))
                {
                    // 空着的那只手：举着镐，跟着准星（往要砍的地方伸一半，镐尖指着它）
                    var ready = sh + Vector3.up * 0.25f - Facing * 0.05f;
                    var target = aimHit ? GripFor(aimPoint, aimNormal) : sh + player.Cam.transform.forward * 0.5f;
                    grip = Vector3.Lerp(ready, target, 0.45f);
                    var off = grip - sh;
                    if (off.magnitude > ArmLen) grip = sh + off.normalized * ArmLen;
                }
                else if (OnWall) grip = sh + Vector3.up * 0.15f - Facing * 0.1f + Right * (h == 0 ? -0.1f : 0.1f);
                else { has = false; grip = sh + Vector3.down * 0.55f; }
                handNow[h] = Vector3.Lerp(handNow[h], grip, 1f - Mathf.Exp(-dt * 18f));
                if (h == 0) { hands.HasLeft = has; hands.Left = handNow[h]; } else { hands.HasRight = has; hands.Right = handNow[h]; }
            }
            if (OnWall)
            {
                hands.HasFacing = true;
                hands.Facing = Facing;
                hands.HasFeet = true;
                hands.FootLeft = footL;
                hands.FootRight = footR;
            }
            body.Update(dt, player, OnWall ? 0f : 0.2f, player.CrouchAmount, 0f, hands);
        }

        static float Smooth(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }

        void UpdateAxes()
        {
            for (int h = 0; h < 2; h++)
            {
                var axe = axeVis[h];
                var hand = body.Valid ? body.HandBone(h == 0) : null;
                var handPos = hand != null ? hand.position : handNow[h];
                if (climber.Axes[h].Planted && swingT[h] < 0f)
                {
                    var head = AxePoint(h);
                    var up = (head - handPos).normalized;
                    var fwd = Vector3.ProjectOnPlane(-AxeNormal(h), up);
                    if (fwd.sqrMagnitude < 1e-4f) fwd = Facing;
                    axe.SetPositionAndRotation(head - up * 0.5f, Quaternion.LookRotation(fwd.normalized, up));
                    continue;
                }
                Vector3 upv, fwdv;
                bool aiming = h == aimHand && aimHit && (OnWall || aimInReach) && swingT[h] < 0f;
                if (aiming)
                {
                    // 镐尖指着准星：柄从手往上，镐尖朝准星点
                    upv = (Vector3.up * 0.8f + (handPos - Shoulder(h)).normalized * 0.4f).normalized;
                    fwdv = Vector3.ProjectOnPlane(aimPoint - handPos, upv);
                }
                else if (swingT[h] >= 0f || OnWall)
                {
                    upv = (handPos - Shoulder(h)).normalized;
                    fwdv = Vector3.ProjectOnPlane(Facing, upv);
                }
                else
                {
                    upv = Vector3.down;   // 走路时镐垂在手里，镐尖朝前
                    fwdv = player.Facing;
                }
                if (fwdv.sqrMagnitude < 1e-4f) fwdv = Facing;
                axe.SetPositionAndRotation(handPos, Quaternion.LookRotation(fwdv.normalized, upv));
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
            DrawRect(new Rect(6, 6, 372, 470), new Color(0.07f, 0.08f, 0.09f, 0.88f));
            GUILayout.BeginArea(new Rect(14, 12, 356, 460));
            GUILayout.Label(Loc.T("IceLab — Tab or hold Alt: free the mouse"));
            GUILayout.Label(Loc.F("Carried weight {0} kg", climber.CarriedKg.ToString("F0")));
            climber.CarriedKg = Mathf.Round(GUILayout.HorizontalSlider(climber.CarriedKg, 0f, 40f));
            climber.InfiniteStamina = GUILayout.Toggle(climber.InfiniteStamina, Loc.T("Infinite stamina"));
            GUILayout.Label(Loc.F("Stamina drain × {0}", climber.DrainScale.ToString("F2")));
            climber.DrainScale = GUILayout.HorizontalSlider(climber.DrainScale, 0.25f, 2f);
            string ms = mode switch { Mode.Walk => Loc.T("on foot"), Mode.Hang => Loc.T("hanging"), Mode.Lunge => Loc.T("lunging"), _ => Loc.T("falling") };
            GUILayout.Label(Loc.F("Depth {0} m · {1}", (-player.transform.position.y).ToString("F1"), ms));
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
