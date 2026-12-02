using FoundationPit.Render;
using FoundationPit.Sim;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// 入口：任意场景点 Play 就会自动建好整个原型（场景、平台、小镇全部由代码搭，不需要手搭场景）。
    /// 每帧的顺序固定：时间 → 提升机 / 货物规则 → 平台画面 → 人 → 交互 → 环境 → 界面数据。
    /// </summary>
    public sealed class GameRoot : MonoBehaviour
    {
        PitEnvironment env;
        Economy economy;
        Vitals vitals;
        Hoist hoist;
        PlatformCargo cargo;
        AudioBank audio;
        HoistView hoistView;
        WorldBuilder world;
        CargoSystem cargoSys;
        PlayerRig player;
        Interactor interactor;
        Atmosphere atmo;
        SnowField snowField;
        SnowView snowView;
        readonly System.Collections.Generic.List<Vector3> snowPressers = new System.Collections.Generic.List<Vector3>();
        IBody body;
        ConsoleView.Control handControl;
        float handWeight;
        float bodyLean; // 伸手够控制台时上身前倾的角度（度）
        readonly Backpack backpack = new Backpack();
        readonly ManualReader reader = new ManualReader();
        readonly DevMenu devMenu = new DevMenu();
        bool paused;
        bool UiOpen => backpack.Open || reader.Open || devMenu.Open;
        readonly Hud hud = new Hud();
        float time;
        bool started;
        float coughTimer;
        readonly HoistSway sway = new HoistSway();
        readonly PitWind wind = new PitWind();
        float swayMsgCooldown;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (FindAnyObjectByTypeCompat() != null) return;
            // 场景名叫 HoistLab：进平台物理实验场景（只有提升机和平台），不搭游戏
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "HoistLab")
            {
                if (FindLab() == null) new GameObject("HoistLab").AddComponent<LabRoot>();
                return;
            }
            // 场景名叫 IceLab：攀冰实验场景（坑东边大冰瀑那一段 + 两块落脚的台子）
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "IceLab")
            {
                new GameObject("IceLab").AddComponent<IceLab>();
                return;
            }
            var go = new GameObject("FoundationPit");
            go.AddComponent<GameRoot>();
        }

#if UNITY_2023_1_OR_NEWER
        static LabRoot FindLab() => Object.FindFirstObjectByType<LabRoot>();
        static GameRoot FindAnyObjectByTypeCompat() => Object.FindFirstObjectByType<GameRoot>();
        static T[] All<T>() where T : Object => Object.FindObjectsByType<T>(FindObjectsSortMode.None);
#else
        static LabRoot FindLab() => Object.FindObjectOfType<LabRoot>();
        static GameRoot FindAnyObjectByTypeCompat() => Object.FindObjectOfType<GameRoot>();
        static T[] All<T>() where T : Object => Object.FindObjectsOfType<T>();
