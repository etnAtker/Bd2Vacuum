using Bd2Vacuum.Battle;
using Newtonsoft.Json.Linq;

namespace Bd2Vacuum;

internal sealed record FieldUnit(bool Ally, int Character, int Costume, int Cell, long Hp, bool Destructible = false,
    int Reservation = 0, int PetBattleId = 0);
internal readonly record struct FieldMove(int Character, int Cell, int Costume, int Burst, bool Pet, int PetBattleId = 0);
internal sealed record FieldTurn(int Sp, int RedSp, FieldUnit[] Fighters, FieldMove[] Moves, TurnEvidence Evidence)
{
    internal FieldTurn BindInstances(TacticsState state)
    {
        if (!Moves.Any(m => m.Pet && m.PetBattleId == 0)) return this;
        int Number(int character) => state.Units.Single(u => u.Pet && u.Id == character).BattleId;
        return this with
        {
            Moves = Moves.Select(m => m.Pet && m.PetBattleId == 0
                ? m with { PetBattleId = Number(m.Character) } : m).ToArray(),
            Fighters = Fighters.Select(f => f.Ally && f.PetBattleId == 0 &&
                Moves.Any(m => m.Pet && m.PetBattleId == 0 && m.Character == f.Character)
                    ? f with { PetBattleId = Number(f.Character) } : f).ToArray()
        };
    }

    internal bool Matches(TacticsState state)
    {
        if (Sp != state.Sp || RedSp != state.RedSp || Fighters.Length != state.Fighters.Length) return false;
        // 新召唤物只能按唯一的同号实例绑定。多个候选需要重读准备盘面。
        foreach (var m in Moves)
            if (m.Pet && state.Units.Count(u => u.Pet && u.Id == m.Character &&
                (m.PetBattleId == 0 || u.BattleId == m.PetBattleId)) != 1) return false;
        return BindInstances(state).Fighters.GroupBy(u => u)
            .All(g => state.Fighters.Count(u => u == g.Key) == g.Count());
    }
}

internal sealed record FieldPlan(FieldTurn[] Turns, string[] Notices)
{
    internal Encounter? VariableOpening { get; init; }

    internal bool ValidOpening(FieldUnit[] enemies, int redSp)
    {
        if (VariableOpening is not { } battle || redSp != battle.RedSp) return false;
        var actions = new Dictionary<int, int>();
        foreach (var unit in enemies)
            if (!actions.TryAdd(unit.Cell, unit.Reservation)) return false;
        if (battle.Enemies.Any(u => u.OnDestroyed == null && !actions.ContainsKey(u.Cell))) return false;
        var actual = BattleSequence.OpeningReservations(battle, observed: u => actions[u.Cell]);
        return actual.Select(r => r?.Costume ?? 0).SequenceEqual(
            battle.Opposing.Select(s => actions[battle.Enemies.Single(u => u.Id == s.Actor).Cell]));
    }
    internal int? CriticalSeed { get; init; }
    public bool Critical => CriticalSeed.HasValue;
    // 快照中的局部编号可能变化。仅按唯一的正式队员号重新绑定，召唤物交给完整搜索。
    private static Placement[][]? BindRemaining(Encounter battle, Func<int, int> character, FieldMove[][]? remaining)
    {
        if (remaining == null || battle.Pets.Length != 0) return null;
        var actors = new Dictionary<int, Skill>();
        foreach (var skill in battle.Friendly)
            if (!actors.TryAdd(character(skill.Actor), skill)) return null;
        var orders = new Placement[remaining.Length][];
        for (int i = 0; i < remaining.Length; i++)
        {
            orders[i] = new Placement[remaining[i].Length];
            for (int j = 0; j < remaining[i].Length; j++)
            {
                var m = remaining[i][j];
                if (m.Pet || !actors.TryGetValue(m.Character, out var skill) ||
                    m.Costume > 0 && m.Costume != skill.Costume) return null;
                orders[i][j] = new Placement(skill.Actor, m.Cell, m.Costume > 0, m.Burst, m.Costume == 0);
            }
        }
        return orders;
    }

