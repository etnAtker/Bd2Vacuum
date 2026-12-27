using Newtonsoft.Json.Linq;

namespace Bd2Vacuum.Battle;

internal static class OpeningReader
{
    internal static Opening Read(JToken ready)
    {
        var board = ready["board"]!;
        var blue = board["blue"]!;
        var red = board["red"]!;
        var allies = blue["units"]!.ToDictionary(u => (int)u["id"]!);
        var order = blue["order"]!.Values<int>().ToArray();
        if (order.Length != allies.Count || !order.OrderBy(i => i).SequenceEqual(allies.Keys.OrderBy(i => i)))
            throw new InvalidDataException("首回合出手队列与角色不一致");
        if (order.SkipLast(1).Any(id => (int)allies[id]["action"]! != -1))
            throw new NotSupportedException("仅支持连续击退，末位可释放一次技能");
        var rules = new Rules((int)ready["width"]!, (int)ready["cells"]!, (int)ready["maxSp"]!,
            (long)ready["minDamage"]!, (double)ready["chainRate"]!, (double)ready["hpLimit"]!);
        return new Opening(rules, allies.Values.Select(u => Unit(u)).ToArray(), red["units"]!.Select(u => Unit(u)).ToArray(),
            (int)blue["sp"]!, (int)red["sp"]!, order.Select(id => Command(allies[id])).ToArray());
    }

    internal static Fighter Unit(JToken u, int? cell = null)
    {
        if (u["buffs"]!.Any() || u["skillTurns"]!.Any())
            throw new NotSupportedException("仅支持无初始效果和技能记录的开局");
        return ReadFighter(u, cell ?? (int)u["cell"]!);
    }

    internal static Fighter ReadFighter(JToken u, int cell)
    {
        var s = u["stats"]!;
        return new Fighter((int)u["id"]!, cell, (long)u["hp"]!, (long)u["maxHp"]!,
            (int)u["chain"]!, (int)u["rules"]!["element"]!, (double)s["CST_PHYSICALDAMAGE"]!,
            (double)s["CST_MAGICDAMAGE"]!, (double)s["CST_PHYSICALDEFENSE"]!, (double)s["CST_MAGICDEFENSE"]!,
            (double)s["CST_ELEMENT_DAMAGE"]!, (double)s["CST_ELEMENT_RESISTANCE"]!)
        {
            Immunities = Immunities(u["rules"]!),
            BasePhysical = (double?)u["baseStats"]?["CST_PHYSICALDAMAGE"],
            BaseMagic = (double?)u["baseStats"]?["CST_MAGICDAMAGE"]
        };
    }

    internal static ImmunityRule[] Immunities(JToken rules)
    {
        var result = new List<ImmunityRule>();
        void Read(JToken? row, int? costume)
        {
            if (row == null || row.Type == JTokenType.Null) return;
            if (row is not JObject || row["BuffClassType"] is not JArray { Count: > 0 } classes ||
                row["BuffSubType"] is not JArray types || row["BuffGroupType"] is not JArray groups ||
                classes.Count != types.Count || classes.Count != groups.Count)
                throw new NotSupportedException("免疫组配置不完整");
            for (int i = 0; i < classes.Count; i++)
            {
                if (classes[i].Type != JTokenType.String || types[i].Type != JTokenType.Integer || groups[i].Type != JTokenType.Integer)
                    throw new NotSupportedException("免疫组条目无效");
                result.Add(new ImmunityRule(costume, (string)classes[i]!, (int)types[i], (int)groups[i]));
            }
        }
        Read(rules["immunity"], null);
        if (rules["reservations"] is JArray reservations)
            foreach (var r in reservations)
                if (r["alternate"] is JObject alt && alt["basic"] is JObject basic)
                    Read(basic["immunity"], (int)r["costume"]!);
        return result.ToArray();
    }

