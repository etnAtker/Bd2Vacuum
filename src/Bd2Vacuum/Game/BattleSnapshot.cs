using Side = ὤὨὡὠὮὣὦὩὮὤὮ;
using Unit = ὩὥὢὣὯὣὧὫὠὫὭ;
using BattleStatKind = ὦὫὨὡὢὦὫὢὩὭὤ;

namespace Bd2Vacuum.Game;

internal static class BattleSnapshot
{
    internal static object? Immunity(Proto.Design.common.BuffTable effect)
    {
        if (effect.ClassType != "Immune" || effect.BuffValue <= 0) return null;
        return Immunity((int)effect.BuffValue);
    }

    internal static object? Immunity(int group)
    {
        if (group <= 0) return null;
        var rule = ὬὫὭὮὢὩὯὯὡὭὣ.ὤὪὩὢὧὡὬὯὧὪὮ(group)
            ?? throw new InvalidDataException($"缺少免疫组 {group}");
        return new { rule.Id, rule.BuffClassType, rule.BuffSubType, rule.BuffGroupType };
    }

    private static object? External(Proto.Design.common.BuffTable e)
    {
        if (e.BuffMakerType is not (2 or 6)) return null;
        object? child = null;
        if (e.AddBuffId > 0 && e.ClassType is "WoundedAddBuff" or "ChainAddBuff")
        {
            var linked = ὬὫὭὮὢὩὯὯὡὭὣ.ὦὢὤὭὯὬὭὢὥὢὮ(e.AddBuffId)
                ?? throw new InvalidDataException($"缺少外部附加效果 {e.AddBuffId}");
            child = LinkedEffect(linked);
        }
        return LinkedEffect(e, child);
    }

    private static object LinkedEffect(Proto.Design.common.BuffTable e, object? child = null)
    {
        return new
        {
            e.Id, e.ClassType, e.SubType, e.BuffTurn, e.StatType, e.BuffType, e.BuffMakerType, e.BuffCountType,
            e.OverLapCount, e.OverLapMax, e.OverLapRedeucePerTurn, e.BuffValue, e.MagicValue, e.OwnerType,
            e.AddBuffId, e.BuffApplyType, e.ConditionAddBuffId, groups = e.BuffGroup.ToArray(), immunity = Immunity(e),
            counted = e.ClassType == "ChainAddBuff" ? child : null, wounded = e.ClassType == "WoundedAddBuff" ? child : null
        };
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

    internal static object[] DeathCells(BattlePlayManager bpm)
    {
        var grid = bpm.ὢὬὦὫὬὪὢὮὧὠὪ?.ὥὭὡὭὯὩὯὩὫὣὯ;
        if (grid == null) throw new NotSupportedException("无法读取战斗格子效果");
        var result = new List<object>();
        for (int cell = 0; cell < bpm.GetMaxBattleGridCount(); cell++)
        {
            var (permanent, turns) = grid.ὦὥὡὮὮὪὡὡὦὮὠ(Side.TT_BLUE, cell);
            if (permanent || turns > 0) result.Add(new { cell, remaining = permanent ? -1 : turns });
        }
        return result.ToArray();
    }