    internal static FieldPlan Solve(JObject snapshot, CancellationToken token, SolverSettings options, int turn,
        int attempt = 0, FieldMove[][]? tried = null, long elapsedMs = 0, FieldMove[][]? remaining = null)
    {
        token.ThrowIfCancellationRequested();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var blue = snapshot["board"]!["blue"]!;
        var cells = blue["units"]!.ToDictionary(u => (int)u["id"]!, u => (int)u["cell"]!);
        int[] orderIds = blue["order"]!.Values<int>().ToArray();
        var prepared = BattleScenario.Extract(new JObject(), snapshot, snapshot).ReadPreparation(turn);
        var scenario = prepared.Scenario;
        if (scenario.Rules is not { Width: 3, Cells: 12 })
            throw new NotSupportedException("仅支持每方 3 × 4 格的战场");
        var initial = TurnEvidence.From(prepared);
        var data = scenario.Data;
        var roster = prepared.Roster;
        var history = prepared.History;
        var active = prepared.Active;
        var notices = new List<string>();
        Encounter battle;
        int Character(int id, Board? state = null) => battle.PetFor(id, state)?.Character ?? (int)roster[id]["character"]!;
        int Costume(int id, Board? state = null) => battle.PetFor(id, state)?.Skill.Costume ?? (int)roster[id]["costume"]!;
        int Instance(int actor, Board? state) => battle.PetFor(actor, state) != null && roster.TryGetValue(actor, out var unit)
            ? (int?)unit["battleId"] ?? 0 : 0;
        FieldMove Move(Placement m, Board? state = null)
        {
            bool pet = battle.PetFor(m.Actor, state) != null;
            return new FieldMove(Character(m.Actor, state), m.Cell, m.Cast ? Costume(m.Actor, state) : m.Normal ? 0 : -1,
                m.Burst, pet, Instance(m.Actor, state));
        }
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
            try { complete = prepared.Build(options.Burst) with { AllowDeaths = options.AllowCasualties }; }
            catch (NotSupportedException error) when (!needsFull) { singleTurn = error.Message; }
        }
        if (complete != null)
        {
            battle = complete with { AllowPlayerCritical = options.AllowCritical };
            bool Tried(Placement[] candidate)
            {
                foreach (var moves in tried!)
                {
                    if (candidate.Length != moves.Length) continue;
                    int i = 0;
                    while (i < moves.Length && moves[i] == Move(candidate[i])) i++;
                    if (i == moves.Length) return true;
                }
                return false;
            }
            int remainingMs = (int)Math.Max(0, options.Seconds * 1000L - elapsedMs - clock.ElapsedMilliseconds);
            var result = FormationTrials.Solve(battle, token, attempt, milliseconds: remainingMs,
                tried: tried is { Length: > 0 } ? Tried : null,
                continuation: BindRemaining(battle, id => Character(id), remaining));
            solution = result?.Plan;
            criticalSeed = result?.CriticalSeed;
            if (result is { Samples: > 0 })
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
                    used + (int)u["skill"]!["Cooldown"]! > turn +
                        ((int?)u["cooldownReductions"]?[u["costume"]!.ToString()] ?? 0)) cooling.Add(id);
            }
            if (!options.Burst)
                foreach (var u in data["blue"]!["units"]!) u["rules"]!["bursts"] = new JArray();
            battle = scenario.OpeningOnly(notices, cooling) with { AllowDeaths = options.AllowCasualties, FirstTurn = turn };
            if (!options.Reposition || !options.Reorder)
                battle = battle with { Allies = battle.Allies.OrderBy(u => Array.IndexOf(orderIds, u.Id))
                    .Select(u => u with { Cell = cells[u.Id] }).ToArray() };
            if (active.Count > 0)
            {
                battle = BattleSequence.Resume(battle, active);
                prepared.CheckStats(battle);
            }
            solution = OpeningSearch.Solve(battle, token, options.Reposition, options.Reorder, blocked.ToArray());
        }
        if (solution == null)
            return new FieldPlan([], notices.ToArray())
            {
                // 首个可支付的概率预约能改变开局。只检查可变性，实际行动必须等新快照。
                VariableOpening = complete != null && turn == 1 &&
                    BattleSequence.OpeningReservations(battle).Any(r => r is { RandomUse: true }) ? battle : null
            };
        BattleSequence.VerifyVictory(battle, solution.Orders, criticalSeed);
        var critical = criticalSeed is int seed ? new Random(seed) : null;
        var turns = new List<FieldTurn>();
        var board = BattleSequence.Initial(battle);
        foreach (var order in solution.Orders)
        {
            int number = battle.FirstTurn + turns.Count * 2;
            var attack = BattleSequence.Advance(battle, board, number, order, critical);
            var fighters = board.Units.Where(u => u.Hp > 0).Select(u =>
            {
                bool ally = battle.Allies.Any(a => a.Id == u.Id) || battle.PetFor(u.Id, board) != null;
                var spawn = u.Spawned ? board.Spawns.FirstOrDefault(s => s.Unit.Id == u.Id) : null;
                return new FieldUnit(ally, spawn?.Character ?? Character(u.Id, board), u.ActiveCostume ?? spawn?.Skill.Costume ?? Costume(u.Id, board),
                    ally ? -1 : u.Cell, u.Hp, u.OnDestroyed != null,
                    ally ? 0 : u.OnDestroyed != null || battle.Opposing.Length == 0 ? (int)roster[u.Id]["action"]! : attack.RedReservations![u.Id],
                    ally ? Instance(u.Id, board) : 0);
            }).ToArray();
            var moves = order.Select(m => Move(m, board)).ToArray();
            var evidence = turns.Count == 0 ? initial : TurnEvidence.From(board, battle, id => Character(id, board), id => Instance(id, board));
            turns.Add(new FieldTurn(board.BlueSp, board.RedSp, fighters, moves, evidence));
            if (turns.Count == solution.Orders.Length) break;
            board = BattleSequence.Advance(battle, attack.Final, number + 1, null, critical).Final;
            board = BattleSequence.Prepare(battle, board, number + 2);
        }
        return new FieldPlan(turns.ToArray(), notices.ToArray()) { CriticalSeed = criticalSeed };
    }
}
