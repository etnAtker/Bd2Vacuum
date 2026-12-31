namespace Bd2Vacuum.Battle;

public enum ModifierKind { Taunt, Stat, Vulnerable, Dot, Barrier, Revival, NormalBoost, SpReduction, DotBoost, Chain, Focus, Shield, Silence, Heal, Wounded, Dispel, DeathTime, Dodge, DodgeIgnore, AvoidTarget, ChainBonus, DamageBoost, Pressure, Cooldown, Immunity, Immortal, Aura, ExtendDuration, SpRegen, ChainAdd, ChainKeeper, ReactiveDamage, StatusImmunity, Transformation, ResetCooldown, Stun, Marker, DamageType, GroupImmunity, MaxCooldownReduction, ChainLimit }
public sealed record Reservation(int Costume, int SpReqCount, int Cooldown)
{
    public double SkillUseRate { get; init; } = 1;
    public bool RandomUse => SkillUseRate * 100 < 99;
}
public sealed record Summon(int Owner, int Character, int Element, Skill Skill, Move Push)
{
    internal ImmunityRule[] Immunities { get; init; } = [];
    internal Fighter CreateUnit(Fighter owner, int cell) => owner with
    {
        Id = Skill.Actor, Cell = cell, Hp = owner.MaxHp, Chain = 0, Element = Element,
        Immunities = Immunities, ActiveCostume = null
    };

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
    public bool RequireAllGroups { get; init; }
    public bool InvertCondition { get; init; }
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
    internal ImmunityRule[] Immunities { get; init; } = [];
    public int ExcludedGroup { get; init; }
}

// 条件按每一段命中时的目标状态判断。同一条规则只能替换伤害或判定即死。
public sealed record DamageCondition
{
    public bool? MainTarget { get; init; }
    public int RequiredEffect { get; init; }
    public int RequiredStacks { get; init; }
    public int Multiple { get; init; }
    public int[] RequiredGroups { get; init; } = [];
    public int ChainMinimum { get; init; }
    public int ChainMaximum { get; init; }
    public int DebuffMinimum { get; init; }
    public int[] TargetAttackTypes { get; init; } = [];
    public int[] TargetElements { get; init; } = [];
}

public abstract record ConditionalHit(DamageCondition When);
public sealed record ReplaceDamage(DamageCondition When, Effect Effect, bool TrueDamage, double RatePerTarget) : ConditionalHit(When);
public sealed record ConditionalDeath(DamageCondition When, bool OnMatch, bool Purge) : ConditionalHit(When);

public sealed record Skill(int Actor, int Costume, int Cost, bool Magic, bool Skip, int Range, int Radius, int Repeats,
    Effect? Damage,
    Modifier[] Self, Modifier[] Team, Modifier[] Hostile, int Cooldown, int CooldownChange, int TargetCooldownChange,
    Skill[] Bursts)
{
    public int BurstLevel { get; init; }
    public ConditionalHit? Condition { get; init; }
    public double RatePerTarget { get; init; }
    public Displacement? Knockback { get; init; }
    public double RatePerSp { get; init; }
    public double RatePerRemainingSp { get; init; }
    public GroupTrigger? Trigger { get; init; }
    public int? InitialAction { get; init; }
    internal bool PriorityUse { get; init; }
    public Reservation[] Reservations { get; init; } = [];
    public Skill[] Alternatives { get; init; } = [];
    public EnemySpawn[] Spawns { get; init; } = [];
    public Skill? Basic { get; init; }
    public bool TrueDamage { get; init; }
    public double? VampireHealRate { get; init; }
    public int? DeathZoneTurns { get; init; }
    public bool? DamageOnMain { get; init; }
    public int DamageGroup { get; init; }
    public bool PurgeOnDeath { get; init; }
    public bool InstantDeath { get; init; }
    public int TargetSpGain { get; init; }
    public bool StatusAttack { get; init; }
    public bool SelfDestruct { get; init; }
    public int SpGain { get; init; }
    public int GainPerHit { get; init; }
    public int DrainPerHit { get; init; }
    public int? FixedCell { get; init; }
    internal Skill ForCostume(int? costume) => costume == null || costume == Costume ? this :
        Alternatives.SingleOrDefault(a => a.Costume == costume)
            ?? throw new NotSupportedException($"缺少备用服装 {costume} 的技能");

    public Skill AtLevel(int level) => level == 0 ? this : level > 0 && level <= Bursts.Length
        ? Bursts[level - 1] : throw new NotSupportedException($"技能 {Costume} 没有爆发等级 {level}");
}
