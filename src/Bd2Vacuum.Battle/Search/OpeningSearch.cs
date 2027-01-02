namespace Bd2Vacuum.Battle;

// 只在本次出手内击杀全体敌人。按行动前缀扩展，未出手者先填普攻以满足布阵约束。
public static class OpeningSearch
{
    private sealed record Candidate(Placement[] Order, int Left, long Remaining);

    public static Solution? Solve(Encounter battle, CancellationToken token, bool reposition = true,
        bool reorder = true, int[]? blocked = null)
    {
        var initial = BattleSequence.Initial(battle);
        if (initial.DeathCells.Length > 0) blocked = (blocked ?? []).Union(initial.DeathCells.Select(z => z.Cell)).ToArray();
        var enemies = battle.Enemies.Select(u => u.Id).ToHashSet();
        var team = battle.Allies;
        int columns = battle.Rules.Width, tested = 0;
        Candidate[] frontier = [new([], battle.BlueSp, 0)];
        for (int depth = 0; depth < team.Length; depth++)
        {
            var next = new Dictionary<string, Candidate>();
            foreach (var node in frontier)
            {
                var idle = team.Where(u => !node.Order.Any(p => p.Actor == u.Id)).ToArray();
                foreach (var unit in idle)
                {
                    if (!reorder && unit != idle[0]) break;
                    var skill = battle.Friendly.Single(s => s.Actor == unit.Id);
                    for (int kind = skill.Costume > 0 ? skill.Bursts.Length : -1; kind >= -2; kind--)
                    {
                        if (kind == -2 && !battle.Pushes.Any(m => m.Actor == unit.Id)) continue;
                        int left = node.Left - (kind >= 0 ? skill.AtLevel(kind).Cost : 0);
                        if (left < 0) continue;
                        for (int col = 0; col < columns; col++)
                        {
                            token.ThrowIfCancellationRequested();
                            if (!reposition && col != unit.Cell % columns) continue;
                            int cell = reposition ? col : unit.Cell;
                            while (blocked?.Contains(cell) == true || node.Order.Any(p => p.Cell == cell)) cell += columns;
                            if (cell >= battle.Rules.Cells) continue;
                            var move = new Placement(unit.Id, cell, kind >= 0, Math.Max(0, kind), kind == -1);
                            Placement[] prefix = [.. node.Order, move];
                            var free = Enumerable.Range(0, battle.Rules.Cells).Except(blocked ?? []).Except(prefix.Select(m => m.Cell));
                            var order = prefix.Concat(idle.Where(u => u != unit)
                                .Zip(free, (u, pos) => new Placement(u.Id, reposition ? pos : u.Cell, Normal: true))).ToArray();
                            tested++;
                            Turn result;
                            try { result = BattleSequence.Advance(battle, initial, battle.FirstTurn, order, false, depth + 1); }
                            catch (CollisionException) { continue; }
                            if (result.Won)
                            {
                                try
                                {
                                    if (StableVictory(battle, order))
                                    {
                                        if (reposition && FormationTrials.MatchesTeam(battle, battle.Formation, order))
                                            order = PreferCurrent(battle, order, reorder, blocked, token);
                                        return new Solution([order], tested, 0);
                                    }
                                }
                                catch (CollisionException) { continue; }
                            }
                            if (depth + 1 == team.Length) continue;
                            var board = result.Final;
                            var targets = board.Units.Where(u => enemies.Contains(u.Id)).ToArray();
                            var key = string.Join(",", prefix.Select(p => p.Actor).OrderBy(i => i)) + "/" + left + "/" +
                                string.Join(",", targets.Select(u => $"{u.Cell}.{u.Hp}.{u.Chain}")) + "/" +
                                string.Join(",", board.Buffs.Select(b => $"{b.Target}.{b.Effect.Id}"));
                            next.TryAdd(key, new Candidate(prefix, left, targets.Sum(u => u.OnDestroyed == null && !u.Spawned ? u.Hp : 0)));
                        }
                    }
                }
            }
            frontier = next.Values.GroupBy(v => string.Join(",", v.Order.Where(p => p.Cast).Select(p => p.Actor).OrderBy(i => i)))
                .SelectMany(group => group.OrderBy(v => v.Remaining).ThenByDescending(v => v.Left).Take(96)).ToArray();
        }
        return null;
    }

    private static Placement[] PreferCurrent(Encounter battle, Placement[] order, bool reorder, int[]? blocked,
        CancellationToken token)
    {
        foreach (var option in FormationTrials.LessInput(battle.Formation, order, battle.Rules, reorder))
        {
            token.ThrowIfCancellationRequested();
            if (option.Any(m => blocked?.Contains(m.Cell) == true)) continue;
            try { if (StableVictory(battle, option)) return option; }
            catch (CollisionException) { continue; }
        }
        return order;
    }

    // 重放完整回合，包括最后一次行动后的持续伤害。只对行动中的命中估计暴击导致的提前减员。
    internal static bool StableVictory(Encounter battle, Placement[] order)
    {
        var turn = BattleSequence.Open(battle, order);
        if (!turn.Won || battle.ViolatesCasualtyLimit(turn.Final)) return false;
        var extra = new Dictionary<int, long>();
        foreach (var hit in turn.Hits)
        {
            // 首次持续伤害后只剩回合末结算，包括被引爆的物件及后续连锁。
            if (hit.Dot) break;
            var board = turn.Steps[hit.Action - 1].Board;
            if (!board.Units.Any(u => u.Id == hit.Target && u.Hp > 0)) continue;
            // 自爆者在动作结束时已退场，按出手前的面板核对暴击风险。
            var actor = board.Units.SingleOrDefault(u => u.Id == hit.Actor) ??
                (hit.Action == 1 ? BattleSequence.Initial(battle) : turn.Steps[hit.Action - 2].Board)
                    .Units.Single(u => u.Id == hit.Actor);
            if (actor.CritChance is > 0 and < 1)
                extra[hit.Target] = extra.GetValueOrDefault(hit.Target) + (long)Math.Ceiling(hit.Value * actor.CritDamage);
            if (extra.GetValueOrDefault(hit.Target) >= hit.After) return false;
        }
        return true;
    }
}
