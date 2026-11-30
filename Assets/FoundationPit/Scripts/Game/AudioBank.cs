using System.Collections.Generic;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// 全部音效都是程序合成的（没有音频素材）：风、电机嗡鸣、铃、棘轮、卡槽、闸刀、跳闸蜂鸣、钢缆吱嘎、落冰、摩擦、钢缆断裂。
    /// 粗糙但够用，原型阶段换成录音很容易（按名字替换）。
    /// </summary>
    public sealed class AudioBank
    {
        const int Rate = 22050;
        readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        readonly List<AudioSource> pool = new List<AudioSource>();
        readonly Transform root;
        int next;

        public AudioSource Wind { get; private set; }
        public AudioSource Motor { get; private set; }
        public AudioSource Drone { get; private set; }
        public AudioSource Scrape { get; private set; }

        public AudioBank(Transform parent)
        {
            root = new GameObject("Audio").transform;
            root.SetParent(parent, false);
            var rng = new System.Random(7);
            clips["click"] = Make(0.05f, (t, i) => Env(t, 0.002f, 0.04f) * (Noise(rng) * 0.6f + Mathf.Sin(t * 2 * Mathf.PI * 2400) * 0.4f));
            clips["tick"] = Make(0.03f, (t, i) => Env(t, 0.001f, 0.025f) * Mathf.Sin(t * 2 * Mathf.PI * 3200) * 0.5f);
            clips["notch"] = Make(0.12f, (t, i) => Env(t, 0.002f, 0.1f) * (Noise(rng) * 0.5f + Mathf.Sin(t * 2 * Mathf.PI * 900) * 0.5f));
            clips["ratchet"] = Make(0.06f, (t, i) => Env(t, 0.001f, 0.05f) * (Noise(rng) * 0.7f + Mathf.Sin(t * 2 * Mathf.PI * 1800) * 0.3f));
            clips["clunk"] = Make(0.3f, (t, i) => Env(t, 0.003f, 0.25f) * (Mathf.Sin(t * 2 * Mathf.PI * 140) * 0.7f + Noise(rng) * 0.3f));
            clips["knife"] = Make(0.35f, (t, i) => Env(t, 0.002f, 0.3f) * (Mathf.Sin(t * 2 * Mathf.PI * 220) * 0.4f + Noise(rng) * 0.5f) + (t < 0.03f ? Noise(rng) * 0.8f : 0f));
            clips["bell"] = Make(2.2f, (t, i) => Env(t, 0.002f, 2.1f) * (Mathf.Sin(t * 2 * Mathf.PI * 880) * 0.5f + Mathf.Sin(t * 2 * Mathf.PI * 1312) * 0.25f + Mathf.Sin(t * 2 * Mathf.PI * 2210) * 0.12f));
            clips["trip"] = Make(0.9f, (t, i) => Env(t, 0.01f, 0.85f) * Mathf.Sign(Mathf.Sin(t * 2 * Mathf.PI * 180)) * 0.35f + (t < 0.05f ? Noise(rng) : 0f));
            clips["creak"] = Make(0.8f, (t, i) => Env(t, 0.1f, 0.6f) * Mathf.Sin(t * 2 * Mathf.PI * (180 + 60 * Mathf.Sin(t * 9f))) * (0.4f + 0.3f * Noise(rng)));
            clips["thud"] = Make(0.5f, (t, i) => Env(t, 0.002f, 0.45f) * (Mathf.Sin(t * 2 * Mathf.PI * 70) * 0.8f + Noise(rng) * 0.2f));
            clips["ice"] = Make(0.6f, (t, i) => Env(t, 0.001f, 0.5f) * (Noise(rng) * 0.7f + Mathf.Sin(t * 2 * Mathf.PI * 2600) * 0.3f * Mathf.Exp(-t * 12f)));
            clips["snap"] = Make(1.2f, (t, i) => Env(t, 0.001f, 1.1f) * (Noise(rng) * Mathf.Exp(-t * 6f) + Mathf.Sin(t * 2 * Mathf.PI * (400 - t * 300)) * 0.4f));
            clips["sell"] = Make(0.4f, (t, i) => Env(t, 0.002f, 0.35f) * (Mathf.Sin(t * 2 * Mathf.PI * 660) * 0.4f + (t > 0.12f ? Mathf.Sin(t * 2 * Mathf.PI * 990) * 0.4f : 0f)));
            clips["slide"] = Make(0.5f, (t, i) => Env(t, 0.02f, 0.4f) * Noise(rng) * 0.6f);
            clips["cough"] = Make(0.45f, (t, i) => Env(t, 0.01f, 0.4f) * Noise(rng) * (0.5f + 0.5f * Mathf.Sin(t * 2 * Mathf.PI * 9f)));
            clips["wind"] = MakeLoop(6f, BrownNoise(rng, 6f, 0.985f, 1.2f));
            clips["motor"] = MakeLoop(1f, (t, i) => Mathf.Sin(t * 2 * Mathf.PI * 50) * 0.35f + Mathf.Sin(t * 2 * Mathf.PI * 100) * 0.25f + Mathf.Sin(t * 2 * Mathf.PI * 150) * 0.12f + Noise(rng) * 0.05f);
            clips["drone"] = MakeLoop(8f, BrownNoise(rng, 8f, 0.996f, 2.5f));
            clips["scrape"] = MakeLoop(1f, (t, i) => Noise(rng) * 0.4f * (0.6f + 0.4f * Mathf.Sin(t * 2 * Mathf.PI * 7f)));

            for (int i = 0; i < 10; i++)
            {
                var src = new GameObject("Sfx" + i).AddComponent<AudioSource>();
                src.transform.SetParent(root, false);
                src.spatialBlend = 1f;
                src.minDistance = 1.5f;
                src.maxDistance = 60f;
                src.rolloffMode = AudioRolloffMode.Linear;
                src.playOnAwake = false;
                pool.Add(src);
            }
            Wind = Loop("wind", 0f, 0f);
            Drone = Loop("drone", 0f, 0f);
            Motor = Loop("motor", 0f, 1f);
            Scrape = Loop("scrape", 0f, 1f);
        }

        AudioSource Loop(string clip, float volume, float spatial)
        {
            var src = new GameObject(clip).AddComponent<AudioSource>();
            src.transform.SetParent(root, false);
            src.clip = clips[clip];
            src.loop = true;
            src.volume = volume;
            src.spatialBlend = spatial;
            src.minDistance = 2f;
            src.maxDistance = 40f;
            src.Play();
            return src;
        }

        public void Play(string name, Vector3 at, float volume = 1f, float pitch = 1f)
        {
            if (!clips.TryGetValue(name, out var clip)) return;
            var src = pool[next];
            next = (next + 1) % pool.Count;
            src.transform.position = at;
            src.pitch = pitch;
            src.PlayOneShot(clip, volume);
        }

        delegate float Gen(float t, int i);

        static float Env(float t, float attack, float decay) => t < attack ? t / attack : Mathf.Exp(-(t - attack) / Mathf.Max(0.001f, decay) * 3f);

        static float Noise(System.Random r) => (float)(r.NextDouble() * 2.0 - 1.0);

        static AudioClip Make(float seconds, Gen g)
        {
            int n = (int)(seconds * Rate);
            var data = new float[n];
            for (int i = 0; i < n; i++) data[i] = Mathf.Clamp(g(i / (float)Rate, i), -1f, 1f);
            var clip = AudioClip.Create("sfx", n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        static AudioClip MakeLoop(float seconds, Gen g)
        {
            int n = (int)(seconds * Rate);
            var data = new float[n];
            for (int i = 0; i < n; i++) data[i] = g(i / (float)Rate, i);
            // 首尾交叉淡化，循环不咔哒
            int fade = Rate / 10;
            for (int i = 0; i < fade; i++)
            {
                float k = i / (float)fade;
                data[i] = data[i] * k + data[n - fade + i] * (1f - k);
            }
            float max = 0.001f;
            foreach (var d in data) max = Mathf.Max(max, Mathf.Abs(d));
            for (int i = 0; i < n; i++) data[i] = data[i] / max * 0.8f;
            var clip = AudioClip.Create("loop", n - fade, 1, Rate, false);
            var trimmed = new float[n - fade];
            System.Array.Copy(data, 0, trimmed, 0, n - fade);
            clip.SetData(trimmed, 0);
            return clip;
        }

        static Gen BrownNoise(System.Random r, float seconds, float leak, float gain)
        {
            int n = (int)(seconds * Rate);
            var buf = new float[n];
            float v = 0f;
            for (int i = 0; i < n; i++)
            {
                v = v * leak + Noise(r) * 0.06f;
                buf[i] = v * gain;
            }
            return (t, i) => buf[Mathf.Clamp(i, 0, n - 1)] * (0.7f + 0.3f * Mathf.Sin(t * 0.7f));
        }
    }
}
