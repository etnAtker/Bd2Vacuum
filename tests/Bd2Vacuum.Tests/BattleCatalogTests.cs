using Bd2Vacuum.Replay;
using Newtonsoft.Json.Linq;

internal static class BattleCatalogTests
{
    internal static void Run(Action<string, Action> check)
    {
        check("角色章节出手顺序允许物件占号，拒绝空队、重复和越界序号", () =>
        {
            Assert(CharacterPack.ValidSequence([1, 2, 3, 4, 5, 6, 0, 8]));
            Assert(CharacterPack.ValidSequence([2, 0, 1]));
            Assert(!CharacterPack.ValidSequence([0]) && !CharacterPack.ValidSequence([1, 1, 0]));
            Assert(!CharacterPack.ValidSequence([0, 3]) && !CharacterPack.ValidSequence([-1, 1]));
        });
        check("覆盖统计分开计算解析、获胜重放、效果恢复和实机核对", () =>
        {
            var audit = new BattleAudit();
            var sample = audit.Begin("续算");
            sample.Active = [1, 2];
            sample.Prepared = true;
            sample.Checkpoints = 2;
            sample.Matched = 1;
            sample.Settled = true;
            audit.Begin("无解");
            var report = JObject.FromObject(audit.Report(new BattleCatalog(Tables()), new()));
            Assert((int)report["parsing"]!["eligible"]! > 0 && (int)report["settlement"]!["samples"]! == 2 &&
                (int)report["settlement"]!["verifiedVictories"]! == 1 && (int)report["restoration"]!["snapshots"]! == 1 &&
                (int)report["restoration"]!["matched"]! == 1 && (int)report["live"]!["supplied"]! == 0);
        });
        check("角色章节按任务选择临时队员，等级取整后分别应用敌方生命和攻击倍率", () =>
        {
            var data = Tables();
            data["skills"]![0]!["SkillUseRate"] = 1;
            var c = data["characters"]![0]!;
            c["CharGrowthId"] = 7;
            c["UsePackTemporary"] = 1;
            c["stats"] = JObject.FromObject(new { HealthValue = 144, PhysicalPowerValue = 0, MagicPowerValue = 26,
                PhysicalDefenseValue = 0, MagicDefenseValue = 0, CriticalChanceValue = 0,
                CriticalDamageRateValue = 0, ElementPowerValue = 0.5, ElementDefenseValue = 0 });
            data["growth"] = JArray.FromObject(new[] { new { Id = 7, CharLevelGroupId = 6 } });
            data["levels"] = JArray.FromObject(new[] { new { Id = 12, GroupId = 6, Health = 1.2, PhysicalPower = 1.2,
                MagicPower = 1.2, PhysicalDefense = 0, MagicDefense = 0, CriticalChance = 0, CriticalDamageRate = 0,
                ElementPowerValue = 0, ElementDefenseValue = 0 } });
            data["members"] = JArray.FromObject(new[] { new { Id = 1, GroupId = 8, CharId = 5, Level = 12, IsBan = 0 } });
            var deck = (JObject)data["decks"]![0]!;
            deck.Merge(JObject.FromObject(new { Pack = 1, DeathTimeStartTurnPvE = -1, DamageRate = 1.15,
                HealthRate = 1.2, Sequence = new[] { 1 }, Position = new[] { 3 }, Level = new[] { 12 } }));
            var quest = JObject.FromObject(new { Id = 9, MagicValue = new[] { 1 }, StoryCharGroupId = 0, CharGroupId = 8 });
            var sample = JObject.FromObject(new { board = new { blue = new { sp = 15 }, red = new { sp = 15 } } });
            data["storyCostumes"] = JArray.FromObject(new[] { new { Id = 2, GroupId = 1, CostumeId = 12 } });
            var pack = new CharacterPack(data);
            var generated = pack.Create(1, quest, sample);
            Assert((string?)generated.Data["gameMvid"] == (string?)data["gameMvid"]);
            Assert(generated.Fighters(true).Single() is { Hp: 316, Magic: 57 });
            Assert(generated.Fighters(false).Single() is { Hp: 379, Magic: 65, Cell: 3 });
            var reference = sample["board"]!["red"]!;
            reference["sp"] = 14;
            reference["units"] = new JArray(new JObject
            {
                ["costume"] = 15, ["skillTurns"] = new JObject { ["15"] = 1 },
                ["skill"] = new JObject { ["AttackType"] = 0, ["SpReqCount"] = 1 }
            });
            quest["StoryCharGroupId"] = 1;
            Assert(JToken.DeepEquals(generated.Data, pack.Create(1, quest, sample).Data));
            quest["CharGroupId"] = 0;
            try { pack.Create(1, quest, sample); }
            catch (NotSupportedException) { return; }
            throw new Exception("缺少战斗队伍时不能用剧情服装代替");
        });
        check("战斗表扫描按组号和等级去重，保留备用服装、效果顺序和未引用记录", () =>
        {
            var t = Tables();
            var skill = (JObject)t["skills"]![0]!.DeepClone();
            skill["Id"] = 1;
            ((JArray)t["skills"]!).Add(skill);
            var report = Scan(t);
            var counts = report["totals"]!;
            Assert((int)counts["reachableSkills"]! == 2 && (int)counts["reachableEffects"]! == 2);
            Assert((int)counts["wholeParsed"]! == 4 && report["combinations"]!.Count() == 1);
            Assert((int)report["sources"]![0]!["Alternate"]! == 12 && report["unreferencedSkills"]!.Count() == 1);
            Assert(report["unreferencedEffects"]!.Values<int>().SequenceEqual([3]));
            Assert(report["variants"]![0]!["Effects"]!.Select(e => (int)e["Id"]!).SequenceEqual([1, 2]));
        });
        check("普通沉默和目标连锁不要求替换条件，缺少条件引用时报告阻塞", () =>
        {
            var t = Tables();
            var second = t["effects"]![1]!;
            Assert((bool)Scan(t)["decks"]!.Single()["StaticPass"]!);
            second["ClassType"] = "ChainBuff";
            second["SubType"] = 1;
            second["BuffValue"] = 1;
            Assert((bool)Scan(t)["decks"]!.Single()["StaticPass"]!);
            second["ClassType"] = "BuffParent";
            second["SubType"] = 5;
            second["BuffTurn"] = 0;
            second["ConditionAddBuffId"] = 3;
            second["BuffConditionId"] = 88;
            var deck = Scan(t)["decks"]!.Single();
            Assert(!(bool)deck["StaticPass"]! && deck["SkillIssues"]!.Any(v => v.ToString().Contains("缺少条件 88")));
        });
        check("战斗表扫描保留同一技能的多项阻塞，按去重服装统计共同缺口", () =>
        {
            var t = Tables();
            t["effects"]![0]!["ClassType"] = "BuffGroupCancel";
            t["effects"]![0]!["SubType"] = 6;
            t["effects"]![1]!["ClassType"] = "Aura";
            var report = Scan(t);
            var reasons = report["variants"]![0]!["Whole"]!.Values<string>().ToArray();
            Assert(reasons.Any(r => r!.Contains("BuffGroupCancel")) && reasons.Any(r => r!.Contains("Aura")));
            Assert((int)report["jointBlockers"]!.Single()["costumes"]! == 2);
            Assert(report["priorities"]!.All(r => (int)r["soleBlockerCostumes"]! == 0));
        });
        check("条件和附加效果沿路径检查缺项与循环，共享节点不误判为环", () =>
        {
            var t = Tables();
            t["effects"]![1]!["AddBuffId"] = 3;
            t["effects"]![1]!["ConditionAddBuffId"] = 3;
            t["effects"]![1]!["BuffConditionId"] = 41;
            t["effects"]![2]!["AddBuffId"] = 2;
            t["effects"]![2]!["ConditionAddBuffId"] = 99;
            var r = Scan(t);
            var issues = r["variants"]![0]!["Issues"]!.Values<string>().ToArray();
            Assert(issues.Count(i => i!.Contains("循环引用")) == 2 && issues.Any(i => i!.Contains("缺少条件 41")));
            Assert(issues.Any(i => i!.Contains("缺少效果")) && (int)r["totals"]!["classifiedComplete"]! == 0);
            Assert(r["priorities"]!.Count() == 0 && !r["unreferencedEffects"]!.Any());
        });
        check("爆发逐级累积，前置效果进入组合，倍率不同的同类效果归入一组", () =>
        {
            var t = Tables();
            t["characters"]![0]!["Type"] = 0;
            t["decks"] = new JArray();
            t["bursts"] = JArray.FromObject(new[] { 1, 2 }.Select(i => new
            {
                GroupId = 11, Id = i, ModifyAttackRange = 0, ModifyAttackRangeCount = 0, ModifyAttackType = 0,
                SpReqCount = 0, ModifyRepeatCount = 0, CooldownDecreaseValue = 0, ModifyValue = Array.Empty<int>(),
                BurstBuff = new[] { 3 }, BuffPriority = new[] { i - 1 }
            }));
            var r = Scan(t);
            Assert(r["mechanisms"]!.Count() == 2 && r["combinations"]!.Count() == 3);
            var last = r["variants"]![2]!;
            Assert(last["Effects"]!.Count() == 4 && last["Opening"]!.Any(v => v.ToString().Contains("爆发附加")));
            string signature = (string)r["combinations"]!.Single(c => (string)c["example"]! == (string)last["Key"]!)["signature"]!;
            Assert(signature.IndexOf("前置爆发2", StringComparison.Ordinal) >= 0 &&
                signature.IndexOf("前置爆发2", StringComparison.Ordinal) < signature.IndexOf("基础", StringComparison.Ordinal) &&
                signature.IndexOf("基础", StringComparison.Ordinal) < signature.IndexOf("后置爆发1", StringComparison.Ordinal));
        });
        check("空技能单列，双方直接驱散通过解析，未支持的吸收减益保留效果号", () =>
        {
            var t = Tables();
            t["characters"]![0]!["Type"] = 0;
            t["effects"]![1]!["ClassType"] = "BuffGroupCancel";
            t["effects"]![1]!["SubType"] = 1;
            t["effects"]![1]!["BuffTurn"] = 0;
            t["effects"]![1]!["MagicValue"] = 9000;
            var report = Scan(t);
            var ally = report["variants"]![0]!;
            Assert(!ally["Opening"]!.Any() && !ally["Review"]!.Any() && !report["variants"]![1]!["Whole"]!.Any());
            t["effects"]![1]!["SubType"] = 6;
            report = Scan(t);
            var enemy = report["variants"]![1]!;
            Assert((int)enemy["Diagnostics"]!.Single()["Effect"]! == 2);
            Assert((int)report["priorities"]!.Single(p => (string?)p["side"] == "敌方")["soleBlockerCostumes"]! == 2);
            t["skills"]![0]!["BuffId"] = new JArray();
            var empty = Scan(t);
            Assert((int)empty["totals"]!["noEffects"]! == 4 && !empty["priorities"]!.Any());
        });
        check("场地和召唤物回到相同效果时保留两条独立路径", () =>
        {
            var t = Tables();
            t["effects"]![0]!["ClassType"] = "Summon";
            t["effects"]![0]!["BuffValue"] = 5;
            t["effects"]![1]!["ClassType"] = "BattleAreaBuff";
            t["effects"]![1]!["BuffValue"] = 6;
            t["fields"] = JArray.FromObject(new[] { new { Id = 6, TeamType = 1, BuffID = 3 } });
            var row = Scan(t)["variants"]![0]!;
            Assert(row["Issues"]!.Single().ToString().Contains("循环引用"));
            Assert(row["Effects"]!.Count(e => (int)e["Id"]! == 3) == 2);
        });
        check("按编队区分备用服装缺失、技能已解析和可破坏物限制", () =>
        {
            var t = Tables();
            Assert((int)Scan(t)["totals"]!["deckStaticPass"]! == 1);
            t["characters"]![0]!["Type"] = 3;
            var deck = Scan(t)["decks"]!.Single();
            Assert((bool)deck["SkillsParsed"]! && !(bool)deck["StaticPass"]!);
            t["decks"]![0]!["CostumeId2"]![0] = 99;
            deck = Scan(t)["decks"]!.Single();
            Assert(!(bool)deck["SkillsParsed"]! && deck["SkillIssues"]!.Single().ToString().Contains("99"));
        });
        check("逐击差分标出反击位置、实测 HP 和暴击分支", () =>
        {
            var hit = new Bd2Vacuum.Battle.Hit(2, 7, 4, 51, 3, false, 80, 100, 20, true);
            Assert(BattleDiff.Position(hit).Contains("效果 51 · 段号 3 · 反击"));
            var actual = JObject.FromObject(new { action = 2, actor = 7, target = 4, value = 80, before = 100, after = 20, critical = false });
            BattleDiff.CheckDamage(hit, actual);
            actual["after"] = 0;
            actual["critical"] = true;
            try { BattleDiff.CheckDamage(hit, actual); }
            catch (InvalidDataException e) when (e.Message.Contains("100 → 0") && e.Message.Contains("暴击")) { return; }
            throw new Exception("未报告逐击差异");
        });
        check("跨章节编队按章节和编队号隔离，同一阻塞按编队计数，缺失章节不计入分母", () =>
        {
            var t = Tables();
            t["schema"] = 2;
            t.Remove("pack");
            t["packs"] = JArray.FromObject(new[]
            {
                new { Id = 2, kind = "PackStory", status = "ok", count = 1 },
                new { Id = 3, kind = "PackChar", status = "ok", count = 1 },
                new { Id = 4, kind = "PackStory", status = "missing", count = 0 }
            });
            var decks = (JArray)t["decks"]!;
            decks[0]!["Pack"] = 2;
            var second = decks[0]!.DeepClone();
            second["Pack"] = 3;
            second["CostumeId2"]![0] = 99;
            decks.Add(second);
            var report = Scan(t);
            Assert(report["sources"]!.Count() == 2 && report["packs"]!.Count() == 3);
            Assert((int)report["totals"]!["decks"]! == 2 && (int)report["totals"]!["deckStaticPass"]! == 1);
            Assert((int)report["packCoverage"]![0]!["staticPass"]! == 1 &&
                (int)report["packCoverage"]![1]!["staticPass"]! == 0);
            var only = report["deckPriorities"]!.Single();
            Assert((int)only["soleBlockerDecks"]! == 1 && (string?)only["example"] == "3/1");
            Assert(!report["kindCoverage"]![0]!["priorities"]!.Any() && report["kindCoverage"]![1]!["priorities"]!.Any());
            t["packs"]![1]!["count"] = 0;
            try { Scan(t); }
            catch (InvalidDataException) { return; }
            throw new Exception("章节数量与编队数不符时应拒绝统计");
        });
        check("战斗表扫描保留来源信息，按效果号关联其他客户端的样本", () =>
        {
            var tables = Tables();
            var directory = TestFiles.CreateDirectory("battle-catalog");
            try
            {
                var sample = new JObject { ["gameMvid"] = Guid.NewGuid().ToString(), ["effects"] = tables["effects"] };
                File.WriteAllText(Path.Combine(directory, "sample.json"), sample.ToString());
                var report = JObject.FromObject(new BattleCatalog(tables).Report(directory));
                Assert((string?)report["gameMvid"] == (string?)tables["gameMvid"] &&
                    (string?)report["gameVersion"] == (string?)tables["gameVersion"]);
                Assert(report.SelectTokens("mechanisms[*].cases[*]").Any(file => (string?)file == "sample.json"));
            }
            finally { Directory.Delete(directory, true); }
        });
        check("战斗表可以缺少来源信息，未知格式仍拒绝扫描", () =>
        {
            var t = Tables();
            t.Remove("gameMvid");
            t.Remove("gameVersion");
            Assert(Scan(t)["decks"]!.Any());
            t["schema"] = 99;
            try { Scan(t); }
            catch (InvalidDataException) { return; }
            throw new Exception("未拒绝未知战斗表格式");
        });
    }

