namespace Bd2Vacuum.Battle;

internal sealed partial class SkillTurn
{
    private void Observe(Modifier m)
    {
        hasAura |= m.Aura != null;
        hasReactiveDamage |= m.Kind == ModifierKind.ReactiveDamage;
        hasChainAdd |= m.Kind == ModifierKind.ChainAdd;
        hasChainLimit |= m.Kind == ModifierKind.ChainLimit;
        hasImmunity |= m.Immunities.Length != 0;
    }

    private bool Immune(Fighter target, Effect effect, int[]? groups = null)
    {
        if (target.ImmuneTo(effect, groups)) return true;
        if (!hasImmunity || effect.CountType is 2 or 3) return false;
        foreach (var b in buffs)
            if (b.Target == target.Id)
                foreach (var rule in Mod(b).Immunities)
                    if (rule.Matches(effect, groups)) return true;
        return false;
    }

    private long ShieldValue(Effect effect, int source, int target, double rate) =>
        (long)(decimal)(Simulator.Basis(battle.Rules, effect.TargetBasis ? units[target] : SourceUnit(source), effect.Stat) * rate);

    // 子效果随光环范围即时增减。保留当次施法档位，离开范围的角色也要重算面板。
    private void RefreshAuras(bool restoring = false)
    {
        if (!hasAura) return;
        var changed = new HashSet<int>();
        var pending = new Dictionary<(int Target, int Effect), (int Source, Modifier Child)>();
        foreach (var b in buffs)
        {
            if (b.Aura is not { } aura || !units.TryGetValue(b.Target, out var owner) || owner.Hp == 0) continue;
            var cells = Area(owner.Cell, aura.Range, aura.Radius);
            var effect = aura.Child.Effect;
            var side = battle.Enemies.Any(e => e.Id == owner.Id) ? battle.Enemies : team;
            foreach (var member in side)
            {
                if (member.OnDestroyed != null || !units.TryGetValue(member.Id, out var u) || u.Hp == 0 ||
                    !cells.Contains(u.Cell)) continue;
                pending.TryAdd((u.Id, effect.Id), (owner.Id, aura.Child));
            }
        }
        // 在范围内连续受击时保留原护盾和吸收顺序。只有离开再进入才会获得新盾。
        buffs.RemoveAll(b =>
        {
            var m = Mod(b);
            if (m.CountType != 3) return false;
            var key = (b.Target, b.Effect.Id);
            if (pending.TryGetValue(key, out var entry) && entry.Source == b.Source && entry.Child.Effect == b.Effect)
            {
                pending.Remove(key);
                return false;
            }
            if (restoring && m.Kind == ModifierKind.Shield)
                throw new NotSupportedException($"无法核对光环护盾 {b.Effect.Id} 的来源和范围");
            if (m.Kind == ModifierKind.Stat) changed.Add(b.Target);
            return true;
        });
        foreach (var (key, entry) in pending)
        {
            if (entry.Child.Kind == ModifierKind.Shield) continue;
            buffs.Add(new Buff(entry.Child.Effect, entry.Source, key.Target, 0) { Definition = entry.Child });
            if (entry.Child.Kind == ModifierKind.Stat) changed.Add(key.Target);
        }
        foreach (int id in changed)
            if (units.ContainsKey(id)) RefreshStats(id);
        foreach (var (key, entry) in pending)
        {
            if (entry.Child.Kind != ModifierKind.Shield) continue;
            if (restoring) throw new NotSupportedException($"角色 {key.Target} 缺少光环护盾 {key.Effect} 的剩余值");
            var effect = entry.Child.Effect;
            long shield = ShieldValue(effect, entry.Source, key.Target, effect.Rate);
            buffs.Add(new Buff(effect, entry.Source, key.Target, 0, Shield: shield, MaxShield: shield) { Definition = entry.Child });
        }
    }

