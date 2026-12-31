namespace Bd2Vacuum.Battle;

internal sealed partial class SkillTurn
{
    // 目标效果按顺序执行完毕才触发受击。反击只扣血，不再递归触发受击和连锁。
    private void Wounded(int id, int attacker, int repeat, long received)
    {
        var reactions = Has(id, ModifierKind.Wounded) ? Active(id, ModifierKind.Wounded).ToArray() : [];
        foreach (var b in reactions)
        {
            var m = Mod(b);
            if (m.SpOnHit != 0) ChangeSp(!player, m.SpOnHit);
            else if (b.OnHit is { } extra)
            {
                if (m.WoundedTarget == 2)
                {
                    var recipients = (player ? battle.Enemies : team)
                        .Where(member => units.TryGetValue(member.Id, out var u) && u.Hp > 0 && u.OnDestroyed == null).ToArray();
                    foreach (var member in recipients) Apply(extra, b.Source, member.Id, recipients.Length, b.SourceAction);
                }
                else
                {
                    int target = m.WoundedTarget == 0 ? attacker : b.Source;
                    if (units.TryGetValue(target, out var recipient) && recipient.Hp > 0) Apply(extra, b.Source, target, origin: b.SourceAction);
                }
            }
            else if (units.TryGetValue(attacker, out var attackerUnit) && attackerUnit.Hp > 0)
            {
                var owner = player ? battle.Opposing.Single(s => s.Actor == id) : battle.FindSkill(id, summons);
                if (m.WoundedTarget == 3)
                {
                    foreach (var victim in (player ? team : battle.Enemies)
                        .Where(u => u.OnDestroyed == null && units.ContainsKey(u.Id)).OrderBy(u => units[u.Id].Cell))
                        if (units.TryGetValue(victim.Id, out var alive) && alive.Hp > 0)
                            Strike(owner, victim.Id, b.Effect, repeat, counter: m);
                }
                else Strike(owner, attacker, b.Effect, repeat, counter: m, received: m.SubType == 10 ? received : null);
            }
        }
        Advance(1, id);
    }

    // 闪避以每段、每个目标为单位。成功时跳过伤害、连锁、附加状态和受击效果。
    private bool Evaded(int target)
    {
        if (Has(target, ModifierKind.DodgeIgnore)) return false;
        double chance = 0;
        foreach (var b in buffs)
        {
            if (b.Target != target || Mod(b) is not { Kind: ModifierKind.Dodge } m) continue;
            chance += Math.Max(0, b.Effect.Rate - (m.SubType == 0 ? b.Dodges * m.MagicRate : 0));
        }
        if (chance <= 0 || chance < 1 && (critical == null || critical.Next(100) > chance * 100)) return false;
        for (int i = buffs.Count - 1; i >= 0; i--)
        {
            var b = buffs[i];
            if (b.Target != target || Mod(b) is not { Kind: ModifierKind.Dodge } m) continue;
            if (m.SubType == 1 && b.Elapsed + 1 >= b.Effect.Duration) buffs.RemoveAt(i);
            else buffs[i] = m.SubType == 1 ? b with { Elapsed = b.Elapsed + 1 } : b with { Dodges = b.Dodges + 1 };
        }
        return true;
    }

