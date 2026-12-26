using Bd2Vacuum;
using Bd2Vacuum.Battle;

using Newtonsoft.Json.Linq;

internal static partial class FieldTests
{
    private static TacticsState ReadyField(JObject data, int turn = 1, int field = 3)
    {
        var state = new TacticsState { Ready = true, Turn = turn, FieldId = field, Sp = 15, RedSp = 15, Capture = () => data };
        state.Fighters = new[] { "blue", "red" }.SelectMany(side => data["board"]![side]!["units"]!.Select(u =>
            new FieldUnit(side == "blue", (int)u["character"]!, (int)u["costume"]!,
                side == "blue" ? -1 : (int)u["cell"]!, (long)u["hp"]!, Reservation: (int?)u["action"] ?? 0))).ToArray();
        state.Units = state.Fighters.Where(f => f.Ally)
            .Select((f, i) => new TacticsUnit(f.Character, f.Character.ToString(), i, 0, null, 0, false)).ToArray();
        return state;
    }

    // 重试流程只需确定无解的准备盘面。保留敌方预约和全套技能，让单个残血队员面对完整敌队。
    private static JObject UnwinnableField()
    {
        var data = Load();
        var blue = data["board"]!["blue"]!;
        var unit = blue["units"]!.First!;
        unit["hp"] = 1;
        blue["units"] = new JArray(unit);
        blue["order"] = new JArray((int)unit["id"]!);
        foreach (var enemy in data["board"]!["red"]!["units"]!) enemy["hp"] = enemy["maxHp"] = 1000000;
        return data;
    }

    internal static void Run(Action<string, Action> check)
    {
        TargetingTests(check);
        RestorationTests(check);
        ContinuationTests(check);
        ExecutionTests(check);
        EnemyRulesTests(check);
        SearchTests(check);
        StatusesTests(check);
        FriendlyRulesTests(check);
        SummonsTests(check);
        ConditionsTests(check);
    }

    // 将连续重放结果转成下一轮的输入。保留盘面编号，不复用上一回合的状态或技能记录。
    private static JObject ReadySnapshot(JObject input, Board board)
    {
        var snapshot = (JObject)input.DeepClone();
        snapshot["deathCells"] = JArray.FromObject(board.DeathCells);
        foreach (var u in snapshot["board"]!["blue"]!["units"]!.Concat(snapshot["board"]!["red"]!["units"]!))
        {
            int id = (int)u["id"]!;
            var fighter = board.Units.Single(f => f.Id == id);
            u["cell"] = fighter.Cell;
            u["hp"] = fighter.Hp;
            u["chain"] = fighter.Chain;
            u["baseStats"] = u["stats"]!.DeepClone();
            u["skillTurns"] = JObject.FromObject(board.SkillTurns.Where(p => p.Key.Actor == id)
                .ToDictionary(p => p.Key.Costume, p => p.Value));
            u["cooldownReductions"] = JObject.FromObject(board.CooldownReductions.Where(p => p.Key.Actor == id)
                .ToDictionary(p => p.Key.Costume, p => p.Value));
            u["buffs"] = JArray.FromObject(board.Buffs.Where(b => b.Target == id).Select(b => new
            {
                id = b.Effect.Id, sourceUnit = b.Source, sourceCostume = b.SourceCostume, sourceBurst = b.SourceBurst, duration = b.Effect.Duration, elapsed = b.Elapsed,
                stacks = b.Stacks, value = b.TotalRate, perStack = b.Effect.Rate, shield = b.Shield,
                maxShield = b.MaxShield, dodges = b.Dodges, targetCount = b.TargetCount
            }));
        }
        return snapshot;
    }

    private static JObject Status(int id, string kind, int stat, double rate, int duration, int apply,
        int sub = 0, double magic = 0) => JObject.FromObject(new
    {
        Id = id, ClassType = kind, StatType = stat, BuffValue = rate, MagicValue = magic, BuffTurn = duration,
        BuffApplyType = apply, SubType = sub, OwnerType = 0, AddBuffId = 0, ConditionAddBuffId = 0, BuffType = 0,
        BuffMakerType = 0, BuffCountType = 0, OverLapCount = 0, OverLapMax = 0, OverLapRedeucePerTurn = 0,
        groups = new[] { 100 }
    });

    private static JObject FriendlySummon(int character, int range)
    {
        var summon = Status(character + 100, "Summon", 0, character, 0, 2, magic: 1);
        var action = range == 5 ? Status(50301001, "StatBuff", 9, 0.25, 4, 3)
            : Status(character + 200, "SelfDestruction", 4, 3, 0, 0);
        if (range == 5)
        {
            action["OverLapCount"] = 1;
            action["OverLapMax"] = 4;
            action["OwnerType"] = 1;
        }
        summon["summon"] = JObject.FromObject(new
        {
            character, costume = character * 10 + 1,
            skill = new { AttackRange = range, AttackRangeCount = 1, RepeatCount = 1, TargetType = 0,
                MainTargetType = 0, SpReqCount = range == 5 ? 1 : 0, Cooldown = range == 5 ? 1 : 0 },
            rules = new { element = 0, targetType = 0, range = 0, rangeCount = 1, attackType = 1, spGain = 1,
                knockback = Status(2101, "KnockBack", 4, 0.3, 1, 0, 4), effects = new[] { action } }
        });
        return summon;
    }

