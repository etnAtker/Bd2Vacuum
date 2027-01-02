using Bd2Vacuum.Battle;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Bd2Vacuum.Replay;

// 任务表指定临时队伍，战斗编队表指定敌方。配置推演不代表客户端实际预约。
internal sealed class CharacterPack
{
    private readonly JObject data;
    private readonly BattleCatalog catalog;
    private readonly Dictionary<int, JObject> characters;
    private readonly Dictionary<int, int> growth;
    private readonly Dictionary<(int, int), JObject> levels;
    private readonly ILookup<int, JObject> groups;
    private static int Id(JToken row) => (int)row["Id"]!;
    private static int Group(JToken row) => (int)row["GroupId"]!;

    internal CharacterPack(JObject data)
    {
        this.data = data;
        catalog = new BattleCatalog(data);
        IEnumerable<JObject> Rows(string name) => (data[name] as JArray)?.Cast<JObject>()
            ?? throw new InvalidDataException($"缺少 {name}，请用采样包重新导出全部战斗表");
        characters = Rows("characters").ToDictionary(Id);
        growth = Rows("growth").ToDictionary(Id, c => (int)c["CharLevelGroupId"]!);
        levels = Rows("levels").ToDictionary(c => (Group(c), Id(c)));
        groups = Rows("members").ToLookup(Group);
    }

    // cards 保存预施法前的配置。实战准备快照已经包含结算结果，只走 ReadPreparation。
    internal static Encounter Prepare(BattleScenario scenario)
    {
        if (scenario.Data["red"]!["units"]!.Any(u => (bool?)u["destructible"] != true &&
            (u["skill"]?["AttackType"] == null || u["rules"]!["reservations"]!.Any(r =>
                r["alternate"] is JObject alt && alt["AttackType"] == null))))
            throw new InvalidDataException("技能缺少 AttackType，请用采样包重新导出全部战斗表并生成角色章节配置");
        var battle = scenario.Encounter();
        if (battle.Opposing.Any(s => s.Alternatives.Any(a => a.PriorityUse)))
            throw new NotSupportedException("备用服装预施法需实机核对");
        if (!battle.Opposing.Any(s => s.PriorityUse)) return battle;
        return new SkillTurn(battle, BattleSequence.Initial(battle), null, 1, false, null).PrecastEnemies();
    }

    // 只用于角色章节离线评测。保留抽样频数，重复的预约只求解一次。
    internal static IEnumerable<(Encounter Battle, int Weight)> Openings(Encounter battle, int draws, int seed = 0)
    {
        var random = new Random(seed);
        var groups = new Dictionary<string, (Encounter Battle, int Weight)>();
        for (int i = 0; i < draws; i++)
        {
            var skills = BattleSequence.OpeningReservations(battle, random)
                .Select((a, j) => battle.Opposing[j] with { InitialAction = a?.Costume ?? 0 }).ToArray();
            string key = string.Join(",", skills.Select(s => s.InitialAction));
            if (groups.TryGetValue(key, out var group)) groups[key] = (group.Battle, group.Weight + 1);
            else groups.Add(key, (battle with { Opposing = skills }, 1));
        }
        return groups.Values;
    }

