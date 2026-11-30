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

        public void EnterConsole()
        {
            var p = hoistView.Platform;
            // 先站到控制台正前方的操作位置（面朝控制台），手才够得到控件
            player.Teleport(p.TransformPoint(ConsoleView.OperatorSpot), 180f);
            player.Focus(p.TransformPoint(ConsoleView.FocusCam), p.TransformPoint(ConsoleView.FocusLook));
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        public void ExitConsole()
        {
            player.Unfocus();
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        public void Update(float dt)
        {
            Prompt = null;
            Target = null;
            if (player.Focusing)
            {
                var p = hoistView.Platform;
                player.UpdateFocus(p.TransformPoint(ConsoleView.FocusCam), p.TransformPoint(ConsoleView.FocusLook), p.up);
                hoistView.Console.Interact(player.Cam, dt);
                if (GameInput.InteractDown || (GameInput.EscapeDown && !EscapeUsed)) ExitConsole();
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
            if (hit.collider.transform.IsChildOf(hoistView.Console.Root))
            {
                Target = Loc.T("Hoist control console");
                Prompt = Loc.T("E  use the console");
                if (GameInput.InteractDown) EnterConsole();
                return;
            }
            if (world.CoreDoorPos != Vector3.zero && Vector3.Distance(hit.point, world.CoreDoorPos + Vector3.up * 1.5f) < 2.2f)
            {
                Target = Loc.T("Sealed blast door");
                Prompt = Loc.T("It does not move. Warm air leaks around the seal. Somewhere behind it, a radio is playing.");
            }
        }
    }
}