    // 续算从开局基础属性重新叠加当前效果。剩余护盾值和按命中人数计算的倍率无法从效果表推断。
    internal Board Restore(IEnumerable<Buff> active)
    {
        var index = new EffectIndex(battle, deathLevel, previous);
        var snapshot = active.ToArray();
        foreach (var b in snapshot)
        {
            var m = index.Resolve(b, snapshot, out var origin);
            if (m is { Kind: ModifierKind.Stat, SubType: 10 } && b.TargetCount <= 0)
                throw new NotSupportedException($"持续效果 {b.Effect.Id} 缺少施放时的命中人数");
            if (m is { MaxStacks: > 0 } && b.RawStacks is int raw && Math.Clamp(raw, 1, m.MaxStacks) != b.Stacks)
                throw new NotSupportedException($"持续效果 {b.Effect.Id} 的原始层数与有效层数不符");
            if (m == null || m.Kind == ModifierKind.Shield && (m.SubType == 0 ? b.Shield <= 0 || b.MaxShield > 0 && b.Shield > b.MaxShield
                    : b.MaxShield <= 0 || b.Shield < 0 || b.Shield > b.MaxShield) ||
                m.Kind == ModifierKind.DeathTime && b.Source != b.Target ||
                m.MaxStacks > 0 && (b.Stacks < 1 || b.Stacks > m.MaxStacks) || !units.ContainsKey(b.Source) && !retired.Any(c => c.Unit.Id == b.Source))
                throw new NotSupportedException($"无法还原持续效果 {b.Effect.Id}");
            Observe(m);
            buffs.Add(b with { Definition = m, SourceAction = origin, Effect = m.Effect with { Duration = b.Effect.Duration },
                OnHit = b.OnHit ?? m.OnHit, Aura = b.Aura ?? m.Aura, Silence = m.Kind == ModifierKind.Silence,
                SpChange = m.Kind == ModifierKind.SpReduction && m.SubType == 0 ? (int)m.Effect.Rate : 0 });
        }
        RefreshAuras(restoring: true);
        // 有持续效果的单位以基础面板载入。即使只有减伤，攻魔也要在叠加全部倍率后取整。
        foreach (var id in buffs.Select(b => b.Target).Distinct())
            RefreshStats(id);
        return Snapshot(final: true);
    }

    private void ApplyHostile(Skill skill, int id, int repeat, bool beforeHit, int mainTarget = 0)
    {
        foreach (var original in skill.Hostile)
        {
            if (original.Maker == 5 || original.BeforeHit != beforeHit || repeat != 0 && original.Kind != ModifierKind.Dispel) continue;
            if (SelectStatus(original, id, mainTarget, beforeHit ? skill.Actor : 0) is not { } m) continue;
            if (!Apply(m, skill.Actor, id, origin: skill)) continue;
            if (m.Kind is ModifierKind.Silence or ModifierKind.Stun && player && actions.TryGetValue(id, out int action) && action != 0)
            {
                var reserved = battle.Opposing.Single(s => s.Actor == id).Reservations.Single(r => r.Costume == action);
                ChangeSp(false, reserved.SpReqCount);
                actions[id] = 0;
            }
        }
    }

    private int Dispel(Modifier cancel, int target) =>
        Dispel(cancel.SubType, (int)cancel.Effect.Rate, cancel.ExcludedGroup, target);

    private int Dispel(int subType, int group, int excludedGroup, int target)
    {
        int removed = 0;
        bool refresh = false;
        for (int i = buffs.Count - 1; i >= 0; i--)
        {
            if (buffs[i].Target != target) continue;
            var m = Mod(buffs[i]);
            if (m.CountType is 2 or 3 || m.Maker == 5) continue;
            if (subType == 0)
            {
                if (!m.Groups.Contains(group)) continue;
            }
            else
            {
                if (m.Groups.Contains(excludedGroup)) continue;
                if (m.BuffType == null || m.Maker == null)
                    throw new NotSupportedException($"效果 {m.Effect.Id} 缺少驱散类型，需重新采样");
                if (subType == 1 && m.BuffType != 0 || subType is 2 or 6 && m.BuffType != 1 ||
                    subType == 6 && m.Maker != 0) continue;
            }
            buffs.RemoveAt(i);
            removed++;
            refresh |= m.Kind is ModifierKind.Stat or ModifierKind.Pressure;
        }
        if (refresh) RefreshStats(target);
        RefreshAuras();
        return removed;
    }

