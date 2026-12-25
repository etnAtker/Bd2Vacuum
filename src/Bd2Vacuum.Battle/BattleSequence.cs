namespace Bd2Vacuum.Battle;

public enum ModifierKind { Taunt, Stat, Vulnerable, Dot, Barrier, Revival, NormalBoost, SpReduction, DotBoost, Chain, Focus, Shield, Silence, Heal, Wounded, Dispel, DeathTime, Dodge, DodgeIgnore, AvoidTarget, ChainBonus, DamageBoost, Pressure, Cooldown, Immunity, Immortal, Aura, ExtendDuration, SpRegen, ChainAdd, ChainKeeper, ReactiveDamage, StatusImmunity, Transformation }
public sealed record Reservation(int Costume, int SpReqCount, int Cooldown)
{
    public double SkillUseRate { get; init; } = 1;
    public bool RandomUse => SkillUseRate * 100 < 99;
}
public sealed record Summon(int Owner, int Character, int Element, Skill Skill, Move Push)
{
    public Summon ForActor(int id) => this with
    {
        Skill = Skill with { Actor = id, Basic = Skill.Basic == null ? null : Skill.Basic with { Actor = id },
            Bursts = Skill.Bursts.Select(s => s with { Actor = id }).ToArray() },
        Push = Push with { Actor = id }
    };
}
public sealed record EnemySpawn(int Character, int Count, Fighter Unit, Skill Skill);
public sealed record GroupTrigger(int Group, Modifier Bonus, int? Side = null);
public sealed record SkillAura(int Range, int Radius, Modifier Child);
public sealed record Displacement(int Direction, int Distance, double CrashRate);
public sealed record Modifier(Effect Effect, ModifierKind Kind, int SubType, int[] Groups, int CountType,
    int StackGain, int MaxStacks, Modifier? OnRevive)
{
    public bool BeforeHit { get; init; }
    public SkillAura? Aura { get; init; }
    public double HealthCost { get; init; }
    public int RequiredEffect { get; init; }
    public int RequiredStacks { get; init; }
    public int BuffMinimum { get; init; }
    public int DebuffMinimum { get; init; }
    public int ChainMinimum { get; init; }
    public bool UnlessGroups { get; init; }
    public int[] WhenGroups { get; init; } = [];
    public bool? MainTarget { get; init; }
    public bool? TargetMagic { get; init; }
    public int? TargetElement { get; init; }
    public Modifier? Replacement { get; init; }
    public bool AroundOwner { get; init; }
    public bool NextActor { get; init; }
    public int SpOnHit { get; init; }
    public Modifier? OnHit { get; init; }
    public int WoundedTarget { get; init; }
    public bool UseAttackerStat { get; init; }
    public double MagicRate { get; init; }
    public int? BuffType { get; init; }
    public int? Maker { get; init; }
    public int ExcludedGroup { get; init; }
}
public sealed record Skill(int Actor, int Costume, int Cost, bool Magic, bool Skip, int Range, int Radius, int Repeats,
    Effect? Damage, Effect? Alternate, int Multiple, int[] RequiredGroups,
    Modifier[] Self, Modifier[] Team, Modifier[] Hostile, int Cooldown, int CooldownChange, int TargetCooldownChange,
    Skill[] Bursts)
{
    public int ChainMinimum { get; init; }
    public int ChainMaximum { get; init; }
    public int DebuffMinimum { get; init; }
    public int[] TargetAttackTypes { get; init; } = [];
    public int[] TargetElements { get; init; } = [];
    public double RatePerTarget { get; init; }
    public double AlternateRatePerTarget { get; init; }
    public Displacement? Knockback { get; init; }
    public double RatePerSp { get; init; }
    public double RatePerRemainingSp { get; init; }
    public GroupTrigger? Trigger { get; init; }
    public int? InitialAction { get; init; }
    public Reservation[] Reservations { get; init; } = [];
    public Skill[] Alternatives { get; init; } = [];
    public EnemySpawn[] Spawns { get; init; } = [];
    public Skill? Basic { get; init; }
    public bool TrueDamage { get; init; }
    public double? VampireHealRate { get; init; }
    public bool InstantDeath { get; init; }
    public bool AlternateTrueDamage { get; init; }
    public bool? MainTarget { get; init; }
    public bool AlternateDeath { get; init; }
    public int TargetSpGain { get; init; }
    public bool StatusAttack { get; init; }
    public bool SelfDestruct { get; init; }
    public int SpGain { get; init; }
    public int GainPerHit { get; init; }
    public int DrainPerHit { get; init; }
    public Skill AtLevel(int level) => level == 0 ? this : level > 0 && level <= Bursts.Length
        ? Bursts[level - 1] : throw new NotSupportedException($"技能 {Costume} 没有爆发等级 {level}");
}
public sealed record Encounter(Rules Rules, double MaxDefense, Fighter[] Allies, Fighter[] Enemies,
    int BlueSp, int RedSp, Move[] Pushes, Skill[] Friendly, Skill[] Opposing)
{
    public bool Incoming => Opposing.Any(s => s.Damage != null || s.InstantDeath || s.StatusAttack || s.Spawns.Length > 0);
    public Summon[] Pets { get; init; } = [];
    public Fighter[] InitialPets { get; init; } = [];
    public Summon? Pet => Pets.Length == 1 ? Pets[0] : null;
    public Summon[] InitialSummons { get; init; } = [];
    public Summon? PetFor(int id, Board? board = null) => FindPet(id, board?.Summons ?? InitialSummons);

    internal Summon? FindPet(int id, Summon[] instances)
    {
        foreach (var pet in instances)
            if (pet.Skill.Actor == id) return pet;
        foreach (var pet in Pets)
            if (pet.Skill.Actor == id) return pet;
        return null;
    }
    internal bool Summoner(int id) => Pets.Length != 0 && Pets.Any(p => p.Owner == id);
    public bool AllowPlayerCritical { get; init; } = true;
    internal bool AllowPushCollision { get; init; } = true;
    public bool AllowDeaths { get; init; } = true;
    internal Board? Prepared { get; init; }
    public int FirstTurn { get; init; } = 1;
    public IReadOnlyDictionary<(int Actor, int Costume), int> InitialSkillTurns { get; init; }
        = new Dictionary<(int, int), int>();
    internal Skill SkillFor(int id, Board? board = null) => FindSkill(id, board?.Summons ?? InitialSummons);
    internal Skill FindSkill(int id, Summon[] instances) => FindPet(id, instances)?.Skill ?? Friendly.Single(s => s.Actor == id);
    internal Fighter[] Team(Board board, bool livingOnly = true) => board.Units.Where(u => (!livingOnly || u.Hp > 0) &&
        (PetFor(u.Id, board) != null || Allies.Any(a => a.Id == u.Id))).ToArray();
}
public sealed record Turn(Step[] Steps, Hit[] Hits, Board Final, bool Won)
{
    public IReadOnlyDictionary<int, int>? RedReservations { get; init; }
    public IReadOnlyDictionary<int, int> RedActions { get; init; } = new Dictionary<int, int>();
}

