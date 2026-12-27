using Bd2Vacuum.Battle;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Bd2Vacuum.Replay;

// 保留表主键、来源和每次引用。统计和诊断只在离线工具运行。
internal sealed class BattleCatalog
{
    internal sealed record Source(int Pack, int Deck, int Slot, int Character, int Primary, int Alternate, int UseType);
    internal sealed record Reference(string Path, int Id, string Mechanism);
    internal sealed record Diagnostic(string Scope, int Effect, string Reason);
    internal sealed record DeckResult(int Pack, int Deck, int[] Costumes, string[] SkillIssues, string[] Restrictions)
    {
        public bool SkillsParsed => SkillIssues.Length == 0;
        public bool StaticPass => SkillsParsed && Restrictions.Length == 0;
    }
    internal sealed record Variant(int Costume, string Side, int Group, int Level, int Burst, string Target,
        Reference[] Effects, string[] Whole, string[]? Opening, string[] Issues, string[] Review, Diagnostic[] Diagnostics)
    {
        public string Key => $"{Side}/{Costume}/{Group}/{Level}/{Burst}";
        public bool HasEffects => Effects.Any(e => !e.Path.StartsWith("击退", StringComparison.Ordinal));
    }

    private readonly JObject data;
    private readonly Dictionary<int, JObject> characters, costumes, effects, conditions, fields;
    private readonly ILookup<int, JObject> skills, bursts;
    private readonly List<Source> sources = [];
    private readonly List<Variant> variants = [];
    private readonly Dictionary<int, Skill> enemySkills = [];
    private readonly Dictionary<int, Modifier> persistent = [];

    private void Collect(Skill skill)
    {
        foreach (var variant in EffectIndex.Variants(skill))
            foreach (var effect in EffectIndex.Modifiers(variant))
                if (effect.Effect.Duration > 0) persistent.TryAdd(effect.Effect.Id, effect);
    }
    private readonly HashSet<int> objects = [];
    private readonly List<string> issues = [];
    private readonly HashSet<int> reached = [];
    private readonly HashSet<(int Group, int Level)> used = [];
    private readonly Dictionary<int, string> mechanisms = [];

    private int Pack(JToken deck) => (int?)data["schema"] == 1 ? (int)data["pack"]! :
        (int?)deck["Pack"] ?? throw new InvalidDataException("批量编队缺少章节号");
    private static int Id(JToken row) => (int)row["Id"]!;
    private static int Group(JToken row) => (int)row["GroupId"]!;
    private static int[] Ids(JToken row, string field) => row[field]!.Values<int>().ToArray();