    private void Heal(Effect effect, int source, int target)
    {
        var recipient = units[target];
        if (recipient.Hp <= 0 || recipient.OnDestroyed != null) return;
        var healer = SourceUnit(source);
        double amount = Simulator.Basis(battle.Rules, effect.TargetBasis ? recipient : healer, effect.Stat) * effect.Rate;
        if (healer.CritChance >= 1) amount *= 1 + healer.CritDamage;
        units[target] = recipient with { Hp = Math.Min(recipient.MaxHp, recipient.Hp + (long)(decimal)amount) };
    }

    private bool Apply(Modifier m, int source, int target, int count = 1, Skill? origin = null)
    {
        if (Immune(units[target], m.Effect, m.Groups)) return false;
        // 变身期间复用原技能，不刷新变身剩余回合。
        if (m.Kind == ModifierKind.Transformation && buffs.Any(b => b.Target == target && b.Effect.Id == m.Effect.Id)) return false;
        // 禁疗只匹配配置指定的治疗组。获得禁疗时清除已有的普通治疗，随后拒绝同组的新治疗。
        if (m.Kind == ModifierKind.StatusImmunity)
            buffs.RemoveAll(b => b.Target == target && Mod(b) is { Kind: ModifierKind.Heal, Maker: 0, CountType: not (2 or 3) } heal &&
                heal.Groups.Contains(m.ExcludedGroup));
        if (m.Kind == ModifierKind.ExtendDuration)
        {
            for (int i = 0; i < buffs.Count; i++)
            {
                var current = buffs[i];
                if (current.Target == target && EffectIndex.CanExtend(m, source, current, Mod(current)))
                    buffs[i] = current with { Effect = current.Effect with
                        { Duration = current.Effect.Duration + (int)m.Effect.Rate } };
            }
            return true;
        }
        if (m.Kind == ModifierKind.Dispel)
        {
            Dispel(m, target);
            return true;
        }
        if (m.Kind == ModifierKind.ResetCooldown)
        {
            foreach (var key in turns.Keys.Where(k => k.Actor == target).ToArray())
            {
                turns.Remove(key);
                reductions?.Remove(key);
            }
            return true;
        }
        if (m.Kind == ModifierKind.Cooldown)
        {
            int costume = m.SubType == 10 ? units[target].ActiveCostume ?? battle.Friendly.FirstOrDefault(s => s.Actor == target)?.Costume ??
                battle.Opposing.Single(s => s.Actor == target).Costume : 0;
            foreach (var key in turns.Keys.Where(k => k.Actor == target && (costume == 0 || costume == k.Costume)).ToArray())
                turns[key] += (int)m.Effect.Rate;
            return true;
        }
        if (m.Kind == ModifierKind.Heal && m.Effect.Duration == 0)
        {
            Heal(m.Effect, source, target);
            return true;
        }
        if (m.HealthCost > 0)
        {
            var u = units[target];
            long cost = (long)(decimal)(Math.Min(u.Hp, battle.Rules.HpLimit) * m.HealthCost);
            units[target] = u with { Hp = u.Hp - cost };
        }
        long shield = m.Kind == ModifierKind.Shield
            ? ShieldValue(m.Effect, source, target, m.Effect.Rate)
            : 0;
        int change = m.Kind == ModifierKind.SpReduction && m.SubType == 0 ? (int)m.Effect.Rate : 0;
        var b = new Buff(m.Effect, source, target, 0, m.StackGain, shield, change, m.Kind == ModifierKind.Silence, count,
            MaxShield: shield)
        {
            Definition = m, OnHit = m.OnHit, Aura = m.Aura, SourceAction = origin?.Actor == source ? origin : null,
            SourceCostume = origin?.Actor == source ? origin.Costume : null,
            SourceBurst = origin?.Actor == source ? origin.BurstLevel : null
        };
        int index = buffs.FindIndex(old => old.Target == target && old.Source == source && old.Effect.Id == m.Effect.Id);
        if (index >= 0)
        {
            b = b with { Stacks = Math.Min(m.MaxStacks, buffs[index].Stacks + m.StackGain) };
            buffs.RemoveAt(index);
        }
        buffs.Add(b);
        Observe(m);
        if (m.Aura != null) RefreshAuras();
        if (m.Kind is ModifierKind.Stat or ModifierKind.Pressure) RefreshStats(target);
        return true;
    }

