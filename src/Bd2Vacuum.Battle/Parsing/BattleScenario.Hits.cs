using Newtonsoft.Json.Linq;

namespace Bd2Vacuum.Battle;

internal sealed partial class BattleScenario
{
    private sealed partial class SkillBuilder
    {
        private static DamageCondition ReadDamageCondition(JObject condition)
        {
            if ((int?)condition["LogicalType"] == 1 && (int?)condition["BuffId"] > 0 &&
                (int?)condition["BuffOverLapCount"] > 0 && !condition.Properties().Any(p =>
                    p.Name is not ("Id" or "BuffId" or "BuffOverLapCount" or "LogicalType") &&
                    (p.Value is JArray a ? a.Count > 0 : (int)p.Value != 0)))
            {
                return new DamageCondition
                {
                    RequiredEffect = (int)condition["BuffId"]!,
                    RequiredStacks = (int)condition["BuffOverLapCount"]!
                };
            }
            if ((int?)condition["LogicalType"] != 0 ||
                (int?)condition["MainTarget"] == 1 && (int?)condition["SubTarget"] == 1 ||
                condition.Properties().Any(p => p.Name is not ("Id" or "BuffGroup" or "ChainMultiple" or "ChainMore" or
                    "ChainLess" or "DebuffMore" or "Element" or "AttackType") &&
                    !(p.Name is "MainTarget" or "SubTarget" && (int)p.Value == 1) &&
                    (p.Value is JArray a ? a.Count > 0 : (int)p.Value != 0)))
                throw new NotSupportedException("未支持的条件伤害");
            return new DamageCondition
            {
                MainTarget = (int?)condition["MainTarget"] == 1 ? true : (int?)condition["SubTarget"] == 1 ? false : null,
                ChainMinimum = (int?)condition["ChainMore"] ?? 0,
                ChainMaximum = (int?)condition["ChainLess"] ?? 0,
                DebuffMinimum = (int?)condition["DebuffMore"] ?? 0,
                TargetAttackTypes = condition["AttackType"]?.Values<int>().ToArray() ?? [],
                TargetElements = condition["Element"]?.Values<int>().ToArray() ?? [],
                Multiple = (int)condition["ChainMultiple"]!,
                RequiredGroups = condition["BuffGroup"]!.Values<int>().ToArray(),
            };
        }

