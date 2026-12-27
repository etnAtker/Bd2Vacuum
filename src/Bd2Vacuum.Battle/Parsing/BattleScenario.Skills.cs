using Newtonsoft.Json.Linq;

namespace Bd2Vacuum.Battle;

internal sealed partial class BattleScenario
{
    internal static Skill Ability(JToken u, bool player, int? petId = null, bool includeBursts = true,
        Action<int, string>? report = null) => new SkillBuilder(u, player, petId, includeBursts, report).Build();

    private sealed partial class SkillBuilder(JToken u, bool player, int? petId, bool includeBursts, Action<int, string>? report)
    {
        private readonly JToken skill = u["skill"]!;
        private readonly JToken rules = u["rules"]!;
        private readonly int id = petId ?? (int)u["id"]!;
        private int range = (int)u["skill"]!["AttackRange"]!;
        private readonly List<Modifier> self = new(), team = new(), hostile = new();
        private readonly List<EnemySpawn> spawns = new();
        private Effect? damage;
        private ConditionalHit? conditional;
        private Displacement? knockback;
        private double ratePerTarget, ratePerSp, ratePerRemainingSp;
        private double? vampireHealRate;
        private GroupTrigger? trigger;
        private int cooldownChange, targetCooldownChange;
        private int gain, drain, targetSp, gainOnce;
        private bool instantDeath, purgeOnDeath, trueDamage, summon, selfDestruct;
        private int? fixedCell, zoneTurns;
        private bool? damageOnMain;
        private int damageGroup;

        internal Skill Build()
        {
            if (!player && (int)skill["MainTargetType"]! == 1)
            {
                fixedCell = (int?)skill["MainTargetValue"];
                if (fixedCell is null or < 0) Unsupported("固定选敌缺少有效格号，需重新导表");
            }
            else if ((int)skill["MainTargetType"]! != 0 || (int)skill["TargetType"]! is not (0 or 1))
                Unsupported("未支持的主目标规则");
            foreach (var e in rules["effects"]!)
            {
                try { Apply(e); }
                catch (NotSupportedException error) when (report != null) { report((int)e["Id"]!, error.Message); }
            }
            bool guard = range == 0 && self.Any(m => player && m.Kind is ModifierKind.Stat or ModifierKind.SpRegen ||
                m.Kind is ModifierKind.Shield or ModifierKind.Barrier or
                ModifierKind.Wounded or ModifierKind.Dodge or ModifierKind.Revival or ModifierKind.Heal or ModifierKind.Taunt);
            bool statusAttack = !Destructible(u) && damage == null && !instantDeath &&
                (player ? hostile.Count > 0 && team.Count == 0 && hostile.All(m => m.Kind == ModifierKind.Dot) :
                    hostile.Any(m => m.Maker != 5) || gain != 0 || drain != 0 || targetSp != 0);
            if (player && damage == null && hostile.Any(m => m.Kind is ModifierKind.Pressure or ModifierKind.Immunity or
                ModifierKind.Stat or ModifierKind.Dispel or ModifierKind.Chain or ModifierKind.ChainBonus))
                Unsupported("未支持无直伤的目标状态变化");
            if (instantDeath && (damage != null || hostile.Count != 0))
                Unsupported($"角色 {id} 的即死效果组合未支持");
            if (player && damage == null && team.Count == 0 && !summon && !guard && !statusAttack && !self.Any(m => m.Aura != null) ||
                !player && !Destructible(u) && damage == null && !instantDeath && !statusAttack && zoneTurns == null &&
                    team.Count == 0 && self.Count == 0 && spawns.Count == 0 && gainOnce == 0)
                Unsupported($"角色 {id} 的技能范围未支持");
            bool magic = (int)rules["attackType"]! == 1;
            if (!player) range = range switch
            {
                7 => 8, 8 => 7, 9 => 10, 10 => 9, 14 => 15, 15 => 14, 17 => 18, 18 => 17, 23 => 24, 24 => 23, _ => range
            };
            return new Skill(id, (int)u["costume"]!, (int)skill["SpReqCount"]!, magic,
                (int)skill["TargetType"]! == 1, range, (int)skill["AttackRangeCount"]!, (int)skill["RepeatCount"]!,
                damage, self.ToArray(), team.ToArray(), hostile.ToArray(),
                (int)skill["Cooldown"]!, cooldownChange, targetCooldownChange,
                includeBursts && (player && petId == null || petId != null && rules["bursts"] is JArray { Count: > 0 })
                    ? Bursts(u, report, player, petId).ToArray() : [])
            {
                DeathZoneTurns = zoneTurns, DamageOnMain = damageOnMain, DamageGroup = damageGroup,
                Condition = conditional, FixedCell = fixedCell,
                Spawns = spawns.ToArray(), Knockback = knockback, RatePerTarget = ratePerTarget, RatePerSp = ratePerSp,
                RatePerRemainingSp = ratePerRemainingSp, Trigger = trigger,
                SelfDestruct = selfDestruct, VampireHealRate = vampireHealRate,
                PurgeOnDeath = purgeOnDeath, InstantDeath = instantDeath, TargetSpGain = targetSp, StatusAttack = statusAttack,
                TrueDamage = trueDamage, Basic = Basic(id, rules), SpGain = gainOnce, GainPerHit = gain, DrainPerHit = drain,
                Alternatives = Alternates(id, rules).ToArray(),
                Reservations = rules["reservations"]?.ToObject<Reservation[]>() ?? []
            };
        }

