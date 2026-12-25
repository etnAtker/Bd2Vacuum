using Side = ὤὨὡὠὮὣὦὩὮὤὮ;
using Unit = ὩὥὢὣὯὣὧὫὠὫὭ;
using BattleStatKind = ὦὫὨὡὢὦὫὢὩὭὤ;

namespace Bd2Vacuum.Game;

internal static class BattleSnapshot
{
    internal static object? Immunity(Proto.Design.common.BuffTable effect)
    {
        if (effect.ClassType != "Immune" || effect.BuffValue <= 0) return null;
        var rule = ὬὫὭὮὢὩὯὯὡὭὣ.ὤὪὩὢὧὡὬὯὧὪὮ((int)effect.BuffValue);
        return rule == null ? null : new { rule.Id, rule.BuffClassType, rule.BuffSubType, rule.BuffGroupType };
    }

    internal static object SpawnStats(Proto.Design.common.CharTable c) => new
    {
        c.HealthValue, c.PhysicalPowerValue, c.MagicPowerValue, c.PhysicalDefenseValue, c.MagicDefenseValue,
        c.CriticalChanceValue, c.CriticalDamageRateValue, c.ElementPowerValue, c.ElementDefenseValue
    };

    internal static object? DeathTime(BattlePlayManager bpm)
    {
        var world = bpm.ὢὬὦὫὬὪὢὮὧὠὪ;
        if (world == null) throw new NotSupportedException("无法读取战斗逻辑处理器");
        var deck = world.ὥὬὥὧὫὦὮὦὣὪὠ;
        if (deck == null || deck.DeathTimeStartTurnPvE == -1 || bpm.IsTotalWar() || bpm.IsPVPMode()) return null;
        var effect = ὬὫὭὮὢὩὯὯὡὭὣ.ὦὢὤὭὯὬὭὢὥὢὮ(ὫὠὠὯὥὡὦὤὫὮὠ.ὬὡὥὥὢὣὣὧὤὬὠ);
        if (effect == null || effect.ClassType != "DeathTime" || effect.BuffCountType != 2 || effect.BuffTurn != 0)
            throw new NotSupportedException("无法核对关卡的 DeathTime 效果配置");
        return new { deckId = deck.Id, startTurn = deck.DeathTimeStartTurnPvE,
            effect.Id, effect.BuffValue, effect.MagicValue };
    }

    internal static Newtonsoft.Json.Linq.JObject Read(BattlePlayManager bpm)
    {
        if (!bpm.IsActiveBattleMachine()) throw new NotSupportedException("仅支持 V2 战斗");
        return Newtonsoft.Json.Linq.JObject.FromObject(new
        {
            width = bpm.GetMaxBattleGridWidth(), cells = bpm.GetMaxBattleGridCount(),
            maxSp = ὫὠὠὯὥὡὦὤὫὮὠ.ὣὬὧὥὧὬὨὯὡὡὯ, minDamage = ὫὠὠὯὥὡὦὤὫὮὠ.ὢὪὦὤὥὡὤὩὯὩὥ, chainRate = ὫὠὠὯὥὡὦὤὫὮὠ.ὠὮὥὣὣὢὫὮὧὧὨ,
            hpLimit = ὫὠὠὯὥὡὦὤὫὮὠ.ὢὣὫὧὥὥὯὯὮὮὨ, maxDefense = ὫὠὠὯὥὡὦὤὫὮὠ.ὩὡὣὦὭὡὮὢὤὠὫ,
            spReductionMin = ὫὠὠὯὥὡὦὤὫὮὠ.ὯὮὧὡὪὥὯὨὨὡὥ, spReductionMax = ὫὠὠὯὥὡὦὤὫὮὠ.ὯὫὭὣὡὯὢὨὠὢὨ,
            damageRate = bpm.ὢὬὦὫὬὪὢὮὧὠὪ?.ὥὬὥὧὫὦὮὦὣὪὠ?.DamageRate,
            healthRate = bpm.ὢὬὦὫὬὪὢὮὧὠὪ?.ὥὬὥὧὫὦὮὦὣὪὠ?.HealthRate,
            deathTime = DeathTime(bpm), board = Board(bpm, false, true, preparing: true)
        });
    }