        private bool TryReplacement(JToken e, Effect value, int apply)
        {
            // 即死被条件直伤替换时，沿用直伤的逐段结算；未满足条件的目标走即死。
            if (!player && (string?)e["ClassType"] == "InstantDeath" && (int)e["SubType"]! == 1 &&
                (int)e["BuffTurn"]! == 0 && (int)e["BuffApplyType"]! == 0 &&
                e["alternate"] is JObject hit && (string?)hit["ClassType"] == "DotDamage" &&
                (int?)hit["Id"] == (int?)e["ConditionAddBuffId"] && (int?)hit["BuffTurn"] == 0 &&
                (int?)hit["SubType"] == 0 && (int?)hit["BuffApplyType"] == 0 && (int?)hit["ConditionAddBuffId"] == 0)
            {
                if (damage != null || e["condition"] is not JObject rule || (int?)hit["AddBuffId"] != 0 ||
                    (int?)hit["StatType"] is not (>= 1 and <= 4) || (int?)hit["OwnerType"] is not (0 or 1))
                    throw new NotSupportedException("未支持的即死替换条件");
                conditional = new ConditionalDeath(ReadDamageCondition(rule), OnMatch: false, Purge: true);
                damage = DirectDamage(hit);
                return true;
            }
            if (!player && apply == 0 && damage == null && (int?)e["AddBuffId"] == 0)
            {
                bool zone = (string?)e["ClassType"] == "DeathZone" && (int?)e["SubType"] == 0;
                if (zone)
                {
                    zoneTurns = (int?)e["BuffCountType"] switch
                    {
                        2 => -1, 0 when value.Duration >= 0 => value.Duration,
                        _ => throw new NotSupportedException("未支持的死亡区域计时")
                    };
                    if ((int?)e["ConditionAddBuffId"] == 0) return true;
                }
                if (e["alternate"] is JObject alt && (int?)alt["Id"] == (int?)e["ConditionAddBuffId"] &&
                    e["condition"] is JObject gate && (int?)alt["BuffApplyType"] == 0 &&
                    (int?)alt["ConditionAddBuffId"] == 0 && (int?)gate["LogicalType"] == 0)
                {
                    bool mainOnly = (int?)gate["MainTarget"] == 1 && gate.Properties().All(p =>
                        p.Name is "Id" or "MainTarget" || (p.Value is JArray a ? a.Count == 0 : (int)p.Value == 0));
                    if ((zone || (string?)e["ClassType"] is "StatBuff" or "BuffParent") &&
                        (string?)alt["ClassType"] == "DotDamage" && (int?)alt["BuffTurn"] == 0 &&
                        (int?)alt["StatType"] is >= 1 and <= 4 && (int?)alt["SubType"] == 0 && (int?)alt["AddBuffId"] == 0)
                    {
                        if (mainOnly && (zone || (string?)e["ClassType"] == "StatBuff"))
                        {
                            damageOnMain = true;
                            if (!zone)
                            {
                                var status = (JObject)e.DeepClone();
                                status["ConditionAddBuffId"] = 0;
                                hostile.Add(Mod(status) with { MainTarget = false });
                            }
                        }
                        else if (!zone && (string?)e["ClassType"] == "BuffParent" && (int?)e["SubType"] == 0 &&
                            value.Duration == 0 && gate["BuffGroup"] is JArray { Count: 1 } group)
                            damageGroup = (int)group[0];
                        else throw new NotSupportedException("未支持状态与直伤的目标条件");
                        damage = DirectDamage(alt);
                        return true;
                    }
                    if (mainOnly && (string?)e["ClassType"] == "DotDamage" && value.Duration == 0 &&
                        (int?)e["SubType"] is 0 or 1 && (string?)alt["ClassType"] is
                            "StatBuff" or "EnhancedDamage" or "ChainBuff" or "BuffParent" or "Aura")
                    {
                        var mod = Mod(alt);
                        if (mod.Kind == ModifierKind.Aura)
                        {
                            if (alt["aura"] is not JObject nested || (int?)nested["Id"] != (int?)alt["AddBuffId"] ||
                                (string?)nested["ClassType"] != "StatBuff")
                                throw new NotSupportedException("缺少目标光环子效果");
                            mod = mod with { Aura = new SkillAura(range, (int)skill["AttackRangeCount"]!, Mod(nested, true)) };
                        }
                        hostile.Add(mod with { MainTarget = true });
                        damageOnMain = false;
                        damage = DirectDamage(e);
                        trueDamage = (int?)e["SubType"] == 1;
                        return true;
                    }
                }
            }
            return false;
        }

        private void ReadDirectDamage(JToken e)
        {
            damage = DirectDamage(e);
            trueDamage = (int)e["SubType"]! is 1 or 11;
            if ((int)e["SubType"]! is 10 or 11 or 12) ratePerTarget = (double)e["MagicValue"]!;
            if ((int)e["SubType"]! == 60) ratePerSp = (double)e["MagicValue"]!;
            if ((int)e["SubType"]! == 40) ratePerRemainingSp = (double)e["MagicValue"]!;
            if ((int)e["ConditionAddBuffId"]! == 0) return;
            if (e["condition"] is not JObject condition || e["alternate"] is not JObject other ||
                (int)other["BuffTurn"]! != 0 ||
                (int)other["AddBuffId"]! != 0 || (int)other["ConditionAddBuffId"]! != 0 ||
                (int?)other["Id"] != (int?)e["ConditionAddBuffId"])
                throw new NotSupportedException("未支持的条件伤害");
            if ((string?)other["ClassType"] == "InstantDeath" && !player && (int)other["SubType"]! is 0 or 1)
            {
                conditional = new ConditionalDeath(ReadDamageCondition(condition), OnMatch: true, Purge: (int)other["SubType"]! == 1);
            }
            else if ((string?)other["ClassType"] == "DotDamage" &&
                (int)other["Id"]! == (int)e["ConditionAddBuffId"]! &&
                (int)other["SubType"]! is 0 or 1 or 2 or 10 or 12 or 30 or 51 or 70 or 80 or 90 &&
                (int)other["OwnerType"]! is 0 or 1 && (int)other["StatType"]! is >= 1 and <= 4 &&
                ((int)other["BuffApplyType"]! == 0 || player && (int)other["BuffApplyType"]! == 2 &&
                    (int)other["SubType"]! == 0 && (int?)condition["ChainMore"] >= 2))
            {
                // 条件替换发生在选定命中对象之后，替换表上的自身标记不会重新选敌。
                conditional = new ReplaceDamage(ReadDamageCondition(condition), DirectDamage(other),
                    (int)other["SubType"]! == 1, (int)other["SubType"]! is 10 or 12 ? (double)other["MagicValue"]! : 0);
            }
            else throw new NotSupportedException("未支持的条件伤害");
        }
    }
}
