namespace Bd2Vacuum.Battle;

public sealed record Placement(int Actor, int Cell, bool Cast = false, int Burst = 0, bool Normal = false);
public sealed record Solution(Placement[][] Orders, int Openings, int Finishes)
{
    public Placement[] First => Orders[0];
    public Placement[] Second => Orders[1];
}
public sealed record AttackArea(int Actor, bool Skip, int Range, int Radius);
public sealed record Coverage(Placement[] Order, int[] Targets);

public static class FormationSearch
{
    // 对移动方向和目标只取决于列号的行动，每种列分配只保留一种不重叠的排法。
    public static IEnumerable<Placement[]> Enumerate(Rules rules, Fighter[] team, bool allRows = false,
        int[]? blocked = null, bool fixedOrder = false)
    {
        if (rules.Width < 1 || rules.Cells < rules.Width || rules.Cells % rules.Width != 0 ||
            team.Length == 0 || team.Length > rules.Cells || team.Select(u => u.Id).Distinct().Count() != team.Length)
            throw new ArgumentException("无法在指定盘面布阵");
        var used = new bool[team.Length];
        var depth = new int[allRows ? rules.Cells : rules.Width];
        var moves = new Placement[team.Length];
        foreach (var plan in Walk(0)) yield return plan;

        IEnumerable<Placement[]> Walk(int index)
        {
            if (index == moves.Length)
            {
                yield return moves.ToArray();
                yield break;
            }
            for (int i = 0; i < team.Length; i++)
            {
                if (used[i] || fixedOrder && i != index) continue;
                used[i] = true;
                for (int col = 0; col < depth.Length; col++)
                {
                    int row = depth[col];
                    while (blocked?.Contains(row * depth.Length + col) == true) row++;
                    int cell = row * depth.Length + col;
                    if (cell >= rules.Cells) continue;
                    moves[index] = new Placement(team[i].Id, cell);
                    int previous = depth[col];
                    depth[col] = row + 1;
                    foreach (var plan in Walk(index + 1)) yield return plan;
                    depth[col] = previous;
                }
                used[i] = false;
            }
        }
    }

    internal static bool ValidPositions(Placement[] plan, Rules rules)
    {
        for (int i = 0; i < plan.Length; i++)
        {
            var move = plan[i];
            if ((uint)move.Cell >= (uint)rules.Cells) return false;
            for (int j = 0; j < i; j++)
                if (plan[j].Actor == move.Actor || plan[j].Cell == move.Cell) return false;
        }
        return true;
    }

    internal static Fighter[] Place(Fighter[] units, Placement[] plan, Rules rules, TurnBuffers? buffers = null)
    {
        if (plan.Length != units.Length || !ValidPositions(plan, rules)) throw new ArgumentException("出手队列或站位不合法");
        var placed = new Fighter[plan.Length];
        for (int i = 0; i < plan.Length; i++)
        {
            var move = plan[i];
            Fighter? actor = null;
            foreach (var u in units)
                if (u.Id == move.Actor) { actor = u; break; }
            if (actor == null) throw new ArgumentException("出手队列或站位不合法");
            placed[i] = actor.Cell == move.Cell ? actor : buffers?.Position(actor, move.Cell) ?? actor with { Cell = move.Cell };
        }
        return placed;
    }

    // 只搜索几何覆盖。攻击者之前的队员击退，未出手队员不参与。覆盖相同时保留更短的前缀。
    public static Coverage MaxCoverage(Rules rules, Fighter[] allies, Fighter[] enemies, Move[] pushes, AttackArea attack)
        => Areas(rules, allies, enemies, pushes, attack)
            .OrderByDescending(c => c.Targets.Length).ThenBy(c => c.Order.Length).First();

