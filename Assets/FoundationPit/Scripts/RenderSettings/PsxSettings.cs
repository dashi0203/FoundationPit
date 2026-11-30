using System;
using UnityEngine;

namespace FoundationPit.Render
{
    /// <summary>
    /// PSX 表面效果参数（FoundationPit/PSX Lit 着色器读的 _PSX_* 全局值）。
    /// 分组、名字、范围和用户原来的 PSX 插件（PSXRetroGlobals）一一对应，方便照着插件调；
    /// 插件里写了但实际不起作用的几项（顶点抖动、深度量化）这里是真的能用。
    /// 平时显示在 URP Renderer 的 Psx Post Feature 面板里（那边每帧推一次，运行中改了马上看到）；
    /// 没加渲染特性时 FoundationPit.Game.PsxGlobals 用这里的默认值兜底。
    /// 默认值比插件轻（用户反馈插件默认的贴图扭曲 / 量化过头），插件原值写在每项的 Tooltip 里。
    /// Tooltip 是代码里的字符串，按项目约定用英文。
    /// </summary>
    [Serializable]
    public sealed class PsxSettings
    {
        [Tooltip("Master switch for the PSX surface look (F4 in game toggles it too). Plugin: on")]
        public bool enabled = true;

        [Header("Screen-Space Vertex Snap")]
        [Tooltip("Grid that vertices snap to. X = 0 means: width follows the screen aspect. Plugin: 320 x 240")]
        public Vector2Int snapResolution = new Vector2Int(0, 240);
        [Tooltip("Snap to the real screen resolution instead (almost no wobble). Plugin: off")]
        public bool useScreenResolution;
        [Range(0f, 1f), Tooltip("Plugin: 1")]
        public float snapStrength = 1f;
        [Min(0f), Tooltip("How many times per second the jitter changes. Plugin: 30 (its jitter code was empty, so it did nothing)")]
        public float jitterSpeed = 30f;
        [Range(0f, 2f), Tooltip("Random shake of the snap grid, in snap pixels. 0 = off. Plugin: 1 (did nothing in the plugin)")]
        public float jitterPixels = 0f;

        [Header("Depth Quantization")]
        [Min(1f), Tooltip("Number of depth bands from camera to far plane. Plugin: 48")]
        public float depthSteps = 48f;
        [Range(0f, 1f), Tooltip("0 = off. Plugin: 0.75, but its per-material multiplier was hidden and 0, so it did nothing")]
        public float depthStrength = 0f;
        [Range(0f, 0.01f), Tooltip("Plugin: 0.0015")]
        public float depthNoise = 0.0015f;

        [Header("UV / Texture")]
        [Min(1f), Tooltip("Texture grid cells per 256 texels, per axis (256 = native texels, 64 = 4x4 texel blocks). Plugin: 96 (it used the long side for both axes)")]
        public float uvPrecision = 96f;
        [Range(0f, 1f), Tooltip("Snap UVs to the grid above (blockier textures). Plugin: 1")]
        public float uvSnapStrength = 0f;
        [Range(0f, 1f), Tooltip("Fixed random offset per grid cell (texture looks scrambled). Plugin: 0.35")]
        public float uvWarpStrength = 0f;
        [Range(0f, 1f), Tooltip("Noisy shimmer of UVs, changes with distance. Plugin: 0.25")]
        public float affineSwim = 0f;
        [Tooltip("PS1-style affine (no perspective correction) texture mapping. Plugin: on")]
        public bool affineUvInterpolation = true;
        [Range(0f, 1f), Tooltip("Mix between perspective-correct (0) and fully affine (1) UVs. Not in the plugin (it was always 1)")]
        public float affineStrength = 0.5f;
        [Range(-4f, 4f), Tooltip("Negative = sharper / more shimmer, positive = blurrier. Plugin: -1")]
        public float mipBias = 0f;

        [Header("Lighting")]
        [Tooltip("Main (directional) light + ambient computed per vertex, like the PS1. Point / spot lights stay per pixel. Plugin: on")]
        public bool vertexLighting = true;
        [Range(1f, 16f), Tooltip("Bands of the main light (N dot L). Plugin: 6")]
        public float lightSteps = 8f;
        [Range(0f, 16f), Tooltip("Bands of point / spot light. 0 = smooth. Not in the plugin (it had no point lights)")]
        public float additionalLightSteps = 0f;

        [Header("Color Quantize + Dither (per surface)")]
        [Range(1f, 8f), Tooltip("Bits per channel on every surface (8 = off). Done in sRGB, so dark areas band less than the plugin. Plugin: 5")]
        public float colorBits = 8f;
        [Range(0f, 1f), Tooltip("Plugin: 0.65")]
        public float ditherStrength = 0f;

