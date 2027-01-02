using Bd2Vacuum.Battle;
using Newtonsoft.Json.Linq;

namespace Bd2Vacuum;

internal enum SolverMode { Search, Arrange, Execute }

internal sealed class BattleSolverRoutine(BackgroundWork<FieldPlan> work, Func<int, string> character,
    Func<int, string> costume, Func<int, int> guideCell, SolverSettings options) : IRoutine
{
    public string Name => "战斗求解";
    private int RetryLimit => options.RetryLimit;
    internal SolverMode Mode { get; set; }
    internal bool Executing { get; private set; }
    internal FieldPlan? Plan { get; private set; }
    internal TacticsMove[][] Moves { get; private set; } = [];
    private (int Ui, int Group, int Stage) battleKey;
    internal const string PreparationHint = "请停在野外战斗或战术教材的我方准备界面";
    internal int FirstTurn { get; private set; }

    public string? CheckStart(GameFrame frame) => CheckStart(frame, Mode);

    internal string? CheckStart(GameFrame frame, SolverMode mode)
    {
        if (frame.Loading || frame.Blocked || frame.Tactics is not { Ready: true, Capture: not null } state ||
            state.FieldId == 0 || state.Turn % 2 != 1 || state.Board || state.Popup ||
            (state.Group, state.Stage) is not ((0, 0) or (> 0, > 0))) return PreparationHint;
        if (state.Auto) return "请先关闭自动战斗";
        if (mode == SolverMode.Search && (state.AutoSkill || state.AutoBurst))
        {
            string active = state.AutoSkill && state.AutoBurst ? "自动技能和自动爆发" : state.AutoSkill ? "自动技能" : "自动爆发";
            return $"仅求解需关闭{active}";
        }
        if (state.Units.Length == 0 || state.Units.Select(u => u.Key).Distinct().Count() != state.Units.Length ||
            state.Units.Where(u => !u.Pet).GroupBy(u => u.Name).Any(g => g.Count() > 1))
            return "我方阵容为空或有同名角色";
        return null;
    }

    internal bool Current(TacticsState state) => battleKey == state.BattleKey && state.Ready && state.Turn == FirstTurn &&
        Plan is { Turns.Length: > 0 } && Plan.Turns[0].Matches(state) && RespectsLocks(state, 0);

    private bool RespectsLocks(TacticsState state, int round)
    {
        var planned = Moves[round];
        return (options.Reorder || planned.Select(m => m.Name).SequenceEqual(state.Units.Select(u => u.Name))) &&
            (options.Reposition || planned.All(m => state.Units.Any(u => u.Name == m.Name && u.Cell == m.Cell)));
    }

    public IRoutineSession CreateSession(GameFrame initial, ExecutionSettings settings)
    {
        var state = initial.Tactics!;
        var mode = Mode;
        Mode = SolverMode.Search;
        Executing = mode != SolverMode.Search;
        if (mode == SolverMode.Search) return BeginSearch(state);
        if (state.AutoSkill || state.AutoBurst)
            return new Execute(this, state.BattleKey, mode == SolverMode.Arrange, settings, null, state.Turn);
        var snapshot = state.Capture!();
        var search = Current(state) && Plan!.Turns[0].Evidence.Matches(TurnEvidence.Capture(snapshot, state.Turn))
            ? null : BeginSearch(state, snapshot: snapshot);
        return new Execute(this, state.BattleKey, mode == SolverMode.Arrange, settings, search);
    }

    private Search BeginSearch(TacticsState state, int attempt = 0, FieldMove[][]? tried = null, JObject? snapshot = null,
        FieldMove[][]? remaining = null)
    {
        Plan = null;
        Moves = [];
        battleKey = state.BattleKey;
        FirstTurn = state.Turn;
        work.Dispose();
        return new Search(this, snapshot ?? state.Capture!(), work, options, state.Turn, attempt, tried, remaining);
    }

    private void Publish(FieldPlan plan)
    {
        Moves = plan.Turns.Select(t => t.Moves.Select(m => new TacticsMove(character(m.Character), guideCell(m.Cell),
            m.Costume switch { -1 => "repel", 0 => "damage", _ => "skills" },
            m.Costume <= 0 || m.Pet ? null : costume(m.Costume), m.Pet, m.Burst, m.Pet ? m.Character : 0, m.PetBattleId)).ToArray()).ToArray();
        Plan = plan;
    }

    private abstract class Session(string message) : IRoutineSession
    {
        public RoutineStatus Status { get; protected set; } = new("solver", "running", message);
        public bool Finished => Status.Phase != "running";
        public abstract GameAction? Advance(long now, GameFrame frame);
        public virtual void ActionCompleted(long afterSequence, bool interrupted) { }
        public virtual void ResetObservations() { }
        public void Fail(string message) => Status = new("error", "faulted", message);
        protected void Done(string message) => Status = new("done", "completed", message);
        public void Stop() => Status = new("stop", "stopped", "已停止战斗求解");
    }

    private sealed class Search(BattleSolverRoutine owner, JObject snapshot, BackgroundWork<FieldPlan> job,
        SolverSettings settings, int turn, int attempt, FieldMove[][]? tried, FieldMove[][]? remaining)
        : Session("正在搜索胜局")
    {
        internal bool NoSolution { get; private set; }
        internal JObject? ChangedSnapshot { get; private set; }
        internal FieldMove[][]? Remaining => remaining;
        public override GameAction? Advance(long now, GameFrame frame)
        {
            if (Finished) return null;
            if (now >= settings.Seconds * 1000L) { Fail("求解超时"); return null; }
            if (frame.Tactics is not { Ready: true } state || state.Turn != turn || state.BattleKey != owner.battleKey)
            { Fail("已离开当前准备界面"); return null; }
            try
            {
                var result = job.Get("battle", token => FieldPlan.Solve(snapshot, token, settings, turn, attempt, tried, now, remaining));
                if (result == null) return null;
                var current = state.Capture?.Invoke();
                if (current == null || (result.Turns.Length > 0
                    ? !result.Turns[0].Matches(state) || !result.Turns[0].Evidence.Matches(TurnEvidence.Capture(current, turn))
                    : !JToken.DeepEquals(snapshot, current)))
                {
                    if (current != null && !JToken.DeepEquals(snapshot, current)) ChangedSnapshot = current;
                    Fail("战斗盘面发生变化，请重新求解");
                    return null;
                }
                owner.Publish(result);
                if (result.Turns.Length == 0) { NoSolution = true; Fail("搜索范围内未找到胜局"); }
                else Done($"找到胜局 · 我方行动 {result.Turns.Length} 回合");
            }
            catch (NotSupportedException error) { Fail(error.Message); }
            return null;
        }
    }

    private sealed class Execute(BattleSolverRoutine owner, (int Ui, int Group, int Stage) key, bool arrange,
        ExecutionSettings settings, Search? initial, int prepareTurn = 0)
        : Session(initial == null ? "正在核对战斗盘面" : "正在搜索胜局")
    {
        private int round, stable;
        private long since, last = -1;
        private string? candidate;
        private TacticsStep? pending;
        private Search? search = initial;
        private bool submittedRound;
        private FieldTurn? submission;
        private int retries, failedTurn, resumeTurn;
        private readonly Dictionary<int, List<FieldTurn>> submittedTurns = new();
        private string? menu;
        private FieldUnit[]? failedOpening;
        private JToken? observedBoard;

        private bool StableBoard(JToken board, int required)
        {
            if (required == 1) return true;
            if (!JToken.DeepEquals(observedBoard, board))
            {
                observedBoard = board.DeepClone();
                stable = 0;
            }
            return ++stable >= required;
        }

        private static FieldUnit[] Enemies(TacticsState state) => state.Fighters.Where(u => !u.Ally && !u.Destructible)
            .OrderBy(u => u.Cell).ToArray();

        private GameAction? Prepare(long now, GameFrame frame)
        {
            if (now - since >= settings.ConfirmationTimeoutMs)
            { Fail(Status.Message + "，等待超时"); return null; }
            if (frame.Loading || frame.Blocked || frame.Tactics is not { Ready: true } state)
            { ResetObservations(); return null; }
            if (state.BattleKey != key || state.Turn != prepareTurn || state.Auto)
            { Fail("战斗、回合或自动战斗设置已变化"); return null; }
            if (pending != null)
            {
                if (!pending.Confirm(state)) return null;
                pending = null;
                since = now;
                ResetObservations();
            }
            if (TacticsPlanner.DisableAuto(state) is { } step) return Issue(now, frame, state, step);
            if (owner.CheckStart(frame) is { } error) { Fail(error); return null; }
            // 切换自动技能会改变已预约动作和 SP，必须用确认后的盘面重新求解。
            prepareTurn = 0;
            since = now;
            search = owner.BeginSearch(state);
            Status = search.Status;
            return null;
        }

        private void Replan(long now, TacticsState state, JObject? snapshot = null, Search? previous = null)
        {
            // 同一准备回合的盘面刷新沿用求解时限和剩余指令，按新盘面重新筛选重试记录。
            if (previous == null) since = now;
            var remaining = round > 0 && state.Turn == owner.FirstTurn + round * 2 && owner.Plan is { } plan &&
                round < plan.Turns.Length ? plan.Turns.Skip(round).Select(t => t.Moves).ToArray() : previous?.Remaining;
            round = 0;
            // 只对本场同回合、同盘面已经实际提交过的行动让位。后台任务只拿纯数据。
            snapshot ??= state.Capture!();
            FieldMove[][]? tried = null;
            if (retries > 0 && submittedTurns.TryGetValue(state.Turn, out var history))
            {
                var actual = TurnEvidence.Capture(snapshot, state.Turn);
                tried = history.Where(t => t.Matches(state) && t.Evidence.Matches(actual)).Select(t => t.Moves).ToArray();
            }
            search = owner.BeginSearch(state, retries, tried, snapshot, remaining);
            Status = new("solver", "running", $"第 {state.Turn} 回合 · 重新求解");
            ResetObservations();
        }

        private GameAction? RetryMenu(long now, GameFrame frame)
        {
            if (now - since >= (menu == "wait" ? 30000 : settings.ConfirmationTimeoutMs))
            {
                Fail(menu == "wait" && failedOpening != null ? "未确认敌方预约变化，已停止" : "重新挑战等待超时，已停止");
                return null;
            }
            if (frame.Loading || frame.Blocked || frame.Tactics is not { } state)
            { ResetObservations(); return null; }
            if (state.BattleKey != key || state.Auto || state.AutoSkill || state.AutoBurst)
            { Fail("战斗或自动设置已变化"); return null; }
            if (menu == "wait")
            {
                if (!state.Ready || failedOpening == null && state.Turn == failedTurn)
                { ResetObservations(); return null; }
                if (state.Turn != resumeTurn || owner.CheckStart(frame) != null)
                { Fail("重新挑战后的准备回合与预期不符"); return null; }
                JObject? snapshot = null;
                if (failedOpening != null)
                {
                    // 首回合重开前后回合号相同。只接受与准备界面一致、连续稳定且可支付的不同预约。
                    var current = Enemies(state);
                    if (!current.Select(u => (u.Cell, u.Character)).SequenceEqual(failedOpening.Select(u => (u.Cell, u.Character))) ||
                        current.Select(u => u.Reservation).SequenceEqual(failedOpening.Select(u => u.Reservation)) ||
                        owner.Plan?.ValidOpening(current, state.RedSp) != true)
                    { ResetObservations(); return null; }
                    snapshot = state.Capture!();
                    var red = snapshot["board"]?["red"];
                    if ((int?)red?["sp"] != state.RedSp || red?["units"] is not JArray units ||
                        !units.Where(u => (bool?)u["destructible"] != true).OrderBy(u => (int?)u["cell"])
                            .Select(u => ((int?)u["cell"], (int?)u["character"], (int?)u["action"]))
                            .SequenceEqual(current.Select(u => ((int?)u.Cell, (int?)u.Character, (int?)u.Reservation))))
                    { ResetObservations(); return null; }
                    if (!StableBoard(snapshot["board"]!, Math.Max(2, settings.StableFrames))) return null;
                }
                retries++;
                failedOpening = null;
                menu = null;
                Replan(now, state, snapshot);
                return null;
            }
            if (state.Turn != failedTurn) { Fail("重新挑战前回合已变化"); return null; }
            if (menu == "pause" && !state.Ready) return null;
            string id = menu == "choose" ? failedOpening == null && RoutineMachine.CanClick("tactics.previous", frame)
                ? "tactics.previous" : "tactics.restart" : "tactics." + menu;
            Status = new(id, "running", $"重新挑战 {retries + 1}/{owner.RetryLimit}");
            if (!RoutineMachine.CanClick(id, frame)) { ResetObservations(); return null; }
            if (candidate != id) { stable = 0; candidate = id; }
            if (++stable < settings.StableFrames) return null;
            menu = menu switch { "pause" => "retry", "retry" => "choose", _ => "wait" };
            if (menu == "wait") resumeTurn = id == "tactics.previous" ? failedTurn - 2 : 1;
            since = now;
            return new GameAction { Kind = "click", Target = id, Tactics = state };
        }

        public override GameAction? Advance(long now, GameFrame frame)
        {
            if (Finished || frame.Sequence <= last) return null;
            last = frame.Sequence;
            if (since == 0) since = now;
            bool submitted = pending?.Target == "start";
            if (submitted && frame.Battle is { WinVisible: true } or { Result: "BRT_BLUE_WIN" })
            { Done("战斗胜利"); return null; }
            if (frame.Battle is { LoseVisible: true } or { Result: "BRT_RED_WIN" })
            { Fail("战斗失败"); return null; }
            if (prepareTurn != 0) return Prepare(now, frame);
            if (menu != null) return RetryMenu(now, frame);
            if (search != null)
            {
                search.Advance(now - since, frame);
                if (!search.Finished) return null;
                if (submittedRound && search.ChangedSnapshot is { } current && !frame.Blocked && !frame.Loading &&
                    frame.Tactics is { AutoSkill: false, AutoBurst: false } live && owner.CheckStart(frame) == null)
                {
                    Replan(now, live, current, search);
                    return null;
                }
                since = now;
                if (search.Status.Phase != "completed")
                {
                    bool restart = owner.FirstTurn == 1 && key.Group == 0 && owner.Plan?.VariableOpening != null;
                    if (!search.NoSolution || arrange || !restart && (!submittedRound || owner.FirstTurn <= 1) ||
                        owner.CheckStart(frame) != null)
                    { Fail(search.Status.Message); return null; }
                    if (retries >= owner.RetryLimit)
                    {
                        Fail(retries == 0 ? search.Status.Message : $"未找到胜局，已达到重新挑战上限 {retries} 次");
                        return null;
                    }
                    if (restart)
                    {
                        failedOpening = Enemies(frame.Tactics!);
                        if (failedOpening.Length == 0) { Fail(search.Status.Message); return null; }
                    }
                    failedTurn = owner.FirstTurn;
                    search = null;
                    menu = "pause";
                    return RetryMenu(now, frame);
                }
                search = null;
            }
            if (now - since >= (submitted ? 120000 : settings.ConfirmationTimeoutMs))
            { Fail(Status.Message + "，等待超时"); return null; }
            if (frame.Blocked || frame.Loading || frame.Tactics is not { Ready: true } state)
            { ResetObservations(); return null; }
            if (state.BattleKey != key || state.Auto || state.AutoSkill || state.AutoBurst)
            { Fail("战斗或自动设置已变化"); return null; }
            JObject? ready = null;
            if (pending != null)
            {
                if (!pending.Confirm(state)) { ResetObservations(); return null; }
                if (submitted)
                {
                    // 刚进入准备界面时，阵亡、召唤物退场和预约可能还在更新。
                    if (state.Capture == null) { Fail("无法核对本回合盘面"); return null; }
                    ready = state.Capture();
                    if (!StableBoard(ready, settings.StableFrames)) return null;
                    int turn = owner.FirstTurn + round * 2;
                    if (!submittedTurns.TryGetValue(turn, out var history)) submittedTurns[turn] = history = [];
                    history.Add(submission ?? throw new InvalidOperationException("缺少已提交的回合记录"));
                    submission = null;
                    round++;
                    submittedRound = true;
                }
                pending = null;
                since = now;
                ResetObservations();
            }
            if (state.Turn != owner.FirstTurn + round * 2)
            { Fail("战斗回合与预测不符，已停止提交"); return null; }
            if (round >= owner.Moves.Length || !owner.Plan!.Turns[round].Matches(state) || !owner.RespectsLocks(state, round))
            {
                if (!submitted || owner.CheckStart(frame) != null) { Fail("战斗盘面已变化，请重新求解"); return null; }
                Replan(now, state, ready);
                return null;
            }
            // 只在进入下一准备回合时核对，布阵期间换位造成的光环变化不使方案失效。
            if (ready != null && !owner.Plan.Turns[round].Evidence.Matches(TurnEvidence.Capture(ready, state.Turn)))
            {
                Replan(now, state, ready);
                return null;
            }
            // 首次确认唯一新实例后，后续布阵、提交与重试均使用同一战斗编号。
            var turnPlan = owner.Plan.Turns[round];
            var bound = turnPlan.BindInstances(state);
            if (!ReferenceEquals(bound, turnPlan))
            {
                owner.Plan.Turns[round] = bound;
                var moves = owner.Moves[round];
                for (int i = 0; i < moves.Length; i++)
                    if (moves[i].Pet) moves[i] = moves[i] with { PetBattleId = bound.Moves[i].PetBattleId };
            }
            var step = TacticsPlanner.Plan(state, owner.Moves[round], false);
            if (arrange && step.Target == "start") { Done("已应用本回合，等待手动提交"); return null; }
            return Issue(now, frame, state, step);
        }

        private GameAction? Issue(long now, GameFrame frame, TacticsState state, TacticsStep step)
        {
            string id = "tactics." + step.Target;
            string? destination = step.Destination == null ? null : "tactics." + step.Destination;
            Status = new(id, "running", $"第 {state.Turn} 回合 · {step.Message}");
            if (!RoutineMachine.CanClick(id, frame) || destination != null && !RoutineMachine.CanClick(destination, frame))
            { ResetObservations(); return null; }
            if (candidate != id) { stable = 0; candidate = id; }
            if (++stable < settings.StableFrames) return null;
            if (step.Target == "start") submission = owner.Plan!.Turns[round];
            pending = step;
            since = now;
            return new GameAction { Kind = destination == null ? "click" : "battleDrag", Target = id,
                Destination = destination, Tactics = state };
        }

        public override void ActionCompleted(long afterSequence, bool interrupted)
        {
            if (interrupted && menu != null) Fail("重新挑战操作中断，已停止");
            if (interrupted) pending = null;
            last = Math.Max(last, afterSequence);
            ResetObservations();
        }
        public override void ResetObservations() { stable = 0; candidate = null; observedBoard = null; }
    }
}