    private static JObject Scan(JObject tables) => JObject.FromObject(new BattleCatalog(tables).Report());

    private static JObject Tables()
    {
        // 使用野外样本的逐击伤害和沉默字段，以下主键与关联关系只用于测试。
        using var file = typeof(BattleCatalogTests).Assembly.GetManifestResourceStream("Battle.Support.json");
        using var reader = new StreamReader(file!);
        var actor = JObject.Parse(reader.ReadToEnd())["board"]!["red"]!["units"]![0]!;
        var skill = actor["skill"]!;
        skill["GroupId"] = 7;
        skill["BuffId"] = new JArray(1, 2);
        var effects = (JArray)actor["rules"]!["effects"]!;
        effects.Add(effects[0].DeepClone());
        for (int i = 0; i < effects.Count; i++)
        {
            effects[i]["Id"] = i + 1;
            effects[i]["BuffConditionId"] = effects[i]["BuffType"] = effects[i]["BuffMakerType"] = 0;
        }
        effects[2]["BuffValue"] = 5;
        return JObject.FromObject(new
        {
            schema = 1, gameVersion = "test", gameMvid = Guid.NewGuid().ToString(), pack = 1, missing = new JArray(),
            characters = new[] { new { Id = 5, Type = 2, UniqueCharId = 5, DefaultCostumeId = 11, Element = 1 } },
            costumes = new[] { 11, 12 }.Select(id => new { Id = id, UseUniqueCharId = 5, SkillGroupId = 7,
                AttackType = 1, AttackRange = 0, AttackRangeCount = 1, TargetType = 0, SpAttackAddCount = 1, NorSubAttackBuffId = 0 }),
            skills = new JArray(skill, new JObject { ["Id"] = 0, ["GroupId"] = 8 }),
            effects, fields = new JArray(), conditions = new JArray(), bursts = new JArray(),
            decks = new[] { new { Id = 1, CharId = new[] { 5 }, CostumeId = new[] { 11 }, CostumeId2 = new[] { 12 }, CostumeUseType = 0 } }
        });
    }

    private static void Assert(bool valid)
    {
        if (!valid) throw new Exception("战斗表统计不符");
    }
}