    private (long Value, bool Immortal) DamageValue(Skill skill, int id, Effect effect,
        Buff? dot, Modifier? counter, long? crashHp, long? received, bool? trueOverride, bool reactive = false, double? vampire = null)
    {
        var actor = SourceUnit(skill.Actor);
        var target = units[id];
        // 普通持续伤害取创建者结算时的服装攻型。倍率与分组仍取施放时的档位。
        bool magic = dot == null ? skill.Magic : SourceSkill(skill.Actor).ForCostume(actor.ActiveCostume).Magic;
        bool trueDamage = trueOverride ?? (!reactive && counter == null && (dot == null ? skill.TrueDamage : Mod(dot).SubType == 1));
        double vulnerable = 0, boost = 0, barrier = 1;
        bool immune = false, immortal = false;
        foreach (var b in buffs)
        {
            if (b.Target != id && b.Target != skill.Actor) continue;
            var m = Mod(b);
            if (b.Target == id)
            {
                bool match = m.SubType == 0 || m.SubType == (magic ? 2 : 1);
                if (m.Kind == ModifierKind.Barrier && match) barrier *= 1 - b.TotalRate;
                if (m.Kind == ModifierKind.Vulnerable && (match || (m.SubType switch
                {
                    3 => actor.Element == 1,
                    4 => actor.Element == 0,
                    5 => actor.Element == 2,
                    6 => actor.Element == 4,
                    7 => actor.Element == 3,
                    8 => battle.FindPet(skill.Actor, summons) != null || actor.Spawned || !units.ContainsKey(skill.Actor),
                    9 => effect.Groups?.Contains((int)m.MagicRate) == true,
                    _ => false
                }))) vulnerable += b.TotalRate;
                immune |= m.Kind == ModifierKind.Immunity && m.SubType == (magic ? 8 : 7);
                immortal |= m.Kind == ModifierKind.Immortal;
            }
            if (b.Target != skill.Actor) continue;
            // 属性强化随目标本段命中前的连锁数生效，不改变角色面板。
            if (m.Kind == ModifierKind.Stat && (m.SubType == 21 && target.Chain >= m.MagicRate ||
                m.SubType == 22 && target.Chain <= m.MagicRate))
                actor = actor with { ElementDamage = actor.ElementDamage + b.Effect.Rate };
            if (m.Kind == ModifierKind.DotBoost && dot != null)
                boost += b.TotalRate;
            if (m.Kind == ModifierKind.NormalBoost && skill.Costume == 0 && dot == null && counter == null)
                boost += b.Effect.Rate;
            if (m.Kind != ModifierKind.DamageBoost) continue;
            bool enhanced = m.SubType switch
            {
                0 => true,
                3 => target.Chain >= m.MagicRate,
                4 => target.Chain <= m.MagicRate,
                6 => buffs.Any(mark => mark.Target == id && Mod(mark).Groups.Contains((int)m.MagicRate)),
                7 => trueDamage,
                8 => effect.Pure,
                9 or 10 => (SourceSkill(actor.Id).ForCostume(actor.ActiveCostume).Basic ??
                    throw new NotSupportedException("增伤判定缺少普攻选敌配置")).Skip == (m.SubType == 10),
                11 => (double)target.Hp / target.MaxHp >= m.MagicRate,
                12 => (double)target.Hp / target.MaxHp <= m.MagicRate,
                13 => (skill.BurstLevel > 0 && dot == null && counter == null ? skill :
                    SourceSkill(actor.Id).ForCostume(actor.ActiveCostume)).Repeats == m.MagicRate,
                15 => counter != null,
                _ => throw new NotSupportedException($"未支持增伤子类 {m.SubType}")
            };
            if (enhanced) boost += b.TotalRate;
        }
        // 普通增减益按状态条目计数。指定状态组按层数计，未叠层的每个状态计一层。
        long shieldBonus = 0;
        if (effect.Scaling != DamageScaling.None)
        {
            double factor = effect.ScalingValue;
            if (effect.Scaling == DamageScaling.CasterShield)
                shieldBonus = (long)(decimal)(factor * Active(actor.Id, ModifierKind.Shield).Sum(b => b.Shield));
            else
                effect = effect with { Rate = effect.Scaling switch
                {
                    DamageScaling.CasterBuffs => effect.Rate + factor * StatusCount(actor.Id, 0),
                    DamageScaling.TargetDebuffs => effect.Rate + factor * StatusCount(id, 1),
                    DamageScaling.TargetGroup => effect.Rate * GroupStacks(id, (int)factor),
                    DamageScaling.CasterGroup => effect.Rate * GroupStacks(actor.Id, (int)factor),
                    _ => throw new NotSupportedException("未知的伤害倍率条件")
                } };
        }
        bool rolled = !trueDamage && vampire == null && critical != null && (!player || battle.AllowPlayerCritical) &&
            dot == null && counter == null && skill.Costume >= 0 &&
            actor.CritChance is > 0 and < 1 && critical.NextDouble() < actor.CritChance;
        var rules = battle.Rules;
        if (target.Chain > 0)
        {
            double bonus = ChainBonus(skill.Actor, id, ModifierKind.ChainBonus);
            if (bonus != 0) rules = rules with { ChainRate = rules.ChainRate + bonus };
        }
        long value = vampire != null ? Simulator.VampireDamage(rules, actor, target, effect, boost) :
            Simulator.Damage(rules, crashHp is long max ? actor with { MaxHp = max } : actor, target, magic, effect,
            vulnerable, barrier, Math.Max(1, dot?.Stacks ?? 0), trueDamage,
            counter?.UseAttackerStat == true, rolled, deathLevel > 0 && Has(id, ModifierKind.DeathTime)
                ? deathLevel * battle.Rules.DeathTime!.MagicValue : 0, boost, received, shieldBonus);
        return (immune ? 0 : value, immortal);
    }

