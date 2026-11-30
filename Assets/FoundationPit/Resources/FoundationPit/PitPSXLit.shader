// 基坑（FoundationPit）的 PSX 风格光照着色器（URP，Unity 6）。
// 参数和功能对应用户原来的 PSX 插件（FX/PSX Retro Surface + PSXRetroGlobals）：屏幕空间顶点吸附（+ 抖动）、深度量化、
// 贴图坐标量化 / 每格扭曲 / 游动、仿射贴图、mip 偏移、逐顶点主光、光照分阶、表面颜色量化 + Bayer 抖色；材质上有局部倍率。
// 和插件的区别：插件里不起作用的顶点抖动、深度量化这里真的能用；仿射可以按比例混合；支持点光 / 聚光（可单独分阶）；
// 颜色量化在 sRGB 空间做（插件在线性空间，暗处色阶很重）；没有高光（用户要求，代码已删）；没有法线贴图（我们的材质都没有）。
// 全局参数 _PSX_* 由 FoundationPit.Render.PsxSettings 推送（URP Renderer 的 Psx Post Feature 面板；没加特性时 PsxGlobals 用默认值），F4 开关。
// 支持点光 / 聚光（Forward、Forward+）、裁切、半透明、自发光、阴影和深度 pass；
// 深度类 pass 用和主 pass 一样的顶点处理，开了深度预渲染也不会对不上。
// 放在 Resources 里，打包时一定会带上；SceneSpawner 用 Resources.Load 加载。
Shader "FoundationPit/PSX Lit"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color", Color) = (1, 1, 1, 1)
        _Cutoff("Alpha Cutoff", Range(0, 1)) = 0.5
        [HDR] _EmissionColor("Emission", Color) = (0, 0, 0, 1)
        _EmissionMap("Emission Map", 2D) = "white" {}
        [Header(Local Multipliers)]
        _LocalSnap("Local Snap Strength", Range(0, 1)) = 1
        _LocalUvSnap("Local UV Snap Strength", Range(0, 1)) = 1
        _LocalDepth("Local Depth Strength", Range(0, 1)) = 1
        [HideInInspector] _SrcBlend("Src Blend", Float) = 1
        [HideInInspector] _DstBlend("Dst Blend", Float) = 0
        [HideInInspector] _ZWrite("ZWrite", Float) = 1
        [HideInInspector] _Cull("Cull", Float) = 2
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            float4 _BaseMap_TexelSize;
            half4 _BaseColor;
            half _Cutoff;
            half4 _EmissionColor;
            half _LocalSnap;
            half _LocalUvSnap;
            half _LocalDepth;
        CBUFFER_END

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);
        TEXTURE2D(_EmissionMap);

        // 全局参数（名字同插件的 PSXRetroGlobals；_PSX_Affine、_PSX_AdditionalLightSteps 是我们加的）
        float _PSX_Enabled;
        float4 _PSX_SnapResolution;   // x = 0：宽度按屏幕比例
        float _PSX_UseScreenResolution;
        float _PSX_SnapStrength;
        float _PSX_JitterSpeed;
        float _PSX_JitterPixels;
        float _PSX_DepthSteps;
        float _PSX_DepthStrength;
        float _PSX_DepthNoise;
        float _PSX_UvPrecision;
        float _PSX_UvSnapStrength;
        float _PSX_UvWarpStrength;
        float _PSX_AffineSwim;
        float _PSX_Affine;            // 0 = 透视校正，1 = 全仿射
        float _PSX_MipBias;
        float _PSX_VertexLighting;
        float _PSX_LightSteps;
        float _PSX_AdditionalLightSteps; // 0 = 点光 / 聚光不分阶
        float _PSX_ColorBits;
        float _PSX_DitherStrength;

        // noperspective 只有这些图形 API 支持（同插件的判断）；其他平台退回透视校正
        #if defined(SHADER_API_D3D11) || defined(SHADER_API_GLCORE) || defined(SHADER_API_METAL) || defined(SHADER_API_VULKAN)
            #define PSX_NOPERSP noperspective
        #else
            #define PSX_NOPERSP
        #endif

        float Hash12(float2 p)
        {
            return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453123);
        }

        float Bayer4(float2 pixel)
        {
            static const float m[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
            uint2 q = (uint2)floor(pixel) % 4;
            return m[q.y * 4 + q.x] / 16.0 - 0.5;
        }

        // 和 PSX 插件一样：每通道 bits 位，加 Bayer 抖动后取整
        half3 QuantizeRgb(half3 rgb, float bits, float dither)
        {
            float levels = exp2(clamp(bits, 1.0, 8.0)) - 1.0;
            return saturate(floor(saturate(rgb) * levels + dither + 0.5) / levels);
        }

        // 颜色量化放在 sRGB 空间做（线性空间的话暗处台阶太粗）
        half3 QuantizeColor(half3 linearRgb, float bits, float dither)
        {
        #if defined(UNITY_COLORSPACE_GAMMA)
            return QuantizeRgb(linearRgb, bits, dither);
        #else
            return SRGBToLinear(QuantizeRgb(LinearToSRGB(saturate(linearRgb)), bits, dither));
        #endif
        }

        half3 Quantize(half3 v, half steps)
        {
            steps = max(steps, 1.0);
            return floor(v * steps + 0.5) / steps;
        }

        // 屏幕空间顶点吸附：裁剪坐标按低分辨率网格取整，可带每 1/JitterSpeed 秒换一次的抖动
        float4 PsxSnap(float4 positionCS)
        {
            float k = saturate(step(0.5, _PSX_Enabled) * _PSX_SnapStrength * _LocalSnap);
            if (k <= 0.0) return positionCS;
            float2 res;
            if (_PSX_UseScreenResolution > 0.5)
            {
                res = _ScreenParams.xy;
            }
            else
            {
                float h = max(_PSX_SnapResolution.y, 1.0);
                res = float2(_PSX_SnapResolution.x > 0.5 ? _PSX_SnapResolution.x : h * _ScreenParams.x / max(_ScreenParams.y, 1.0), h);
            }
            float w = max(abs(positionCS.w), 1e-5);
            float2 ndc = positionCS.xy / w;
            float2 jitter = 0.0;
            if (_PSX_JitterPixels > 0.0 && _PSX_JitterSpeed > 0.0)
            {
                float t = floor(_Time.y * _PSX_JitterSpeed);
                jitter = (frac(sin(float2(t * 12.9898, t * 78.233)) * 43758.5453) - 0.5) * (_PSX_JitterPixels * 2.0) / res;
            }
            float2 pixelStep = 2.0 / res;
            float2 grid = floor((ndc + jitter) / pixelStep + 0.5) * pixelStep;
            positionCS.xy = lerp(ndc, grid, k) * w;
            return positionCS;
        }

        // 顶点：（可选）深度量化 → 投影 → 屏幕吸附。所有画到相机的 pass 都用它，保证互相对得上。
        float4 PsxClip(float3 positionOS, float3 positionWS)
        {
            float ds = saturate(_PSX_DepthStrength * _LocalDepth) * step(0.5, _PSX_Enabled);
            if (ds <= 0.0) return PsxSnap(TransformWorldToHClip(positionWS));
            // 同插件：视空间深度按 0..远裁剪面 分 DepthSteps 段取整，再加一点按顶点的噪声；不让顶点跑到近裁剪面前面
            float3 positionVS = TransformWorldToView(positionWS);
            float far = max(_ProjectionParams.z, 0.001);
            float steps = max(_PSX_DepthSteps, 1.0);
            float quantZ = -(floor(saturate(-positionVS.z / far) * steps + 0.5) / steps) * far;
            quantZ += (Hash12(positionOS.xy * 17.13) - 0.5) * _PSX_DepthNoise;
            quantZ = min(quantZ, -_ProjectionParams.y * 1.01);
            positionVS.z = lerp(positionVS.z, quantZ, ds);
            return PsxSnap(TransformWViewToHClip(positionVS));
        }

        // 同插件的贴图坐标处理：按贴图大小换算的量化 → 每格固定随机偏移（扭曲）→ 随距离变化的"游动"
        // 和插件的区别：精度按宽、高分别换算（插件两个方向都按长边，长条贴图如鱼 128×56 竖向几乎不量化）
        float2 PsxUv(float2 uv, float clipW)
        {
            float en = step(0.5, _PSX_Enabled);
            float2 texSize = max(_BaseMap_TexelSize.zw, float2(1.0, 1.0));
            float2 prec = max(_PSX_UvPrecision * texSize / 256.0, float2(1.0, 1.0));
            uv = lerp(uv, floor(uv * prec + 0.5) / prec, saturate(_PSX_UvSnapStrength) * saturate(_LocalUvSnap) * en);
            float2 cell = floor(uv * prec + 0.5);
            uv += (float2(Hash12(cell), Hash12(cell + 19.31)) - 0.5) * (saturate(_PSX_UvWarpStrength) * en / prec);
            uv += (Hash12(float2(clipW, uv.x) * 3.1) - 0.5) * (saturate(_PSX_AffineSwim) * en / prec);
            return uv;
        }

        // 主光的 N·L 分阶（同插件）
        half StepNdl(half ndl)
        {
            return lerp(ndl, floor(ndl * max(_PSX_LightSteps, 1.0) + 0.5) / max(_PSX_LightSteps, 1.0), step(0.5, _PSX_Enabled));
        }
        ENDHLSL

        // ───────────────────────── 主 pass ─────────────────────────
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma shader_feature_local _SURFACE_TYPE_TRANSPARENT
            #pragma shader_feature_local _EMISSION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float clipW : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                half3 normalWS : TEXCOORD3;
                half fogFactor : TEXCOORD4;
                PSX_NOPERSP float2 uvAffine : TEXCOORD5;
                half3 vtxLight : TEXCOORD6;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float4 positionCS = PsxClip(input.positionOS.xyz, positionWS);
                o.positionCS = positionCS;
                o.positionWS = positionWS;
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                o.uvAffine = o.uv;
                o.clipW = positionCS.w;
                o.fogFactor = ComputeFogFactor(positionCS.z);

                // 同插件的逐顶点光照：主光 N·L 分阶 + 环境光，在顶点上算好再插值
                half3 n = normalize(o.normalWS);
                Light mainLight = GetMainLight();
                half ndl = StepNdl(saturate(dot(n, mainLight.direction)));
                o.vtxLight = mainLight.color * (mainLight.distanceAttenuation * ndl) + SampleSH(n);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float en = step(0.5, _PSX_Enabled);
                float2 uv = lerp(i.uv, i.uvAffine, saturate(_PSX_Affine) * en);
                uv = PsxUv(uv, i.clipW);
                half4 albedo = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, uv, en * _PSX_MipBias) * _BaseColor;
            #if defined(_ALPHATEST_ON)
                clip(albedo.a - _Cutoff);
            #endif

                half3 n = normalize(i.normalWS);
                Light mainLight = GetMainLight();

                // 主光 + 环境光：逐顶点（插件默认）或逐像素
                half3 mainLit;
                if (en * _PSX_VertexLighting > 0.5)
                {
                    mainLit = i.vtxLight;
                }
                else
                {
                    half ndl = StepNdl(saturate(dot(n, mainLight.direction)));
                    mainLit = mainLight.color * (mainLight.distanceAttenuation * ndl) + SampleSH(n);
                }

                // 点光 / 聚光，逐像素（Forward 和 Forward+ 都走 LIGHT_LOOP，它要用名叫 inputData 的变量）
                half3 addLit = 0;
                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalWS = n;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                uint lightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(lightCount)
                    Light l = GetAdditionalLight(lightIndex, i.positionWS);
                    addLit += l.color * (l.distanceAttenuation * l.shadowAttenuation * saturate(dot(n, l.direction)));
                LIGHT_LOOP_END
                if (en > 0.5 && _PSX_AdditionalLightSteps >= 1.0)
                    addLit = Quantize(addLit, _PSX_AdditionalLightSteps);

                half3 color = albedo.rgb * (mainLit + addLit);

            #if defined(_EMISSION)
                color += SAMPLE_TEXTURE2D(_EmissionMap, sampler_BaseMap, uv).rgb * _EmissionColor.rgb;
            #endif

                color = MixFog(color, i.fogFactor);
                // 同插件：每个表面自己做颜色量化 + Bayer 抖色（8 位且不抖色时跳过）
                if (en > 0.5 && (_PSX_ColorBits < 7.99 || _PSX_DitherStrength > 0.0))
                    color = QuantizeColor(color, _PSX_ColorBits, Bayer4(i.positionCS.xy) * saturate(_PSX_DitherStrength));
            #if defined(_SURFACE_TYPE_TRANSPARENT)
                return half4(color, albedo.a);
            #else
                return half4(color, 1.0);
            #endif
            }
            ENDHLSL
        }

        // ───────────────────────── 阴影 ─────────────────────────
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma shader_feature_local _ALPHATEST_ON

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings ShadowVert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
            #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 lightDir = normalize(_LightPosition - positionWS);
            #else
                float3 lightDir = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDir));
            #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                o.positionCS = positionCS;
                o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return o;
            }

            half4 ShadowFrag(Varyings i) : SV_Target
            {
            #if defined(_ALPHATEST_ON)
                clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a * _BaseColor.a - _Cutoff);
            #endif
                return 0;
            }
            ENDHLSL
        }

        // ───────────────────────── 深度（和主 pass 一样的顶点处理） ─────────────────────────
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ALPHATEST_ON

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings DepthVert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                o.positionCS = PsxClip(input.positionOS.xyz, TransformObjectToWorld(input.positionOS.xyz));
                o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return o;
            }

            half DepthFrag(Varyings i) : SV_Target
            {
            #if defined(_ALPHATEST_ON)
                clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a * _BaseColor.a - _Cutoff);
            #endif
                return i.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DNVert
            #pragma fragment DNFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma shader_feature_local _ALPHATEST_ON

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
            };

            Varyings DNVert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                o.positionCS = PsxClip(input.positionOS.xyz, TransformObjectToWorld(input.positionOS.xyz));
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return o;
            }

            half4 DNFrag(Varyings i) : SV_Target
            {
            #if defined(_ALPHATEST_ON)
                clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a * _BaseColor.a - _Cutoff);
            #endif
                float3 n = normalize(i.normalWS);
            #if defined(_GBUFFER_NORMALS_OCT)
                float2 oct = PackNormalOctQuadEncode(n);
                return half4(PackFloat2To888(saturate(oct * 0.5 + 0.5)), 0.0);
            #else
                return half4(n, 0.0);
            #endif
            }
            ENDHLSL
        }
    }

    // 不设 FallBack：退回 URP Lit 会带高光（用户不要），着色器出错时宁可显示粉色让问题暴露出来
    FallBack Off
}
