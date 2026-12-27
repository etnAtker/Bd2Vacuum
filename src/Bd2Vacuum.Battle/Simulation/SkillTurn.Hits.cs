namespace Bd2Vacuum.Battle;

internal sealed partial class SkillTurn
{
    private void HitSp(Skill skill, int repeat = 0)
    {
        if (skill.GainPerHit != 0) ChangeSp(player, skill.GainPerHit);
        int delta = (repeat == 0 ? skill.TargetSpGain : 0) - skill.DrainPerHit;
        if (delta != 0) ChangeSp(!player, delta);
    }

    // 技能本身带有无视闪避标记时，首段也必须命中，不能等命中后再检查目标的效果。
    private static bool IgnoresDodge(Skill skill)
    {
        if (skill.SelfDestruct) return true;
        static bool Marked(Modifier[] effects)
        {
            foreach (var m in effects) if (m.Kind == ModifierKind.DodgeIgnore) return true;
            return false;
        }
        return Marked(skill.Hostile) || Marked(skill.Team) || Marked(skill.Self);
    }

    private void ResolveStatuses(Skill skill, int[] ids, int mainTarget)
    {
        bool ignoreDodge = IgnoresDodge(skill);
        bool chain = player || skill.Hostile.Any(m => m.Kind == ModifierKind.Dot);
        for (int repeat = 0; repeat < (chain ? skill.Repeats : 1); repeat++)
        {
            if (!units.TryGetValue(skill.Actor, out var caster) || caster.Hp == 0) break;
            int gain = 0;
            foreach (int id in ids)
            {
                if (id == 0 || !units.TryGetValue(id, out var victim) || victim.Hp == 0 || !ignoreDodge && Evaded(id)) continue;
                HitSp(skill);
                ApplyHostile(skill, id, repeat, beforeHit: true, mainTarget);
                ApplyHostile(skill, id, repeat, beforeHit: false, mainTarget);
                // 纯持续伤害的每段命中结算受击和连锁，扣血留到回合末。
                if (!chain) continue;
                Wounded(id, skill.Actor, repeat, 0);
                int next = NextChain(skill.Actor, id, victim.Chain);
                units[id] = units[id] with { Chain = next };
                gain = Math.Max(gain, next - victim.Chain);
            }
            ApplyChainGain(skill.Actor, gain);
        }
    }

    private void ResolveInstantDeath(Skill skill, int[] ids)
    {
        // 即死不产生伤害事件，阵亡格仍记连锁，只有存活目标结算一次 SP。
        foreach (int id in ids)
        {
            if (id == 0 || !units.ContainsKey(id)) continue;
            if (units[id].Hp > 0) HitSp(skill);
            Kill(id, skill.Actor, skill.PurgeOnDeath);
        }
    }