    private long Strike(Skill skill, int id, Effect effect, int repeat, Buff? dot = null, Modifier? counter = null,
        long? crashHp = null, long? received = null, bool? trueOverride = null)
    {
        var actor = SourceUnit(skill.Actor);
        var target = units[id];
        var vampire = dot == null && counter == null && crashHp == null && effect == skill.Damage ? skill.VampireHealRate : null;
        if (Has(skill.Actor, ModifierKind.DamageType))
        {
            int type = Mod(Active(skill.Actor, ModifierKind.DamageType).Last()).SubType;
            effect = effect with { Pure = type == 2 };
            trueOverride = type == 1;
        }
        var (value, immortal) = DamageValue(skill, id, effect, dot, counter, crashHp, received, trueOverride, vampire: vampire);
        // 追加伤害使用标记施加者的面板，先结算普通伤害再乘系数。合并扣血，只触发一次连锁与受击。
        if (hasReactiveDamage && dot == null && counter == null && crashHp == null)
            foreach (var mark in Active(id, ModifierKind.ReactiveDamage))
            {
                var source = mark.SourceAction ?? SourceSkill(mark.Source);
                long basis = DamageValue(source, id, mark.Effect with { Rate = 1 }, null, null, null, null, null, true).Value;
                value += (long)(decimal)(basis * mark.Effect.Rate);
            }
        long loss = value;
        for (int i = 0; !effect.Pure && i < buffs.Count && loss > 0; i++)
        {
            var buff = buffs[i];
            if (buff.Target != id || buff.Shield <= 0) continue;
            long absorbed = Math.Min(loss, buff.Shield);
            loss -= absorbed;
            if (absorbed == buff.Shield && Mod(buff).SubType == 0) buffs.RemoveAt(i--);
            else buffs[i] = buff with { Shield = buff.Shield - absorbed };
        }
        long hp = Math.Max(0, target.Hp - loss);
        if (hp == 0 && target.Hp > 0 && immortal) hp = 1;
        hits?.Add(new Hit(steps!.Count + (ending ? 0 : 1), skill.Actor, id, effect.Id, repeat,
            dot != null, value, target.Hp, hp, counter != null, crashHp != null));
        int chain = target.Chain;
        if (hp == 0)
        {
            hp = ResolveDeath(target, ref chain);
        }
        if (dot == null && counter == null && crashHp == null && actor.OnDestroyed == null)
        {
            chain = NextChain(skill.Actor, id, chain);
        }
        units[id] = units[id] with { Hp = hp, Chain = chain };
        if (loss >= target.Hp)
        {
            if (hp > 0) RefreshStats(id);
            RefreshAuras();
        }
        // 按本次伤害事件的数值回复，护盾吸收和剩余生命不会缩小回复基数。
        if (vampire is double rate && actor.Hp > 0)
        {
            long heal = (long)(decimal)(value * rate);
            units[actor.Id] = actor with { Hp = Math.Min(actor.MaxHp, actor.Hp + heal) };
        }
        if (hp == 0 && target.Spawned) RemoveEnemy(id);
        if (hp == 0)
        {
            if (battle.FindPet(id, summons) != null) RemovePet(id);
            else RemoveSummons(id);
        }
        if (hp == 0 && target.OnDestroyed is { } explosion)
        {
            // 退场效果以物件当前格为中心，作用于同侧存活单位，可引爆相邻物件。
            foreach (int cell in Area(target.Cell, explosion.Range, explosion.Radius))
            {
                var other = battle.Enemies.FirstOrDefault(e => units.TryGetValue(e.Id, out var u) &&
                    u.Cell == cell && u.Hp > 0);
                if (other == null) continue;
                if (explosion.Damage != null) Strike(explosion, other.Id, explosion.Damage, 0);
                else if (explosion.Team.Length != 0) Apply(explosion.Team.Single(), id, other.Id);
                else if (other.OnDestroyed == null) ApplyHostile(explosion, other.Id, 0, beforeHit: false);
            }
            Retire(id, explosion);
        }
        return value;
    }

    private int NextChain(int actor, int target, int current)
    {
        int next = current + 1 + (int)ChainBonus(actor, target, ModifierKind.Chain);
        if (hasChainLimit)
            foreach (var b in buffs)
                if (b.Target == actor && Mod(b).Kind == ModifierKind.ChainLimit)
                    next = Math.Min(next, Math.Max(0, (int)b.TotalRate - 1));
        return next;
    }

    private double ChainBonus(int actor, int target, ModifierKind kind)
    {
        double gain = 0;
        foreach (var b in buffs)
        {
            if (b.Target != actor && b.Target != target) continue;
            var m = Mod(b);
            if (m.Kind == kind && b.Target == (m.SubType == 0 ? actor : target))
                gain += kind == ModifierKind.ChainBonus ? b.TotalRate : b.Effect.Rate;
        }
        return gain;
    }

    private long ResolveDeath(Fighter target, ref int chain)
    {
        int id = target.Id;
        long hp = 0;
        var revive = Has(id, ModifierKind.Revival) ? Active(id, ModifierKind.Revival).SingleOrDefault() : null;
        buffs.RemoveAll(b => b.Target == id && (revive == null || Mod(b).Kind != ModifierKind.DeathTime));
        if (revive == null) chain = 0;
        else
        {
            hp = Math.Min(target.MaxHp, (long)(decimal)(target.MaxHp * revive.Effect.Rate));
            units[id] = target with { Hp = hp };
            if (Mod(revive).OnRevive is { } extra) Apply(extra, revive.Source, id, origin: revive.SourceAction);
            hp = units[id].Hp;
        }
        return hp;
    }
}
