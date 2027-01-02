using Newtonsoft.Json.Linq;

namespace Bd2Vacuum.Battle;

internal sealed record Preparation(BattleScenario Scenario, int Turn, Dictionary<int, JToken> Roster,
    Dictionary<(int Actor, int Costume), int> History, List<Buff> Active, Modifier[] External,
    Dictionary<(int Actor, int Costume), int> Reductions, Dictionary<int, JToken> Observed, RetiredCaster[] Retired)
{
    internal Encounter Build(bool allowBurst = true) => Scenario.Encounter(Turn, History, Active, allowBurst, this);

    internal void CheckStats(Encounter battle)
    {
        if (Observed.Count == 0) return;
        var restored = BattleSequence.Initial(battle).Units.ToDictionary(u => u.Id);
        foreach (var pair in Observed)
        {
            var unit = restored[pair.Key];
            bool Diff(string name, double value) => (double?)pair.Value[name] is not double actual ||
                !(Math.Abs(actual - value) <= 0.000001);
            if (Diff("CST_PHYSICALDAMAGE", unit.Physical) || Diff("CST_MAGICDAMAGE", unit.Magic) ||
                Diff("CST_PHYSICALDEFENSE", unit.Defense) || Diff("CST_MAGICDEFENSE", unit.MagicDefense) ||
                Diff("CST_CRITICALCHANCE", unit.CritChance) || Diff("CST_CRITICALDAMAGERATE", unit.CritDamage) ||
                Diff("CST_ELEMENT_DAMAGE", unit.ElementDamage) || Diff("CST_ELEMENT_RESISTANCE", unit.Resistance))
                throw new NotSupportedException($"角色 {unit.Id} 的持续效果与实战属性不符");
        }
    }
}

internal sealed partial class BattleScenario
{
    private static RetiredCaster ReadRetired(JToken u)
    {
        bool ally = (bool?)u["pet"] == true;
        bool spawned = (bool?)u["spawned"] == true;
        if ((ally ? 1 : 0) + (spawned ? 1 : 0) + (Destructible(u) ? 1 : 0) != 1 ||
            (int?)u["character"] is not > 0 || (int?)u["costume"] is not > 0 || u["skill"] is not JObject ||
            u["rules"] is not JObject || u["stats"] is not JObject)
            throw new NotSupportedException("退场单位缺少来源配置");
        var unit = WithCombatStats(u, OpeningReader.ReadFighter(u, -1), ally);
        var skill = unit.OnDestroyed ?? Ability(u, ally, unit.Id);
        return new RetiredCaster(unit, skill, (int)u["battleId"]!, (int)u["character"]!);
    }