public static class BattleSequence
{
    public static Board Initial(Encounter battle) =>
        battle.Prepared ?? new(battle.Allies.Concat(battle.Enemies).Concat(battle.InitialPets).ToArray(), [], battle.BlueSp, battle.RedSp)
            { SkillTurns = battle.InitialSkillTurns, Summons = battle.InitialSummons };

    public static Encounter Resume(Encounter battle, IEnumerable<Buff> active) =>
        battle with { Prepared = new SkillTurn(battle, Initial(battle), null, battle.FirstTurn, false, null).Restore(active) };

    // 从准备盘面重放，不复用搜索缓存。持续伤害可以在最后一轮敌方响应时结束战斗。
    public static Board VerifyVictory(Encounter battle, Placement[][] orders, int? criticalSeed = null)
    {
        var critical = criticalSeed is int seed ? new Random(seed) : null;
        var board = Initial(battle);
        for (int i = 0; i < orders.Length; i++)
        {
            int turn = battle.FirstTurn + 2 * i;
            var result = Advance(battle, board, turn, orders[i], critical);
            if (!result.Won) result = Advance(battle, result.Final, turn + 1, null, critical);
            if (result.Won)
            {
                if (i + 1 != orders.Length) throw new InvalidOperationException("胜利后仍有行动指令");
                return result.Final;
            }
            board = result.Final;
        }
        throw new InvalidOperationException("从准备盘面重放方案未获胜");
    }

    // 我方在奇数回合预扣双方 SP，敌方在下一回合执行仍存活者的预约。
    public static Turn Advance(Encounter battle, Board previous, int number, Placement[]? order, Random? critical = null) =>
        Advance(battle, previous, number, order, trace: true, critical: critical);

