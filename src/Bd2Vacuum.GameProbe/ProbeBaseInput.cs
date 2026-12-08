using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace Bd2Vacuum.GameProbe;

// 将同一套 Input System 虚拟设备接入游戏现有的 StandaloneInputModule。
// EventSystem 继续负责射线、按下、抬起、拖动和点击分发。
public sealed class ProbeBaseInput : BaseInput
{
    internal UnityInput Owner = null!;
    internal Mouse Mouse = null!;
    internal Keyboard Keyboard = null!;
    internal string Submit = "";
    internal string Cancel = "";

    public override bool mousePresent => true;
    public override Vector2 mousePosition => Mouse.position.ReadValue();
    public override Vector2 mouseScrollDelta => Mouse.scroll.ReadValue();
    public override bool touchSupported => false;
    public override int touchCount => 0;
    public override Touch GetTouch(int index) => default;
    public override float GetAxisRaw(string axisName) => 0;
    public override bool GetButtonDown(string buttonName) =>
        buttonName == Submit ? Keyboard.enterKey.wasPressedThisFrame :
        buttonName == Cancel && Keyboard.escapeKey.wasPressedThisFrame;
    public override bool GetMouseButtonDown(int button) => Button(button)?.wasPressedThisFrame == true;
    public override bool GetMouseButtonUp(int button) => Button(button)?.wasReleasedThisFrame == true;
    public override bool GetMouseButton(int button) => Button(button)?.isPressed == true;
    private UnityEngine.InputSystem.Controls.ButtonControl? Button(int button) => button switch
    {
        0 => Mouse.leftButton, 1 => Mouse.rightButton, 2 => Mouse.middleButton, _ => null
    };
}