    // 每次读取独立规范化，保留输入快照供对照和其他求解选项复用。
    internal Preparation ReadPreparation(int turn)
    {
        var copy = (JObject)data.DeepClone();
        var external = new Dictionary<int, Modifier>();
        var reductions = new Dictionary<(int, int), int>();
        var observed = new Dictionary<int, JToken>();
        var roster = copy["blue"]!["units"]!.Concat(copy["red"]!["units"]!).ToDictionary(u => (int)u["id"]!);
        var history = new Dictionary<(int Actor, int Costume), int>();
        var active = new List<Buff>();
        var retired = new Dictionary<int, RetiredCaster>();
        if (turn > 1 || roster.Values.Any(u => u["buffs"]!.Any() || u["skillTurns"]?.Any() == true))
        {
            // 同一角色的备用服装独立冷却。局部编号只在这份快照内有效。
            var ids = roster.Where(p => (int?)p.Value["battleId"] > 0)
                .ToDictionary(p => (int)p.Value["battleId"]!, p => p.Key);
            if (copy["retired"] is JArray sources)
            {
                RemoveNullFields(sources);
                foreach (var source in sources)
                {
                    int local = (int?)source["id"] ?? 0, number = (int?)source["battleId"] ?? 0;
                    if (local <= 0 || number <= 0 || roster.ContainsKey(local) || retired.ContainsKey(local) ||
                        !ids.TryAdd(number, local))
                        throw new NotSupportedException("退场单位的来源编号缺失或冲突");
                    retired.Add(local, ReadRetired(source));
                }
            }
            foreach (var u in roster.Values)
            {
                int id = (int)u["id"]!;
                if (u["buffs"]!.Any())
                {
                    if (u["baseStats"] is not JObject basis)
                        throw new NotSupportedException("盘面仍有持续效果，缺少基础属性");
                    foreach (var b in u["buffs"]!)
                    {
                        int source = (int?)b["sourceUnit"] ?? 0;
                        if ((int?)b["source"] is > 0 and var battleId)
                        {
                            if (!ids.TryGetValue(battleId, out int recorded) || source != 0 && recorded != source)
                                throw new NotSupportedException($"持续效果 {b["id"]} 的来源编号与盘面不符");
                            source = recorded;
                        }
                        if (retired.TryGetValue(source, out var removed))
                        {
                            if ((int?)b["source"] != removed.BattleId ||
                                (int?)b["sourceBurst"] is > 0 and var level && !removed.Skill.Alternatives.Append(removed.Skill)
                                    .Any(s => ((int?)b["sourceCostume"] is not > 0 || (int?)b["sourceCostume"] == s.Costume) &&
                                        level <= s.Bursts.Length))
                                throw new NotSupportedException($"持续效果 {b["id"]} 的退场来源不符");
                        }
                        else if (source <= 0 || !roster.ContainsKey(source))
                            throw new NotSupportedException($"无法确认持续效果 {b["id"]} 的来源");
                        if ((string?)b["type"] == "Dodge" && b["dodges"] == null)
                            throw new NotSupportedException($"持续效果 {b["id"]} 缺少成功闪避次数");
                        if (b["external"] is JObject config)
                        {
                            if ((int?)config["Id"] != (int?)b["id"] || (string?)config["ClassType"] != (string?)b["type"])
                                throw new NotSupportedException("持续效果与来源配置不符");
                            var mod = ExternalModifier(config);
                            external[mod.Effect.Id] = mod;
                        }
                        active.Add(ReadBuff(b, source, id));
                    }
                    observed.Add(id, u["stats"]!);
                    u["stats"] = basis;
                    u["buffs"] = new JArray();
                }
                if (u["skillTurns"] is not JObject records)
                    throw new NotSupportedException($"角色 {id} 缺少技能使用记录，无法核对冷却");
                foreach (var entry in records.Properties())
                    history.Add((id, int.Parse(entry.Name)), (int)entry.Value);
                if (u["cooldownReductions"] is JObject saved)
                    foreach (var item in saved.Properties())
                    {
                        var key = (id, int.Parse(item.Name));
                        if (history.ContainsKey(key) && (int)item.Value > 0) reductions.Add(key, (int)item.Value);
                    }
                u["skillTurns"] = new JObject();
            }
        }
        return new Preparation(new BattleScenario(copy) { Formation = Formation }, turn, roster, history, active,
            external.Values.ToArray(), reductions, observed, retired.Values.ToArray());
    }

    internal static Buff ReadBuff(JToken b, int source, int target)
    {
        int id = (int)b["id"]!;
        if ((long?)b["maxShield"] > 0 && (long?)b["shield"] == null)
            throw new NotSupportedException($"角色 {target} 缺少护盾剩余值");
        int raw = (int)b["stacks"]!;
        int? effective = (int?)b["effectiveStacks"];
        int stacks = effective ?? raw;
        double total = (double)b["value"]!;
        // 旧快照只保存合计值，按未超上限的层数拆分，之后仍须与技能配置匹配。
        double rate = (double?)b["perStack"] ?? total / Math.Max(1, stacks);
        if (effective is <= 0 || raw < 0 || !(Math.Abs(rate * Math.Max(1, stacks) - total) <= 0.000001))
            throw new NotSupportedException($"持续效果 {id} 的倍率与层数不符");
        int elapsed = (int)b["elapsed"]!, duration = (int)b["duration"]!;
        if (elapsed < 0 || (int?)b["dodges"] < 0 || (int?)b["sourceBurst"] < 0)
            throw new NotSupportedException($"持续效果 {id} 的计数或爆发档位无效");
        return new Buff(new Effect(id, 0, rate, duration), source, target, elapsed, stacks,
            (long?)b["shield"] ?? 0, TargetCount: (int?)b["targetCount"] ?? 0,
            Dodges: (int?)b["dodges"] ?? 0, MaxShield: (long?)b["maxShield"] ?? 0)
        {
            RawStacks = effective.HasValue ? raw : null, SourceCostume = (int?)b["sourceCostume"], SourceBurst = (int?)b["sourceBurst"]
        };
    }
}
