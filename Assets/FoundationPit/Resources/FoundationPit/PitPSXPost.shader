// 基坑（FoundationPit）的 PSX 后处理：画面按低分辨率取点（像素化）+ 在 sRGB 空间做颜色量化 + 4×4 Bayer 抖色。
// 算法同原插件的 PSXDownscaleDither，区别：量化在 sRGB 空间做（插件在线性空间，暗处色阶很重）；抖色可选按低分辨率像素还是屏幕像素（插件是屏幕像素）。
// 由 FoundationPit.Render.PsxPostFeature（URP 渲染特性，RenderGraph）调用；用 Blitter 的约定（_BlitTexture、Blit.hlsl 的 Vert）。
Shader "Hidden/FoundationPit/PSX Post"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZTest Always
        ZWrite Off
        Cull Off

        Pass
        {
            Name "PSXPost"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float4 _PsxRes;      // xy = 低分辨率的宽高，zw = 屏幕宽高
            float _PsxColorBits; // 每通道位数（1..8）
            float _PsxDither;    // 抖色强度（0..1）
            float _PsxDitherLowRes; // 1 = 抖色图案按低分辨率像素，0 = 按屏幕像素

            static const float Bayer[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 res = max(_PsxRes.xy, float2(1.0, 1.0));
                float2 cell = floor(input.texcoord * res);
                float2 uv = (cell + 0.5) / res;
                half4 c = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv);

                float2 ditherPixel = _PsxDitherLowRes > 0.5 ? cell : floor(input.texcoord * max(_PsxRes.zw, float2(1.0, 1.0)));
                uint2 p = (uint2)ditherPixel % 4;
                float d = (Bayer[p.y * 4 + p.x] / 16.0 - 0.5) * _PsxDither;
                float levels = exp2(clamp(_PsxColorBits, 1.0, 8.0)) - 1.0;
                float3 s = LinearToSRGB(saturate(c.rgb));
                s = saturate(floor(s * levels + d + 0.5) / levels);
                c.rgb = SRGBToLinear(s);
                return c;
            }
            ENDHLSL
        }
    }
}
