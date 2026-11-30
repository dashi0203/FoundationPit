using FoundationPit.Sim;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// 准星对着什么 → 现在能做什么（提示交给 Hud 画）。规则都在 Sim 里，这里只是"对准"和"把按键翻译成命令"。
    ///   空手：左键 拿起 / 拖起货物 · F 给平台上的货绑带 / 解带 · E 开关护栏门 · E 用控制台
    ///   拿着：左键 放下（对着平台 = 吸附到网格；对着地面 = 放在地上；对着配给站窗口 / 收购车后厢 = 交货）· R 转 90° · 右键 扔在脚边
    ///   控制台特写：鼠标拖控件（见 ConsoleView），E / Esc 离开
    /// </summary>
    public sealed class Interactor
    {
        public const float Reach = 2.8f;

        readonly PlayerRig player;
        readonly CargoSystem cargo;
        readonly HoistView hoistView;
        readonly PlatformCargo platformCargo;
        readonly WorldBuilder world;
        readonly AudioBank audio;
        public string Prompt;
        public string Target;
        public bool InConsole => player.Focusing;
        public System.Action<string> Message;
        /// <summary>这一帧的 Esc 已经被别的界面用掉了（关菜单），不要再拿来离开控制台。</summary>
        public bool EscapeUsed;
        /// <summary>F3 调试：准星打中了什么（碰撞体名字、距离）。</summary>
        public string DebugHit = "-";

        public Interactor(PlayerRig player, CargoSystem cargo, HoistView hoistView, PlatformCargo platformCargo, WorldBuilder world, AudioBank audio)
        {
            this.player = player;
            this.cargo = cargo;
            this.hoistView = hoistView;
            this.platformCargo = platformCargo;
            this.world = world;
            this.audio = audio;
        }

        /// <summary>这只手（left）能不能够着这个点（不拉长手臂）。GameRoot 按第一人称身体的肩膀和臂长设置。</summary>
        public System.Func<bool, Vector3, bool> CanReach;
        /// <summary>手已经伸到控件上了（伸手动画走完），这时鼠标才真正拖动控件。</summary>
        public System.Func<bool> HandReady;

        public void ExitConsole()
        {
            player.Unfocus();
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        static string ControlName(ConsoleView.Control c)
        {
            switch (c)
            {
                case ConsoleView.Control.Knife: return Loc.T("Main power switch");
                case ConsoleView.Control.Lever: return Loc.T("Master lever");
                case ConsoleView.Control.Wheel: return Loc.T("Fine wheel");
                case ConsoleView.Control.Stop: return Loc.T("STOP");
                case ConsoleView.Control.UpClip: return Loc.T("Up-travel limit clip");
                case ConsoleView.Control.DownClip: return Loc.T("Down-travel limit clip");
                default: return null;
            }
        }

        string ControlHint(ConsoleView.Control c)
        {
            var h = hoistView.Console;
            switch (c)
            {
                case ConsoleView.Control.Knife: return Loc.T("Hold LMB and drag up / down");
                case ConsoleView.Control.Lever: return Loc.T("Hold LMB and drag up / down (3 up, 3 down, centre = brake) · scroll = one notch");
                case ConsoleView.Control.Wheel: return Loc.T("Hold LMB and drag round, clockwise = up, one click = 0.5 m (lever at 0) · scroll = one click");
                case ConsoleView.Control.Stop: return hoistViewStopLatched() ? Loc.T("LMB  twist out to reset") : Loc.T("LMB  emergency brake");
                case ConsoleView.Control.UpClip:
                case ConsoleView.Control.DownClip: return Loc.T("Hold LMB and drag along the column · scroll = 0.5 m");
                default: return null;
            }
        }

        public System.Func<bool> StopLatched;
        bool hoistViewStopLatched() => StopLatched != null && StopLatched();

        public void Update(float dt)
        {
            Prompt = null;
            Target = null;
            var con = hoistView.Console;
            bool ready = HandReady == null || HandReady();
            // 正在拖控件：一直拖到松手为止（准星离开控件也不断）
            if (con.Active != ConsoleView.Control.None)
            {
                con.Interact(player.Cam, dt, null, true, ready);
                Target = ControlName(con.Active);
                Prompt = ControlHint(con.Active);
                return;
            }

            var cam = player.Cam.transform;
            var ray = new Ray(cam.position, cam.forward);

            if (cargo.Carried != null)
            {
                var c = cargo.Carried;
                if (GameInput.RotateDown) cargo.CarryRot = (cargo.CarryRot + 1) % 4;
                var t = cargo.Aim(ray, Reach);
                string what = $"{Loc.T(c.Def.Name)} ({c.Def.Mass:F0} kg)" + (c.Damage > 0.05f ? ", " + Loc.F("damaged {0}%", (c.Damage * 100f).ToString("F0")) : "");
                Target = Loc.F(c.Def.Carryable ? "Carrying {0}" : "Dragging {0}", what);
                switch (t.Kind)
                {
                    case CargoSystem.PlaceKind.Grid: Prompt = Loc.T(t.Ok ? "LMB  place on the platform grid    R  rotate" : "No room there    R  rotate"); break;
                    case CargoSystem.PlaceKind.Ground: Prompt = Loc.T("LMB  put down    R  rotate"); break;
                    case CargoSystem.PlaceKind.Deliver: Prompt = t.Zone.Truck ? Loc.F("LMB  sell to the buyer (${0})", Mathf.RoundToInt(c.Def.Cash * (1f - c.Damage))) : Loc.F("LMB  hand in at the ration window ({0} coupons)", Mathf.RoundToInt(c.Def.Coupons * (1f - c.Damage))); break;
                    default: Prompt = Loc.T("RMB  drop at your feet"); break;
                }
                if (GameInput.PrimaryDown && t.Ok)
                {
                    if (cargo.Place(t, player) && cargo.LastMessage != null)
                    {
                        Message?.Invoke(cargo.LastMessage);
                        cargo.LastMessage = null;
                    }
                }
                else if (GameInput.SecondaryDown) cargo.DropCarried(player, false);
                return;
            }
            cargo.HideGhost();

            bool got = Picking.Cast(ray, Reach, out var hit);
            var tag = got ? hit.collider.GetComponentInParent<ItemTag>() : null;
            // 细射线没对准货物：用小球扫一下（擦边、矮的小箱子），而且要比射线打到的东西更近或差不多远
            if (tag == null && Picking.SweepItem(ray, 0.15f, Reach, out var sh, out var st) && (!got || sh.distance <= hit.distance + 0.3f))
            {
                hit = sh;
                tag = st;
                got = true;
            }
            DebugHit = got ? $"{hit.collider.name} ({(hit.collider.transform.parent != null ? hit.collider.transform.parent.name : "-")})  {hit.distance:F2} m" + (tag != null ? "  [item]" : "") : "-";
            if (!got) return;
            if (tag != null)
            {
                var v = tag.View;
                var it = v.Uid >= 0 ? platformCargo.Find(v.Uid) : null;
                float dmg = it?.Damage ?? v.Damage;
                Target = $"{Loc.T(v.Def.Name)}  {v.Def.Mass:F0} kg" + (v.Def.Fragile ? "  " + Loc.T("fragile") : "") + (dmg > 0.05f ? "  " + Loc.F("damaged {0}%", (dmg * 100f).ToString("F0")) : "")
                    + "   " + Loc.F("ration {0} / buyer ${1}", v.Def.Coupons, v.Def.Cash);
                Prompt = Loc.T(v.Def.Carryable ? "LMB  pick up" : "LMB  drag (too heavy to lift)");
                if (it != null) Prompt += "    " + (it.Strapped ? Loc.T("F  remove strap") : Loc.F("F  strap down ({0} straps left)", PlatformCargo.MaxStraps - platformCargo.StrapsUsed));
                if (GameInput.PrimaryDown) cargo.PickUp(v);
                else if (GameInput.StrapDown && it != null && !cargo.ToggleStrap(v)) Message?.Invoke(Loc.T("No straps left"));
                return;
            }
            if (hit.collider.transform.IsChildOf(hoistView.Gate) || hit.collider.transform == hoistView.Gate)
            {
                Target = Loc.T("Platform gate");
                Prompt = Loc.T(platformCargo.GateOpen ? "E  close the gate" : "E  open the gate");
                if (GameInput.InteractDown)
                {
                    hoistView.SetGate(!platformCargo.GateOpen);
                    audio.Play("clunk", hit.point, 0.7f, 1.3f);
                }
                return;
            }
            if (hit.collider.transform.IsChildOf(con.Root))
            {
                // 直接对着机器操作：准星对着控件、手够得着，按住左键手才伸过去
                var c = con.Pick(hit.collider);
                if (c == ConsoleView.Control.None)
                {
                    con.ClearHover();
                    Target = Loc.T("Hoist control console");
                    Prompt = Loc.T("Aim at a control to work it");
                    return;
                }
                bool reach = con.Grip(c, out var grip, out bool left) && (CanReach == null || CanReach(left, grip));
                con.Interact(player.Cam, dt, hit.collider, reach, ready);
                Target = ControlName(c);
                Prompt = reach ? ControlHint(c) : Loc.T("Step closer — your hand can't reach it from here");
                return;
            }
            con.ClearHover();
            if (world.CoreDoorPos != Vector3.zero && Vector3.Distance(hit.point, world.CoreDoorPos + Vector3.up * 1.5f) < 2.2f)
            {
                Target = Loc.T("Sealed blast door");
                Prompt = Loc.T("It does not move. Warm air leaks around the seal. Somewhere behind it, a radio is playing.");
            }
        }
    }
}