    internal BattleCatalog(JObject input)
    {
        if ((int?)input["schema"] is not (1 or 2) || (string?)input["gameMvid"] != BattleScenario.Mvid ||
            (string?)input["gameVersion"] != "1218")
            throw new InvalidDataException("仅支持客户端 1218 的版本 1 或 2 战斗表采样");
        data = input;
        JObject[] Rows(string name)
        {
            if (data[name] is not JArray rows) throw new InvalidDataException($"采样缺少 {name}");
            return rows.Cast<JObject>().OrderBy(Id).ToArray();
        }
        characters = Rows("characters").ToDictionary(Id);
        costumes = Rows("costumes").ToDictionary(Id);
        effects = Rows("effects").ToDictionary(Id);
        conditions = Rows("conditions").ToDictionary(Id);
        fields = Rows("fields").ToDictionary(Id);
        skills = Rows("skills").ToLookup(Group);
        bursts = Rows("bursts").ToLookup(Group);
        var decks = Rows("decks");
        if ((int)data["schema"]! == 2)
        {
            var chapters = Rows("packs");
            var counts = decks.ToLookup(Pack);
            if (chapters.Length == 0 || chapters.Select(Id).Distinct().Count() != chapters.Length ||
                counts.Select(g => g.Key).Except(chapters.Select(Id)).Any())
                throw new InvalidDataException("章节清单缺失或章节号重复");
            foreach (var p in chapters)
            {
                int n = counts[Id(p)].Count();
                if (string.IsNullOrWhiteSpace((string?)p["kind"]) || n != (int?)p["count"] || (string?)p["status"] is not ("ok" or "empty" or "missing" or "error") ||
                    (n > 0) != ((string?)p["status"] == "ok"))
                    throw new InvalidDataException($"章节 {Id(p)} 的导出状态与编队数量不一致");
            }
        }
        var keys = new HashSet<(int, int)>();
        foreach (var deck in decks.OrderBy(Pack))
        {
            int pack = Pack(deck);
            if (!keys.Add((pack, Id(deck)))) throw new InvalidDataException($"章节 {pack} 内编队号 {Id(deck)} 重复");
            var actors = Ids(deck, "CharId");
            var first = Ids(deck, "CostumeId");
            var second = Ids(deck, "CostumeId2");
            if (actors.Length != first.Length || actors.Length != second.Length)
                issues.Add($"编队 {pack}/{Id(deck)} 的角色与服装列长度不一致");
            for (int i = 0; i < actors.Length; i++)
            {
                if (actors[i] <= 0) continue;
                var source = new Source(pack, Id(deck), i, actors[i], first.ElementAtOrDefault(i),
                    second.ElementAtOrDefault(i), (int)deck["CostumeUseType"]!);
                sources.Add(source);
                if (characters.TryGetValue(source.Character, out var owner) && (int)owner["Type"]! == 3)
                    objects.Add(source.Primary);
                if (!characters.ContainsKey(source.Character)) issues.Add($"编队 {pack}/{source.Deck}/{i} 缺少角色 {source.Character}");
                foreach (int id in new[] { source.Primary, source.Alternate })
                    if (id > 0 && !costumes.ContainsKey(id)) issues.Add($"编队 {pack}/{source.Deck}/{i} 缺少服装 {id}");
            }
        }
        foreach (var e in effects.Values) mechanisms.Add(Id(e), Mechanism(e));
        var byUnique = characters.Values.ToLookup(c => (int)c["UniqueCharId"]!);
        var defaults = characters.Values.ToLookup(c => (int)c["DefaultCostumeId"]!);
        var enemy = sources.SelectMany(s => new[] { s.Primary, s.Alternate }).ToHashSet();
        foreach (var c in costumes.Values)
        {
            int id = Id(c), key = (int)c["UseUniqueCharId"]!, group = (int)c["SkillGroupId"]!;
            var owners = defaults[id].Concat(key > 0 ? byUnique[key] : []).Select(r => (int)r["Type"]!).Distinct().ToArray();
            bool ally = owners.Any(t => t is 0 or 1), red = owners.Contains(2) || enemy.Contains(id);
            if (group <= 0 || !skills.Contains(group))
            {
                issues.Add($"服装 {id} " + (group <= 0 ? "未配置技能组" : $"缺少技能组 {group}"));
                continue;
            }
            foreach (var skill in skills[group])
            {
                if (ally) Scan(c, skill, "我方", bursts[id].ToArray());
                if (red) Scan(c, skill, "敌方", []);
                if (!ally && !red) Scan(c, skill, "未归类", bursts[id].ToArray());
            }
        }
        foreach (var group in bursts)
            if (!costumes.ContainsKey(group.Key)) issues.Add($"爆发组 {group.Key} 缺少服装");
    }

