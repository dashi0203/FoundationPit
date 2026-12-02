using UnityEngine;

namespace FoundationPit.Game
{
    /// <summary>
    /// 第一人称（从 fishshop 改过来）：CharacterController 走路，鼠标转头，Ctrl/C 蹲，空格跳。
    /// 加了三样：
    ///  - 站在平台上会跟着平台走（每帧先把玩家挪到"平台局部坐标不变"的位置）；
    ///  - 特写模式（控制台）：相机移到控制台前面，鼠标指针放出来；
    ///  - 搬东西时变慢（越重越慢）。
    /// 由 GameRoot 按固定顺序调用 Tick（平台先动，人再动）。
    /// </summary>
    public sealed class PlayerRig : MonoBehaviour
    {
        public const float StandHeight = 1.8f;
        public const float StandEye = 1.65f;
        public const float CrouchHeight = 1.1f;
        public const float CrouchEye = 1.0f;
        public const float JumpSpeed = 3.6f;

        public Camera Cam { get; private set; }
        public Light HeadLamp { get; private set; }
        public bool ControlEnabled = true;
        /// <summary>正在拖控制台的控件：视角和走路冻结，鼠标的移动交给控件。</summary>
        public bool LookLocked;
        public float SpeedFactor = 1f;     // 搬东西时 < 1
        /// <summary>挂在墙上（攀冰）：位置由外面直接给（SetSuspendedPosition），不走路、不蹲、没有重力，只转头。</summary>
        public bool Suspended { get; private set; }
        public float walkSpeed = 1.7f;
        public float runSpeed = 3.0f;

        /// <summary>站在哪个会动的东西上（平台），没有时 null。</summary>
        public Transform Ride { get; private set; }
        public Vector3 RideLocal { get; private set; }
        public Transform RideCandidate; // 平台根节点：只有它会被当作"会动的地面"

        CharacterController cc;
        float yaw, pitch;
        float eye = StandEye;
        float vy;
        bool crouching;
        bool focusing;
        Vector3 focusPos;
        Quaternion focusRot;
        float focusBlend;
        float focusYaw, focusPitch;   // 特写时按住右键转头
        public const float FocusFov = 82f;
        public const float NormalFov = 70f;
        /// <summary>平时的视野（IceLab 的面板能调）。</summary>
        public float BaseFov = NormalFov;
        float fallStartY;
        public float LastFallDistance { get; private set; }

        public bool Focusing => focusing;
        /// <summary>0 = 站着，1 = 完全蹲下（第一人称身体屈膝用）。</summary>
        public float CrouchAmount => Mathf.Clamp01((StandEye - eye) / (StandEye - CrouchEye));
        public bool Grounded => cc != null && cc.isGrounded;
        public Vector3 Facing => Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
        public float TotalMassCarried;

        /// <summary>角色控制器撞到东西时（走进去推货用，HoistLab 里接）。</summary>
        public System.Action<ControllerColliderHit> ColliderHit;

        void OnControllerColliderHit(ControllerColliderHit hit) => ColliderHit?.Invoke(hit);

        public static PlayerRig Create(Transform parent, Vector3 position, float yawDeg)
        {
            var go = new GameObject("Player");
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            var rig = go.AddComponent<PlayerRig>();
            rig.cc = go.AddComponent<CharacterController>();
            rig.cc.height = StandHeight;
            rig.cc.radius = 0.25f;
            rig.cc.center = new Vector3(0f, StandHeight / 2f, 0f);
            rig.cc.stepOffset = 0.3f;
            rig.cc.slopeLimit = 50f;
            rig.cc.skinWidth = 0.03f;

            var camGo = new GameObject("PlayerCamera") { tag = "MainCamera" };
            camGo.transform.SetParent(go.transform, false);
            camGo.transform.localPosition = new Vector3(0f, StandEye, 0f);
            rig.Cam = camGo.AddComponent<Camera>();
            rig.Cam.nearClipPlane = 0.03f;
            rig.Cam.farClipPlane = 400f;
            rig.Cam.fieldOfView = 70f;
            rig.Cam.clearFlags = CameraClearFlags.SolidColor;
            camGo.AddComponent<AudioListener>();

            var lampGo = new GameObject("HeadLamp");
            lampGo.transform.SetParent(camGo.transform, false);
            lampGo.transform.localPosition = new Vector3(0.12f, 0.08f, 0f);
            rig.HeadLamp = lampGo.AddComponent<Light>();
            rig.HeadLamp.type = LightType.Spot;
            rig.HeadLamp.spotAngle = 55f;
            rig.HeadLamp.innerSpotAngle = 25f;
            rig.HeadLamp.range = 22f;
            rig.HeadLamp.intensity = 2.2f;
            rig.HeadLamp.color = new Color(1f, 0.93f, 0.78f);
            rig.HeadLamp.shadows = LightShadows.None;
            rig.HeadLamp.enabled = false;

            rig.yaw = yawDeg;
            rig.fallStartY = position.y;
            return rig;
        }

        public void Teleport(Vector3 position, float yawDeg)
        {
            cc.enabled = false;
            transform.position = position;
            cc.enabled = true;
            yaw = yawDeg;
            pitch = 0f;
            vy = 0f;
            Ride = null;
            fallStartY = position.y;
        }

        public void Focus(Vector3 camPos, Vector3 lookAt)
        {
            focusing = true;
            focusPos = camPos;
            focusRot = Quaternion.LookRotation(lookAt - camPos, Vector3.up);
        }

        /// <summary>特写跟着平台动（平台在晃）。</summary>
        public void UpdateFocus(Vector3 camPos, Vector3 lookAt, Vector3 up)
        {
            focusPos = camPos;
            focusRot = Quaternion.LookRotation(lookAt - camPos, up);
        }

