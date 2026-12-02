using System.Collections.Generic;
using FoundationPit.Sim;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// HoistLab：平台物理的实验场景。在 Unity 里新建一个空场景、存成 "HoistLab"，按 Play 就进这里（GameRoot.Boot 按场景名分流）。
    /// 只有提升机 + 平台 + 一面北壁（每 5 m 一条刻度），没有坑、小镇、毒气、玩家。
    ///   镜头：按住右键转视角，WASD 移动，E / Q 上下，Shift 快；默认跟着平台走
    ///   货：左边选一种货 → 鼠标对着平台，线框按 0.125 m 吸附 → 左键放下（放下的那一刻变成刚体）· R 转 90°
    ///       X 删掉鼠标下的货 · F 绑 / 解（整堆）· G 护栏门
    ///   面板：挡位 / STOP / 手轮 / 瞬移深度 / 断缆；地面风速、风向、阵风、风巷；稳绳；结霜；时间流速、暂停、单步
    /// 规则和游戏里一样：Hoist + HoistSway + PitWind + PlatformPhysics，1/120 s 固定小步。
    /// </summary>
    public sealed class LabRoot : MonoBehaviour
    {
        const float H = 1f / 120f;
        const float PanelWidth = 360f;

        Hoist hoist;
        readonly HoistSway sway = new HoistSway();
        readonly PitWind wind = new PitWind { SurfaceSpeed = 8f };
        PlatformPhysics phys;
        HoistView hoistView;
        AudioBank audio;
        Camera cam;
        Transform world;
        LineRenderer ghost;

        float timeScale = 1f, acc, simTime, draft = 0.5f, vibration = 1f;
        Transform comMark;
        float platformHalf = 0.875f, pendingHalf = -1f; // 平台半宽：默认 1.75 m 见方（2026-12-02 用户定）；1.5 = 3 × 3 m
        RailStyle railStyle = RailStyle.ToeOnly; // 默认没有护栏，只有 10 cm 踢脚板（2026-12-01 用户定试这个）
        bool paused, follow = true;
        int stepRequests;
        float yaw, pitch;
        float uiScale = 1f;  // 面板缩放（在按屏幕高度自动放大的基础上再乘）
        Vector3 camOffset = new Vector3(4.5f, 2.6f, -4.5f);
        ItemDef selected;
        float placeYaw;          // 放的朝向（平台坐标，度）：R 点一下转到下一个 90°，按住 R 慢慢转
        float rHold = -1f;
        // ---- 第一人称（P 切换）：走上平台，手上拿货、放货、推货；Tab 放出鼠标点面板 ----
        PlayerRig player;
        bool walking, cursorFree;
        ItemDef held;
        float heldDamage;
        Transform heldVis;
        bool playerOn;
        Vector3 playerLocal;
        PhysCargo standingOn;
        Vector3 standingAt;
        const float Reach = 2.6f;
        float teleportDepth = 50f;
        Vector2 scroll;
        float prevDepth;
        string hover = "";
        readonly List<string> log = new List<string>();
        readonly List<(GameObject go, float t)> fallen = new List<(GameObject, float)>();

        void Start()
        {
            foreach (var c in FindObjectsByTypeCompat<Camera>()) c.gameObject.SetActive(false);
            foreach (var l in FindObjectsByTypeCompat<Light>()) l.gameObject.SetActive(false);
            QualitySettings.vSyncCount = 1;
            Application.targetFrameRate = 120;
            PsxGlobals.Init();

            audio = new AudioBank(transform);
            hoist = new Hoist(teleportDepth) { Power = true, UpClipDepth = 0f, DownClipDepth = 148f };
            prevDepth = hoist.Depth;
            hoist.KnockStrength = 1f;     // 一卡一卡：钢缆过天轮咯噔、导向套粘滑（平滑的低频摇摆容易晕车）
            sway.SleeveFriction = 80f;    // 300 N 时风巷的风也推不动，平台一直卡着（2026-12-01 用户反馈看不出效果）
            hoist.DesyncRate = 1f;        // 四台旧稳车不同步：偏载的平台越开越歪
            BuildPlatform();

            var camGo = new GameObject("LabCamera");
            cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 600f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.16f, 0.18f, 0.21f);
            camGo.AddComponent<AudioListener>();
            var sun = new GameObject("LabSun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            sun.intensity = 1.1f;
            RenderSettings.ambientLight = new Color(0.45f, 0.47f, 0.5f);
            RenderSettings.fog = false;

            var g = new GameObject("LabGhost");
            ghost = g.AddComponent<LineRenderer>();
            ghost.sharedMaterial = Mats.Line(Color.green);
            ghost.useWorldSpace = true;
            ghost.widthMultiplier = 0.01f;
            ghost.positionCount = 0;
            LookAtPlatform();
            Log(Loc.T("HoistLab ready. Pick an item on the left, aim at the deck, LMB to place."));
        }

        /// <summary>搭提升机 + 平台（按当前尺寸）。换尺寸时整套拆掉重搭，货清空，提升机的状态（深度、钢缆）保留。</summary>
        void BuildPlatform()
        {
            world = new GameObject("LabWorld").transform;
            world.SetParent(transform, false);
            hoist.Half = platformHalf;
            hoistView = new HoistView(world, hoist, new PlatformCargo(), audio, platformHalf) { Sway = sway };
            hoistView.HideModelRails(); // 先藏掉模型自带的护栏，再让 PlatformPhysics 按段搭会断的护栏（顺序反了会把新护栏也藏掉）
            phys = new PlatformPhysics(hoistView.Platform, "LabPlatform", platformHalf);
            SetRailStyle(railStyle);
            BuildWall();
            // 重心标记（货 + 控制台，投影在甲板上）
            comMark = new GameObject("ComMark").transform;
            comMark.SetParent(hoistView.Platform, false);
            var cm = Mats.Solid(new Color(1f, 0.82f, 0.25f));
            MeshKit.MakeBox("a", new Vector3(0.3f, 0.01f, 0.03f), cm, comMark, Vector3.zero, false);
            MeshKit.MakeBox("b", new Vector3(0.03f, 0.01f, 0.3f), cm, comMark, Vector3.zero, false);
        }

        void Rebuild(float half)
        {
            bool gateOpen = phys.HasRails && phys.GateOpen;
            float frost = phys.Frost;
            int level = phys.RailLevel;
            phys.Destroy();
            foreach (var f in fallen) if (f.go != null) Destroy(f.go);
            fallen.Clear();
            Destroy(world.gameObject);
            platformHalf = half;
            sway.X = sway.Z = sway.VX = sway.VZ = 0f;
            BuildPlatform();
            if (walking) player.Teleport(hoistView.Platform.TransformPoint(new Vector3(0.2f, 0.05f, 0.2f)), yaw);
            phys.Frost = frost;
            SetRailStyle(railStyle);
            phys.RailLevel = level;
            if (gateOpen) { phys.GateOpen = true; hoistView.SetGate(true); }
            Log(Loc.F("Platform is now {0} × {0} m", (2f * half).ToString("0.##")));
        }

        void OnDestroy()
        {
            phys?.Destroy();
            PsxGlobals.Shutdown();
        }

#if UNITY_2023_1_OR_NEWER
        static T[] FindObjectsByTypeCompat<T>() where T : Object => Object.FindObjectsByType<T>(FindObjectsSortMode.None);
#else
        static T[] FindObjectsByTypeCompat<T>() where T : Object => Object.FindObjectsOfType<T>();
#endif

        /// <summary>北壁（提升线这一段）+ 每 5 m 一条刻度，看得出平台在动、离墙多远。</summary>
        void BuildWall()
        {
            var conc = Mats.Solid(new Color(0.42f, 0.42f, 0.4f));
            MeshKit.MakeBox("LabWall", new Vector3(24f, 156f, 0.6f), conc, world, new Vector3(0f, -76f, WorldLayout.NorthWallZ + 0.3f), false);
            var mark = Mats.Solid(new Color(0.85f, 0.75f, 0.3f));
            var mark10 = Mats.Solid(new Color(0.9f, 0.3f, 0.2f));
            for (int d = 0; d <= (int)WorldLayout.PitDepth; d += 5)
                MeshKit.MakeBox("Mark" + d, new Vector3(d % 10 == 0 ? 6f : 3f, 0.08f, 0.05f), d % 10 == 0 ? mark10 : mark, world, new Vector3(-6f, -d, WorldLayout.NorthWallZ - 0.02f), false);
            foreach (var v in WorldLayout.Vents)
                MeshKit.MakeBox("Vent", new Vector3(2.4f, 2.8f, 0.05f), Mats.Solid(new Color(0.08f, 0.08f, 0.08f)), world, new Vector3(v.X, -v.Depth, WorldLayout.NorthWallZ - 0.03f), false);
        }

        void Log(string s)
        {
            log.Add(s);
            if (log.Count > 7) log.RemoveAt(0);
        }

        static Quaternion PlatformRot(Hoist h) => Quaternion.Euler(Mathf.Atan(h.TiltZ) * Mathf.Rad2Deg, 0f, -Mathf.Atan(h.TiltX) * Mathf.Rad2Deg);

        /// <summary>面板的缩放：和 HUD 一样按屏幕高度放大（4K 约 2.7 倍），再乘 uiScale。</summary>
        float GuiScale => Mathf.Max(1f, Screen.height / 800f) * uiScale;

        bool MouseOverPanel => GameInput.MousePosition.x < (PanelWidth + 10f) * GuiScale;

        void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            if (pendingHalf > 0f) { Rebuild(pendingHalf); pendingHalf = -1f; }

            // ---- 推进（固定小步） ----
            if (!paused) acc += dt * timeScale;
            int steps = 0;
            while ((acc >= H || stepRequests > 0) && steps < 48)
            {
                if (acc >= H) acc -= H; else stepRequests--;
                SimStep();
                steps++;
            }
            if (acc > H * 48f) acc = 0f;

            hoistView.Update(dt, simTime);
            hoistView.Console.Refresh(dt, simTime);
            phys.SyncVisuals();
            phys.MassAndCenter(false, 0f, 0f, out _, out float mx, out float mz);
            comMark.localPosition = new Vector3(mx, 0.015f, mz);
            for (int k = fallen.Count - 1; k >= 0; k--)
                if (fallen[k].go == null || Time.time - fallen[k].t > 25f) { if (fallen[k].go != null) Destroy(fallen[k].go); fallen.RemoveAt(k); }

            if (GameInput.WalkToggleDown) SetWalking(!walking);
            UpdateRotation(dt);
            if (walking) UpdateWalking(dt);
            else
            {
                UpdateCamera(dt);
                UpdateCursorTools();
            }
        }

        void UpdateRotation(float dt)
        {
            if (GameInput.RotateDown) rHold = 0f;
            if (rHold >= 0f && GameInput.RotateHeld)
            {
                rHold += dt;
                if (rHold > 0.25f) placeYaw = Mathf.Repeat(placeYaw + 40f * dt, 360f);   // 按住：慢慢转（斜着架到扶手上）
            }
            if (rHold >= 0f && GameInput.RotateUp)
            {
                if (rHold <= 0.25f) placeYaw = Mathf.Repeat(Mathf.Floor(placeYaw / 90f + 0.001f) * 90f + 90f, 360f); // 点一下：下一个 90°
                rHold = -1f;
            }
        }

        // ---------------- 第一人称 ----------------

        void SetWalking(bool on)
        {
            if (on == walking) return;
            walking = on;
            if (on)
            {
                if (player == null)
                {
                    player = PlayerRig.Create(transform, hoistView.Platform.position + Vector3.up * 0.1f, yaw);
                    player.ColliderHit = OnPlayerHit;
                }
                player.gameObject.SetActive(true);
                player.RideCandidate = hoistView.Platform;
                player.Teleport(hoistView.Platform.TransformPoint(new Vector3(0.2f, 0.05f, 0.2f)), yaw);
                cam.gameObject.SetActive(false);
                cursorFree = false;
                Log(Loc.T("Walking. Tab frees the mouse for the panel, P goes back to the free camera."));
            }
            else
            {
                DropHeld();
                player.gameObject.SetActive(false);
                cam.gameObject.SetActive(true);
                playerOn = false;
                phys.SetPlayer(null);
            }
        }

        void UpdateWalking(float dt)
        {
            ghost.positionCount = 0;
            hover = "";
            if (GameInput.InventoryDown) cursorFree = !cursorFree;
            Cursor.lockState = cursorFree ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = cursorFree;
            player.RideCandidate = hoistView.Platform;
            player.ControlEnabled = !cursorFree;
            player.SpeedFactor = held != null ? Mathf.Clamp(1f - held.Mass / 90f, 0.55f, 1f) : 1f;
            player.Tick(dt);

            // 掉下平台：放回甲板上（实验场景不死人）
            var plat = hoistView.Platform;
            if (player.transform.position.y < plat.position.y - 4f)
            {
                player.Teleport(plat.TransformPoint(new Vector3(0.2f, 0.05f, 0.2f)), yaw);
                Log(Loc.T("You fell off. Back on the platform."));
            }

            // 在平台上：位置给重心和物理（人挡住滑过来的货）；站在货上：体重压在那件货上
            playerOn = player.Ride != null;
            playerLocal = plat.InverseTransformPoint(player.transform.position);
            phys.SetPlayer(playerOn ? playerLocal : (Vector3?)null);
            standingOn = null;
            if (Physics.Raycast(player.transform.position + Vector3.up * 0.3f, Vector3.down, out var gh, 0.6f, ~0, QueryTriggerInteraction.Ignore))
            {
                var c = PlatformPhysics.FromProxy(gh.collider);
                if (c != null && phys.Items.Contains(c)) { standingOn = c; standingAt = plat.InverseTransformPoint(gh.point); }
            }

            // 手上的货：举在面前
            if (heldVis != null)
            {
                var ct = player.Cam.transform;
                heldVis.position = ct.position + ct.forward * 0.75f + Vector3.down * (0.35f + held.Height * 0.3f);
                heldVis.rotation = plat.rotation * Quaternion.Euler(0f, placeYaw, 0f);
            }
            if (GameInput.GateDown) ToggleGate();
            if (cursorFree) return;

            var cam2 = player.Cam.transform;
            var o = plat.InverseTransformPoint(cam2.position);
            var d = plat.InverseTransformDirection(cam2.forward);
            bool got = phys.Raycast(o, d, held != null ? Reach + 1.2f : Reach, out var hit, out var cargo);
            if (held != null)
            {
                hover = Loc.F("Holding {0} ({1} kg)", Loc.T(held.Name), held.Mass.ToString("F0")) + "   " + Loc.T("LMB place · R tap 90° / hold to turn slowly · RMB throw away");
                if (GameInput.SecondaryDown) { DropHeld(); return; }
                if (!got) return;
                bool ok = phys.PlacementPose(held, placeYaw, hit.point, out var pos, out var q, out string why);
                DrawGhost(held, q, pos, ok ? new Color(0.5f, 1f, 0.5f) : new Color(1f, 0.35f, 0.3f));
                if (!ok) hover += "\n" + why;
                if (ok && GameInput.PrimaryDown)
                {
                    phys.Spawn(held, pos, q, heldDamage);
                    audio.Play("thud", plat.TransformPoint(pos), 0.6f, held.Mass > 100f ? 0.7f : 1.1f);
                    Destroy(heldVis.gameObject);
                    heldVis = null;
                    held = null;
                }
                return;
            }
            if (!got) return;
            var rail = phys.RailAt(hit.collider);
            if (rail != null) hover = Loc.F("{0}: {1}%", RailName(rail.Part.Kind), (rail.Part.Health * 100f).ToString("F0"));
            if (cargo == null) return;
            hover = CargoInfo(cargo) + "\n" + (cargo.Def.Carryable ? Loc.T("LMB pick up") : Loc.T("Too heavy to lift: walk into it to push")) + "   " + Loc.T("F strap · X delete");
            if (GameInput.DeleteDown) { phys.Remove(cargo); return; }
            if (GameInput.StrapDown)
            {
                if (!phys.ToggleStrap(cargo)) Log(Loc.T("No straps left"));
                else audio.Play("ratchet", plat.TransformPoint(cargo.Body.position));
                return;
            }
            if (GameInput.PrimaryDown && cargo.Def.Carryable)
            {
                if (cargo.Strapped) { Log(Loc.T("Remove the strap first (F)")); return; }
                var def = cargo.Def;
                float dmg = cargo.Damage;
                placeYaw = Mathf.Repeat(Quaternion.Angle(Quaternion.identity, cargo.Body.rotation) < 0.01f ? 0f : cargo.Body.rotation.eulerAngles.y, 360f);
                phys.Remove(cargo);
                Hold(def, dmg);
                audio.Play("thud", plat.TransformPoint(hit.point), 0.4f, 1.4f);
            }
        }

        /// <summary>把一件货放到手上（面板上选货、从平台上拿起来都走这里）。</summary>
        void Hold(ItemDef def, float damage)
        {
            DropHeld();
            held = def;
            heldDamage = damage;
            heldVis = phys.MakeHandVisual(def, transform);
        }

        void DropHeld()
        {
            if (heldVis != null) Destroy(heldVis.gameObject);
            heldVis = null;
            held = null;
        }

        /// <summary>走进货里：按货的轻重推它（重的推得慢）；绑着的推不动。</summary>
        void OnPlayerHit(ControllerColliderHit h)
        {
            var c = PlatformPhysics.FromProxy(h.collider);
            if (c == null || !phys.Items.Contains(c) || c.Strapped) return;
            var dir = h.moveDirection;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f || h.normal.y > 0.6f) return; // 站在它上面不算推
            float speed = Mathf.Clamp(1.6f - c.Def.Mass / 200f, 0.25f, 1.2f);
            phys.Push(c, hoistView.Platform.InverseTransformDirection(dir.normalized) * speed);
        }

        string CargoInfo(PhysCargo cargo)
        {
            var v = PlatformPhysics.GetVelocity(cargo.Body);
            return $"{Loc.T(cargo.Def.Name)}  {cargo.Def.Mass:F0} kg  μ {cargo.Def.Friction * phys.FrictionScale:F2}  {(cargo.Strapped ? Loc.T("strapped") : "")}  " +
                   $"{(cargo.Body.IsSleeping() ? Loc.T("asleep") : $"{v.magnitude:F2} m/s")}  " + (cargo.Damage > 0.01f ? Loc.F("damaged {0}%", (cargo.Damage * 100f).ToString("F0")) : "");
        }

        void SimStep()
        {
            phys.MassAndCenter(playerOn, playerLocal.x, playerLocal.z, out float m, out float cx, out float cz);
            if (playerOn && held != null)
            {
                // 手上拿着的货也压在平台上（在人站的位置）
                cx = (cx * m + playerLocal.x * held.Mass) / (m + held.Mass);
                cz = (cz * m + playerLocal.z * held.Mass) / (m + held.Mass);
                m += held.Mass;
            }
            if (standingOn != null) phys.PlayerWeight(standingOn, standingAt, ItemCatalog.PlayerMass + (held != null ? held.Mass : 0f));
            hoist.Step(H, m, cx, cz, PitWind.VentEnvelope(hoist.Depth) * draft, simTime);
            foreach (var he in hoist.Events)
                if (he.Kind == HoistEventKind.Knock) audio.Play("clunk", hoistView.CornerWorld(he.Corner) + Vector3.up * 3f, Mathf.Clamp01(he.Amount * 4f), 0.7f);
            wind.At(hoist.Depth, simTime, draft, out float wx, out float wz);
            phys.WindArea(out float ax, out float az);
            sway.Step(H, hoist.Depth, hoist.RopeLength, hoist.Mass, wx, wz, ax, az);
            foreach (var e in sway.Events)
            {
                Log(e.Kind == SwayEventKind.Snag ? Loc.T("The platform caught on the landing edge.") : Loc.F("Bump {0} m/s ({1} g)", e.Speed.ToString("F2"), e.JoltG.ToString("F1")));
                audio.Play("clunk", hoistView.Platform.position, Mathf.Clamp01(0.3f + e.JoltG * 0.5f), 0.55f);
            }
            var rotNow = PlatformRot(hoist);
            hoist.RunningVibration(simTime, out float vx, out float vy0, out float vz);
            // 咯噔：速度突变直接算成这一步的加速度冲击（竖直往下一顿 + 导向套那里横着一抖）
            var knock = Vector3.zero;
            if (hoist.KnockDv > 0f)
            {
                var dir = Random.insideUnitCircle.normalized * (0.35f * hoist.KnockDv);
                sway.VX += dir.x;
                sway.VZ += dir.y;
                knock = new Vector3(dir.x, -hoist.KnockDv, dir.y) / H;
            }
            phys.Step(H, rotNow, new Vector3(sway.AX + vx * vibration, hoist.DeckAccel + vy0 * vibration, sway.AZ + vz * vibration) + knock);
            float vy = -(hoist.Depth - prevDepth) / H;
            prevDepth = hoist.Depth;
            for (int k = 0; k < phys.Events.Count; k++)
            {
                var e = phys.Events[k];
                switch (e.Kind)
                {
                    case PhysEventKind.Hit:
                        float strength = Mathf.Clamp(e.Amount / (0.8f * Mathf.Max(100f, hoist.Mass)), 0f, 2f);
                        if (strength > 0.03f)
                        {
                            hoist.Impact(strength, e.Local.x, e.Local.z);
                            audio.Play("thud", hoistView.Platform.TransformPoint(e.Local), Mathf.Clamp01(strength * 2f), 0.9f);
                        }
                        break;
                    case PhysEventKind.Damaged:
                        Log(Loc.F("{0} damaged {1}%", Loc.T(e.Cargo.Def.Name), (e.Cargo.Damage * 100f).ToString("F0")));
                        break;
                    case PhysEventKind.RailBroken:
                        RailDebris(e.Rail, rotNow, new Vector3(sway.VX, vy, sway.VZ));
                        Log(Loc.F("A rail broke ({0})", RailName(e.Rail.Part.Kind)));
                        audio.Play("snap", hoistView.Platform.TransformPoint(e.Rail.Center), 0.8f, 1.5f);
                        break;
                    case PhysEventKind.FellOut:
                        Fall(e.Cargo, rotNow, new Vector3(sway.VX, vy, sway.VZ));
                        break;
                }
            }
            simTime += H;
        }

        /// <summary>掉出平台：变成主场景里的普通刚体，真的掉下去（25 s 后删掉）。</summary>
        void Fall(PhysCargo c, Quaternion platformRot, Vector3 platformVel)
        {
            var v = phys.WorldVelocity(c, platformRot, platformVel);
            var worldPos = hoistView.Platform.TransformPoint(c.Body.position);
            var worldRot = hoistView.Platform.rotation * c.Body.rotation;
            var vis = phys.Remove(c, false);
            foreach (var pc in vis.GetComponents<Collider>()) Destroy(pc);   // 主场景的代理碰撞体换成下面这个刚体的
            var tag = vis.GetComponent<CargoProxyTag>();
            if (tag != null) Destroy(tag);
            var go = new GameObject("Fallen_" + c.Def.Id);
            go.transform.SetPositionAndRotation(worldPos, worldRot);
            vis.SetParent(go.transform, true);
            var bc = go.AddComponent<BoxCollider>();
            bc.size = new Vector3(c.Def.SubSizeX * PlatformPhysics.Sub, c.Def.Height, c.Def.SubSizeZ * PlatformPhysics.Sub);
            bc.center = new Vector3(0f, c.Def.Height * 0.5f, 0f);
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = c.Def.Mass;
            PlatformPhysics.SetVelocity(rb, v);
            fallen.Add((go, Time.time));
            Log(Loc.F("{0} fell off the platform", Loc.T(c.Def.Name)));
            audio.Play("slide", worldPos, 1f, 0.8f);
        }

        static string RailName(RailPartKind k) => k == RailPartKind.Toe ? Loc.T("toe board") : (k == RailPartKind.Mid ? Loc.T("mid rail") : Loc.T("top rail"));

        /// <summary>断掉的那一截护栏：变成主场景里的刚体，往外翻下去（25 s 后删掉）。</summary>
        void RailDebris(RailSeg seg, Quaternion platformRot, Vector3 platformVel)
        {
            var plat = hoistView.Platform;
            var go = new GameObject("RailDebris");
            go.transform.SetPositionAndRotation(plat.TransformPoint(seg.Center), plat.rotation * Quaternion.Euler(Random.Range(-8f, 8f), 0f, Random.Range(-8f, 8f)));
            MeshKit.MakeBox("piece", seg.Size, seg.Visual.GetComponent<Renderer>().sharedMaterial, go.transform, Vector3.zero, true);
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 8f;
            var outward = new Vector3(seg.Center.x, 0f, seg.Center.z).normalized;
            PlatformPhysics.SetVelocity(rb, platformVel + platformRot * (outward * 0.8f));
            rb.angularVelocity = Random.insideUnitSphere * 3f;
            fallen.Add((go, Time.time));
        }

        // ---------------- 镜头 ----------------

        void UpdateCamera(float dt)
        {
            bool look = GameInput.SecondaryHeld;
            Cursor.lockState = look ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !look;
            if (look)
            {
                var l = GameInput.LookDegrees;
                yaw += l.x;
                pitch = Mathf.Clamp(pitch - l.y, -85f, 85f);
            }
            var q = Quaternion.Euler(pitch, yaw, 0f);
            var mv = GameInput.Move;
            float up = (GameInput.FlyUpHeld ? 1f : 0f) - (GameInput.FlyDownHeld ? 1f : 0f);
            float speed = GameInput.Sprint ? 16f : 4f;
            var delta = (q * new Vector3(mv.x, 0f, mv.y) + Vector3.up * up) * speed * dt;
            camOffset += delta;
            var anchor = follow ? hoistView.Platform.position : Vector3.zero;
            cam.transform.SetPositionAndRotation(anchor + camOffset, q);
        }

        /// <summary>镜头转过去对着平台中心（开场、点按钮时）。</summary>
        void LookAtPlatform()
        {
            if (!follow) SetFollow(true);
            if (camOffset.sqrMagnitude < 4f) camOffset = new Vector3(4.5f, 2.6f, -4.5f);
            var dir = new Vector3(0f, 0.6f, 0f) - camOffset;
            yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            pitch = -Mathf.Asin(dir.y / dir.magnitude) * Mathf.Rad2Deg;
        }

        void SetFollow(bool on)
        {
            if (on == follow) return;
            var p = cam.transform.position;
            follow = on;
            camOffset = follow ? p - hoistView.Platform.position : p;
        }

        // ---------------- 鼠标：放 / 删 / 绑 ----------------

        void UpdateCursorTools()
        {
            ghost.positionCount = 0;
            hover = "";
            if (GameInput.GateDown) ToggleGate();
            if (GameInput.SecondaryHeld || MouseOverPanel) return;
            var ray = cam.ScreenPointToRay(GameInput.MousePosition);
            var plat = hoistView.Platform;
            var o = plat.InverseTransformPoint(ray.origin);
            var d = plat.InverseTransformDirection(ray.direction);
            if (!phys.Raycast(o, d, 200f, out var hit, out var cargo)) return;
            var rail = phys.RailAt(hit.collider);
            if (rail != null) hover = Loc.F("{0}: {1}%", RailName(rail.Part.Kind), (rail.Part.Health * 100f).ToString("F0"));

            if (cargo != null)
            {
                hover = CargoInfo(cargo);
                if (GameInput.DeleteDown) { phys.Remove(cargo); Log(Loc.F("Removed {0}", Loc.T(cargo.Def.Name))); return; }
                if (GameInput.StrapDown)
                {
                    if (!phys.ToggleStrap(cargo)) Log(Loc.T("No straps left"));
                    else audio.Play("ratchet", plat.TransformPoint(cargo.Body.position));
                    return;
                }
            }
            if (selected == null) return;
            bool ok = phys.PlacementPose(selected, placeYaw, hit.point, out var pos, out var q, out string why);
            DrawGhost(selected, q, pos, ok ? new Color(0.5f, 1f, 0.5f) : new Color(1f, 0.35f, 0.3f));
            if (!ok) hover = why;
            if (ok && GameInput.PrimaryDown)
            {
                phys.Spawn(selected, pos, q);
                audio.Play("thud", plat.TransformPoint(pos), 0.6f, selected.Mass > 100f ? 0.7f : 1.1f);
            }
        }

        void SetRailStyle(RailStyle st)
        {
            railStyle = st;
            phys.Style = st;
            hoistView.SetRails(st != RailStyle.ToeOnly);
            if (st != RailStyle.ToeOnly) hoistView.SetGate(phys.GateOpen);
        }

        void ToggleGate()
        {
            if (!phys.HasRails) { Log(Loc.T("No rails, no gate")); return; }
            bool open = !phys.GateOpen;
            phys.GateOpen = open;
            hoistView.SetGate(open);
            audio.Play("clunk", hoistView.Platform.position, 0.7f, 1.3f);
        }

        /// <summary>线框（转过的盒子，平台坐标）。</summary>
        void DrawGhost(ItemDef def, Quaternion q, Vector3 pos, Color c)
        {
            float hx = def.SubSizeX * PlatformPhysics.Sub * 0.5f, hz = def.SubSizeZ * PlatformPhysics.Sub * 0.5f, h = def.Height;
            var p = hoistView.Platform;
            Vector3 P(float x, float y, float z) => pos + q * new Vector3(x, y, z);
            var pts = new[]
            {
                P(-hx, 0, -hz), P(hx, 0, -hz), P(hx, 0, hz), P(-hx, 0, hz), P(-hx, 0, -hz),
                P(-hx, h, -hz), P(hx, h, -hz), P(hx, 0, -hz), P(hx, h, -hz),
                P(hx, h, hz), P(hx, 0, hz), P(hx, h, hz),
                P(-hx, h, hz), P(-hx, 0, hz), P(-hx, h, hz), P(-hx, h, -hz),
            };
            ghost.startColor = ghost.endColor = c;
            ghost.sharedMaterial.color = c;
            ghost.positionCount = pts.Length;
            for (int k = 0; k < pts.Length; k++) ghost.SetPosition(k, p.TransformPoint(pts[k]));
        }

        // ---------------- 一键货物 ----------------

        void RandomLoad(int count)
        {
            int placed = 0;
            for (int tries = 0; tries < count * 12 && placed < count; tries++)
            {
                var def = ItemCatalog.All[Random.Range(0, ItemCatalog.All.Count)];
                int r = Random.Range(0, 4);
                float span = platformHalf - 0.1f;
                var aim = new Vector3(Random.Range(-span, span), 3f, Random.Range(-span, span)); // 从上面扔下去：叠到最高处
                if (phys.PlacementPose(def, r, aim, out var pos, out var q, out _)) { phys.Spawn(def, pos, q, 0f, Vector3.zero, r); placed++; }
            }
            Log(Loc.F("Placed {0} items", placed));
        }

        /// <summary>示范：一块长木板架在左右扶手上（伸出平台两边各 0.25 m），上面放几件货，一件放在伸出去的那头。</summary>
        void BoardShelf()
        {
            var board = ItemCatalog.Get("long_board");
            var crate = ItemCatalog.Get("crate");
            float zb = -platformHalf * 0.5f, hh = platformHalf;
            // 两个周转箱当支撑（左右靠边），长木板从上面放下去架在箱子上（有护栏时会架在扶手上），两头伸出平台
            foreach (float sx in new[] { -1f, 1f })
                if (phys.PlacementPose(crate, 0, new Vector3(sx * (hh - 0.25f), 0f, zb), out var cp, out var cq, out _)) phys.Spawn(crate, cp, cq);
            if (!phys.PlacementPose(board, 0, new Vector3(0f, 3f, zb), out var pos, out var q, out string why)) { Log(why); return; }
            phys.Spawn(board, pos, q);
            int placed = 0;
            foreach (var (id, x) in new[] { ("tinned_food", -hh + 0.4f), ("typewriter", 0.1f), ("firebricks", hh - 0.5f), ("brass_valve", hh + 0.05f) })
            {
                var def = ItemCatalog.Get(id);
                if (phys.PlacementPose(def, 0, new Vector3(x, 3f, zb), out var p2, out var q2, out _)) { phys.Spawn(def, p2, q2); placed++; }
            }
            Log(Loc.F("Board shelf: {0} items on it", placed));
        }

        void Tower(string id, int count)
        {
            var def = ItemCatalog.Get(id);
            int placed = 0;
            for (int k = 0; k < count; k++)
                if (phys.PlacementPose(def, 0, new Vector3(platformHalf * 0.4f, 3f, -platformHalf * 0.4f), out var pos, out var q, out _)) { phys.Spawn(def, pos, q); placed++; }
            Log(Loc.F("Stacked {0} × {1}", placed, Loc.T(def.Name)));
        }

        // ---------------- 面板 ----------------

        void OnGUI()
        {
            if (hoist == null) return;
            if (walking)
            {
                // 准星 + 准星下面的提示（不缩放）
                GUI.matrix = Matrix4x4.identity;
                GUI.Label(new Rect(Screen.width * 0.5f - 6, Screen.height * 0.5f - 12, 20, 24), "+");
                if (hover.Length > 0)
                {
                    var st = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperCenter, fontSize = Mathf.RoundToInt(14 * GuiScale), wordWrap = true };
                    GUI.Label(new Rect(Screen.width * 0.2f, Screen.height * 0.55f, Screen.width * 0.6f, Screen.height * 0.2f), hover, st);
                }
            }
            float sc = GuiScale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(sc, sc, 1f));
            float hgt = Screen.height / sc;
            GUI.color = new Color(0.07f, 0.08f, 0.09f, 0.9f);
            GUI.DrawTexture(new Rect(0, 0, PanelWidth + 10f, hgt), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUILayout.BeginArea(new Rect(8, 8, PanelWidth, hgt - 16));
            scroll = GUILayout.BeginScrollView(scroll);

            // 语言 + 面板大小
            GUILayout.BeginHorizontal();
            for (int i = 0; i < Loc.Names.Length; i++)
            {
                bool cur = (int)Loc.Current == i;
                if (GUILayout.Button((cur ? "● " : "") + Loc.Names[i])) Loc.Set((Loc.Lang)i);
            }
            if (GUILayout.Button("A-", GUILayout.Width(34))) uiScale = Mathf.Max(0.5f, uiScale - 0.1f);
            if (GUILayout.Button("A+", GUILayout.Width(34))) uiScale = Mathf.Min(2.5f, uiScale + 0.1f);
            GUILayout.EndHorizontal();

            GUILayout.Label("<b>HOISTLAB</b>  " + Loc.T("RMB look · WASD move · E/Q up/down · Shift fast"), Rich());
            GUILayout.BeginHorizontal();
            bool f = GUILayout.Toggle(follow, Loc.T("Camera follows the platform"));
            if (f != follow) SetFollow(f);
            if (GUILayout.Button(Loc.T("Look at the platform"))) LookAtPlatform();
            GUILayout.EndHorizontal();

            Header(Loc.T("Time"));
            GUILayout.BeginHorizontal();
            paused = GUILayout.Toggle(paused, Loc.T("Pause"));
            if (GUILayout.Button(Loc.T("Step 0.1 s"))) stepRequests += 12;
            GUILayout.EndHorizontal();
            timeScale = Slider(Loc.T("Time scale"), timeScale, 0.05f, 4f, "F2");

            Header(Loc.T("Hoist"));
            GUILayout.BeginHorizontal();
            for (int g = -3; g <= 3; g++)
            {
                bool cur = hoist.Gear == g;
                if (GUILayout.Button((cur ? "[" : "") + (g > 0 ? "+" + g : g.ToString()) + (cur ? "]" : ""))) hoist.SetGear(g);
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Loc.T("STOP"))) hoist.PressStop();
            if (GUILayout.Button(Loc.T("Reset"))) { hoist.SetGear(0); hoist.TwistStop(); }
            if (GUILayout.RepeatButton(Loc.T("Wheel up"))) hoist.JogBy(Hoist.JogSpeed * Time.deltaTime * 2f);
            if (GUILayout.RepeatButton(Loc.T("Wheel down"))) hoist.JogBy(-Hoist.JogSpeed * Time.deltaTime * 2f);
            GUILayout.EndHorizontal();
            teleportDepth = Slider(Loc.T("Teleport depth (m)"), teleportDepth, 0f, 148f, "F1");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Loc.T("Teleport"))) Teleport(teleportDepth);
            if (GUILayout.Button(Loc.T("Top station"))) Teleport(-0.09f);
            if (GUILayout.Button(Loc.T("Vent 50 m"))) Teleport(50f);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("Snap rope"), GUILayout.Width(80));
            for (int c = 0; c < 4; c++)
                if (GUILayout.Button((c + 1).ToString())) { hoist.Snapped[c] = true; hoist.Impact(1.5f, Hoist.CornerX[c], Hoist.CornerZ[c]); Log(Loc.F("Rope {0} SNAPPED.", Loc.T(Hoist.CornerName[c]))); }
            if (GUILayout.Button(Loc.T("Repair"))) Repair();
            GUILayout.EndHorizontal();
            if (GUILayout.Button(Loc.T("Ice hit (random corner)")))
            {
                int c = Random.Range(0, 4);
                hoist.Impact(0.7f, Hoist.CornerX[c] * 0.6f, Hoist.CornerZ[c] * 0.6f);
                audio.Play("ice", hoistView.Platform.position, 1f, 0.8f);
            }
            sway.Guided = GUILayout.Toggle(sway.Guided, Loc.T("Guide ropes"));
            sway.SleeveFriction = Slider(Loc.T("Guide shoe sticking (N, 0 = smooth sway)"), sway.SleeveFriction, 0f, 600f, "F0");
            hoist.KnockStrength = Slider(Loc.T("Rope knocks ×"), hoist.KnockStrength, 0f, 3f, "F2");
            hoist.DesyncRate = Slider(Loc.T("Winch desync × (heavy corner falls behind)"), hoist.DesyncRate, 0f, 4f, "F2");
            if (GUILayout.Button(Loc.T("Resync winches"))) hoist.ResyncWinches();

            Header(Loc.T("Wind"));
            wind.SurfaceSpeed = Slider(Loc.T("Surface wind (m/s)"), wind.SurfaceSpeed, 0f, 25f, "F1");
            wind.DirectionDeg = Slider(Loc.T("Blowing towards (°, 0 = the wall)"), wind.DirectionDeg, 0f, 360f, "F0");
            wind.Gustiness = Slider(Loc.T("Gustiness"), wind.Gustiness, 0f, 1f, "F2");
            draft = Slider(Loc.T("Vent draught (0 = cold night, 1 = warm afternoon)"), draft, 0f, 1f, "F2");

            Header(Loc.T("Platform size"));
            GUILayout.BeginHorizontal();
            foreach (float side in new[] { 1.5f, 1.75f, 2f, 2.5f, 3f })
            {
                bool cur = Mathf.Approximately(platformHalf * 2f, side);
                if (GUILayout.Button((cur ? "● " : "") + side.ToString("0.##") + " m") && !cur) pendingHalf = side * 0.5f;
            }
            GUILayout.EndHorizontal();

            Header(Loc.T("Deck"));
            phys.Frost = Slider(Loc.T("Frost (slippery)"), phys.Frost, 0f, 1f, "F2");
            vibration = Slider(Loc.T("Running vibration ×"), vibration, 0f, 3f, "F2");
            GUILayout.BeginHorizontal();
            foreach (var (st, label) in new[] { (RailStyle.ToeOnly, Loc.T("No rails (toe board)")), (RailStyle.Pipe, Loc.T("Pipe rails")), (RailStyle.Solid, Loc.T("Solid rails")) })
                if (GUILayout.Button((railStyle == st ? "● " : "") + label) && railStyle != st) SetRailStyle(st);
            GUILayout.EndHorizontal();
            if (phys.HasRails && GUILayout.Button(Loc.F("Gate: {0}  (G)", phys.GateOpen ? Loc.T("open") : Loc.T("closed")))) ToggleGate();

            Header(Loc.T("Rails"));
            GUILayout.BeginHorizontal();
            string[] lv = { Loc.T("Old"), Loc.T("Reinforced"), Loc.T("Mesh panels") };
            for (int i = 0; i <= RailRules.MaxLevel; i++)
                if (GUILayout.Button((phys.RailLevel == i ? "● " : "") + lv[i])) phys.RailLevel = i;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.F("Broken sections: {0} / {1}", phys.RailsBroken, phys.Rails.Count));
            if (GUILayout.Button(Loc.T("Repair rails"))) phys.RepairRails();
            GUILayout.EndHorizontal();

            Header(Loc.T("Player"));
            if (GUILayout.Button(walking ? Loc.T("Back to the free camera (P)") : Loc.T("Walk on the platform (P)"))) SetWalking(!walking);
            GUILayout.Label(walking ? Loc.T("WASD walk · Space jump · Ctrl crouch · Tab mouse for the panel · picking an item below puts it in your hands") : Loc.T("Walk on the platform: carry, place, push cargo yourself"));

            Header(Loc.T("Cargo"));
            GUILayout.Label(Loc.T("LMB place · R rotate · X delete · F strap (whole stack)"));
            if (GUILayout.Toggle(selected == null, Loc.T("(none — just look)"))) selected = null;
            foreach (var def in ItemCatalog.All)
            {
                bool on = selected == def;
                bool now = GUILayout.Toggle(on, $"{Loc.T(def.Name)}  {def.SubSizeX * 0.125f:0.###}×{def.SubSizeZ * 0.125f:0.###}×{def.Height:0.###} m  {def.Mass:F0} kg  μ {def.Friction:F2}");
                if (now != on)
                {
                    selected = def;
                    if (walking) { Hold(def, 0f); cursorFree = false; } // 走路时：点一下就拿到手上（再点再拿一件），自己去摆
                }
            }
            GUILayout.Label(Loc.F("Rotation: {0}°", placeYaw.ToString("F0")) + "  " + Loc.T("(R tap = 90°, hold = turn slowly)"));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Loc.T("Random load"))) RandomLoad(12);
            if (GUILayout.Button(Loc.T("Board shelf"))) BoardShelf();
            if (GUILayout.Button(Loc.T("Crate tower"))) Tower("crate", 4);
            if (GUILayout.Button(Loc.T("Clear"))) phys.Clear();
            GUILayout.EndHorizontal();

            Header(Loc.T("Readout"));
            phys.MassAndCenter(false, 0, 0, out float m, out float cx, out float cz);
            int sleeping = 0;
            foreach (var c in phys.Items) if (c.Body.IsSleeping()) sleeping++;
            var ge = phys.GEff / Hoist.G;
            GUILayout.Label(
                $"depth {hoist.Depth:F2} m   v {hoist.WinchSpeed:F2} m/s   gear {hoist.Gear}\n" +
                $"tilt x {hoist.TiltX:F3} z {hoist.TiltZ:F3}   bounce {hoist.Bounce:F3}\n" +
                $"lag 1 {hoist.Lag[0] * 100f:F1}  2 {hoist.Lag[1] * 100f:F1}  3 {hoist.Lag[2] * 100f:F1}  4 {hoist.Lag[3] * 100f:F1} cm   tilt {Mathf.Atan(Mathf.Sqrt(hoist.TiltX * hoist.TiltX + hoist.TiltZ * hoist.TiltZ)) * Mathf.Rad2Deg:F1}°\n" +
                $"sway x {sway.X:F2} z {sway.Z:F2} m {(sway.Stuck ? "(stuck)" : "(slipping)")}   a {Mathf.Sqrt(sway.AX * sway.AX + sway.AZ * sway.AZ) / Hoist.G:F3} g   T {sway.NaturalPeriod(hoist.Depth, hoist.RopeLength, hoist.Mass):F1} s\n" +
                $"load {hoist.Load[0]:F2} {hoist.Load[1]:F2} {hoist.Load[2]:F2} {hoist.Load[3]:F2}   heat {hoist.Heat[0]:F2} {hoist.Heat[1]:F2} {hoist.Heat[2]:F2} {hoist.Heat[3]:F2}{(hoist.Tripped ? "  TRIPPED" : "")}{(hoist.StopLatched ? "  STOP" : "")}\n" +
                $"cargo {m - ItemCatalog.ConsoleMass:F0} kg (+console)   com {cx:F2}, {cz:F2}\n" +
                $"items {phys.Items.Count}  asleep {sleeping}  straps {phys.StrapsUsed}/{PlatformPhysics.MaxStraps}\n" +
                $"g_eff local ({ge.x:F2}, {ge.y:F2}, {ge.z:F2}) g   μ × {phys.FrictionScale:F2}");
            if (hover.Length > 0) GUILayout.Label("<b>" + hover + "</b>", Rich());
            foreach (var l in log) GUILayout.Label(l);

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        void Teleport(float depth)
        {
            hoist.Payout = depth;
            hoist.WinchSpeed = 0f;
            hoist.Bounce = hoist.BounceVel = 0f;
            hoist.SetGear(0);
            sway.X = sway.Z = sway.VX = sway.VZ = 0f;
            hoist.ResyncWinches();
            prevDepth = hoist.Depth;
            Log(Loc.F("Teleported to {0} m", depth.ToString("F1")));
        }

        void Repair()
        {
            for (int c = 0; c < 4; c++)
            {
                hoist.Snapped[c] = false;
                hoist.RopeDamage[c] = 0f;
                hoist.Heat[c] = 0f;
            }
            hoist.Tripped = false;
            hoist.TripCorner = -1;
            hoist.ResyncWinches();
            hoist.TwistStop();
        }

        static GUIStyle rich;
        static GUIStyle Rich()
        {
            if (rich == null) rich = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true };
            return rich;
        }

        static void Header(string s)
        {
            GUILayout.Space(6);
            GUILayout.Label("<b>" + s + "</b>", Rich());
        }

        static float Slider(string label, float v, float min, float max, string fmt)
        {
            GUILayout.Label(label + "  " + v.ToString(fmt));
            return GUILayout.HorizontalSlider(v, min, max);
        }
    }
}
