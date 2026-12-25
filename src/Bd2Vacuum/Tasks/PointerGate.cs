namespace Bd2Vacuum;

// 同一次按下与抬起归同一侧；拖着窗口越过边界也不会把抬起交给游戏。
internal sealed class PointerGate
{
    private bool captured;
    public bool Block(bool overPanel, bool pressed, bool held, bool released)
    {
        if (pressed && overPanel) captured = true;
        var block = captured || overPanel && !held && !released;
        if (!held) captured = false;
        return block;
    }
}

// 战场独立轮询按键，UI 收到抬起时战场可能还没有读到。中断后只补一次屏外抬起。
internal sealed class GridPointer
{
    private GameAction? pressed;
    public bool Cancelled { get; private set; }

    public void Sample(GameAction? action, bool down, bool up)
    {
        Cancelled = pressed != null && pressed != action;
        if (Cancelled || up) pressed = null;
        else if (down) pressed = action;
    }
}