    internal static object Board(BattlePlayManager bpm, bool logic, bool input = false, bool preparing = false)
    {
        var world = bpm.ὢὬὦὫὬὪὢὮὧὠὪ;
        int next = 0;
        object Team(Side side)
        {
            var sequence = (logic ? world.ὮὦὢὥὭὯὠὨὪὧὮ(side) : bpm.GetTeamBattleCharSequenceList(side))
                .Where(c => c.ὢὧὥὬὤὦὡὪὨὮὡ != 0).ToArray();
            var units = (logic ? world.ὫὤὧὮὤὫὨὧὣὡὬ(side) : bpm.GetTeamBattleCharList(side))
                .Where(c => c.ὢὧὥὬὤὦὡὪὨὮὡ != 0).ToArray();
            // 准备阶段战斗编号尚未分配。同种敌人也要按实例区分。
            int Id(Unit unit)
            {
                if (!preparing) return unit.ὨὭὮὧὯὢὯὧὭὨὯ;
                int index = Array.FindIndex(units, u => ReferenceEquals(u, unit));
                if (index < 0) throw new InvalidDataException("战斗队列与盘面角色不一致");
                return next + index + 1;
            }
            var result = new
            {
                sp = (logic ? world.ὭὧὤὢὬὬὯὯὦὠὩ(side) : bpm.GetPlayData(side)).ὧὭὭὠὩὪὢὨὥὤὩ,
                order = sequence.Select(Id).ToArray(),
                units = units.Select(c => Character(c, input, Id(c))).ToArray()
            };
            next += units.Length;
            return result;
        }
        return new { blue = Team(Side.TT_BLUE), red = Team(Side.TT_RED),
            result = logic ? world.ὥὡὨὤὯὣὮὣὥὥὡ.ὣὦὠὨὬὧὮὬὨὢὣ.ToString() : bpm.GetBattleResultType().ToString() };
    }

