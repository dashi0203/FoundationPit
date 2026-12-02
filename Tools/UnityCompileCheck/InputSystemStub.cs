// 只用于云端编译检查：Input System 包里本项目用到的那几个 API 的签名（不是真实实现）
using UnityEngine;
namespace UnityEngine.InputSystem.Controls
{
    public class ButtonControl { public bool isPressed => false; public bool wasPressedThisFrame => false; public bool wasReleasedThisFrame => false; }
    public class KeyControl : ButtonControl { }
    public class Vector2Control { public Vector2 ReadValue() => default; }
    public class DeltaControl : Vector2Control { }
}
namespace UnityEngine.InputSystem
{
    using UnityEngine.InputSystem.Controls;
    public enum Key { None, Space, Enter, Tab, A = 15, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z, LeftShift = 51, LeftAlt = 53, RightAlt = 54, LeftCtrl = 55, Escape = 60, F1 = 94, F2, F3, F4, F5, F6, F7, F8, Minus = 200, Equals, NumpadPlus, NumpadMinus, Digit1, Digit2, Digit3, Digit4, Numpad1, Numpad2, Numpad3, Numpad4 }
    public class Keyboard { public static Keyboard current => null; public KeyControl this[Key key] => null; }
    public class Mouse { public static Mouse current => null; public DeltaControl delta => null; public Vector2Control position => null; public Vector2Control scroll => null; public ButtonControl leftButton => null; public ButtonControl rightButton => null; }
}
