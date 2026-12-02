using System.Collections.Generic;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// 第一人称看得见的身体：回收者模型切成的 PS1 式刚性分段（Models/recycler_rig.fbx，Tools/ArtGen/make_fp_body.py 生成）。
    /// 不做蒙皮，每段原点在自己的关节上；FBX 里各段是平级的，这里按名字搭层级（保持世界位置不变）。
    ///  - 腿：按走过的距离摆，膝盖跟着弯；蹲下时屈膝；
    ///  - 手臂：两段式 IK（肩 → 肘 → 腕）。平时垂在身侧随步子摆；搬东西扶着货的两侧；
    ///    控制台前：面板左半边的控件（闸刀、主令手柄）用左手，右半边（手轮、STOP、限位夹）用右手，手跟着正在拖的控件的握点走；
    ///  - 头（连同头盔）不画，免得挡住相机；身体整体往后挪一点，低头时看得到胸口和腿，不会看进躯干里面。
    /// 静止姿势是 A 字（手臂斜向下），所有方向都在"身体根节点"的坐标里记录，转起来不依赖 FBX 的轴向。
    /// </summary>
    /// <summary>第一人称身体的接口：蒙皮的 SkinnedBody（现在用的）和刚性分段的 FirstPersonBody（模型缺失时的后备）。</summary>
    public interface IBody
    {
        Transform Root { get; }
        bool Valid { get; }
        void ShowTorso(bool show);
        float RequiredLean(bool left, Vector3 p);
        bool CanReach(bool left, Vector3 p, Vector3 cameraPos);
        void Update(float dt, PlayerRig player, float backOffset, float crouch, float lean, FirstPersonBody.HandTargets hands);
    }

    public sealed class FirstPersonBody : IBody
    {
        static readonly (string part, string parent)[] Hierarchy =
        {
            ("Torso", null), ("Head", "Torso"),
            ("UpperArm.L", "Torso"), ("ForeArm.L", "UpperArm.L"), ("Hand.L", "ForeArm.L"),
            ("UpperArm.R", "Torso"), ("ForeArm.R", "UpperArm.R"), ("Hand.R", "ForeArm.R"),
            ("Thigh.L", "Torso"), ("Shin.L", "Thigh.L"), ("Foot.L", "Shin.L"),
            ("Thigh.R", "Torso"), ("Shin.R", "Thigh.R"), ("Foot.R", "Shin.R"),
        };

        public Transform Root { get; }
        readonly Dictionary<string, Transform> parts = new Dictionary<string, Transform>();
        readonly Dictionary<string, Vector3> pivot = new Dictionary<string, Vector3>(); // 静止姿势，根节点坐标
        readonly Dictionary<string, Quaternion> restRel = new Dictionary<string, Quaternion>(); // 静止姿势的旋转，相对身体根节点
        public bool Valid { get; private set; }
        Renderer[] torsoRenderers;
        bool torsoShown = true;

        /// <summary>控制台特写时只画手臂：上身前倾以后躯干正好在镜头下面，会看到脖子的切口。</summary>
        public void ShowTorso(bool show)
        {
            if (!Valid || show == torsoShown) return;
            torsoShown = show;
            foreach (var r in torsoRenderers) r.enabled = show;
        }
        float phase;
        Vector3 lastPos;
        float walkAmount;
        readonly Vector3[] handPos = new Vector3[2];
        bool handInit;

        public struct HandTargets
        {
            public bool HasLeft, HasRight;
            public Vector3 Left, Right;
            public float Weight; // 0 = 自然垂下，1 = 完全到目标
            public bool HasPalm;              // 指定手心朝向（世界方向）；不指定 = 手心朝大腿
            public Vector3 PalmLeft, PalmRight;
            public float Grip;                // 目标是手掌中心（不是腕）：腕停在"肩 → 目标"连线上往回这么远
            // 攀爬用（只有 SkinnedBody 认）：脚踩在哪（脚踝的世界位置）、身体朝哪（不跟着镜头）
            public bool HasFeet;
            public Vector3 FootLeft, FootRight;
            public bool HasFacing;
            public Vector3 Facing;
            // 直接指定手的朝向（世界旋转；Left / Right 这时是腕的位置，Grip 不用）
            public bool HasHandRot;
            public Quaternion HandRotLeft, HandRotRight;
            // 拳头里握着冰镐（只有 SkinnedBody 认）：Left / Right 是握点，AxeHead 是镐头该在的地方，AxePick 是镐尖大致朝哪。
            // 手先按前臂自然的方向，再用最小的转动让柄对上"握点 → 镐头"、绕柄转到镐尖朝向 —— 手腕和柄的角度由 IK 决定，不是固定的。
            public bool HasAxe;
            public Vector3 AxeHeadLeft, AxeHeadRight, AxePickLeft, AxePickRight;
            // 整个身体的根（脚底、朝向）直接给（只有 SkinnedBody 认）：攀冰时躯干平行于冰面，可以前倾 / 后仰（反斜坡）
            public bool HasRootPose;
            public Vector3 RootPos;
            public Quaternion RootRot;
        }

        public FirstPersonBody(Transform parent)
        {
            Root = new GameObject("FirstPersonBody").transform;
            Root.SetParent(parent, false);
            if (!Models.Has("recycler_rig")) return;
            var model = Models.Spawn("recycler_rig", Root, Vector3.zero, Quaternion.identity, Vector3.one, Color.gray);
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name;
                foreach (var h in Hierarchy)
                    if (n == h.part && !parts.ContainsKey(n)) parts[n] = t;
            }
            foreach (var h in Hierarchy) if (!parts.ContainsKey(h.part)) return;
            // 按层级重新挂（世界位置不变）
            foreach (var h in Hierarchy)
                parts[h.part].SetParent(h.parent == null ? Root : parts[h.parent], true);
            foreach (var h in Hierarchy)
            {
                pivot[h.part] = Root.InverseTransformPoint(parts[h.part].position);
                restRel[h.part] = Quaternion.Inverse(Root.rotation) * parts[h.part].rotation;
            }
            foreach (var r in Root.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            foreach (var r in parts["Head"].GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            foreach (var c in Root.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
            torsoRenderers = parts["Torso"].GetComponents<Renderer>();
            Valid = true;
        }

        Vector3 RestDir(string from, string to) => (pivot[to] - pivot[from]).normalized;

        /// <summary>手掌中心（握点）到腕关节的距离：IK 解的是腕，握点在腕前面这么远。</summary>
        public const float PalmReach = 0.07f;
        /// <summary>伸手时上身最多往前倾多少度（绕骨盆）。</summary>
        public const float MaxLean = 26f;

        /// <summary>上身前倾 lean 度时这一侧肩膀的世界位置（按静止姿势算，和当前摆的姿势无关）。</summary>
        Vector3 ShoulderAt(string side, float lean)
        {
            var torso = pivot["Torso"];
            return Root.TransformPoint(torso + Quaternion.Euler(lean, 0f, 0f) * (pivot["UpperArm." + side] - torso));
        }

        /// <summary>
        /// 手要够着 p（手掌中心）上身至少要前倾多少度；够不着返回 −1。
        /// 规则：肩膀到 p 不超过"臂长 × 97% + 手掌"（不拉长手臂），上身最多前倾 MaxLean，而且 p 在身体前面。
        /// 站着够得着的就不弯腰；贴着控制台、下排的控件要弯一点腰；退开一步就什么都够不着。
        /// </summary>
        public float RequiredLean(bool left, Vector3 p)
        {
            if (!Valid) return -1f;
            string side = left ? "L" : "R";
            float reach = (RestLen("UpperArm." + side, "ForeArm." + side) + RestLen("ForeArm." + side, "Hand." + side)) * 0.97f + PalmReach;
            if (Vector3.Dot(p - ShoulderAt(side, 0f), Root.forward) < 0.05f) return -1f;
            for (float lean = 0f; lean <= MaxLean + 0.01f; lean += 2f)
                if (Vector3.Distance(ShoulderAt(side, lean), p) <= reach) return lean;
            return -1f;
        }

        /// <summary>这只手能不能够着 p（见 RequiredLean）。身体模型没加载到时，按镜头前 0.95 m 以内算。</summary>
        public bool CanReach(bool left, Vector3 p, Vector3 cameraPos)
        {
            if (!Valid) return Vector3.Distance(cameraPos, p) < 0.95f;
            return RequiredLean(left, p) >= 0f;
        }

        float RestLen(string from, string to) => Vector3.Distance(pivot[to], pivot[from]);

        /// <summary>每帧：跟着玩家走，摆腿，手臂 IK。</summary>
        public void Update(float dt, PlayerRig player, float backOffset, float crouch, float lean, HandTargets hands)
        {
            if (!Valid) return;
            var fwd = player.Facing;
            float yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            var basePos = player.transform.position;
            Root.SetPositionAndRotation(basePos - fwd * backOffset + Vector3.down * crouch * 0.55f, Quaternion.Euler(0f, yaw, 0f));
            var rot = Root.rotation;

            // ---- 腿 ----
            var flat = basePos - lastPos;
            flat.y = 0f;
            lastPos = basePos;
            float speed = dt > 0f ? flat.magnitude / dt : 0f;
            if (speed > 4f) speed = 0f; // 平台带着走 / 传送不算走路
            walkAmount = Mathf.MoveTowards(walkAmount, Mathf.Clamp01(speed / 1.6f), dt * 4f);
            phase += speed * dt / 1.3f * Mathf.PI * 2f;
            float swing = Mathf.Sin(phase) * 26f * walkAmount;
            float kneeL = Mathf.Max(0f, -Mathf.Sin(phase + 0.9f)) * 40f * walkAmount;
            float kneeR = Mathf.Max(0f, Mathf.Sin(phase + 0.9f)) * 40f * walkAmount;
            float squat = crouch * 75f;
            // 绕身体的左右轴（根节点 X）转：负 = 往前抬
            // 上身前倾（操作控制台时），腿不跟着倾
            parts["Torso"].rotation = rot * Quaternion.Euler(lean, 0f, 0f) * restRel["Torso"];
            Leg("L", -swing - squat, kneeL + squat * 1.5f, -squat * 0.5f);
            Leg("R", swing - squat, kneeR + squat * 1.5f, -squat * 0.5f);

            // ---- 手臂 ----
            for (int s = 0; s < 2; s++)
            {
                string side = s == 0 ? "L" : "R";
                float sign = s == 0 ? -1f : 1f; // Unity 里角色的左边是 −X
                var shoulder = parts["UpperArm." + side].position;
                // 自然垂下：手在大腿外侧，随步子前后摆（和同侧的腿相反）
                float armSwing = (s == 0 ? swing : -swing) / 26f * 0.16f;
                var hang = shoulder + rot * new Vector3(sign * 0.07f, -0.56f, 0.04f + armSwing);
                bool has = s == 0 ? hands.HasLeft : hands.HasRight;
                var goal = s == 0 ? hands.Left : hands.Right;
                if (has && hands.Grip > 0f) goal -= (goal - shoulder).normalized * hands.Grip;
                var target = has ? Vector3.Lerp(hang, goal, hands.Weight) : hang;
                if (!handInit) handPos[s] = target;
                handPos[s] = Vector3.Lerp(handPos[s], target, 1f - Mathf.Exp(-dt * (has ? 16f : 9f)));
                var pole = rot * new Vector3(sign * 0.5f, -0.6f, -0.6f);
                // 手心：操作 / 搬东西时按指定的方向，否则朝着大腿（身体中线）
                var inward = rot * new Vector3(-sign, 0f, 0f);
                var palm = has && hands.HasPalm ? Vector3.Slerp(inward, s == 0 ? hands.PalmLeft : hands.PalmRight, hands.Weight) : inward;
                SolveArm(side, handPos[s], pole, palm);
            }
            handInit = true;
        }

        void Leg(string side, float hip, float knee, float ankle)
        {
            var rot = Root.rotation;
            var qh = Quaternion.Euler(hip, 0f, 0f);
            var qk = qh * Quaternion.Euler(knee, 0f, 0f);
            var qa = qk * Quaternion.Euler(ankle, 0f, 0f);
            parts["Thigh." + side].rotation = rot * qh * restRel["Thigh." + side];
            parts["Shin." + side].rotation = rot * qk * restRel["Shin." + side];
            parts["Foot." + side].rotation = rot * qa * restRel["Foot." + side];
        }

        /// <summary>两段式 IK：肩固定，肘在"肩 → 目标"连线外、朝 pole 方向弯。</summary>
        /// <summary>静止姿势（A 字）时手心朝前（身体的 +Z）。</summary>
        static readonly Vector3 RestPalm = Vector3.forward;

        void SolveArm(string side, Vector3 target, Vector3 pole, Vector3 palm)
        {
            var upper = parts["UpperArm." + side];
            var fore = parts["ForeArm." + side];
            var hand = parts["Hand." + side];
            float l1 = RestLen("UpperArm." + side, "ForeArm." + side);
            float l2 = RestLen("ForeArm." + side, "Hand." + side);
            var rot = Root.rotation;
            var s = upper.position;
            var toT = target - s;
            float d = Mathf.Clamp(toT.magnitude, 0.05f, (l1 + l2) * 0.999f);
            var dir = toT.sqrMagnitude > 1e-6f ? toT.normalized : rot * Vector3.down;
            float a = (l1 * l1 - l2 * l2 + d * d) / (2f * d);
            float h = Mathf.Sqrt(Mathf.Max(0f, l1 * l1 - a * a));
            var perp = pole - dir * Vector3.Dot(pole, dir);
            perp = perp.sqrMagnitude > 1e-6f ? perp.normalized : Vector3.Cross(dir, rot * Vector3.right).normalized;
            var elbow = s + dir * a + perp * h;
            var wrist = s + dir * d;

            // 上臂：把静止时"肩 → 肘"的方向转到"肩 → 新肘"
            var restUpper = rot * RestDir("UpperArm." + side, "ForeArm." + side);
            upper.rotation = Quaternion.FromToRotation(restUpper, elbow - s) * rot * restRel["UpperArm." + side];
            // 前臂：静止时"肘 → 腕"转到"新肘 → 腕"（父节点已经转过，这里直接设世界旋转）
            var restFore = rot * RestDir("ForeArm." + side, "Hand." + side);
            var q = Quaternion.FromToRotation(restFore, wrist - fore.position);
            // 前臂绕自己的轴线转（旋前 / 旋后），让手心转到想要的方向；整段前臂一起转（刚性分段，没有单独的腕骨）
            var axis = (wrist - fore.position).normalized;
            var n = Vector3.ProjectOnPlane(q * (rot * RestPalm), axis);
            var want = Vector3.ProjectOnPlane(palm, axis);
            if (n.sqrMagnitude > 1e-6f && want.sqrMagnitude > 1e-6f)
                q = Quaternion.AngleAxis(Vector3.SignedAngle(n, want, axis), axis) * q;
            fore.rotation = q * rot * restRel["ForeArm." + side];
            // 手：顺着前臂
            hand.rotation = fore.rotation * Quaternion.Inverse(restRel["ForeArm." + side]) * restRel["Hand." + side];
        }
    }
}
