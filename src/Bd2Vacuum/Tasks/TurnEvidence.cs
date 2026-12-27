using Bd2Vacuum.Battle;
using Newtonsoft.Json.Linq;

namespace Bd2Vacuum;

// 快照和推演的局部编号可能不同。我方用角色号，同号召唤物附带格号，敌方用格号，另由 FieldTurn 核对阵容、血量和预约。
internal sealed class TurnEvidence
{
    private readonly record struct Unit(bool Ally, int Key, int PetCell = -1, int Instance = 0);
    private readonly record struct State(Unit Source, int Costume, int Burst, int Effect, int Duration, int Elapsed,
        int Stacks, double Rate, long Shield, long Limit, int Dodges, int Count);
    private readonly Dictionary<Unit, (Fighter Stats, int Costume, bool Magic)> retired = new();
    private readonly Dictionary<Unit, List<State>> effects = new();
    private readonly Dictionary<(Unit, int Costume), (int Used, int Reduction)> cooldowns = new();
    private readonly Dictionary<Unit, int> chains = new();
    private readonly HashSet<int> occupied = new();
    private readonly DeathCell[] zones;

    private TurnEvidence(DeathCell[] cells) => zones = cells.OrderBy(z => z.Cell).ToArray();

    private void Add(Unit actor, int occupiedCell, int chain)
    {
        if (occupiedCell >= 0) occupied.Add(occupiedCell);
        if (chain > 0) chains[actor] = chain;
    }

    private void Add(Buff b, Unit source, Unit target)
    {
        var key = new State(source, b.SourceCostume ?? 0, b.SourceBurst ?? 0, b.Effect.Id, b.Effect.Duration, b.Elapsed, Math.Max(1, b.Stacks),
            Math.Round(b.Effect.Rate, 6), b.Shield, b.MaxShield, b.Dodges, Math.Max(1, b.TargetCount));
        // 同一目标按挂载顺序吸收护盾、触发回合末效果。角色间的遍历顺序可以不同。
        if (!effects.TryGetValue(target, out var list)) effects[target] = list = new List<State>();
        list.Add(key);
    }

    private void AddRetired(RetiredCaster[] casters, Dictionary<int, Unit> keys)
    {
        foreach (var c in casters)
        {
            // 模拟中新退场的角色没有可核对的战斗编号，进入准备回合时重新绑定实机来源。
            var key = new Unit(!c.Unit.Spawned && c.Unit.OnDestroyed == null, c.Character,
                Instance: c.BattleId > 0 ? c.BattleId : -c.Unit.Id);
            keys.Add(c.Unit.Id, key);
            // 退场后只核对施法面板。免疫组和退场技能不会再次触发，也不能按数组引用比较。
            var stats = c.Unit with { Id = 0, Cell = -1, Immunities = [], OnDestroyed = null };
            retired.Add(key, (stats, c.Skill.Costume, c.Skill.Magic));
        }
    }

    private void Read(IEnumerable<Buff> active, IReadOnlyDictionary<(int Actor, int Costume), int> turns,
        IReadOnlyDictionary<(int Actor, int Costume), int> reductions, Dictionary<int, Unit> keys, HashSet<int> living)
    {
        foreach (var buff in active)
        {
            if (!living.Contains(buff.Target)) continue;
            if (!keys.TryGetValue(buff.Source, out var source))
                throw new NotSupportedException($"无法确认持续效果 {buff.Effect.Id} 的来源");
            Add(buff, source, keys[buff.Target]);
        }
        foreach (var entry in turns)
        {
            if (!living.Contains(entry.Key.Actor)) continue;
            reductions.TryGetValue(entry.Key, out int reduction);
            cooldowns[(keys[entry.Key.Actor], entry.Key.Costume)] = (entry.Value, reduction);
        }
    }

    internal static TurnEvidence Capture(JObject snapshot, int turn) =>
        From(BattleScenario.Extract(new JObject(), snapshot, snapshot).ReadPreparation(turn));

    internal static TurnEvidence From(Preparation prepared)
    {
        var result = new TurnEvidence(prepared.Scenario.Rules.DeathCells);
        var keys = new Dictionary<int, Unit>();
        var living = new HashSet<int>();
        foreach (bool ally in new[] { true, false })
        foreach (var u in prepared.Scenario.Data[ally ? "blue" : "red"]!["units"]!)
        {
            int id = (int)u["id"]!;
            bool pet = ally && (bool?)u["pet"] == true;
            var key = new Unit(ally, ally ? (int)u["character"]! : (int)u["cell"]!,
                pet ? (int)u["cell"]! : -1, pet && prepared.Roster.Values.Count(p => (bool?)p["pet"] == true &&
                    (int)p["character"]! == (int)u["character"]!) > 1 ? (int?)u["battleId"] ?? 0 : 0);
            keys.Add(id, key);
            bool alive = (long)u["hp"]! > 0;
            if (alive) living.Add(id);
            result.Add(key, ally && !alive ? (int)u["cell"]! : -1, alive ? (int?)u["chain"] ?? 0 : 0);
        }
        result.AddRetired(prepared.Retired, keys);
        result.Read(prepared.Active, prepared.History, prepared.Reductions, keys, living);
        return result;
    }

    internal static TurnEvidence From(Board board, Encounter battle, Func<int, int> allyCharacter,
        Func<int, int>? instance = null)
    {
        var result = new TurnEvidence(board.DeathCells);
        var keys = new Dictionary<int, Unit>();
        var living = new HashSet<int>();
        foreach (var u in board.Units)
        {
            bool pet = battle.PetFor(u.Id, board) != null;
            bool ally = pet || battle.IsAlly(u.Id);
            var key = new Unit(ally, ally ? allyCharacter(u.Id) : u.Cell, pet ? u.Cell : -1, pet && board.Units.Count(p =>
                battle.PetFor(p.Id, board)?.Character == allyCharacter(u.Id)) > 1 ? instance?.Invoke(u.Id) ?? 0 : 0);
            keys.Add(u.Id, key);
            if (u.Hp > 0) living.Add(u.Id);
            result.Add(key, ally && u.Hp == 0 ? u.Cell : -1, u.Hp > 0 ? u.Chain : 0);
        }
        result.AddRetired(board.Retired, keys);
        result.Read(board.Buffs, board.SkillTurns, board.CooldownReductions, keys, living);
        return result;
    }

    internal bool Matches(TurnEvidence other) => zones.SequenceEqual(other.zones) && occupied.SetEquals(other.occupied) &&
        Same(retired, other.retired) && Same(chains, other.chains) && Same(cooldowns, other.cooldowns) && effects.Count == other.effects.Count &&
        effects.All(pair => other.effects.TryGetValue(pair.Key, out var list) && pair.Value.SequenceEqual(list));

    private static bool Same<TKey, TValue>(Dictionary<TKey, TValue> left, Dictionary<TKey, TValue> right)
        where TKey : notnull => left.Count == right.Count && left.All(pair =>
            right.TryGetValue(pair.Key, out var value) && EqualityComparer<TValue>.Default.Equals(pair.Value, value));
}