    private bool MatchesCondition(Modifier m, int id)
    {
        if (m.DebuffMinimum > 0) return StatusCount(id, 1) >= m.DebuffMinimum;
        if (m.BuffMinimum > 0) return StatusCount(id, 0) >= m.BuffMinimum;
        if (m.RequiredEffect != 0)
            return buffs.Any(b => b.Target == id && b.Effect.Id == m.RequiredEffect && b.Stacks >= m.RequiredStacks);
        if (m.RequireAllGroups) return m.WhenGroups.All(g => buffs.Any(b => b.Target == id && Mod(b).Groups.Contains(g)));
        return m.WhenGroups.Length == 0 ||
            m.UnlessGroups != buffs.Any(b => b.Target == id && Mod(b).Groups.Any(m.WhenGroups.Contains));
    }

    private Modifier? SelectStatus(Modifier m, int id, int mainTarget = 0, int beforeHit = 0)
    {
        var gate = m.Replacement ?? m;
        bool matches = (gate.MainTarget == null || gate.MainTarget == (id == mainTarget)) &&
            (gate.TargetElement == null || gate.TargetElement == units[id].Element) &&
            (gate.TargetMagic == null || gate.TargetMagic == Magic(id)) &&
            (gate.ChainMinimum == 0 || (beforeHit == 0 ? units[id].Chain : NextChain(beforeHit, id, units[id].Chain)) >= gate.ChainMinimum) &&
            MatchesCondition(gate, id);
        return matches != gate.InvertCondition ? gate : m.Replacement == null ? null : m;
    }

    private void Strengthen(Skill skill, int count, int[] targets)
    {
        if (skill.Team.Length == 0 && skill.Self.Length == 0 && !skill.Hostile.Any(m => m.Maker == 5)) return;
        if (skill.Team.Any(m => m.Maker == 5) || skill.Hostile.Any(m => m.Maker == 5))
        {
            var changed = buffs.Where(b => Mod(b).Maker == 5 && Mod(b).Kind == ModifierKind.Stat).Select(b => b.Target).ToArray();
            buffs.RemoveAll(b => Mod(b).Maker == 5);
            foreach (int target in changed) RefreshStats(target);
        }
        int next = skill.Actor;
        if (order != null && skill.Team.Any(m => m.NextActor))
        {
            int index = Array.FindIndex(order, p => p.Actor == skill.Actor);
            for (int i = 1; i < order.Length; i++)
            {
                int candidate = order[(index + i) % order.Length].Actor;
                if (!units.TryGetValue(candidate, out var ally) || ally.Hp == 0) continue;
                next = candidate;
                break;
            }
        }
        int[]? cells = skill.Team.Any(m => m.AroundOwner)
            ? Area(units[skill.Actor].Cell, skill.Range, skill.Radius) : null;
        void ApplySupport(Modifier m, int source, int id)
        {
            if (SelectStatus(m, id) is not { } selected) return;
            if (selected is not { Kind: ModifierKind.Dispel, SubType: 6, OnHit: { } reward })
            {
                Apply(selected, source, id, count, skill);
                return;
            }
            if (Immune(units[id], selected.Effect, selected.Groups)) return;
            int removed = Dispel(selected, id);
            // 每移除一条减益，向本次行动的全部存活目标各施加一次附加效果。
            if (removed == 0) return;
            foreach (int target in targets)
                if (target != 0 && units[target].Hp > 0 && units[target].OnDestroyed == null)
                    for (int i = 0; i < removed; i++) Apply(reward, skill.Actor, target, origin: skill);
        }
        foreach (var original in player ? team : battle.Enemies)
        {
            int id = original.Id;
            if (original.OnDestroyed != null || units[id].Hp == 0 || skill.Team.Length == 0 && id != skill.Actor) continue;
            foreach (var m in skill.Team)
            {
                if (m.NextActor && next != id || m.AroundOwner && !cells!.Contains(units[id].Cell)) continue;
                ApplySupport(m, player && m.Kind == ModifierKind.Stat ? id : skill.Actor, id);
            }
            if (id == skill.Actor)
                foreach (var m in skill.Self)
                    ApplySupport(m, id, id);
        }
        if (skill.Hostile.Any(m => m.Maker == 5))
            foreach (var u in player ? battle.Enemies : team)
                if (u.OnDestroyed == null && units.TryGetValue(u.Id, out var victim) && victim.Hp > 0)
                    foreach (var m in skill.Hostile) if (m.Maker == 5) Apply(m, u.Id, u.Id);
    }

