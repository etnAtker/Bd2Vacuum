using Bd2Vacuum;
using Bd2Vacuum.Protocol;

internal sealed class Scenario(RoutineDefinition definition, Observation state)
{
    public RoutineMachine Machine { get; } = new(definition, new());
    public Observation State { get; } = state;
    public long NowMs { get; private set; }
    public List<string> Actions { get; } = [];
    public string? Tick()
    {
        State.Sequence++; NowMs += 100;
        var action = Machine.Advance(NowMs, State)?.Target;
        if (action != null) Actions.Add(action);
        return action;
    }
    public string? NextAction(int observations = 25)
    {
        for (var index = 0; index < observations && !Machine.Finished; index++)
            if (Tick() is { } action) return action;
        return null;
    }
    public void ExpectAction(string expected)
    {
        var actual = NextAction();
        if (actual != expected) throw new Exception($"预期动作 {expected}，实际 {actual ?? "无"}；{Machine.Status}");
    }
    public void WaitState(string expected)
    {
        for (var index = 0; index < 30; index++)
        {
            if (Machine.Status.State == expected && Machine.Status.Phase is "running" or "completed") return;
            if (Machine.Finished) break;
            if (Tick() is { } action) throw new Exception($"等待阶段 {expected} 时意外点击 {action}");
        }
        throw new Exception($"未到达阶段 {expected}；{Machine.Status}");
    }
    public void Pump(int observations)
    {
        for (var index = 0; index < observations; index++)
            if (Tick() is { } action) throw new Exception("等待期间意外点击：" + action);
    }
    public void Complete(bool interrupted = false, long? afterSequence = null) =>
        Machine.ActionCompleted(afterSequence ?? State.Sequence, interrupted);
    public void Show(params string[] targets)
    {
        State.Ui.Clear();
        foreach (var target in targets) State.Ui[target] = new() { Clickable = true };
    }
}
