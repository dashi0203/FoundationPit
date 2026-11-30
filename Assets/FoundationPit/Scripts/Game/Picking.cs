using System.Collections.Generic;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// 准星射线：跳过玩家自己（角色碰撞体、第一人称身体）、手上拿着的东西，以及离镜头太近的命中
    /// （之前射线会先撞到跟着玩家走的东西：放置框画在头上、地上的东西选不中）。
    /// 细射线没对准物品时，再用一个小球扫一下（矮的小箱子好选）。
    /// </summary>
    public static class Picking
    {
        public const float MinDistance = 0.25f;
        public static readonly List<Transform> Ignore = new List<Transform>();
        static readonly RaycastHit[] buf = new RaycastHit[48];

        static bool Ignored(Transform t, Transform extra)
        {
            if (extra != null && t.IsChildOf(extra)) return true;
            foreach (var r in Ignore) if (r != null && t.IsChildOf(r)) return true;
            return false;
        }

        /// <summary>最近的一个有效命中。</summary>
        public static bool Cast(Ray ray, float dist, out RaycastHit hit, QueryTriggerInteraction q = QueryTriggerInteraction.Ignore, Transform extraIgnore = null)
        {
            int n = Physics.RaycastNonAlloc(ray, buf, dist, ~0, q);
            return Nearest(n, out hit, extraIgnore, _ => true);
        }

        /// <summary>沿射线扫一个半径 radius 的球，找最近的货物（细射线擦边时用）。</summary>
        public static bool SweepItem(Ray ray, float radius, float dist, out RaycastHit hit, out ItemTag tag, Transform extraIgnore = null)
        {
            int n = Physics.SphereCastNonAlloc(ray, radius, buf, dist, ~0, QueryTriggerInteraction.Ignore);
            bool ok = Nearest(n, out hit, extraIgnore, h => h.collider.GetComponentInParent<ItemTag>() != null);
            tag = ok ? hit.collider.GetComponentInParent<ItemTag>() : null;
            return ok;
        }

        static bool Nearest(int n, out RaycastHit hit, Transform extra, System.Func<RaycastHit, bool> accept)
        {
            hit = default;
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var h = buf[i];
                if (h.distance < MinDistance || h.collider == null) continue; // 起点就在里面的（距离 0）也在这里排掉
                if (Ignored(h.collider.transform, extra)) continue;
                if (!accept(h)) continue;
                if (h.distance < best)
                {
                    best = h.distance;
                    hit = h;
                }
            }
            return best < float.MaxValue;
        }
    }
}
