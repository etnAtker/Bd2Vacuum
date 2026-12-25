using Bd2Vacuum.Battle;
using BattleScenario = Bd2Vacuum.Replay.Scenario;
using Newtonsoft.Json.Linq;

namespace Bd2Vacuum;

internal sealed record FieldUnit(bool Ally, int Character, int Costume, int Cell, long Hp, bool Destructible = false,
    int Reservation = 0);
internal sealed record FieldMove(int Character, int Cell, int Costume, int Burst, bool Pet, int PetBattleId = 0);
internal sealed record FieldTurn(int Sp, int RedSp, FieldUnit[] Fighters, FieldMove[] Moves)
{
    internal bool Matches(TacticsState state) => Sp == state.Sp && RedSp == state.RedSp &&
        Fighters.Length == state.Fighters.Length && Fighters.GroupBy(u => u).All(g => state.Fighters.Count(u => u == g.Key) == g.Count()) &&
        // 后续回合新入场的同号召唤物尚无实机编号，此时重新取盘面绑定，不按队列位置猜测。
        Moves.Where(m => m.Pet).All(m => state.Units.Count(u => u.Pet && u.Id == m.Character &&
            (m.PetBattleId == 0 || u.BattleId == m.PetBattleId)) == 1);
}

internal sealed record FieldPlan(FieldTurn[] Turns, string[] Notices)
{
    public bool Critical { get; init; }
    internal static FieldPlan Solve(JObject snapshot, CancellationToken token, SolverSettings options, int turn,
        int attempt = 0)
    {
        token.ThrowIfCancellationRequested();
        var blue = snapshot["board"]!["blue"]!;
        var cells = blue["units"]!.ToDictionary(u => (int)u["id"]!, u => (int)u["cell"]!);
        int[] orderIds = blue["order"]!.Values<int>().ToArray();
        var scenario = BattleScenario.Extract(new JObject(), snapshot, snapshot);
        if (scenario.Rules is not { Width: 3, Cells: 12 })
            throw new NotSupportedException("仅支持每方 3 × 4 格的战场");
        var data = scenario.Data;
        var roster = data["blue"]!["units"]!.Concat(data["red"]!["units"]!).ToDictionary(u => (int)u["id"]!);
        var history = new Dictionary<(int Actor, int Costume), int>();
        var active = new List<Buff>();
        if (turn > 1 || roster.Values.Any(u => u["buffs"]!.Any()))
        {
            // 同一角色的备用服装独立冷却。局部编号只在这份快照内有效。
            var ids = roster.Where(p => (int?)p.Value["battleId"] > 0)
                .ToDictionary(p => (int)p.Value["battleId"]!, p => p.Key);
            foreach (var u in roster.Values)
            {
                int id = (int)u["id"]!;
                if (u["buffs"]!.Any())
                {
                    if (u["baseStats"] is not JObject basis)
                        throw new NotSupportedException("盘面仍有持续效果，缺少基础属性");
                    foreach (var b in u["buffs"]!)
                    {
                        if (b["source"] == null || !ids.TryGetValue((int)b["source"]!, out int source))
                            throw new NotSupportedException("无法确认持续效果来源");
                        if ((long?)b["maxShield"] > 0 && b["shield"] == null)
                            throw new NotSupportedException($"角色 {id} 缺少护盾剩余值");
                        var effect = new Effect((int)b["id"]!, 0, (double)b["value"]!, (int)b["duration"]!);
                        active.Add(new Buff(effect, source, id, (int)b["elapsed"]!, (int)b["stacks"]!,
                            (long?)b["shield"] ?? 0, Dodges: (int?)b["dodges"] ?? 0, MaxShield: (long?)b["maxShield"] ?? 0));
                    }
                    u["stats"] = basis;
                    u["buffs"] = new JArray();
                }
                if (u["skillTurns"] is not JObject records)
                    throw new NotSupportedException($"角色 {id} 缺少技能使用记录，无法核对冷却");
                foreach (var entry in records.Properties())
                    history.Add((id, int.Parse(entry.Name)), (int)entry.Value);
                u["skillTurns"] = new JObject();
            }
        }
        if (!options.Burst)
            foreach (var u in data["blue"]!["units"]!) u["rules"]!["bursts"] = new JArray();
        var notices = new List<string>();
        Encounter battle;
        Solution? solution;
        int? criticalSeed = null;
        string? singleTurn = !options.Reposition || !options.Reorder ? "已固定站位或顺序" : null;
        Encounter? complete = null;
        var death = scenario.Rules.DeathTime;
        if (death != null && death.Level(turn) > 0)
            notices.Add($"双方增伤降防 {death.Level(turn)} 层 · 第 {death.StartTurn} 回合起");
        bool needsFull = active.Any(b => b.Effect.Id != death?.Id) || blue["units"]!.Any(u => (bool?)u["pet"] == true);
        if (needsFull && singleTurn != null)
            throw new NotSupportedException("固定站位或顺序时无法续算持续效果或召唤物");
        if (singleTurn == null)
        {
            try { complete = scenario.Encounter(turn, history, active) with { AllowDeaths = options.AllowCasualties }; }
            catch (NotSupportedException error) when (!needsFull) { singleTurn = error.Message; }
        }
        void CheckStats(Encounter encounter)
        {
            if (active.Count > 0)
            {
                var restored = BattleSequence.Initial(encounter).Units.ToDictionary(u => u.Id);
                foreach (var u in snapshot["board"]!.SelectTokens("*.units[*]").Where(u => u["buffs"]!.Any()))
                {
                    var unit = restored[(int)u["id"]!];
                    var stats = u["stats"]!;
                    bool Diff(string name, double value) => Math.Abs((double)stats[name]! - value) > 0.000001;
                    if (Diff("CST_PHYSICALDAMAGE", unit.Physical) || Diff("CST_MAGICDAMAGE", unit.Magic) ||
                        Diff("CST_PHYSICALDEFENSE", unit.Defense) || Diff("CST_MAGICDEFENSE", unit.MagicDefense) ||
                        Diff("CST_CRITICALCHANCE", unit.CritChance) || Diff("CST_CRITICALDAMAGERATE", unit.CritDamage) ||
                        Diff("CST_ELEMENT_DAMAGE", unit.ElementDamage) || Diff("CST_ELEMENT_RESISTANCE", unit.Resistance))
                        throw new NotSupportedException($"角色 {unit.Id} 的持续效果与实战属性不符");
                }
            }
        }

        if (complete != null)
        {
            battle = complete with { AllowPlayerCritical = options.AllowCritical };
            CheckStats(battle);
            var result = FormationTrials.Solve(battle, token, attempt);
            solution = result?.Plan;
            criticalSeed = result?.CriticalSeed;
            if (result is { CriticalSeed: not null })
                notices.Add($"模拟获胜 {result.Wins}/{result.Samples} 次");
        }
        else
        {
            notices.Add("仅搜索本回合击杀 · " + singleTurn);
            var blocked = new List<int>();
            var cooling = new HashSet<int>();
            foreach (var u in data["blue"]!["units"]!.ToArray())
            {
                int id = (int)u["id"]!;
                if ((long)u["hp"]! == 0) { blocked.Add(cells[id]); u.Remove(); continue; }
                if (u["skill"] != null && history.TryGetValue((id, (int)u["costume"]!), out int used) &&
                    used + (int)u["skill"]!["Cooldown"]! > turn) cooling.Add(id);
            }
            battle = scenario.OpeningOnly(notices, cooling) with { AllowDeaths = options.AllowCasualties, FirstTurn = turn };
            if (!options.Reposition || !options.Reorder)
                battle = battle with { Allies = battle.Allies.OrderBy(u => Array.IndexOf(orderIds, u.Id))
                    .Select(u => u with { Cell = cells[u.Id] }).ToArray() };
            if (active.Count > 0)
            {
                battle = BattleSequence.Resume(battle, active);
                CheckStats(battle);
            }
            solution = OpeningSearch.Solve(battle, token, options.Reposition, options.Reorder, blocked.ToArray());
        }
        if (solution == null) return new FieldPlan([], notices.ToArray());
        BattleSequence.VerifyVictory(battle, solution.Orders, criticalSeed);
        var critical = criticalSeed is int seed ? new Random(seed) : null;
        var turns = new List<FieldTurn>();
        var board = BattleSequence.Initial(battle);
        int Character(int id) => battle.PetFor(id, board)?.Character ?? (int)roster[id]["character"]!;
        int Costume(int id) => battle.PetFor(id, board)?.Skill.Costume ?? (int)roster[id]["costume"]!;
        foreach (var order in solution.Orders)
        {
            int number = battle.FirstTurn + turns.Count * 2;
            var attack = BattleSequence.Advance(battle, board, number, order, critical);
            var fighters = board.Units.Where(u => u.Hp > 0).Select(u =>
            {
                bool ally = battle.Allies.Any(a => a.Id == u.Id) || battle.PetFor(u.Id, board) != null;
                var spawn = u.Spawned ? board.Spawns.FirstOrDefault(s => s.Unit.Id == u.Id) : null;
                return new FieldUnit(ally, spawn?.Character ?? Character(u.Id), spawn?.Skill.Costume ?? Costume(u.Id),
                    ally ? -1 : u.Cell, u.Hp, u.OnDestroyed != null,
                    ally ? 0 : u.OnDestroyed != null || battle.Opposing.Length == 0 ? (int)roster[u.Id]["action"]! : attack.RedReservations![u.Id]);
            }).ToArray();
            var moves = order.Select(m =>
            {
                bool pet = battle.PetFor(m.Actor, board) != null;
                int instance = pet && roster.TryGetValue(m.Actor, out var unit) ? (int?)unit["battleId"] ?? 0 : 0;
                return new FieldMove(Character(m.Actor), m.Cell, m.Cast ? Costume(m.Actor) : m.Normal ? 0 : -1,
                    m.Burst, pet, instance);
            }).ToArray();
            turns.Add(new FieldTurn(board.BlueSp, board.RedSp, fighters, moves));
            if (turns.Count == solution.Orders.Length) break;
            board = BattleSequence.Advance(battle, attack.Final, number + 1, null, critical).Final;
        }
        return new FieldPlan(turns.ToArray(), notices.ToArray()) { Critical = criticalSeed.HasValue };
    }
}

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
        var search = Current(state) ? null : BeginSearch(state);
        return new Execute(this, state.BattleKey, mode == SolverMode.Arrange, settings, search);
    }

    private Search BeginSearch(TacticsState state, int attempt = 0)
    {
        Plan = null;
        Moves = [];
        battleKey = state.BattleKey;
        FirstTurn = state.Turn;
        work.Dispose();
        return new Search(this, state.Capture!(), work, options, state.Turn, attempt);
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
        SolverSettings settings, int turn, int attempt)
        : Session("正在搜索胜局")
    {
        internal bool NoSolution { get; private set; }
        public override GameAction? Advance(long now, GameFrame frame)
        {
            if (Finished) return null;
            if (now >= settings.Seconds * 1000L) { Fail("求解超时"); return null; }
            if (frame.Tactics is not { Ready: true } state || state.Turn != turn || state.BattleKey != owner.battleKey)
            { Fail("已离开当前准备界面"); return null; }
            try
            {
                var result = job.Get("battle", token => FieldPlan.Solve(snapshot, token, settings, turn, attempt));
                if (result == null) return null;
                if (result.Turns.Length > 0 ? !result.Turns[0].Matches(state) :
                    state.Capture == null || !JToken.DeepEquals(snapshot, state.Capture()))
                { Fail("战斗盘面发生变化，请重新求解"); return null; }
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
        private int retries, failedTurn, resumeTurn;
        private string? menu;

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

        private void Replan(long now, TacticsState state)
        {
            since = now;
            round = 0;
            search = owner.BeginSearch(state, retries);
            Status = new("solver", "running", $"第 {state.Turn} 回合 · 重新求解");
            ResetObservations();
        }

        private GameAction? RetryMenu(long now, GameFrame frame)
        {
            if (now - since >= (menu == "wait" ? 30000 : settings.ConfirmationTimeoutMs))
            { Fail("重新挑战等待超时，已停止"); return null; }
            if (frame.Loading || frame.Blocked || frame.Tactics is not { } state)
            { ResetObservations(); return null; }
            if (state.BattleKey != key || state.Auto || state.AutoSkill || state.AutoBurst)
            { Fail("战斗或自动设置已变化"); return null; }
            if (menu == "wait")
            {
                if (!state.Ready || state.Turn == failedTurn) return null;
                if (state.Turn != resumeTurn || owner.CheckStart(frame) != null)
                { Fail("重新挑战后的准备回合与预期不符"); return null; }
                retries++;
                menu = null;
                Replan(now, state);
                return null;
            }
            if (state.Turn != failedTurn) { Fail("重新挑战前回合已变化"); return null; }
            if (menu == "pause" && !state.Ready) return null;
            string id = menu == "choose" ? RoutineMachine.CanClick("tactics.previous", frame)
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
                since = now;
                if (search.Status.Phase != "completed")
                {
                    if (!search.NoSolution || !submittedRound || arrange || owner.FirstTurn <= 1 || owner.CheckStart(frame) != null)
                    { Fail(search.Status.Message); return null; }
                    if (retries >= owner.RetryLimit)
                    {
                        Fail(retries == 0 ? search.Status.Message : $"未找到胜局，已达到重新挑战上限 {retries} 次");
                        return null;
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
            if (pending != null)
            {
                if (!pending.Confirm(state)) return null;
                if (submitted) { round++; submittedRound = true; }
                pending = null;
                since = now;
                ResetObservations();
            }
            if (state.Turn != owner.FirstTurn + round * 2)
            { Fail("战斗回合与预测不符，已停止提交"); return null; }
            if (round >= owner.Moves.Length || !owner.Plan!.Turns[round].Matches(state) || !owner.RespectsLocks(state, round))
            {
                if (!submitted || owner.CheckStart(frame) != null) { Fail("战斗盘面已变化，请重新求解"); return null; }
                Replan(now, state);
                return null;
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
        public override void ResetObservations() { stable = 0; candidate = null; }
    }
}
