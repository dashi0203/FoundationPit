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
        FirstPersonBody body;
        readonly Hud hud = new Hud();
        float time;
        bool started;
        float coughTimer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (FindAnyObjectByTypeCompat() != null) return;
            var go = new GameObject("FoundationPit");
            go.AddComponent<GameRoot>();
        }

#if UNITY_2023_1_OR_NEWER
        static GameRoot FindAnyObjectByTypeCompat() => Object.FindFirstObjectByType<GameRoot>();
        static T[] All<T>() where T : Object => Object.FindObjectsByType<T>(FindObjectsSortMode.None);
#else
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
            hoistView = new HoistView(world.Root, hoist, cargo, audio);
            cargoSys = new CargoSystem(world.Root, cargo, hoistView, audio, economy);
            world.BuildTerrain();
            world.BuildTown(cargoSys, env);
            world.BuildUnderground(cargoSys);
            world.StartVoxels();

            player = PlayerRig.Create(transform, world.StartPoint, 200f);
            player.RideCandidate = hoistView.Platform;
            body = new FirstPersonBody(transform);
            player.ControlEnabled = false;
            interactor = new Interactor(player, cargoSys, hoistView, cargo, world, audio) { Message = hud.Push };
            atmo = new Atmosphere(transform, env, hoist, cargo, hoistView, audio, world);
            audio.Motor.transform.SetParent(hoistView.Platform, false);
            audio.Scrape.transform.SetParent(hoistView.Platform, false);

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            time += dt;

            // ---- 体素还没建完：等 ----
            world.PumpVoxels(started ? 4f : 12f);
            if (!started)
            {
                hud.Loading = $"Digging the pit… {world.VoxelProgress * 100f:F0}%";
                if (world.VoxelsDone)
                {
                    started = true;
                    hud.Loading = null;
                    player.Teleport(world.StartPoint, 200f);
                    player.ControlEnabled = true;
                    cargoSys.Unfreeze();
                    hud.Push("21:00. The gas is sinking. The platform waits at the north rim of the pit.");
                    hud.Push("Walk onto the platform, press E at the console. Power on, set the red clip, push the lever down.");
                }
                atmo.Update(dt, time, player.Cam, player, vitals);
                return;
            }

            // ---- 按键 ----
            if (GameInput.HelpDown) hud.ShowHelp = !hud.ShowHelp;
            if (GameInput.DebugDown) hud.ShowDebug = !hud.ShowDebug;
            if (GameInput.PsxToggleDown) { PsxGlobals.Toggle(); hud.Push(PsxGlobals.Name); }
            if (GameInput.LampDown) { player.HeadLamp.enabled = !player.HeadLamp.enabled; audio.Play("click", player.transform.position); }
            env.TimeScale = GameInput.FastForwardHeld ? 40f : 1f;
            if (GameInput.EscapeDown && !player.Focusing)
            {
                bool locked = Cursor.lockState == CursorLockMode.Locked;
                Cursor.lockState = locked ? CursorLockMode.None : CursorLockMode.Locked;
                Cursor.visible = locked;
            }

            env.Advance(dt);
            if (world.Truck != null && world.Truck.activeSelf != env.TruckPresent) world.Truck.SetActive(env.TruckPresent);

            // ---- 规则：分小步推进（稳定） ----
            bool onPlatform = player.OnPlatform(out var local);
            int steps = Mathf.CeilToInt(dt / (1f / 120f));
            float sdt = dt / steps;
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
                float nf = 1f + hoist.DeckAccel / Hoist.G;
                cargo.Step(sdt, hoist.TiltX, hoist.TiltZ, nf);
                cargoSys.Refresh(sdt, time);
            }
            if (cargoSys.LastMessage != null) { hud.Push(cargoSys.LastMessage); cargoSys.LastMessage = null; }

            hoistView.Update(dt, time);
            Physics.SyncTransforms();

            // ---- 人 ----
            player.SpeedFactor = cargoSys.UpdateCarry(player);
            player.ControlEnabled = Cursor.lockState == CursorLockMode.Locked || player.Focusing;
            player.Tick(dt);
            if (player.LastFallDistance > 3.5f)
            {
                vitals.Hit((player.LastFallDistance - 3.5f) * 0.09f);
                audio.Play("thud", player.transform.position, 1f, 0.7f);
            }
            LoadPlanks(dt);
            cargoSys.UpdateCarry(player);
            interactor.Update(dt);

            // ---- 环境 / 身体 ----
            atmo.Update(dt, time, player.Cam, player, vitals);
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
            if (player.Focusing)
            {
                hands.HasLeft = hands.HasRight = true;
                hands.Weight = 1f;
                hands.Left = con.RestHand(true);
                hands.Right = con.RestHand(false);
                // 操作控制台：手背朝上（手心朝下、略朝前）
                hands.HasPalm = true;
                hands.PalmLeft = hands.PalmRight = (Vector3.down * 0.9f + hoistView.Platform.TransformDirection(Vector3.back) * 0.1f).normalized;
                var c = con.Active != ConsoleView.Control.None ? con.Active : con.Hover;
                if (c != ConsoleView.Control.None && con.Grip(c, out var grip, out bool left))
                {
                    float w = con.Active != ConsoleView.Control.None ? 1f : 0.55f; // 悬停时手先伸过去一半
                    if (left) hands.Left = Vector3.Lerp(hands.Left, grip, w);
                    else hands.Right = Vector3.Lerp(hands.Right, grip, w);
                }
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
            // 控制台前：身体往后 0.22 m、上身前倾 20°（闸刀、手柄、STOP 都够得到），只画手臂。数值在 Blender 里用同样的 IK 模拟过
            body.ShowTorso(!player.Focusing);
            body.Update(dt, player, player.Focusing ? 0.22f : 0.2f, player.CrouchAmount, player.Focusing ? 20f : 0f, hands);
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
                    case HoistEventKind.EndStop: audio.Play("clunk", at, 1f, 0.7f); audio.Play("thud", at, 1f, 0.6f); hud.Push("End-stop! The safety brake slammed on."); break;
                    case HoistEventKind.Trip: audio.Play("trip", at); hud.Push($"Winch {Hoist.CornerName[e.Corner]} overheated and tripped. Let it cool, then twist STOP to reset."); break;
                    case HoistEventKind.RopeDamaged: audio.Play("snap", at, 0.5f, 1.6f); hud.Push($"A loud crack from rope {Hoist.CornerName[e.Corner]}. Strands broken ({e.Amount * 100f:F0}% worn)."); break;
                    case HoistEventKind.RopeSnapped: audio.Play("snap", at, 1f, 0.9f); hud.Push($"Rope {Hoist.CornerName[e.Corner]} SNAPPED."); break;
                    case HoistEventKind.Jolt: cargo.Jolt(e.Amount); if (e.Amount > 0.9f) audio.Play("thud", at, Mathf.Clamp01(e.Amount - 0.5f), 0.8f); break;
                    case HoistEventKind.StopPressed: audio.Play("clunk", at, 1f, 0.9f); break;
                    case HoistEventKind.Crash: audio.Play("thud", at, 1f, 0.5f); break;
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
            if (!was && plank.Broken) hud.Push("The plank gave way.");
        }

        void Blackout()
        {
            cargoSys.DropCarried(player, true);
            if (player.Focusing) interactor.ExitConsole();
            player.Teleport(world.PlayerHouseDoor + Vector3.up * 0.1f, world.PlayerHouseYaw);
            env.SkipHours(5f);
            vitals.Revive();
            hud.Push("You came to on your own doorstep, five hours later. Someone hauled you out. Whatever you were carrying is gone.");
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