    private static bool Skip(JToken source) => (int)source switch
    {
        0 => false, 1 => true, _ => throw new NotSupportedException($"未知选敌类型 {source}")
    };

    internal static Move Push(int id, JToken rules)
    {
        var k = rules["knockback"];
        if ((string?)k?["ClassType"] != "KnockBack" || (int)k["ConditionAddBuffId"]! != 0 ||
            (int)k["OwnerType"]! != 0 || (int)rules["rangeCount"]! != 1)
            throw new NotSupportedException("仅支持单体无条件击退");
        return new Move(id, Skip(rules["targetType"]!), (int)rules["attackType"]! == 1,
            BattleScenario.Value(k) with { Duration = 0 },
            (int)k["SubType"]!, (int)k["BuffTurn"]!, (int)rules["spGain"]!, CrashRate: (double?)k["MagicValue"] ?? 0);
    }

    internal static Move Command(JToken u, int? selected = null)
    {
        int id = (int)u["id"]!, action = selected ?? (int)u["action"]!;
        var rules = u["rules"]!;
        bool magic = (int)rules["attackType"]! switch
        {
            0 => false, 1 => true, _ => throw new NotSupportedException("未知攻击类型")
        };
        if ((double)u["stats"]!["CST_CRITICALCHANCE"]! != 0 || selected == null && (int)u["burst"]! != 0)
            throw new NotSupportedException($"角色 {id} 存在暴击概率或爆发");
        if (action == -1) return Push(id, rules);

        var skill = u["skill"]!;
        if (action <= 0 || action != (int)u["costume"]! || (int)skill["MainTargetType"]! != 0)
            throw new NotSupportedException($"角色 {id} 的普通攻击、切换服装或特殊主目标未实现");
        Effect? direct = null, dot = null, revival = null;
        int cooldown = 0, stacks = 0;
        foreach (var e in rules["effects"]!)
        {
            // 仅接受以已有 Buff 组为唯一条件的替换。开局无 Buff，且首个技能之前只允许击退。
            if ((int)e["ConditionAddBuffId"]! != 0)
            {
                var c = (JObject)e["condition"]!;
                if (c["BuffGroup"] is not JArray { Count: > 0 } || c.Properties().Any(p =>
                    p.Name is not ("Id" or "BuffGroup" or "LogicalType") &&
                    (p.Value is JArray a ? a.Count != 0 : (int)p.Value != 0)))
                    throw new NotSupportedException($"效果 {e["Id"]} 含未支持的替换条件");
            }
            var effect = BattleScenario.Value(e);
            switch ((e["ClassType"]!.ToString(), (int)e["BuffApplyType"]!, (int)e["SubType"]!))
            {
                case ("DotDamage", 0, 0) when (int)e["OwnerType"]! == 0 && (int)e["AddBuffId"]! == 0:
                    if (effect.Duration == 0 && direct == null) direct = effect;
                    else if (effect.Duration > 0 && dot == null)
                    {
                        dot = effect;
                        stacks = (int?)e["OverLapCount"] ?? 0;
                    }
                    else throw new NotSupportedException("存在多组同类伤害");
                    break;
                case ("Revival", 2, 0) when revival == null && effect.Duration > 0:
                    revival = effect;
                    break;
                case ("CoolTimeChange", 2, 0) when cooldown == 0 && effect.Rate != 0:
                    cooldown = (int)effect.Rate;
                    break;
                default: throw new NotSupportedException($"未支持技能效果 {e["ClassType"]} #{effect.Id}");
            }
        }
        return new Move(id, Skip(skill["TargetType"]!), magic, direct ?? throw new NotSupportedException("技能没有直接伤害"),
            Range: (int)skill["AttackRange"]!, Radius: (int)skill["AttackRangeCount"]!, Repeats: (int)skill["RepeatCount"]!,
            Dot: dot, Revival: revival, CooldownChange: cooldown, Costume: action, DotStacks: stacks);
    }
}
