namespace Bd2Vacuum;

// 同一次按下与抬起归同一侧；拖着窗口越过边界也不会把抬起交给游戏。
internal sealed class PointerGate
{
    private bool captured;
    public bool Block(bool overPanel, bool pressed, bool held, bool released)
    {
        if (pressed) captured = overPanel;
        var block = captured || overPanel && !held && !released;
        if (!held) captured = false;
        return block;
    }
}