    internal static Newtonsoft.Json.Linq.JObject Read(BattlePlayManager bpm)
    {
        if (!bpm.IsActiveBattleMachine()) throw new NotSupportedException("仅支持 V2 战斗");
        return Newtonsoft.Json.Linq.JObject.FromObject(new
        {
            turn = bpm.GetBattleTurn(), width = bpm.GetMaxBattleGridWidth(), cells = bpm.GetMaxBattleGridCount(),
            maxSp = ὫὠὠὯὥὡὦὤὫὮὠ.ὣὬὧὥὧὬὨὯὡὡὯ, minDamage = ὫὠὠὯὥὡὦὤὫὮὠ.ὢὪὦὤὥὡὤὩὯὩὥ, chainRate = ὫὠὠὯὥὡὦὤὫὮὠ.ὠὮὥὣὣὢὫὮὧὧὨ,
            hpLimit = ὫὠὠὯὥὡὦὤὫὮὠ.ὢὣὫὧὥὥὯὯὮὮὨ, maxDefense = ὫὠὠὯὥὡὦὤὫὮὠ.ὩὡὣὦὭὡὮὢὤὠὫ,
            spReductionMin = ὫὠὠὯὥὡὦὤὫὮὠ.ὯὮὧὡὪὥὯὨὨὡὥ, spReductionMax = ὫὠὠὯὥὡὦὤὫὮὠ.ὯὫὭὣὡὯὢὨὠὢὨ,
            damageRate = bpm.ὢὬὦὫὬὪὢὮὧὠὪ?.ὥὬὥὧὫὦὮὦὣὪὠ?.DamageRate,
            healthRate = bpm.ὢὬὦὫὬὪὢὮὧὠὪ?.ὥὬὥὧὫὦὮὦὣὪὠ?.HealthRate,
            deathTime = DeathTime(bpm), deathCells = DeathCells(bpm), board = Board(bpm, false, true, preparing: true)
        });
    }

    internal static object Board(BattlePlayManager bpm, bool logic, bool input = false, bool preparing = false)
    {
        var world = bpm.ὢὬὦὫὬὪὢὮὧὠὪ;
        Unit[] Units(Side side) => (logic ? world.ὫὤὧὮὤὫὨὧὣὡὬ(side) : bpm.GetTeamBattleCharList(side))
            .Where(c => c.ὢὧὥὬὤὦὡὪὨὮὡ != 0).ToArray();
        var blue = Units(Side.TT_BLUE);
        var red = Units(Side.TT_RED);
        // 首轮预施法时双方都可能尚无战斗编号，按效果创建者的对象引用定位。
        int? LocalId(Unit? source)
        {
            if (source == null || !preparing) return null;
            for (int i = 0; i < blue.Length; i++) if (ReferenceEquals(blue[i], source)) return i + 1;
            for (int i = 0; i < red.Length; i++) if (ReferenceEquals(red[i], source)) return blue.Length + i + 1;
            return null;
        }

        // 持续效果仍持有已退场的创建者。只采集被引用的召唤物和可破坏物，不再遍历它身上的效果。
        var retired = new List<Unit>();
        int? SourceId(Unit? source)
        {
            if (!input || source == null) return null;
            if (LocalId(source) is int current) return current;
            int number = source.ὨὭὮὧὯὢὯὧὭὨὯ;
            if (number <= 0 || !source.ὦὫὢὧὯὣὠὧὢὨὣ && source.ὡὬὤὣὡὠὣὩὯὡὥ.Type is not (3 or 5)) return null;
            foreach (var member in blue.Concat(red))
                if (member.ὨὭὮὧὯὢὯὧὭὨὯ == number)
                {
                    if (source.ὢὧὥὬὤὦὡὪὨὮὡ != member.ὢὧὥὬὤὦὡὪὨὮὡ || source.ὠὪὭὪὨὥὬὮὥὤὧ != member.ὠὪὭὪὨὥὬὮὥὤὧ)
                        throw new NotSupportedException("持续效果来源的战斗编号冲突");
                    return LocalId(member);
                }
            int index = retired.FindIndex(u => ReferenceEquals(u, source));
            if (index < 0)
            {
                index = retired.Count;
                retired.Add(source);
            }
            return preparing ? blue.Length + red.Length + index + 1 : number;
        }

