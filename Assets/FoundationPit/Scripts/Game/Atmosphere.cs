using System.Collections.Generic;
using FoundationPit.Sim;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// 环境的画面和危险：
    ///  - 毒气"湖"：坑里一层层半透明的黄绿色雾面，高度跟着潮汐走；相机进了毒气，雾变成浑浊的黄绿色；
    ///  - 落冰：早上回暖时从 55 m 的冰挂往下掉，砸到平台（冲击 + 砸坏格子里的货）或者人；冰挂夜里长、早上变短；
    ///  - 风层：每个风巷口（WorldLayout.Vents）一团横着喷的雾，越暖越强（平台的横向晃动在 HoistSway 里算，倾斜扰动在 Hoist 里）；
    ///  - 天气：永久雪天，暴风雪阵风；雪花跟着相机，飘进坑口；雾和环境光随深度变暗；
    ///  - 环境声：风（地表）和低沉的嗡鸣（地下）。
    /// </summary>
    public sealed class Atmosphere
    {
        readonly PitEnvironment env;
        readonly Hoist hoist;
        readonly PlatformCargo cargo;
        readonly HoistView hoistView;
        readonly AudioBank audio;
        readonly WorldBuilder world;
        readonly Transform root;
        readonly List<Transform> gasLayers = new List<Transform>();
        readonly List<Material> gasMats = new List<Material>();
        readonly ParticleSystem snow;
        readonly List<ParticleSystem> drafts = new List<ParticleSystem>(); // 每个风巷口一团横着喷的雾
        readonly Light sun;
        readonly List<IceChunk> ice = new List<IceChunk>();
        float iceTimer;
        public bool CameraInGas { get; private set; }
        public float GasY => -env.GasDepth;
        public float LastIceHitPlayer;
        Mesh iceMesh;
        Material iceMat;

        sealed class IceChunk
        {
            public Transform T;
            public float V;
            public bool HitChecked;
        }

        public Atmosphere(Transform parent, PitEnvironment env, Hoist hoist, PlatformCargo cargo, HoistView hoistView, AudioBank audio, WorldBuilder world)
        {
            this.env = env;
            this.hoist = hoist;
            this.cargo = cargo;
            this.hoistView = hoistView;
            this.audio = audio;
            this.world = world;
            root = new GameObject("Atmosphere").transform;
            root.SetParent(parent, false);

            // 毒气：一张圆盘 + 往上几层越来越淡的雾面
            var tex = GasTexture();
            float[] off = { 0f, 0.7f, 1.6f, 2.8f, 4.2f };
            float[] alpha = { 0.85f, 0.5f, 0.32f, 0.2f, 0.11f };
            for (int i = 0; i < off.Length; i++)
            {
                var m = Mats.Transparent(new Color(0.55f, 0.62f, 0.2f, alpha[i]), tex);
                m.SetTextureScale("_BaseMap", new Vector2(6f, 6f));
                var go = MeshKit.Make("GasLayer" + i, Disc(WorldLayout.PitRadius + 1.5f, 40), m, root, Vector3.zero, Quaternion.identity);
                go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                go.transform.localPosition = new Vector3(0f, off[i], 0f);
                gasLayers.Add(go.transform);
                gasMats.Add(m);
            }

            snow = MakeParticles("Snow", new Color(0.95f, 0.96f, 1f, 0.9f), 0.04f, 1500);
            var shape = snow.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(44f, 1f, 44f);
            var main = snow.main;
            main.startLifetime = 7f;
            main.startSpeed = 0f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var vel = snow.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(1f, 3f);
            vel.y = new ParticleSystem.MinMaxCurve(-3f, -1.8f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.5f, 0.8f);
            var noise = snow.noise;
            noise.enabled = true;
            noise.strength = 0.8f;
            noise.frequency = 0.4f;

            foreach (var vent in WorldLayout.Vents)
            {
                var draft = MakeParticles("VentMist", new Color(0.75f, 0.78f, 0.8f, 0.25f), 0.9f, 260);
                var ds = draft.shape;
                ds.shapeType = ParticleSystemShapeType.Box;
                ds.scale = new Vector3(2f, 2.2f, 0.6f);
                draft.transform.position = new Vector3(vent.X, -vent.Depth, WorldLayout.NorthWallZ - 0.6f);
                var dm = draft.main;
                dm.startLifetime = 5f;
                dm.startSpeed = 0f;
                dm.simulationSpace = ParticleSystemSimulationSpace.World;
                // 从巷口斜着吹向提升线、背离坑壁
                var dir = new Vector3(WorldLayout.HoistX - vent.X, 0f, WorldLayout.HoistZ - WorldLayout.NorthWallZ).normalized;
                var dv = draft.velocityOverLifetime;
                dv.enabled = true;
                dv.space = ParticleSystemSimulationSpace.World;
                dv.x = new ParticleSystem.MinMaxCurve(dir.x * 2.5f - 0.4f, dir.x * 4.5f + 0.4f);
                dv.y = new ParticleSystem.MinMaxCurve(-0.2f, 0.4f);
                dv.z = new ParticleSystem.MinMaxCurve(dir.z * 2.5f - 0.4f, dir.z * 4.5f + 0.4f);
                var dsz = draft.sizeOverLifetime;
                dsz.enabled = true;
                dsz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.5f, 1f, 2.5f));
                drafts.Add(draft);
            }

            var sunGo = new GameObject("Sun");
            sunGo.transform.SetParent(root, false);
            sunGo.transform.rotation = Quaternion.Euler(38f, -30f, 0f);
            sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(0.78f, 0.84f, 0.95f);
            sun.shadows = LightShadows.None;

            iceMesh = MeshKit.Box(new Vector3(0.3f, 0.45f, 0.25f));
            iceMat = Mats.Textured("tex_ice", new Color(0.78f, 0.86f, 0.95f));

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        }

        static ParticleSystem MakeParticles(string name, Color c, float size, int max)
        {
            var go = new GameObject(name);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.startColor = c;
            main.startSize = size;
            main.maxParticles = max;
            main.playOnAwake = true;
            var r = go.GetComponent<ParticleSystemRenderer>();
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Sprites/Default");
            var m = new Material(sh) { name = name };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
            if (m.HasProperty("_Surface"))
            {
                m.SetFloat("_Surface", 1f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
                m.renderQueue = 3000;
            }
            m.SetTexture("_BaseMap", Soft());
            m.mainTexture = Soft();
            r.sharedMaterial = m;
            ps.Play();
            return ps;
        }

        static Texture2D soft;

        /// <summary>粒子用的圆点（中间实、边上淡）。</summary>
        static Texture2D Soft()
        {
            if (soft != null) return soft;
            const int N = 16;
            soft = new Texture2D(N, N, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "soft" };
            var px = new Color[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(N / 2f, N / 2f)) / (N / 2f);
                    px[x + y * N] = new Color(1f, 1f, 1f, Mathf.Clamp01(1f - d * d));
                }
            soft.SetPixels(px);
            soft.Apply();
            return soft;
        }

        static Mesh Disc(float radius, int segs)
        {
            var v = new List<Vector3> { Vector3.zero };
            var uv = new List<Vector2> { new Vector2(0.5f, 0.5f) };
            var t = new List<int>();
            for (int i = 0; i <= segs; i++)
            {
                float a = i / (float)segs * Mathf.PI * 2f;
                v.Add(new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius);
                uv.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 0.5f + Vector2.one * 0.5f);
            }
            for (int i = 1; i <= segs; i++) { t.Add(0); t.Add(i); t.Add(i + 1); } // 正面朝上
            var m = new Mesh { name = "disc" };
            m.SetVertices(v);
            m.SetUVs(0, uv);
            m.SetTriangles(t, 0);
            m.RecalculateNormals();
            return m;
        }

        static Texture2D GasTexture()
        {
            const int N = 64;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "gas" };
            var px = new Color[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float n = Noise.Fbm2(x / 9f, y / 9f, 77, 4);
                    float a = Mathf.Clamp01(0.45f + (n - 0.5f) * 1.6f);
                    px[x + y * N] = new Color(0.85f + n * 0.15f, 0.9f, 0.55f + n * 0.2f, a);
                }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        public void Update(float dt, float time, Camera cam, PlayerRig player, Vitals vitals)
        {
            float gasY = GasY;
            // 毒气层：表面高度 + 慢慢翻滚
            for (int i = 0; i < gasLayers.Count; i++)
            {
                gasLayers[i].position = new Vector3(0f, gasY + i * (i < 2 ? 0.7f : 1.1f) - 0.2f + Mathf.Sin(time * 0.3f + i) * 0.15f, 0f);
                gasMats[i].SetTextureOffset("_BaseMap", new Vector2(time * 0.004f * (i + 1), time * 0.003f * (2 - i)));
            }

            var camPos = cam.transform.position;
            CameraInGas = camPos.y < gasY;
            float depth = -camPos.y;
            float hour = env.Hour;
            float daylight = Mathf.Clamp01(Mathf.Sin(Mathf.PI * (hour - 6f) / 12f));
            float blizzard = env.Blizzard(time);
            float surface = Mathf.Clamp01(1f - depth / 8f);           // 1 = 地表，0 = 坑里 8 m 以下
            float under = Mathf.Clamp01(depth / 30f);

            var dayFog = new Color(0.6f, 0.63f, 0.68f);
            var nightFog = new Color(0.12f, 0.14f, 0.18f);
            var surfaceFog = Color.Lerp(nightFog, dayFog, daylight);
            // 2026-12-02：坑口 60 m 宽，天光照得下去，冰雪还反光 —— 不再一下坑就压黑，只随深度慢慢暗、偏冷
            float deep = Mathf.Clamp01(depth / WorldLayout.PitDepth);
            var pitFog = Color.Lerp(surfaceFog * new Color(0.9f, 0.93f, 1f), surfaceFog * new Color(0.42f, 0.45f, 0.52f), deep);
            var fog = Color.Lerp(pitFog, surfaceFog, surface);
            float density = Mathf.Lerp(0.016f, 0.012f + 0.045f * blizzard, surface);
            if (CameraInGas)
            {
                float k = Mathf.Clamp01((gasY - camPos.y) / 3f);
                fog = Color.Lerp(fog, new Color(0.32f, 0.36f, 0.1f), 0.6f + 0.4f * k);
                density = Mathf.Lerp(density, 0.16f, 0.5f + 0.5f * k);
            }
            RenderSettings.fogColor = fog;
            RenderSettings.fogDensity = density;
            cam.backgroundColor = fog;
            var amb = Color.Lerp(new Color(0.18f, 0.2f, 0.24f), new Color(0.5f, 0.53f, 0.58f), daylight);
            RenderSettings.ambientLight = amb * Mathf.Lerp(1f, 0.42f, deep) * (CameraInGas ? 0.8f : 1f);
            sun.intensity = (0.12f + 0.5f * daylight) * (1f - 0.4f * blizzard);

            // 雪：跟着相机，地表才下；坑里越往下越少
            snow.transform.position = camPos + Vector3.up * 12f;
            var em = snow.emission;
            em.rateOverTime = (camPos.y > -40f ? Mathf.Lerp(80f, 900f, blizzard) * Mathf.Clamp01(1f + camPos.y / 40f) : 0f);
            var vel = snow.velocityOverLifetime;
            vel.x = new ParticleSystem.MinMaxCurve(1f + blizzard * 4f, 2f + blizzard * 7f);

            // 风巷口的雾
            foreach (var d in drafts)
            {
                var dem = d.emission;
                dem.rateOverTime = env.DraftStrength * 40f;
            }

            // 环境声
            audio.Wind.volume = Mathf.Lerp(0.05f, 0.25f + 0.5f * blizzard, surface) + env.DraftAt(depth) * 0.35f;
            audio.Wind.pitch = 0.8f + blizzard * 0.4f;
            audio.Drone.volume = under * 0.35f;

            UpdateIce(dt, player, vitals);
        }

        void UpdateIce(float dt, PlayerRig player, Vitals vitals)
        {
            // 冰挂：夜里长（20 点以后）、早上掉
            float h = env.Hour;
            float grow = h >= 20f ? (h - 20f) / 10f : (h < 6f ? (h + 4f) / 10f : Mathf.Max(0f, 1f - (h - 6f) / 4.5f));
            if (world.Icicles != null) world.Icicles.localScale = new Vector3(1f, Mathf.Lerp(0.25f, 1f, Mathf.Clamp01(grow)), 1f);

            float rate = env.IceFall * 0.6f;
            iceTimer -= dt;
            if (rate > 0f && iceTimer <= 0f)
            {
                iceTimer = Random.Range(0.4f, 1.6f) / rate;
                var go = new GameObject("IceChunk");
                go.transform.SetParent(root, false);
                go.transform.position = new Vector3(WorldLayout.IceSourceX + Random.Range(-2.4f, 2.4f), -WorldLayout.IceSourceDepth - 0.5f, Random.Range(WorldLayout.HoistZ - 1.6f, WorldLayout.NorthWallZ - 0.3f));
                go.transform.rotation = Random.rotation;
                go.AddComponent<MeshFilter>().sharedMesh = iceMesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = iceMat;
                float s = Random.Range(0.5f, 1.3f);
                go.transform.localScale = Vector3.one * s;
                ice.Add(new IceChunk { T = go.transform });
                audio.Play("ice", go.transform.position, 0.5f, 1.3f);
            }

            for (int i = ice.Count - 1; i >= 0; i--)
            {
                var c = ice[i];
                float prevY = c.T.position.y;
                c.V += 9.81f * dt;
                c.T.position += Vector3.down * c.V * dt;
                c.T.Rotate(200f * dt, 90f * dt, 0f);
                float y = c.T.position.y;
                // 砸到平台？
                float deckTop = -hoist.Depth + 1.2f;
                if (!c.HitChecked && prevY >= deckTop && y < deckTop)
                {
                    c.HitChecked = true;
                    var local = hoistView.Platform.InverseTransformPoint(c.T.position);
                    if (Mathf.Abs(local.x) < WorldLayout.PlatformHalf && Mathf.Abs(local.z) < WorldLayout.PlatformHalf)
                    {
                        float energy = Mathf.Clamp01(c.V / 25f) * c.T.localScale.x;
                        hoist.Impact(energy, local.x, local.z);
                        if (PlatformCargo.LocalToCell(local.x, local.z, out int ci, out int cj)) cargo.HitCell(ci, cj, energy);
                        audio.Play("ice", c.T.position, 1f, 0.8f);
                        audio.Play("thud", c.T.position, 0.6f, 1.2f);
                        Kill(i);
                        continue;
                    }
                }
                // 砸到人？
                var pp = player.transform.position;
                if (Vector2.Distance(new Vector2(pp.x, pp.z), new Vector2(c.T.position.x, c.T.position.z)) < 0.45f && y < pp.y + 1.9f && y > pp.y)
                {
                    vitals.Hit(0.22f * c.T.localScale.x);
                    LastIceHitPlayer = Time.time;
                    audio.Play("ice", c.T.position, 1f, 0.7f);
                    Kill(i);
                    continue;
                }
                if (y < -WorldLayout.PitDepth || y < GasY - 2f) Kill(i);
            }
        }

        void Kill(int i)
        {
            Object.Destroy(ice[i].T.gameObject);
            ice.RemoveAt(i);
        }
    }
}