#endif

        void Start()
        {
            // 场景里自带的相机 / 灯 / 监听器关掉（模板场景里的）
            foreach (var c in All<Camera>()) c.gameObject.SetActive(false);
            foreach (var l in All<Light>()) l.gameObject.SetActive(false);
            foreach (var a in All<AudioListener>()) a.enabled = false;

            QualitySettings.vSyncCount = 1;
            Application.targetFrameRate = 120;
            PsxGlobals.Init();

            env = new PitEnvironment { Day = 1, Hour = 21f };
            economy = new Economy();
            vitals = new Vitals();
            hoist = new Hoist(-0.09f) { UpClipDepth = 0f, DownClipDepth = 40f }; // −0.09：扣掉顶站时钢缆的伸长，甲板正好和地面齐平
            cargo = new PlatformCargo();

            audio = new AudioBank(transform);
            world = new WorldBuilder(transform);
            hoistView = new HoistView(world.Root, hoist, cargo, audio) { Sway = sway };
            cargoSys = new CargoSystem(world.Root, cargo, hoistView, audio, economy);
            world.BuildTerrain();
            // 厚雪：先建规则（小镇的房子摆下去时登记"踩实"的地方），画面在小镇建好以后
            var shape = world.Voxels.Shape;
            System.Func<float, float, bool> hasGround = shape.SnowGround;
            snowField = new SnowField(WorldBuilder.GroundY, hasGround, shape.LipDistance);
            world.Snow = snowField;
            world.BuildTown(cargoSys, env);
            // 井口作业区、从井口到小镇的那条踩出来的路、小镇的街
            snowField.AddClear(0f, 40f, 9f, 11f, 0f, 3f, 0.15f);
            snowField.AddClear(26f, 41f, 18f, 1.4f, 0f, 1.5f, 0.2f);
            snowField.AddClear(60f, 55f, 18f, 40f, 0f, 4f, 0.22f);
            snowView = new SnowView(world.Root, snowField, WorldBuilder.GroundY, hasGround);
            world.BuildUnderground(cargoSys);
            world.StartVoxels();

            player = PlayerRig.Create(transform, world.StartPoint, 200f);
            player.RideCandidate = hoistView.Platform;
            // 身体：带骨骼的蒙皮（recycler_skinned）；模型缺失时退回刚性分段（recycler_rig）
            var skinned = new SkinnedBody(transform);
            if (skinned.Valid) body = skinned;
            else { Object.Destroy(skinned.Root.gameObject); body = new FirstPersonBody(transform); }
            Picking.Ignore.Clear();
            Picking.Ignore.Add(player.transform); // 角色碰撞体、相机、头灯
            Picking.Ignore.Add(body.Root);
            player.ControlEnabled = false;
            interactor = new Interactor(player, cargoSys, hoistView, cargo, world, audio) { Message = hud.Push };
            interactor.CanReach = (left, p) => body.CanReach(left, p, player.Cam.transform.position);
            interactor.HandReady = () => !DevMenu.ConsoleHands || handWeight > 0.85f; // 手关掉时按下就生效
            interactor.StopLatched = () => hoist.StopLatched || hoist.Tripped;
            hoistView.Console.Message = hud.Push;
            atmo = new Atmosphere(transform, env, hoist, cargo, hoistView, audio, world);
            audio.Motor.transform.SetParent(hoistView.Platform, false);
            audio.Scrape.transform.SetParent(hoistView.Platform, false);

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            backpack.OpenManual = () => reader.SetOpen(true);
            hud.Overlay = (w, h, label, small) =>
            {
                backpack.Draw(w, h, label, small, ItemCount);
                reader.Draw(w, h, small);
                devMenu.Draw(w, h, label);
            };
        }

        void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            time += dt;

            // ---- 体素还没建完：等 ----
            world.PumpVoxels(started ? 4f : 12f);
            if (!started)
            {
                hud.Loading = Loc.F("Digging the pit… {0}%", (world.VoxelProgress * 100f).ToString("F0"));
                if (world.VoxelsDone)
                {
                    started = true;
                    hud.Loading = null;
                    player.Teleport(world.StartPoint, 200f);
                    player.ControlEnabled = true;
                    cargoSys.Unfreeze();
                    hud.Push(Loc.T("21:00. The gas is sinking. The platform waits at the north rim of the pit."));
                    hud.Push(Loc.T("Walk onto the platform and up to the console. Aim at a control and hold LMB: power on, set the red clip, push the lever down."));
                    hud.Push(Loc.T("Tab opens your backpack. The platform manual is inside."));
                }
                atmo.Update(dt, time, player.Cam, player, vitals);
                return;
            }

            // ---- 按键 ----
            if (GameInput.HelpDown) hud.ShowHelp = !hud.ShowHelp;
            if (GameInput.DebugDown) hud.ShowDebug = !hud.ShowDebug;
            if (GameInput.PsxToggleDown) { PsxGlobals.Toggle(); hud.Push(Loc.T(PsxGlobals.Name)); }
            if (GameInput.LampDown) { player.HeadLamp.enabled = !player.HeadLamp.enabled; audio.Play("click", player.transform.position); }
            env.TimeScale = GameInput.FastForwardHeld ? 40f : 1f;
            // 界面：Tab 背包（手册在里面）、F2 开发者菜单；Esc 先关最上面那一层
            if (GameInput.InventoryDown && !player.Focusing)
            {
                if (reader.Open) reader.SetOpen(false);
                else backpack.SetOpen(!backpack.Open);
                if (cargoSys.Carried == null) cargoSys.HideGhost();
            }
            if (GameInput.DevMenuDown) devMenu.SetOpen(!devMenu.Open);
            interactor.EscapeUsed = false;
            if (GameInput.EscapeDown)
            {
                interactor.EscapeUsed = UiOpen;
                if (reader.Open) reader.SetOpen(false);
                else if (backpack.Open) backpack.SetOpen(false);
                else if (devMenu.Open) devMenu.SetOpen(false);
                else if (!player.Focusing) paused = !paused;
            }
            bool wantCursor = UiOpen || player.Focusing || paused;
            Cursor.lockState = wantCursor ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = wantCursor;

            env.Advance(dt);
            if (world.Truck != null && world.Truck.activeSelf != env.TruckPresent) world.Truck.SetActive(env.TruckPresent);

            // ---- 规则：分小步推进（稳定） ----
            bool onPlatform = player.OnPlatform(out var local);
            int steps = Mathf.CeilToInt(dt / (1f / 120f));
            float sdt = dt / steps;
            wind.FollowWeather(env, time);
            sway.Guided = DevMenu.GuideRopes;
            swayMsgCooldown -= dt;
            float wx = 0f, wz = 0f;
            for (int s = 0; s < steps; s++)
            {
                cargo.MassAndCenter(onPlatform, local.x, local.z, out float m, out float cx, out float cz);
                if (onPlatform && cargoSys.Carried != null)
                {
                    // 手上拿着的货也压在平台上（在玩家站的位置）
                    float cm = cargoSys.Carried.Def.Mass;
                    cx = (cx * m + local.x * cm) / (m + cm);
                    cz = (cz * m + local.z * cm) / (m + cm);
                    m += cm;
                }
                hoist.Step(sdt, m, cx, cz, env.DraftAt(hoist.Depth), time);
                HandleHoistEvents();
                // 横向晃动：坑口风 + 风巷的风推平台，稳绳拉回来；撞停靠平台 / 坑壁是冲击
                wind.At(hoist.Depth, time - dt + (s + 1) * sdt, env.DraftStrength, out wx, out wz);
                HoistSway.WindArea(cargo, out float areaX, out float areaZ);
                sway.Step(sdt, hoist.Depth, hoist.RopeLength, hoist.Mass, wx, wz, areaX, areaZ);
                HandleSwayEvents();
                // 货感受到的"坡"= 倾斜 + 平台横向加速度
                sway.EffectiveSlope(hoist.TiltX, hoist.TiltZ, out float slopeX, out float slopeZ);
                float nf = 1f + hoist.DeckAccel / Hoist.G;
                cargo.Step(sdt, slopeX, slopeZ, nf);
                cargoSys.Refresh(sdt, time);
            }
            if (cargoSys.LastMessage != null) { hud.Push(cargoSys.LastMessage); cargoSys.LastMessage = null; }
            hud.DebugExtra = $"sway x {sway.X:F2} z {sway.Z:F2} m  v {sway.VX:F2},{sway.VZ:F2}  a {Mathf.Sqrt(sway.CargoAX * sway.CargoAX + sway.CargoAZ * sway.CargoAZ) / Hoist.G:F3} g  " +
                             $"period {sway.NaturalPeriod(hoist.Depth, hoist.RopeLength, hoist.Mass):F1} s  guided {sway.Guided}  wind {wx:F1},{wz:F1} m/s (surface {wind.SurfaceSpeed:F1} @ {wind.DirectionDeg % 360f:F0}°)";

            hoistView.Update(dt, time);
            Physics.SyncTransforms();

            // ---- 人 ----
            player.SpeedFactor = cargoSys.UpdateCarry(player);
            // 厚雪：陷在雪里，越厚走得越慢（踩出来的沟里快）
            var feet = player.transform.position;
            bool onSnow = feet.y - WorldBuilder.GroundY(feet.x, feet.z) < 0.25f && snowField.InRegion(feet.x, feet.z);
            if (onSnow) player.SpeedFactor *= SnowField.WalkFactor(snowField.DepthAt(feet.x, feet.z));
            player.ControlEnabled = !UiOpen && !paused;
            player.LookLocked = hoistView.Console.Active != ConsoleView.Control.None; // 拖控件时视角冻结
            player.Tick(dt);
            if (player.LastFallDistance > 3.5f)
            {
                vitals.Hit((player.LastFallDistance - 3.5f) * 0.09f);
                audio.Play("thud", player.transform.position, 1f, 0.7f);
            }
            LoadPlanks(dt);
            var feet2 = player.transform.position;
            if (onSnow && (feet2 - feet).sqrMagnitude > 1e-5f) snowField.Stamp(feet2.x, feet2.z, 0.32f, SnowField.Packed);
            cargoSys.UpdateCarry(player);
            if (!UiOpen) interactor.Update(dt);
            else { interactor.Prompt = null; interactor.Target = null; }

            // ---- 环境 / 身体 ----
            atmo.Update(dt, time, player.Cam, player, vitals);
            snowPressers.Clear();
            foreach (var v in cargoSys.Loose)
            {
                if (v.Body == null || v.Go == null) continue;
                var p = v.Go.transform.position;
                if (PlatformPhysics.GetVelocity(v.Body).sqrMagnitude < 0.05f && p.y - WorldBuilder.GroundY(p.x, p.z) < 0.8f && snowField.InRegion(p.x, p.z)) snowPressers.Add(p);
            }
            snowView.Update(dt, player.Cam.transform.position, env.Blizzard(time), snowPressers);
            vitals.Step(dt, atmo.CameraInGas);
            if (atmo.CameraInGas)
            {
                coughTimer -= dt;
                if (coughTimer <= 0f) { coughTimer = Random.Range(2f, 5f) * (0.4f + vitals.Filter); audio.Play("cough", player.Cam.transform.position, 0.6f); }
            }
            if (vitals.Down) Blackout();

            hoistView.Console.Refresh(dt, time);
            UpdateBody(dt);

            // ---- 电机声 / 摩擦声 ----
            float sp = Mathf.Abs(hoist.WinchSpeed);
            audio.Motor.volume = Mathf.Clamp01(sp / 3f) * 0.5f + (hoist.Motoring ? 0.08f : 0f);
            audio.Motor.pitch = 0.7f + sp * 0.12f + hoist.MaxLoad * 0.15f;
            float shake = 0f;
            foreach (var it in cargo.Items) shake = Mathf.Max(shake, it.Shake);
            audio.Scrape.volume = shake * 0.35f;
        }

        /// <summary>第一人称身体：手放到哪里。</summary>
        void UpdateBody(float dt)
        {
            var hands = new FirstPersonBody.HandTargets();
            var con = hoistView.Console;
            float lean = 0f;
            // 操作控制台：按下左键手才伸过去（约 0.2 s），松开收回；拍 STOP、滚轮微调是伸过去点一下
            var want = !DevMenu.ConsoleHands ? ConsoleView.Control.None
                : con.Active != ConsoleView.Control.None ? con.Active
                : (Time.time - con.TapTime < 0.45f ? con.TapControl : ConsoleView.Control.None);
            if (want != ConsoleView.Control.None) handControl = want;
            handWeight = Mathf.MoveTowards(handWeight, want != ConsoleView.Control.None ? 1f : 0f, dt / 0.2f);
            if (handWeight > 0.001f && handControl != ConsoleView.Control.None && con.Grip(handControl, out var grip, out bool leftHand))
            {
                hands.Weight = handWeight * handWeight * (3f - 2f * handWeight);
                hands.HasPalm = true;
                hands.PalmLeft = hands.PalmRight = (Vector3.down * 0.9f + hoistView.Platform.TransformDirection(Vector3.back) * 0.1f).normalized; // 手背朝上
                hands.Grip = FirstPersonBody.PalmReach;
                // 够得远的控件弯腰去够（够不着的话伸手之前就被拦下了，这里兜底按最大前倾）
                float need = body.RequiredLean(leftHand, grip);
                lean = (need < 0f ? FirstPersonBody.MaxLean : need) * hands.Weight;
                if (leftHand) { hands.HasLeft = true; hands.Left = grip; }
                else { hands.HasRight = true; hands.Right = grip; }
            }
            else if (cargoSys.Carried != null)
            {
                var v = cargoSys.Carried;
                var t = v.Go.transform;
                var right = player.Cam.transform.right;
                right.y = 0f;
                right.Normalize();
                hands.HasLeft = hands.HasRight = true;
                hands.Weight = 1f;
                hands.HasPalm = true;
                if (v.Def.Carryable)
                {
                    float half = Mathf.Max(v.Def.SizeX, v.Def.SizeZ) * Sim.WorldLayout.Cell * 0.5f;
                    var c = t.position + Vector3.up * v.Def.Height * 0.45f;
                    hands.Left = c - right * (half * 0.9f);
                    hands.Right = c + right * (half * 0.9f);
                    hands.PalmLeft = right;   // 手心朝货物
                    hands.PalmRight = -right;
                }
                else
                {
                    // 拖：两只手抓住货物靠近自己这一边的上沿
                    var near = t.position + Vector3.up * v.Def.Height - player.Facing * (v.Def.SizeZ * Sim.WorldLayout.Cell * 0.4f);
                    hands.Left = near - right * 0.22f;
                    hands.Right = near + right * 0.22f;
                    hands.PalmLeft = hands.PalmRight = Vector3.down; // 抓住上沿
                }
            }
            bodyLean = Mathf.MoveTowards(bodyLean, lean, dt * 120f);
            body.Update(dt, player, 0.2f, player.CrouchAmount, bodyLean, hands);
        }

        /// <summary>背包里每件东西右下角的数字。</summary>
        string ItemCount(string id)
        {
            switch (id)
            {
                case "straps": return "×" + (PlatformCargo.MaxStraps - cargo.StrapsUsed);
                case "ration_book": return economy.Coupons.ToString();
                case "wallet": return "$" + economy.Cash;
                case "filter": return Mathf.RoundToInt(vitals.Filter * 100f) + "%";
                default: return null;
            }
        }

        void HandleHoistEvents()
        {
            var at = hoistView.Platform.position + Vector3.up;
            foreach (var e in hoist.Events)
            {
                switch (e.Kind)
                {
                    case HoistEventKind.Bell: audio.Play("bell", at, 0.8f); break;
                    case HoistEventKind.ClipStop: audio.Play("clunk", at, 0.8f); break;
                    case HoistEventKind.EndStop: audio.Play("clunk", at, 1f, 0.7f); audio.Play("thud", at, 1f, 0.6f); hud.Push(Loc.T("End-stop! The safety brake slammed on.")); break;
                    case HoistEventKind.Trip: audio.Play("trip", at); hud.Push(Loc.F("Winch {0} overheated and tripped. Let it cool, then twist STOP to reset.", Loc.T(Hoist.CornerName[e.Corner]))); break;
                    case HoistEventKind.RopeDamaged: audio.Play("snap", at, 0.5f, 1.6f); hud.Push(Loc.F("A loud crack from rope {0}. Strands broken ({1}% worn).", Loc.T(Hoist.CornerName[e.Corner]), (e.Amount * 100f).ToString("F0"))); break;
                    case HoistEventKind.RopeSnapped: audio.Play("snap", at, 1f, 0.9f); hud.Push(Loc.F("Rope {0} SNAPPED.", Loc.T(Hoist.CornerName[e.Corner]))); break;
                    case HoistEventKind.Jolt: cargo.Jolt(e.Amount); if (e.Amount > 0.9f) audio.Play("thud", at, Mathf.Clamp01(e.Amount - 0.5f), 0.8f); break;
                    case HoistEventKind.StopPressed: audio.Play("clunk", at, 1f, 0.9f); break;
                    case HoistEventKind.Crash: audio.Play("thud", at, 1f, 0.5f); break;
                }
            }
        }

        void HandleSwayEvents()
        {
            foreach (var e in sway.Events)
            {
                var at = hoistView.Platform.TransformPoint(new Vector3(0f, 0.4f, WorldLayout.PlatformHalf));
                cargo.Jolt(e.JoltG);
                float vol = Mathf.Clamp01(0.25f + e.JoltG * 0.5f);
                audio.Play("clunk", at, vol, 0.55f);
                audio.Play("thud", at, vol, 0.9f);
                if (swayMsgCooldown > 0f) continue;
                if (e.Kind == SwayEventKind.Snag) { hud.Push(Loc.T("The platform caught on the landing edge.")); swayMsgCooldown = 4f; }
                else if (e.JoltG > 1f)
                {
                    hud.Push(Loc.T(e.Kind == SwayEventKind.BumpWall ? "The platform slammed into the shaft wall." : "The platform slammed into the landing."));
                    swayMsgCooldown = 4f;
                }
            }
        }

        void LoadPlanks(float dt)
        {
            if (!player.Grounded) return;
            if (!Physics.Raycast(player.transform.position + Vector3.up * 0.2f, Vector3.down, out var hit, 0.5f, ~0, QueryTriggerInteraction.Ignore)) return;
            var plank = hit.collider.GetComponentInParent<Plank>();
            if (plank == null) return;
            float kg = ItemCatalog.PlayerMass + (cargoSys.Carried != null ? cargoSys.Carried.Def.Mass : 0f);
            bool was = plank.Broken;
            plank.Load(kg, dt, audio);
            if (!was && plank.Broken) hud.Push(Loc.T("The plank gave way."));
        }

        void Blackout()
        {
            cargoSys.DropCarried(player, true);
            if (player.Focusing) interactor.ExitConsole();
            player.Teleport(world.PlayerHouseDoor + Vector3.up * 0.1f, world.PlayerHouseYaw);
            env.SkipHours(5f);
            vitals.Revive();
            hud.Push(Loc.T("You came to on your own doorstep, five hours later. Someone hauled you out. Whatever you were carrying is gone."));
        }

        void OnGUI()
        {
            if (env == null) return;
            hud.Draw(env, economy, vitals, interactor, hoistView.Console, hoist, cargo, atmo, player);
        }

        void OnDestroy() => PsxGlobals.Shutdown();
    }

    /// <summary>F4 开关 PSX（从 fishshop 来）。参数在 URP Renderer 的 Psx Post Feature 面板上；没加特性时用默认值。</summary>
    public static class PsxGlobals
    {
        static readonly PsxSettings fallback = new PsxSettings();
        public static bool On { get; private set; } = true;
        public static string Name => On ? "PSX on" : "PSX off";

        public static void Init()
        {
            On = true;
            Apply();
        }

        public static void Toggle()
        {
            On = !On;
            Apply();
        }

        public static void Shutdown() => Shader.SetGlobalFloat(PsxSettings.RuntimeOffId, 0f);

        static void Apply()
        {
            Shader.SetGlobalFloat(PsxSettings.RuntimeOffId, On ? 0f : 1f);
            if (!PsxSettings.FeatureActive) fallback.Push();
        }
    }
}
