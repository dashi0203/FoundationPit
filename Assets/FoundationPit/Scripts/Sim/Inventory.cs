using System.Collections.Generic;

namespace FoundationPit.Sim
{
    /// <summary>背包里的一件东西（塔科夫式网格背包）。X / Y 是左上角的格子，W / H 是当前（转过以后的）占格。</summary>
    public sealed class InvItem
    {
        public string Id;
        public int X, Y, W, H;
        public bool Rotated;
    }

    /// <summary>
    /// 网格背包：每件东西占一块矩形格子，不能重叠、不能出界；拖动时可以转 90°。
    /// 只管摆放规则，东西是什么、能不能用由表现层决定。
    /// </summary>
    public sealed class Inventory
    {
        public readonly int Width, Height;
        public readonly List<InvItem> Items = new List<InvItem>();

        public Inventory(int width, int height)
        {
            Width = width;
            Height = height;
        }

        public bool Fits(int x, int y, int w, int h, InvItem ignore = null)
        {
            if (x < 0 || y < 0 || x + w > Width || y + h > Height) return false;
            foreach (var it in Items)
            {
                if (it == ignore) continue;
                if (x < it.X + it.W && x + w > it.X && y < it.Y + it.H && y + h > it.Y) return false;
            }
            return true;
        }

        /// <summary>放到第一个放得下的位置（先行后列）；放不下返回 null。</summary>
        public InvItem Add(string id, int w, int h)
        {
            for (int y = 0; y <= Height - h; y++)
                for (int x = 0; x <= Width - w; x++)
                    if (Fits(x, y, w, h))
                    {
                        var it = new InvItem { Id = id, X = x, Y = y, W = w, H = h };
                        Items.Add(it);
                        return it;
                    }
            return null;
        }

        public InvItem At(int x, int y)
        {
            foreach (var it in Items)
                if (x >= it.X && x < it.X + it.W && y >= it.Y && y < it.Y + it.H) return it;
            return null;
        }

        /// <summary>挪到 (x, y)，rotate = 是否转 90°（相对原来）。放不下就不动，返回 false。</summary>
        public bool Move(InvItem it, int x, int y, bool rotate)
        {
            int w = rotate ? it.H : it.W, h = rotate ? it.W : it.H;
            if (!Fits(x, y, w, h, it)) return false;
            it.X = x;
            it.Y = y;
            it.W = w;
            it.H = h;
            if (rotate) it.Rotated = !it.Rotated;
            return true;
        }

        public InvItem Find(string id)
        {
            foreach (var it in Items) if (it.Id == id) return it;
            return null;
        }
    }

    /// <summary>
    /// 翻译表：每行"英文模板 Tab 译文"，# 开头是注释。代码里的游戏文字一律写英文，英文本身就是键；查不到就原样显示英文。
    /// 模板里的 {0} {1} 在译文里保留，按位置填。
    /// </summary>
    public sealed class LocTable
    {
        readonly Dictionary<string, string> map = new Dictionary<string, string>();

        public int Count => map.Count;

        public static LocTable Parse(string text)
        {
            var t = new LocTable();
            if (string.IsNullOrEmpty(text)) return t;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int tab = line.IndexOf('\t');
                if (tab <= 0) continue;
                var key = Unescape(line.Substring(0, tab));
                var val = Unescape(line.Substring(tab + 1));
                if (val.Length > 0) t.map[key] = val;
            }
            return t;
        }

        static string Unescape(string s) => s.Replace("\\n", "\n").Replace("\\t", "\t");

        public string Get(string key) => key != null && map.TryGetValue(key, out var v) ? v : key;

        public bool Has(string key) => map.ContainsKey(key);
    }
}
