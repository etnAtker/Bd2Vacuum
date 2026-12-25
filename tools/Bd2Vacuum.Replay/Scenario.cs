using Bd2Vacuum.Battle;
using Newtonsoft.Json.Linq;

namespace Bd2Vacuum.Replay;

internal sealed class Scenario(JObject data)
{
    public const string Mvid = "d4989ecc-d47f-415e-9a28-7a60b1293532";
    public JObject Data => data;
    private JToken Blue => data["blue"]!;
    private JToken Red => data["red"]!;
    private JToken[] Allies => Blue["units"]!.ToArray();
    private JToken[] Enemies => Red["units"]!.ToArray();
    private static bool Destructible(JToken unit) => (bool?)unit["destructible"] == true;

    // 客户端按首次出手顺序分配我方编号。核对事件保留原号，离线配置只保留编号集合。
    internal JObject Export()
    {
        var result = (JObject)data.DeepClone();
        var allies = result["blue"]!["units"]!.ToArray();
        if (allies.Any(u => u["buffs"]!.Any()) || Enemies.Any(u => u["buffs"]!.Any()))
            throw new NotSupportedException("初始效果可能引用战斗编号，无法独立导出");
        var ids = allies.Select(u => (int)u["id"]!).OrderBy(i => i).ToArray();
        for (int i = 0; i < allies.Length; i++) allies[i]["id"] = ids[i];
        return result;
    }

    // 只保存当前提交前可用的角色配置。阵亡格不可移动，保留其位置。
    public static Scenario Extract(JToken session, JToken start, JToken ready)
    {
        var board = ready["board"]!;
        JObject Team(string name, bool player)
        {
            var source = board[name]!;
            var units = source["units"]!.Cast<JObject>().ToDictionary(u => (int)u["id"]!);
            var order = player ? units.Keys.OrderBy(id => (int)units[id]["character"]!).ToArray()
                : source["order"]!.Values<int>().ToArray();
            // 可破坏物在盘面上占格，但客户端不会给它们分配出手顺序。
            if (!player) order = [.. order, .. units.Keys.Where(id => Destructible(units[id]))];
            if (!order.OrderBy(i => i).SequenceEqual(units.Keys.OrderBy(i => i)))
                throw new InvalidDataException("队伍序列不完整，出手顺序与盘面单位不匹配");
            // 续算光环需要先按实际站位核对覆盖，再按候选站位重算。
            bool positioned = player && units.Values.Any(v => v["buffs"]?.Any() == true);
            var result = new JArray();
            foreach (var id in order)
            {
                var u = (JObject)units[id].DeepClone();
                if (player)
                {
                    if ((long)u["hp"]! > 0 && !positioned) u.Remove("cell");
                    u.Remove("action");
                    u.Remove("burst");
                }
                u.Remove("effects");
                foreach (var p in u.Descendants().OfType<JProperty>().Where(p => p.Value.Type == JTokenType.Null).ToArray())
                    p.Remove();
                result.Add(u);
            }
            return new JObject { ["sp"] = start["board"]![name]!["sp"], ["units"] = result };
        }
        var rules = (JObject)ready.DeepClone();
        rules.Remove("board");
        return new Scenario(new JObject
        {
            ["gameMvid"] = session["gameMvid"], ["group"] = start["group"], ["stage"] = start["stage"],
            ["rules"] = rules, ["blue"] = Team("blue", true), ["red"] = Team("red", false)
        });
    }

    internal Rules Rules => data["rules"]!.ToObject<Rules>()!;
    internal Fighter[] Fighters(bool player) => (player ? Allies : Enemies).Select(u => OpeningReader.Unit(u,
        player && (long)u["hp"]! > 0 && u["cell"] == null ? -1 : null) with
    {
        CritChance = (double)u["stats"]!["CST_CRITICALCHANCE"]!,
        CritDamage = (double?)u["stats"]!["CST_CRITICALDAMAGERATE"] ?? 0,
        Spawned = !player && (bool?)u["spawned"] == true,
        OnDestroyed = !player && Destructible(u) ? Destruction(u) : null
    }).ToArray();

    internal Move Push(int id) => OpeningReader.Command(Allies.Single(u => (int)u["id"]! == id), -1);

    internal IEnumerable<(int Character, int Cost, int Missing, Coverage Result)> Coverage()
    {
        var actors = Fighters(true);
        var enemies = Fighters(false);
        var pushes = actors.Select(u => Push(u.Id)).ToArray();
        foreach (var u in Allies)
        {
            if (!u["rules"]!["effects"]!.Any(e => (string?)e["ClassType"] == "DotDamage" &&
                (int)e["BuffTurn"]! == 0 && (int)e["BuffApplyType"]! == 0)) continue;
            var skill = u["skill"]!;
            if ((int)skill["MainTargetType"]! != 0 || (int)skill["TargetType"]! is not (0 or 1))
                throw new NotSupportedException("未支持的选敌规则");
            int cost = (int)skill["SpReqCount"]!;
            var area = new AttackArea((int)u["id"]!, (int)skill["TargetType"]! == 1,
                (int)skill["AttackRange"]!, (int)skill["AttackRangeCount"]!);
            yield return ((int)u["character"]!, cost, Math.Max(0, cost - (int)Blue["sp"]!),
                FormationSearch.MaxCoverage(Rules, actors, enemies, pushes, area));
        }
    }

    private Summon[] Pets(List<Summon>? present = null)
    {
        var pets = new List<Summon>();
        int next = Allies.Concat(Enemies).Max(u => (int)u["id"]!);
        foreach (var owner in Allies)
        foreach (var effect in owner["rules"]!["effects"]!.Where(e => (string?)e["ClassType"] == "Summon"))
        {
            if (effect["summon"] is not JObject template || (int)template["character"]! != (double)effect["BuffValue"]! ||
                (int)effect["SubType"]! != 0 || (int)effect["OwnerType"]! != 0 || (double)effect["MagicValue"]! != 1 ||
                (int)effect["AddBuffId"]! != 0 || (int)effect["ConditionAddBuffId"]! != 0)
                throw new NotSupportedException("需要按空格顺序召唤单体并继承面板的静态配置");
            int character = (int)template["character"]!;
            if (pets.Any(p => p.Character == character))
                throw new NotSupportedException($"无法区分同一角色的重复召唤物 {character}");
            var matching = Allies.Where(u => (bool?)u["pet"] == true && (int)u["character"]! == character).ToArray();
            var current = matching.FirstOrDefault();
            int id = current == null ? ++next : (int)current["id"]!;
            var rules = template["rules"]!;
            var skill = Ability(template, true, id);
            if (!skill.SelfDestruct && !(skill.Team.Length > 0 && skill.Team.All(m => m.Kind == ModifierKind.Stat)))
                throw new NotSupportedException("召唤物仅支持自爆或范围属性强化");
            if (matching.Any(u => (int?)u["costume"] != skill.Costume))
                throw new NotSupportedException($"场上召唤物 {character} 的服装与配置不符");
            var pet = new Summon((int)owner["id"]!, character, (int)rules["element"]!, skill, OpeningReader.Push(id, rules));
            pets.Add(pet);
            foreach (var unit in matching) present?.Add(pet.ForActor((int)unit["id"]!));
        }
        if (Allies.Any(u => (bool?)u["pet"] == true && !pets.Any(p => p.Character == (int)u["character"]!)))
            throw new NotSupportedException("缺少场上召唤物的召唤来源");
        return pets.ToArray();
    }