    private static IEnumerable<Coverage> Areas(Rules rules, Fighter[] allies, Fighter[] enemies, Move[] pushes, AttackArea attack)
    {
        var byId = pushes.ToDictionary(m => m.Actor);
        var initial = new Fighter?[rules.Cells];
        foreach (var enemy in enemies) initial[enemy.Cell] = enemy;
        foreach (var order in Enumerate(rules, allies))
        {
            var grid = (Fighter?[])initial.Clone();
            for (int i = 0; i < order.Length; i++)
            {
                var move = order[i];
                if (move.Actor == attack.Actor)
                {
                    int main = Targeting.Main(grid, rules.Width, move.Cell, attack.Skip);
                    var targets = Targeting.Area(rules, main, attack.Range, attack.Radius)
                        .Select(cell => grid[cell]?.Id ?? 0).Where(id => id != 0).ToArray();
                    yield return new Coverage(order[..(i + 1)], targets);
                    break;
                }
                var push = byId[move.Actor];
                int from = Targeting.Main(grid, rules.Width, move.Cell, push.Skip);
                int to;
                try { to = Targeting.Push(grid, rules.Width, from, push); }
                catch (CollisionException) { break; }
                (grid[from], grid[to]) = (grid[to], grid[from]);
            }
        }
    }

    // 敌方会按格号选敌时，同行与前后排不可合并。
    private static IEnumerable<Placement[]> Openings(Encounter battle, int[] openers)
    {
        foreach (var order in Enumerate(battle.Rules, battle.Allies, battle.Incoming))
        {
            if (openers.Length > 0)
            {
                int last = order[^1].Actor;
                if (!openers.Contains(last) ||
                    battle.Friendly.Single(s => s.Actor == last).Cost > battle.BlueSp) continue;
                order[^1] = order[^1] with { Cast = true };
            }
            yield return order;
        }
    }

    // 仅末位施法时，先在击退后的敌方盘面筛选能覆盖全部存活敌人的站位。
    private static IEnumerable<Placement[]> PushFinishes(Encounter battle, Board board)
    {
        var enemies = board.Units.Where(u => battle.Enemies.Any(e => e.Id == u.Id)).ToArray();
        foreach (var skill in battle.Friendly.Where(s => s.Damage != null))
        {
            var attack = new AttackArea(skill.Actor, skill.Skip, skill.Range, skill.Radius);
            foreach (var area in Areas(battle.Rules, battle.Allies, enemies, battle.Pushes, attack))
            {
                if (area.Order.Length != battle.Allies.Length || enemies.Any(u => u.Hp > 0 && !area.Targets.Contains(u.Id))) continue;
                foreach (var plan in Finishes(battle, area.Order, area.Order.Length - 1)) yield return plan;
            }
        }
    }

    private static IEnumerable<Placement[]> Finishes(Encounter battle, Placement[] order, int index = 0)
    {
        if (index == order.Length)
        {
            yield return order.ToArray();
            yield break;
        }
        var actor = order[index];
        int levels = battle.Friendly.Single(s => s.Actor == actor.Actor).Bursts.Length;
        for (int level = 0; level <= levels; level++)
        {
            order[index] = actor with { Cast = true, Burst = level };
            foreach (var plan in Finishes(battle, order, index + 1)) yield return plan;
        }
    }

    public static Solution? Solve(Encounter battle, CancellationToken token = default, bool quickFirst = false,
        Func<Placement[], bool>? tried = null)
    {
        // 教材优先搜索无需碰撞的击退路线，避免碰撞伤害改变后续选敌。
        var plan = SolveCore(battle with { AllowPushCollision = false }, token, quickFirst, tried);
        if (plan == null) return SolveCore(battle, token, quickFirst, tried);
        // 等待自爆或重召可能多耗数轮。允许碰撞时只补查能提前获胜的轮数。
        if (battle.AllowPushCollision && battle.Pets.Length > 0 && plan.Orders.Length > 1)
            return SolveCore(battle, token, quickFirst, tried, plan.Orders.Length - 1) ?? plan;
        return plan;
    }

