using FoundationPit.Sim;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// 界面语言：English / 简体中文 / Русский（F2 开发者菜单里切换，记在 PlayerPrefs）。
    /// 代码里的游戏文字一律写英文，英文就是键；译文在 Resources/FoundationPit/Lang/{zh-Hans,ru}.txt（英文 Tab 译文）。
    /// 加了或改了游戏文字，跑 python3 Tools/Loc/extract.py 补表（--check 缺一条就报错）。
    /// 场景里的招牌、铭牌是俄文贴图，不跟着切换。
    /// </summary>
    public static class Loc
    {
        public enum Lang { English, Chinese, Russian }

        static readonly string[] Files = { null, "zh-Hans", "ru" };
        public static readonly string[] Names = { "English", "简体中文", "Русский" };
        const string PrefKey = "FoundationPit.Lang";

        static LocTable table = new LocTable();
        static bool loaded;
        static Lang current;

        public static Lang Current
        {
            get
            {
                Ensure();
                return current;
            }
        }

        static void Ensure()
        {
            if (loaded) return;
            loaded = true;
            Set((Lang)Mathf.Clamp(PlayerPrefs.GetInt(PrefKey, 0), 0, 2));
        }

        public static void Set(Lang lang)
        {
            loaded = true;
            current = lang;
            PlayerPrefs.SetInt(PrefKey, (int)lang);
            var file = Files[(int)lang];
            if (file == null) { table = new LocTable(); return; }
            var asset = Resources.Load<TextAsset>("FoundationPit/Lang/" + file);
            table = LocTable.Parse(asset != null ? asset.text : "");
        }

        /// <summary>翻译一段固定文字。</summary>
        public static string T(string english)
        {
            Ensure();
            return table.Get(english);
        }

        /// <summary>翻译带参数的模板：Loc.F("Sold {0} for ${1}", name, value)。参数本身要翻的话先 T 一下再传。</summary>
        public static string F(string englishTemplate, params object[] args)
        {
            Ensure();
            try { return string.Format(table.Get(englishTemplate), args); }
            catch (System.FormatException) { return string.Format(englishTemplate, args); }
        }

        /// <summary>当前语言的手册正文（Resources/FoundationPit/Manual/platform_{en,zh-Hans,ru}.txt）。</summary>
        public static string ManualText()
        {
            Ensure();
            string suffix = current == Lang.Chinese ? "zh-Hans" : current == Lang.Russian ? "ru" : "en";
            var asset = Resources.Load<TextAsset>("FoundationPit/Manual/platform_" + suffix) ?? Resources.Load<TextAsset>("FoundationPit/Manual/platform_en");
            return asset != null ? asset.text : "(manual missing)";
        }
    }
}