    internal Encounter Encounter(int firstTurn = 1, IReadOnlyDictionary<(int Actor, int Costume), int>? history = null,
        IReadOnlyList<Buff>? active = null)
    {
        if (firstTurn < 1 || firstTurn % 2 == 0 || firstTurn > 1 && history == null)
            throw new ArgumentException("需要我方准备回合和双方技能记录");
        history ??= new Dictionary<(int, int), int>();
        var enemies = Enemies.Where(u => !Destructible(u)).ToArray();
        if (enemies.Any(u => (int)u["burst"]! != 0))
            throw new NotSupportedException("敌方有爆发");
        var enemySkills = enemies.Select(u => Ability(u, false) with { InitialAction = (int)u["action"]! }).ToArray();
        if (enemySkills.SelectMany(s => s.Alternatives.Append(s)).Any(s => s.Spawns.Length != 0) &&
            (Rules.DamageRate is not >= 0 || Rules.HealthRate is not > 0))
            throw new NotSupportedException("缺少敌方召唤所需的编队攻击或生命倍率，需重新采样");
        if (enemySkills.SelectMany(s => s.Reservations).Any(r => !(r.SkillUseRate >= 0 && r.SkillUseRate <= 1)))
            throw new NotSupportedException("敌方技能使用率超出范围");
        if (enemySkills.Any(s => s.Reservations.Length == 0))
            throw new NotSupportedException("缺少敌方服装预约顺序，需重新采样");
        var present = new List<Summon>();
        var pets = Pets(present);
        var owners = Allies.Where(u => (bool?)u["pet"] != true).ToArray();
        var fighters = Fighters(true);
        bool Summoned(Fighter u) => present.Any(p => p.Skill.Actor == u.Id);
        var skills = owners.Select(u => Ability(u, true)).ToArray();
        if (firstTurn > 1 && skills.Any(s => s.Basic == null))
            throw new NotSupportedException("后续回合缺少可用的普攻配置");
        if (data["rules"]!["maxDefense"] == null) throw new NotSupportedException("需要采集防御上限");
        var battle = new Encounter(Rules, (double)data["rules"]!["maxDefense"]!, fighters.Where(u => !Summoned(u)).ToArray(), Fighters(false),
            (int)Blue["sp"]!, (int)Red["sp"]!, owners.Select(u => OpeningReader.Push((int)u["id"]!, u["rules"]!)).ToArray(), skills, enemySkills)
            { Pets = pets, InitialSummons = present.ToArray(), InitialPets = fighters.Where(Summoned).ToArray(), FirstTurn = firstTurn, InitialSkillTurns = history };
        if (active is { Count: > 0 }) battle = BattleSequence.Resume(battle, active);
        var board = BattleSequence.Initial(battle);
        int redSp = board.RedSp;
        for (int i = 0; i < enemies.Length; i++)
        {
            if ((long)enemies[i]["hp"]! == 0) continue;
            var next = board.Buffs.Any(b => b.Target == enemySkills[i].Actor && b.Silence) ? null :
                BattleSequence.Reserve(enemySkills[i], redSp, history, firstTurn, enemySkills[i].InitialAction);
            if ((int)enemies[i]["action"]! != (next?.Costume ?? 0) || next == null && enemySkills[i].Basic == null)
                throw new NotSupportedException("敌方预约与 SP、冷却或技能顺序不匹配");
            redSp -= next?.SpReqCount ?? 0;
        }
        return battle;
    }

    internal object Plan(Solution solution, Board? final = null)
    {
        var roster = Allies.ToDictionary(u => (int)u["id"]!);
        var pets = final?.Summons ?? Pets();
        if (final == null && solution.Orders.SelectMany(order => order).Any(m => !roster.ContainsKey(m.Actor) && !pets.Any(p => p.Skill.Actor == m.Actor)))
            pets = BattleSequence.VerifyVictory(Encounter(), solution.Orders).Summons;
        object[] Turn(Placement[] moves) => moves.Select(m =>
        {
            if (pets.FirstOrDefault(p => p.Skill.Actor == m.Actor) is { } pet)
                return (object)new { character = pet.Character, cell = m.Cell, pet = true, actor = m.Actor,
                    costume = m.Cast ? pet.Skill.Costume : m.Normal ? 0 : -1, burst = m.Burst };
            return new { character = (int)roster[m.Actor]["character"]!, cell = m.Cell,
                costume = m.Cast ? (int)roster[m.Actor]["costume"]! : m.Normal ? 0 : -1, burst = m.Burst };
        }).ToArray();
        return new { group = (int)data["group"]!, stage = (int)data["stage"]!,
            turns = solution.Orders.Select(Turn).ToArray() };
    }

    private static Effect Value(JToken e) => new((int)e["Id"]!, (int)e["StatType"]!, (double)e["BuffValue"]!, (int)e["BuffTurn"]!)
        {
            Groups = (string?)e["ClassType"] is "DotDamage" or "HitCountReactiveBuff" ? e["groups"]?.Values<int>().ToArray() : null,
            TargetBasis = (int?)e["OwnerType"] == 1 && (string?)e["ClassType"] is "DotDamage" or "EnergyGuard" or "Heal",
            Pure = (string?)e["ClassType"] == "DotDamage" && (int?)e["SubType"] is 2 or 12
        };

    private static Effect DirectDamage(JToken e)
    {
        var effect = Value(e);
        var scaling = (int)e["SubType"]! switch
        {
            30 => DamageScaling.CasterBuffs,
            51 => DamageScaling.CasterShield,
            70 => DamageScaling.TargetDebuffs,
            80 => DamageScaling.TargetGroup,
            90 => DamageScaling.CasterGroup,
            _ => DamageScaling.None
        };
        if (scaling == DamageScaling.None) return effect;
        double value = (double)e["MagicValue"]!;
        if (scaling is DamageScaling.TargetGroup or DamageScaling.CasterGroup && (value <= 0 || value != (int)value))
            throw new NotSupportedException("伤害倍率缺少有效的状态组");
        return effect with { Scaling = scaling, ScalingValue = value };
    }

