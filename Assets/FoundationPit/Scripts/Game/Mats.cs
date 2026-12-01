using System.Collections.Generic;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// 材质：全部用 PSX 着色器（Resources/FoundationPit/PitPSXLit.shader，没有高光）；加载不到时退回 URP Lit 并关掉高光。
    /// 贴图按名字从 Resources/FoundationPit/Textures/ 找（FBX 里的材质名 = 贴图名）；找不到就用一张纯色噪点图占位。
    /// </summary>
    public static class Mats
    {
        static Shader psx, fallback;
        static readonly Dictionary<string, Material> byKey = new Dictionary<string, Material>();
        static readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();

        public static Shader Psx
        {
            get
            {
                if (psx == null)
                {
                    psx = Resources.Load<Shader>("FoundationPit/PitPSXLit");
                    if (psx == null) psx = Shader.Find("FoundationPit/PSX Lit");
                }
                return psx;
            }
        }

        static Shader Fallback
        {
            get
            {
                if (fallback == null) fallback = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                return fallback;
            }
        }

        static Material NewMaterial(string name)
        {
            var sh = Psx != null ? Psx : Fallback;
            var m = new Material(sh) { name = name };
            if (sh != Psx)
            {
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0f);
                if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0f);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
                if (m.HasProperty("_SpecularHighlights")) m.SetFloat("_SpecularHighlights", 0f);
                if (m.HasProperty("_EnvironmentReflections")) m.SetFloat("_EnvironmentReflections", 0f);
                m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            }
            return m;
        }

        static void SetTex(Material m, Texture tex)
        {
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
        }

        static void SetColor(Material m, Color c)
        {
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        }

        /// <summary>按名字取贴图（双线性、重复平铺；不用临近采样：PSX 滤镜自己做 UV 量化）。找不到返回 null。</summary>
        public static Texture2D Texture(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (textures.TryGetValue(name, out var t)) return t;
            t = Resources.Load<Texture2D>("FoundationPit/Textures/" + name);
            if (t != null)
            {
                t.filterMode = FilterMode.Bilinear;
                t.wrapMode = TextureWrapMode.Repeat;
                t.anisoLevel = 0;
            }
            textures[name] = t;
            return t;
        }

        /// <summary>带贴图的材质。贴图缺失时用 placeholder 颜色的噪点图。</summary>
        public static Material Textured(string texName, Color placeholder, float tint = 1f)
        {
            string key = "T:" + texName + ":" + tint.ToString("F2");
            if (byKey.TryGetValue(key, out var m)) return m;
            m = NewMaterial(texName);
            var tex = Texture(texName);
            SetTex(m, tex != null ? tex : Noise(placeholder));
            SetColor(m, new Color(tint, tint, tint, 1f));
            byKey[key] = m;
            return m;
        }

        /// <summary>FBX 导入的材质：按材质名找同名贴图，换成 PSX 材质。</summary>
        public static Material ForImported(Material src)
        {
            string name = src != null ? src.name.Replace(" (Instance)", "").Trim() : "missing";
            Color c = Color.gray;
            if (src != null && src.HasProperty("_BaseColor")) c = src.GetColor("_BaseColor");
            else if (src != null && src.HasProperty("_Color")) c = src.GetColor("_Color");
            if (Texture(name) == null && src != null)
            {
                // 没有同名贴图：沿用导入材质自己的贴图或颜色
                string key = "I:" + name;
                if (byKey.TryGetValue(key, out var mm)) return mm;
                mm = NewMaterial(name);
                Texture t = src.HasProperty("_BaseMap") ? src.GetTexture("_BaseMap") : (src.HasProperty("_MainTex") ? src.GetTexture("_MainTex") : null);
                if (t != null) { t.filterMode = FilterMode.Bilinear; SetTex(mm, t); SetColor(mm, Color.white); }
                else SetColor(mm, c);
                byKey[key] = mm;
                return mm;
            }
            return Textured(name, c);
        }

        static Material invisible;

        /// <summary>完全透明、不写深度、不投影的材质（把导入模型的某一部分藏起来，比如平台模型自带的护栏）。</summary>
        public static Material Invisible()
        {
            if (invisible != null) return invisible;
            var sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Transparent") ?? Shader.Find("Sprites/Default");
            var m = new Material(sh) { name = "invisible" };
            if (m.HasProperty("_Surface"))
            {
                m.SetFloat("_Surface", 1f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetOverrideTag("RenderType", "Transparent");
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
            }
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", new Color(0f, 0f, 0f, 0f));
            m.color = new Color(0f, 0f, 0f, 0f);
            m.renderQueue = 3000;
            m.SetShaderPassEnabled("ShadowCaster", false);
            invisible = m;
            return m;
        }

        public static Material Solid(Color c)
        {
            string key = "S:" + ColorUtility.ToHtmlStringRGBA(c);
            if (byKey.TryGetValue(key, out var m)) return m;
            m = NewMaterial("solid");
            SetTex(m, Texture2D.whiteTexture);
            SetColor(m, c);
            byKey[key] = m;
            return m;
        }

        /// <summary>自发光（灯、指示灯、门缝的暖光）。每次新建，方便单独调亮度。</summary>
        public static Material Emissive(Color baseColor, Color emission)
        {
            var m = NewMaterial("emissive");
            SetTex(m, Texture2D.whiteTexture);
            SetColor(m, baseColor);
            if (m.HasProperty("_EmissionColor"))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            return m;
        }

        public static void SetEmission(Material m, Color emission)
        {
            if (m != null && m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission);
        }

        /// <summary>半透明（毒气、雾层）。</summary>
        public static Material Transparent(Color c, Texture tex = null)
        {
            var m = NewMaterial("transparent");
            SetTex(m, tex != null ? tex : Texture2D.whiteTexture);
            SetColor(m, c);
            if (Psx != null && m.shader == Psx)
            {
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
                m.SetFloat("_Cull", 0f);
            }
            else if (m.HasProperty("_Surface"))
            {
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
            }
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return m;
        }

        /// <summary>不受光照的线（钢缆、放置预览框）。</summary>
        public static Material Line(Color c)
        {
            var sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            var m = new Material(sh) { name = "line" };
            SetColor(m, c);
            return m;
        }

        static readonly Dictionary<Color32, Texture2D> noise = new Dictionary<Color32, Texture2D>();

        static Texture2D Noise(Color c)
        {
            Color32 k = c;
            if (noise.TryGetValue(k, out var t)) return t;
            t = new Texture2D(32, 32, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Repeat, name = "placeholder" };
            var px = new Color[32 * 32];
            var rng = new System.Random(k.r * 7 + k.g * 13 + k.b);
            for (int i = 0; i < px.Length; i++)
            {
                float v = 0.82f + (float)rng.NextDouble() * 0.3f;
                px[i] = new Color(c.r * v, c.g * v, c.b * v, 1f);
            }
            t.SetPixels(px);
            t.Apply();
            noise[k] = t;
            return t;
        }
    }
}
