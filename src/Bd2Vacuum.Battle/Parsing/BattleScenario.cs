using Newtonsoft.Json.Linq;

namespace Bd2Vacuum.Battle;

internal sealed partial class BattleScenario(JObject data)
{
    public JObject Data => data;
    // 搜索偏好与独立导出的战斗配置分开，避免改变局部编号和模拟器的遍历顺序。
    private Placement[] Formation { get; init; } = [];
    private JToken Blue => data["blue"]!;
    private JToken Red => data["red"]!;
    private JToken[] Allies => Blue["units"]!.ToArray();
    private JToken[] Enemies => Red["units"]!.ToArray();
    private static bool Destructible(JToken unit) => (bool?)unit["destructible"] == true;

    private static void RemoveNullFields(JContainer copy)
    {
        foreach (var p in copy.Descendants().OfType<JProperty>().Where(p => p.Value.Type == JTokenType.Null &&
            !(p.Name == "immunity" && p.Parent?.Parent is JProperty { Name: "rules" or "basic" })).ToArray())
            p.Remove();
    }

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

    // 保留阵亡格，以及区分同号召唤物所需的入场位置。
    public static BattleScenario Extract(JToken session, JToken start, JToken ready)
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
                    if ((long)u["hp"]! > 0 && !positioned && (bool?)u["pet"] != true) u.Remove("cell");
                    u.Remove("action");
                    u.Remove("burst");
                }
                u.Remove("effects");
                RemoveNullFields(u);
                result.Add(u);
            }
            return new JObject { ["sp"] = start["board"]![name]!["sp"], ["units"] = result };
        }
        var rules = (JObject)ready.DeepClone();
        rules.Remove("board");
        var blue = Team("blue", true);
        var living = board["blue"]!["units"]!.Where(u => (long)u["hp"]! > 0 && u["cell"] != null)
            .ToDictionary(u => (int)u["id"]!);
        var order = board["blue"]!["order"]?.Values<int>().Where(living.ContainsKey).Select(id =>
        {
            var u = living[id];
            int action = (int?)u["action"] ?? 0;
            return new Placement(id, (int)u["cell"]!, action > 0, (int?)u["burst"] ?? 0, action == 0);
        }).ToArray() ?? [];
        return new BattleScenario(new JObject
        {
            ["gameMvid"] = session["gameMvid"], ["group"] = start["group"], ["stage"] = start["stage"],
            ["rules"] = rules, ["retired"] = board["retired"]?.DeepClone() ?? new JArray(), ["blue"] = blue, ["red"] = Team("red", false)
        }) { Formation = order };
    }

    internal Rules Rules => data["rules"]!.ToObject<Rules>()!;
    internal Fighter[] Fighters(bool player) => (player ? Allies : Enemies).Select(u => WithCombatStats(u,
        OpeningReader.Unit(u, player && (long)u["hp"]! > 0 && u["cell"] == null ? -1 : null), player)).ToArray();

    private static Fighter WithCombatStats(JToken u, Fighter fighter, bool player) => fighter with
    {
        CritChance = (double)u["stats"]!["CST_CRITICALCHANCE"]!,
        CritDamage = (double?)u["stats"]!["CST_CRITICALDAMAGERATE"] ?? 0,
        MagicAttack = (int?)u["rules"]!["attackType"] switch { 0 => false, 1 => true, _ => null },
        Spawned = !player && (bool?)u["spawned"] == true,
        OnDestroyed = !player && Destructible(u) ? Destruction(u) : null
    };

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
        int next = Allies.Concat(Enemies).Concat(data["retired"] ?? new JArray()).Max(u => (int)u["id"]!);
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
            var pet = new Summon((int)owner["id"]!, character, (int)rules["element"]!, skill, OpeningReader.Push(id, rules))
                { Immunities = OpeningReader.Immunities(rules) };
            pets.Add(pet);
            foreach (var unit in matching) present?.Add(pet.ForActor((int)unit["id"]!));
        }
        if (Allies.Any(u => (bool?)u["pet"] == true && !pets.Any(p => p.Character == (int)u["character"]!)))
            throw new NotSupportedException("缺少场上召唤物的召唤来源");
        return pets.ToArray();
    }

    internal Encounter Encounter(int firstTurn = 1, IReadOnlyDictionary<(int Actor, int Costume), int>? history = null,
        IReadOnlyList<Buff>? active = null, bool allowBurst = true, Preparation? preparation = null)
    {
        if (firstTurn < 1 || firstTurn % 2 == 0 || firstTurn > 1 && history == null)
            throw new ArgumentException("需要我方准备回合和双方技能记录");
        history ??= new Dictionary<(int, int), int>();
        var enemies = Enemies.Where(u => !Destructible(u)).ToArray();
        if (enemies.Any(u => (int)u["burst"]! != 0))
            throw new NotSupportedException("敌方有爆发");
        var enemySkills = enemies.Select(u => Ability(u, false) with { InitialAction = (int)u["action"]! }).ToArray();
        if (firstTurn > 1 && data["rules"]!["deathCells"] == null &&
            enemySkills.SelectMany(s => s.Alternatives.Append(s)).Any(s => s.DeathZoneTurns != null))
            throw new NotSupportedException("缺少死亡区域格号和计时，需重新采样");
        if (enemySkills.SelectMany(s => s.Alternatives.Append(s)).Any(s => s.FixedCell >= Rules.Cells))
            throw new NotSupportedException("固定选敌格号超出当前棋盘");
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
        var skills = owners.Select(u => Ability(u, true, includeBursts: allowBurst || active is { Count: > 0 })).ToArray();
        if (firstTurn > 1 && skills.Any(s => s.Basic == null))
            throw new NotSupportedException("后续回合缺少可用的普攻配置");
        if (data["rules"]!["maxDefense"] == null) throw new NotSupportedException("需要采集防御上限");
        var battle = new Encounter(Rules, (double)data["rules"]!["maxDefense"]!, fighters.Where(u => !Summoned(u)).ToArray(), Fighters(false),
            (int)Blue["sp"]!, (int)Red["sp"]!, owners.Select(u => OpeningReader.Push((int)u["id"]!, u["rules"]!)).ToArray(), skills, enemySkills)
            { Formation = Formation, ExternalEffects = preparation?.External ?? [], InitialReductions = preparation?.Reductions ?? Board.NoTurns,
                Pets = pets, InitialSummons = present.ToArray(), InitialPets = fighters.Where(Summoned).ToArray(), FirstTurn = firstTurn, InitialSkillTurns = history };
        if (active is { Count: > 0 })
        {
            var initial = BattleSequence.Initial(battle);
            if (preparation is { Retired.Length: > 0 }) initial = initial with { Retired = preparation.Retired };
            battle = BattleSequence.Resume(battle, active, initial);
        }
        preparation?.CheckStats(battle);
        if (!allowBurst && skills.Any(s => s.Bursts.Length != 0))
            battle = battle with { Friendly = skills.Select(s => s with { Bursts = [] }).ToArray() };
        var board = BattleSequence.Initial(battle);
        int redSp = board.RedSp;
        for (int i = 0; i < enemies.Length; i++)
        {
            if ((long)enemies[i]["hp"]! == 0) continue;
            var next = board.Buffs.Any(b => b.Target == enemySkills[i].Actor && (b.Silence || b.Stunned)) ? null :
                BattleSequence.Reserve(enemySkills[i], redSp, history, firstTurn, enemySkills[i].InitialAction, board: board);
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

    private static Skill? Basic(int id, JToken rules)
    {
        if ((int?)rules["range"] is not (0 or 6) || (int?)rules["rangeCount"] != 1 || (int?)rules["targetType"] is not (0 or 1))
            return null;
        bool magic = (int)rules["attackType"]! == 1;
        return new Skill(id, 0, 0, magic, (int)rules["targetType"]! == 1, (int)rules["range"]!, 1, 1,
            new Effect(0, magic ? 4 : 3, 1), [], [], [], 0, 0, 0, [])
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
            (int)Blue["sp"]!, (int)Red["sp"]!, pushes.ToArray(), skills.ToArray(), []) { Formation = Formation };
    }

    private static Skill Destruction(JToken unit)
    {
        var skill = Ability(unit, false);
        if ((double)unit["stats"]!["CST_CRITICALCHANCE"]! != 0 || !ValidDestruction(skill))
            throw new NotSupportedException($"未支持可破坏物 {unit["character"]} 的退场效果");
        return skill;
    }

    internal static bool ValidDestruction(Skill skill) =>
        skill.Repeats == 1 && skill.Self.Length == 0 && !skill.SelfDestruct && skill.Condition == null && skill.Knockback == null &&
        (skill.Damage != null && skill.VampireHealRate == null && skill.Team.Length == 0 &&
            skill.Hostile.Length == 0 || skill.Damage == null && (skill.Team is [{ Kind: ModifierKind.Heal, Effect.Duration: 0 }] ||
            skill.Hostile is [{ Kind: ModifierKind.Silence or ModifierKind.DodgeIgnore }]));

    // 诊断允许遍历剩余效果，含阻塞的结果不参与推演。
    internal static Skill Inspect(JObject unit, bool player, bool firstOnly, Action<int, string> report, Action<Skill>? collectPet = null)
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
                    var scenario = new BattleScenario(new JObject
                    {
                        ["blue"] = new JObject { ["units"] = new JArray(unit) },
                        ["red"] = new JObject { ["units"] = new JArray() }
                    });
                    try
                    {
                        foreach (var pet in scenario.Pets()) collectPet?.Invoke(pet.Skill);
                    }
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
            Spawned = true, Immunities = OpeningReader.Immunities(rules),
            CritChance = Stat("CriticalChanceValue"), CritDamage = Stat("CriticalDamageRateValue")
        };
        var action = Ability(template, false, petId: 0);
        if (action.Basic == null) throw new NotSupportedException("敌方召唤物普攻范围未支持");
        var reservation = new Reservation(action.Costume, action.Cost, action.Cooldown)
            { SkillUseRate = (double)skill["SkillUseRate"]! };
        return new EnemySpawn((int)template["character"]!, (int)effect["MagicValue"]!, unit,
            action with { Reservations = [reservation] });
    }
}