    internal static Turn Advance(Encounter battle, Board previous, int number, Placement[]? order, bool trace,
        int actionLimit = int.MaxValue, Random? critical = null)
    {
        if (number < 1 || (number % 2 == 1) != (order != null)) throw new ArgumentException("回合与行动方不一致");
        // 先把上回合已落地的召唤物接到队尾。当前行动中新生成的单位下轮才预约。
        if (previous.Spawns.Length != 0 || battle.Enemies.Any(u => u.Spawned))
        {
            bool Present(int id) => previous.Units.Any(u => u.Id == id);
            battle = battle with
            {
                Enemies = [.. battle.Enemies.Where(u => !u.Spawned || Present(u.Id)), .. previous.Spawns.Select(p => p.Unit)],
                Opposing = [.. battle.Opposing.Where(s => Present(s.Actor)), .. previous.Spawns.Select(p => p.Skill)]
            };
        }
        Skill Basic(Skill s) => s.Basic ?? throw new NotSupportedException($"角色 {s.Actor} 缺少普攻配置");
        Skill Blue(Placement m)
        {
            var s = battle.SkillFor(m.Actor, previous);
            if (m.Normal && m.Cast || !m.Cast && m.Burst != 0) throw new ArgumentException("行动类型不合法");
            if (m.Cast)
            {
                int cost = Cost(battle, previous, s, m.Burst);
                var cast = s.AtLevel(m.Burst);
                return cost == cast.Cost ? cast : cast with { Cost = cost };
            }
            return m.Normal ? Basic(s) : s with { Costume = -1, Cost = 0 };
        }
        Skill Red(Skill s)
        {
            int action = previous.RedActions[s.Actor];
            if (action == 0) return Basic(s);
            return action == s.Costume ? s : s.Alternatives.SingleOrDefault(a => a.Costume == action)
                ?? throw new NotSupportedException($"缺少备用服装 {action} 的技能");
        }
        var skills = order != null ? order.Take(actionLimit).Select(Blue) :
            battle.Opposing.Where(s => previous.Units.Any(u => u.Id == s.Actor && u.Hp > 0)).Select(Red);
        return new SkillTurn(battle, previous, order, number, trace, critical).Resolve(skills.ToArray());
    }

    public static Turn Open(Encounter battle, Placement[] order) => Advance(battle, Initial(battle), battle.FirstTurn, order);

    public static Turn EnemyTurn(Encounter battle, Board previous) =>
        Advance(battle, previous, battle.FirstTurn + 1, null);

    public static Turn Finish(Encounter battle, Board previous, Placement[] order) => Advance(battle, previous, battle.FirstTurn + 2, order);

    // 仅结算上一回合留下的费用修正，基础费用最低为零，爆发的额外费用单独加算。
    internal static int Cost(Encounter battle, Board board, Skill skill, int level)
    {
        if (Transformed(board, skill)) return 0;
        int cost = skill.AtLevel(level).Cost;
        int change = 0;
        foreach (var buff in board.Buffs)
            if (buff.Target == skill.Actor) change += buff.SpChange;
        if (change == 0) return cost;
        if (battle.Rules.SpReductionMin is not int min || battle.Rules.SpReductionMax is not int max)
            throw new NotSupportedException("缺少技能 SP 消耗修正上下限");
        return cost - skill.Cost + Math.Max(0, skill.Cost + Math.Clamp(change, min, max));
    }

    public static Reservation? Reserve(Skill skill, int sp, IReadOnlyDictionary<(int Actor, int Costume), int> turns,
        int turn, int? observed = null, Random? random = null)
    {
        foreach (var r in skill.Reservations)
        {
            if (r.SpReqCount > sp || turns.TryGetValue((skill.Actor, r.Costume), out int used) && used + r.Cooldown > turn)
                continue;
            // 客户端按服装顺序检查，使用率乘 100 后与 0..99 的整数做包含等号的比较。
            // 当前准备回合已有结果，只有概率预约可以跳过可用的前序技能。
            if (r.RandomUse && (observed.HasValue ? observed != r.Costume :
                random != null && r.SkillUseRate * 100 < random.Next(100))) continue;
            return r;
        }
        return null;
    }

    // 变身外观编号不参与技能查询。只有原服装的同一变身效果可免 SP、冷却。
    internal static bool Transformed(Board board, Skill skill) =>
        skill.Self.Length > 0 && skill.Self.Any(m => m.Kind == ModifierKind.Transformation &&
            board.Buffs.Any(b => b.Target == skill.Actor && b.Effect.Id == m.Effect.Id));

    internal static bool Available(Board board, Skill skill, int turn) =>
        (Transformed(board, skill) || !board.SkillTurns.TryGetValue((skill.Actor, skill.Costume), out int used) || used + skill.Cooldown <= turn) &&
        !board.Buffs.Any(b => b.Target == skill.Actor && b.Silence);
}