        private void Unsupported(string reason)
        {
            if (report == null) throw new NotSupportedException(reason);
            report(0, reason);
        }

        private void Apply(JToken e)
        {
            var value = Value(e);
            int apply = (int)e["BuffApplyType"]!;
            if (TryReplacement(e, value, apply)) return;
            // BuffParent.5 只创建视觉效果，不进入状态列表。若条件满足可替换为实际状态。
            if ((string?)e["ClassType"] == "BuffParent" && (int?)e["SubType"] == 5 &&
                (int?)e["AddBuffId"] == 0 && ((int?)e["ConditionAddBuffId"] == 0 ||
                    e["alternate"] is JObject visual && (int?)visual["Id"] == (int?)e["ConditionAddBuffId"] &&
                    (string?)visual["ClassType"] == "BuffParent" && (int?)visual["SubType"] == 5 &&
                    (int?)visual["ConditionAddBuffId"] == 0 && (int?)visual["AddBuffId"] == 0)) return;
            if (!player && apply is 0 or 1 or 2 && (int)e["ConditionAddBuffId"]! > 0 &&
                ((string?)e["ClassType"] == "DotDamage" && value.Duration > 0 ||
                (string?)e["ClassType"] is "StatBuff" or "BuffParent" or "Vulnerable" or "HitCountReactiveBuff" or
                    "ChainBuff" or "Barrier" or "Dodge" or "BuffGroupCancel" or "EnhancedDamage" or "SpReduction"))
            {
                var status = EnemyCondition(e);
                (apply == 0 ? hostile : apply == 1 ? team : self).Add(status with { BeforeHit = apply == 0 && damage == null });
                return;
            }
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
                    value.Duration == 0 && value.Rate > 0 && value.Rate == (int)value.Rate &&
                    (int)e["ConditionAddBuffId"]! == 0 && (int)e["AddBuffId"]! == 0:
                    targetSp = (int)value.Rate;
                    break;
                case "InstantDeath" when !player && apply == 0 && (int)e["SubType"]! is 0 or 1 &&
                    (int)e["ConditionAddBuffId"]! == 0 && (int)e["AddBuffId"]! == 0:
                    instantDeath = true;
                    purgeOnDeath = (int)e["SubType"]! == 1;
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
                case "Aura" when apply == 3 && (player ? range is 4 or 12 or 21 : range is 12 or 21) && (int)e["AddBuffId"]! > 0 &&
                    e["aura"] is JObject field && (int)field["Id"]! == (int)e["AddBuffId"]! &&
                    ((string?)field["ClassType"] == "Barrier" || player && (string?)field["ClassType"] is "StatBuff" or "EnergyGuard") &&
                    (int)field["BuffApplyType"]! == 1 && (int)field["BuffTurn"]! == 0:
                    self.Add(Mod(e) with { Aura = new SkillAura(range, (int)skill["AttackRangeCount"]!, Mod(field, true)) });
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
                case "BattleAreaBuff" when apply == 2:
                    if (e["fields"] is not JArray { Count: > 0 } fields) throw new NotSupportedException("缺少场地配置");
                    foreach (var field in fields)
                    {
                        var mod = Mod(field["effect"]!) with { Maker = 5 };
                        int side = (int)field["TeamType"]!;
                        if (side == 1 && mod.Kind is ModifierKind.Stat or ModifierKind.Barrier or ModifierKind.Vulnerable or
                            ModifierKind.DamageBoost or ModifierKind.DamageType) team.Add(mod);
                        else if (side == 2 && mod.Kind is ModifierKind.Vulnerable or ModifierKind.Stat) hostile.Add(mod);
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
                case "BuffParent" when !player && apply == 1 && (int)e["SubType"]! is 1 or 9:
                case "DotDamage" when !player && apply == 1 && value.Duration > 0 && (int)e["AddBuffId"]! == 0 &&
                    (int)e["ConditionAddBuffId"]! == 0 && value.Stat is >= 1 and <= 4:
                case "Barrier" or "Vulnerable" or "ChainBonusBuff" or "ChainBuff" or "EnhancedDamage" or
                    "EnergyGuard" or "Dodge" or "InitialCoolTime" or "BuffTurnChange" when !player && apply == 1 &&
                    (int)e["ConditionAddBuffId"]! == 0:
                    team.Add(Mod(e));
                    break;
                case "BuffParent" when !player && apply == 0 && (int)e["SubType"]! == 1:
                case "EnergyGuard" or "BuffTurnChange" when !player && apply == 0:
                case "InitialCoolTime" or "EnhancedDamage" or "Barrier" or "ChainBuff" or "ChainBonusBuff"
                    when !player && apply == 0 && (int)e["ConditionAddBuffId"]! == 0:
                    hostile.Add(Mod(e) with { BeforeHit = damage == null });
                    break;
                case "ChainKeeperBuff" when apply == 0 && damage != null:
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
                case "BuffTurnChange" when apply == 2 && (int)e["SubType"]! == 1:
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
                case "DotDamage" when (damage != null || (!player || range == 6) && (int)skill["RepeatCount"]! > 0) &&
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
                    ((int)e["SubType"]! is 0 or 1 or 2 or 10 or 11 or 12 or 30 or 51 or 60 or 70 or 80 or 90 ||
                        player && (int)e["SubType"]! == 40 && (int)e["ConditionAddBuffId"]! == 0) &&
                    apply == 0 && (int)e["OwnerType"]! is 0 or 1 && value.Stat is >= 1 and <= 4 &&
                    (int)e["AddBuffId"]! == 0:
                    ReadDirectDamage(e);
                    break;
                case "Vulnerable" when apply == 0 && (int)e["ConditionAddBuffId"]! == 0 && (int)e["AddBuffId"]! == 0:
                case "Pressure" when apply == 0:
                case "ChainBuff" or "ChainBonusBuff" when apply == 0 && (int)e["SubType"]! == 1:
                case "BuffGroupCancel" when apply == 0:
                    hostile.Add(Mod(e) with { BeforeHit = damage == null });
                    break;
                case "BuffGroupCancel" when !player && apply == 1:
                    team.Add(Mod(e));
                    break;
                case "BuffGroupCancel" when apply == 2 || apply == 1 && range == 6:
                    (apply == 2 ? self : team).Add(Mod(e));
                    break;
                default: throw new NotSupportedException($"角色 {id} 的效果 {e["ClassType"]} 尚未支持");
            }
        }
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
            var ability = Ability(new JObject
            {
                ["id"] = actor, ["costume"] = r["costume"], ["skill"] = skill, ["rules"] = alt
            }, false, alt["bursts"] is JArray { Count: > 0 } ? actor : null);
            // 1218 旧快照只记录主服装的普攻。该版本的双服装编队共用普攻配置。
            var basic = alt["basic"] ?? ((int?)alt["attackType"] == (int?)rules["attackType"] ? rules : null);
            yield return ability with { Basic = basic == null ? null : Basic(actor, basic) };
        }
    }

    private static IEnumerable<Skill> Bursts(JToken original, Action<int, string>? report, bool player, int? petId)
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
            yield return Ability(u, player, petId, includeBursts: false, report: report) with { BurstLevel = level };
        }
    }
}
