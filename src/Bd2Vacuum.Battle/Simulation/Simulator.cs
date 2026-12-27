namespace Bd2Vacuum.Battle;

// 从预扣 SP 后的首回合输入推演。每次调用独占盘面，快照和输入都不会被后续行动改写。
public static class Simulator
{
    public static Resolution Resolve(Opening input)
    {
        var rules = input.Rules;
        if (rules.Width <= 0 || rules.Cells <= 0 || rules.Cells % rules.Width != 0 ||
            rules.HpLimit <= 0 || rules.MinDamage < 0 || rules.MaxSp < 0 || rules.ChainRate < 0)
            throw new ArgumentException("战斗规则无效");
        var allies = input.Allies.ToDictionary(u => u.Id);
        var grid = new Fighter?[rules.Cells];
        if (input.Allies.Concat(input.Enemies).Any(u => u.Id <= 0 || u.Hp <= 0 || u.Hp > u.MaxHp ||
                u.Cell < 0 || u.Cell >= rules.Cells || u.Chain < 0) ||
            input.Allies.Concat(input.Enemies).Select(u => u.Id).Distinct().Count() != allies.Count + input.Enemies.Length ||
            input.Allies.Select(u => u.Cell).Distinct().Count() != allies.Count ||
            input.Enemies.Select(u => u.Cell).Distinct().Count() != input.Enemies.Length ||
            input.Moves.Length == 0 || input.Moves.Select(m => m.Actor).Distinct().Count() != input.Moves.Length)
            throw new ArgumentException("角色、格号或出手队列无效");
        foreach (var unit in input.Enemies) grid[unit.Cell] = unit;

        int sp = input.BlueSp;
        var steps = new List<Step>();
        var hits = new List<Hit>();
        var buffs = new List<Buff>();
        var turns = new Dictionary<(int, int), int>();
        Board Snapshot() => new(input.Allies.Concat(grid.OfType<Fighter>()).ToArray(), buffs.ToArray(), sp, input.RedSp)
        {
            SkillTurns = new Dictionary<(int, int), int>(turns)
        };

        void Strike(Move move, int cell, Effect effect, int action, int repeat, bool dot)
        {
            var target = grid[cell]!;
            long amount = Damage(rules, allies[move.Actor], target, move.Magic, effect,
                stacks: dot ? Math.Max(1, move.DotStacks) : 1);
            if (amount >= target.Hp) throw new NotSupportedException($"目标 {target.Id} 触发死亡结算");
            int dest = move.Direction == 0 ? cell : Targeting.Push(grid, rules.Width, cell, move);
            grid[cell] = null;
            grid[dest] = target with { Cell = dest, Hp = target.Hp - amount, Chain = target.Chain + (dot ? 0 : 1) };
            hits.Add(new Hit(action, move.Actor, target.Id, effect.Id, repeat, dot, amount, target.Hp, target.Hp - amount));
        }

        foreach (var move in input.Moves)
        {
            var actor = allies[move.Actor];
            if (move.Repeats <= 0 || move.Radius < 0 || move.Damage.Duration != 0 ||
                move.Direction != 0 && (move.Distance <= 0 || move.Range != 0 || move.Repeats != 1 || move.Dot != null))
                throw new NotSupportedException("行动的范围、段数或持续时间不支持");
            int main = Targeting.Main(grid, rules.Width, actor.Cell, move.Skip);
            var cells = Targeting.Area(rules, main, move.Range, move.Radius);
            int[] targets = cells.Select(i => grid[i]?.Id ?? 0).ToArray();
            if (move.Costume > 0) turns.Add((actor.Id, move.Costume), 1 + move.CooldownChange * targets.Count(t => t != 0));
            if (move.Revival != null) buffs.Add(new Buff(move.Revival, actor.Id, actor.Id, 0));
            for (int repeat = 0; repeat < move.Repeats; repeat++)
            {
                foreach (int cell in cells)
                {
                    if (grid[cell] is not { } enemy) continue;
                    if (move.Direction != 0 || !enemy.ImmuneTo(move.Damage))
                        Strike(move, cell, move.Damage, steps.Count + 1, repeat, false);
                    if (move.Dot == null || enemy.ImmuneTo(move.Dot)) continue;
                    if (move.Repeats != 1 || buffs.Any(b => b.Target == enemy.Id))
                        throw new NotSupportedException("尚未支持重复附加持续伤害");
                    buffs.Add(new Buff(move.Dot, actor.Id, enemy.Id, 0, move.DotStacks));
                }
            }
            sp = Math.Clamp(sp + move.SpGain, 0, rules.MaxSp);
            steps.Add(new Step(actor.Id, targets, Snapshot()));
        }

        // 回合末按当前格号结算持续伤害，使用此时的连锁数。
        foreach (var enemy in grid.OfType<Fighter>())
        {
            var buff = buffs.SingleOrDefault(b => b.Target == enemy.Id);
            if (buff == null) continue;
            var source = input.Moves.Single(m => m.Actor == buff.Source);
            Strike(source, enemy.Cell, buff.Effect, steps.Count, 0, true);
        }
        for (int i = 0; i < buffs.Count; i++) buffs[i] = buffs[i] with { Elapsed = 1 };
        buffs.RemoveAll(b => b.Elapsed >= b.Effect.Duration);
        return new Resolution(steps.ToArray(), hits.ToArray(), Snapshot());
    }