    private static object RulesFor(Unit c)
    {
        var basic = c.ὩὪὨὡὭὤὨὤὧὬὤ;
        object Summon(int character)
        {
            var table = ὠὤὫὠὪὢὭὢὯὫὬ.ὫὫὦὥὡὫὣὩὩὫὠ(character) ?? throw new InvalidDataException($"缺少召唤物 {character}");
            var pet = ὥὩὭὯὯὠὤὦὩὣὯ.ὦὤὥὦὦὬὣὬὣὮὥ(table.DefaultCostumeId) ?? throw new InvalidDataException($"缺少召唤物 {character} 的默认服装");
            var skill = ὬὫὭὮὢὩὯὯὡὭὣ.ὤὧὨὩὬὣὠὧὦὩὣ(pet.ὪὡὭὥὨὯὥὨὡὥὥ, 0) ?? throw new InvalidDataException($"缺少召唤物 {character} 的技能");
            return new
            {
                character, costume = table.DefaultCostumeId, stats = table.Type == 5 ? SpawnStats(table) : null,
                skill = new { skill.Cooldown, skill.SpReqCount, skill.SkillUseRate, skill.AttackRange, skill.AttackRangeCount,
                    skill.TargetType, skill.MainTargetType, skill.RepeatCount },
                rules = new
                {
                    element = table.Element, targetType = pet.ὨὮὬὤὥὩὯὮὧὩὨ, spGain = pet.ὦὯὭὯὡὫὣὩὯὮὫ, attackType = pet.ὥὯὭὨὡὦὦὬὥὭὥ,
                    range = pet.ὤὣὤὣὨὣὬὤὭὩὪ, rangeCount = pet.ὥὯὫὮὧὣὦὠὦὯὤ,
                    knockback = pet.ὠὣὦὪὦὨὧὠὪὨὪ == 0 ? null : Effect(pet.ὠὣὦὪὦὨὧὠὪὨὪ, false),
                    effects = skill.BuffId.Where(n => n > 0).Select(n => Effect(n, false)).ToArray()
                }
            };
        }
        object Field(int id)
        {
            var field = ὩὪὡὠὥὨὩὨὩὡὤ.ὭὥὯὫὯὯὦὮὠὮὨ(id) ?? throw new InvalidDataException($"缺少场地效果表 {id}");
            return new { field.Id, field.TeamType, effect = Effect(field.BuffID, false) };
        }
        object Effect(int id, bool includeCondition = true)
        {
            var effect = ὬὫὭὮὢὩὯὯὡὭὣ.ὦὢὤὭὯὬὭὢὥὢὮ(id) ?? throw new InvalidDataException($"缺少效果表 {id}");
            var condition = includeCondition && effect.ConditionAddBuffId > 0
                ? ὬὫὭὮὢὩὯὯὡὭὣ.ὡὭὢὥὫὦὣὭὥὣὨ(effect.BuffConditionId) : null;
            return new { effect.Id, effect.ClassType, effect.SubType, effect.BuffTurn, effect.StatType,
                effect.BuffType, effect.BuffMakerType, effect.BuffCountType, effect.OverLapCount, effect.OverLapMax, effect.OverLapRedeucePerTurn,
                effect.BuffValue, effect.MagicValue, effect.OwnerType, effect.AddBuffId, effect.BuffApplyType,
                effect.ConditionAddBuffId, condition, groups = effect.BuffGroup.ToArray(), immunity = Immunity(effect),
                summon = includeCondition && effect.ClassType == "Summon" ? Summon((int)effect.BuffValue) : null,
                collision = includeCondition && effect.ClassType == "KnockBack" && effect.AddBuffId > 0
                    ? Effect(effect.AddBuffId, false) : null,
                revival = includeCondition && effect.ClassType == "Revival" && effect.AddBuffId > 0
                    ? Effect(effect.AddBuffId, false) : null,
                wounded = includeCondition && effect.ClassType == "WoundedAddBuff" && effect.AddBuffId > 0
                    ? Effect(effect.AddBuffId, false) : null,
                counted = includeCondition && effect.ClassType is ("HitTargetBuffGroupCountAddBuff" or "BuffGroupCheckAddBuff" or
                    "ChainAddBuff" or "BuffGroupCancel") && effect.AddBuffId > 0
                    ? Effect(effect.AddBuffId, false) : null,
                aura = includeCondition && effect.ClassType == "Aura" && effect.AddBuffId > 0
                    ? Effect(effect.AddBuffId, false) : null,
                fields = !includeCondition || effect.ClassType != "BattleAreaBuff" ? null :
                    new[] { (int)effect.BuffValue, (int)effect.MagicValue }.Where(n => n > 0).Select(Field).ToArray(),
                alternate = condition == null ? null : Effect(effect.ConditionAddBuffId, false) };
        }
        var bursts = c.ὠὪὭὪὨὥὬὮὥὤὧ == Side.TT_BLUE ? ὥὩὭὯὯὠὤὦὩὣὯ.ὥὮὢὠὫὯὨὪὥὤὢ(c.ὥὤὩὢὩὯὢὧὮὢὬ) : null;
        return new
        {
            reservations = c.ὠὪὭὪὨὥὬὮὥὤὧ != Side.TT_RED ? null : c.ὪὭὣὬὨὤὦὭὫὫὦ?.Where(id => id > 0).Select(id =>
            {
                var costume = ὥὩὭὯὯὠὤὦὩὣὯ.ὦὤὥὦὦὬὣὬὣὮὥ(id) ?? throw new InvalidDataException($"缺少服装 {id}");
                var skill = ὬὫὭὮὢὩὯὯὡὭὣ.ὤὧὨὩὬὣὠὧὦὩὣ(costume.ὪὡὭὥὨὯὥὨὡὥὥ, ὥὩὭὯὯὠὤὦὩὣὯ.ὣὠὯὫὯὡὯὥὢὩὭ)
                    ?? throw new InvalidDataException($"缺少服装 {id} 的技能");
                return new { costume = id, skill.SpReqCount, skill.Cooldown, skill.SkillUseRate,
                    alternate = id == c.ὥὤὩὢὩὯὢὧὮὢὬ ? null : new
                    {
                        skill.AttackRange, skill.AttackRangeCount, skill.TargetType, skill.MainTargetType, skill.RepeatCount,
                        attackType = costume.ὥὯὭὨὡὦὦὬὥὭὥ, effects = skill.BuffId.Where(n => n > 0).Select(n => Effect(n)).ToArray()
                    } };
            }).ToArray(),
            bursts = bursts?.OrderBy(b => b.Id).Select(b => new
            {
                b.Id, b.SpReqCount, b.ModifyAttackRange, b.ModifyAttackRangeCount, b.ModifyRepeatCount,
                b.CooldownDecreaseValue, b.ModifyAttackType, b.ModifyValue, b.ValueType, b.BuffOrder, b.BuffPriority,
                effects = b.BurstBuff.Where(id => id > 0).Select(id => Effect(id)).ToArray()
            }).ToArray(),
            targetType = basic.ὨὮὬὤὥὩὯὮὧὩὨ, spGain = basic.ὦὯὭὯὡὫὣὩὯὮὫ, attackType = basic.ὥὯὭὨὡὦὦὬὥὭὥ,
            range = basic.ὤὣὤὣὨὣὬὤὭὩὪ, rangeCount = basic.ὥὯὫὮὧὣὦὠὦὯὤ,
            element = c.ὡὬὤὣὡὠὣὩὯὡὥ.Element, knockback = basic.ὠὣὦὪὦὨὧὠὪὨὪ == 0 ? null : Effect(basic.ὠὣὦὪὦὨὧὠὪὨὪ),
            effects = c.ὤὦὦὬὤὤὧὣὮὭὠ.Where(id => id > 0).Select(id => Effect(id)).ToArray()
        };
    }

    internal static bool IsDestructible(Unit c) => c.ὡὬὤὣὡὠὣὩὯὡὥ.Type == 3;