    private void ResolveHits(Skill skill, int[] ids, int mainTarget, int count, int remaining)
    {
        bool ignoreDodge = IgnoresDodge(skill);
        for (int repeat = 0; repeat < skill.Repeats && units.TryGetValue(skill.Actor, out var actor) && actor.Hp > 0; repeat++)
        {
            int gain = 0;
            foreach (int id in ids)
            {
                if (!units.ContainsKey(skill.Actor)) break;
                if (id == 0 || !units.TryGetValue(id, out var target)) continue;
                if (target.Hp == 0)
                {
                    // 范围内的阵亡单位仍占格。再次命中只保留本段的连锁增量。
                    units[id] = units[id] with { Chain = NextChain(skill.Actor, id, 0) };
                    continue;
                }
                if (!ignoreDodge && Evaded(id)) continue;
                HitSp(skill, repeat);
                ApplyHostile(skill, id, repeat, beforeHit: true, mainTarget);
                if (skill.DamageOnMain is bool main && main != (id == mainTarget) ||
                    skill.DamageGroup != 0 && GroupStacks(id, skill.DamageGroup) == 0)
                {
                    ApplyHostile(skill, id, repeat, beforeHit: false, mainTarget);
                    continue;
                }
                var condition = skill.Condition;
                bool matched = condition != null && MatchesDamage(condition.When, skill.Actor, id, mainTarget);
                if (condition is ConditionalDeath death && matched == death.OnMatch)
                {
                    Kill(id, skill.Actor, death.Purge);
                    continue;
                }
                var replacement = matched ? condition as ReplaceDamage : null;
                var effect = replacement?.Effect ?? skill.Damage!;
                if (effect.ClassType == "DotDamage" && Immune(target, effect))
                {
                    ApplyHostile(skill, id, repeat, beforeHit: false, mainTarget);
                    continue;
                }
                double perTarget = replacement?.RatePerTarget ?? skill.RatePerTarget;
                if (perTarget != 0) effect = effect with { Rate = effect.Rate + perTarget * count };
                if (skill.RatePerSp != 0) effect = effect with { Rate = effect.Rate + skill.RatePerSp * skill.Cost };
                if (remaining != 0) effect = effect with { Rate = effect.Rate + remaining * skill.RatePerRemainingSp };
                long received = Strike(skill, id, effect, repeat, trueOverride: replacement?.TrueDamage);
                if (hasChainAdd && units.TryGetValue(id, out var hit))
                    gain = Math.Max(gain, hit.Chain - target.Chain);
                if (skill.Knockback is { } push)
                    Displace(skill, id, effect, push.Direction, push.Distance, push.CrashRate, repeat);
                if (!units.TryGetValue(id, out var survivor) || survivor.Hp == 0) continue;
                ApplyHostile(skill, id, repeat, beforeHit: false, mainTarget);
                Wounded(id, skill.Actor, repeat, received);
                if (repeat != 0) continue;
                if (skill.TargetCooldownChange != 0)
                    foreach (var key in turns.Keys.Where(k => k.Actor == id).ToArray())
                        turns[key] += skill.TargetCooldownChange;
            }
            ApplyChainGain(skill.Actor, gain);
        }
        if (skill.Trigger is { } trigger) ApplyCounted(skill.Actor, ids, trigger);
        if (skill.SelfDestruct && units.ContainsKey(skill.Actor)) SelfDestruct(skill);
    }

    // 每段按单个目标的最大连锁增量追加，下一段开始使用新属性。
    private void ApplyChainGain(int actor, int gain)
    {
        if (!hasChainAdd || gain <= 0 || !units.TryGetValue(actor, out var source) || source.Hp == 0) return;
        foreach (var mark in Active(actor, ModifierKind.ChainAdd).ToArray())
            for (int i = 0; i < gain; i++) Apply(mark.OnHit!, actor, actor);
    }

    private void SelfDestruct(Skill skill)
    {
        if (units[skill.Actor].Spawned) RemoveEnemy(skill.Actor);
        else if (battle.FindPet(skill.Actor, summons) != null) RemovePet(skill.Actor);
        else
        {
            buffs.RemoveAll(b => b.Target == skill.Actor);
            units[skill.Actor] = units[skill.Actor] with { Hp = 0, Chain = 0 };
            RemoveSummons(skill.Actor);
            RefreshAuras();
        }
    }

    private bool MatchesDamage(DamageCondition rule, int actor, int id, int mainTarget)
    {
        var target = units[id];
        int chain = NextChain(actor, id, target.Chain);
        if (rule.RequiredEffect != 0) return buffs.Any(b => b.Target == id && b.Effect.Id == rule.RequiredEffect && b.Stacks >= rule.RequiredStacks);
        return rule.MainTarget is bool main && main == (id == mainTarget) ||
            rule.Multiple > 1 && chain % rule.Multiple == 0 ||
            rule.ChainMinimum >= 2 && chain >= rule.ChainMinimum ||
            rule.ChainMaximum >= 2 && chain <= rule.ChainMaximum ||
            rule.DebuffMinimum >= 2 && StatusCount(id, 1) >= rule.DebuffMinimum ||
            rule.TargetElements.Contains(target.Element) ||
            rule.TargetAttackTypes.Length > 0 && rule.TargetAttackTypes.Contains(Magic(id) ? 1 : 0) ||
            rule.RequiredGroups.Length > 0 && buffs.Any(b => b.Target == id && Mod(b).Groups.Any(rule.RequiredGroups.Contains));
    }
}
