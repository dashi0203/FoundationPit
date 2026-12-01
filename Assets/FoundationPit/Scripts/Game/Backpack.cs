using System.Collections.Generic;
using FoundationPit.Sim;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// Tab 打开的网格背包（塔科夫式）：每件东西占一块格子，按住左键拖动，拖的时候 R 转 90°，放不下就弹回原位。
    /// 双击或右键平台操作手册 → 打开手册（ManualReader）。
    /// 里面的东西：平台操作手册、绑带（数量 = 平台上还没用的）、配给券本、钱包、滤毒罐（显示剩余）。
    /// 摆放规则在 Sim.Inventory（有测试）；这里只画和处理鼠标。IMGUI，坐标是 Hud 缩放以后的虚拟坐标。
    /// </summary>
    public sealed class Backpack
    {
        public const int Cols = 10, Rows = 6;
        public const float CellPx = 56f;

        sealed class Kind
        {
            public string Id, Name, Desc;
            public int W, H;
            public Color Color;
        }

        static readonly Kind[] Kinds =
        {
            new Kind { Id = "manual", Name = "Platform manual", Desc = "Hoist PU-4. Operating instructions. Double-click or right-click to read.", W = 2, H = 3, Color = new Color(0.55f, 0.42f, 0.28f) },
            new Kind { Id = "straps", Name = "Ratchet straps", Desc = "For tying cargo down on the platform (F). Taken back when you untie them.", W = 1, H = 2, Color = new Color(0.75f, 0.6f, 0.1f) },
            new Kind { Id = "ration_book", Name = "Ration book", Desc = "Coupons from the ration station.", W = 2, H = 1, Color = new Color(0.62f, 0.55f, 0.45f) },
            new Kind { Id = "wallet", Name = "Wallet", Desc = "Cash from the buyer's truck.", W = 1, H = 1, Color = new Color(0.32f, 0.22f, 0.15f) },
            new Kind { Id = "filter", Name = "Gas mask filter", Desc = "Lasts about half a minute in the gas. Recovers in clean air.", W = 1, H = 1, Color = new Color(0.4f, 0.45f, 0.35f) },
        };

        public bool Open { get; private set; }
        readonly Inventory inv = new Inventory(Cols, Rows);
        InvItem dragging;
        bool dragRotate;
        Vector2 grabOffset;
        float lastClickTime;
        InvItem lastClicked;
        public System.Action OpenManual;

        public Backpack()
        {
            foreach (var k in Kinds) inv.Add(k.Id, k.W, k.H);
        }

        static Kind KindOf(string id)
        {
            foreach (var k in Kinds) if (k.Id == id) return k;
            return null;
        }

        public void SetOpen(bool open)
        {
            Open = open;
            dragging = null;
        }

        Rect GridRect(float w, float h)
        {
            float gw = Cols * CellPx, gh = Rows * CellPx;
            return new Rect((w - gw) / 2f, (h - gh) / 2f + 10f, gw, gh);
        }

        /// <summary>画背包并处理鼠标（OnGUI 里调，GUI.matrix 已经缩放好）。counts 给每件东西右下角显示的数字。</summary>
        public void Draw(float w, float h, GUIStyle label, GUIStyle small, System.Func<string, string> count)
        {
            if (!Open) return;
            var e = Event.current;
            var grid = GridRect(w, h);
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture);
            // 背包外框
            var frame = new Rect(grid.x - 14, grid.y - 46, grid.width + 28, grid.height + 92);
            GUI.color = new Color(0.16f, 0.17f, 0.15f, 0.97f);
            GUI.DrawTexture(frame, Texture2D.whiteTexture);
            GUI.color = new Color(0.32f, 0.34f, 0.3f, 1f);
            DrawBorder(frame, 2f);
            GUI.color = Color.white;
            GUI.Label(new Rect(frame.x + 14, frame.y + 10, 400, 28), Loc.T("BACKPACK"), label);
            GUI.Label(new Rect(frame.x + 14, frame.yMax - 36, frame.width - 28, 28), Loc.T("Drag to move · R while dragging to rotate · double-click the manual to read · Tab / Esc to close"), small);

            // 格子
            for (int y = 0; y < Rows; y++)
                for (int x = 0; x < Cols; x++)
                {
                    var r = new Rect(grid.x + x * CellPx, grid.y + y * CellPx, CellPx, CellPx);
                    GUI.color = (x + y) % 2 == 0 ? new Color(0.22f, 0.23f, 0.21f) : new Color(0.2f, 0.21f, 0.19f);
                    GUI.DrawTexture(r, Texture2D.whiteTexture);
                    GUI.color = new Color(0.12f, 0.13f, 0.12f);
                    DrawBorder(r, 1f);
                }

            Vector2 mouse = e.mousePosition;
            InvItem hover = null;
            foreach (var it in inv.Items)
            {
                if (it == dragging) continue;
                var r = ItemRect(grid, it.X, it.Y, it.W, it.H);
                DrawItem(r, it, label, small, count, 1f);
                if (r.Contains(mouse)) hover = it;
            }

            // 拖动
            if (dragging != null)
            {
                int w2 = dragRotate ? dragging.H : dragging.W, h2 = dragRotate ? dragging.W : dragging.H;
                var topLeft = mouse - grabOffset;
                int cx = Mathf.RoundToInt((topLeft.x - grid.x) / CellPx);
                int cy = Mathf.RoundToInt((topLeft.y - grid.y) / CellPx);
                bool fits = inv.Fits(cx, cy, w2, h2, dragging);
                var target = ItemRect(grid, cx, cy, w2, h2);
                GUI.color = fits ? new Color(0.3f, 0.8f, 0.3f, 0.35f) : new Color(0.9f, 0.25f, 0.2f, 0.35f);
                GUI.DrawTexture(target, Texture2D.whiteTexture);
                GUI.color = Color.white;
                var ghost = new Rect(topLeft.x, topLeft.y, w2 * CellPx - 4, h2 * CellPx - 4);
                DrawItem(ghost, dragging, label, small, count, 0.85f, dragRotate);
                if (e.type == EventType.KeyDown && e.keyCode == KeyCode.R)
                {
                    dragRotate = !dragRotate;
                    grabOffset = new Vector2(grabOffset.y, grabOffset.x);
                    e.Use();
                }
                if (e.type == EventType.MouseUp && e.button == 0)
                {
                    if (fits) inv.Move(dragging, cx, cy, dragRotate);
                    dragging = null;
                    e.Use();
                }
            }
            else if (hover != null)
            {
                var k = KindOf(hover.Id);
                var tip = new Rect(mouse.x + 16, mouse.y + 12, 300, 70);
                GUI.color = new Color(0.08f, 0.08f, 0.07f, 0.95f);
                GUI.DrawTexture(tip, Texture2D.whiteTexture);
                GUI.color = Color.white;
                GUI.Label(new Rect(tip.x + 8, tip.y + 4, tip.width - 16, 22), Loc.T(k.Name), label);
                GUI.Label(new Rect(tip.x + 8, tip.y + 26, tip.width - 16, 44), Loc.T(k.Desc), small);
                if (e.type == EventType.MouseDown && e.button == 0)
                {
                    bool dbl = lastClicked == hover && Time.unscaledTime - lastClickTime < 0.35f;
                    lastClicked = hover;
                    lastClickTime = Time.unscaledTime;
                    if (dbl && hover.Id == "manual") { OpenManual?.Invoke(); e.Use(); return; }
                    dragging = hover;
                    dragRotate = false;
                    grabOffset = mouse - new Vector2(grid.x + hover.X * CellPx, grid.y + hover.Y * CellPx);
                    e.Use();
                }
                if (e.type == EventType.MouseDown && e.button == 1 && hover.Id == "manual")
                {
                    OpenManual?.Invoke();
                    e.Use();
                }
            }
            GUI.color = Color.white;
        }

        static Rect ItemRect(Rect grid, int x, int y, int w, int h) =>
            new Rect(grid.x + x * CellPx + 2, grid.y + y * CellPx + 2, w * CellPx - 4, h * CellPx - 4);

        void DrawItem(Rect r, InvItem it, GUIStyle label, GUIStyle small, System.Func<string, string> count, float alpha, bool flip = false)
        {
            var k = KindOf(it.Id);
            var c = k.Color;
            GUI.color = new Color(c.r * 0.6f, c.g * 0.6f, c.b * 0.6f, alpha);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            DrawIcon(r, it.Id, c, alpha);
            GUI.color = new Color(0.75f, 0.73f, 0.65f, alpha);
            DrawBorder(r, 1f);
            GUI.color = new Color(1f, 1f, 1f, alpha);
            var st = new GUIStyle(small) { fontSize = 11, wordWrap = false, clipping = TextClipping.Clip };
            GUI.Label(new Rect(r.x + 4, r.y + 2, r.width - 8, 16), Loc.T(k.Name), st);
            var n = count(it.Id);
            if (!string.IsNullOrEmpty(n))
                GUI.Label(new Rect(r.x + 4, r.yMax - 18, r.width - 8, 16), n, new GUIStyle(st) { alignment = TextAnchor.LowerRight, fontStyle = FontStyle.Bold });
        }

        /// <summary>简单的图标（色块拼的，原型用；以后换成贴图）。</summary>
        static void DrawIcon(Rect r, string id, Color c, float alpha)
        {
            var mid = r.center;
            switch (id)
            {
                case "manual":
                    Block(new Rect(mid.x - 26, mid.y - 34, 52, 68), new Color(0.48f, 0.33f, 0.2f), alpha);
                    Block(new Rect(mid.x - 22, mid.y - 30, 44, 60), new Color(0.86f, 0.82f, 0.7f), alpha);
                    Block(new Rect(mid.x - 18, mid.y - 20, 36, 3), new Color(0.3f, 0.3f, 0.3f), alpha);
                    Block(new Rect(mid.x - 18, mid.y - 12, 30, 2), new Color(0.4f, 0.4f, 0.4f), alpha);
                    Block(new Rect(mid.x - 18, mid.y - 6, 33, 2), new Color(0.4f, 0.4f, 0.4f), alpha);
                    Block(new Rect(mid.x - 18, mid.y, 26, 2), new Color(0.4f, 0.4f, 0.4f), alpha);
                    Block(new Rect(mid.x - 8, mid.y + 10, 16, 12), new Color(0.75f, 0.15f, 0.12f), alpha);
                    break;
                case "straps":
                    for (int i = 0; i < 3; i++) Block(new Rect(mid.x - 8 + i * 3, mid.y - 34 + i * 4, 10, 56), new Color(0.85f, 0.7f, 0.12f), alpha);
                    Block(new Rect(mid.x - 10, mid.y + 14, 20, 10), new Color(0.5f, 0.5f, 0.52f), alpha);
                    break;
                case "ration_book":
                    Block(new Rect(mid.x - 34, mid.y - 14, 68, 28), new Color(0.8f, 0.74f, 0.6f), alpha);
                    for (int i = 0; i < 5; i++) Block(new Rect(mid.x - 30 + i * 13, mid.y - 10, 10, 20), new Color(0.66f, 0.55f, 0.42f), alpha);
                    break;
                case "wallet":
                    Block(new Rect(mid.x - 18, mid.y - 12, 36, 24), new Color(0.38f, 0.26f, 0.17f), alpha);
                    Block(new Rect(mid.x - 14, mid.y - 16, 28, 6), new Color(0.5f, 0.62f, 0.45f), alpha);
                    break;
                case "filter":
                    Block(new Rect(mid.x - 14, mid.y - 16, 28, 32), new Color(0.4f, 0.45f, 0.35f), alpha);
                    Block(new Rect(mid.x - 8, mid.y - 20, 16, 6), new Color(0.6f, 0.6f, 0.6f), alpha);
                    break;
            }
        }

        static void Block(Rect r, Color c, float alpha)
        {
            GUI.color = new Color(c.r, c.g, c.b, alpha);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
        }

        public static void DrawBorder(Rect r, float t)
        {
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.yMax - t, r.width, t), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.y, t, r.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.xMax - t, r.y, t, r.height), Texture2D.whiteTexture);
        }
    }

    /// <summary>
    /// 实体手册的阅读界面：一页一页的纸。正文在 Resources/FoundationPit/Manual/platform_{en,zh-Hans,ru}.txt，
    /// 页与页之间用单独一行 "---" 分开；页首 "# " 开头的是标题；"**粗体**" 换成粗体。随语言切换。
    /// </summary>
    public sealed class ManualReader
    {
        public bool Open { get; private set; }
        int page;
        List<(string title, string body)> pages;
        Loc.Lang loadedLang = (Loc.Lang)(-1);

        public void SetOpen(bool open) => Open = open;

        void Load()
        {
            if (pages != null && loadedLang == Loc.Current) return;
            loadedLang = Loc.Current;
            pages = new List<(string, string)>();
            var text = Loc.ManualText().Replace("\r", "");
            foreach (var chunk in text.Split(new[] { "\n---\n" }, System.StringSplitOptions.None))
            {
                var lines = chunk.Trim('\n').Split('\n');
                string title = "";
                var body = new System.Text.StringBuilder();
                foreach (var l in lines)
                {
                    if (title.Length == 0 && l.StartsWith("# ")) { title = l.Substring(2); continue; }
                    body.Append(Bold(l)).Append('\n');
                }
                pages.Add((title, body.ToString().TrimEnd('\n')));
            }
            page = Mathf.Clamp(page, 0, pages.Count - 1);
        }

        static void Ink(GUIStyle st, Color c) => Hud.Ink(st, c);

        static string Bold(string s)
        {
            var sb = new System.Text.StringBuilder();
            bool on = false;
            for (int i = 0; i < s.Length; i++)
            {
                if (i + 1 < s.Length && s[i] == '*' && s[i + 1] == '*') { sb.Append(on ? "</b>" : "<b>"); on = !on; i++; continue; }
                sb.Append(s[i]);
            }
            if (on) sb.Append("</b>");
            return sb.ToString();
        }

        public void Draw(float w, float h, GUIStyle baseStyle)
        {
            if (!Open) return;
            Load();
            var e = Event.current;
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture);
            float pw = Mathf.Min(760f, w - 80f), ph = Mathf.Min(560f, h - 60f);
            var paper = new Rect((w - pw) / 2f, (h - ph) / 2f, pw, ph);
            // 封皮的边 + 纸
            GUI.color = new Color(0.36f, 0.25f, 0.15f);
            GUI.DrawTexture(new Rect(paper.x - 10, paper.y - 10, paper.width + 20, paper.height + 20), Texture2D.whiteTexture);
            GUI.color = new Color(0.9f, 0.87f, 0.78f);
            GUI.DrawTexture(paper, Texture2D.whiteTexture);
            GUI.color = new Color(0.8f, 0.76f, 0.66f);
            GUI.DrawTexture(new Rect(paper.x, paper.y + 54, paper.width, 2), Texture2D.whiteTexture);
            GUI.color = Color.white;

            var ink = new Color(0.14f, 0.12f, 0.1f);
            var titleStyle = new GUIStyle(baseStyle) { fontSize = 20, fontStyle = FontStyle.Bold, richText = true };
            Ink(titleStyle, ink);
            var bodyStyle = new GUIStyle(baseStyle) { fontSize = 14, wordWrap = true, richText = true };
            Ink(bodyStyle, ink);
            var footStyle = new GUIStyle(baseStyle) { fontSize = 12, alignment = TextAnchor.MiddleCenter };
            Ink(footStyle, new Color(0.35f, 0.32f, 0.28f));

            var (title, body) = pages[page];
            GUI.Label(new Rect(paper.x + 28, paper.y + 16, paper.width - 56, 34), title, titleStyle);
            // 一页放不下就缩小字号（俄文、英文比中文长），最小 11
            var bodyRect = new Rect(paper.x + 28, paper.y + 68, paper.width - 56, paper.height - 120);
            var content = new GUIContent(body);
            while (bodyStyle.fontSize > 11 && bodyStyle.CalcHeight(content, bodyRect.width) > bodyRect.height) bodyStyle.fontSize--;
            GUI.Label(bodyRect, content, bodyStyle);
            GUI.Label(new Rect(paper.x, paper.yMax - 40, paper.width, 30), $"{page + 1} / {pages.Count}    " + Loc.T("← → or scroll to turn pages · Esc to close"), footStyle);

            var btn = new GUIStyle(GUI.skin.button) { fontSize = 22 };
            if (page > 0 && GUI.Button(new Rect(paper.x + 12, paper.yMax - 46, 44, 36), "‹", btn)) page--;
            if (page < pages.Count - 1 && GUI.Button(new Rect(paper.xMax - 56, paper.yMax - 46, 44, 36), "›", btn)) page++;
            if (e.type == EventType.ScrollWheel)
            {
                page = Mathf.Clamp(page + (e.delta.y > 0 ? 1 : -1), 0, pages.Count - 1);
                e.Use();
            }
            if (e.type == EventType.KeyDown)
            {
                if (e.keyCode == KeyCode.RightArrow || e.keyCode == KeyCode.D) { page = Mathf.Min(page + 1, pages.Count - 1); e.Use(); }
                if (e.keyCode == KeyCode.LeftArrow || e.keyCode == KeyCode.A) { page = Mathf.Max(page - 1, 0); e.Use(); }
            }
        }
    }

    /// <summary>F2 开发者菜单。第一个功能：界面语言（English / 简体中文 / Русский）。</summary>
    public sealed class DevMenu
    {
        public bool Open { get; private set; }

        /// <summary>
        /// 操作控制台时手伸过去（IK + 弯腰的动画）。2026-12-01 用户定：DEMO 阶段默认关掉——手会挡住按钮和拉杆，反而看不清，以后再精调。
        /// 关掉时：够得着的判定照旧（站远了操作不了），按下左键立刻生效，看不到手。
        /// </summary>
        public static bool ConsoleHands;

        /// <summary>稳绳导向（试验用）：关掉以后平台变成一个摆，看没有稳绳会怎样。</summary>
        public static bool GuideRopes = true;

        public void SetOpen(bool open) => Open = open;

        public void Draw(float w, float h, GUIStyle label)
        {
            if (!Open) return;
            var r = new Rect(16, 170, 300, 286);
            GUI.color = new Color(0.08f, 0.09f, 0.1f, 0.94f);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = new Color(0.45f, 0.55f, 0.35f);
            Backpack.DrawBorder(r, 2f);
            GUI.color = Color.white;
            GUI.Label(new Rect(r.x + 12, r.y + 8, r.width - 24, 24), Loc.T("DEVELOPER MENU (F2)"), label);
            GUI.Label(new Rect(r.x + 12, r.y + 36, r.width - 24, 22), Loc.T("Language"), label);
            for (int i = 0; i < Loc.Names.Length; i++)
            {
                var b = new Rect(r.x + 12, r.y + 62 + i * 32, r.width - 24, 28);
                bool cur = (int)Loc.Current == i;
                var st = new GUIStyle(GUI.skin.button) { fontSize = 14, fontStyle = cur ? FontStyle.Bold : FontStyle.Normal };
                if (GUI.Button(b, (cur ? "● " : "○ ") + Loc.Names[i], st)) Loc.Set((Loc.Lang)i);
            }
            var hb = new Rect(r.x + 12, r.y + 170, r.width - 24, 28);
            var hs = new GUIStyle(GUI.skin.button) { fontSize = 14 };
            if (GUI.Button(hb, Loc.F("Console hands (experimental): {0}", ConsoleHands ? Loc.T("ON") : Loc.T("OFF")), hs)) ConsoleHands = !ConsoleHands;
            var gb = new Rect(r.x + 12, r.y + 206, r.width - 24, 28);
            if (GUI.Button(gb, Loc.F("Guide ropes (test): {0}", GuideRopes ? Loc.T("ON") : Loc.T("OFF")), hs)) GuideRopes = !GuideRopes;
        }
    }
}
