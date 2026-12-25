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
    public double? DamageRate { get; init; }
    public double? HealthRate { get; init; }
    public DeathTimeRule? DeathTime { get; init; }
    public int? SpReductionMin { get; init; }
    public int? SpReductionMax { get; init; }
}
public sealed record Fighter(int Id, int Cell, long Hp, long MaxHp, int Chain, int Element,
    double Physical, double Magic, double Defense, double MagicDefense, double ElementDamage, double Resistance)
{
    public double CritChance { get; init; }
    public double CritDamage { get; init; }
    public double? BasePhysical { get; init; }
    public double? BaseMagic { get; init; }
    public Skill? OnDestroyed { get; init; }
    public bool Spawned { get; init; }
}
public enum DamageScaling { None, CasterBuffs, TargetDebuffs, CasterShield, TargetGroup, CasterGroup }

public sealed record Effect(int Id, int Stat, double Rate, int Duration = 0)
{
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
    internal Modifier? OnHit { get; init; }
    internal SkillAura? Aura { get; init; }
}
public sealed record Hit(int Action, int Actor, int Target, int Effect, int Repeat, bool Dot, long Value, long Before, long After,
    bool Counter = false, bool Collision = false);
public sealed record Board(Fighter[] Units, Buff[] Buffs, int BlueSp, int RedSp)
{
    public EnemySpawn[] Spawns { get; init; } = [];
    public Summon[] Summons { get; init; } = [];
    // 双方共用递增编号，退场后不复用，以免旧行动和持续效果指向新单位。
    public int LastSpawnId { get; init; }
    public IReadOnlyDictionary<int, int> RedActions { get; init; } = new Dictionary<int, int>();
    public IReadOnlyDictionary<(int Actor, int Costume), int> SkillTurns { get; init; }
        = new Dictionary<(int, int), int>();
}
public sealed record Step(int Actor, int[] Targets, Board Board);
public sealed record Resolution(Step[] Steps, Hit[] Hits, Board Final)
{
    public IReadOnlyDictionary<int, (int Costume, int Turn)> SkillTurns =>
        Final.SkillTurns.ToDictionary(p => p.Key.Actor, p => (p.Key.Costume, p.Value));
}
