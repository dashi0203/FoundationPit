using System.Collections.Generic;
using FoundationPit.Sim;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// 界面（IMGUI，原型用）。游戏内文字一律英文。平台的深度、挡位这些只在控制台上看（不放进界面），F3 调试时才显示数字。
    /// </summary>
    public sealed class Hud
    {
        struct Msg { public string Text; public float Time; }

        readonly List<Msg> messages = new List<Msg>();
        GUIStyle small, big, shadow, box;
        public bool ShowHelp = true;
        public bool ShowDebug;
        public string Loading;
        public string DebugExtra; // GameRoot 填（横向晃动、风）
        public float UiScale = 1f;

        public void Push(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            messages.Add(new Msg { Text = text, Time = Time.time });
            if (messages.Count > 6) messages.RemoveAt(0);
        }

        void Styles()
        {
            if (small != null) return;
            small = new GUIStyle(GUI.skin.label) { fontSize = 14, wordWrap = true };
            Ink(small, new Color(0.92f, 0.92f, 0.88f));
            big = new GUIStyle(small) { fontSize = 18, alignment = TextAnchor.MiddleCenter };
            shadow = new GUIStyle(small);
            Ink(shadow, new Color(0f, 0f, 0f, 0.7f));
            box = new GUIStyle(GUI.skin.box) { fontSize = 14, alignment = TextAnchor.UpperLeft, wordWrap = true, padding = new RectOffset(10, 10, 8, 8) };
            Ink(box, new Color(0.92f, 0.92f, 0.88f));
        }

        /// <summary>
        /// 字的颜色要把所有状态都设上：GUI.Label 在鼠标停在它上面时用 hover 状态画（默认皮肤是白字），
        /// 只设 normal 的话，指针一放到字上字就变白（手册正文就是这样）。
        /// </summary>
        public static void Ink(GUIStyle st, Color c)
        {
            st.normal.textColor = st.hover.textColor = st.active.textColor = st.focused.textColor = c;
            st.onNormal.textColor = st.onHover.textColor = st.onActive.textColor = st.onFocused.textColor = c;
        }

        void Label(Rect r, string s, GUIStyle st)
        {
            var sh = new GUIStyle(st);
            Ink(sh, new Color(0, 0, 0, 0.75f));
            GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), s, sh);
            GUI.Label(r, s, st);
        }

        public void Draw(PitEnvironment env, Economy eco, Vitals vit, Interactor inter, ConsoleView console, Hoist hoist, PlatformCargo cargo, Atmosphere atmo, PlayerRig player)
        {
            Styles();
            float scale = Mathf.Max(1f, Screen.height / 720f) * UiScale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float w = Screen.width / scale, h = Screen.height / scale;
            if (Loading != null)
            {
                GUI.color = new Color(0, 0, 0, 0.85f);
                GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture);
                GUI.color = Color.white;
                Label(new Rect(0, h * 0.45f, w, 40), Loading, big);
                return;
            }

            // 毒气 / 受伤的画面
            if (atmo.CameraInGas)
            {
                GUI.color = new Color(0.45f, 0.5f, 0.1f, 0.18f + (1f - vit.Filter) * 0.3f);
                GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture);
            }
            if (vit.Health < 0.6f)
            {
                GUI.color = new Color(0.4f, 0f, 0f, (0.6f - vit.Health) * 0.6f);
                GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture);
            }
            if (Time.time - atmo.LastIceHitPlayer < 0.4f)
            {
                GUI.color = new Color(1f, 1f, 1f, 0.4f * (1f - (Time.time - atmo.LastIceHitPlayer) / 0.4f));
                GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture);
            }
            GUI.color = Color.white;

            // 左上：时间、天气、钱
            string truck = env.TruckPresent ? Loc.T("The buyer's truck is in town until 22:00") : Loc.F("Buyer's truck: day {0}", env.NextTruckDay);
            Label(new Rect(16, 12, 520, 120),
                Loc.F("Day {0}", env.Day) + $"   {env.Clock}   {env.Temperature:F0} °C\n" +
                Loc.F("Gas reported at about {0} m", Mathf.RoundToInt(env.GasDepth / 5f) * 5) + "\n" +
                Loc.F("Coupons {0}    Cash ${1}", eco.Coupons, eco.Cash) + "\n" + truck, small);

            // 呼吸 / 身体
            if (vit.Filter < 0.999f || vit.Health < 0.999f)
            {
                Bar(new Rect(16, 130, 180, 10), vit.Filter, new Color(0.7f, 0.8f, 0.3f), Loc.T("filter"));
                Bar(new Rect(16, 148, 180, 10), vit.Health, new Color(0.8f, 0.3f, 0.25f), Loc.T("body"));
            }

            // 准星
            if (console.Active == ConsoleView.Control.None)
            {
                // 准星：对着能交互的东西时变大、变黄
                bool hot = inter.Prompt != null;
                float s = hot ? 8f : 4f;
                GUI.color = hot ? new Color(1f, 0.85f, 0.3f, 0.95f) : new Color(1f, 1f, 1f, 0.7f);
                GUI.DrawTexture(new Rect(w / 2 - s / 2, h / 2 - s / 2, s, s), Texture2D.whiteTexture);
                GUI.color = Color.white;
            }

            // 提示
            float y = h - 110;
            if (inter.Target != null) Label(new Rect(w / 2 - 400, y, 800, 24), inter.Target, new GUIStyle(small) { alignment = TextAnchor.MiddleCenter });
            if (inter.Prompt != null) Label(new Rect(w / 2 - 400, y + 24, 800, 44), inter.Prompt, new GUIStyle(small) { alignment = TextAnchor.UpperCenter, fontStyle = FontStyle.Bold });
            // 拖手轮 / 限位夹时：虚拟指针（从准星出发跟着鼠标走）
            if (console.Active == ConsoleView.Control.Wheel || console.Active == ConsoleView.Control.UpClip || console.Active == ConsoleView.Control.DownClip)
            {
                var vc = console.VirtualCursor;
                float sc = Screen.height > 0 ? h / Screen.height : 1f;
                var p = new Vector2(vc.x * sc, h - vc.y * sc);
                GUI.color = new Color(1f, 0.85f, 0.3f, 0.9f);
                GUI.DrawTexture(new Rect(p.x - 5, p.y - 1, 10, 2), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(p.x - 1, p.y - 5, 2, 10), Texture2D.whiteTexture);
                GUI.color = Color.white;
            }

            // 消息
            float my = 180;
            for (int i = messages.Count - 1; i >= 0; i--)
            {
                float age = Time.time - messages[i].Time;
                if (age > 7f) { messages.RemoveAt(i); continue; }
                var st = new GUIStyle(small);
                Ink(st, new Color(1f, 0.93f, 0.75f, Mathf.Clamp01(7f - age)));
                Label(new Rect(16, my, 640, 40), messages[i].Text, st);
                my += 22;
            }

            if (ShowHelp)
            {
                string[] lines =
                {
                    "THE FOUNDATION PIT — prototype", "",
                    "WASD walk · Shift run · Ctrl crouch · Space jump",
                    "LMB pick up / place · R rotate · RMB drop",
                    "F strap cargo on the platform · E gate",
                    "Tab backpack (the platform manual is inside)",
                    "L head lamp · hold T fast-forward time",
                    "F1 this help · F2 developer menu · F3 debug · F4 PSX on/off", "",
                    "The gas sinks at night and rises by day.",
                    "Ration station (coupons) is east of the pit.",
                    "The buyer's truck comes every third day (cash).",
                    "Console: aim at a control and hold LMB to drag it. Power on, set the red clip, push the lever down.",
                };
                var sb = new System.Text.StringBuilder();
                foreach (var l in lines) sb.Append(l.Length == 0 ? "" : Loc.T(l)).Append('\n');
                GUI.Box(new Rect(w - 420, 12, 404, 350), sb.ToString(), box);
            }

            if (ShowDebug)
            {
                cargo.MassAndCenter(false, 0, 0, out float m, out float cx, out float cz);
                string s = $"depth {hoist.Depth:F2}  payout {hoist.Payout:F2}  v {hoist.WinchSpeed:F2}  gear {hoist.Gear}  power {hoist.Power}\n" +
                           $"tilt x {hoist.TiltX:F3} z {hoist.TiltZ:F3}  target {hoist.TargetTiltX:F3}/{hoist.TargetTiltZ:F3}  bounce {hoist.Bounce:F3}\n" +
                           $"load {hoist.Load[0]:F2} {hoist.Load[1]:F2} {hoist.Load[2]:F2} {hoist.Load[3]:F2}  heat {hoist.Heat[0]:F2} {hoist.Heat[1]:F2} {hoist.Heat[2]:F2} {hoist.Heat[3]:F2}\n" +
                           $"tripped {hoist.Tripped}  stop {hoist.StopLatched}  needZero {hoist.NeedZero}  clipCut {hoist.ClipCut}  clips {hoist.UpClipDepth}/{hoist.DownClipDepth}\n" +
                           $"cargo {m:F0} kg  com {cx:F2},{cz:F2}  items {cargo.Items.Count}  gas {env.GasDepth:F1} m  draft {env.DraftStrength:F2}  ice {env.IceFall:F2}\n" +
                           $"player {player.transform.position}  ride {(player.Ride != null)}  aim {inter.DebugHit}" +
                           (DebugExtra != null ? "\n" + DebugExtra : "");
                GUI.Box(new Rect(16, h - 250, 760, 130), s, box);
            }
            Overlay?.Invoke(w, h, new GUIStyle(small) { fontStyle = FontStyle.Bold }, small);
        }

        /// <summary>在界面最上层画的东西（背包、手册、开发者菜单），用同一套缩放。</summary>
        public System.Action<float, float, GUIStyle, GUIStyle> Overlay;

        void Bar(Rect r, float v, Color c, string label)
        {
            GUI.color = new Color(0, 0, 0, 0.5f);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = c;
            GUI.DrawTexture(new Rect(r.x, r.y, r.width * Mathf.Clamp01(v), r.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
            Label(new Rect(r.xMax + 8, r.y - 5, 80, 20), label, small);
        }
    }
}
