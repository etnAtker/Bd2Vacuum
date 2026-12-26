using Newtonsoft.Json.Linq;

namespace Bd2Vacuum.Battle;

internal sealed partial class BattleScenario
{
    // 目标由原效果决定。空标记只起条件开关作用，有持续时间的标记仍参与分组和驱散。
    private static Modifier EnemyCondition(JToken effect)
    {
        if (effect["condition"] is not JObject rule || effect["alternate"] is not JObject child ||
            (int?)child["Id"] != (int?)effect["ConditionAddBuffId"] || (int?)child["ConditionAddBuffId"] != 0 ||
            (int?)child["AddBuffId"] != 0 || (int?)effect["AddBuffId"] != 0 ||
            (int?)rule["LogicalType"] is not (0 or 1))
            throw new NotSupportedException("条件状态缺少有效的替换配置");
        var keys = rule.Properties().Where(p => p.Name is not ("Id" or "LogicalType" or "BuffOverLapCount") &&
            (p.Value is JArray a ? a.Count > 0 : (int)p.Value != 0)).ToArray();
        int stacks = (int?)rule["BuffOverLapCount"] ?? 0;
        if (keys.Length != 1 || (keys[0].Name == "BuffId") != (stacks > 0))
            throw new NotSupportedException("未支持的组合状态条件");
        Modifier Gate(Modifier m)
        {
            var value = keys[0].Value;
            return keys[0].Name switch
            {
                "MainTarget" or "SubTarget" when (int)value == 1 && (int?)effect["BuffApplyType"] == 0 =>
                    m with { MainTarget = keys[0].Name == "MainTarget" },
                "BuffGroup" when value is JArray groups =>
                    m with { WhenGroups = groups.Values<int>().ToArray(), RequireAllGroups = (int?)rule["LogicalType"] == 1 },
                "AttackType" when value is JArray { Count: 1 } types && (int)types[0] is 0 or 1 =>
                    m with { TargetMagic = (int)types[0] == 1 },
                "Element" when value is JArray { Count: 1 } elements => m with { TargetElement = (int)elements[0] },
                "BuffMore" => m with { BuffMinimum = (int)value },
                "DebuffMore" => m with { DebuffMinimum = (int)value },
                "ChainMore" => m with { ChainMinimum = (int)value },
                "BuffId" => m with { RequiredEffect = (int)value, RequiredStacks = stacks },
                _ => throw new NotSupportedException($"未支持的状态条件 {keys[0].Name}")
            };
        }
        static bool Empty(JToken e) => (string?)e["ClassType"] == "BuffParent" && (int?)e["SubType"] == 5 ||
            (int?)e["BuffTurn"] == 0 &&
            ((string?)e["ClassType"] == "BuffParent" && (int?)e["SubType"] is 0 or 8 ||
                (string?)e["ClassType"] is "StatBuff" or "ChainBuff" or "Barrier" &&
                (int?)e["StatType"] == 0 && (double?)e["BuffValue"] == 0);
        static Modifier Status(JToken e)
        {
            if ((string?)e["ClassType"] == "DotDamage" && (int?)e["BuffTurn"] == 0)
                throw new NotSupportedException("状态与瞬时伤害互换");
            return Mod(e);
        }
        if (Empty(effect)) return Gate(Status(child));
        var primary = (JObject)effect.DeepClone();
        primary["ConditionAddBuffId"] = 0;
        var status = Status(primary);
        return Empty(child) ? Gate(status) with { InvertCondition = true }
            : status with { Replacement = Gate(Status(child)) };
    }
}
