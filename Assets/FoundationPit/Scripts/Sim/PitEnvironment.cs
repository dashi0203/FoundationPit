using System;

namespace FoundationPit.Sim
{
    /// <summary>
    /// 时间和天气。一天里的温度是唯一的驱动变量：毒气潮汐、风层、落冰都跟着它走。
    ///   夜里冷：毒气被压到坑底，风层平静，渗水点结冰；
    ///   早上回暖：毒气往上涨，热空气上升让风层变强，冰挂往下掉。
    /// 现实 1 分钟 = 游戏 1 小时（一天 24 分钟）。
    /// </summary>
    public sealed class PitEnvironment
    {
        public const float RealSecondsPerHour = 60f;

        public int Day = 1;
        public float Hour = 21f;
        public float TimeScale = 1f; // 调试快进

        public void Advance(float dt)
        {
            Hour += dt * TimeScale / RealSecondsPerHour;
            while (Hour >= 24f)
            {
                Hour -= 24f;
                Day++;
            }
        }

        public void SkipHours(float h) => Advance(h * RealSecondsPerHour / Math.Max(0.0001f, TimeScale));

        /// <summary>地表气温（°C）：凌晨 3 点最低 −36，下午 3 点最高 −20。</summary>
        public float Temperature => TemperatureAt(Hour);

        public static float TemperatureAt(float hour) => -28f + 8f * (float)Math.Sin(2 * Math.PI * (hour - 9f) / 24f);

        /// <summary>毒气表面的深度：凌晨 2 点退到 140 m，下午 2 点涨到 70 m。</summary>
        public float GasDepth => GasDepthAt(Hour);

        public static float GasDepthAt(float hour)
        {
            float mid = (WorldLayout.GasHighDepth + WorldLayout.GasLowDepth) * 0.5f;
            float amp = (WorldLayout.GasLowDepth - WorldLayout.GasHighDepth) * 0.5f;
            return mid + amp * (float)Math.Cos(2 * Math.PI * (hour - 2f) / 24f);
        }

        /// <summary>风层强度 0..1：越暖越强。</summary>
        public float DraftStrength => Clamp01((Temperature + 32f) / 10f);

        /// <summary>在某个深度受到的风层扰动（层外为 0，层边缘渐变）。</summary>
        public float DraftAt(float depth)
        {
            float top = WorldLayout.DraftTopDepth, bottom = WorldLayout.DraftBottomDepth;
            float edge = 3f;
            float w = Clamp01((depth - (top - edge)) / edge) * Clamp01(((bottom + edge) - depth) / edge);
            return w * DraftStrength;
        }

        /// <summary>落冰强度 0..1：06:00–10:30 回暖时，8 点左右最多。</summary>
        public float IceFall => IceFallAt(Hour);

        public static float IceFallAt(float hour)
        {
            if (hour < 6f || hour > 10.5f) return 0f;
            return (float)Math.Sin(Math.PI * (hour - 6f) / 4.5f);
        }

        /// <summary>地表暴风雪强度 0..1（阵风）。</summary>
        public float Blizzard(float t)
        {
            float slow = Noise.Smooth1(t * 0.03f, 11);
            float gust = Noise.Smooth1(t * 0.25f, 29);
            return Clamp01(0.3f + 0.5f * slow + 0.35f * gust * gust);
        }

        /// <summary>收购车每 3 天来一次（第 2、5、8… 天），06:00 到 22:00。</summary>
        public bool TruckPresent => Day % 3 == 2 && Hour >= 6f && Hour < 22f;

        public int NextTruckDay
        {
            get
            {
                if (Day % 3 == 2 && Hour < 22f) return Day;
                int d = Day + 1;
                while (d % 3 != 2) d++;
                return d;
            }
        }

        public string Clock => $"{(int)Hour:00}:{(int)((Hour - (int)Hour) * 60f):00}";

        static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }

    /// <summary>两套钱：配给站的配给券和收购车的现金。</summary>
    public sealed class Economy
    {
        public int Coupons;
        public int Cash;
        public int Delivered;

        public int Deliver(ItemDef def, float damage, bool toTruck)
        {
            float k = Math.Max(0f, 1f - damage);
            int v = (int)Math.Round((toTruck ? def.Cash : def.Coupons) * k);
            if (toTruck) Cash += v;
            else Coupons += v;
            Delivered++;
            return v;
        }
    }

    /// <summary>玩家的呼吸（滤毒罐）和身体。没有饥饿值。</summary>
    public sealed class Vitals
    {
        public const float FilterSeconds = 35f;
        public float Filter = 1f;   // 在毒气里往下掉
        public float Health = 1f;
        public bool Down => Health <= 0f;

        public void Step(float dt, bool inGas)
        {
            if (inGas)
            {
                Filter = Math.Max(0f, Filter - dt / FilterSeconds);
                if (Filter <= 0f) Health = Math.Max(0f, Health - dt / 8f);
            }
            else
            {
                Filter = Math.Min(1f, Filter + dt / 12f);
                Health = Math.Min(1f, Health + dt / 240f);
            }
        }

        public void Hit(float amount) => Health = Math.Max(0f, Health - amount);

        public void Revive()
        {
            Filter = 1f;
            Health = 0.6f;
        }
    }

    public static class Noise
    {
        public static float Hash(int x, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + seed * 668265263);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777215f;
            }
        }

        public static float Hash3(int x, int y, int z, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + z * 2147483647 + seed * 144665);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777215f;
            }
        }

        /// <summary>一维平滑值噪声，0..1。</summary>
        public static float Smooth1(float x, int seed)
        {
            int i = (int)Math.Floor(x);
            float f = x - i;
            f = f * f * (3f - 2f * f);
            return Hash(i, seed) * (1f - f) + Hash(i + 1, seed) * f;
        }

        /// <summary>二维平滑值噪声，0..1。</summary>
        public static float Smooth2(float x, float y, int seed)
        {
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
            float fx = x - ix, fy = y - iy;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            float a = Hash3(ix, iy, 0, seed), b = Hash3(ix + 1, iy, 0, seed);
            float c = Hash3(ix, iy + 1, 0, seed), d = Hash3(ix + 1, iy + 1, 0, seed);
            return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy;
        }

        /// <summary>几层叠加的二维噪声，0..1。</summary>
        public static float Fbm2(float x, float y, int seed, int octaves = 3)
        {
            float sum = 0f, amp = 1f, norm = 0f;
            for (int o = 0; o < octaves; o++)
            {
                sum += Smooth2(x, y, seed + o * 31) * amp;
                norm += amp;
                amp *= 0.5f;
                x *= 2.03f;
                y *= 2.03f;
            }
            return sum / norm;
        }
    }
}
