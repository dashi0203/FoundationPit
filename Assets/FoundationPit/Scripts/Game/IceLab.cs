using System.Collections.Generic;
using FoundationPit.Sim;
using FoundationPit.Sim.Voxel;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// IceLab：攀冰实验场景（2026-12-02）。在 Unity 里新建一个空场景、存成 "IceLab"，按 Play 就进这里（GameRoot.Boot 按场景名分流）。
    /// 只生成坑东边大冰瀑那一段（x 10–50、z ±18、坑沿到 76 m），30 m 和 52 m 各搭一块落脚的木台子，76 m 一张安全网。
    /// 规则在 Sim/IceClimb.cs（冰的状态、体力条、腐冰滑脱）；这里打射线、摆身体（SkinnedBody：手 IK 到镐上、冰爪踩冰面）、出声音。
    ///   左键 / 右键：挥左镐 / 右镐（打在准星上，够得着才行）。挂着时只有另一只镐插着才能拔这只。
    ///   空格：跳起插镐（两只镐都插着时），在空中按左 / 右键插住。C / Ctrl：松手。W：镐打在顶上的平面时翻上去。
    ///   掉下去的前 0.6 秒按左 / 右键可以自救插镐（花一大截体力）。Tab：放出鼠标操作面板。
    /// </summary>
    public sealed class IceLab : MonoBehaviour
    {
        enum Mode { Loading, Walk, Hang, Lunge, Fall }

        const float X0 = 10f, X1 = 50f, Z0 = -18f, Z1 = 18f, YMin = -76f;
        const float SwingTime = 0.24f, Reach = 1.15f;

        WorldBuilder world;
        AudioBank audio;
        PlayerRig player;
        SkinnedBody body;
        readonly Climber climber = new Climber();
        Mode mode = Mode.Loading;
        float hour = 10f;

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
        string aimText = "";
        Color aimColor = Color.white;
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
                    Log(Loc.T("Ready. Face the ice and swing with LMB / RMB."));
                }
                return;
            }
            if (GameInput.InventoryDown) SetCursor(!cursorFree);
            player.ControlEnabled = !cursorFree;

            float zero = Climber.ZeroLineDepth(hour);
            UpdateAim(zero);
            bool input = !cursorFree;
            for (int h = 0; h < 2; h++)
            {
                bool down = input && (h == 0 ? GameInput.PrimaryDown : GameInput.SecondaryDown);
                if (!down) continue;
                if (mode == Mode.Lunge || (mode == Mode.Fall && fallT < 0.6f)) QuickStrike(h, zero);
                else if (mode == Mode.Walk || mode == Mode.Hang) StartSwing(h, zero);
            }
            for (int h = 0; h < 2; h++)
            {
                if (swingT[h] < 0f) continue;
                swingT[h] += dt / SwingTime;
                if (swingT[h] >= 1f) { swingT[h] = -1f; Resolve(h); }
            }

            switch (mode)
            {
                case Mode.Walk: StepWalk(dt); break;
                case Mode.Hang: StepHang(dt); break;
                case Mode.Lunge: StepLunge(dt); break;
                case Mode.Fall: StepFall(dt); break;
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

        Vector3 Right => Vector3.Cross(Vector3.up, mode == Mode.Hang || mode == Mode.Lunge ? -wallN : player.Facing).normalized;

        Vector3 Shoulder(int h) => player.transform.position + Vector3.up * 1.42f + Right * (h == 0 ? -0.2f : 0.2f);

        bool Aim(out RaycastHit best, float range = 2.2f)
        {
            best = default;
            var cam = player.Cam.transform;
            var hits = Physics.RaycastAll(cam.position, cam.forward, range, ~0, QueryTriggerInteraction.Ignore);
            float bd = float.MaxValue;
            foreach (var hit in hits)
            {
                if (hit.collider.transform.IsChildOf(player.transform) || hit.collider.transform.IsChildOf(body.Root)) continue;
                if (hit.distance < bd) { bd = hit.distance; best = hit; }
            }
            return bd < float.MaxValue;
        }

        IceKind KindAt(Vector3 point, Vector3 normal, float zero)
        {
            var p = point - normal * 0.08f;
            var mat = world.Voxels.MaterialAt(p.x, p.y, p.z);
            if (mat == VoxelMat.Air)
            {
                p = point - normal * 0.25f;
                mat = world.Voxels.MaterialAt(p.x, p.y, p.z);
            }
            if (mat == VoxelMat.Air) return IceKind.Rock;   // 台子、安全网之类的
            return Climber.Classify(mat, -point.y, zero);
        }

        void UpdateAim(float zero)
        {
            aimText = "";
            if (!Aim(out var hit, 3f)) return;
            var kind = KindAt(hit.point, hit.normal, zero);
            bool inReach = Vector3.Distance(hit.point, Shoulder(0)) < Reach || Vector3.Distance(hit.point, Shoulder(1)) < Reach;
            switch (kind)
            {
                case IceKind.Brittle: aimText = Loc.T("Hard brittle ice — 2–3 swings"); aimColor = new Color(0.75f, 0.9f, 1f); break;
                case IceKind.Good: aimText = Loc.T("Good ice — one swing"); aimColor = new Color(0.6f, 1f, 0.7f); break;
                case IceKind.Rotten: aimText = Loc.T("Rotten ice — sticks, then slides out"); aimColor = new Color(1f, 0.75f, 0.4f); break;
                case IceKind.Rock: aimText = Loc.T("Rock — the axe bounces off"); aimColor = new Color(0.8f, 0.8f, 0.8f); break;
                case IceKind.Snow: aimText = Loc.T("Snow — no hold"); aimColor = Color.white; break;
            }
            if (!inReach) aimText += "  " + Loc.T("(out of reach)");
        }

        // ---------------- 挥镐 ----------------

        void StartSwing(int h, float zero)
        {
            if (swingT[h] >= 0f) return;
            int other = 1 - h;
            if (mode == Mode.Hang)
            {
                if (climber.Axes[h].Planted && !climber.Axes[other].Planted)
                {
                    Log(Loc.T("That's the only axe holding you."));
                    return;
                }
                climber.Release(h);   // 拔出来再挥
            }
            swingHit[h] = false;
            if (Aim(out var hit) && Vector3.Distance(hit.point, Shoulder(h)) < Reach)
            {
                swingHit[h] = true;
                swingPoint[h] = hit.point;
                swingNormal[h] = hit.normal;
                swingKind[h] = KindAt(hit.point, hit.normal, zero);
            }
            else swingPoint[h] = player.Cam.transform.position + player.Cam.transform.forward * 0.9f;
            swingStart[h] = handNow[h];
            swingT[h] = 0f;
        }

        /// <summary>跳起来 / 掉下去的一瞬间插镐：不挥，直接判定。</summary>
        void QuickStrike(int h, float zero)
        {
            if (!Aim(out var hit) || Vector3.Distance(hit.point, Shoulder(h)) > Reach) return;
            swingHit[h] = true;
            swingPoint[h] = hit.point;
            swingNormal[h] = hit.normal;
            swingKind[h] = KindAt(hit.point, hit.normal, zero);
            if (mode == Mode.Fall) climber.Stamina = Mathf.Max(0f, climber.Stamina - 15f);   // 自救插镐很费劲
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
                    audio.Play(swingKind[h] == IceKind.Rotten ? "slide" : "knife", p, 0.9f, swingKind[h] == IceKind.Rotten ? 0.7f : 1.35f);
                    Decal(p, n);
                    if (mode != Mode.Hang) EnterHang(n);
                    break;
                case StrikeResult.Chipped:
                    audio.Play("ice", p, 0.9f, 1.2f + Random.Range(-0.1f, 0.1f));
                    Chips(p, n, 3);
                    break;
                case StrikeResult.Bounced:
                    audio.Play("clunk", p, 0.8f, 2.2f);
                    break;
                case StrikeResult.Sank:
                    audio.Play("slide", p, 0.4f, 1.8f);
                    break;
                case StrikeResult.TooTired:
                    Log(Loc.T("Too tired to swing."));
                    break;
            }
            if (mode == Mode.Hang && climber.PlantedCount == 0) StartFall(0f);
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

        // ---------------- 各个状态 ----------------

        void StepWalk(float dt)
        {
            climber.Step(dt, false, player.Grounded);
            climber.FeetSet = false;
        }

        Vector3 Slipped(int h)
        {
            var a = climber.Axes[h];
            return new Vector3(a.Point.X, a.Point.Y - a.Slip, a.Point.Z);
        }

        void StepHang(float dt)
        {
            // 平均的墙面法线（水平）
            var nsum = Vector3.zero;
            for (int h = 0; h < 2; h++)
                if (climber.Axes[h].Planted) nsum += new Vector3(climber.Axes[h].Normal.X, 0f, climber.Axes[h].Normal.Z);
            if (nsum.sqrMagnitude > 0.01f) wallN = Vector3.Slerp(wallN, nsum.normalized, 1f - Mathf.Exp(-dt * 6f));

            if (!cursorFree)
            {
                if (GameInput.JumpDown)
                {
                    if (climber.TryLunge()) { mode = Mode.Lunge; lungeT = 0f; lungeVel = Vector3.up * 3.3f - wallN * 0.2f; audio.Play("slide", player.transform.position, 0.3f, 1.4f); return; }
                    Log(Loc.T("Need both axes in, and the stamina, to lunge."));
                }
                if (GameInput.Crouch) { StartFall(0f); Log(Loc.T("Let go.")); return; }
                // 翻上去：有一只镐打在顶上的平面
                for (int h = 0; h < 2; h++)
                {
                    var a = climber.Axes[h];
                    if (a.Planted && a.Normal.Y > 0.5f && GameInput.Move.y > 0.5f)
                    {
                        var top = Slipped(h) + Vector3.up * 0.05f - wallN * 0.5f;
                        climber.ReleaseAll();
                        player.SetSuspended(false);
                        player.Teleport(top, Mathf.Atan2(-wallN.x, -wallN.z) * Mathf.Rad2Deg);   // 面朝刚爬上来的方向
                        mode = Mode.Walk;
                        Log(Loc.T("Climbed over."));
                        return;
                    }
                }
            }
            // 身体挂在镐下面：双镐挂在中间、单镐偏到那一边；新的一镐高了就往上拉（花体力）
            var target = player.transform.position;
            int n = climber.PlantedCount;
            if (n == 2) target = (Slipped(0) + Slipped(1)) * 0.5f - Vector3.up * 2.25f + wallN * 0.42f;
            else if (n == 1)
            {
                int h = climber.Axes[0].Planted ? 0 : 1;
                target = Slipped(h) - Vector3.up * 2.3f + wallN * 0.42f + Right * (h == 0 ? 0.15f : -0.15f);
            }
            var cur = player.transform.position;
            var next = Vector3.MoveTowards(cur, target, dt * 1.4f);
            climber.Pull(next.y - cur.y);
            player.SetSuspendedPosition(next);
            // 冰爪：从脚的位置往墙里打射线
            climber.FeetSet = false;
            footL = Foot(next, -1f);
            footR = Foot(next, +1f);
            var ev = climber.Step(dt, true, false);
            if (ev == Climber.Event.Ripped0 || ev == Climber.Event.Ripped1)
            {
                audio.Play("slide", Slipped(ev == Climber.Event.Ripped0 ? 0 : 1), 1f, 0.6f);
                Log(Loc.T("The axe ripped out of the rotten ice!"));
            }
            if (ev == Climber.Event.Exhausted) Log(Loc.T("No strength left — you let go."));
            if (climber.PlantedCount == 0) StartFall(0f);
        }

        Vector3 Foot(Vector3 root, float side)
        {
            var origin = root + Vector3.up * 0.25f + Right * (0.13f * side) + wallN * 0.7f;
            var hits = Physics.RaycastAll(origin, -wallN, 1.4f, ~0, QueryTriggerInteraction.Ignore);
            float bd = float.MaxValue; RaycastHit best = default;
            foreach (var hit in hits)
            {
                if (hit.collider.transform.IsChildOf(player.transform)) continue;
                if (hit.distance < bd) { bd = hit.distance; best = hit; }
            }
            if (bd < float.MaxValue)
            {
                climber.FeetSet = true;
                return best.point + wallN * 0.12f + Vector3.up * 0.06f;
            }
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

        void StepFall(float dt)
        {
            fallT += dt;
            climber.Step(dt, false, false);
        }

        // ---------------- 身体、镐 ----------------

        void UpdateBody(float dt)
        {
            if (!body.Valid) return;
            var hands = new FirstPersonBody.HandTargets { Weight = 1f, HasPalm = true, PalmLeft = -wallN, PalmRight = -wallN, Grip = 0.04f };
            bool onWall = mode == Mode.Hang || mode == Mode.Lunge;
            for (int h = 0; h < 2; h++)
            {
                Vector3 grip;
                bool has = true;
                var a = climber.Axes[h];
                var sh = Shoulder(h);
                if (swingT[h] >= 0f)
                {
                    // 挥：先举到头后上方，再砸到点上
                    var windup = sh + Vector3.up * 0.5f + (onWall ? wallN : -player.Facing) * 0.25f;
                    var hitGrip = swingPoint[h] - Vector3.up * 0.3f + (swingHit[h] ? swingNormal[h] * 0.1f : Vector3.zero);
                    float t = swingT[h];
                    grip = t < 0.45f ? Vector3.Lerp(swingStart[h], windup, Smooth(t / 0.45f)) : Vector3.Lerp(windup, hitGrip, Smooth((t - 0.45f) / 0.55f));
                }
                else if (a.Planted) grip = Slipped(h) - Vector3.up * 0.3f + wallN * 0.12f;
                else if (onWall) grip = sh + Vector3.up * 0.2f + wallN * 0.3f;   // 拿着镐，举在头边上准备
                else { has = false; grip = sh + Vector3.down * 0.55f; }
                handNow[h] = grip;
                if (h == 0) { hands.HasLeft = has; hands.Left = grip; } else { hands.HasRight = has; hands.Right = grip; }
            }
            if (onWall)
            {
                hands.HasFacing = true;
                hands.Facing = -wallN;
                hands.HasFeet = true;
                hands.FootLeft = footL;
                hands.FootRight = footR;
            }
            body.Update(dt, player, onWall ? 0f : 0.2f, player.CrouchAmount, 0f, hands);
        }

        static float Smooth(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }

        void UpdateAxes()
        {
            for (int h = 0; h < 2; h++)
            {
                var axe = axeVis[h];
                var a = climber.Axes[h];
                var hand = body.Valid ? body.HandBone(h == 0) : null;
                var handPos = hand != null ? hand.position : handNow[h];
                if (a.Planted && swingT[h] < 0f)
                {
                    var head = Slipped(h);
                    var up = (head - handPos).normalized;
                    var fwd = Vector3.ProjectOnPlane(-new Vector3(a.Normal.X, a.Normal.Y, a.Normal.Z), up);
                    if (fwd.sqrMagnitude < 1e-4f) fwd = -wallN;
                    axe.SetPositionAndRotation(head - up * 0.5f, Quaternion.LookRotation(fwd.normalized, up));
                }
                else
                {
                    bool onWall = mode == Mode.Hang || mode == Mode.Lunge;
                    Vector3 up, fwd;
                    if (swingT[h] >= 0f || onWall)
                    {
                        up = (handPos - Shoulder(h)).normalized;
                        fwd = Vector3.ProjectOnPlane(onWall ? -wallN : player.Facing, up);
                    }
                    else
                    {
                        up = Vector3.down;   // 走路时镐垂在手里，镐尖朝前
                        fwd = player.Facing;
                    }
                    if (fwd.sqrMagnitude < 1e-4f) fwd = player.Facing;
                    axe.SetPositionAndRotation(handPos, Quaternion.LookRotation(fwd.normalized, up));
                }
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
                float s = Random.Range(0.05f, 0.12f);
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
            float k = Screen.height / 1080f;
            GUI.matrix = Matrix4x4.Scale(new Vector3(k, k, 1f));
            float W = Screen.width / k, H = 1080f;
            var bold = new GUIStyle(GUI.skin.label) { fontSize = 18, alignment = TextAnchor.MiddleCenter };
            if (mode == Mode.Loading)
            {
                GUI.Label(new Rect(0, H * 0.45f, W, 40), Loc.F("Digging the pit… {0}%", (world.VoxelProgress * 100f).ToString("F0")), bold);
                return;
            }
            // 准星 + 冰的状态
            GUI.Label(new Rect(W * 0.5f - 10, H * 0.5f - 12, 20, 24), "+", bold);
            if (aimText.Length > 0)
            {
                var st = new GUIStyle(bold) { fontSize = 16 };
                st.normal.textColor = aimColor;
                GUI.Label(new Rect(0, H * 0.5f + 16, W, 26), aimText, st);
            }
            // 体力条（PEAK 式：重量占掉右边一截）
            float bw = 460f, bh = 16f, bx = W * 0.5f - bw * 0.5f, by = H - 70f;
            DrawRect(new Rect(bx - 2, by - 2, bw + 4, bh + 4), new Color(0f, 0f, 0f, 0.55f));
            float wf = climber.WeightFraction;
            if (wf > 0f) DrawRect(new Rect(bx + bw * (1f - wf), by, bw * wf, bh), new Color(0.45f, 0.2f, 0.14f, 0.95f));
            float frac = climber.Stamina / Climber.BaseStamina;
            DrawRect(new Rect(bx, by, bw * frac, bh), frac < 0.25f ? new Color(1f, 0.55f, 0.3f) : new Color(0.92f, 0.94f, 0.96f));
            var small = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleCenter };
            GUI.Label(new Rect(bx, by - 24, bw, 20), Loc.F("Stamina {0} / {1}", climber.Stamina.ToString("F0"), climber.StaminaMax.ToString("F0")) + (climber.FeetSet ? "  · " + Loc.T("crampons in") : ""), small);
            // 提示
            string hint = mode switch
            {
                Mode.Walk => Loc.T("LMB / RMB: swing left / right axe at the ice"),
                Mode.Hang => Loc.T("LMB / RMB: re-swing an axe (the other one must hold) · Space: lunge · C: let go · W: climb over the top"),
                Mode.Lunge => Loc.T("Now! LMB / RMB to stick an axe"),
                _ => Loc.T("Falling — LMB / RMB to try to catch the ice"),
            };
            GUI.Label(new Rect(0, H - 44, W, 24), hint, small);
            // 面板
            GUILayout.BeginArea(new Rect(12, 12, 360, 520), GUI.skin.box);
            GUILayout.Label(Loc.T("IceLab — Tab: free the mouse"));
            GUILayout.Label(Loc.F("Time {0}:00 · 0 °C line at {1} m", Mathf.FloorToInt(hour).ToString("00"), Climber.ZeroLineDepth(hour).ToString("F0")));
            hour = GUILayout.HorizontalSlider(hour, 0f, 24f);
            GUILayout.Label(Loc.F("Carried weight {0} kg", climber.CarriedKg.ToString("F0")));
            climber.CarriedKg = Mathf.Round(GUILayout.HorizontalSlider(climber.CarriedKg, 0f, 40f));
            climber.InfiniteStamina = GUILayout.Toggle(climber.InfiniteStamina, Loc.T("Infinite stamina"));
            GUILayout.Label(Loc.F("Stamina drain × {0}", climber.DrainScale.ToString("F2")));
            climber.DrainScale = GUILayout.HorizontalSlider(climber.DrainScale, 0.25f, 2f);
            string ms = mode switch { Mode.Walk => Loc.T("on foot"), Mode.Hang => Loc.T("hanging"), Mode.Lunge => Loc.T("lunging"), _ => Loc.T("falling") };
            GUILayout.Label(Loc.F("Depth {0} m · {1}", (-player.transform.position.y).ToString("F1"), ms));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Loc.T("Rim"))) Spawn(spawnRim, -90f);
            if (GUILayout.Button(Loc.T("Deck 30 m"))) Spawn(spawnDeck30, 90f);
            if (GUILayout.Button(Loc.T("Deck 52 m"))) Spawn(spawnDeck52, 90f);
            GUILayout.EndHorizontal();
            if (GUILayout.Button(Loc.T("Refill stamina"))) climber.Stamina = climber.StaminaMax;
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