    private static Solution? SolveCore(Encounter battle, CancellationToken token, bool quickFirst,
        Func<Placement[], bool>? tried, int maxRounds = 6)
    {
        token.ThrowIfCancellationRequested();
        // 完整普攻配置可逐轮搜索。只有击退和技能配置的样本使用两轮短程搜索。
        if (battle.Friendly.All(s => s.Basic != null))
        {
            var profile = SearchProfile.Read(battle);
            return RoundSearch.Solve(battle with { AllowDeaths = profile.Lethal && battle.AllowDeaths }, profile, quickFirst, maxRounds, token, tried: tried);
        }
        if (battle.Pets.Length != 0)
            throw new NotSupportedException("多回合搜索缺少可用的普攻配置，需重新采样或适配普攻范围");
        return SolveShort(battle, token, tried: tried);
    }

    // 敌方首轮只强化时，可先击退聚怪并留 SP。完整盘面限量试探，未命中仍可逐轮搜索。
    internal static Solution? SolveShort(Encounter battle, CancellationToken token, int limit = int.MaxValue,
        Func<Placement[], bool>? tried = null)
    {
        var openers = battle.Incoming && battle.Allies.Length == 2
            ? battle.Friendly.Where(s => s.CooldownChange < 0 || s.Self.Any(m => m.Kind == ModifierKind.Revival))
                .Select(s => s.Actor).ToArray() : [];
        bool pushFinish = battle.Incoming && openers.Length == 0;
        int openings = 0, finishes = 0;
        var seen = new HashSet<string>();
        var byActor = battle.Friendly.ToDictionary(s => s.Actor);
        var candidates = pushFinish ? null : Enumerate(battle.Rules, battle.Allies)
            .SelectMany(order => Finishes(battle, order)).OrderBy(order => order.Sum(p => p.Burst)).ToArray();
        foreach (var first in Openings(battle, openers))
        {
            token.ThrowIfCancellationRequested();
            if (tried?.Invoke(first) == true) continue;
            openings++;
            Turn opening;
            try { opening = BattleSequence.Open(battle, first); }
            catch (CollisionException) { continue; }
            if (battle.ViolatesCasualtyLimit(opening.Final)) continue;
            if (opening.Won) return new Solution([first], openings, finishes);
            if (!battle.Incoming)
            {
                var key = string.Join("|", opening.Final.Units.OrderBy(u => u.Id)
                    .Where(u => battle.Enemies.Any(e => e.Id == u.Id)).Select(u => $"{u.Id}/{u.Cell}/{u.Hp}"));
                if (!seen.Add(key)) continue;
            }
            var middle = BattleSequence.EnemyTurn(battle, opening.Final);
            if (battle.ViolatesCasualtyLimit(middle.Final)) continue;
            if (middle.Won) return new Solution([first], openings, finishes);
            if (middle.Final.Units.Any(u => u.Hp == 0 && byActor.ContainsKey(u.Id))) continue;
            foreach (var second in candidates ?? PushFinishes(battle, middle.Final))
            {
                token.ThrowIfCancellationRequested();
                var casts = second.Where(m => m.Cast);
                int turn = battle.FirstTurn + 2;
                if (casts.Sum(m => BattleSequence.Cost(battle, middle.Final, byActor[m.Actor], m.Burst)) > middle.Final.BlueSp ||
                    casts.Any(m => !BattleSequence.Available(middle.Final, byActor[m.Actor], turn))) continue;
                if (finishes++ >= limit) return null;
                var end = BattleSequence.Advance(battle, middle.Final, turn, second, false);
                if (end.Won && !battle.ViolatesCasualtyLimit(end.Final)) return new Solution([first, second], openings, finishes);
            }
        }
        return null;
    }
}

internal sealed class CollisionException(string message = "当前搜索或单回合校验不接受击退碰撞") : NotSupportedException(message);
