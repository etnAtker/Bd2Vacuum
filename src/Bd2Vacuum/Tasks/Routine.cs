namespace Bd2Vacuum;

public interface IRoutine
{
    string Name { get; }
    string? CheckStart(GameFrame observation);
    IRoutineSession CreateSession(GameFrame initial, ExecutionSettings settings);
}

public interface IRoutineSession
{
    RoutineStatus Status { get; }
    bool Finished { get; }
    GameAction? Advance(long now, GameFrame observation);
    void ActionCompleted(long afterSequence, bool interrupted);

    void ResetObservations();
    void Fail(string message);
    void Stop();
}

public record RoutineStatus(string State, string Phase, string Message);
public sealed record RoutineDefinition(string Start, IReadOnlyDictionary<string, StateDefinition> States);
public sealed record StateDefinition(string Id, string Name, bool Finish, long TimeoutMs, IReadOnlyList<Transition> Transitions);
public sealed record Transition(string To, Func<GameFrame, bool> When, string? Click = null,
    Func<GameFrame, bool>? Confirm = null);

// 可选的 C# 状态机执行实现。任务自行定义状态、条件和业务范围，界面独立展示业务进度。
public sealed class RoutineMachine : IRoutineSession
{
    private readonly RoutineDefinition definition;
    private readonly ExecutionSettings settings;
    private readonly Func<GameFrame, string?>? checkScope;
    private readonly Dictionary<Func<GameFrame, bool>, int> consecutive = new(new ConditionComparer());
    private sealed class ConditionComparer : IEqualityComparer<Func<GameFrame, bool>>
    {
        public bool Equals(Func<GameFrame, bool>? x, Func<GameFrame, bool>? y) => ReferenceEquals(x, y);
        public int GetHashCode(Func<GameFrame, bool> condition) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(condition);
    }
    private StateDefinition current;
    private Transition? pending;
    private bool actionInFlight;
    private bool interrupted;
    private int attempts;
    private long stateSince, pendingSince, lastSequence = -1;
    public RoutineStatus Status { get; private set; }
    public bool Finished => Status.Phase is "completed" or "faulted" or "stopped";

    public RoutineMachine(RoutineDefinition definition, ExecutionSettings settings, Func<GameFrame, string?>? checkScope = null)
    {
        settings.Validate();
        this.definition = definition; this.settings = settings with { }; this.checkScope = checkScope;
        current = definition.States[definition.Start];
        Status = new(current.Id, current.Finish ? "completed" : "running", current.Name);
    }

    public GameAction? Advance(long now, GameFrame observation)
    {
        if (Finished) return null;
        if (checkScope?.Invoke(observation) is { } error) { Fail(error); return null; }
        if (actionInFlight) return null;
        if (stateSince == 0) stateSince = now;
        if (pending != null && now - pendingSince >= settings.ConfirmationTimeoutMs)
        { Fail("动作后的状态确认超时"); return null; }
        if (now - stateSince >= current.TimeoutMs) { Fail("任务节点等待超时"); return null; }
        if (lastSequence >= observation.Sequence) return null;
        lastSequence = observation.Sequence;
        if (pending != null)
        {
            // 先确认业务是否已推进，避免按下时已经生效的动作被重复执行。
            if ((pending.Confirm != null || !interrupted) && Satisfied(pending.Confirm, observation))
            {
                current = definition.States[pending.To]; pending = null; stateSince = now; consecutive.Clear();
                interrupted = false; attempts = 0;
                Status = new(current.Id, current.Finish ? "completed" : "running", current.Name);
                return null;
            }
            if (!interrupted) return null;
            if (pending.Click == null || !CanClick(pending.Click, observation))
            { consecutive.Remove(pending.When); return null; }
            if (!Satisfied(pending.When, observation)) return null;
            if (attempts >= 3) { Fail("点击连续被打断，已达到 3 次尝试上限"); return null; }
            attempts++; interrupted = false; actionInFlight = true; consecutive.Clear();
            Status = new(current.Id, "confirming", $"重试 {attempts}/3 · {definition.States[pending.To].Name}");
            return new() { Kind = "click", Target = pending.Click };
        }
        foreach (var transition in current.Transitions)
        {
            if (!Satisfied(transition.When, observation)) continue;
            if (transition.Click is { } target && !CanClick(target, observation)) continue;
            pending = transition; pendingSince = now; consecutive.Clear(); actionInFlight = transition.Click != null;
            interrupted = false; attempts = actionInFlight ? 1 : 0;
            var next = definition.States[transition.To];
            Status = new(current.Id, "confirming", next.Finish ? "确认完成状态" : $"确认中 · {next.Name}");
            return transition.Click == null ? null : new() { Kind = "click", Target = transition.Click };
        }
        return null;
    }
    public void ActionCompleted(long afterSequence = -1, bool interrupted = false)
    {
        actionInFlight = false; lastSequence = Math.Max(lastSequence, afterSequence); consecutive.Clear();
        this.interrupted = interrupted;
        if (interrupted) Status = new(current.Id, "confirming", "点击中断，等待重试");
    }
    public void ResetObservations() => consecutive.Clear();
    public void Fail(string message) { actionInFlight = false; Status = new(current.Id, "faulted", message); }
    public void Stop() => Status = new(current.Id, "stopped", "已停止");
    public static bool CanClick(string target, GameFrame observation) => !observation.Loading && !observation.Blocked &&
        !UiTarget.IsScrollArea(target) && observation.TryTarget(target, out var ui) && ui.Clickable;
    public static bool CanDrag(string target, GameFrame observation) => !observation.Loading && !observation.Blocked &&
        observation.TryTarget(target, out var ui) && ui.Draggable;
    public static bool Absent(string target, GameFrame observation) => !observation.Loading && !observation.Blocked &&
        !observation.Has(target);
    private bool Satisfied(Func<GameFrame, bool>? condition, GameFrame observation)
    {
        if (condition == null) return true;
        var count = condition(observation) ? consecutive.GetValueOrDefault(condition) + 1 : 0;
        consecutive[condition] = count;
        return count >= settings.StableFrames;
    }
}