    internal static int Reservation(Unit c) => c.ὡὡὣὥὡὥὧὧὫὤὫ ? -1 : c.ὫὥὮὨὢὭὬὦὮὢὡ;

    private static object Character(Unit c, bool input, int id)
    {
        var skill = c.ὧὭὣὣὪὦὠὨὧὫὡ;
        var basis = input ? c.ὧὩὤὯὬὣὪὨὩὨὨ : null;
        return new
        {
            rules = input ? RulesFor(c) : null,
            id, battleId = c.ὨὭὮὧὯὢὯὧὭὨὯ, character = c.ὢὧὥὬὤὦὡὪὨὮὡ, cell = c.ὮὪὭὫὦὥὫὯὯὨὥ,
            spawned = input && c.ὡὬὤὣὡὠὣὩὯὡὥ.Type == 5 ? true : (bool?)null,
            pet = input && c.ὠὪὭὪὨὥὬὮὥὤὧ == Side.TT_BLUE && c.ὦὫὢὧὯὣὠὧὢὨὣ ? true : (bool?)null,
            destructible = input && IsDestructible(c) ? true : (bool?)null,
            hp = c.ὭὮὬὯὯὢὪὣὥὠὭ(), maxHp = c.ὡὯὮὮὫὢὧὮὫὦὦ(), chain = c.ὢὯὪὬὦὬὪὧὬὯὧ,
            costume = c.ὥὤὩὢὩὯὢὧὮὢὬ, level = c.ὤὢὡὤὤὨὬὤὭὩὢ,
            action = Reservation(c),
            burst = c.ὫὥὮὨὢὭὬὦὮὢὡ > 0 ? c.ὧὥὯὠὭὫὢὯὯὨὪ(c.ὫὥὮὨὢὭὬὦὮὢὡ) : 0,
            baseStats = basis == null ? null : new
            {
                CST_PHYSICALDAMAGE = basis.ὯὮὤὫὨὢὩὬὠὨὫ, CST_MAGICDAMAGE = basis.ὯὫὢὫὩὬὬὤὮὡὭ,
                CST_PHYSICALDEFENSE = basis.ὥὢὨὪὤὫὥὣὬὪὢ, CST_MAGICDEFENSE = basis.ὦὢὪὮὡὢὤὭὬὡὮ,
                CST_CRITICALCHANCE = basis.ὠὭὮὪὭὬὮὥὠὠὩ, CST_CRITICALDAMAGERATE = basis.ὦὠὠὫὩὦὧὥὮὤὫ,
                CST_ELEMENT_DAMAGE = basis.ὯὯὡὪὣὮὪὨὮὮὣ, CST_ELEMENT_RESISTANCE = basis.ὨὡὭὯὦὮὬὫὡὤὨ
            },
            stats = Enum.GetValues(typeof(BattleStatKind)).Cast<BattleStatKind>().ToDictionary(s => s.ToString(), s => c.ὫὤὣὩὢὮὪὢὭὭὫ(s)),
            skill = skill == null ? null : new { skill.Id, skill.GroupId, skill.Cooldown, skill.SpReqCount,
                skill.AttackType, skill.AttackRange, skill.AttackRangeCount, skill.AttackMoveType, skill.TargetType, skill.MainTargetType,
                skill.MainTargetValue, skill.RepeatCount },
            effects = c.ὤὦὦὬὤὤὧὣὮὭὠ.ToArray(), skillTurns = c.ὭὤὧὩὥὢὡὥὧὭὫ,
            buffs = c.ὣὧὧὯὪὠὯὧὦὨὯ.Select(b => new { id = b.ὧὬὨὫὨὧὪὤὦὮὮ.Id, type = b.ὧὬὨὫὨὧὪὤὦὮὮ.ClassType,
                source = b.ὫὢὯὭὯὣὪὬὣὣὫ?.ὨὭὮὧὯὢὯὧὭὨὯ, duration = b.ὯὩὠὬὡὪὦὦὦὡὬ, elapsed = b.ὧὭὦὡὣὯὯὨὠὡὧ,
                stacks = b.ὬὮὥὩὫὬὫὤὫὦὢ(), value = b.ὢὣὯὦὤὦὨὥὥὩὤ,
                shield = b is ὠὧὬὬὭὡὯὧὣὪὯ guard ? guard.ὯὢὬὪὢὣὧὫὫὬὫ : (long?)null,
                maxShield = b is ὠὧὬὬὭὡὯὧὣὪὯ energy ? energy.ὭὫὭὬὯὩὩὬὪὮὣ : (long?)null,
                dodges = b is ὭὡὢὮὪὪὦὪὢὠὨ dodge ? dodge.ὦὠὢὯὯὩὧὧὠὨὡ() : (int?)null }).ToArray()
        };
    }
}
