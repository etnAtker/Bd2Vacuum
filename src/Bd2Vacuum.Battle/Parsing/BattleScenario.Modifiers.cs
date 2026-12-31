using Newtonsoft.Json.Linq;

namespace Bd2Vacuum.Battle;

internal sealed partial class BattleScenario
{
    internal static Effect Value(JToken e) => new((int)e["Id"]!, (int)e["StatType"]!, (double)e["BuffValue"]!, (int)e["BuffTurn"]!)
        {
            ClassType = (string?)e["ClassType"], SubType = (int?)e["SubType"] ?? 0, CountType = (int?)e["BuffCountType"] ?? 0,
            Groups = (string?)e["ClassType"] is "KnockBack" or "DotDamage" or "HitCountReactiveBuff" ? e["groups"]?.Values<int>().ToArray() : null,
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

    // 已在场的系统效果以实例号对应的配置还原，不重新判定施放时的替换条件。
    internal static Modifier ExternalModifier(JObject row)
    {
        if ((int?)row["BuffMakerType"] is not (2 or 6) ||
            (int?)row["BuffTurn"] is not > 0 && !Permanent(row) ||
            (int?)row["AddBuffId"] != 0 && (string?)row["ClassType"] is not ("WoundedAddBuff" or "ChainAddBuff"))
            throw new NotSupportedException($"未支持的外部持续效果 {row["Id"]}");
        var active = (JObject)row.DeepClone();
        active["ConditionAddBuffId"] = 0;
        return Mod(active);
    }

    internal static Modifier IsolatedModifier(JObject row) =>
        (int?)row["BuffMakerType"] is 2 or 6 ? ExternalModifier(row) : Mod(row);

    internal static bool Permanent(JToken e) => (int?)e["BuffMakerType"] is 2 or 6 &&
        (int?)e["BuffCountType"] == 2 && (int?)e["BuffTurn"] == 0;

    private static Modifier Mod(JToken e, bool auraChild = false)
    {
        var effect = Value(e);
        int sub = (int)e["SubType"]!;
        bool permanent = Permanent(e);
        bool ongoing = effect.Duration > 0 || permanent;
        var kind = (string)e["ClassType"]! switch
        {
            "ChainLimit" when permanent && sub == 0 && effect.Rate > 0 && effect.Rate == (int)effect.Rate => ModifierKind.ChainLimit,
            // 永久生命加成已计入快照的最大生命。
            "StatBuff" when permanent && sub == 0 && effect.Stat == 1 => ModifierKind.Marker,
            "ChainBonusBuff" when sub is 0 or 1 && ongoing && (int)e["AddBuffId"]! == 0 &&
                (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.ChainBonus,
            "ChainBuff" when sub is 0 or 1 && ongoing && (int)e["AddBuffId"]! == 0 &&
                (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.Chain,
            "BuffGroupCancel" when sub == 6 && effect.Duration == 0 && (int)e["ConditionAddBuffId"]! == 0 &&
                (int)e["OwnerType"]! == 0 && (int)e["AddBuffId"]! > 0 && (int)e["BuffApplyType"]! is 2 or 3 => ModifierKind.Dispel,
            "BuffGroupCancel" when sub is 0 or 1 or 2 or 3 && effect.Duration == 0 &&
                (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 &&
                (int)e["OwnerType"]! == 0 && (sub != 0 || effect.Rate >= 0) => ModifierKind.Dispel,
            "StatBuff" when sub == 0 && effect.Stat == 0 && effect.Duration > 0 &&
                (int?)e["AddBuffId"] == 0 && (int?)e["ConditionAddBuffId"] == 0 => ModifierKind.Marker,
            "StatBuff" when (sub == 0 && (effect.Stat is >= 3 and <= 10 or 12 or 14 || auraChild && effect.Stat == 11) ||
                sub == 10 && effect.Stat is 3 or 11 || sub is 21 or 22 && effect.Stat == 9 && effect.Duration > 0 &&
                (int)e["OverLapCount"]! == 0 && (double)e["MagicValue"]! >= 0) &&
                (int)e["ConditionAddBuffId"]! == 0 && (int)e["AddBuffId"]! == 0 => ModifierKind.Stat,
            "SpReduction" when sub is 0 or 10 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.SpReduction,
            "SkillPointBuff" when sub == 0 && effect.Duration > 0 && effect.Rate > 0 && effect.Rate == (int)effect.Rate &&
                (int)e["OwnerType"]! == 0 && (int)e["BuffCountType"]! == 0 && (double)e["MagicValue"]! == 0 &&
                (int)e["ConditionAddBuffId"]! == 0 && (int)e["AddBuffId"]! == 0 => ModifierKind.SpRegen,
            "Aura" when sub == 0 && effect.Duration > 0 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.Aura,
            "Barrier" when sub is 0 or 1 or 2 && (auraChild ? effect.Duration == 0 : ongoing) && (int)e["AddBuffId"]! == 0 &&
                (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.Barrier,
            "Dodge" when sub is 0 or 1 && ongoing && effect.Rate > 0 &&
                (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.Dodge,
            "Heal" when sub == 0 && effect.Stat is >= 1 and <= 4 && effect.Duration >= 0 &&
                (int)e["OwnerType"]! is 0 or 1 && (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.Heal,
            "BuffParent" when sub is 7 or 8 or 10 && effect.Duration > 0 && (int)e["AddBuffId"]! == 0 &&
                (int)e["ConditionAddBuffId"]! == 0 => sub == 10 ? ModifierKind.Immortal : ModifierKind.Immunity,
            "BloodBlessing" when sub == 0 && effect.Stat is >= 3 and <= 10 && effect.Duration > 0 && (int)e["AddBuffId"]! == 0 &&
                (int)e["ConditionAddBuffId"]! == 0 && (double)e["MagicValue"]! is > 0 and < 1 => ModifierKind.Stat,
            "Pressure" when sub == 0 && effect.Stat == 0 && ongoing && effect.Rate >= 0 &&
                (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.Pressure,
            "AttackTypeChange" when sub is 1 or 2 && (permanent || effect.Duration > 0 && (int?)e["BuffMakerType"] == 5) =>
                ModifierKind.DamageType,
            "InitialCoolTime" when sub == 0 && effect.Duration == 0 && (int)e["ConditionAddBuffId"]! == 0 &&
                (int)e["AddBuffId"]! == 0 => ModifierKind.ResetCooldown,
            "CoolTimeChange" when sub is 10 or 11 && effect.Duration == 0 && effect.Rate < 0 &&
                effect.Rate == (int)effect.Rate && (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 =>
                ModifierKind.Cooldown,
            "WoundedAddBuff" when sub is 0 or 10 && ongoing && (int)e["ConditionAddBuffId"]! == 0 =>
                ModifierKind.Wounded,
            "EnergyGuard" when sub is 0 or 1 && effect.Stat is >= 1 and <= 4 && effect.Rate > 0 &&
                (auraChild ? sub == 1 && effect.Duration == 0 && (double)e["MagicValue"]! > 0 : effect.Duration > 0) &&
                (int)e["OwnerType"]! is 0 or 1 && (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.Shield,
            "BuffTurnChange" when sub is 1 or 2 or 3 && effect.Duration == 0 && effect.Rate > 0 &&
                effect.Rate == (int)effect.Rate && (int)e["BuffCountType"]! == 0 && (int)e["OwnerType"]! == 0 &&
                (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.ExtendDuration,
            "EnhancedDamage" when (sub is 0 or 3 or 4 or 11 or 12 ||
                permanent && sub is 7 or 8 or 9 or 10 or 13 or 15 || sub == 6 &&
                (double)e["MagicValue"]! > 0 && (double)e["MagicValue"]! == (int)e["MagicValue"]!) && ongoing &&
                (int)e["AddBuffId"]! == 0 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.DamageBoost,
            "EnhancedDamage" when sub == 14 => ModifierKind.NormalBoost,
            "EnhancedDamage" when sub == 16 => ModifierKind.DotBoost,
            "Revival" when sub == 0 && effect.Rate > 0 && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.Revival,
            "DotDamage" when sub is 0 or 1 || sub == 2 && (int?)e["BuffMakerType"] == 6 => ModifierKind.Dot,
            "CoolTimeChange" when sub == 2 && (int?)e["BuffMakerType"] == 2 && effect.Rate > 0 &&
                effect.Rate == (int)effect.Rate => ModifierKind.MaxCooldownReduction,
            "Immune" when sub == 0 && ongoing && (int?)e["BuffMakerType"] is 2 or 6 &&
                e["immunity"] is JObject group && (int?)group["Id"] == effect.Rate => ModifierKind.GroupImmunity,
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
            "ChainAddBuff" when sub == 0 && ongoing && (int)e["ConditionAddBuffId"]! == 0 => ModifierKind.ChainAdd,
            "Vulnerable" when sub is >= 0 and <= 8 || sub == 9 && (double)e["MagicValue"]! > 0 => ModifierKind.Vulnerable,
            "BuffParent" when sub is 0 or 1 && effect.Duration > 0 && (int)e["AddBuffId"]! == 0 &&
                (int)e["ConditionAddBuffId"]! == 0 => sub == 1 ? ModifierKind.Stun : ModifierKind.Marker,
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
        bool permanentShield = count == 2 && kind == ModifierKind.Shield && sub == 0 && (int?)e["BuffMakerType"] == 2;
        if ((auraChild ? count != 3 : !permanent && !permanentShield && count is not (0 or 1 or 4 or 5)) || count == 4 && (kind != ModifierKind.Dodge || sub != 1) ||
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
        if (kind == ModifierKind.Dispel && sub == 6)
        {
            if (e["counted"] is not JObject bonus || (int?)bonus["Id"] != (int)e["AddBuffId"]! ||
                (int?)bonus["BuffApplyType"] != (int)e["BuffApplyType"]! ||
                (string?)bonus["ClassType"] is not ("EnhancedDamage" or "Vulnerable") || (int?)bonus["SubType"] != 0 ||
                (int?)bonus["OverLapCount"] is not > 0 || (int?)bonus["OverLapMax"] is not > 0)
                throw new NotSupportedException($"未支持的驱散附加效果 {e["AddBuffId"]}");
            return modifier with { OnHit = Mod(bonus) };
        }
        if (kind is ModifierKind.GroupImmunity or ModifierKind.StatusImmunity)
        {
            var rules = OpeningReader.Immunities(e);
            if (rules.Length == 0) throw new NotSupportedException($"缺少免疫组 {effect.Rate}");
            return modifier with { Immunities = rules };
        }
        if (permanent && kind == ModifierKind.ChainAdd)
        {
            if (e["counted"] is not JObject bonus || (int?)bonus["Id"] != (int?)e["AddBuffId"] ||
                (int?)bonus["BuffApplyType"] != 2 || (string?)bonus["ClassType"] != "EnhancedDamage" || !Permanent(bonus))
                throw new NotSupportedException($"缺少永久连锁附加效果 {e["AddBuffId"]}");
            return modifier with { OnHit = Mod(bonus) };
        }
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
        if (target == 0 && (string?)child["ClassType"] == "DotDamage" && (int?)child["SubType"] is 0 or 1 &&
            (int?)child["BuffTurn"] > 0 && (int?)child["StatType"] is >= 1 and <= 4)
            return parent with { OnHit = Mod(child) };
        if ((int)child["SubType"]! != 0)
            throw new NotSupportedException($"未支持受击附加效果 {e["AddBuffId"]}");
        if (target == 1 && (string?)child["ClassType"] == "SkillPointBuff" && (int)child["BuffTurn"]! == 0 &&
            (double)child["BuffValue"]! > 0 && (double)child["BuffValue"]! == (int)child["BuffValue"]!)
            return parent with { SpOnHit = (int)child["BuffValue"]! };
        if ((string?)child["ClassType"] is "StatBuff" or "Vulnerable" or "Barrier" or "EnergyGuard" or "EnhancedDamage" &&
            ((int)child["BuffTurn"]! > 0 || Permanent(child)))
            return parent with { WoundedTarget = (int)target, OnHit = Mod(child) };
        throw new NotSupportedException($"未支持受击附加效果 {e["AddBuffId"]}");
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
}
