using UnityEngine;
using UnityEngine.EventSystems;

namespace Bd2Vacuum.Game;

// 只改变游戏 UI 模块读到的输入。OnGUI 始终接收 Unity 自身的 GUI 事件。
public sealed class GameInputBridge : BaseInput
{
    internal UnityInput Owner = null!;
    internal BaseInput? Original;
    private int gateFrame = -1;
    private bool blocked;
    private readonly PointerGate gate = new();
    internal bool Blocked
    {
        get
        {
            if (gateFrame == Time.frameCount) return blocked;
            gateFrame = Time.frameCount;
            bool down = false, held = false, up = false;
            for (var i = 0; i < 3; i++)
            {
                down |= Input.GetMouseButtonDown(i);
                held |= Input.GetMouseButton(i);
                up |= Input.GetMouseButtonUp(i);
            }
            return blocked = !Application.isFocused || gate.Block(Owner.OverPanel(Input.mousePosition), down, held, up);
        }
    }

    public override bool mousePresent => Owner.VirtualPointer || (Original != null ? Original.mousePresent : base.mousePresent);
    public override Vector2 mousePosition => Owner.VirtualPointer ? Owner.VirtualMouse.position.ReadValue() :
        Blocked ? new Vector2(-100, -100) : Original != null ? Original.mousePosition : base.mousePosition;
    internal bool WheelBlocked => Owner.VirtualPointer || Blocked || Owner.OverPanel(Input.mousePosition);
    public override Vector2 mouseScrollDelta => WheelBlocked ? Vector2.zero :
        Original != null ? Original.mouseScrollDelta : base.mouseScrollDelta;
    public override float GetAxisRaw(string name) => Owner.KeyboardBlocked ? 0 :
        Original != null ? Original.GetAxisRaw(name) : base.GetAxisRaw(name);
    public override bool GetButtonDown(string name) => Owner.VirtualButton(name) ||
        !Owner.KeyboardBlocked && (Original != null ? Original.GetButtonDown(name) : base.GetButtonDown(name));
    public override bool GetMouseButtonDown(int button) => Owner.VirtualPointer
        ? button == 0 && Owner.VirtualMouse.leftButton.wasPressedThisFrame
        : !Blocked && (Original != null ? Original.GetMouseButtonDown(button) : base.GetMouseButtonDown(button));
    public override bool GetMouseButtonUp(int button) => Owner.CancelPointer && button == 0 || (Owner.VirtualPointer
        ? button == 0 && Owner.VirtualMouse.leftButton.wasReleasedThisFrame
        : !Blocked && (Original != null ? Original.GetMouseButtonUp(button) : base.GetMouseButtonUp(button)));
    public override bool GetMouseButton(int button) => Owner.VirtualPointer
        ? button == 0 && Owner.VirtualMouse.leftButton.isPressed
        : !Blocked && (Original != null ? Original.GetMouseButton(button) : base.GetMouseButton(button));
}
