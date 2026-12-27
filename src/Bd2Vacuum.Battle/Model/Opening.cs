namespace Bd2Vacuum.Battle;

// 普通野外战斗在我方准备阶段更新双方层数，紧随其后的敌方回合沿用同一层。
public sealed record DeathTimeRule(int StartTurn, int Id, double BuffValue, double MagicValue)
{
    public int Level(int turn)
    {
        int ready = turn % 2 == 0 ? turn - 1 : turn;
        return StartTurn < 0 || ready < StartTurn ? 0 : (ready - StartTurn) / 2 + 1;
    }
}

public sealed record Rules(int Width, int Cells, int MaxSp, long MinDamage, double ChainRate, double HpLimit)
{
    public DeathCell[] DeathCells { get; init; } = [];
    public double? DamageRate { get; init; }
    public double? HealthRate { get; init; }
    public DeathTimeRule? DeathTime { get; init; }
    public int? SpReductionMin { get; init; }
    public int? SpReductionMax { get; init; }
}
internal readonly record struct ImmunityRule(int? Costume, string ClassType, int SubType, int Group)
{
    internal bool Matches(Effect effect, int[]? groups)
    {
        if (effect.CountType is 2 or 3 || ClassType != effect.ClassType) return false;
        bool exact = ClassType == "BuffGroupCancel";
        if ((exact || SubType != 0) && SubType != effect.SubType) return false;
        return !exact && Group == 0 || (groups ?? effect.Groups)?.Contains(Group) == true;
    }
}

public sealed record Fighter(int Id, int Cell, long Hp, long MaxHp, int Chain, int Element,
    double Physical, double Magic, double Defense, double MagicDefense, double ElementDamage, double Resistance)
{
    public double CritChance { get; init; }
    public double CritDamage { get; init; }
    public double? BasePhysical { get; init; }
    public double? BaseMagic { get; init; }
    internal bool? MagicAttack { get; init; }
    public Skill? OnDestroyed { get; init; }
    public bool Spawned { get; init; }
    // 空值沿用准备快照中的服装。实际施放备用技能后，换装状态随角色跨回合保留。
    public int? ActiveCostume { get; init; }
    internal ImmunityRule[] Immunities { get; init; } = [];

    // 固有免疫随实际出手的服装切换。驱散的两个零值也要逐项匹配。
    internal bool ImmuneTo(Effect effect, int[]? groups = null)
    {
        foreach (var rule in Immunities)
            if (rule.Costume == ActiveCostume && rule.Matches(effect, groups)) return true;
        return false;
    }
}
public enum DamageScaling { None, CasterBuffs, TargetDebuffs, CasterShield, TargetGroup, CasterGroup }

public sealed record Effect(int Id, int Stat, double Rate, int Duration = 0)
{
    internal string? ClassType { get; init; }
    internal int SubType { get; init; }
    internal int CountType { get; init; }
    public bool TargetBasis { get; init; }
    public int[]? Groups { get; init; }
    public bool Pure { get; init; }
    public DamageScaling Scaling { get; init; }
    public double ScalingValue { get; init; }
}
public sealed record Move(int Actor, bool Skip, bool Magic, Effect Damage, int Direction = 0, int Distance = 0,
    int SpGain = 0, int Range = 0, int Radius = 0, int Repeats = 1, Effect? Dot = null,
    Effect? Revival = null, int CooldownChange = 0, int Costume = 0, int DotStacks = 0, double CrashRate = 0);
public sealed record Opening(Rules Rules, Fighter[] Allies, Fighter[] Enemies, int BlueSp, int RedSp, Move[] Moves);

public sealed record Buff(Effect Effect, int Source, int Target, int Elapsed, int Stacks = 0, long Shield = 0, int SpChange = 0,
    bool Silence = false, int TargetCount = 1, int Dodges = 0, long MaxShield = 0)
{
    // Effect.Rate 始终为单层值。客户端的合计值只用于核对。
    public double TotalRate => Effect.Rate * Math.Max(1, Stacks);
    public bool Stunned => Definition?.Kind == ModifierKind.Stun;
    public int? RawStacks { get; init; }
    public int? SourceCostume { get; init; }
    public int? SourceBurst { get; init; }
    internal Skill? SourceAction { get; init; }
    internal Modifier? Definition { get; init; }
    internal Modifier? OnHit { get; init; }
    internal SkillAura? Aura { get; init; }
}
public sealed record Hit(int Action, int Actor, int Target, int Effect, int Repeat, bool Dot, long Value, long Before, long After,
    bool Counter = false, bool Collision = false);
// Remaining 为 -1 时持续到战斗结束。
public readonly record struct DeathCell(int Cell, int Remaining);
internal sealed record RetiredCaster(Fighter Unit, Skill Skill, int BattleId = 0, int Character = 0);

public sealed record Board(Fighter[] Units, Buff[] Buffs, int BlueSp, int RedSp)
{
    internal RetiredCaster[] Retired { get; init; } = [];
    public DeathCell[] DeathCells { get; init; } = [];
    public EnemySpawn[] Spawns { get; init; } = [];
    public Summon[] Summons { get; init; } = [];
    // 双方共用递增编号，退场后不复用，以免旧行动和持续效果指向新单位。
    public int LastSpawnId { get; init; }
    internal static readonly IReadOnlyDictionary<int, int> NoActions =
        new System.Collections.ObjectModel.ReadOnlyDictionary<int, int>(new Dictionary<int, int>());
    internal static readonly IReadOnlyDictionary<(int, int), int> NoTurns =
        new System.Collections.ObjectModel.ReadOnlyDictionary<(int, int), int>(new Dictionary<(int, int), int>());
    public IReadOnlyDictionary<int, int> RedActions { get; init; } = NoActions;
    public IReadOnlyDictionary<(int Actor, int Costume), int> CooldownReductions { get; init; } = NoTurns;
    public IReadOnlyDictionary<(int Actor, int Costume), int> SkillTurns { get; init; }
        = NoTurns;
}
public sealed record Step(int Actor, int[] Targets, Board Board);
public sealed record Resolution(Step[] Steps, Hit[] Hits, Board Final)
{
    public IReadOnlyDictionary<int, (int Costume, int Turn)> SkillTurns =>
        Final.SkillTurns.ToDictionary(p => p.Key.Actor, p => (p.Key.Costume, p.Value));
}
