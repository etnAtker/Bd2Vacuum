using Bd2Vacuum.Battle;
using Newtonsoft.Json.Linq;

namespace Bd2Vacuum.Replay;

// 每一项只统计实际执行的检查。配置、求解样本、准备盘面和客户端记录各自使用独立分母。
internal sealed class BattleAudit
{
    internal sealed class Sample(string name)
    {
        public string Name { get; } = name;
        public int[] Active { get; set; } = [];
        public bool Prepared { get; set; }
        public bool Settled { get; set; }
        public int Checkpoints { get; set; }
        public int Matched { get; set; }
        public HashSet<int> Effects { get; } = [];
        public string? Error { get; set; }
    }

    private readonly List<Sample> samples = [];
    internal Sample Begin(string name)
    {
        var sample = new Sample(name);
        samples.Add(sample);
        return sample;
    }

    private int recorded, reproduced;
    private readonly HashSet<int> recordedEffects = [];

    // 真实的 before 提供预扣前 SP，ready 提供配置和客户端状态。重建时不取连续推演的任何属性。
    internal void CompareRecorded(BattleScenario scenario, int turn, Placement[] order, Turn expected)
    {
        recorded++;
        var prepared = scenario.ReadPreparation(turn);
        var battle = prepared.Build();
        var replay = BattleSequence.Advance(battle, BattleSequence.Initial(battle), turn, order);
        CheckTurn(turn, expected, replay);
        reproduced++;
        foreach (var b in prepared.Active) recordedEffects.Add(b.Effect.Id);
    }

    internal object Report(BattleCatalog catalog, Dictionary<string, string?> traces)
    {
        var active = samples.Where(s => s.Active.Length > 0).ToArray();
        return new
        {
            parsing = catalog.ParsingCoverage(),
            settlement = new { samples = samples.Count, verifiedVictories = samples.Count(s => s.Settled) },
            restoration = new
            {
                snapshots = active.Length, restored = active.Count(s => s.Prepared),
                snapshotEffects = active.Where(s => s.Prepared).SelectMany(s => s.Active).Distinct().Order(),
                checkpoints = samples.Sum(s => s.Checkpoints), matched = samples.Sum(s => s.Matched),
                simulatedEffects = samples.SelectMany(s => s.Effects).Distinct().Order()
            },
            live = new { supplied = traces.Count, verified = traces.Count(t => t.Value == null),
                checkpoints = recorded, matched = reproduced, effects = recordedEffects.Order(), traces },
            cases = samples
        };
    }

    // 两条路线各自从同一随机种子开始。每到我方准备阶段，仅第二条从客户端格式的效果字段重建。
    internal static void Compare(Encounter battle, TrialResult trial, Sample sample)
    {
        Random? RandomForPlan() => trial.CriticalSeed is int seed ? new Random(seed) : null;
        var first = RandomForPlan();
        var second = RandomForPlan();
        var continuous = BattleSequence.Initial(battle);
        var resumed = continuous;
        Buff[]? pending = null;
        for (int i = 0; i < trial.Plan.Orders.Length * 2; i++)
        {
            int turn = battle.FirstTurn + i;
            var order = i % 2 == 0 ? trial.Plan.Orders[i / 2] : null;
            // 上一单方回合结束后，先按我方准备阶段更新关卡增伤，再导出本轮快照。
            if (i > 0 && order != null) continuous = BattleSequence.Prepare(battle, continuous, turn);
            if (i > 0 && order != null && continuous.Buffs.Length > 0)
            {
                pending = continuous.Buffs;
                sample.Checkpoints++;
                var raw = continuous.Buffs.Select(ReadBack).ToArray();
                var clean = continuous with { Buffs = [] };
                resumed = BattleSequence.Initial(BattleSequence.Resume(battle with { FirstTurn = turn }, raw, clean));
                Check(turn, continuous, resumed);
            }
            var a = BattleSequence.Advance(battle, continuous, turn, order, first);
            var b = BattleSequence.Advance(battle, resumed, turn, order, second);
            CheckTurn(turn, a, b);
            continuous = a.Final;
            resumed = b.Final;
            if (pending != null && (a.Won || order == null))
            {
                sample.Matched++;
                foreach (var buff in pending) sample.Effects.Add(buff.Effect.Id);
                pending = null;
            }
            if (a.Won) return;
        }
        throw new InvalidDataException("续算未能复现获胜方案");
    }

    private static Buff ReadBack(Buff b) => BattleScenario.ReadBuff(JObject.FromObject(new
    {
        id = b.Effect.Id, duration = b.Effect.Duration, elapsed = b.Elapsed, stacks = b.RawStacks ?? b.Stacks,
        effectiveStacks = b.Stacks > 0 ? b.Stacks : (int?)null, perStack = b.Effect.Rate, value = b.TotalRate,
        targetCount = b.TargetCount, shield = b.Shield, maxShield = b.MaxShield, dodges = b.Dodges,
        sourceCostume = b.SourceCostume, sourceBurst = b.SourceBurst
    }), b.Source, b.Target);

    // 每个效果号独立施放一次。只检查已触发的效果，选择目标和触发条件由整场用例覆盖。
    internal static (HashSet<int> Passed, Dictionary<int, string> Errors) Generate(IEnumerable<Modifier> definitions)
    {
        var passed = new HashSet<int>();
        var errors = new Dictionary<int, string>();
        foreach (var definition in definitions)
        {
            try
            {
                var applied = VerifyEffect(definition);
                foreach (var b in applied) passed.Add(b.Effect.Id);
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or InvalidOperationException or ArgumentException)
            {
                errors.Add(definition.Effect.Id, ex.Message);
            }
        }
        return (passed, errors);
    }