    private string Mechanism(JObject e)
    {
        string[] names = ["ClassType", "SubType", "BuffApplyType", "OwnerType", "StatType", "BuffTurn",
            "BuffCountType", "OverLapCount", "OverLapMax", "OverLapRedeucePerTurn", "BuffType", "BuffMakerType"];
        string key = string.Join("/", names.Select(n => e[n]?.ToString() ?? throw new InvalidDataException($"效果 {Id(e)} 缺少 {n}")));
        if ((string?)e["ClassType"] == "BuffGroupCancel")
            key += $"/移除组{e["BuffValue"]}/排除组{e["MagicValue"]}";
        int id = (int)e["BuffConditionId"]!;
        if (id <= 0) return key;
        if (!conditions.TryGetValue(id, out var condition)) return key + "/缺少条件";
        return key + "/" + string.Join(",", condition.Properties().Where(p => p.Name != "Id" &&
            (p.Value is JArray a ? a.Count > 0 : (int)p.Value != 0)).OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => p.Name + "=" + p.Value.ToString(Formatting.None)));
    }

    private static JObject Rules(JObject c)
    {
        var rules = new JObject
        {
            ["attackType"] = c["AttackType"], ["targetType"] = c["TargetType"], ["range"] = c["AttackRange"],
            ["rangeCount"] = c["AttackRangeCount"], ["spGain"] = c["SpAttackAddCount"]
        };
        if (c.Property("immunity") != null) rules["immunity"] = c["immunity"];
        return rules;
    }

    internal JObject BasicRules(int costumeId) => Rules(costumes[costumeId]);

    internal JObject Template(int costumeId, bool ally)
    {
        var costume = costumes[costumeId];
        var skill = skills[(int)costume["SkillGroupId"]!].SingleOrDefault(s => Id(s) == 0)
            ?? throw new InvalidDataException($"服装 {costumeId} 缺少 0 级技能");
        return Scan(costume, skill, ally ? "我方" : "敌方", ally ? bursts[costumeId].ToArray() : [], true);
    }

    private JObject Scan(JObject costume, JObject skill, string side, JObject[] levels, bool template = false)
    {
        int id = Id(costume);
        used.Add((Group(skill), Id(skill)));
        var errors = new List<string>();
        var refs = new List<Reference>();
        var stack = new HashSet<int>();

        // 遍历深层引用，但仅将准备快照实际提供的层级交给解析器。
        JObject? Visit(int effectId, string path, bool expand)
        {
            path += "/" + effectId;
            if (!effects.TryGetValue(effectId, out var row))
            {
                errors.Add(path + " 缺少效果");
                return null;
            }
            if (!stack.Add(effectId))
            {
                errors.Add(path + " 循环引用");
                return null;
            }
            reached.Add(effectId);
            refs.Add(new(path, effectId, mechanisms[effectId]));
            var e = (JObject)row.DeepClone();
            string kind = (string)e["ClassType"]!;
            int add = (int)e["AddBuffId"]!, alt = (int)e["ConditionAddBuffId"]!, condition = (int)e["BuffConditionId"]!;
            if (condition > 0 || alt > 0)
            {
                if (!conditions.TryGetValue(condition, out var rule)) errors.Add($"{path} 缺少条件 {condition}");
                else
                {
                    if (expand && alt > 0) e["condition"] = rule;
                    // 条件只检查状态存在性，不执行被检查的效果。
                    if ((int?)rule["BuffId"] is > 0 and var required && !effects.ContainsKey(required))
                        errors.Add($"{path} 条件 {condition} 缺少判定效果 {required}");
                }
            }
            if (alt > 0)
            {
                var child = Visit(alt, path + "/条件", false);
                if (expand && child != null) e["alternate"] = child;
            }
            if (add > 0)
            {
                var child = Visit(add, path + "/附加", false);
                string? name = kind switch
                {
                    "WoundedAddBuff" => "wounded", "Revival" => "revival", "Aura" => "aura", "KnockBack" => "collision",
                    "HitTargetBuffGroupCountAddBuff" or "BuffGroupCheckAddBuff" or "ChainAddBuff" or "BuffGroupCancel" => "counted", _ => null
                };
                if ((expand || kind == "Aura") && name != null && child != null) e[name] = child;
            }
            if (kind == "BattleAreaBuff")
            {
                var area = new JArray();
                foreach (int fieldId in new[] { (int)e["BuffValue"]!, (int)e["MagicValue"]! }.Where(n => n > 0))
                {
                    if (!fields.TryGetValue(fieldId, out var field)) errors.Add($"{path} 缺少场地 {fieldId}");
                    else if (Visit((int)field["BuffID"]!, $"{path}/场地{fieldId}方{field["TeamType"]}", false) is { } buff)
                        area.Add(new JObject { ["Id"] = fieldId, ["TeamType"] = field["TeamType"], ["effect"] = buff });
                }
                if (expand) e["fields"] = area;
            }
            if (kind == "Summon")
            {
                int actor = (int)e["BuffValue"]!;
                if (!characters.TryGetValue(actor, out var character)) errors.Add($"{path} 缺少召唤物 {actor}");
                else if (!costumes.TryGetValue((int)character["DefaultCostumeId"]!, out var pet))
                    errors.Add($"{path} 缺少召唤物服装 {character["DefaultCostumeId"]}");
                else if (skills[(int)pet["SkillGroupId"]!].SingleOrDefault(s => Id(s) == 0) is not { } action)
                    errors.Add($"{path} 缺少召唤物技能 {pet["SkillGroupId"]}/0");
                else
                {
                    string origin = $"{path}/召唤{actor}/服装{Id(pet)}/技能{Group(action)}.0";
                    var rules = Rules(pet);
                    rules["element"] = character["Element"];
                    rules["effects"] = Sequence(action, origin, true);
                    if ((int)pet["NorSubAttackBuffId"]! > 0 &&
                        Visit((int)pet["NorSubAttackBuffId"]!, origin + "/击退", false) is { } push)
                        rules["knockback"] = push;
                    if (expand) e["summon"] = new JObject { ["character"] = actor, ["costume"] = Id(pet),
                        ["skill"] = action, ["rules"] = rules, ["stats"] = character["stats"] };
                }
            }
            stack.Remove(effectId);
            return e;
        }

        JArray Sequence(JObject row, string path, bool expand)
        {
            var result = new JArray();
            int i = 0;
            foreach (int n in Ids(row, "BuffId"))
            {
                if (n > 0 && Visit(n, $"{path}[{i}]", expand) is { } e) result.Add(e);
                i++;
            }
            return result;
        }

        var rules = Rules(costume);
        if ((int)costume["NorSubAttackBuffId"]! > 0 &&
            Visit((int)costume["NorSubAttackBuffId"]!, "击退", true) is { } knockback)
            rules["knockback"] = knockback;
        rules["effects"] = Sequence(skill, "基础", true);
        var extras = new JArray();
        rules["bursts"] = extras;
        var unit = new JObject { ["id"] = 1, ["costume"] = id, ["skill"] = skill, ["rules"] = rules };
        if (side == "敌方" && objects.Contains(id)) unit["destructible"] = true;
        if (!template) Save(0);
        foreach (var level in levels)
        {
            var burst = (JObject)level.DeepClone();
            var additional = new JArray();
            int[] order = Ids(level, "BuffPriority"), ids = Ids(level, "BurstBuff");
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i] <= 0) continue;
                string timing = i >= order.Length ? "未知" : order[i] == 1 ? "前置" : "后置";
                if (Visit(ids[i], $"{timing}爆发{Id(level)}[{i}]", true) is { } buff) additional.Add(buff);
            }
            burst["effects"] = additional;
            extras.Add(burst);
            if (!template) Save(Id(level));
        }
        if (template && errors.Count > 0) throw new InvalidDataException(string.Join("、", errors));
        return unit;

        void Save(int burst)
        {
            var diagnostics = new HashSet<Diagnostic>();
            string[] Inspect(bool first)
            {
                if (side == "未归类") return ["阵营未确定"];
                var blocked = new HashSet<string>();
                var pets = new List<Skill>();
                var parsed = BattleScenario.Inspect(unit, side == "我方", first, (effect, reason) =>
                {
                    diagnostics.Add(new(first ? "首轮" : "整场", effect, reason));
                    string text = reason.Replace("角色 1 的", "");
                    if (effect > 0)
                    {
                        var e = effects[effect];
                        text = text.Replace($"效果 {effect} 的", "").Replace($"受击附加效果 {e["AddBuffId"]}", "受击附加效果");
                        string detail = (string?)e["ClassType"] == "StatBuff"
                            ? $" 属性{e["StatType"]} 施加{e["BuffApplyType"]} 来源{e["OwnerType"]}" : "";
                        text = $"{e["ClassType"]}.{e["SubType"]}{detail} · {text}";
                    }
                    blocked.Add(text);
                }, pets.Add);
                if (!first && blocked.Count == 0 && errors.Count == 0)
                {
                    Collect(parsed);
                    foreach (var pet in pets) Collect(pet);
                }
                if (side == "敌方" && Id(skill) == 0 && blocked.Count == 0 && errors.Count == 0)
                    enemySkills.Add(id, parsed);
                return blocked.Order(StringComparer.Ordinal).ToArray();
            }
            var review = new List<string>();
            foreach (var reference in refs)
            {
                var e = effects[reference.Id];
                if ((string?)e["ClassType"] == "BuffGroupCancel" &&
                    (reference.Path.Contains("/条件/") || reference.Path.Contains("/附加/")))
                    review.Add($"{reference.Path} 嵌套驱散需核对触发条件");
            }
            string target = $"{costume["AttackType"]}/{skill["MainTargetType"]}/{skill["TargetType"]}/{skill["AttackRange"]}/{skill["AttackRangeCount"]}/{skill["RepeatCount"]}/{skill["MainTargetValue"]}";
            variants.Add(new(id, side, Group(skill), Id(skill), burst, target, refs.ToArray(), Inspect(false),
                side == "我方" ? Inspect(true) : null, errors.ToArray(), review.ToArray(), diagnostics.ToArray()));
        }
    }

    private IEnumerable<DeckResult> Decks()
    {
        var enemies = variants.Where(v => v.Side == "敌方" && v.Level == 0).ToDictionary(v => v.Costume);
        var byDeck = sources.ToLookup(s => (s.Pack, s.Deck));
        foreach (var deck in data["decks"]!.OrderBy(Pack).ThenBy(Id))
        {
            var slots = byDeck[(Pack(deck), Id(deck))].ToArray();
            var ids = slots.SelectMany(s => new[] { s.Primary, s.Alternate }).Where(i => i > 0).Distinct().Order().ToArray();
            var missing = new List<string>();
            var constraints = new List<string>();
            if (slots.Length == 0 || slots.Any(s => s.Primary <= 0)) missing.Add("缺少主服装");
            if (deck["CharId"]!.Count() != deck["CostumeId"]!.Count() || deck["CharId"]!.Count() != deck["CostumeId2"]!.Count())
                missing.Add("编队列长度不一致");
            foreach (var slot in slots)
            {
                if (!characters.TryGetValue(slot.Character, out var character)) constraints.Add($"缺少角色 {slot.Character}");
                else if ((int)character["Type"]! == 3 && (!enemySkills.TryGetValue(slot.Primary, out var onDeath) ||
                    !BattleScenario.ValidDestruction(onDeath))) constraints.Add("未支持的可破坏物退场效果");
            }
            foreach (int id in ids)
            {
                if (!enemies.TryGetValue(id, out var v)) { missing.Add($"服装 {id} 缺少 0 级技能"); continue; }
                if (!v.HasEffects) missing.Add($"服装 {id} 无技能效果");
                foreach (string error in v.Whole.Concat(v.Issues)) missing.Add($"服装 {id} · {error}");
            }
            yield return new(Pack(deck), Id(deck), ids, missing.ToArray(), constraints.Distinct().ToArray());
        }
    }

    private static IEnumerable<object> DeckPriorities(IEnumerable<DeckResult> decks)
    {
        var failures = decks.SelectMany(d =>
        {
            // 同一编队中多套服装可能被同一机制限制，按编队去重。
            var reasons = d.Restrictions.Concat(d.SkillIssues.Select(s =>
                s.StartsWith("服装 ", StringComparison.Ordinal) && s.Contains(" · ")
                    ? s[(s.IndexOf(" · ", StringComparison.Ordinal) + 3)..] : s)).Distinct().ToArray();
            return reasons.Select(reason => (reason, d.Pack, d.Deck, sole: reasons.Length == 1));
        });
        return failures.GroupBy(x => x.reason).Select(g => new
        {
            reason = g.Key, decks = g.Count(), packs = g.Select(x => x.Pack).Distinct().Count(),
            soleBlockerDecks = g.Count(x => x.sole), example = $"{g.First().Pack}/{g.First().Deck}"
        }).OrderByDescending(g => g.soleBlockerDecks).ThenByDescending(g => g.decks);
    }

    private static bool Classified(Variant v) => v.Side != "未归类" && v.HasEffects && v.Issues.Length == 0;

    internal int GeneratedFailures { get; private set; }

    internal object ParsingCoverage()
    {
        var rows = variants.Where(Classified).ToArray();
        var extra = effects.Values.Where(e => !persistent.ContainsKey(Id(e)) &&
            (BattleScenario.Permanent(e) || (int?)e["BuffTurn"] > 0 &&
                (string?)e["ClassType"] != "KnockBack" && !reached.Contains(Id(e)))).ToArray();
        var all = persistent.Values.ToList();
        var unsupported = new Dictionary<int, string>();
        foreach (var e in extra)
        {
            try
            {
                var row = e;
                if (BattleScenario.Permanent(e) && (int?)e["AddBuffId"] is > 0 and var child)
                {
                    if (!effects.TryGetValue(child, out var nested))
                        throw new NotSupportedException($"缺少永久附加效果 {child}");
                    row = (JObject)e.DeepClone();
                    row[(string?)e["ClassType"] == "ChainAddBuff" ? "counted" : "wounded"] = nested;
                }
                all.Add(BattleScenario.IsolatedModifier(row));
            }
            catch (NotSupportedException ex) { unsupported.Add(Id(e), ex.Message); }
        }
        var generated = BattleAudit.Generate(all);
        foreach (var item in unsupported) generated.Errors.Add(item.Key, item.Value);
        GeneratedFailures = generated.Errors.Count;
        var candidates = effects.Values.Where(e => (int?)e["BuffTurn"] > 0 || (int?)e["BuffCountType"] == 3 || BattleScenario.Permanent(e));
        return new
        {
            variants = variants.Count, eligible = rows.Length, parsed = rows.Count(v => v.Whole.Length == 0),
            review = rows.Count(v => v.Whole.Length == 0 && v.Review.Length != 0),
            bySide = rows.GroupBy(v => v.Side).Select(g => new { side = g.Key,
                eligible = g.Count(), parsed = g.Count(v => v.Whole.Length == 0) }),
            effects = effects.Count,
            stacked = effects.Values.Count(e => (int?)e["OverLapMax"] > 1),
            generated = new { cases = persistent.Count + extra.Length, unreferenced = extra.Count(e => !reached.Contains(Id(e))),
                permanent = extra.Count(BattleScenario.Permanent),
                passed = persistent.Count + extra.Length - generated.Errors.Count,
                verifiedIds = generated.Passed.Count, errors = generated.Errors },
            groups = candidates.GroupBy(e => new { type = (string?)e["ClassType"], sub = (int?)e["SubType"],
                count = (int?)e["BuffCountType"], stackable = (int?)e["OverLapMax"] > 0 })
                .Select(g => new { rule = g.Key, rows = g.Count(), example = Id(g.First()),
                    referenced = g.Count(e => reached.Contains(Id(e))), verified = g.Count(e => generated.Passed.Contains(Id(e))),
                    untested = g.Select(Id).Where(id => !generated.Passed.Contains(id)).Order() })
        };
    }

    internal object Report(string? caseDirectory = null)
    {
        var rows = variants.ToArray();
        var decks = Decks().ToArray();
        var byPack = decks.ToLookup(d => d.Pack);
        var kinds = data["packs"]?.ToDictionary(Id, p => (string)p["kind"]!);
        var referenced = rows.SelectMany(v => v.Effects.Select(e => (Row: v, Effect: e))).ToLookup(x => x.Effect.Mechanism);
        var allSkills = skills.SelectMany(g => g).ToArray();
        var candidates = rows.Where(Classified).ToArray();
        var blocked = candidates.Where(v => v.Whole.Length > 0).ToArray();
        var samples = new Dictionary<int, HashSet<string>>();
        if (caseDirectory != null)
        {
            foreach (string file in Directory.EnumerateFiles(caseDirectory, "*.json", SearchOption.AllDirectories).Order())
            {
                var sample = JObject.Parse(File.ReadAllText(file));
                if (sample["gameMvid"] != null && (string?)sample["gameMvid"] != BattleScenario.Mvid) continue;
                foreach (var e in sample.Descendants().OfType<JObject>().Where(e => e["ClassType"] != null && e["Id"] != null))
                {
                    if (!samples.TryGetValue(Id(e), out var files)) samples[Id(e)] = files = [];
                    files.Add(Path.GetRelativePath(caseDirectory, file).Replace('\\', '/'));
                }
            }
        }
        var combinations = rows.GroupBy(v => v.Side + "/" + v.Target + "/" + string.Join(";", v.Effects
            .Where(e => !e.Path.StartsWith("击退", StringComparison.Ordinal))
            .OrderBy(e => e.Path.StartsWith("前置", StringComparison.Ordinal) ? 0 :
                e.Path.StartsWith("基础", StringComparison.Ordinal) ? 1 : 2)
            .Select(e => string.Join("/", e.Path.Split('/').Where((_, i) => i % 2 == 0)) + ":" + e.Mechanism)));
        return new
        {
            gameVersion = data["gameVersion"], gameMvid = data["gameMvid"], pack = data["pack"],
            packs = data["packs"],
            packCoverage = byPack.Select(g => new { pack = g.Key, decks = g.Count(), skillsParsed = g.Count(d => d.SkillsParsed),
                staticPass = g.Count(d => d.StaticPass) }),
            deckPriorities = DeckPriorities(decks),
            kindCoverage = decks.GroupBy(d => kinds?[d.Pack] ?? "单章节").Select(g => new
            {
                kind = g.Key, packs = g.Select(d => d.Pack).Distinct().Count(), decks = g.Count(),
                skillsParsed = g.Count(d => d.SkillsParsed), staticPass = g.Count(d => d.StaticPass),
                priorities = DeckPriorities(g)
            }),
            scope = "公共表与已读取的章节编队。按服装、阵营、技能等级和累计爆发统计。静态解析排除无技能效果、未归类和引用异常项。未核对搜索与结算。",
            verification = "未实测。样本仅按效果号关联，不能证明存在对应断言或实机一致。",
            missing = data["missing"], issues, sources, decks,
            totals = new
            {
                characters = characters.Count, costumes = costumes.Count, skills = allSkills.Length, effects = effects.Count,
                missingImmunity = costumes.Values.Count(c => c.Property("immunity") == null),
                bursts = data["bursts"]!.Count(), conditions = conditions.Count, fields = fields.Count, decks = data["decks"]!.Count(),
                deckSkillsParsed = decks.Count(d => d.SkillsParsed), deckStaticPass = decks.Count(d => d.StaticPass),
                reachableSkills = used.Count, reachableEffects = reached.Count, variants = rows.Length,
                noEffects = rows.Count(v => !v.HasEffects), unknownSide = rows.Count(v => v.Side == "未归类"),
                invalidReferences = rows.Count(v => v.Issues.Length > 0),
                classifiedComplete = candidates.Length, wholeParsed = candidates.Length - blocked.Length,
                parsedWithReview = candidates.Count(v => v.Whole.Length == 0 && v.Review.Length > 0),
                openingCandidates = candidates.Count(v => v.Opening != null), openingParsed = candidates.Count(v => v.Opening is { Length: 0 })
            },
            unreferencedSkills = allSkills.Where(s => !used.Contains((Group(s), Id(s)))).Select(s => new { group = Group(s), level = Id(s) }),
            unreferencedEffects = effects.Keys.Except(reached).Order(),
            targetFields = "AttackType/MainTargetType/TargetType/AttackRange/AttackRangeCount/RepeatCount/MainTargetValue",
            mechanismFields = "ClassType/SubType/BuffApplyType/OwnerType/StatType/BuffTurn/BuffCountType/OverLapCount/OverLapMax/OverLapRedeucePerTurn/BuffType/BuffMakerType/驱散组/条件",
            mechanisms = mechanisms.GroupBy(p => p.Value).Select(g =>
            {
                var hits = referenced[g.Key];
                return new { mechanism = g.Key, records = g.Count(), reachable = g.Count(p => reached.Contains(p.Key)),
                    costumes = hits.Select(x => x.Row.Costume).Distinct().Count(), example = hits.FirstOrDefault().Effect?.Id ?? g.First().Key,
                    variant = hits.FirstOrDefault().Row?.Key,
                    cases = g.Where(p => samples.ContainsKey(p.Key)).SelectMany(p => samples[p.Key]).Distinct().Order(),
                    wholeParsedCostumes = hits.Where(x => x.Row.HasEffects && x.Row.Issues.Length == 0 && x.Row.Whole.Length == 0)
                        .Select(x => x.Row.Costume).Distinct().Count(),
                    openingParsedCostumes = hits.Where(x => x.Row.HasEffects && x.Row.Issues.Length == 0 && x.Row.Opening is { Length: 0 })
                        .Select(x => x.Row.Costume).Distinct().Count() };
            }).OrderByDescending(g => g.costumes),
            combinations = combinations.Select(g => new { signature = g.Key, costumes = g.Select(v => v.Costume).Distinct().Count(),
                count = g.Count(), example = g.First().Key }).OrderByDescending(g => g.costumes),
            priorities = blocked.SelectMany(v => v.Whole.Select(reason => (reason, v))).GroupBy(x => (x.v.Side, x.reason))
                .Select(g => new { side = g.Key.Side, g.Key.reason, costumes = g.Select(x => x.v.Costume).Distinct().Count(),
                    soleBlockerCostumes = g.Where(x => x.v.Whole.Length == 1).Select(x => x.v.Costume).Distinct().Count(),
                    example = g.First().v.Key }).OrderByDescending(g => g.soleBlockerCostumes).ThenByDescending(g => g.costumes),
            jointBlockers = blocked.GroupBy(v => (v.Side, reasons: string.Join(" | ", v.Whole)))
                .Select(g => new { side = g.Key.Side, g.Key.reasons, costumes = g.Select(v => v.Costume).Distinct().Count(), example = g.First().Key })
                .OrderByDescending(g => g.costumes),
            variants = rows
        };
    }
}