    private static Modifier Mod(JToken e, bool auraChild = false)
    {
        var effect = Value(e);
        int sub = (int)e["SubType"]!;
        var kind = (string)e["ClassType"]! switch
        {
            "ChainBonusBuff" when sub is 0 or 1 && effect.Duration > 0 && (int)e["AddBuffId"]! == 0 &&
                (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.ChainBonus,
            "ChainBuff" when sub is 0 or 1 && effect.Duration > 0 && (int)e["AddBuffId"]! == 0 &&
                (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.Chain,
            "BuffGroupCancel" when sub == 6 && effect.Duration == 0 && (int)e["ConditionAddBuffId"]! == 0 &&
                (int)e["OwnerType"]! == 0 && (int)e["AddBuffId"]! > 0 && (int)e["BuffApplyType"]! == 3 => ModifierKind.Dispel,
            "BuffGroupCancel" when sub is 0 or 1 or 2 or 3 && effect.Duration == 0 &&
                (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 &&
                (int)e["OwnerType"]! == 0 && (sub != 0 || effect.Rate > 0) => ModifierKind.Dispel,
            "StatBuff" when (sub == 0 && (effect.Stat is >= 3 and <= 10 or 12 or 14 || auraChild && effect.Stat == 11) || sub == 10 && effect.Stat == 3) &&
                (int)e["ConditionAddBuffId"]! == 0 && (int)e["AddBuffId"]! == 0 => ModifierKind.Stat,
            "SpReduction" when sub is 0 or 10 => ModifierKind.SpReduction,
            "SkillPointBuff" when sub == 0 && effect.Duration > 0 && effect.Rate > 0 && effect.Rate == (int)effect.Rate &&
                (int)e["OwnerType"]! == 0 && (int)e["BuffCountType"]! == 0 && (double)e["MagicValue"]! == 0 &&
                (int)e["ConditionAddBuffId"]! == 0 && (int)e["AddBuffId"]! == 0 => ModifierKind.SpRegen,
            "Aura" when sub == 0 && effect.Duration > 0 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.Aura,
            "Barrier" when sub is 0 or 1 or 2 && (auraChild ? effect.Duration == 0 : effect.Duration > 0) && (int)e["AddBuffId"]! == 0 &&
                (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.Barrier,
            "Dodge" when sub is 0 or 1 && effect.Duration > 0 && effect.Rate > 0 &&
                (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.Dodge,
            "Heal" when sub == 0 && effect.Stat is >= 1 and <= 4 && effect.Duration >= 0 &&
                (int)e["OwnerType"]! is 0 or 1 && (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.Heal,
            "BuffParent" when sub is 7 or 8 or 10 && effect.Duration > 0 && (int)e["AddBuffId"]! == 0 &&
                (int)e["ConditionAddBuffId"]! == 0 => sub == 10 ? ModifierKind.Immortal : ModifierKind.Immunity,
            "BloodBlessing" when sub == 0 && effect.Stat is >= 3 and <= 10 && effect.Duration > 0 && (int)e["AddBuffId"]! == 0 &&
                (int)e["ConditionAddBuffId"]! == 0 && (double)e["MagicValue"]! is > 0 and < 1 => ModifierKind.Stat,
            "Pressure" when sub == 0 && effect.Stat == 0 && effect.Duration > 0 && effect.Rate >= 0 &&
                (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.Pressure,
            "CoolTimeChange" when sub is 10 or 11 && effect.Duration == 0 && effect.Rate < 0 &&
                effect.Rate == (int)effect.Rate && (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 =>
                ModifierKind.Cooldown,
            "WoundedAddBuff" when sub is 0 or 10 && effect.Duration > 0 && (int)e["ConditionAddBuffId"]! == 0 =>
                ModifierKind.Wounded,
            "EnergyGuard" when sub is 0 or 1 && effect.Stat is >= 1 and <= 4 && effect.Rate > 0 &&
                (auraChild ? sub == 1 && effect.Duration == 0 && (double)e["MagicValue"]! > 0 : effect.Duration > 0) &&
                (int)e["OwnerType"]! is 0 or 1 && (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.Shield,
            "BuffTurnChange" when sub is 1 or 2 or 3 && effect.Duration == 0 && effect.Rate > 0 &&
                effect.Rate == (int)effect.Rate && (int)e["BuffCountType"]! == 0 && (int)e["OwnerType"]! == 0 &&
                (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.ExtendDuration,
            "EnhancedDamage" when (sub is 0 or 3 or 4 or 11 or 12 || sub == 6 &&
                (double)e["MagicValue"]! > 0 && (double)e["MagicValue"]! == (int)e["MagicValue"]!) && effect.Duration > 0 &&
                (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.DamageBoost,
            "EnhancedDamage" when sub == 14 => ModifierKind.NormalBoost,
            "EnhancedDamage" when sub == 16 => ModifierKind.DotBoost,
            "Revival" when sub == 0 && effect.Rate > 0 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.Revival,
            "DotDamage" when sub is 0 or 1 => ModifierKind.Dot,
            "Transformation" when sub == 0 && effect.Duration > 0 && effect.Rate > 0 && effect.Rate == (int)effect.Rate &&
                (int)e["OwnerType"]! == 0 && (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 =>
                ModifierKind.Transformation,
            "Immune" when sub == 1 && effect.Duration > 0 && (int)e["ConditionAddBuffId"]! == 0 &&
                (int)e["AddBuffId"]! == 0 && (double)e["MagicValue"]! == 0 => ModifierKind.StatusImmunity,
            "HitCountReactiveBuff" when sub == 0 && effect.Duration > 0 && effect.Stat is 3 or 4 &&
                effect.Rate > 0 && (int)e["OwnerType"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 &&
                (int)e["AddBuffId"]! == 0 => ModifierKind.ReactiveDamage,
            "ChainKeeperBuff" when sub == 0 && effect.Duration > 0 && effect.Rate > 0 && effect.Rate == (int)effect.Rate &&
                (int)e["ConditionAddBuffId"]! == 0 && (int)e["AddBuffId"]! == 0 => ModifierKind.ChainKeeper,
            "ChainAddBuff" when sub == 0 && effect.Duration > 0 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.ChainAdd,
            "Vulnerable" when sub is >= 0 and <= 8 || sub == 9 && (double)e["MagicValue"]! > 0 => ModifierKind.Vulnerable,
            "BuffParent" when sub == 2 && effect.Rate == 0 => ModifierKind.Taunt,
            "BuffParent" when sub == 3 && effect.Duration > 0 && (int)e["AddBuffId"]! == 0 &&
                ((int)e["ConditionAddBuffId"]! == 0 || EmptySecondary(e)) => ModifierKind.Focus,
            "BuffParent" when sub == 6 && effect.Duration > 0 && (int)e["AddBuffId"]! == 0 &&
                (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.AvoidTarget,
            "BuffParent" when sub == 9 && effect.Duration > 0 && (int)e["AddBuffId"]! == 0 &&
                (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.DodgeIgnore,
            "BuffParent" when sub == 4 && effect.Rate == 0 && effect.Duration > 0 &&
                (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.Silence,
            _ => throw new NotSupportedException($"未支持状态 {e["ClassType"]} 子类 {sub}")
        };
        if (e["groups"] is not JArray groups || e["BuffCountType"] == null || e["OverLapCount"] == null ||
            e["OverLapMax"] == null || e["OverLapRedeucePerTurn"] == null)
            throw new NotSupportedException($"效果 {effect.Id} 缺少分组或计数配置，需重新采样");
        int count = (int)e["BuffCountType"]!;
        if ((auraChild ? count != 3 : count is not (0 or 1 or 4 or 5)) || count == 4 && (kind != ModifierKind.Dodge || sub != 1) ||
            count == 5 && kind != ModifierKind.NormalBoost ||
            (int)e["OverLapRedeucePerTurn"]! != 0)
            throw new NotSupportedException($"效果 {effect.Id} 的计数方式尚未支持");
        var modifier = new Modifier(effect, kind, sub, groups.Values<int>().ToArray(), count,
            (int)e["OverLapCount"]!, (int)e["OverLapMax"]!,
            kind == ModifierKind.Revival && (int)e["AddBuffId"]! > 0 ? Mod(e["revival"] ?? throw new NotSupportedException("缺少复活附加效果")) : null)
        {
            MagicRate = (double)e["MagicValue"]!,
            HealthCost = (string?)e["ClassType"] == "BloodBlessing" ? (double)e["MagicValue"]! : 0,
            BuffType = (int?)e["BuffType"], Maker = (int?)e["BuffMakerType"],
            ExcludedGroup = kind == ModifierKind.Dispel ? (int)e["MagicValue"]! : 0
        };
        return kind == ModifierKind.Wounded ? Wounded(e, modifier) : modifier;
    }

    private static Modifier Wounded(JToken e, Modifier parent)
    {
        double target = (double)e["MagicValue"]!;
        if (parent.SubType == 10)
        {
            if (target == 0 && parent.Effect.Rate > 0 && (int)e["AddBuffId"]! == 0) return parent;
            throw new NotSupportedException("未支持的受伤比例反击目标");
        }
        if (parent.Effect.Rate > 0 && target is 0 or 3 && (int)e["AddBuffId"]! == 0 &&
            parent.Effect.Stat is 1 or 3 or 4 && (int)e["OwnerType"]! is 0 or 1)
            return parent with { WoundedTarget = (int)target, UseAttackerStat = (int)e["OwnerType"]! == 1 };
        if (parent.Effect.Rate != 0 || target is not (0 or 1 or 2))
            throw new NotSupportedException("未支持的反击倍率或目标");
        if (e["wounded"] is not JObject child || (int)child["Id"]! != (int)e["AddBuffId"]! ||
            (int)child["AddBuffId"]! != 0 || (int)child["ConditionAddBuffId"]! != 0 ||
            (int)child["BuffApplyType"]! != (target == 1 ? 2 : (int)target / 2))
            throw new NotSupportedException($"未支持受击附加效果 {e["AddBuffId"]}");
        if (target == 1 && (int)child["OwnerType"]! == 0 && (int)child["BuffTurn"]! == 0 &&
            ((string?)child["ClassType"] == "Heal" && (int)child["SubType"]! == 0 &&
                (int)child["StatType"]! is >= 1 and <= 4 && (double)child["BuffValue"]! > 0 ||
             (string?)child["ClassType"] == "CoolTimeChange" && (int)child["SubType"]! == 10))
            return parent with { WoundedTarget = 1, OnHit = Mod(child) };
        if ((int)child["SubType"]! != 0)
            throw new NotSupportedException($"未支持受击附加效果 {e["AddBuffId"]}");
        if (target == 1 && (string?)child["ClassType"] == "SkillPointBuff" && (int)child["BuffTurn"]! == 0 &&
            (double)child["BuffValue"]! > 0 && (double)child["BuffValue"]! == (int)child["BuffValue"]!)
            return parent with { SpOnHit = (int)child["BuffValue"]! };
        if ((string?)child["ClassType"] is "StatBuff" or "Vulnerable" or "Barrier" or "EnergyGuard" or "EnhancedDamage" &&
            (int)child["BuffTurn"]! > 0)
            return parent with { WoundedTarget = (int)target, OnHit = Mod(child) };
        throw new NotSupportedException($"未支持受击附加效果 {e["AddBuffId"]}");
    }

    private static Skill? Basic(int id, JToken rules)
    {
        if ((int?)rules["range"] is not (0 or 6) || (int?)rules["rangeCount"] != 1 || (int?)rules["targetType"] is not (0 or 1))
            return null;
        bool magic = (int)rules["attackType"]! == 1;
        return new Skill(id, 0, 0, magic, (int)rules["targetType"]! == 1, (int)rules["range"]!, 1, 1,
            new Effect(0, magic ? 4 : 3, 1), null, 0, [], [], [], [], 0, 0, 0, [])
            { SpGain = (int)rules["spGain"]! };
    }

    // 首轮击杀不执行敌方预约。不能解析的服装只允许已识别的普攻和击退。
    internal Encounter OpeningOnly(List<string> warnings, HashSet<int>? cooling = null)
    {
        var skills = new List<Skill>();
        var pushes = new List<Move>();
        foreach (var u in Allies)
        {
            int id = (int)u["id"]!;
            var rules = u["rules"]!;
            var basic = Basic(id, rules) ?? throw new NotSupportedException($"角色 {u["character"]} 的普攻范围未支持");
            try { pushes.Add(OpeningReader.Push(id, rules)); }
            catch (NotSupportedException e) { warnings.Add($"角色 {u["character"]} 禁用击退 · {e.Message}"); }
            try
            {
                if (cooling?.Contains(id) == true) throw new NotSupportedException("技能冷却中");
                if (u["skill"] == null || rules["effects"]!.Any(e => (string?)e["ClassType"] == "Summon"))
                    throw new NotSupportedException("缺少可用的首轮技能");
                var skill = Ability(u, true);
                skills.Add(skill);
            }
            catch (NotSupportedException e)
            {
                warnings.Add($"服装 {u["costume"]} 禁用 · {e.Message}");
                skills.Add(basic with { Basic = basic });
            }
        }
        var fighters = Fighters(true);
        var enemies = Fighters(false);
        return new Encounter(Rules, (double)data["rules"]!["maxDefense"]!, fighters, enemies,
            (int)Blue["sp"]!, (int)Red["sp"]!, pushes.ToArray(), skills.ToArray(), []);
    }

    private static Skill Destruction(JToken unit)
    {
        var skill = Ability(unit, false);
        if ((double)unit["stats"]!["CST_CRITICALCHANCE"]! != 0 || !ValidDestruction(skill))
            throw new NotSupportedException($"未支持可破坏物 {unit["character"]} 的退场效果");
        return skill;
    }

    internal static bool ValidDestruction(Skill skill) =>
        skill.Repeats == 1 && skill.Self.Length == 0 && !skill.SelfDestruct && !skill.AlternateDeath && skill.Knockback == null &&
        (skill.Damage != null && skill.Alternate == null && skill.VampireHealRate == null && skill.Team.Length == 0 &&
            skill.Hostile.Length == 0 || skill.Damage == null && (skill.Team is [{ Kind: ModifierKind.Heal, Effect.Duration: 0 }] ||
            skill.Hostile is [{ Kind: ModifierKind.Silence or ModifierKind.DodgeIgnore }]));

    // 诊断允许遍历剩余效果，含阻塞的结果不参与推演。
    internal static Skill Inspect(JObject unit, bool player, bool firstOnly, Action<int, string> report)
    {
        var rules = unit["rules"]!;
        if (player)
        {
            bool summon = rules["effects"]!.Any(e => (string?)e["ClassType"] == "Summon");
            if (firstOnly)
            {
                if (Basic(1, rules) == null) report(0, "普攻范围未支持");
                if (summon)
                    report(0, "首轮不启用召唤");
            }
            else
            {
                try { OpeningReader.Push(1, rules); }
                catch (NotSupportedException error) { report(0, error.Message); }
                if (summon)
                {
                    var scenario = new Scenario(new JObject
                    {
                        ["blue"] = new JObject { ["units"] = new JArray(unit) },
                        ["red"] = new JObject { ["units"] = new JArray() }
                    });
                    try { scenario.Pets(); }
                    catch (NotSupportedException error) { report(0, error.Message); }
                }
            }
        }
        return Ability(unit, player, report: report);
    }

    private static EnemySpawn EnemyTemplate(JToken effect)
    {
        if (effect["summon"] is not JObject template || template["stats"] is not JObject stats ||
            template["rules"] is not JObject rules || template["skill"] is not JObject skill ||
            (int?)template["character"] != (double)effect["BuffValue"]! ||
            (double?)effect["MagicValue"] is not > 0 || (double)effect["MagicValue"]! != (int)effect["MagicValue"]! ||
            (double?)skill["SkillUseRate"] is not (>= 0 and <= 1))
            throw new NotSupportedException("缺少敌方召唤物面板、数量或技能使用率，需重新采样");
        double Stat(string key) => (double?)stats[key] ?? throw new NotSupportedException($"缺少召唤物属性 {key}");
        long hp = (long)Stat("HealthValue");
        if (hp <= 0) throw new NotSupportedException("召唤物基础生命无效");
        var unit = new Fighter(0, -1, hp, hp, 0, (int)rules["element"]!, Stat("PhysicalPowerValue"),
            Stat("MagicPowerValue"), Stat("PhysicalDefenseValue"), Stat("MagicDefenseValue"),
            Stat("ElementPowerValue"), Stat("ElementDefenseValue"))
        {
            Spawned = true, CritChance = Stat("CriticalChanceValue"), CritDamage = Stat("CriticalDamageRateValue")
        };
        var action = Ability(template, false, petId: 0);
        if (action.Basic == null) throw new NotSupportedException("敌方召唤物普攻范围未支持");
        var reservation = new Reservation(action.Costume, action.Cost, action.Cooldown)
            { SkillUseRate = (double)skill["SkillUseRate"]! };
        return new EnemySpawn((int)template["character"]!, (int)effect["MagicValue"]!, unit,
            action with { Reservations = [reservation] });
    }

    private static bool EmptySecondary(JToken e) =>
        e["condition"] is JObject rule && (int?)rule["SubTarget"] == 1 &&
        rule.Properties().All(p => p.Name is "Id" or "SubTarget" ||
            (p.Value is JArray a ? a.Count == 0 : (int)p.Value == 0)) &&
        e["alternate"] is JObject child && (int?)child["Id"] == (int?)e["ConditionAddBuffId"] &&
        (string?)child["ClassType"] == "BuffParent" && (int?)child["SubType"] == 5 &&
        (int?)child["BuffTurn"] == 0 && (int?)child["AddBuffId"] == 0 && (int?)child["ConditionAddBuffId"] == 0;

    private static Modifier Conditional(JToken effect)
    {
        if (effect["condition"] is not JObject rule || effect["alternate"] is not JObject child ||
            (int?)child["Id"] != (int)effect["ConditionAddBuffId"]! ||
            (int?)child["BuffApplyType"] != (int)effect["BuffApplyType"]! ||
            (int?)child["ConditionAddBuffId"] != 0 || (int?)child["AddBuffId"] != 0 ||
            (int?)rule["LogicalType"] != 0 && !((int?)rule["LogicalType"] == 1 && (int?)rule["BuffId"] > 0) ||
            rule.Properties().Any(p =>
                p.Name is not ("Id" or "LogicalType" or "BuffGroup" or "MainTarget" or "BuffId" or "BuffOverLapCount" or
                    "BuffMore" or "ChainMore" or "DebuffMore") &&
                    (p.Value is JArray a ? a.Count > 0 : (int)p.Value != 0)))
            throw new NotSupportedException("未支持的状态替换条件");
        int[] groups = rule["BuffGroup"]?.Values<int>().ToArray() ?? [];
        bool main = (int?)rule["MainTarget"] == 1;
        int chain = (int?)rule["ChainMore"] ?? 0, debuffs = (int?)rule["DebuffMore"] ?? 0;
        if (chain != 0 || debuffs != 0)
        {
            if (!(chain >= 2 && debuffs == 0 || debuffs >= 2 && chain == 0) || main || groups.Length != 0 ||
                (int?)rule["BuffMore"] > 0 || (int?)rule["BuffId"] > 0 || (int?)rule["BuffOverLapCount"] > 0 ||
                (int)effect["BuffApplyType"]! != 0 || (string?)child["ClassType"] != "Vulnerable")
                throw new NotSupportedException("未支持的易伤触发条件");
            return Mod(child) with { ChainMinimum = chain, DebuffMinimum = debuffs };
        }
        if ((int?)rule["BuffMore"] is int minimum && minimum != 0)
        {
            if (minimum < 2 || main || groups.Length != 0 || (int?)rule["BuffId"] > 0 || (int?)rule["BuffOverLapCount"] > 0 ||
                (int)effect["BuffApplyType"]! != 2 || (string?)effect["ClassType"] != "BuffParent" ||
                (string?)child["ClassType"] is not ("StatBuff" or "BuffTurnChange"))
                throw new NotSupportedException("未支持的增益数量条件");
            return Mod(child) with { BuffMinimum = minimum };
        }
        int requiredEffect = (int?)rule["BuffId"] ?? 0, stacks = (int?)rule["BuffOverLapCount"] ?? 0;
        if (requiredEffect != 0 || stacks != 0)
        {
            var reward = Mod(child);
            if (requiredEffect <= 0 || stacks <= 0 || main || groups.Length > 0 ||
                (int)effect["BuffApplyType"]! != 2 || reward.Kind is not (ModifierKind.Immortal or ModifierKind.ChainBonus))
                throw new NotSupportedException("未支持的状态层数条件");
            return reward with { RequiredEffect = requiredEffect, RequiredStacks = stacks };
        }
        if (main == (groups.Length > 0) || main && (int)effect["BuffApplyType"]! != 0)
            throw new NotSupportedException("未支持的状态目标条件");
        var mod = Mod(child);
        bool supported = (int)effect["BuffApplyType"]! == 2
            ? mod.Kind is ModifierKind.Stat or ModifierKind.Vulnerable or ModifierKind.Chain or ModifierKind.ChainBonus or
                ModifierKind.DamageBoost or ModifierKind.Revival || mod is { Kind: ModifierKind.Cooldown, SubType: 11 }
            : mod.Kind is ModifierKind.Focus or ModifierKind.Silence or ModifierKind.Dispel or ModifierKind.Immunity ||
                mod.Kind == ModifierKind.Vulnerable;
        if (!supported) throw new NotSupportedException($"未支持的条件状态 {mod.Kind}");
        return mod with { WhenGroups = groups, MainTarget = main ? true : null };
    }

    private static Modifier FriendlyStat(JToken effect)
    {
        if (effect["condition"] is not JObject rule || (int?)rule["LogicalType"] != 0 ||
            effect["alternate"] is not JObject child || (int?)child["Id"] != (int)effect["ConditionAddBuffId"]! ||
            (int?)child["BuffApplyType"] != (int)effect["BuffApplyType"]! || (string?)child["ClassType"] != "StatBuff" ||
            (int?)child["BuffTurn"] is not > 0 || (int?)child["SubType"] != 0 ||
            rule.Properties().Any(p => p.Name is not ("Id" or "Element" or "AttackType" or "BuffGroup") &&
                (p.Value is JArray a ? a.Count > 0 : (int)p.Value != 0)))
            throw new NotSupportedException("未支持的我方属性替换条件");
        int[] types = rule["AttackType"]?.Values<int>().ToArray() ?? [];
        int[] elements = rule["Element"]?.Values<int>().ToArray() ?? [];
        int[] groups = rule["BuffGroup"]?.Values<int>().ToArray() ?? [];
        if (types.Length + elements.Length + groups.Length != 1 || types.Any(t => t is not (0 or 1)))
            throw new NotSupportedException("未支持的我方属性替换条件");
        var original = (JObject)effect.DeepClone();
        original["ConditionAddBuffId"] = 0;
        return Mod(original) with { Replacement = Mod(child) with
        {
            TargetMagic = types.Length == 0 ? null : types[0] == 1,
            TargetElement = elements.Length == 0 ? null : elements[0], WhenGroups = groups
        } };
    }

    private static Skill Ability(JToken u, bool player, int? petId = null, bool includeBursts = true,
        Action<int, string>? report = null)
    {
        var skill = u["skill"]!;
        var rules = u["rules"]!;
        int id = petId ?? (int)u["id"]!, range = (int)skill["AttackRange"]!, multiple = 0;
        int[] groups = [], targetAttackTypes = [], targetElements = [];
        int chainMinimum = 0, chainMaximum = 0, debuffMinimum = 0;
        var self = new List<Modifier>();
        var team = new List<Modifier>();
        var hostile = new List<Modifier>();
        var spawns = new List<EnemySpawn>();
        Effect? damage = null, alternate = null;
        Displacement? knockback = null;
        double ratePerTarget = 0, alternateRatePerTarget = 0, ratePerSp = 0, ratePerRemainingSp = 0;
        double? vampireHealRate = null;
        GroupTrigger? trigger = null;
        int cooldownChange = 0, targetCooldownChange = 0;
        int gain = 0, drain = 0, targetSp = 0, gainOnce = 0;
        bool instantDeath = false, alternateDeath = false, alternateTrue = false;
        bool? mainTarget = null;
        bool trueDamage = false, summon = false, selfDestruct = false;
        void Unsupported(string reason)
        {
            if (report == null) throw new NotSupportedException(reason);
            report(0, reason);
        }
        if ((int)skill["MainTargetType"]! != 0 || (int)skill["TargetType"]! is not (0 or 1))
            Unsupported("未支持的主目标规则");
        foreach (var e in rules["effects"]!)
        {
            try { Apply(e); }
            catch (NotSupportedException error) when (report != null) { report((int)e["Id"]!, error.Message); }
        }
        void Apply(JToken e)
        {
            var value = Value(e);
            int apply = (int)e["BuffApplyType"]!;
            switch ((string)e["ClassType"]!)
            {
                case "Transformation" when player && apply == 2 && damage != null:
                    self.Add(Mod(e));
                    break;
                // 部分技能还在主效果列表中引用了光环子效果。它仅随父光环生成一次。
                case "StatBuff" when player && apply == 1 && (int)e["BuffCountType"]! == 3 &&
                    self.Any(m => m.Aura?.Child.Effect.Id == value.Id):
                    break;
                case "SkillPointBuff" when apply == 2 && (int)e["SubType"]! is 0 or 1 &&
                    (int)e["ConditionAddBuffId"]! == 0 && (int)e["AddBuffId"]! == 0 && (double)e["MagicValue"]! == 0 &&
                    value.Duration == 0 && (value.Rate > 0 || player && damage != null && (int)e["SubType"]! == 0 && value.Rate < 0) &&
                    value.Rate == (int)value.Rate:
                    gainOnce += (int)value.Rate;
                    break;
                // 子类 0 仅使用 BuffValue。即使填了 MagicValue 也不会扣除对方 SP。
                case "SkillPointBuff" when apply == 0 && (int)e["SubType"]! == 0 && damage != null &&
                    value.Duration == 0 && value.Rate == 0 && (int)e["ConditionAddBuffId"]! == 0 && (int)e["AddBuffId"]! == 0:
                    break;
                case "SkillPointBuff" when !player && apply == 0 && (int)e["SubType"]! == 0 &&
                    value.Duration == 0 && value.Rate > 0 && value.Rate == (int)value.Rate && !instantDeath &&
                    (int)e["ConditionAddBuffId"]! == 0 && (int)e["AddBuffId"]! == 0 && (double)e["MagicValue"]! == 0:
                    targetSp = (int)value.Rate;
                    break;
                case "InstantDeath" when !player && apply == 0 && (int)e["SubType"]! == 1 &&
                    value.Duration == 0 && (int)e["ConditionAddBuffId"]! == 0 && (int)e["AddBuffId"]! == 0:
                    instantDeath = true;
                    break;
                case "Summon" when !player && petId == null && apply == 2 && range == 0 &&
                    (int)e["SubType"]! == 0 && (int)e["OwnerType"]! == 1 && value.Duration == 0 &&
                    (int)e["ConditionAddBuffId"]! == 0 && (int)e["AddBuffId"]! == 0:
                    spawns.Add(EnemyTemplate(e));
                    break;
                case "Summon" when player && petId == null && apply == 2 && range == 0:
                    summon = true;
                    break;
                case "KnockBack" when damage == null && apply == 0 && (int)e["SubType"]! is >= 1 and <= 8 &&
                    (int)e["OwnerType"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 && value.Duration > 0 &&
                    ((int)e["AddBuffId"]! == 0 || e["collision"] is { } child && (string?)child["ClassType"] == "BuffParent" &&
                        (int)child["SubType"]! == 5 && (int)child["BuffTurn"]! == 0):
                    knockback = new Displacement((int)e["SubType"]!, value.Duration, (double)e["MagicValue"]!);
                    damage = value with { Duration = 0 };
                    break;
                case "SelfDestruction" when apply == 0 && (int)e["SubType"]! == 0 &&
                    (int)e["AddBuffId"]! == 0 && (double)e["MagicValue"]! == 0 &&
                    value.Duration == 0 && damage == null && (int)e["ConditionAddBuffId"]! == 0:
                    selfDestruct = true;
                    damage = value with { Id = 0 };
                    break;
                case "StatBuff" or "EnhancedDamage" when player && (apply == 2 || apply == 3 && range is 4 or 12 or 21) &&
                    (int)e["SubType"]! == 0 && value.Duration > 0 && (int)e["ConditionAddBuffId"]! > 0:
                    (apply == 2 ? self : team).Add(FriendlyStat(e) with { AroundOwner = apply == 3 });
                    break;
                case "SkillPointBuff" when player && apply == 2 && value.Duration > 0:
                    self.Add(Mod(e));
                    break;
                case "StatBuff" when apply == 0 && (int)e["SubType"]! == 0 && value.Duration > 0 &&
                    (int)e["ConditionAddBuffId"]! > 0 && (int)e["AddBuffId"]! == 0:
                    if (e["condition"] is not JObject rule || (int?)rule["LogicalType"] != 0 ||
                        rule["AttackType"] is not JArray { Count: 1 } types || (int)types[0] is not (0 or 1) ||
                        rule.Properties().Any(p => p.Name is not ("Id" or "AttackType") &&
                            (p.Value is JArray a ? a.Count > 0 : (int)p.Value != 0)) ||
                        e["alternate"] is not JObject stat || (int?)stat["Id"] != (int)e["ConditionAddBuffId"]! ||
                        (string?)stat["ClassType"] != "StatBuff" || (int?)stat["BuffApplyType"] != 0 ||
                        (int?)stat["SubType"] != 0 || (int?)stat["BuffTurn"] is not > 0)
                        throw new NotSupportedException("未支持的属性替换条件");
                    var primary = (JObject)e.DeepClone();
                    primary["ConditionAddBuffId"] = 0;
                    bool whenMagic = (int)types[0] == 1;
                    hostile.Add(Mod(primary) with { TargetMagic = !whenMagic, BeforeHit = damage == null });
                    hostile.Add(Mod(stat) with { TargetMagic = whenMagic, BeforeHit = damage == null });
                    break;
                case "StatBuff" when apply == 0 && (int)e["SubType"]! == 0 && value.Duration > 0:
                    hostile.Add(Mod(e) with { BeforeHit = damage == null });
                    break;
                case "Aura" when apply == 3 && (player ? range is 4 or 12 or 21 : range == 21) && (int)e["AddBuffId"]! > 0 &&
                    e["aura"] is JObject field && (int)field["Id"]! == (int)e["AddBuffId"]! &&
                    ((string?)field["ClassType"] == "Barrier" || player && (string?)field["ClassType"] is "StatBuff" or "EnergyGuard") &&
                    (int)field["BuffApplyType"]! == 1 && (int)field["BuffTurn"]! == 0:
                    self.Add(Mod(e) with { Aura = new SkillAura(range, (int)skill["AttackRangeCount"]!, Mod(field, true)) });
                    break;
                case "ChainBuff" when !player && apply == 2 && (int)e["SubType"]! == 1 && (int)e["ConditionAddBuffId"]! > 0:
                    var enhanced = Conditional(e);
                    if (enhanced.Kind != ModifierKind.DamageBoost) throw new NotSupportedException("未支持的连锁替换效果");
                    var chain = (JObject)e.DeepClone();
                    chain["ConditionAddBuffId"] = 0;
                    self.Add(Mod(chain) with { WhenGroups = enhanced.WhenGroups, UnlessGroups = true });
                    self.Add(enhanced);
                    break;
                case "Vulnerable" when (apply == 2 || apply == 1 && range == 6) &&
                    (int)e["ConditionAddBuffId"]! == 0 && (int)e["AddBuffId"]! == 0:
                    (apply == 2 ? self : team).Add(Mod(e));
                    break;
                case "SkillPointBuff" when apply == 0 && (int)e["SubType"]! == 1 && value.Duration == 0 && !instantDeath &&
                    (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0:
                    gain = (int)value.Rate;
                    drain = (int)e["MagicValue"]!;
                    break;
                // 场地附带的 BuffParent.5 只刷新表现，实际面板由场地表中的同倍率效果提供。
                case "BuffParent" when player && apply == 2 && (int)e["SubType"]! == 5 && value.Duration > 0 &&
                    (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 && value.Stat == 0 &&
                    team.Any(m => m is { Kind: ModifierKind.Stat, Maker: 5 } && m.Effect.Rate == value.Rate &&
                        m.Effect.Duration == value.Duration):
                    break;
                case "BattleAreaBuff" when player && apply == 2:
                    if (e["fields"] is not JArray { Count: > 0 } fields) throw new NotSupportedException("缺少场地配置");
                    foreach (var field in fields)
                    {
                        var mod = Mod(field["effect"]!);
                        int side = (int)field["TeamType"]!;
                        if (side == 1 && mod.Kind == ModifierKind.Stat) team.Add(mod);
                        else if (side == 2 && mod.Kind == ModifierKind.Vulnerable) hostile.Add(mod);
                        else throw new NotSupportedException($"未支持场地 {field["Id"]}");
                    }
                    break;
                case "StatBuff" or "EnergyGuard" or "Heal" or "EnhancedDamage" when player && apply == 3 &&
                    (range is 4 or 12 or 21 || petId != null && range == 5) && damage == null:
                case "ChainBuff" when player && apply == 3 && range is 4 or 12 && (int)e["SubType"]! == 0:
                case "SpReduction" when player && apply == 3 && range is 4 or 12 && (int)e["SubType"]! == 0:
                case "BuffGroupCancel" when apply == 3 && range == 21 && (int)e["SubType"]! != 6:
                case "Barrier" when !player && apply == 3 && range is 12 or 21:
                    team.Add(Mod(e) with { AroundOwner = true });
                    break;
                case "BuffGroupCancel" when player && apply == 3 && range == 21 && (int)e["SubType"]! == 6 &&
                    e["counted"] is JObject counted && (int?)counted["Id"] == (int)e["AddBuffId"]! &&
                    (int?)counted["BuffApplyType"] == 3 && (string?)counted["ClassType"] == "EnhancedDamage" &&
                    (int?)counted["SubType"] == 0 && (int?)counted["OverLapCount"] > 0 && (int?)counted["OverLapMax"] > 0:
                    team.Add(Mod(e) with { AroundOwner = true, OnHit = Mod(counted) });
                    break;
                case "EnhancedDamage" or "EnergyGuard" or "CoolTimeChange" when player && apply == 4 && range == 0 &&
                    damage == null && ((string?)e["ClassType"] != "CoolTimeChange" || (int)e["SubType"]! == 11):
                    team.Add(Mod(e) with { NextActor = true });
                    break;
                case "ChainKeeperBuff" when player && apply == 0 && damage != null:
                    hostile.Add(Mod(e));
                    break;
                case "ChainBonusBuff" or "ChainBuff" when (int)e["SubType"]! == 0 && (apply == 2 || apply == 1 && range == 6):
                case "StatBuff" when apply == 2 || (!player || range == 6) && apply == 1:
                case "BuffParent" when !player && apply == 2 && (int)e["SubType"]! is 7 or 8:
                case "BloodBlessing" when apply == 2 && (int)e["OwnerType"]! == 0:
                case "EnhancedDamage" or "EnergyGuard" or "Barrier" when apply == 2 || apply == 1 && range == 6:
                case "WoundedAddBuff" when apply == 2:
                case "Heal" when !player && apply == 1 && range == 21 && self.Any(m => m.Aura != null):
                case "Heal" when Destructible(u) && apply == 1 && value.Duration == 0:
                case "Heal" or "Revival" when apply == 2 || apply == 1 && range == 6:
                case "Dodge" when apply == 2 || apply == 1 && range == 6:
                case "SpReduction" when player && apply == 2:
                case "BuffParent" when apply == 2 && (int)e["SubType"]! is 2 or 6:
                    (apply == 2 ? self : team).Add(Mod(e));
                    break;
                case "BuffTurnChange" when player && apply == 2 && (int)e["SubType"]! == 1:
                    self.Add(Mod(e));
                    break;
                case "BuffTurnChange" when player && apply == 0 && (int)e["SubType"]! is 2 or 3 &&
                    (int)skill["RepeatCount"]! == 1:
                    hostile.Add(Mod(e) with { BeforeHit = damage == null });
                    break;
                case "Immune" when player && apply == 2:
                    if (e["immunity"] is not JObject immunity || (int?)immunity["Id"] != value.Rate ||
                        immunity["BuffClassType"] is not JArray { Count: 1 } classes || (string?)classes[0] != "Heal" ||
                        immunity["BuffSubType"] is not JArray { Count: 1 } subs || (int?)subs[0] != 0 ||
                        immunity["BuffGroupType"] is not JArray { Count: 1 } blocked || (int?)blocked[0] is not > 0)
                        throw new NotSupportedException($"缺少或未支持免疫组 {value.Rate}");
                    self.Add(Mod(e) with { ExcludedGroup = (int)blocked[0] });
                    break;
                case "HitCountReactiveBuff" when player && apply == 0 && damage != null:
                    hostile.Add(Mod(e));
                    break;
                case "ChainAddBuff" when player && apply == 2 && e["counted"] is JObject bonus &&
                    (int?)bonus["Id"] == (int)e["AddBuffId"]! && (int?)bonus["BuffApplyType"] == 2 &&
                    (string?)bonus["ClassType"] == "StatBuff" && (int?)bonus["OverLapCount"] > 0 &&
                    (int?)bonus["OverLapMax"] > 0 && (int?)bonus["BuffTurn"] > 0:
                    self.Add(Mod(e) with { OnHit = Mod(bonus) });
                    break;
                case "BuffParent" when (!player || apply == 0 && ((int?)e["condition"]?["MainTarget"] == 1 ||
                    (string?)e["alternate"]?["ClassType"] == "Vulnerable") ||
                    apply == 2 && ((int?)e["condition"]?["BuffMore"] >= 2 || (int?)e["condition"]?["BuffOverLapCount"] > 0)) &&
                    (int)e["SubType"]! == 5 && apply is 0 or 2 && value.Duration == 0 &&
                    (int)e["AddBuffId"]! == 0:
                    var conditional = Conditional(e);
                    if (apply == 0 && damage == null && conditional.Kind is not (ModifierKind.Immunity or ModifierKind.Dispel or ModifierKind.Vulnerable))
                        throw new NotSupportedException("未支持的前置条件状态");
                    (apply == 2 ? self : hostile).Add(conditional with { BeforeHit = apply == 0 && damage == null });
                    break;
                case "BuffParent" when player && (int)e["SubType"]! == 5 && value.Duration == 0 &&
                    (e["condition"]?["BuffGroup"]) is JArray required && (int)e["condition"]!["LogicalType"]! == 1 &&
                    required.Values<int>().Any(g => team.Concat(self).All(m => !m.Groups.Contains(g))):
                    break;
                case "CoolTimeChange" when apply == 2 && (int)e["SubType"]! == 0:
                    cooldownChange = (int)value.Rate;
                    break;
                case "CoolTimeChange" when apply == 0 && (int)e["SubType"]! == 10:
                    targetCooldownChange = (int)value.Rate;
                    break;
                case "Vulnerable" when apply == 0 && (int)e["AddBuffId"]! == 0 &&
                    (int)e["ConditionAddBuffId"]! > 0:
                    var replacement = Conditional(e);
                    if (replacement.ChainMinimum > 0)
                    {
                        hostile.Add(Mod(e) with { BeforeHit = damage == null, Replacement = replacement });
                        break;
                    }
                    if (replacement.MainTarget != true) throw new NotSupportedException("未支持的易伤替换条件");
                    hostile.Add(Mod(e) with { MainTarget = false });
                    hostile.Add(replacement);
                    break;
                case "BuffParent" when apply == 0 && (int)e["SubType"]! == 3 && EmptySecondary(e):
                    hostile.Add(Mod(e) with { MainTarget = true, BeforeHit = damage == null });
                    break;
                case "BuffParent" when apply == 0 && (int)e["SubType"]! is 3 or 4 or 9:
                case "SpReduction" when !player && apply == 0 && (int)e["SubType"]! == 0:
                case "DotDamage" when (damage != null || player && range == 6 && (int)skill["RepeatCount"]! > 0) &&
                    apply == 0 && value.Duration > 0 &&
                    (int)e["OwnerType"]! is 0 or 1 && value.Stat is >= 1 and <= 4 && (int)e["AddBuffId"]! == 0 &&
                    (int)e["ConditionAddBuffId"]! == 0:
                    hostile.Add(Mod(e));
                    break;
                case "BuffGroupCheckAddBuff" when damage != null && apply == 2 && trigger == null && value.Duration == 0 &&
                    (int)e["SubType"]! == 0 && value.Rate > 0 && value.Rate == (int)value.Rate &&
                    (double)e["MagicValue"]! is 0 or 1 or 2 && (int)e["ConditionAddBuffId"]! == 0 &&
                    e["counted"] is JObject counted && (int)counted["Id"]! == (int)e["AddBuffId"]! &&
                    (int)counted["BuffApplyType"]! == 2:
                    var reward = Mod(counted);
                    if (reward.Kind is not (ModifierKind.ChainBonus or ModifierKind.DamageBoost) ||
                        reward.SubType != 0 || reward.StackGain <= 0 || reward.MaxStacks <= 0)
                        throw new NotSupportedException("未支持的状态组计数效果");
                    trigger = new GroupTrigger((int)value.Rate, reward, (int)e["MagicValue"]!);
                    break;
                case "HitTargetBuffGroupCountAddBuff" when trigger == null && player && apply == 0 && (int)e["SubType"]! == 2 &&
                    e["counted"] is JObject bonus && (int)bonus["BuffApplyType"]! == 2:
                    var boost = Mod(bonus);
                    if (boost.Kind != ModifierKind.DotBoost || boost.StackGain <= 0 || boost.MaxStacks <= 0)
                        throw new NotSupportedException("未支持的命中计数效果");
                    trigger = new GroupTrigger((int)value.Rate, boost);
                    break;
                case "Vampire" when damage == null && apply == 0 && value.Duration == 0 && value.Stat == 2 &&
                    (int)e["SubType"]! == 0 && (int)e["OwnerType"]! == 1 && (int)e["AddBuffId"]! == 0 &&
                    (int)e["ConditionAddBuffId"]! == 0 && value.Rate >= 0 && (double?)e["MagicValue"] >= 0:
                    damage = value;
                    trueDamage = true;
                    vampireHealRate = (double)e["MagicValue"]!;
                    break;
                case "DotDamage" when damage == null && value.Duration == 0 &&
                    ((int)e["SubType"]! is 0 or 1 or 2 or 10 or 12 or 30 or 51 or 60 or 70 or 80 or 90 ||
                        player && (int)e["SubType"]! == 40 && (int)e["ConditionAddBuffId"]! == 0) &&
                    apply == 0 && (int)e["OwnerType"]! is 0 or 1 && value.Stat is >= 1 and <= 4 &&
                    (int)e["AddBuffId"]! == 0:
                    damage = DirectDamage(e);
                    trueDamage = (int)e["SubType"]! == 1;
                    if ((int)e["SubType"]! is 10 or 12) ratePerTarget = (double)e["MagicValue"]!;
                    if ((int)e["SubType"]! == 60) ratePerSp = (double)e["MagicValue"]!;
                    if ((int)e["SubType"]! == 40) ratePerRemainingSp = (double)e["MagicValue"]!;
                    if ((int)e["ConditionAddBuffId"]! == 0) break;
                    if (e["condition"] is not JObject condition || e["alternate"] is not JObject other ||
                        (int)other["BuffTurn"]! != 0 || (int)condition["LogicalType"]! != 0 ||
                        (int)other["AddBuffId"]! != 0 || (int)other["ConditionAddBuffId"]! != 0 ||
                        (int?)condition["MainTarget"] == 1 && (int?)condition["SubTarget"] == 1 ||
                        condition.Properties().Any(p => p.Name is not ("Id" or "BuffGroup" or "ChainMultiple" or "ChainMore" or
                            "ChainLess" or "DebuffMore" or "Element" or "AttackType") &&
                            !(p.Name is "MainTarget" or "SubTarget" && (int)p.Value == 1) &&
                            (p.Value is JArray a ? a.Count > 0 : (int)p.Value != 0)))
                        throw new NotSupportedException("未支持的条件伤害");
                    if ((string?)other["ClassType"] == "InstantDeath" && !player && (int)other["SubType"]! == 1)
                        alternateDeath = true;
                    else if ((string?)other["ClassType"] == "DotDamage" &&
                        (int)other["Id"]! == (int)e["ConditionAddBuffId"]! &&
                        (int)other["SubType"]! is 0 or 1 or 2 or 10 or 12 or 30 or 51 or 70 or 80 or 90 &&
                        (int)other["OwnerType"]! is 0 or 1 && (int)other["StatType"]! is >= 1 and <= 4 &&
                        ((int)other["BuffApplyType"]! == 0 || player && (int)other["BuffApplyType"]! == 2 &&
                            (int)other["SubType"]! == 0 && (int?)condition["ChainMore"] >= 2))
                    {
                        // 条件替换发生在选定命中对象之后，替换表上的自身标记不会重新选敌。
                        alternate = DirectDamage(other);
                        alternateTrue = (int)other["SubType"]! == 1;
                        if ((int)other["SubType"]! is 10 or 12) alternateRatePerTarget = (double)other["MagicValue"]!;
                    }
                    else throw new NotSupportedException("未支持的条件伤害");
                    mainTarget = (int?)condition["MainTarget"] == 1 ? true : (int?)condition["SubTarget"] == 1 ? false : null;
                    chainMinimum = (int?)condition["ChainMore"] ?? 0;
                    chainMaximum = (int?)condition["ChainLess"] ?? 0;
                    debuffMinimum = (int?)condition["DebuffMore"] ?? 0;
                    targetAttackTypes = condition["AttackType"]?.Values<int>().ToArray() ?? [];
                    targetElements = condition["Element"]?.Values<int>().ToArray() ?? [];
                    multiple = (int)condition["ChainMultiple"]!;
                    groups = condition["BuffGroup"]!.Values<int>().ToArray();
                    break;
                case "Vulnerable" when apply == 0 && (int)e["ConditionAddBuffId"]! == 0 && (int)e["AddBuffId"]! == 0:
                case "Pressure" when apply == 0:
                case "ChainBuff" or "ChainBonusBuff" when apply == 0 && (int)e["SubType"]! == 1:
                case "BuffGroupCancel" when apply == 0:
                    hostile.Add(Mod(e) with { BeforeHit = damage == null });
                    break;
                case "BuffGroupCancel" when !player && apply == 1 && range == 0 && damage == null:
                    team.Add(Mod(e));
                    break;
                case "BuffGroupCancel" when apply == 2 || apply == 1 && range == 6:
                    (apply == 2 ? self : team).Add(Mod(e));
                    break;
                default: throw new NotSupportedException($"角色 {id} 的效果 {e["ClassType"]} 尚未支持");
            }
        }
        bool guard = range == 0 && self.Any(m => player && m.Kind is ModifierKind.Stat or ModifierKind.SpRegen ||
            m.Kind is ModifierKind.Shield or ModifierKind.Barrier or
            ModifierKind.Wounded or ModifierKind.Dodge or ModifierKind.Revival or ModifierKind.Heal or ModifierKind.Taunt);
        bool statusAttack = !Destructible(u) && damage == null && !instantDeath && hostile.Count > 0 &&
            team.Count == 0 && (player ? hostile.All(m => m.Kind == ModifierKind.Dot) :
                hostile.All(m => m.Kind is ModifierKind.Focus or ModifierKind.Silence or ModifierKind.DodgeIgnore));
        if (damage == null && hostile.Any(m => m.Kind is ModifierKind.Pressure or ModifierKind.Immunity))
            Unsupported("未支持无直伤的目标压制或免疫");
        if (damage == null && hostile.Any(m => m.Kind == ModifierKind.Stat))
            Unsupported("未支持无直伤的目标属性变化");
        if (damage == null && hostile.Any(m => m.Kind == ModifierKind.Dispel))
            Unsupported("未支持无直伤的目标驱散");
        if (damage == null && !instantDeath && hostile.Any(m => m.Kind is ModifierKind.Chain or ModifierKind.ChainBonus))
            Unsupported("未支持无直伤的目标连锁变化");
        if (targetSp != 0 && !instantDeath ||
            instantDeath && rules["effects"]!.Count() != (targetSp == 0 && gain == 0 && drain == 0 ? 1 : 2))
            Unsupported($"角色 {id} 的即死或 SP 效果组合未支持");
        if (player && damage == null && team.Count == 0 && !summon && !guard && !statusAttack && !self.Any(m => m.Aura != null) ||
            !player && !Destructible(u) && damage == null && !instantDeath && !statusAttack &&
                !(team.Count > 0 && team.All(m => m.AroundOwner || range == 0 && m.Kind == ModifierKind.Dispel)) &&
                !(self.Any(m => m.Aura != null) && team.All(m => m.Kind == ModifierKind.Heal)) &&
                range != (team.Count == 0 ? 0 : 6))
            Unsupported($"角色 {id} 的技能范围未支持");
        bool magic = (int)rules["attackType"]! == 1;
        if (!player) range = range switch
        {
            7 => 8, 8 => 7, 9 => 10, 10 => 9, 14 => 15, 15 => 14, 17 => 18, 18 => 17, 23 => 24, 24 => 23, _ => range
        };
        return new Skill(id, (int)u["costume"]!, (int)skill["SpReqCount"]!, magic,
            (int)skill["TargetType"]! == 1, range, (int)skill["AttackRangeCount"]!, (int)skill["RepeatCount"]!,
            damage, alternate, multiple, groups, self.ToArray(), team.ToArray(), hostile.ToArray(),
            (int)skill["Cooldown"]!, cooldownChange, targetCooldownChange,
            player && includeBursts && petId == null ? Bursts(u, report).ToArray() : [])
        {
            ChainMinimum = chainMinimum, TargetAttackTypes = targetAttackTypes, TargetElements = targetElements,
            Spawns = spawns.ToArray(), Knockback = knockback, RatePerTarget = ratePerTarget, RatePerSp = ratePerSp,
            RatePerRemainingSp = ratePerRemainingSp, Trigger = trigger,
            SelfDestruct = selfDestruct, VampireHealRate = vampireHealRate,
            AlternateTrueDamage = alternateTrue, MainTarget = mainTarget, AlternateRatePerTarget = alternateRatePerTarget,
            ChainMaximum = chainMaximum, DebuffMinimum = debuffMinimum,
            InstantDeath = instantDeath, AlternateDeath = alternateDeath, TargetSpGain = targetSp, StatusAttack = statusAttack,
            TrueDamage = trueDamage, Basic = Basic(id, rules), SpGain = gainOnce, GainPerHit = gain, DrainPerHit = drain,
            Alternatives = Alternates(id, rules).ToArray(),
            Reservations = rules["reservations"]?.ToObject<Reservation[]>() ?? []
        };
    }

    private static IEnumerable<Skill> Alternates(int actor, JToken rules)
    {
        if (rules["reservations"] is not JArray options) yield break;
        foreach (var r in options)
        {
            if (r["alternate"] is not JObject alt) continue;
            var skill = (JObject)alt.DeepClone();
            skill["SpReqCount"] = r["SpReqCount"];
            skill["Cooldown"] = r["Cooldown"];
            yield return Ability(new JObject
            {
                ["id"] = actor, ["costume"] = r["costume"], ["skill"] = skill, ["rules"] = alt
            }, false);
        }
    }

    private static IEnumerable<Skill> Bursts(JToken original, Action<int, string>? report)
    {
        if (original["rules"]!["bursts"] is not JArray levels)
            throw new NotSupportedException($"角色 {original["id"]} 缺少爆发配置，需重新采样");
        if (levels.Count == 0) yield break;
        var u = original.DeepClone();
        var skill = u["skill"]!;
        var effects = (JArray)u["rules"]!["effects"]!;
        var basis = effects.ToArray();
        int level = 0, front = 0;
        bool rangeChanged = false;
        foreach (var b in levels)
        {
            int range = (int)b["ModifyAttackRange"]!, radius = (int)b["ModifyAttackRangeCount"]!;
            if ((int)b["Id"]! != ++level || level > 3 ||
                (range == 0 ? radius != 0 : radius <= 0 || range is not (>= 1 and <= 19 or >= 21 and <= 27 or 29 or >= 31 and <= 36)) ||
                (int)b["ModifyAttackType"]! != 0)
            {
                if (report == null) throw new NotSupportedException("未支持的爆发配置");
                report(0, "未支持的爆发配置");
            }
            if (range != 0 && !rangeChanged)
            {
                skill["AttackRange"] = range;
                skill["AttackRangeCount"] = radius;
                rangeChanged = true;
            }
            skill["SpReqCount"] = (int)skill["SpReqCount"]! + (int)b["SpReqCount"]!;
            skill["RepeatCount"] = (int)skill["RepeatCount"]! + (int)b["ModifyRepeatCount"]!;
            skill["Cooldown"] = (int)skill["Cooldown"]! - (int)b["CooldownDecreaseValue"]!;
            int index = 0;
            foreach (double delta in b["ModifyValue"]!.Values<double>())
            {
                if (index >= b["ValueType"]!.Count() || index >= b["BuffOrder"]!.Count())
                {
                    if (report == null) throw new NotSupportedException("爆发倍率缺少类型或顺序");
                    report(0, "爆发倍率缺少类型或顺序");
                    break;
                }
                int type = (int)b["ValueType"]![index]!;
                int order = (int)b["BuffOrder"]![index++]!;
                if (delta == 0) continue;
                if (order < 0 || order >= basis.Length)
                {
                    if (report == null) throw new NotSupportedException("爆发倍率引用的效果越界");
                    report(0, "爆发倍率引用的效果越界");
                    continue;
                }
                // 前置爆发会改变施放顺序，后续倍率仍按原技能的效果序号定位。
                var e = basis[order];
                if (type is 20 or 22 or 23 or 30 or 32)
                {
                    bool condition = type >= 30;
                    var child = condition ? e["alternate"] : (string?)e["ClassType"] switch
                    {
                        "WoundedAddBuff" => e["wounded"],
                        "BuffGroupCheckAddBuff" or "ChainAddBuff" or "BuffGroupCancel" => e["counted"],
                        "Aura" => e["aura"],
                        _ => null
                    };
                    if (child == null || (int?)child["Id"] != (int?)e[condition ? "ConditionAddBuffId" : "AddBuffId"])
                    {
                        string reason = condition ? "爆发缺少条件效果" : "爆发缺少附加效果";
                        if (report == null) throw new NotSupportedException(reason);
                        report((int)e["Id"]!, reason);
                        continue;
                    }
                    e = child;
                    type = 10 + type % 10;
                }
                if (type == 12 && (int)e["BuffTurn"]! > 0 && delta > 0 && delta == (int)delta)
                {
                    e["BuffTurn"] = (int)e["BuffTurn"]! + (int)delta;
                    continue;
                }
                if (type == 13 && (string?)e["ClassType"] is "StatBuff" or "EnhancedDamage" &&
                    delta > 0 && delta == (int)delta && (int)e["OverLapCount"]! > 0 &&
                    (int)e["OverLapCount"]! + delta <= (int)e["OverLapMax"]!)
                {
                    e["OverLapCount"] = (int)e["OverLapCount"]! + (int)delta;
                    continue;
                }
                if (type != 10 && !(type == 11 && ((int)e["SubType"]! == 10 || (string?)e["ClassType"] == "KnockBack" ||
                    (string?)e["ClassType"] == "DotDamage" && (int)e["SubType"]! is 30 or 51 or 70)))
                {
                    if (report == null) throw new NotSupportedException($"未支持的爆发倍率类型 {type}");
                    report((int)e["Id"]!, $"未支持的爆发倍率类型 {type}");
                    continue;
                }
                string field = type == 11 ? "MagicValue" : "BuffValue";
                e[field] = (double)((decimal)e[field]! + (decimal)delta);
            }
            var extra = b["effects"]!.ToArray();
            var priorities = b["BuffPriority"]!.Values<int>().ToArray();
            if (extra.Length != priorities.Length || priorities.Any(p => p is not (0 or 1)) ||
                extra.Any(e => (string?)e["ClassType"] == "DotDamage" && (int)e["BuffTurn"]! == 0))
            {
                if (report == null) throw new NotSupportedException("未支持的爆发附加效果");
                report(0, "未支持的爆发附加效果");
            }
            else for (int i = 0; i < extra.Length; i++)
            {
                var effect = extra[i].DeepClone();
                if (priorities[i] == 1) effects.Insert(front++, effect);
                else effects.Add(effect);
            }
            yield return Ability(u, true, includeBursts: false, report: report);
        }
    }
}