    private static Encounter EnemySummoner(bool selfDestruct = false, bool missingStats = false, bool missingRates = false)
    {
        var summon = Status(248, "Summon", 0, 300, 0, 2, magic: 2);
        summon["OwnerType"] = 1;
        summon["summon"] = JObject.FromObject(new
        {
            character = 300, costume = 3000,
            stats = new { HealthValue = 400, PhysicalPowerValue = 25, MagicPowerValue = 50, PhysicalDefenseValue = 0,
                MagicDefenseValue = 0, CriticalChanceValue = 0, CriticalDamageRateValue = 0, ElementPowerValue = 0, ElementDefenseValue = 0 },
            skill = new { SpReqCount = 1, Cooldown = 3, SkillUseRate = 1, TargetType = 0, MainTargetType = 0,
                AttackRange = 0, AttackRangeCount = 1, RepeatCount = 1 },
            rules = new { element = 0, attackType = 1, targetType = 0, range = 0, rangeCount = 1, spGain = 1,
                effects = new[] { Status(249, selfDestruct ? "SelfDestruction" : "DotDamage", 4, 1, 0, 0) } }
        });
        if (missingStats) summon["summon"]!["stats"]!.Parent!.Remove();
        return Duel((_, enemy) => enemy[0] = summon, 0, missingRates ? null : data =>
        {
            data["damageRate"] = 3;
            data["healthRate"] = 1.5;
        });
    }

    private static Encounter Duel(Action<JArray, JArray> configure, int? enemyRange = null, Action<JObject>? prepare = null)
    {
        var data = Load("Support");
        JArray Effects(string side, int id) => (JArray)data["board"]![side]!["units"]!
            .Single(u => (int)u["id"]! == id)["rules"]!["effects"]!;
        var guard = Effects("blue", 3);
        foreach (var m in guard) { m["BuffType"] = 0; m["BuffMakerType"] = 0; }
        var enemy = Effects("red", 5);
        enemy.RemoveAt(1);
        if (enemyRange is int range)
            data["board"]!["red"]!["units"]!.Single(u => (int)u["id"]! == 5)["skill"]!["AttackRange"] = range;
        prepare?.Invoke(data);
        configure(guard, enemy);
        var b = BattleScenario.Extract(new JObject(), data, data).Encounter();
        Fighter Unit(Fighter u) => u with { Hp = 2000, MaxHp = 2000, Cell = 0, Element = 0,
            Magic = 100, MagicDefense = 0, CritChance = 0, CritDamage = 0 };
        return b with
        {
            BlueSp = 5, Allies = [Unit(b.Allies.Single(u => u.Id == 3))], Enemies = [Unit(b.Enemies.Single(u => u.Id == 5))],
            Friendly = [b.Friendly.Single(s => s.Actor == 3)],
            Opposing = [b.Opposing.Single(s => s.Actor == 5) with { Range = 0, Repeats = 4 }]
        };
    }

    private static Turn CastEnemy(Encounter battle) =>
        BattleSequence.EnemyTurn(battle, BattleSequence.Initial(battle) with
        {
            BlueSp = 5, RedSp = 5, RedActions = battle.Opposing.ToDictionary(s => s.Actor, s => s.Costume)
        });

    private static Turn Respond(Encounter battle) =>
        BattleSequence.EnemyTurn(battle, BattleSequence.Open(battle, [new(3, 0, true)]).Final);

    // 第四章实测第三回合。复用首回合静态配置，按当次准备快照重新分配我方局部编号。
    private static JObject DispelTurnThree()
    {
        var data = Load("Dispel");
        var blue = data["board"]!["blue"]!;
        var red = data["board"]!["red"]!;
        blue["sp"] = 11;
        red["sp"] = 3;
        blue["order"] = new JArray(2, 1, 4, 3);
        red["order"] = new JArray(11, 12, 7, 5, 6, 9, 8, 10);
        var units = blue["units"]!.ToArray();
        blue["units"] = new JArray(units[0], units[3], units[1], units[2]);
        int[] hp = [769, 353, 259, 303, 0, 0, 0, 0, 0, 0, 299, 282];
        int id = 0;
        foreach (var u in blue["units"]!.Concat(red["units"]!))
        {
            u["id"] = ++id;
            u["hp"] = u["stats"]!["CST_HEALTH"] = hp[id - 1];
            if (id <= 4) u["cell"] = id - 1;
            else u["action"] = id == 12 ? 704800 : 0;
            if (id is 2 or 3 or 11) u["skillTurns"]![(string)u["costume"]!] = id == 11 ? 2 : 1;
        }
        return data;
    }

    private static Encounter Support()
    {
        var data = Load("Support");
        return BattleScenario.Extract(new JObject(), data, data).Encounter();
    }

    private sealed class Roll(int percent) : Random
    {
        public override int Next(int maxValue) => percent * maxValue / 100;
        public override double NextDouble() => percent / 100d;
    }

    private static JObject Load(string name = "Field")
    {
        using var file = typeof(FieldTests).Assembly.GetManifestResourceStream($"Battle.{name}.json");
        using var reader = new StreamReader(file!);
        return JObject.Parse(reader.ReadToEnd());
    }

    private static void Assert(bool ok)
    {
        if (!ok) throw new Exception("战斗求解不符");
    }
}