        static readonly int EnabledId = Shader.PropertyToID("_PSX_Enabled");
        static readonly int SnapResolutionId = Shader.PropertyToID("_PSX_SnapResolution");
        static readonly int UseScreenResolutionId = Shader.PropertyToID("_PSX_UseScreenResolution");
        static readonly int SnapStrengthId = Shader.PropertyToID("_PSX_SnapStrength");
        static readonly int JitterSpeedId = Shader.PropertyToID("_PSX_JitterSpeed");
        static readonly int JitterPixelsId = Shader.PropertyToID("_PSX_JitterPixels");
        static readonly int DepthStepsId = Shader.PropertyToID("_PSX_DepthSteps");
        static readonly int DepthStrengthId = Shader.PropertyToID("_PSX_DepthStrength");
        static readonly int DepthNoiseId = Shader.PropertyToID("_PSX_DepthNoise");
        static readonly int UvPrecisionId = Shader.PropertyToID("_PSX_UvPrecision");
        static readonly int UvSnapStrengthId = Shader.PropertyToID("_PSX_UvSnapStrength");
        static readonly int UvWarpStrengthId = Shader.PropertyToID("_PSX_UvWarpStrength");
        static readonly int AffineSwimId = Shader.PropertyToID("_PSX_AffineSwim");
        static readonly int AffineId = Shader.PropertyToID("_PSX_Affine");
        static readonly int MipBiasId = Shader.PropertyToID("_PSX_MipBias");
        static readonly int VertexLightingId = Shader.PropertyToID("_PSX_VertexLighting");
        static readonly int LightStepsId = Shader.PropertyToID("_PSX_LightSteps");
        static readonly int AddLightStepsId = Shader.PropertyToID("_PSX_AdditionalLightSteps");
        static readonly int ColorBitsId = Shader.PropertyToID("_PSX_ColorBits");
        static readonly int DitherStrengthId = Shader.PropertyToID("_PSX_DitherStrength");

        /// <summary>游戏里按 F4 关掉 PSX 时为 1（PsxGlobals 设置）；编辑器里不在游戏时是 0，所以 Scene / Game 视图也能直接看效果。</summary>
        public static readonly int RuntimeOffId = Shader.PropertyToID("_PitPsxOff");

        public static bool RuntimeOff => Shader.GetGlobalFloat(RuntimeOffId) > 0.5f;

        /// <summary>渲染特性最后一次推参数的帧号（PsxPostFeature 设置）。</summary>
        public static int FeatureFrame = -100;

        /// <summary>渲染特性最近两帧内推过参数（说明 URP Renderer 里加了 Psx Post Feature）。</summary>
        public static bool FeatureActive => Time.frameCount - FeatureFrame <= 2;

        /// <summary>把全部参数推成着色器全局值。</summary>
        public void Push()
        {
            bool on = enabled && !RuntimeOff;
            Shader.SetGlobalFloat(EnabledId, on ? 1f : 0f);

            Shader.SetGlobalVector(SnapResolutionId, new Vector4(Mathf.Max(0, snapResolution.x), Mathf.Max(1, snapResolution.y), 0f, 0f));
            Shader.SetGlobalFloat(UseScreenResolutionId, useScreenResolution ? 1f : 0f);
            Shader.SetGlobalFloat(SnapStrengthId, Mathf.Clamp01(snapStrength));
            Shader.SetGlobalFloat(JitterSpeedId, Mathf.Max(0f, jitterSpeed));
            Shader.SetGlobalFloat(JitterPixelsId, Mathf.Clamp(jitterPixels, 0f, 2f));

            Shader.SetGlobalFloat(DepthStepsId, Mathf.Max(1f, depthSteps));
            Shader.SetGlobalFloat(DepthStrengthId, Mathf.Clamp01(depthStrength));
            Shader.SetGlobalFloat(DepthNoiseId, Mathf.Clamp(depthNoise, 0f, 0.01f));

            Shader.SetGlobalFloat(UvPrecisionId, Mathf.Max(1f, uvPrecision));
            Shader.SetGlobalFloat(UvSnapStrengthId, Mathf.Clamp01(uvSnapStrength));
            Shader.SetGlobalFloat(UvWarpStrengthId, Mathf.Clamp01(uvWarpStrength));
            Shader.SetGlobalFloat(AffineSwimId, Mathf.Clamp01(affineSwim));
            Shader.SetGlobalFloat(AffineId, affineUvInterpolation ? Mathf.Clamp01(affineStrength) : 0f);
            Shader.SetGlobalFloat(MipBiasId, Mathf.Clamp(mipBias, -4f, 4f));

            Shader.SetGlobalFloat(VertexLightingId, vertexLighting ? 1f : 0f);
            Shader.SetGlobalFloat(LightStepsId, Mathf.Clamp(lightSteps, 1f, 16f));
            Shader.SetGlobalFloat(AddLightStepsId, Mathf.Clamp(additionalLightSteps, 0f, 16f));

            Shader.SetGlobalFloat(ColorBitsId, Mathf.Clamp(colorBits, 1f, 8f));
            Shader.SetGlobalFloat(DitherStrengthId, Mathf.Clamp01(ditherStrength));
        }
    }
}
