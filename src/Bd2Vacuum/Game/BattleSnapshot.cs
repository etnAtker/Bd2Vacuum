using Side = ὭὯὩὬὩὥὤὩὨὡὯ;
using Unit = ὦὦὮὢὬὦὤὫὦὩὤ;
using BattleStatKind = ὯὦὤὫὡὧὠὬὠὫὠ;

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
        var rule = ὭὬὥὥὩὫὭὩὫὡὠ.ὠὩὦὭὢὢὤὥὮὯὩ(group)
            ?? throw new InvalidDataException($"缺少免疫组 {group}");
        return new { rule.Id, rule.BuffClassType, rule.BuffSubType, rule.BuffGroupType };
    }

    private static object? External(Proto.Design.common.BuffTable e)
    {
        if (e.BuffMakerType is not (2 or 6)) return null;
        object? child = null;
        if (e.AddBuffId > 0 && e.ClassType is "WoundedAddBuff" or "ChainAddBuff")
        {
            var linked = ὭὬὥὥὩὫὭὩὫὡὠ.ὭὫὭὤὣὤὤὢὦὩὢ(e.AddBuffId)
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
        var world = bpm.ὠὧὨὡὠὡὢὮὦὧὫ;
        if (world == null) throw new NotSupportedException("无法读取战斗逻辑处理器");
        var deck = world.ὨὦὥὮὣὤὨὢὪὧὯ;
        if (deck == null || deck.DeathTimeStartTurnPvE == -1 || bpm.IsTotalWar() || bpm.IsPVPMode()) return null;
        var effect = ὭὬὥὥὩὫὭὩὫὡὠ.ὭὫὭὤὣὤὤὢὦὩὢ(ὭὩὫὨὤὤὣὣὠὠὩ.ὥὤὪὪὭὪὭὮὯὢὣ);
        if (effect == null || effect.ClassType != "DeathTime" || effect.BuffCountType != 2 || effect.BuffTurn != 0)
            throw new NotSupportedException("无法核对关卡的 DeathTime 效果配置");
        return new { deckId = deck.Id, startTurn = deck.DeathTimeStartTurnPvE,
            effect.Id, effect.BuffValue, effect.MagicValue };
    }

    internal static object[] DeathCells(BattlePlayManager bpm)
    {
        var grid = bpm.ὠὧὨὡὠὡὢὮὦὧὫ?.ὦὤὭὥὡὬὢὤὨὣὥ;
        if (grid == null) throw new NotSupportedException("无法读取战斗格子效果");
        var result = new List<object>();
        for (int cell = 0; cell < bpm.GetMaxBattleGridCount(); cell++)
        {
            var (permanent, turns) = grid.ὯὥὫὠὡὭὫὧὡὣὯ(Side.TT_BLUE, cell);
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
            maxSp = ὭὩὫὨὤὤὣὣὠὠὩ.ὭὢὫὨὬὩὨὪὭὢὬ, minDamage = ὭὩὫὨὤὤὣὣὠὠὩ.ὨὯὨὪὣὮὥὫὥὯὧ, chainRate = ὭὩὫὨὤὤὣὣὠὠὩ.ὣὮὥὧὦὬὡὪὭὩὯ,
            hpLimit = ὭὩὫὨὤὤὣὣὠὠὩ.ὥὩὥὢὢὬὧὢὪὠὬ, maxDefense = ὭὩὫὨὤὤὣὣὠὠὩ.ὫὣὬὤὭὫὣὫὥὥὡ,
            spReductionMin = ὭὩὫὨὤὤὣὣὠὠὩ.ὧὥὫὧὡὥὣὨὥὯὢ, spReductionMax = ὭὩὫὨὤὤὣὣὠὠὩ.ὬὢὥὬὭὧὨὪὬὭὮ,
            damageRate = bpm.ὠὧὨὡὠὡὢὮὦὧὫ?.ὨὦὥὮὣὤὨὢὪὧὯ?.DamageRate,
            healthRate = bpm.ὠὧὨὡὠὡὢὮὦὧὫ?.ὨὦὥὮὣὤὨὢὪὧὯ?.HealthRate,
            deathTime = DeathTime(bpm), deathCells = DeathCells(bpm), board = Board(bpm, false, true, preparing: true)
        });
    }

    internal static object Board(BattlePlayManager bpm, bool logic, bool input = false, bool preparing = false)
    {
        var world = bpm.ὠὧὨὡὠὡὢὮὦὧὫ;
        Unit[] Units(Side side) => (logic ? world.ὬὯὡὫὨὡὠὧὠὮὭ(side) : bpm.GetTeamBattleCharList(side))
            .Where(c => c.ὨὮὠὢὧὣὯὫὨὢὭ != 0).ToArray();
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
            int number = source.ὪὦὮὢὢὯὡὭὤὪὭ;
            if (number <= 0 || !source.ὣὧὨὩὨὨὩὯὭὪὣ && source.ὠὫὬὫὤὠὭὪὣὤὡ.Type is not (3 or 5)) return null;
            foreach (var member in blue.Concat(red))
                if (member.ὪὦὮὢὢὯὡὭὤὪὭ == number)
                {
                    if (source.ὨὮὠὢὧὣὯὫὨὢὭ != member.ὨὮὠὢὧὣὯὫὨὢὭ || source.ὡὡὡὨὣὤὧὢὮὥὣ != member.ὡὡὡὨὣὤὧὢὮὥὣ)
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
            var sequence = (logic ? world.ὭὩὫὦὧὪὭὠὨὩὤ(side) : bpm.GetTeamBattleCharSequenceList(side))
                .Where(c => c.ὨὮὠὢὧὣὯὫὨὢὭ != 0).ToArray();
            var units = side == Side.TT_BLUE ? blue : red;
            int Id(Unit unit) => !preparing ? unit.ὪὦὮὢὢὯὡὭὤὪὭ :
                LocalId(unit) ?? throw new InvalidDataException("战斗队列与盘面角色不一致");
            var result = new
            {
                sp = (logic ? world.ὭὧὠὮὢὩὡὮὠὫὣ(side) : bpm.GetPlayData(side)).ὥὭὮὦὡὥὩὠὢὬὫ,
                order = sequence.Select(Id).ToArray(),
                units = units.Select(c => Character(c, input, Id(c), SourceId)).ToArray()
            };
            return result;
        }
        var allies = Team(Side.TT_BLUE);
        var enemies = Team(Side.TT_RED);
        return new { blue = allies, red = enemies,
            retired = retired.Select((c, i) => Character(c, true,
                preparing ? blue.Length + red.Length + i + 1 : c.ὪὦὮὢὢὯὡὭὤὪὭ, SourceId, retired: true)).ToArray(),
            result = logic ? world.ὠὮὭὠὦὤὬὬὮὨὯ.ὠὬὤὫὡὧὦὪὢὡὭ.ToString() : bpm.GetBattleResultType().ToString() };
    }

    private static (double BuffValue, double MagicValue, int BuffTurn, int OverLapCount, int OverLapMax, int OverLapRedeucePerTurn)
        EffectValues(Unit? source, Proto.Design.common.BuffTable effect)
    {
        // 客户端按施法者取首个同号效果。这里是潜能生效后的完整数值，爆发另按所选档位叠加。
        var row = source?.ὩὢὩὮὢὪὥὥὠὩὭ.Find(e => e.ὢὯὯὦὯὧὪὨὢὭὮ == effect.Id);
        return row == null
            ? (effect.BuffValue, effect.MagicValue, effect.BuffTurn, effect.OverLapCount, effect.OverLapMax, effect.OverLapRedeucePerTurn)
            : (row.ὥὦὬὤὪὯὬὨὡὭὩ, row.ὫὣὭὮὨὭὦὡὬὥὡ, row.ὬὤὦὭὢὬὠὠὨὦὥ, row.ὥὤὨὤὧὮὯὩὦὠὣ, row.ὨὮὨὫὯὣὡὨὣὥὫ, row.ὧὪὠὩὥὭὧὩὡὨὠ);
    }

    private static object RulesFor(Unit c, bool retired)
    {
        var basic = c.ὩὬὮὧὨὪὤὦὫὯὫ;
        object Summon(int character)
        {
            var table = ὡὡὠὠὤὡὧὭὧὨὮ.ὦὭὨὮὢὨὨὨὨὠὫ(character) ?? throw new InvalidDataException($"缺少召唤物 {character}");
            var pet = ὢὠὥὠὫὩὨὬὤὬὥ.ὭὦὫὬὭὤὤὥὣὫὤ(table.DefaultCostumeId) ?? throw new InvalidDataException($"缺少召唤物 {character} 的默认服装");
            var skill = ὭὬὥὥὩὫὭὩὫὡὠ.ὬὢὪὫὥὢὩὬὩὯὦ(pet.ὣὩὣὥὢὧὡὨὫὣὯ, 0) ?? throw new InvalidDataException($"缺少召唤物 {character} 的技能");
            return new
            {
                character, costume = table.DefaultCostumeId, stats = table.Type == 5 ? SpawnStats(table) : null,
                skill = new { skill.Cooldown, skill.SpReqCount, skill.SkillUseRate, skill.AttackRange, skill.AttackRangeCount,
                    skill.TargetType, skill.MainTargetType, skill.MainTargetValue, skill.RepeatCount },
                rules = new
                {
                    immunity = Immunity(pet.ὮὤὭὫὯὯὬὡὦὩὫ),
                    element = table.Element, targetType = pet.ὦὭὢὯὮὧὨὯὮὢὬ, spGain = pet.ὮὣὣὮὣὧὦὦὬὭὤ, attackType = pet.ὫὡὨὯὨὨὨὭὯὣὯ,
                    range = pet.ὭὠὭὧὫὮὭὨὪὬὥ, rangeCount = pet.ὧὥὭὦὨὬὣὮὥὥὢ,
                    knockback = pet.ὦὩὪὥὬὡὨὫὮὦὣ == 0 ? null : Effect(pet.ὦὩὪὥὬὡὨὫὮὦὣ, null, false),
                    effects = skill.BuffId.Where(n => n > 0).Select(n => Effect(n, null, allowSummon: false)).ToArray()
                }
            };
        }
        object Field(int id)
        {
            var field = ὭὡὯὢὭὯὠὫὬὪὢ.ὢὩὨὮὭὤὩὩὬὨὤ(id) ?? throw new InvalidDataException($"缺少场地效果表 {id}");
            return new { field.Id, field.TeamType, effect = Effect(field.BuffID, null, false) };
        }
        object Effect(int id, Unit? source, bool includeCondition = true, bool allowSummon = true, bool allowAura = true)
        {
            var effect = ὭὬὥὥὩὫὭὩὫὡὠ.ὭὫὭὤὣὤὤὢὦὩὢ(id) ?? throw new InvalidDataException($"缺少效果表 {id}");
            var condition = includeCondition && effect.ConditionAddBuffId > 0
                ? ὭὬὥὥὩὫὭὩὫὡὠ.ὧὮὤὬὪὤὫὥὭὠὫ(effect.BuffConditionId) : null;
            var values = EffectValues(source, effect);
            return new { effect.Id, effect.ClassType, effect.SubType, values.BuffTurn, effect.StatType,
                effect.BuffType, effect.BuffMakerType, effect.BuffCountType, values.OverLapCount, values.OverLapMax, values.OverLapRedeucePerTurn,
                values.BuffValue, values.MagicValue, effect.OwnerType, effect.AddBuffId, effect.BuffApplyType,
                effect.ConditionAddBuffId, condition, groups = effect.BuffGroup.ToArray(),
                immunity = effect.ClassType == "Immune" ? Immunity((int)values.BuffValue) : null,
                summon = allowSummon && includeCondition && effect.ClassType == "Summon" ? Summon((int)values.BuffValue) : null,
                collision = includeCondition && effect.ClassType == "KnockBack" && effect.AddBuffId > 0
                    ? Effect(effect.AddBuffId, source, false) : null,
                revival = includeCondition && effect.ClassType == "Revival" && effect.AddBuffId > 0
                    ? Effect(effect.AddBuffId, source, false) : null,
                wounded = includeCondition && effect.ClassType == "WoundedAddBuff" && effect.AddBuffId > 0
                    ? Effect(effect.AddBuffId, source, false) : null,
                counted = includeCondition && effect.ClassType is ("HitTargetBuffGroupCountAddBuff" or "BuffGroupCheckAddBuff" or
                    "ChainAddBuff" or "BuffGroupCancel") && effect.AddBuffId > 0
                    ? Effect(effect.AddBuffId, source, false) : null,
                aura = allowAura && effect.ClassType == "Aura" && effect.AddBuffId > 0
                    ? Effect(effect.AddBuffId, source, false, allowAura: false) : null,
                fields = !includeCondition || effect.ClassType != "BattleAreaBuff" ? null :
                    new[] { (int)values.BuffValue, (int)values.MagicValue }.Where(n => n > 0).Select(Field).ToArray(),
                alternate = condition == null ? null : Effect(effect.ConditionAddBuffId, source, false) };
        }
        object? BurstRules(int costume) => ὢὠὥὠὫὩὨὬὤὬὥ.ὧὣὥὯὯὭὧὭὣὡὧ(costume)
            ?.OrderBy(b => b.Id).Select(b => new
            {
                b.Id, b.SpReqCount, b.ModifyAttackRange, b.ModifyAttackRangeCount, b.ModifyRepeatCount,
                b.CooldownDecreaseValue, b.ModifyAttackType, b.ModifyValue, b.ValueType, b.BuffOrder, b.BuffPriority,
                effects = b.BurstBuff.Where(id => id > 0).Select(id => Effect(id, c)).ToArray()
            }).ToArray();
        return new
        {
            reservations = c.ὡὡὡὨὣὤὧὢὮὥὣ != Side.TT_RED ? null : c.ὦὧὢὫὮὢὪὤὫὡὪ?.Where(id => id > 0).Select(id =>
            {
                var costume = ὢὠὥὠὫὩὨὬὤὬὥ.ὭὦὫὬὭὤὤὥὣὫὤ(id) ?? throw new InvalidDataException($"缺少服装 {id}");
                var skill = ὭὬὥὥὩὫὭὩὫὡὠ.ὬὢὪὫὥὢὩὬὩὯὦ(costume.ὣὩὣὥὢὧὡὨὫὣὯ, ὢὠὥὠὫὩὨὬὤὬὥ.ὩὣὪὡὫὠὢὮὥὦὤ)
                    ?? throw new InvalidDataException($"缺少服装 {id} 的技能");
                return new { costume = id, skill.SpReqCount, skill.Cooldown, skill.SkillUseRate,
                    alternate = id == c.ὩὯὬὨὧὩὠὭὨὭὬ ? null : new
                    {
                        skill.AttackRange, skill.AttackRangeCount, skill.TargetType, skill.MainTargetType, skill.MainTargetValue, skill.RepeatCount,
                        basic = new
                        {
                            immunity = Immunity(costume.ὮὤὭὫὯὯὬὡὦὩὫ),
                            targetType = costume.ὦὭὢὯὮὧὨὯὮὢὬ, spGain = costume.ὮὣὣὮὣὧὦὦὬὭὤ, attackType = costume.ὫὡὨὯὨὨὨὭὯὣὯ,
                            range = costume.ὭὠὭὧὫὮὭὨὪὬὥ, rangeCount = costume.ὧὥὭὦὨὬὣὮὥὥὢ
                        },
                        bursts = retired ? BurstRules(id) : null,
                        attackType = costume.ὫὡὨὯὨὨὨὭὯὣὯ, effects = skill.BuffId.Where(n => n > 0).Select(n => Effect(n, c)).ToArray()
                    } };
            }).ToArray(),
            bursts = retired || c.ὡὡὡὨὣὤὧὢὮὥὣ == Side.TT_BLUE ? BurstRules(c.ὩὯὬὨὧὩὠὭὨὭὬ) : null,
            immunity = Immunity(basic.ὮὤὭὫὯὯὬὡὦὩὫ),
            targetType = basic.ὦὭὢὯὮὧὨὯὮὢὬ, spGain = basic.ὮὣὣὮὣὧὦὦὬὭὤ, attackType = basic.ὫὡὨὯὨὨὨὭὯὣὯ,
            range = basic.ὭὠὭὧὫὮὭὨὪὬὥ, rangeCount = basic.ὧὥὭὦὨὬὣὮὥὥὢ,
            element = c.ὠὫὬὫὤὠὭὪὣὤὡ.Element, knockback = basic.ὦὩὪὥὬὡὨὫὮὦὣ == 0 ? null : Effect(basic.ὦὩὪὥὬὡὨὫὮὦὣ, c),
            effects = c.ὯὨὭὩὬὧὬὮὬὭὯ.Where(id => id > 0).Select(id => Effect(id, c)).ToArray()
        };
    }

    internal static bool IsDestructible(Unit c) => c.ὠὫὬὫὤὠὭὪὣὤὡ.Type == 3;

    internal static int Reservation(Unit c) => c.ὥὡὨὡὪὠὨὨὬὠὩ ? -1 : c.ὯὪὦὢὨὦὯὠὪὧὮ;

    private static object Character(Unit c, bool input, int id, Func<Unit?, int?> localId, bool retired = false)
    {
        var skill = c.ὤὨὥὥὢὨὬὣὪὬὨ;
        var basis = input && !retired ? c.ὧὥὠὤὣὯὢὢὠὢὪ : null;
        return new
        {
            rules = input ? RulesFor(c, retired) : null,
            id, battleId = c.ὪὦὮὢὢὯὡὭὤὪὭ, character = c.ὨὮὠὢὧὣὯὫὨὢὭ, cell = c.ὧὯὣὨὭὢὮὯὡὦὩ,
            spawned = input && c.ὡὡὡὨὣὤὧὢὮὥὣ == Side.TT_RED && c.ὠὫὬὫὤὠὭὪὣὤὡ.Type == 5 ? true : (bool?)null,
            pet = input && c.ὡὡὡὨὣὤὧὢὮὥὣ == Side.TT_BLUE && c.ὣὧὨὩὨὨὩὯὭὪὣ ? true : (bool?)null,
            destructible = input && IsDestructible(c) ? true : (bool?)null,
            hp = c.ὭὮὪὦὩὥὯὡὯὫὭ(), maxHp = c.ὨὣὬὡὥὥὮὮὣὣὨ(), chain = c.ὧὤὡὦὬὫὨὣὮὫὧ,
            costume = c.ὩὯὬὨὧὩὠὭὨὭὬ, level = c.ὩὥὮὫὩὯὩὮὩὫὦ,
            action = retired ? 0 : Reservation(c),
            burst = !retired && c.ὯὪὦὢὨὦὯὠὪὧὮ > 0 ? c.ὬὯὩὪὩὨὥὫὫὤὫ(c.ὯὪὦὢὨὦὯὠὪὧὮ) : 0,
            baseStats = basis == null ? null : new
            {
                CST_PHYSICALDAMAGE = basis.ὡὭὯὫὢὫὮὬὦὮὤ, CST_MAGICDAMAGE = basis.ὪὦὫὭὬὧὣὢὨὡὮ,
                CST_PHYSICALDEFENSE = basis.ὪὬὩὠὬὩὢὠὬὭὨ, CST_MAGICDEFENSE = basis.ὭὠὭὨὮὨὬὭὪὦὢ,
                CST_CRITICALCHANCE = basis.ὯὮὣὧὪὦὥὭὡὢὮ, CST_CRITICALDAMAGERATE = basis.ὣὠὧὡὥὣὪὨὮὪὡ,
                CST_ELEMENT_DAMAGE = basis.ὯὮὫὣὢὡὮὯὬὥὥ, CST_ELEMENT_RESISTANCE = basis.ὬὩὢὠὮὩὤὯὦὢὯ
            },
            stats = Enum.GetValues(typeof(BattleStatKind)).Cast<BattleStatKind>().ToDictionary(s => s.ToString(), s => c.ὩὣὭὭὭὨὦὬὧὤὮ(s)),
            skill = skill == null ? null : new { skill.Id, skill.GroupId, skill.Cooldown, skill.SpReqCount,
                skill.AttackType, skill.AttackRange, skill.AttackRangeCount, skill.AttackMoveType, skill.TargetType, skill.MainTargetType,
                skill.MainTargetValue, skill.RepeatCount },
            effects = c.ὯὨὭὩὬὧὬὮὬὭὯ.ToArray(), skillTurns = c.ὥὬὨὩὠὮὩὧὯὯὪ,
            cooldownReductions = c.ὤὪὭὮὦὩὧὢὥὮὣ,
            buffs = retired ? null : c.ὤὯὡὭὤὠὣὪὮὡὮ.Select(b => new { id = b.ὧὡὡὠὬὮὥὡὨὧὮ.Id, type = b.ὧὡὡὠὬὮὥὡὨὧὮ.ClassType,
                external = input ? External(b.ὧὡὡὠὬὮὥὡὨὧὮ) : null,
                sourceUnit = localId(b.ὯὮὨὤὫὫὯὯὯὠὩ), source = b.ὯὮὨὤὫὫὯὯὯὠὩ?.ὪὦὮὢὢὯὡὭὤὪὭ, duration = b.ὬὤὦὭὢὬὠὠὨὦὥ, elapsed = b.ὯὣὩὮὫὦὩὯὣὠὮ,
                sourceCostume = b.ὩὯὬὨὧὩὠὭὨὭὬ, sourceBurst = b.ὫὮὢὡὨὣὧὢὨὢὤ, targetCount = b.ὩὫὣὩὧὠὣὮὤὨὤ,
                stacks = b.ὡὮὨὫὥὥὠὫὧὣὯ(), effectiveStacks = b.ὪὨὩὠὤὧὡὯὣὨὣ() ? b.ὢὠὩὧὥὥὡὯὫὠὭ() : (int?)null,
                perStack = b.ὥὦὬὤὪὯὬὨὡὭὩ, value = b.ὢὢὥὮὤὩὩὤὬὯὡ,
                shield = b is ὫὥὤὩὯὪὮὦὫὯὮ guard ? guard.ὬὠὯὩὩὭὡὫὯὫὩ : (long?)null,
                maxShield = b is ὫὥὤὩὯὪὮὦὫὯὮ energy ? energy.ὭὮὦὢὡὪὥὫὫὥὢ : (long?)null,
                dodges = b is ὭὡὬὠὤὠὫὬὮὮὪ dodge ? dodge.ὤὮὣὢὯὮὣὥὮὨὫ() : (int?)null }).ToArray()
        };
    }
}
