#if FOUNDATIONPIT_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
#define FP_NEW_INPUT
#endif
using UnityEngine;
#if FP_NEW_INPUT
using UnityEngine.InputSystem;
#endif

namespace FoundationPit.Game
{
    /// <summary>
    /// 输入集中在这里（从 fishshop 改过来）：装了 Input System 就用新输入，否则用旧的 Input Manager。
    ///   WASD 走 · 鼠标看 · Shift 跑 · Ctrl/C 蹲 · 空格 跳
    ///   左键 拿起 / 放下 / 拖控件 · 右键 次要操作 · E 用（控制台、护栏门） · R 转 90° · F 绑带
    ///   L 头灯 · Esc 退出控制台 / 暂停 · F1 操作说明 · F3 调试信息 · F4 PSX 开关 · 按住 T 时间快进（调试）
    /// </summary>
    public static class GameInput
    {
        public const float MouseDegreesPerPixel = 0.08f;

#if FP_NEW_INPUT
        static Keyboard K => Keyboard.current;
        static Mouse M => Mouse.current;
        static bool Held(Key key) => K != null && K[key].isPressed;
        static bool Down(Key key) => K != null && K[key].wasPressedThisFrame;

        public static Vector2 Move
        {
            get
            {
                if (K == null) return Vector2.zero;
                var v = new Vector2((Held(Key.D) ? 1 : 0) - (Held(Key.A) ? 1 : 0), (Held(Key.W) ? 1 : 0) - (Held(Key.S) ? 1 : 0));
                return v.sqrMagnitude > 1f ? v.normalized : v;
            }
        }

        public static Vector2 LookDegrees => M == null ? Vector2.zero : M.delta.ReadValue() * MouseDegreesPerPixel;
        public static Vector2 MouseDelta => M == null ? Vector2.zero : M.delta.ReadValue();
        public static Vector2 MousePosition => M == null ? Vector2.zero : M.position.ReadValue();
        public static bool PrimaryDown => M != null && M.leftButton.wasPressedThisFrame;
        public static bool PrimaryHeld => M != null && M.leftButton.isPressed;
        public static bool PrimaryUp => M != null && M.leftButton.wasReleasedThisFrame;
        public static bool SecondaryDown => M != null && M.rightButton.wasPressedThisFrame;
        public static bool SecondaryHeld => M != null && M.rightButton.isPressed;
        public static int ScrollSteps => M == null ? 0 : System.Math.Sign(M.scroll.ReadValue().y);

        public static bool Sprint => Held(Key.LeftShift);
        public static bool JumpDown => Down(Key.Space);
        public static bool Crouch => Held(Key.LeftCtrl) || Held(Key.C);
        public static bool InteractDown => Down(Key.E);
        public static bool RotateDown => Down(Key.R);
        public static bool StrapDown => Down(Key.F);
        public static bool LampDown => Down(Key.L);
        public static bool EscapeDown => Down(Key.Escape);
        public static bool HelpDown => Down(Key.F1);
        public static bool DevMenuDown => Down(Key.F2);
        public static bool InventoryDown => Down(Key.Tab);
        public static bool DebugDown => Down(Key.F3);
        public static bool PsxToggleDown => Down(Key.F4);
        public static bool FastForwardHeld => Held(Key.T);
        // HoistLab：自由镜头 E 上 / Q 下，X 删掉准星下的货，G 护栏门
        public static bool FlyUpHeld => Held(Key.E);
        public static bool FlyDownHeld => Held(Key.Q);
        public static bool DeleteDown => Down(Key.X);
        public static bool GateDown => Down(Key.G);
        public static bool RotateHeld => Held(Key.R);
        public static bool RotateUp => K != null && K[Key.R].wasReleasedThisFrame;
        public static bool WalkToggleDown => Down(Key.P);
        public static bool AltHeld => Held(Key.LeftAlt) || Held(Key.RightAlt);
        /// <summary>F5–F8（实验场景的快捷键）。</summary>
        public static bool FKeyDown(int n) => n switch { 5 => Down(Key.F5), 6 => Down(Key.F6), 7 => Down(Key.F7), 8 => Down(Key.F8), _ => false };
#else
        static bool Held(KeyCode key) => Input.GetKey(key);
        static bool Down(KeyCode key) => Input.GetKeyDown(key);

        public static Vector2 Move
        {
            get
            {
                var v = new Vector2((Held(KeyCode.D) ? 1 : 0) - (Held(KeyCode.A) ? 1 : 0), (Held(KeyCode.W) ? 1 : 0) - (Held(KeyCode.S) ? 1 : 0));
                return v.sqrMagnitude > 1f ? v.normalized : v;
            }
        }

        // 旧输入的 Mouse X/Y 默认灵敏度 0.1 ≈ 像素 × 0.1
        public static Vector2 LookDegrees => new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * (10f * MouseDegreesPerPixel);
        public static Vector2 MouseDelta => new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 10f;
        public static Vector2 MousePosition => Input.mousePosition;
        public static bool PrimaryDown => Input.GetMouseButtonDown(0);
        public static bool PrimaryHeld => Input.GetMouseButton(0);
        public static bool PrimaryUp => Input.GetMouseButtonUp(0);
        public static bool SecondaryDown => Input.GetMouseButtonDown(1);
        public static bool SecondaryHeld => Input.GetMouseButton(1);
        public static int ScrollSteps => System.Math.Sign(Input.mouseScrollDelta.y);

        public static bool Sprint => Held(KeyCode.LeftShift);
        public static bool JumpDown => Down(KeyCode.Space);
        public static bool Crouch => Held(KeyCode.LeftControl) || Held(KeyCode.C);
        public static bool InteractDown => Down(KeyCode.E);
        public static bool RotateDown => Down(KeyCode.R);
        public static bool StrapDown => Down(KeyCode.F);
        public static bool LampDown => Down(KeyCode.L);
        public static bool EscapeDown => Down(KeyCode.Escape);
        public static bool HelpDown => Down(KeyCode.F1);
        public static bool DevMenuDown => Down(KeyCode.F2);
        public static bool InventoryDown => Down(KeyCode.Tab);
        public static bool DebugDown => Down(KeyCode.F3);
        public static bool PsxToggleDown => Down(KeyCode.F4);
        public static bool FastForwardHeld => Held(KeyCode.T);
        public static bool FlyUpHeld => Held(KeyCode.E);
        public static bool FlyDownHeld => Held(KeyCode.Q);
        public static bool DeleteDown => Down(KeyCode.X);
        public static bool GateDown => Down(KeyCode.G);
        public static bool RotateHeld => Held(KeyCode.R);
        public static bool RotateUp => Input.GetKeyUp(KeyCode.R);
        public static bool WalkToggleDown => Down(KeyCode.P);
        public static bool AltHeld => Held(KeyCode.LeftAlt) || Held(KeyCode.RightAlt);
        public static bool FKeyDown(int n) => n switch { 5 => Down(KeyCode.F5), 6 => Down(KeyCode.F6), 7 => Down(KeyCode.F7), 8 => Down(KeyCode.F8), _ => false };
#endif
    }
}
