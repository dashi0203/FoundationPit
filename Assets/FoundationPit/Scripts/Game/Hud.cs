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
            small.normal.textColor = new Color(0.92f, 0.92f, 0.88f);
            big = new GUIStyle(small) { fontSize = 18, alignment = TextAnchor.MiddleCenter };
            shadow = new GUIStyle(small);
            shadow.normal.textColor = new Color(0f, 0f, 0f, 0.7f);
            box = new GUIStyle(GUI.skin.box) { fontSize = 14, alignment = TextAnchor.UpperLeft, wordWrap = true, padding = new RectOffset(10, 10, 8, 8) };
            box.normal.textColor = new Color(0.92f, 0.92f, 0.88f);
        }

        void Label(Rect r, string s, GUIStyle st)
        {
            var sh = new GUIStyle(st);
            sh.normal.textColor = new Color(0, 0, 0, 0.75f);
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
            string truck = env.TruckPresent ? "The buyer's truck is in town until 22:00" : $"Buyer's truck: day {env.NextTruckDay}";
            Label(new Rect(16, 12, 520, 120),
                $"Day {env.Day}   {env.Clock}   {env.Temperature:F0} °C\n" +
                $"Gas reported at about {Mathf.RoundToInt(env.GasDepth / 5f) * 5} m\n" +
                $"Coupons {eco.Coupons}    Cash ${eco.Cash}\n{truck}", small);

            // 呼吸 / 身体
            if (vit.Filter < 0.999f || vit.Health < 0.999f)
            {
                Bar(new Rect(16, 130, 180, 10), vit.Filter, new Color(0.7f, 0.8f, 0.3f), "filter");
                Bar(new Rect(16, 148, 180, 10), vit.Health, new Color(0.8f, 0.3f, 0.25f), "body");
            }

            // 准星
            if (!inter.InConsole)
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
            if (inter.InConsole)
            {
                string hover = console.Hover switch
                {
                    ConsoleView.Control.Knife => "Main power switch — drag up / down",
                    ConsoleView.Control.Lever => "Master lever — drag up / down (3 up, 3 down, centre = brake). Scroll = one notch",
                    ConsoleView.Control.Wheel => "Fine wheel — drag round, clockwise = up, one click = 0.5 m (lever must be at 0). Scroll = one click",
                    ConsoleView.Control.Stop => hoist.StopLatched || hoist.Tripped ? "STOP — click to twist and reset" : "STOP — emergency brake",
                    ConsoleView.Control.UpClip => "Up-travel limit clip — drag along the column, scroll = 0.5 m",
                    ConsoleView.Control.DownClip => "Down-travel limit clip — drag along the column, scroll = 0.5 m",
                    _ => "E / Esc  step back from the console",
                };
                Label(new Rect(w / 2 - 450, h - 64, 900, 40), hover, new GUIStyle(small) { alignment = TextAnchor.UpperCenter });
            }

            // 消息
            float my = 180;
            for (int i = messages.Count - 1; i >= 0; i--)
            {
                float age = Time.time - messages[i].Time;
                if (age > 7f) { messages.RemoveAt(i); continue; }
                var st = new GUIStyle(small);
                st.normal.textColor = new Color(1f, 0.93f, 0.75f, Mathf.Clamp01(7f - age));
                Label(new Rect(16, my, 640, 40), messages[i].Text, st);
                my += 22;
            }

            if (ShowHelp)
            {
                GUI.Box(new Rect(w - 400, 12, 384, 330),
                    "THE FOUNDATION PIT — prototype\n\n" +
                    "WASD walk · Shift run · Ctrl crouch · Space jump\n" +
                    "LMB pick up / place · R rotate · RMB drop\n" +
                    "F strap cargo on the platform · E gate / console\n" +
                    "L head lamp · hold T fast-forward time\n" +
                    "F1 this help · F3 debug · F4 PSX on/off\n\n" +
                    "The gas sinks at night and rises by day.\n" +
                    "Ration station (coupons) is east of the pit.\n" +
                    "The buyer's truck comes every third day (cash).\n" +
                    "Console: power on, set the red clip to where\n" +
                    "you want to stop, push the lever down.", box);
            }

            if (ShowDebug)
            {
                cargo.MassAndCenter(false, 0, 0, out float m, out float cx, out float cz);
                string s = $"depth {hoist.Depth:F2}  payout {hoist.Payout:F2}  v {hoist.WinchSpeed:F2}  gear {hoist.Gear}  power {hoist.Power}\n" +
                           $"tilt x {hoist.TiltX:F3} z {hoist.TiltZ:F3}  target {hoist.TargetTiltX:F3}/{hoist.TargetTiltZ:F3}  bounce {hoist.Bounce:F3}\n" +
                           $"load {hoist.Load[0]:F2} {hoist.Load[1]:F2} {hoist.Load[2]:F2} {hoist.Load[3]:F2}  heat {hoist.Heat[0]:F2} {hoist.Heat[1]:F2} {hoist.Heat[2]:F2} {hoist.Heat[3]:F2}\n" +
                           $"tripped {hoist.Tripped}  stop {hoist.StopLatched}  needZero {hoist.NeedZero}  clipCut {hoist.ClipCut}  clips {hoist.UpClipDepth}/{hoist.DownClipDepth}\n" +
                           $"cargo {m:F0} kg  com {cx:F2},{cz:F2}  items {cargo.Items.Count}  gas {env.GasDepth:F1} m  draft {env.DraftStrength:F2}  ice {env.IceFall:F2}\n" +
                           $"player {player.transform.position}  ride {(player.Ride != null)}";
                GUI.Box(new Rect(16, h - 230, 760, 110), s, box);
            }
        }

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