    private static Buff[] VerifyEffect(Modifier definition)
    {
        var effect = definition with
        {
            MainTarget = null, TargetElement = null, TargetMagic = null, WhenGroups = [], RequiredEffect = 0,
            BuffMinimum = 0, DebuffMinimum = 0, ChainMinimum = 0, InvertCondition = false, Replacement = null
        };
        var unit = new Fighter(1, 0, 100000, 100000, 0, 0, 100, 100, 0, 0, 0, 0);
        var basic = new Skill(2, 0, 0, false, false, 0, 1, 1, new Effect(0, 3, 1),
            [], [], [], 0, 0, 0, []);
        // 连锁附加效果必须实际命中，才能覆盖父效果生成子效果后的续算。
        var chain = effect.Kind == ModifierKind.ChainAdd ? effect.OnHit : null;
        var cast = basic with { Actor = 1, Costume = 1, Damage = chain == null ? null : basic.Damage, Self = [effect] };
        var battle = new Encounter(new Rules(3, 12, 20, 1, 0.1, 100000), 0.9,
            [unit], [unit with { Id = 2 }], 10, 10, [], [cast], [basic with { Basic = basic }]);
        var step = BattleSequence.Open(battle, [new Placement(1, 0, true)]).Steps.Single().Board;
        if (!step.Buffs.Any(b => b.Effect.Id == effect.Effect.Id) ||
            chain != null && !step.Buffs.Any(b => b.Effect.Id == chain.Effect.Id) ||
            effect.Aura != null && !step.Buffs.Any(b => b.Effect.Id == effect.Aura.Child.Effect.Id))
            throw new InvalidDataException("未生成预期的持续效果");
        var state = step with { RedActions = new Dictionary<int, int> { [2] = 0 } };
        if (effect.Maker is 2 or 6)
            battle = battle with { ExternalEffects = [effect], Friendly = [cast with { Self = [] }] };
        var restored = BattleSequence.Initial(BattleSequence.Resume(battle, step.Buffs.Select(ReadBack), state with { Buffs = [] }));
        Check(1, state, restored);
        CheckTurn(2, BattleSequence.EnemyTurn(battle, state), BattleSequence.EnemyTurn(battle, restored));
        return step.Buffs;
    }

    private static void CheckTurn(int turn, Turn a, Turn b)
    {
        if (!a.Hits.SequenceEqual(b.Hits) || a.Won != b.Won ||
            !a.Steps.Select(s => s.Actor).SequenceEqual(b.Steps.Select(s => s.Actor)) ||
            a.Steps.Where((s, j) => !s.Targets.SequenceEqual(b.Steps[j].Targets)).Any())
            throw new InvalidDataException($"第 {turn} 回合恢复后行动、伤害或胜负不符");
        Check(turn, a.Final, b.Final);
    }

    private static void Check(int turn, Board a, Board b)
    {
        if (!a.DeathCells.OrderBy(c => c.Cell).SequenceEqual(b.DeathCells.OrderBy(c => c.Cell)))
            throw new InvalidDataException($"第 {turn} 回合恢复后死亡区域不符");
        if (a.BlueSp != b.BlueSp || a.RedSp != b.RedSp) throw new InvalidDataException($"第 {turn} 回合恢复后 SP 不符");
        if (a.Units.Length != b.Units.Length) throw new InvalidDataException($"第 {turn} 回合恢复后角色数量不符");
        foreach (var u in a.Units)
        {
            var v = b.Units.SingleOrDefault(x => x.Id == u.Id);
            if (v == null || u with { OnDestroyed = null } != v with { OnDestroyed = null })
                throw new InvalidDataException($"第 {turn} 回合角色不符 {u} / {v}");
        }
        if (!a.CooldownReductions.OrderBy(p => p.Key).SequenceEqual(b.CooldownReductions.OrderBy(p => p.Key)))
            throw new InvalidDataException($"第 {turn} 回合恢复后冷却缩减不符");
        if (!a.SkillTurns.OrderBy(p => p.Key).SequenceEqual(b.SkillTurns.OrderBy(p => p.Key)))
            throw new InvalidDataException($"第 {turn} 回合恢复后技能记录不符");
        if (!a.RedActions.OrderBy(p => p.Key).SequenceEqual(b.RedActions.OrderBy(p => p.Key)))
            throw new InvalidDataException($"第 {turn} 回合恢复后敌方预约不符 {string.Join(",", a.RedActions)} / {string.Join(",", b.RedActions)}");
        static object State(Buff x) => new { x.Source, x.Target, x.Effect.Id, x.Effect.Duration, x.Effect.Rate, x.Effect.Stat, x.Effect.Pure, x.Effect.TargetBasis,
            x.Elapsed, x.Stacks, x.Shield, x.MaxShield, x.Dodges, x.TargetCount, x.SpChange, x.Silence };
        if (a.Buffs.Length != b.Buffs.Length) throw new InvalidDataException($"第 {turn} 回合恢复后持续效果数量不符");
        for (int i = 0; i < a.Buffs.Length; i++)
        {
            var expected = State(a.Buffs[i]);
            var actual = State(b.Buffs[i]);
            if (!expected.Equals(actual) || !(a.Buffs[i].Effect.Groups ?? []).SequenceEqual(b.Buffs[i].Effect.Groups ?? []))
                throw new InvalidDataException($"第 {turn} 回合恢复后持续效果不符 {expected} / {actual}");
        }
    }
}