        object Team(Side side)
        {
            var sequence = (logic ? world.ὮὦὢὥὭὯὠὨὪὧὮ(side) : bpm.GetTeamBattleCharSequenceList(side))
                .Where(c => c.ὢὧὥὬὤὦὡὪὨὮὡ != 0).ToArray();
            var units = side == Side.TT_BLUE ? blue : red;
            int Id(Unit unit) => !preparing ? unit.ὨὭὮὧὯὢὯὧὭὨὯ :
                LocalId(unit) ?? throw new InvalidDataException("战斗队列与盘面角色不一致");
            var result = new
            {
                sp = (logic ? world.ὭὧὤὢὬὬὯὯὦὠὩ(side) : bpm.GetPlayData(side)).ὧὭὭὠὩὪὢὨὥὤὩ,
                order = sequence.Select(Id).ToArray(),
                units = units.Select(c => Character(c, input, Id(c), SourceId)).ToArray()
            };
            return result;
        }
        var allies = Team(Side.TT_BLUE);
        var enemies = Team(Side.TT_RED);
        return new { blue = allies, red = enemies,
            retired = retired.Select((c, i) => Character(c, true,
                preparing ? blue.Length + red.Length + i + 1 : c.ὨὭὮὧὯὢὯὧὭὨὯ, SourceId, retired: true)).ToArray(),
            result = logic ? world.ὥὡὨὤὯὣὮὣὥὥὡ.ὣὦὠὨὬὧὮὬὨὢὣ.ToString() : bpm.GetBattleResultType().ToString() };
    }