    private static double Element(Fighter actor, Fighter target) => (actor.Element, target.Element) switch
    {
        (0, 1) or (1, 2) or (2, 0) or (3, 4) or (4, 3) => actor.ElementDamage,
        (1, 0) or (2, 1) or (0, 2) => -target.Resistance,
        _ => 0
    };

    // Vampire 以命中前的当前生命为基数。真实伤害先结算属性再截断，随后结算连锁。
    internal static long VampireDamage(Rules rules, Fighter actor, Fighter target, Effect effect, double boost = 0)
    {
        double value = (long)Math.Min(target.Hp, rules.HpLimit) * effect.Rate;
        long adjusted = (long)(decimal)(value + value * Element(actor, target));
        if (boost != 0) adjusted = (long)(decimal)(adjusted * (1 + boost));
        return Math.Max(rules.MinDamage, (long)(decimal)(adjusted * (1 + target.Chain * rules.ChainRate)));
    }

    internal static double Basis(Rules rules, Fighter basis, int stat) => stat switch
    {
        0 => 0,
        1 => Math.Min(basis.MaxHp, rules.HpLimit),
        2 => Math.Min(basis.Hp, rules.HpLimit),
        3 => basis.Physical,
        4 => basis.Magic,
        _ => throw new NotSupportedException($"未支持基准属性 {stat}")
    };

    internal static long Damage(Rules rules, Fighter actor, Fighter target, bool magic, Effect effect,
        double vulnerability = 0, double barrier = 1, int stacks = 1, bool trueDamage = false, bool useTargetStat = false,
        bool rolledCritical = false, double deathTime = 0, double boost = 0, long? received = null, long shieldBonus = 0)
    {
        // 客户端在倍率、防御、属性和最终扣血处分别转 decimal 向零截断。
        static long Whole(double value) => (long)(decimal)value;
        double stat = received ?? Basis(rules, useTargetStat || effect.TargetBasis ? target : actor, effect.Stat);
        double defense = trueDamage || effect.Pure ? 0 : magic ? target.MagicDefense : target.Defense;
        double element = Element(actor, target);
        long baseDamage = Whole(stat * effect.Rate) + shieldBonus;
        // DeathTime 的额外承伤在防御、属性和连锁之后结算，真实伤害不参与。
        bool amplified = deathTime > 0 && !trueDamage;
        bool critical = !trueDamage && (actor.CritChance >= 1 || rolledCritical);
        if (effect.Pure || trueDamage) barrier = 1;
        if ((amplified || effect.Pure) && critical) baseDamage += Whole(baseDamage * actor.CritDamage);
        // 普通伤害在防御阶段结算增伤。纯粹和真实伤害在属性修正后结算，真实伤害跳过易伤。
        double multiplier = 1 + (trueDamage ? 0 : vulnerability) + boost;
        long defended = Whole(baseDamage * Math.Round(Math.Max(0, 1 - defense), 4)
            * Math.Round(barrier, 4) * (trueDamage || effect.Pure ? 1 : Math.Round(multiplier, 4)));
        long adjusted = Whole(defended + defended * Math.Round(element, 4));
        if (trueDamage || effect.Pure) adjusted = Whole(adjusted * multiplier);
        if (critical && !amplified && !effect.Pure) adjusted += Whole(adjusted * actor.CritDamage);
        double chained = adjusted * (1 + target.Chain * rules.ChainRate);
        if (amplified) chained = Whole(chained * (1 + deathTime));
        return Math.Max(rules.MinDamage, Whole(chained * stacks));
    }
}