        public void Unfocus()
        {
            focusing = false;
            focusYaw = focusPitch = 0f;
        }

        /// <summary>进入 / 离开"挂着"。离开时从当前高度开始算坠落。</summary>
        public void SetSuspended(bool on)
        {
            if (on == Suspended) return;
            Suspended = on;
            cc.enabled = !on;
            vy = 0f;
            fallStartY = transform.position.y;
        }

        public void SetSuspendedPosition(Vector3 p)
        {
            transform.position = p;
            fallStartY = p.y;
        }

        /// <summary>离开墙的一瞬间给一个速度（跳起插镐落空、脱手）。</summary>
        public void Launch(float verticalSpeed) => vy = verticalSpeed;

        public void Tick(float dt)
        {
            LastFallDistance = 0f;
            if (Suspended)
            {
                if (ControlEnabled && !focusing && !LookLocked)
                {
                    var look = GameInput.LookDegrees;
                    yaw += look.x;
                    pitch = Mathf.Clamp(pitch - look.y, -85f, 85f);
                }
                eye = Mathf.MoveTowards(eye, StandEye, dt * 3.5f);
                Cam.transform.position = transform.position + Vector3.up * eye;
                Cam.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
                Cam.fieldOfView = BaseFov;
                return;
            }
            // 1. 跟着平台走
            if (Ride != null)
            {
                var target = Ride.TransformPoint(RideLocal);
                var delta = target - transform.position;
                if (delta.sqrMagnitude > 0f)
                {
                    cc.enabled = false;
                    transform.position = target;
                    cc.enabled = true;
                }
            }

            // 2. 转头
            if (ControlEnabled && !focusing && !LookLocked)
            {
                var look = GameInput.LookDegrees;
                yaw += look.x;
                pitch = Mathf.Clamp(pitch - look.y, -85f, 85f);
            }

            // 3. 蹲
            bool wantCrouch = ControlEnabled && !focusing && GameInput.Crouch;
            if (!wantCrouch && crouching && !CanStand()) wantCrouch = true;
            crouching = wantCrouch;
            float h = crouching ? CrouchHeight : StandHeight;
            cc.height = Mathf.MoveTowards(cc.height, h, dt * 4f);
            cc.center = new Vector3(0f, cc.height / 2f, 0f);
            eye = Mathf.MoveTowards(eye, crouching ? CrouchEye : StandEye, dt * 3.5f);

            // 4. 走
            var move = Vector3.zero;
            if (ControlEnabled && !focusing && !LookLocked)
            {
                var input = GameInput.Move;
                var fwd = Quaternion.Euler(0f, yaw, 0f);
                float speed = crouching ? walkSpeed * 0.5f : (GameInput.Sprint ? runSpeed : walkSpeed);
                move = fwd * new Vector3(input.x, 0f, input.y) * speed * SpeedFactor;
            }
            bool wasGrounded = cc.isGrounded;
            if (cc.isGrounded)
            {
                vy = -1.5f;
                if (ControlEnabled && !focusing && !crouching && GameInput.JumpDown && SpeedFactor > 0.6f) vy = JumpSpeed;
            }
            else vy -= 9.81f * dt;
            move.y = vy;
            cc.Move(move * dt);
            if (wasGrounded && !cc.isGrounded) fallStartY = transform.position.y;
            if (!wasGrounded && cc.isGrounded)
            {
                LastFallDistance = Mathf.Max(0f, fallStartY - transform.position.y);
                fallStartY = transform.position.y;
            }
            if (cc.isGrounded) fallStartY = Mathf.Max(fallStartY, transform.position.y);

            // 5. 脚下是不是平台
            Ride = null;
            if (RideCandidate != null && Physics.Raycast(transform.position + Vector3.up * 0.3f, Vector3.down, out var hit, 0.7f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.transform.IsChildOf(RideCandidate))
                {
                    Ride = RideCandidate;
                    RideLocal = Ride.InverseTransformPoint(transform.position);
                }
            }

            // 6. 相机
            var cam = Cam.transform;
            var normalPos = transform.position + Vector3.up * eye;
            var normalRot = Quaternion.Euler(pitch, yaw, 0f);
            focusBlend = Mathf.MoveTowards(focusBlend, focusing ? 1f : 0f, dt * 3f);
            float k = focusBlend * focusBlend * (3f - 2f * focusBlend);
            if (focusing && GameInput.SecondaryHeld)
            {
                var look = GameInput.LookDegrees;
                focusYaw = Mathf.Clamp(focusYaw + look.x, -60f, 60f);
                focusPitch = Mathf.Clamp(focusPitch - look.y, -45f, 45f);
            }
            var fRot = focusRot * Quaternion.Euler(focusPitch, focusYaw, 0f);
            cam.position = Vector3.Lerp(normalPos, focusPos, k);
            cam.rotation = Quaternion.Slerp(normalRot, fRot, k);
            Cam.fieldOfView = Mathf.Lerp(BaseFov, FocusFov, k);
        }

        /// <summary>在平台局部坐标里的位置（算质心用）。</summary>
        public bool OnPlatform(out Vector3 local)
        {
            local = RideLocal;
            return Ride != null;
        }

        bool CanStand()
        {
            var p = transform.position;
            float r = cc.radius * 0.9f;
            var hits = Physics.OverlapCapsule(p + Vector3.up * (r + 0.05f), p + Vector3.up * (StandHeight - r), r, ~0, QueryTriggerInteraction.Ignore);
            foreach (var hc in hits)
                if (hc != cc) return false;
            return true;
        }
    }
}