    private static object RulesFor(Unit c, bool retired)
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
                    skill.TargetType, skill.MainTargetType, skill.MainTargetValue, skill.RepeatCount },
                rules = new
                {
                    immunity = Immunity(pet.ὤὠὨὮὧὭὨὤὦὬὭ),
                    element = table.Element, targetType = pet.ὨὮὬὤὥὩὯὮὧὩὨ, spGain = pet.ὦὯὭὯὡὫὣὩὯὮὫ, attackType = pet.ὥὯὭὨὡὦὦὬὥὭὥ,
                    range = pet.ὤὣὤὣὨὣὬὤὭὩὪ, rangeCount = pet.ὥὯὫὮὧὣὦὠὦὯὤ,
                    knockback = pet.ὠὣὦὪὦὨὧὠὪὨὪ == 0 ? null : Effect(pet.ὠὣὦὪὦὨὧὠὪὨὪ, false),
                    effects = skill.BuffId.Where(n => n > 0).Select(n => Effect(n, allowSummon: false)).ToArray()
                }
            };
        }
        object Field(int id)
        {
            var field = ὩὪὡὠὥὨὩὨὩὡὤ.ὭὥὯὫὯὯὦὮὠὮὨ(id) ?? throw new InvalidDataException($"缺少场地效果表 {id}");
            return new { field.Id, field.TeamType, effect = Effect(field.BuffID, false) };
        }
        object Effect(int id, bool includeCondition = true, bool allowSummon = true, bool allowAura = true)
        {
            var effect = ὬὫὭὮὢὩὯὯὡὭὣ.ὦὢὤὭὯὬὭὢὥὢὮ(id) ?? throw new InvalidDataException($"缺少效果表 {id}");
            var condition = includeCondition && effect.ConditionAddBuffId > 0
                ? ὬὫὭὮὢὩὯὯὡὭὣ.ὡὭὢὥὫὦὣὭὥὣὨ(effect.BuffConditionId) : null;
            return new { effect.Id, effect.ClassType, effect.SubType, effect.BuffTurn, effect.StatType,
                effect.BuffType, effect.BuffMakerType, effect.BuffCountType, effect.OverLapCount, effect.OverLapMax, effect.OverLapRedeucePerTurn,
                effect.BuffValue, effect.MagicValue, effect.OwnerType, effect.AddBuffId, effect.BuffApplyType,
                effect.ConditionAddBuffId, condition, groups = effect.BuffGroup.ToArray(), immunity = Immunity(effect),
                summon = allowSummon && includeCondition && effect.ClassType == "Summon" ? Summon((int)effect.BuffValue) : null,
                collision = includeCondition && effect.ClassType == "KnockBack" && effect.AddBuffId > 0
                    ? Effect(effect.AddBuffId, false) : null,
                revival = includeCondition && effect.ClassType == "Revival" && effect.AddBuffId > 0
                    ? Effect(effect.AddBuffId, false) : null,
                wounded = includeCondition && effect.ClassType == "WoundedAddBuff" && effect.AddBuffId > 0
                    ? Effect(effect.AddBuffId, false) : null,
                counted = includeCondition && effect.ClassType is ("HitTargetBuffGroupCountAddBuff" or "BuffGroupCheckAddBuff" or
                    "ChainAddBuff" or "BuffGroupCancel") && effect.AddBuffId > 0
                    ? Effect(effect.AddBuffId, false) : null,
                aura = allowAura && effect.ClassType == "Aura" && effect.AddBuffId > 0
                    ? Effect(effect.AddBuffId, false, allowAura: false) : null,
                fields = !includeCondition || effect.ClassType != "BattleAreaBuff" ? null :
                    new[] { (int)effect.BuffValue, (int)effect.MagicValue }.Where(n => n > 0).Select(Field).ToArray(),
                alternate = condition == null ? null : Effect(effect.ConditionAddBuffId, false) };
        }
        object? BurstRules(int costume) => ὥὩὭὯὯὠὤὦὩὣὯ.ὥὮὢὠὫὯὨὪὥὤὢ(costume)
            ?.OrderBy(b => b.Id).Select(b => new
            {
                b.Id, b.SpReqCount, b.ModifyAttackRange, b.ModifyAttackRangeCount, b.ModifyRepeatCount,
                b.CooldownDecreaseValue, b.ModifyAttackType, b.ModifyValue, b.ValueType, b.BuffOrder, b.BuffPriority,
                effects = b.BurstBuff.Where(id => id > 0).Select(id => Effect(id)).ToArray()
            }).ToArray();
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
                        skill.AttackRange, skill.AttackRangeCount, skill.TargetType, skill.MainTargetType, skill.MainTargetValue, skill.RepeatCount,
                        basic = new
                        {
                            immunity = Immunity(costume.ὤὠὨὮὧὭὨὤὦὬὭ),
                            targetType = costume.ὨὮὬὤὥὩὯὮὧὩὨ, spGain = costume.ὦὯὭὯὡὫὣὩὯὮὫ, attackType = costume.ὥὯὭὨὡὦὦὬὥὭὥ,
                            range = costume.ὤὣὤὣὨὣὬὤὭὩὪ, rangeCount = costume.ὥὯὫὮὧὣὦὠὦὯὤ
                        },
                        bursts = retired ? BurstRules(id) : null,
                        attackType = costume.ὥὯὭὨὡὦὦὬὥὭὥ, effects = skill.BuffId.Where(n => n > 0).Select(n => Effect(n)).ToArray()
                    } };
            }).ToArray(),
            bursts = retired || c.ὠὪὭὪὨὥὬὮὥὤὧ == Side.TT_BLUE ? BurstRules(c.ὥὤὩὢὩὯὢὧὮὢὬ) : null,
            immunity = Immunity(basic.ὤὠὨὮὧὭὨὤὦὬὭ),
            targetType = basic.ὨὮὬὤὥὩὯὮὧὩὨ, spGain = basic.ὦὯὭὯὡὫὣὩὯὮὫ, attackType = basic.ὥὯὭὨὡὦὦὬὥὭὥ,
            range = basic.ὤὣὤὣὨὣὬὤὭὩὪ, rangeCount = basic.ὥὯὫὮὧὣὦὠὦὯὤ,
            element = c.ὡὬὤὣὡὠὣὩὯὡὥ.Element, knockback = basic.ὠὣὦὪὦὨὧὠὪὨὪ == 0 ? null : Effect(basic.ὠὣὦὪὦὨὧὠὪὨὪ),
            effects = c.ὤὦὦὬὤὤὧὣὮὭὠ.Where(id => id > 0).Select(id => Effect(id)).ToArray()
        };
    }

    internal static bool IsDestructible(Unit c) => c.ὡὬὤὣὡὠὣὩὯὡὥ.Type == 3;

    internal static int Reservation(Unit c) => c.ὡὡὣὥὡὥὧὧὫὤὫ ? -1 : c.ὫὥὮὨὢὭὬὦὮὢὡ;

    private static object Character(Unit c, bool input, int id, Func<Unit?, int?> localId, bool retired = false)
    {
        var skill = c.ὧὭὣὣὪὦὠὨὧὫὡ;
        var basis = input && !retired ? c.ὧὩὤὯὬὣὪὨὩὨὨ : null;
        return new
        {
            rules = input ? RulesFor(c, retired) : null,
            id, battleId = c.ὨὭὮὧὯὢὯὧὭὨὯ, character = c.ὢὧὥὬὤὦὡὪὨὮὡ, cell = c.ὮὪὭὫὦὥὫὯὯὨὥ,
            spawned = input && c.ὠὪὭὪὨὥὬὮὥὤὧ == Side.TT_RED && c.ὡὬὤὣὡὠὣὩὯὡὥ.Type == 5 ? true : (bool?)null,
            pet = input && c.ὠὪὭὪὨὥὬὮὥὤὧ == Side.TT_BLUE && c.ὦὫὢὧὯὣὠὧὢὨὣ ? true : (bool?)null,
            destructible = input && IsDestructible(c) ? true : (bool?)null,
            hp = c.ὭὮὬὯὯὢὪὣὥὠὭ(), maxHp = c.ὡὯὮὮὫὢὧὮὫὦὦ(), chain = c.ὢὯὪὬὦὬὪὧὬὯὧ,
            costume = c.ὥὤὩὢὩὯὢὧὮὢὬ, level = c.ὤὢὡὤὤὨὬὤὭὩὢ,
            action = retired ? 0 : Reservation(c),
            burst = !retired && c.ὫὥὮὨὢὭὬὦὮὢὡ > 0 ? c.ὧὥὯὠὭὫὢὯὯὨὪ(c.ὫὥὮὨὢὭὬὦὮὢὡ) : 0,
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
            cooldownReductions = c.ὤὪὣὠὯὦὪὤὢὥὫ,
            buffs = retired ? null : c.ὣὧὧὯὪὠὯὧὦὨὯ.Select(b => new { id = b.ὧὬὨὫὨὧὪὤὦὮὮ.Id, type = b.ὧὬὨὫὨὧὪὤὦὮὮ.ClassType,
                external = input ? External(b.ὧὬὨὫὨὧὪὤὦὮὮ) : null,
                sourceUnit = localId(b.ὫὢὯὭὯὣὪὬὣὣὫ), source = b.ὫὢὯὭὯὣὪὬὣὣὫ?.ὨὭὮὧὯὢὯὧὭὨὯ, duration = b.ὯὩὠὬὡὪὦὦὦὡὬ, elapsed = b.ὧὭὦὡὣὯὯὨὠὡὧ,
                sourceCostume = b.ὥὤὩὢὩὯὢὧὮὢὬ, sourceBurst = b.ὫὢὤὨὬὠὮὦὬὯὦ, targetCount = b.ὭὣὧὢὯὨὣὠὤὠὯ,
                stacks = b.ὬὮὥὩὫὬὫὤὫὦὢ(), effectiveStacks = b.ὦὪὬὪὭὯὢὬὢὪὠ() ? b.ὬὭὩὥὠὨὪὫὧὧὭ() : (int?)null,
                perStack = b.ὧὪὠὮὣὥὣὤὢὮὮ, value = b.ὢὣὯὦὤὦὨὥὥὩὤ,
                shield = b is ὠὧὬὬὭὡὯὧὣὪὯ guard ? guard.ὯὢὬὪὢὣὧὫὫὬὫ : (long?)null,
                maxShield = b is ὠὧὬὬὭὡὯὧὣὪὯ energy ? energy.ὭὫὭὬὯὩὩὬὪὮὣ : (long?)null,
                dodges = b is ὭὡὢὮὪὪὦὪὢὠὨ dodge ? dodge.ὦὠὢὯὯὩὧὧὠὨὡ() : (int?)null }).ToArray()
        };
    }
}