    internal static int Export(string tables, string reference, int pack, string directory)
    {
        if (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
            throw new InvalidDataException("输出目录必须为空");
        var source = new CharacterPack(JObject.Parse(File.ReadAllText(tables)));
        var sample = JObject.Parse(File.ReadAllText(reference));
        if ((int?)sample["turn"] is > 1 || (int?)sample["group"] is > 0 ||
            sample["board"]?["blue"]?["sp"] == null || sample["board"]?["red"]?["sp"] == null ||
            sample["width"] == null || sample["cells"] == null || sample["maxDefense"] == null)
            throw new InvalidDataException("需要普通野外战斗首回合准备快照");
        var quests = source.data["quests"]?.Where(q => (int)q["Pack"]! == pack && (int)q["ConditionType"]! == 3).ToArray();
        if (quests is not { Length: > 0 }) throw new InvalidDataException($"未读取到角色章节 {pack} 的战斗任务");
        Directory.CreateDirectory(directory);
        int count = 0;
        foreach (var quest in quests)
        {
            try
            {
                var scenario = source.Create(pack, quest, sample);
                _ = Prepare(scenario);
                File.WriteAllText(Path.Combine(directory, $"{pack}-{Id(quest)}.json"), scenario.Data.ToString(Formatting.Indented));
                count++;
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or KeyNotFoundException)
            {
                Console.Error.WriteLine($"章节 {pack} 任务 {Id(quest)}：{ex.Message}");
            }
        }
        Console.WriteLine($"章节 {pack} 已生成 {count}/{quests.Length} 场");
        return count == quests.Length ? 0 : 1;
    }

    // 正序号按相对顺序出手。物件不出手，可以对应一个跳过的序号。
    internal static bool ValidSequence(int[] slots)
    {
        var used = new HashSet<int>();
        foreach (int slot in slots)
            if (slot != 0 && (slot < 1 || slot > slots.Length || !used.Add(slot))) return false;
        return used.Count > 0;
    }

    internal BattleScenario Create(int pack, JToken quest, JObject sample)
    {
        // StoryCharGroupId 指定地图剧情展示的服装。战斗临时队伍由 CharGroupId 决定。
        if ((int?)quest["CharGroupId"] is not > 0 || quest["MagicValue"] is not JArray { Count: 1 } targets)
            throw new NotSupportedException("需要核对临时队伍或编队条件");
        int stage = (int)targets[0];
        var deck = data["decks"]!.SingleOrDefault(d => (int)d["Pack"]! == pack && Id(d) == stage)
            ?? throw new InvalidDataException($"找不到编队 {stage}");
        var party = groups[(int)quest["CharGroupId"]!].OrderBy(Id).ToArray();
        if (party.Length is < 1 or > 5 || party.Any(u => (int)u["IsBan"]! != 0) || (int)deck["CostumeUseType"]! != 0)
            throw new NotSupportedException("队伍人数、禁用条件或服装顺序需要实机核对");
        var rules = new JObject();
        foreach (string key in new[] { "width", "cells", "maxSp", "minDamage", "chainRate", "hpLimit", "maxDefense",
                     "spReductionMin", "spReductionMax" })
            if (sample[key] != null) rules[key] = sample[key];
        rules["damageRate"] = deck["DamageRate"];
        rules["healthRate"] = deck["HealthRate"];
        int start = (int)deck["DeathTimeStartTurnPvE"]!;
        if (start >= 0)
        {
            var death = data["effects"]!.Single(e => (string?)e["ClassType"] == "DeathTime");
            rules["deathTime"] = new JObject { ["startTurn"] = start, ["Id"] = Id(death),
                ["BuffValue"] = death["BuffValue"], ["MagicValue"] = death["MagicValue"] };
        }
        int serial = 0;
        var allies = new JArray();
        foreach (var member in party.OrderBy(m => (int)m["CharId"]!))
        {
            int id = (int)member["CharId"]!;
            var c = characters[id];
            if ((int)c["UsePackTemporary"]! != pack) throw new NotSupportedException($"角色 {id} 不是本章临时队员");
            allies.Add(Unit(++serial, c, (int)c["DefaultCostumeId"]!, (int)member["Level"]!, null));
        }
        var reference = sample["board"]!["red"]!;
        int initialSp = (int)reference["sp"]!;
        // 参考盘面可能已经施放过开场技能，先还原编队分配预约前的 SP。
        foreach (var unit in reference["units"] ?? new JArray())
        {
            if (unit["skillTurns"] is not JObject { Count: > 0 } records) continue;
            if (records.Count != 1 || (int?)records[(string)unit["costume"]!] != 1 ||
                (int?)unit["skill"]?["AttackType"] != 0 || (int?)unit["burst"] > 0 ||
                (int?)unit["skill"]?["SpReqCount"] is not int cost)
                throw new InvalidDataException("无法还原参考快照的起始 SP，请使用无预施法的首回合快照");
            initialSp += cost;
        }
        int sp = initialSp;
        var red = new JArray();
        var random = new Random(stage);
        var history = new Dictionary<(int, int), int>();
        var slots = deck["Sequence"]!.Values<int>().ToArray();
        if (!ValidSequence(slots) || new[] { "CharId", "Position", "Level", "CostumeId", "CostumeId2" }
            .Any(key => deck[key]?.Count() != slots.Length))
            throw new InvalidDataException("编队列长度或出手顺序不合法");
        foreach (int i in Enumerable.Range(0, slots.Length).OrderBy(i => slots[i] == 0 ? int.MaxValue : slots[i]))
        {
            int At(string field) => (int)deck[field]![i]!;
            var c = characters[At("CharId")];
            var enemy = Unit(++serial, c, At("CostumeId"), At("Level"), deck);
            enemy["cell"] = At("Position");
            bool obj = (int)c["Type"]! == 3;
            if (obj != (slots[i] == 0)) throw new InvalidDataException("物件与行动顺序不符");
            enemy["destructible"] = obj;
            var reservations = new JArray();
            foreach (int costume in new[] { At("CostumeId"), At("CostumeId2") }.Where(n => n > 0))
            {
                var template = costume == At("CostumeId") ? enemy : catalog.Template(costume, false);
                var skill = template["skill"]!;
                var option = new JObject { ["costume"] = costume, ["SpReqCount"] = skill["SpReqCount"],
                    ["Cooldown"] = skill["Cooldown"], ["SkillUseRate"] = skill["SkillUseRate"] };
                if (template != enemy)
                {
                    var alt = (JObject)skill.DeepClone();
                    var basic = catalog.BasicRules(costume);
                    alt["basic"] = basic;
                    alt["attackType"] = basic["attackType"];
                    alt["effects"] = template["rules"]!["effects"];
                    option["alternate"] = alt;
                }
                reservations.Add(option);
            }
            enemy["rules"]!["reservations"] = reservations;
            if (!obj)
            {
                var skill = BattleScenario.Ability(enemy, false);
                var action = BattleSequence.Reserve(skill, sp, history, 1, random: random);
                enemy["action"] = action?.Costume ?? 0;
                sp -= action?.SpReqCount ?? 0;
            }
            red.Add(enemy);
        }
        JObject Team(string side, JArray units) => new() { ["sp"] = side == "red" ? initialSp : sample["board"]![side]!["sp"], ["units"] = units };
        return new BattleScenario(new JObject { ["gameMvid"] = data["gameMvid"], ["pack"] = pack, ["quest"] = Id(quest),
            ["deck"] = stage, ["rules"] = rules, ["blue"] = Team("blue", allies), ["red"] = Team("red", red) });
    }

    private JObject Unit(int id, JObject c, int costume, int level, JToken? deck)
    {
        var u = catalog.Template(costume, deck == null);
        var basis = c["stats"] as JObject ?? throw new InvalidDataException($"角色 {Id(c)} 缺少基础属性");
        var row = levels[(growth[(int)c["CharGrowthId"]!], level)];
        decimal Power(string key, string rate) => decimal.Truncate((decimal)basis[key + "Value"]! *
            (1 + (decimal)row[key]!)) * ((decimal?)deck?[rate] ?? 1);
        decimal Rate(string key, string? field = null) => (decimal)basis[key + "Value"]! + (decimal)row[field ?? key]!;
        var stats = new JObject
        {
            ["CST_HEALTH"] = decimal.Truncate(Power("Health", "HealthRate")),
            ["CST_PHYSICALDAMAGE"] = Power("PhysicalPower", "DamageRate"),
            ["CST_MAGICDAMAGE"] = Power("MagicPower", "DamageRate"),
            ["CST_PHYSICALDEFENSE"] = Rate("PhysicalDefense"), ["CST_MAGICDEFENSE"] = Rate("MagicDefense"),
            ["CST_CRITICALCHANCE"] = Rate("CriticalChance"), ["CST_CRITICALDAMAGERATE"] = Rate("CriticalDamageRate"),
            ["CST_ELEMENT_DAMAGE"] = Rate("ElementPower", "ElementPowerValue"),
            ["CST_ELEMENT_RESISTANCE"] = Rate("ElementDefense", "ElementDefenseValue")
        };
        u["id"] = id;
        u["character"] = Id(c);
        u["rules"]!["element"] = c["Element"];
        u["hp"] = u["maxHp"] = stats["CST_HEALTH"];
        u["baseStats"] = stats.DeepClone();
        foreach (string stat in new[] { "CST_PHYSICALDAMAGE", "CST_MAGICDAMAGE" }) stats[stat] = decimal.Truncate((decimal)stats[stat]!);
        u["stats"] = stats;
        u["burst"] = 0;
        u["chain"] = 0;
        u["buffs"] = new JArray();
        u["skillTurns"] = new JObject();
        return u;
    }
}
