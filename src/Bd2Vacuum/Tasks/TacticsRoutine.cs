namespace Bd2Vacuum;

internal sealed class TacticsRoutine(bool useOnlyCostume = true, int? singleStage = null) : IRoutine
{
    public string Name => "战术教材";
    internal bool UseOnlyCostume { get; } = useOnlyCostume;
    public string? CheckStart(GameFrame frame)
    {
#if BATTLE_PROBE
        if (ProbeMoves != null && !frame.Loading && !frame.Blocked &&
            frame.Tactics is { Board: true, Popup: true, Guide: { } current } popup &&
            singleStage == popup.Stage && current.StageNumbers.Contains(popup.Stage)) return null;
#endif
        if (frame.Loading || frame.Blocked || frame.Tactics is not { Popup: false } state ||
            !state.Board && !(frame.Battle?.WinVisible == true || state.Ready && state.Turn % 2 == 1))
            return "请打开战术教材关卡列表";
        if (state.Guide is not { } guide) return $"没有第 {state.Group} 组的战术攻略";
        if (singleStage is int target)
        {
            if (!guide.StageNumbers.Contains(target)) return $"没有第 {target} 关的攻略";
            return state.Board || state.Ready && state.Stage == target ? null : "请返回教材列表或指定关卡的准备回合";
        }
        if (!state.Board && !guide.StageNumbers.Contains(state.Stage)) return $"没有第 {state.Stage} 关的攻略";
        if (state.Ready && state.Cleared.Contains(state.Stage)) return "当前关卡已通关";
        return state.Board && guide.StageNumbers.All(state.Cleared.Contains) ? "本期关卡均已通关" : null;
    }

#if BATTLE_PROBE
    internal TacticsMove[][]? ProbeMoves { get; init; }
#endif

    public IRoutineSession CreateSession(GameFrame initial, ExecutionSettings settings)
    {
        var guide = initial.Tactics!.Guide!;
#if BATTLE_PROBE
        if (ProbeMoves != null && singleStage is int stage)
        {
            var stages = guide.Stages.ToArray();
            stages[stage - 1] = ProbeMoves;
            guide = guide with { Stages = stages };
        }
#endif
        return new Session(guide, UseOnlyCostume, settings with { }, initial.Tactics, singleStage);
    }

    private sealed class Session(TacticsGuide guide, bool useOnlyCostume, ExecutionSettings settings, TacticsState initial,
        int? singleStage) : IRoutineSession
    {
        public RoutineStatus Status { get; private set; } = new("board", "running", "核对教材进度");
        public bool Finished => Status.Phase is "completed" or "faulted" or "stopped";
        private int stage = initial.Stage, turn = Math.Max(1, initial.Turn), stable;
        private long since, last = -1;
        private string? candidate;
        private bool sending, entered = initial.Stage > 0 && !initial.Popup, exiting;
        private TacticsStep? pending;

        public GameAction? Advance(long now, GameFrame frame)
        {
            if (Finished || sending || frame.Sequence <= last) return null;
            last = frame.Sequence;
            if (since == 0) since = now;
            long limit = pending?.Target is "start" or "enter" or "exit" || Status.State == "tactics.exit"
                ? 120000 : settings.ConfirmationTimeoutMs;
            if (now - since >= limit) { Fail(Status.Message + "，等待超时"); return null; }
            if (frame.Loading || frame.Blocked || frame.Tactics is not { } state) { ResetObservations(); return null; }
            if (state.Group != guide.Group || state.Stage > 0 && state.Stage != stage)
            { Fail("教材期数或关卡已变化"); return null; }
            if (frame.Battle is { LoseVisible: true } or { Result: "BRT_RED_WIN" })
            { Fail($"第 {stage} 关战败"); return null; }
            if (pending != null)
            {
                if (!pending.Confirm(state) && !(pending.Target == "start" && frame.Battle?.WinVisible == true)) return null;
                if (pending.Target == "start" && state.Turn > turn) turn += 2;
                if (pending.Target == "enter") entered = true;
                if (pending.Target == "exit")
                {
                    if (singleStage != null) { Status = new("done", "completed", $"第 {stage} 关已结束"); return null; }
                    stage = 0; turn = 1; entered = exiting = false;
                }
                pending = null;
                since = now;
                ResetObservations();
            }
            TacticsStep? step;
            if (state.Board && !state.Popup && !entered)
            {
                stage = singleStage ?? guide.StageNumbers.FirstOrDefault(i => !state.Cleared.Contains(i));
                if (stage == 0) { Status = new("done", "completed", "本期战术教材均已通关"); return null; }
                step = new("stage:" + stage, "打开关卡", s => s.Popup && s.Stage == stage);
            }
            else if (state.Popup && !entered && state.Stage == stage && stage > 0)
                step = new("enter", "进入战斗", s => !s.Popup && s.Stage == stage && s.Turn > 0);
            else if (entered && !exiting && frame.Battle?.WinVisible == true)
                step = new("exit", "确认通关", s => s.Board && !s.Popup && s.Cleared.Contains(stage));
            else if (entered && !exiting && state.Stage == stage)
            {
                step = TacticsPlanner.DisableAuto(state);
                if (step == null)
                {
                    if (!state.Ready) { ResetObservations(); return null; }
                    if (state.Turn != turn || turn / 2 >= guide.Stages[stage - 1].Length)
                    { Fail($"第 {stage} 关实际回合 {state.Turn} 与攻略不符"); return null; }
                    try { step = TacticsPlanner.Plan(state, guide.Stages[stage - 1][turn / 2], useOnlyCostume); }
                    catch (InvalidOperationException e) { Fail(e.Message); return null; }
                }
            }
            else return null;
            var id = "tactics." + step.Target;
            var prefix = state.Ready ? $"第 {stage} 关 · {turn} 回合" : $"第 {stage} 关";
            Status = new(id, "running", $"{prefix} · {step.Message}");
            if (!RoutineMachine.CanClick(id, frame) ||
                step.Destination != null && !RoutineMachine.CanClick("tactics." + step.Destination, frame))
            { ResetObservations(); return null; }
            if (candidate != id) { candidate = id; stable = 0; }
            if (++stable < settings.StableFrames) return null;
            pending = step;
            sending = true;
            exiting = step.Target == "exit";
            since = now;
            return new GameAction { Kind = step.Destination == null ? "click" : "battleDrag", Target = id,
                Destination = step.Destination == null ? null : "tactics." + step.Destination, Tactics = state };
        }

        public void ActionCompleted(long afterSequence, bool interrupted)
        {
            sending = false;
            last = Math.Max(last, afterSequence);
            ResetObservations();
        }
        public void ResetObservations() { stable = 0; candidate = null; }
        public void Fail(string message) => Status = new("error", "faulted", message);
        public void Stop() => Status = new("stop", "stopped", "已停止战术教材");
    }
}
