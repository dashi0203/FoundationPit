using System.Collections.Generic;
using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// 第一人称看得见的身体（2026-12-02，取代刚性分段的 FirstPersonBody）：带骨骼的蒙皮回收者
    /// （Models/recycler_skinned.fbx，Tools/ArtGen/make_skinned_body.py 生成）。没有动画状态机，每帧用代码转骨骼：
    ///  - 腿：步态按走过的距离推进（支撑腿相对地面不动，摆动腿 1.5 倍速往前、抬脚），每只脚往下打射线找真实地面
    ///    （坑沿、平台、雪下面的地），两段 IK，膝盖朝前弯；脚够不着就把骨盆降下来；蹲 = 骨盆降、膝盖自己弯；
    ///  - 上身：走路微微前倾、操作控制台时弯腰（Spine / Chest 分着弯）；
    ///  - 手臂：两段 IK（带扭转），平时垂在身侧随步子摆，搬东西 / 够控件时到目标，手心朝指定方向；
    ///  - 头（连头盔）缩成 0，免得挡镜头。
    /// IK 用"静止姿势的骨骼方向 + 弯曲方向"组成的坐标系去对新方向，所以不依赖 FBX 里骨骼的轴向，也不会拧麻花。
    /// 接口和 FirstPersonBody 一样（GameRoot 不用改）。以后攀爬（两手握镐、冰爪踩冰）用同一套 SolveLimb。
    /// </summary>
    public sealed class SkinnedBody : IBody
    {
        public Transform Root { get; }
        public bool Valid { get; private set; }
        readonly Dictionary<string, Transform> b = new Dictionary<string, Transform>();
        readonly Dictionary<string, Vector3> restPos = new Dictionary<string, Vector3>();      // 根节点坐标
        readonly Dictionary<string, Quaternion> restRot = new Dictionary<string, Quaternion>(); // 相对根节点
        static readonly string[] Names =
        {
            "Hips", "Spine", "Chest", "Neck", "Head",
            "Clavicle_L", "UpperArm_L", "ForeArm_L", "Hand_L", "Clavicle_R", "UpperArm_R", "ForeArm_R", "Hand_R",
            "Thigh_L", "Shin_L", "Foot_L", "Toe_L", "Thigh_R", "Shin_R", "Foot_R", "Toe_R",
        };

        float cycle;               // 步态相位（0..1，一个周期 = 左右各一步）
        Vector3 lastPos;
        float walkAmount, hipDrop;
        readonly Vector3[] handPos = new Vector3[2];
        bool handInit;
        Transform ignore;          // 打射线时忽略的（玩家自己）

        public SkinnedBody(Transform parent)
        {
            Root = new GameObject("SkinnedBody").transform;
            Root.SetParent(parent, false);
            if (!Models.Has("recycler_skinned")) return;
            var model = Models.Spawn("recycler_skinned", Root, Vector3.zero, Quaternion.identity, Vector3.one, Color.gray);
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
                if (System.Array.IndexOf(Names, t.name) >= 0 && !b.ContainsKey(t.name)) b[t.name] = t;
            foreach (var n in Names) if (!b.ContainsKey(n)) { Debug.LogWarning("recycler_skinned 缺骨骼 " + n); return; }
            // 正面要朝根节点的 +Z（脚尖方向），反了就转 180°
            var toe = Root.InverseTransformPoint(b["Toe_L"].position) - Root.InverseTransformPoint(b["Foot_L"].position);
            if (toe.z < 0f) model.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * model.transform.localRotation;
            foreach (var n in Names)
            {
                restPos[n] = Root.InverseTransformPoint(b[n].position);
                restRot[n] = Quaternion.Inverse(Root.rotation) * b[n].rotation;
            }
            foreach (var r in Root.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = true;
            }
            foreach (var c in Root.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
            b["Head"].localScale = Vector3.one * 0.001f;   // 头（连头盔）缩没：不挡镜头
            Valid = true;
        }

        /// <summary>手骨（攀爬时把冰镐挂在手上）。</summary>
        public Transform HandBone(bool left) => Valid ? b[left ? "Hand_L" : "Hand_R"] : null;

        /// <summary>控制台特写时只画手臂 —— 蒙皮身体没有切口，不用藏（保留接口）。</summary>
        public void ShowTorso(bool show) { }

        float Len(string a, string c) => Vector3.Distance(restPos[a], restPos[c]);

        Vector3 ShoulderAt(string side, float lean)
        {
            var hip = restPos["Hips"];
            return Root.TransformPoint(hip + Quaternion.Euler(lean, 0f, 0f) * (restPos["UpperArm_" + side] - hip));
        }

        /// <summary>手要够着 p（手掌中心）上身至少要前倾多少度；够不着返回 −1（规则同 FirstPersonBody）。</summary>
        public float RequiredLean(bool left, Vector3 p)
        {
            if (!Valid) return -1f;
            string s = left ? "L" : "R";
            float reach = (Len("UpperArm_" + s, "ForeArm_" + s) + Len("ForeArm_" + s, "Hand_" + s)) * 0.97f + FirstPersonBody.PalmReach;
            if (Vector3.Dot(p - ShoulderAt(s, 0f), Root.forward) < 0.05f) return -1f;
            for (float lean = 0f; lean <= FirstPersonBody.MaxLean + 0.01f; lean += 2f)
                if (Vector3.Distance(ShoulderAt(s, lean), p) <= reach) return lean;
            return -1f;
        }

        public bool CanReach(bool left, Vector3 p, Vector3 cameraPos)
        {
            if (!Valid) return Vector3.Distance(cameraPos, p) < 0.95f;
            return RequiredLean(left, p) >= 0f;
        }

        // ---------------- 每帧 ----------------

        public void Update(float dt, PlayerRig player, float backOffset, float crouch, float lean, FirstPersonBody.HandTargets hands)
        {
            if (!Valid) return;
            ignore = player.transform;
            var fwd = hands.HasFacing ? Vector3.ProjectOnPlane(hands.Facing, Vector3.up).normalized : player.Facing;
            if (fwd.sqrMagnitude < 1e-6f) fwd = player.Facing;
            float yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            var basePos = player.transform.position;
            Root.SetPositionAndRotation(basePos - fwd * backOffset, Quaternion.Euler(0f, yaw, 0f));
            var rot = Root.rotation;

            // ---- 步态 ----
            var flat = basePos - lastPos;
            flat.y = 0f;
            lastPos = basePos;
            float speed = dt > 0f ? flat.magnitude / dt : 0f;
            if (speed > 6f) speed = 0f;                         // 平台带着走 / 传送不算走路
            walkAmount = Mathf.MoveTowards(walkAmount, Mathf.Clamp01(speed / 1.2f), dt * 3f);
            float cycleLen = Mathf.Lerp(1.3f, 1.9f, Mathf.Clamp01((speed - 1.7f) / 1.3f));   // 一个周期走多远（两步）
            cycle = Mathf.Repeat(cycle + speed * dt / cycleLen, 1f);
            // 往哪边走（身体坐标）：倒着走、横着走时步子跟着
            var moveLocal = speed > 0.05f ? Quaternion.Inverse(rot) * (flat / Mathf.Max(flat.magnitude, 1e-5f)) : Vector3.forward;

            // ---- 骨盆 ----
            float bob = Mathf.Abs(Mathf.Sin(cycle * Mathf.PI * 2f)) * 0.025f * walkAmount;
            var hipsRest = restPos["Hips"];
            float drop = crouch * 0.5f + bob;
            // 脚的目标（先按站直算），够不着就降骨盆
            Vector3 footL, footR, nL, nR;
            if (hands.HasFeet)
            {
                // 攀爬：脚踩在给的点上（冰爪前齿踢进冰里），不走步态
                footL = hands.FootLeft; footR = hands.FootRight; nL = nR = Vector3.up;
                walkAmount = 0f;
            }
            else
            {
                footL = FootTarget("L", +1f, 0f, cycleLen, moveLocal, out nL);
                footR = FootTarget("R", -1f, 0.5f, cycleLen, moveLocal, out nR);
            }
            float legL = Len("Thigh_L", "Shin_L") + Len("Shin_L", "Foot_L");
            float need = 0f;
            foreach (var (side, ft) in new[] { ("L", footL), ("R", footR) })
            {
                var hip = Root.TransformPoint(restPos["Thigh_" + side] + Vector3.down * drop);
                float d = Vector3.Distance(hip, ft);
                if (d > legL * 0.985f) need = Mathf.Max(need, (hip.y - ft.y) - Mathf.Sqrt(Mathf.Max(0f, legL * legL * 0.97f - Sq(Horizontal(hip - ft)))));
            }
            hipDrop = Mathf.MoveTowards(hipDrop, hands.HasFeet ? 0f : Mathf.Clamp(need, 0f, 0.6f), dt * 2.5f);
            drop += hipDrop;
            b["Hips"].SetPositionAndRotation(Root.TransformPoint(hipsRest + Vector3.down * drop), rot * Quaternion.Euler(4f * walkAmount, 0f, 0f) * restRot["Hips"]);
            // 上身：前倾分到 Spine、Chest
            float walkLean = 5f * walkAmount;
            b["Spine"].rotation = rot * Quaternion.Euler(walkLean * 0.5f + lean * 0.45f + crouch * 10f, 0f, 0f) * restRot["Spine"];
            b["Chest"].rotation = rot * Quaternion.Euler(walkLean + lean + crouch * 14f, 0f, 0f) * restRot["Chest"];
            b["Neck"].rotation = rot * Quaternion.Euler(walkLean + lean, 0f, 0f) * restRot["Neck"];

            // ---- 腿 ----
            SolveLimb("Thigh_L", "Shin_L", "Foot_L", footL, rot * Vector3.forward);
            SolveLimb("Thigh_R", "Shin_R", "Foot_R", footR, rot * Vector3.forward);
            FootPose("L", nL, 0f);
            FootPose("R", nR, 0.5f);

            // ---- 手臂 ----
            for (int s = 0; s < 2; s++)
            {
                string side = s == 0 ? "L" : "R";
                float sign = s == 0 ? -1f : 1f;                    // Unity 里角色的左边是 −X
                var shoulder = b["UpperArm_" + side].position;
                float armSwing = Mathf.Sin((cycle + (s == 0 ? 0.5f : 0f)) * Mathf.PI * 2f) * 0.17f * walkAmount;   // 和同侧的腿相反
                var hang = shoulder + rot * new Vector3(sign * 0.08f, -0.55f, 0.05f + armSwing);
                bool has = s == 0 ? hands.HasLeft : hands.HasRight;
                var goal = s == 0 ? hands.Left : hands.Right;
                if (has && hands.Grip > 0f) goal -= (goal - shoulder).normalized * hands.Grip;
                var target = has ? Vector3.Lerp(hang, goal, hands.Weight) : hang;
                if (!handInit) handPos[s] = target;
                handPos[s] = Vector3.Lerp(handPos[s], target, 1f - Mathf.Exp(-dt * (has ? 16f : 9f)));
                var pole = rot * new Vector3(sign * 0.4f, -0.3f, -0.8f);   // 肘朝后、略朝外
                SolveLimb("UpperArm_" + side, "ForeArm_" + side, "Hand_" + side, handPos[s], pole);
                var inward = rot * new Vector3(-sign, 0f, 0f);
                var palm = has && hands.HasPalm ? Vector3.Slerp(inward, s == 0 ? hands.PalmLeft : hands.PalmRight, hands.Weight) : inward;
                TwistForearm(side, palm);
            }
            handInit = true;
        }

        static float Sq(float v) => v * v;
        static float Horizontal(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        /// <summary>
        /// 一只脚的目标（脚踝的世界位置）：周期的前 60% 是支撑（脚相对身体往后滑，滑的距离正好等于身体走的距离，
        /// 所以脚踩在地上不打滑），后 40% 是摆动（往前、抬起来）。往下打射线找地面。
        /// </summary>
        Vector3 FootTarget(string side, float lr, float offset, float cycleLen, Vector3 moveLocal, out Vector3 groundNormal)
        {
            var rest = restPos["Foot_" + side];
            float p = Mathf.Repeat(cycle + offset, 1f);
            float along, lift;
            const float stance = 0.6f;
            if (p < stance) { along = Mathf.Lerp(0.3f, -0.3f, p / stance); lift = 0f; }
            else { float t = (p - stance) / (1f - stance); along = Mathf.Lerp(-0.3f, 0.3f, t * t * (3f - 2f * t)); lift = Mathf.Sin(t * Mathf.PI); }
            along *= cycleLen * walkAmount;
            var local = new Vector3(rest.x + 0.01f * lr, rest.y, rest.z) + new Vector3(moveLocal.x, 0f, moveLocal.z) * along;
            var world = Root.TransformPoint(local);
            groundNormal = Vector3.up;
            float ankle = rest.y;                               // 脚踝离地多高（静止姿势）
            if (GroundAt(world, out float gy, out var n))
            {
                world.y = gy + ankle;
                groundNormal = n;
            }
            world.y += lift * 0.13f * walkAmount;
            return world;
        }

        bool GroundAt(Vector3 p, out float y, out Vector3 normal)
        {
            y = 0f;
            normal = Vector3.up;
            var hits = Physics.RaycastAll(p + Vector3.up * 0.7f, Vector3.down, 1.6f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            foreach (var h in hits)
            {
                if (ignore != null && h.collider.transform.IsChildOf(ignore)) continue;
                if (h.collider.transform.IsChildOf(Root)) continue;
                if (h.distance < best) { best = h.distance; y = h.point.y; normal = h.normal; }
            }
            return best < float.MaxValue;
        }

        /// <summary>脚：贴着地面的坡度；摆动时脚尖先翘后压（离地时踮脚尖）。</summary>
        void FootPose(string side, Vector3 groundNormal, float offset)
        {
            var rot = Root.rotation;
            float p = Mathf.Repeat(cycle + offset, 1f);
            float pitch = 0f;
            // 绕身体的左右轴（+X）转：正 = 脚尖朝下
            if (p > 0.5f && p < 0.62f) pitch = Mathf.Sin((p - 0.5f) / 0.12f * Mathf.PI) * 25f * walkAmount;     // 蹬地：脚跟抬、脚尖朝下
            else if (p >= 0.62f) pitch = -Mathf.Sin((p - 0.62f) / 0.38f * Mathf.PI) * 12f * walkAmount;       // 摆动：脚尖翘
            var tilt = Quaternion.FromToRotation(Vector3.up, Vector3.Slerp(Vector3.up, groundNormal, 0.8f));
            b["Foot_" + side].rotation = tilt * rot * Quaternion.Euler(pitch, 0f, 0f) * restRot["Foot_" + side];
            // 脚趾：蹬地时贴着地面（脚趾根弯），摆动时跟着脚一起翘
            b["Toe_" + side].rotation = tilt * rot * Quaternion.Euler(Mathf.Min(0f, pitch), 0f, 0f) * restRot["Toe_" + side];
        }

        /// <summary>
        /// 两段 IK：a → b → c，c 去够 target，中间的关节往 pole 那边弯。
        /// 每段的旋转 = 把"静止时这段的方向 + 静止时的弯曲方向"组成的坐标系对到"新方向 + 新弯曲方向"。
        /// </summary>
        public void SolveLimb(string a, string mid, string end, Vector3 target, Vector3 pole)
        {
            var rot = Root.rotation;
            var ta = b[a];
            float l1 = Len(a, mid), l2 = Len(mid, end);
            var s = ta.position;
            var toT = target - s;
            float d = Mathf.Clamp(toT.magnitude, 0.05f, (l1 + l2) * 0.999f);
            var dir = toT.sqrMagnitude > 1e-6f ? toT.normalized : rot * Vector3.down;
            float along = (l1 * l1 - l2 * l2 + d * d) / (2f * d);
            float h = Mathf.Sqrt(Mathf.Max(0f, l1 * l1 - along * along));
            var perp = Vector3.ProjectOnPlane(pole, dir);
            perp = perp.sqrMagnitude > 1e-6f ? perp.normalized : Vector3.Cross(dir, rot * Vector3.right).normalized;
            var joint = s + dir * along + perp * h;
            var endPos = s + dir * d;
            // 静止姿势的方向和弯曲平面（根节点坐标 → 世界）
            var restD1 = rot * (restPos[mid] - restPos[a]).normalized;
            var restD2 = rot * (restPos[end] - restPos[mid]).normalized;
            var restBend = rot * RestBend(a);
            ta.rotation = Frame(joint - s, perp) * Quaternion.Inverse(Frame(restD1, restBend)) * rot * restRot[a];
            var tm = b[mid];
            tm.rotation = Frame(endPos - joint, perp) * Quaternion.Inverse(Frame(restD2, restBend)) * rot * restRot[mid];
        }

        /// <summary>静止姿势里这条肢体"往哪边弯"（根节点坐标）：腿 = 膝盖朝前，手臂 = 肘朝后。</summary>
        static Vector3 RestBend(string upper) => upper.StartsWith("Thigh") ? Vector3.forward : Vector3.back;

        static Quaternion Frame(Vector3 dir, Vector3 bend)
        {
            var up = Vector3.ProjectOnPlane(bend, dir);
            if (up.sqrMagnitude < 1e-8f) up = Vector3.Cross(dir, Vector3.right);
            return Quaternion.LookRotation(dir, up);
        }

        /// <summary>前臂绕自己的轴转（旋前 / 旋后），让手心朝 palm；手顺着前臂。</summary>
        void TwistForearm(string side, Vector3 palm)
        {
            var rot = Root.rotation;
            var fore = b["ForeArm_" + side];
            var hand = b["Hand_" + side];
            var axis = (hand.position - fore.position).normalized;
            // 静止时（A 字）手心朝前（身体 +Z）：按前臂现在的旋转带过去
            var cur = fore.rotation * Quaternion.Inverse(rot * restRot["ForeArm_" + side]) * (rot * Vector3.forward);
            var n = Vector3.ProjectOnPlane(cur, axis);
            var want = Vector3.ProjectOnPlane(palm, axis);
            if (n.sqrMagnitude > 1e-6f && want.sqrMagnitude > 1e-6f)
                fore.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(n, want, axis), axis) * fore.rotation;
            var foreRest = rot * restRot["ForeArm_" + side];
            hand.rotation = fore.rotation * Quaternion.Inverse(foreRest) * rot * restRot["Hand_" + side];
        }
    }
}