    private void RefreshStats(int id)
    {
        int source = battle.FindPet(id, summons)?.Owner ?? id;
        Fighter? original = null;
        foreach (var u in battle.InitialPets) if (u.Id == id) { original = u; break; }
        if (original == null)
            foreach (var u in battle.Allies) if (u.Id == source) { original = u; break; }
        if (original == null)
            foreach (var u in battle.Enemies) if (u.Id == source) { original = u; break; }
        if (original == null) throw new InvalidOperationException("缺少角色基础面板");
        double death = deathLevel > 0 && Has(id, ModifierKind.DeathTime)
            ? deathLevel * battle.Rules.DeathTime!.BuffValue : 0;
        double pressure = 0;
        foreach (var b in buffs)
            if (b.Target == id && Mod(b).Kind == ModifierKind.Pressure) pressure += b.Effect.Rate;
        double scale = Math.Max(0, 1 - pressure);
        double Bonus(int stat)
        {
            double positive = 0, negative = 0;
            foreach (var b in buffs)
            {
                if (b.Target != id || Mod(b) is not { Kind: ModifierKind.Stat } mod || mod.SubType is 21 or 22) continue;
                if (b.Effect.Stat != stat && !(stat is 3 or 4 && b.Effect.Stat == 12) &&
                    !(stat is 5 or 6 && b.Effect.Stat == 14) && !(stat is 7 or 9 && b.Effect.Stat == 11)) continue;
                double rate = stat is 4 or 6 && b.Effect.Stat is 12 or 14 || stat == 7 && b.Effect.Stat == 11
                    ? mod.MagicRate : b.Effect.Rate;
                rate *= mod.SubType == 10 ? b.TargetCount : Math.Max(1, b.Stacks);
                if (rate > 0) positive += rate;
                else negative += rate;
            }
            return positive * scale + negative;
        }
        units[id] = units[id] with
        {
            Physical = (long)(decimal)((original.BasePhysical ?? original.Physical) * Math.Max(0, 1 + Bonus(3) + death)),
            Magic = (long)(decimal)((original.BaseMagic ?? original.Magic) * Math.Max(0, 1 + Bonus(4) + death)),
            CritChance = original.CritChance + Bonus(7),
            CritDamage = original.CritDamage + Bonus(8),
            Defense = Math.Clamp(original.Defense + Bonus(5) - death, 0, battle.MaxDefense),
            MagicDefense = Math.Clamp(original.MagicDefense + Bonus(6) - death, 0, battle.MaxDefense),
            ElementDamage = original.ElementDamage + Bonus(9),
            Resistance = original.Resistance + Bonus(10)
        };
    }
}
