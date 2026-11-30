using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FoundationPit.Render
{
    /// <summary>
    /// PSX 的全部参数都在这一个面板上：
    ///   Post（降分辨率 + 颜色量化 + 抖色）= 原插件的 PSXDownscaleDitherFeature；
    ///   Surface（顶点吸附、深度量化、贴图、光照、表面量化）= 原插件挂在相机上的 PSXRetroGlobals。
    /// 用法：在 URP 的 Universal Renderer Data 里 Add Renderer Feature → Psx Post Feature（着色器自动从 Resources 加载）。
    /// 和插件一样编辑器里也生效（Scene / Game 视图直接能看），运行中改参数马上生效。游戏里 F4 临时关掉。
    /// 后处理走 RenderGraph（插件自带的特性在 Unity 6.3 上不执行，所以另写）。
    /// </summary>
    public sealed class PsxPostFeature : ScriptableRendererFeature
    {
        [System.Serializable]
        public sealed class PostSettings
        {
            [Tooltip("Pixelate + quantize the whole screen.")]
            public bool enabled = true;
            [Tooltip("Low-res screen size. X = 0 means: width follows the screen aspect (square pixels). Plugin: 320 x 240")]
            public Vector2Int targetResolution = new Vector2Int(0, 480);
            [Tooltip("Skip the pixelation, keep only colour quantize + dither. Plugin: off")]
            public bool useScreenResolution;
            [Range(1f, 8f), Tooltip("Bits per channel (8 = off). Done in sRGB so dark areas band less. Plugin: 5")]
            public float colorBits = 6f;
            [Range(0f, 1f), Tooltip("Plugin: 0.8")]
            public float ditherStrength = 0.5f;
            [Tooltip("On: dither pattern uses the low-res pixels (chunky). Off: real screen pixels (fine, like the plugin).")]
            public bool ditherInLowResPixels = true;
            [Tooltip("Also apply in the editor Scene view.")]
            public bool applyInSceneView;
            [Tooltip("Plugin: After Rendering Transparents")]
            public RenderPassEvent renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
        }

        public PostSettings post = new PostSettings();

        [Tooltip("Vertex snap, depth quantization, UV / texture, lighting and per-surface colour (the plugin's PSXRetroGlobals).")]
        public PsxSettings surface = new PsxSettings();

        Material material;
        PsxPass pass;

        public override void Create()
        {
            var shader = Resources.Load<Shader>("FoundationPit/PitPSXPost");
            if (shader == null) shader = Shader.Find("Hidden/FoundationPit/PSX Post");
            if (shader == null || !shader.isSupported)
            {
                pass = null;
                return;
            }
            if (material == null) material = CoreUtils.CreateEngineMaterial(shader);
            pass = new PsxPass(material);
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            // 表面参数每帧推一次（不管后处理开没开）
            if (surface != null)
            {
                surface.Push();
                PsxSettings.FeatureFrame = Time.frameCount;
            }

            if (pass == null || material == null || post == null || !post.enabled) return;
            if (PsxSettings.RuntimeOff) return;
            var cam = renderingData.cameraData;
            if (cam.isPreviewCamera || cam.cameraType == CameraType.Reflection || cam.renderType == CameraRenderType.Overlay) return;
            if (cam.cameraType == CameraType.SceneView && !post.applyInSceneView) return;
            pass.renderPassEvent = post.renderPassEvent;
            pass.settings = post;
            renderer.EnqueuePass(pass);
        }

        protected override void Dispose(bool disposing)
        {
            CoreUtils.Destroy(material);
            material = null;
        }

        sealed class PsxPass : ScriptableRenderPass
        {
            static readonly int ResId = Shader.PropertyToID("_PsxRes");
            static readonly int BitsId = Shader.PropertyToID("_PsxColorBits");
            static readonly int DitherId = Shader.PropertyToID("_PsxDither");
            static readonly int DitherLowResId = Shader.PropertyToID("_PsxDitherLowRes");

            readonly Material material;
            public PostSettings settings;

            sealed class PassData
            {
                public TextureHandle source;
                public Material material;
            }

            public PsxPass(Material material)
            {
                this.material = material;
                requiresIntermediateTexture = true;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                if (settings == null) return;
                var resources = frameData.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer) return;
                var source = resources.activeColorTexture;
                if (!source.IsValid()) return;

                var desc = renderGraph.GetTextureDesc(source);
                int w, h;
                if (settings.useScreenResolution || settings.targetResolution.y <= 0)
                {
                    w = desc.width;
                    h = desc.height;
                }
                else
                {
                    h = Mathf.Clamp(settings.targetResolution.y, 1, desc.height);
                    w = settings.targetResolution.x > 0
                        ? Mathf.Clamp(settings.targetResolution.x, 1, desc.width)
                        : Mathf.Max(1, Mathf.RoundToInt(h * desc.width / (float)Mathf.Max(1, desc.height)));
                }
                float bits = Mathf.Clamp(settings.colorBits, 1f, 8f);
                float dither = Mathf.Clamp01(settings.ditherStrength);
                // 什么都不用做就不加这一步
                if (w >= desc.width && h >= desc.height && bits >= 8f && dither <= 0f) return;

                material.SetVector(ResId, new Vector4(w, h, desc.width, desc.height));
                material.SetFloat(BitsId, bits);
                material.SetFloat(DitherId, dither);
                material.SetFloat(DitherLowResId, settings.ditherInLowResPixels ? 1f : 0f);

                desc.name = "_PitPSXPost";
                desc.clearBuffer = false;
                desc.depthBufferBits = 0;
                var destination = renderGraph.CreateTexture(desc);

                using (var builder = renderGraph.AddRasterRenderPass<PassData>("FoundationPit PSX Post", out var data))
                {
                    data.source = source;
                    data.material = material;
                    builder.UseTexture(source, AccessFlags.Read);
                    builder.SetRenderAttachment(destination, 0, AccessFlags.Write);
                    builder.SetRenderFunc((PassData d, RasterGraphContext ctx) =>
                        Blitter.BlitTexture(ctx.cmd, d.source, new Vector4(1f, 1f, 0f, 0f), d.material, 0));
                }

                resources.cameraColor = destination;
            }
        }
    }
}
