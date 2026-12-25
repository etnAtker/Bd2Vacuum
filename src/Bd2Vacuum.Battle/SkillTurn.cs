namespace Bd2Vacuum.Battle;

// 每个单方回合独占一份盘面。动作开始前预约双方技能，击退与普攻在执行后才恢复 SP。
internal sealed class SkillTurn
{
    private Encounter battle;
    private EnemySpawn[] spawns;
    private Summon[] summons;
    private int lastSpawnId;
    private Dictionary<int, int>? pendingPetCosts;
    private readonly Board previous;
    private readonly bool player;
    private readonly int number;
    private readonly int deathLevel;
    private readonly Random? critical;
    private readonly Dictionary<int, Fighter> units;
    private Fighter[] team;
    private readonly Dictionary<(int Actor, int Costume), int> turns;
    private readonly Dictionary<int, int> actions;
    private readonly Dictionary<int, Modifier> modifiers = new();
    private readonly List<Buff> buffs;
    private readonly List<Step>? steps;
    private readonly List<Hit>? hits;
    private readonly Placement[]? order;
    private bool hasAura;
    private bool hasChainAdd;
    private bool hasReactiveDamage;
    private int blue, red;

    internal SkillTurn(Encounter battle, Board previous, Placement[]? order, int number, bool trace, Random? critical)
    {
        if (trace)
        {
            steps = new();
            hits = new();
        }
        this.battle = battle;
        this.previous = previous;
        spawns = previous.Spawns;
        summons = previous.Summons;
        lastSpawnId = previous.LastSpawnId;
        this.order = order;
        player = order != null;
        this.number = number;
        deathLevel = battle.Rules.DeathTime?.Level(number) ?? 0;
        this.critical = critical;
        team = battle.Team(previous, livingOnly: player);
        units = previous.Units.ToDictionary(u => u.Id);
        turns = previous.SkillTurns.ToDictionary(p => p.Key, p => p.Value);
        actions = previous.RedActions.ToDictionary(p => p.Key, p => p.Value);
        buffs = previous.Buffs.ToList();
        if (order != null)
        {
            if (battle.Allies.Any(a => units[a.Id].Hp == 0 && order.Any(m => m.Cell == units[a.Id].Cell)))
                throw new ArgumentException("布阵占用阵亡角色的格子");
            var allies = team.Select(u => units[u.Id]).ToArray();
            foreach (var u in FormationSearch.Place(allies, order, battle.Rules)) units[u.Id] = u;
        }
        blue = previous.BlueSp;
        red = previous.RedSp;
    }

    private Board Snapshot() => new(units.Values.ToArray(), buffs.ToArray(), blue, red)
    {
        Spawns = spawns, Summons = summons, LastSpawnId = lastSpawnId,
        SkillTurns = new Dictionary<(int, int), int>(turns)
    };
    private bool Dead(Fighter[] side) => side.All(u => u.OnDestroyed != null || u.Spawned || units[u.Id].Hp == 0);
    private Modifier Mod(Buff b) => modifiers[b.Effect.Id];
    private IEnumerable<Buff> Active(int id, ModifierKind kind) =>
        buffs.Where(b => b.Target == id && Mod(b).Kind == kind);

    private void Register(Skill skill)
    {
        if (skill.Trigger is { } trigger) modifiers[trigger.Bonus.Effect.Id] = trigger.Bonus;
        Register(skill.Self);
        Register(skill.Team);
        Register(skill.Hostile);
        foreach (var spawn in skill.Spawns) Register(spawn.Skill);
    }

    private void Register(Modifier[] effects)
    {
        foreach (var m in effects)
        {
            modifiers[m.Effect.Id] = m;
            if (m.Replacement != null) modifiers[m.Replacement.Effect.Id] = m.Replacement;
            if (m.OnRevive != null) modifiers[m.OnRevive.Effect.Id] = m.OnRevive;
            if (m.Aura is { } aura)
            {
                hasAura = true;
                modifiers[aura.Child.Effect.Id] = aura.Child;
            }
            hasReactiveDamage |= m.Kind == ModifierKind.ReactiveDamage;
            hasChainAdd |= m.Kind == ModifierKind.ChainAdd;
            if (m.OnHit != null) modifiers[m.OnHit.Effect.Id] = m.OnHit;
        }
    }

    private long ShieldValue(Effect effect, int source, int target, double rate) =>
        (long)(decimal)(Simulator.Basis(battle.Rules, units[effect.TargetBasis ? target : source], effect.Stat) * rate);

    // 子效果随光环范围即时增减。保留当次施法档位，离开范围的角色也要重算面板。
    private void RefreshAuras(bool restoring = false)
    {
        if (!hasAura) return;
        var changed = new HashSet<int>();
        var pending = new Dictionary<(int Target, int Effect), (int Source, Modifier Child)>();
        foreach (var b in buffs)
        {
            if (b.Aura is not { } aura || !units.TryGetValue(b.Target, out var owner) || owner.Hp == 0) continue;
            var cells = Targeting.Area(battle.Rules, owner.Cell, aura.Range, aura.Radius);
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
            buffs.Add(new Buff(entry.Child.Effect, entry.Source, key.Target, 0));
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
            buffs.Add(new Buff(effect, entry.Source, key.Target, 0, Shield: shield, MaxShield: shield));
        }
    }

    private void RegisterTeam()
    {
        if (deathLevel > 0 && battle.Rules.DeathTime is { } rule)
            modifiers[rule.Id] = new Modifier(new Effect(rule.Id, 0, rule.BuffValue),
                ModifierKind.DeathTime, 0, [], 2, 0, 0, null);
        foreach (var s in battle.Friendly) Register(s);
        foreach (var pet in battle.Pets) Register(pet.Skill);
        foreach (var s in battle.Friendly)
            foreach (var burst in s.Bursts) Register(burst);
        foreach (var u in battle.Enemies)
            if (u.OnDestroyed != null) Register(u.OnDestroyed);
        foreach (var s in battle.Opposing) Register(s);
        foreach (var s in battle.Opposing)
            foreach (var alternative in s.Alternatives) Register(alternative);
    }

    // 同一效果号可有多档爆发倍率。只凭父效果无法区分受击附加倍率时不能猜测档位。
    private Modifier? RestoredModifier(Buff b, Buff[] active)
    {
        if (!modifiers.TryGetValue(b.Effect.Id, out var registered)) return null;
        bool Match(Modifier m)
        {
            if (m.Effect.Id != b.Effect.Id || Math.Abs(m.Effect.Rate - b.Effect.Rate) > 0.000001) return false;
            if (m.Aura is { } aura && active.Any(child => child.Effect.Id == aura.Child.Effect.Id &&
                child.Target == b.Target && Math.Abs(child.Effect.Rate - aura.Child.Effect.Rate) > 0.000001)) return false;
            int extra = b.Effect.Duration - m.Effect.Duration;
            if (extra <= 0) return extra == 0;
            bool enemy = battle.Enemies.Any(u => u.Id == b.Target);
            return battle.Friendly.SelectMany(s => s.Bursts.Append(s)).Any(s =>
                (enemy ? s.Hostile : s.Self).Any(extension => extension.Kind == ModifierKind.ExtendDuration &&
                    extra % (int)extension.Effect.Rate == 0 && CanExtend(extension, s.Actor, b, m)));
        }
        Modifier? found = Match(registered) ? registered : null;
        if (found != null && (found.OnHit == null || b.OnHit != null) && (found.Aura == null || b.Aura != null)) return found;
        foreach (var skill in battle.Friendly.Where(s => s.Bursts.Length > 0).SelectMany(s => s.Bursts.Append(s)))
            foreach (var m in skill.Self.Concat(skill.Team).Concat(skill.Hostile))
            {
                var candidate = m.Aura != null && Match(m.Aura.Child) ? m.Aura.Child :
                    m.OnHit != null && Match(m.OnHit) ? m.OnHit :
                    m.Replacement != null && Match(m.Replacement) ? m.Replacement : m;
                if (!Match(candidate)) continue;
                if (found != null && (found.OnHit?.Effect != candidate.OnHit?.Effect ||
                    found.Aura?.Child.Effect != candidate.Aura?.Child.Effect)) return null;
                found = candidate;
            }
        return found;
    }

    // 续算从开局基础属性重新叠加当前效果。剩余护盾值和按命中人数计算的倍率无法从效果表推断。
    internal Board Restore(IEnumerable<Buff> active)
    {
        RegisterTeam();
        var snapshot = active.ToArray();
        foreach (var b in snapshot)
        {
            var m = RestoredModifier(b, snapshot);
            if (m == null || m.Kind == ModifierKind.Shield && (m.SubType == 0 ? b.Shield <= 0 : b.MaxShield <= 0 || b.Shield < 0 || b.Shield > b.MaxShield) ||
                m.Kind == ModifierKind.DeathTime && b.Source != b.Target ||
                m.Kind == ModifierKind.Stat && m.SubType == 10 || !units.ContainsKey(b.Source))
                throw new NotSupportedException($"无法还原持续效果 {b.Effect.Id}");
            buffs.Add(b with { Effect = m.Effect with { Duration = b.Effect.Duration },
                OnHit = b.OnHit ?? m.OnHit, Aura = b.Aura ?? m.Aura, Silence = m.Kind == ModifierKind.Silence,
                SpChange = m.Kind == ModifierKind.SpReduction && m.SubType == 0 ? (int)m.Effect.Rate : 0 });
        }
        RefreshAuras(restoring: true);
        // 有持续效果的单位以基础面板载入。即使只有减伤，攻魔也要在叠加全部倍率后取整。
        foreach (var id in buffs.Select(b => b.Target).Distinct())
            RefreshStats(id);
        return Snapshot();
    }

    internal Turn Resolve(Skill[] skills)
    {
        if (player)
        {
            foreach (var s in skills)
            {
                if (s.Costume <= 0) continue;
                if (!BattleSequence.Available(previous, battle.FindSkill(s.Actor, summons), number))
                    throw new NotSupportedException("我方技能冷却未结束或处于沉默状态");
            }
            blue -= skills.Sum(s => s.Cost);
            foreach (var s in battle.Opposing)
            {
                if (units[s.Actor].Hp == 0) continue;
                var next = buffs.Any(b => b.Target == s.Actor && b.Silence) ? null :
                    BattleSequence.Reserve(s, red, turns, number, number == battle.FirstTurn ? s.InitialAction : null, critical);
                actions[s.Actor] = next?.Costume ?? 0;
                red -= next?.SpReqCount ?? 0;
            }
            if (blue < 0 || red < 0) throw new NotSupportedException("预约技能 SP 不足");
        }
        // 预扣整队费用后，只有首个消耗剩余 SP 的施法者取得余量。本轮出手回复的 SP 不参与倍率。
        var spender = player ? skills.FirstOrDefault(s => s.Costume > 0 && s.RatePerRemainingSp != 0) : null;
        int remaining = spender == null ? 0 : blue;
        blue -= remaining;
        // 保存出手前的预约供准备画面核对，沉默会在我方行动中取消预约。
        var reserved = player && steps != null ? new Dictionary<int, int>(actions) : null;
        RegisterTeam();
        foreach (var s in skills) Register(s);
        foreach (var u in previous.Units)
        {
            if (u.Chain == 0) continue;
            int cap = 0;
            foreach (var mark in buffs)
                if (mark.Target == u.Id && Mod(mark).Kind == ModifierKind.ChainKeeper) cap += (int)mark.Effect.Rate;
            if (u.Chain > cap) units[u.Id] = units[u.Id] with { Chain = cap };
        }
        RefreshAuras();
        if (player && deathLevel > 0 && battle.Rules.DeathTime is { } rule)
        {
            // 关卡效果独立于服装。准备快照可能已有此效果，后续只更新倍率。
            foreach (var u in previous.Units)
            {
                if (u.Hp <= 0 || u.OnDestroyed != null) continue;
                if (!buffs.Any(b => b.Target == u.Id && b.Effect.Id == rule.Id))
                    buffs.Add(new Buff(modifiers[rule.Id].Effect, u.Id, u.Id, 0));
                RefreshStats(u.Id);
            }
        }
        if (player && battle.Pets.Length > 0)
            pendingPetCosts = skills.Where(s => s.Cost > 0 && battle.FindPet(s.Actor, summons) != null)
                .ToDictionary(s => s.Actor, s => s.Cost);
        foreach (var skill in skills)
        {
            pendingPetCosts?.Remove(skill.Actor);
            if (Dead(battle.Enemies) || Dead(battle.Allies)) break;
            if (!units.TryGetValue(skill.Actor, out var actor) || actor.Hp == 0) continue;
            if (skill.Costume == -1)
            {
                Push(battle.FindPet(skill.Actor, summons)?.Push ?? battle.Pushes.Single(m => m.Actor == skill.Actor));
                continue;
            }
            var ids = Targets(skill, out int mainTarget);
            if (skill.Costume > 0)
                foreach (var pet in battle.Pets)
                    if (pet.Owner == skill.Actor) Spawn(pet);
            int count = ids.Count(id => id != 0 && units[id].Hp > 0);
            if (skill.Costume != 0 && !BattleSequence.Transformed(previous, skill))
                turns[(skill.Actor, skill.Costume)] = number + skill.CooldownChange * count;
            if (!player) actions[skill.Actor] = 0;
            foreach (var template in skill.Spawns) SpawnEnemies(template);
            // 客户端先分离自身和队伍效果，再逐段遍历目标效果。两组各自保留表内顺序。
            Strengthen(skill, count);
            if (skill.StatusAttack)
                for (int repeat = 0; repeat < (player ? skill.Repeats : 1); repeat++)
                {
                    if (!units.TryGetValue(skill.Actor, out var caster) || caster.Hp == 0) break;
                    foreach (int id in ids)
                    {
                        if (id == 0 || !units.TryGetValue(id, out var victim) || victim.Hp == 0 || Evaded(id)) continue;
                        ApplyHostile(skill, id, 0, beforeHit: false, mainTarget);
                        // 纯持续伤害的每段命中结算受击和连锁，扣血留到回合末。
                        if (!player) continue;
                        Wounded(id, skill.Actor, repeat, 0);
                        units[id] = units[id] with { Chain = victim.Chain + ChainGain(skill.Actor, id) };
                    }
                }
            if (skill.InstantDeath)
            {
                // 即死不产生伤害事件，阵亡格仍记连锁，只有存活目标结算一次 SP。
                foreach (int id in ids)
                {
                    if (id == 0 || !units.ContainsKey(id)) continue;
                    if (units[id].Hp > 0)
                    {
                        ChangeSp(player, skill.GainPerHit);
                        ChangeSp(!player, skill.TargetSpGain - skill.DrainPerHit);
                    }
                    Kill(id, skill.Actor);
                }
            }
            if (skill.Damage != null)
            {
                for (int repeat = 0; repeat < skill.Repeats && units.TryGetValue(skill.Actor, out actor) && actor.Hp > 0; repeat++)
                {
                    int gain = 0;
                    foreach (int id in ids)
                    {
                        if (!units.ContainsKey(skill.Actor)) break;
                        if (id == 0 || !units.TryGetValue(id, out var target)) continue;
                        if (target.Hp == 0)
                        {
                            // 范围内的阵亡单位仍占格。再次命中只保留本段的连锁增量。
                            units[id] = units[id] with { Chain = ChainGain(skill.Actor, id) };
                            continue;
                        }
                        if (!skill.SelfDestruct && Evaded(id)) continue;
                        if (skill.GainPerHit != 0 || skill.DrainPerHit != 0)
                        {
                            ChangeSp(player, skill.GainPerHit);
                            ChangeSp(!player, -skill.DrainPerHit);
                        }
                        ApplyHostile(skill, id, repeat, beforeHit: true, mainTarget);
                        bool special = (skill.Alternate != null || skill.AlternateDeath) && MatchesDamage(skill, id, mainTarget);
                        if (special && skill.AlternateDeath)
                        {
                            Kill(id, skill.Actor);
                            continue;
                        }
                        var effect = special ? skill.Alternate ?? throw new InvalidOperationException("缺少条件伤害") : skill.Damage;
                        double perTarget = special ? skill.AlternateRatePerTarget : skill.RatePerTarget;
                        if (perTarget != 0) effect = effect with { Rate = effect.Rate + perTarget * count };
                        if (skill.RatePerSp != 0) effect = effect with { Rate = effect.Rate + skill.RatePerSp * skill.Cost };
                        if (ReferenceEquals(skill, spender)) effect = effect with { Rate = effect.Rate + remaining * skill.RatePerRemainingSp };
                        long received = Strike(skill, id, effect, repeat,
                            trueOverride: special ? skill.AlternateTrueDamage : null);
                        if (hasChainAdd && units.TryGetValue(id, out var hit))
                            gain = Math.Max(gain, hit.Chain - target.Chain);
                        if (skill.Knockback is { } push)
                            Displace(skill, id, push.Direction, push.Distance, push.CrashRate, repeat);
                        if (!units.TryGetValue(id, out var survivor) || survivor.Hp == 0) continue;
                        ApplyHostile(skill, id, repeat, beforeHit: false, mainTarget);
                        Wounded(id, skill.Actor, repeat, received);
                        if (repeat != 0) continue;
                        if (skill.TargetCooldownChange != 0)
                            foreach (var key in turns.Keys.Where(k => k.Actor == id).ToArray())
                                turns[key] += skill.TargetCooldownChange;
                    }
                    // 每段按单个目标的最大连锁增量追加，下一段开始使用新属性。
                    if (gain > 0 && units.TryGetValue(skill.Actor, out var source) && source.Hp > 0)
                        foreach (var mark in Active(source.Id, ModifierKind.ChainAdd).ToArray())
                            for (int i = 0; i < gain; i++) Apply(mark.OnHit!, source.Id, source.Id);
                }
                if (skill.Trigger is { } trigger) ApplyCounted(skill.Actor, ids, trigger);
                if (skill.SelfDestruct && units.ContainsKey(skill.Actor))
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
            }
            ChangeSp(player, skill.SpGain);
            steps?.Add(new Step(skill.Actor, ids, Snapshot()));
        }
        if (!Dead(battle.Enemies) && !Dead(battle.Allies)) EndTurn();
        return new Turn(steps?.ToArray() ?? [], hits?.ToArray() ?? [], Snapshot() with { RedActions = actions },
            Dead(battle.Enemies) && !Dead(battle.Allies)) { RedActions = actions, RedReservations = reserved };
    }

    private bool MatchesDamage(Skill skill, int id, int mainTarget)
    {
        var target = units[id];
        int chain = target.Chain + ChainGain(skill.Actor, id);
        return skill.MainTarget is bool main && main == (id == mainTarget) ||
            skill.Multiple > 1 && chain % skill.Multiple == 0 ||
            skill.ChainMinimum >= 2 && chain >= skill.ChainMinimum ||
            skill.ChainMaximum >= 2 && chain <= skill.ChainMaximum ||
            skill.DebuffMinimum >= 2 && StatusCount(id, 1) >= skill.DebuffMinimum ||
            skill.TargetElements.Contains(target.Element) ||
            skill.TargetAttackTypes.Length > 0 && skill.TargetAttackTypes.Contains(TargetMagic(id) ? 1 : 0) ||
            skill.RequiredGroups.Length > 0 && buffs.Any(b => b.Target == id && Mod(b).Groups.Any(skill.RequiredGroups.Contains));
    }

    private int StatusCount(int target, int type) =>
        buffs.Count(b => b.Target == target && Mod(b) is { Maker: 0 } m && m.BuffType == type);

    private int GroupStacks(int target, int group)
    {
        int count = 0;
        foreach (var b in buffs)
            if (b.Target == target && Mod(b) is { Maker: 0 } m && m.Groups.Contains(group))
                count += Math.Max(1, b.Stacks);
        return count;
    }

    private bool TargetMagic(int id) => player
        ? (units[id].OnDestroyed ?? battle.Opposing.Single(s => s.Actor == id)).Magic
        : battle.FindSkill(id, summons).Magic;

    private void Kill(int id, int actor)
    {
        if (battle.FindPet(id, summons) != null) RemovePet(id);
        else
        {
            buffs.RemoveAll(b => b.Target == id);
            units[id] = units[id] with { Hp = 0, Chain = ChainGain(actor, id) };
            RemoveSummons(id);
            RefreshAuras();
        }
    }

    private void ChangeSp(bool ally, int delta)
    {
        if (ally) blue = Math.Clamp(blue + delta, 0, battle.Rules.MaxSp);
        else red = Math.Clamp(red + delta, 0, battle.Rules.MaxSp);
    }

    private void RemoveSummons(int owner)
    {
        foreach (var pet in summons)
            if (pet.Owner == owner && units.ContainsKey(pet.Skill.Actor)) RemovePet(pet.Skill.Actor);
    }

    private void RemovePet(int id)
    {
        if (pendingPetCosts != null && pendingPetCosts.Remove(id, out int cost)) ChangeSp(true, cost);
        units.Remove(id);
        buffs.RemoveAll(b => b.Target == id);
        foreach (var key in turns.Keys.Where(k => k.Actor == id).ToArray()) turns.Remove(key);
        team = team.Where(u => u.Id != id).ToArray();
        RefreshAuras();
    }

    private int NextSpawnId()
    {
        if (lastSpawnId == 0) lastSpawnId = Math.Max(previous.Units.Max(u => u.Id), battle.Pets.Select(p => p.Skill.Actor).DefaultIfEmpty().Max());
        return ++lastSpawnId;
    }

    private void SpawnEnemies(EnemySpawn template)
    {
        var rules = battle.Rules;
        if (rules.DamageRate is not double damage || rules.HealthRate is not double health)
            throw new NotSupportedException("缺少敌方召唤物的编队倍率");
        // 客户端在编队倍率之后保留两位小数，当前面板的攻魔和生命取整数。
        static double Scale(double value, double factor) => (double)(decimal.Truncate((decimal)(value * factor) * 100) / 100);
        long hp = (long)Scale(template.Unit.MaxHp, health);
        if (hp <= 0) throw new NotSupportedException("敌方召唤物生命倍率无效");
        double physical = Scale(template.Unit.Physical, damage), magic = Scale(template.Unit.Magic, damage);
        int remaining = template.Count;
        for (int cell = 0; cell < rules.Cells && remaining > 0; cell++)
        {
            if (battle.Enemies.Any(u => units.TryGetValue(u.Id, out var other) && other.Cell == cell)) continue;
            int id = NextSpawnId();
            var unit = template.Unit with
            {
                Id = id, Cell = cell, Hp = hp, MaxHp = hp, BasePhysical = physical, BaseMagic = magic,
                Physical = (long)physical, Magic = (long)magic
            };
            var skill = template.Skill with { Actor = id, Basic = template.Skill.Basic! with { Actor = id } };
            units.Add(id, unit);
            spawns = [.. spawns, template with { Count = 1, Unit = unit, Skill = skill }];
            battle = battle with { Enemies = [.. battle.Enemies, unit], Opposing = [.. battle.Opposing, skill] };
            remaining--;
        }
        RefreshAuras();
    }

    private void RemoveEnemy(int id)
    {
        units.Remove(id);
        actions.Remove(id);
        buffs.RemoveAll(b => b.Target == id);
        foreach (var key in turns.Keys.Where(k => k.Actor == id).ToArray()) turns.Remove(key);
        spawns = spawns.Where(s => s.Unit.Id != id).ToArray();
        battle = battle with
        {
            Enemies = battle.Enemies.Where(u => u.Id != id).ToArray(),
            Opposing = battle.Opposing.Where(s => s.Actor != id).ToArray()
        };
    }

    private void Spawn(Summon pet)
    {
        int cell = 0;
        while (cell < battle.Rules.Cells && (battle.Allies.Any(u => units[u.Id].Cell == cell) ||
            team.Any(u => units[u.Id].Cell == cell))) cell++;
        if (cell == battle.Rules.Cells) return;
        // 首只沿用模板编号。同一模板的后续实例独立占格、排队和记录冷却。
        if (summons.Any(p => p.Skill.Actor == pet.Skill.Actor) || previous.Units.Any(u => u.Id == pet.Skill.Actor))
            pet = pet.ForActor(NextSpawnId());
        summons = [.. summons, pet];
        var owner = units[pet.Owner];
        var unit = owner with { Id = pet.Skill.Actor, Cell = cell, Hp = owner.MaxHp, Chain = 0, Element = pet.Element };
        units.Add(unit.Id, unit);
        team = [.. team, unit];
        RefreshAuras();
    }

    private void Push(Move move)
    {
        var rules = battle.Rules;
        var grid = new Fighter?[rules.Cells];
        foreach (var enemy in battle.Enemies)
            if (units.TryGetValue(enemy.Id, out var target)) grid[target.Cell] = target;
        int from = MainTarget(grid, battle.Enemies, move.Actor, move.Skip);
        int id = grid[from]!.Id;
        if (!Evaded(id))
        {
            var owner = battle.FindSkill(move.Actor, summons);
            var push = (owner.Basic ?? owner) with { Costume = -1, Magic = move.Magic, TrueDamage = false, VampireHealRate = null };
            long received = Strike(push, id, move.Damage, 0);
            Displace(push, id, move.Direction, move.Distance, move.CrashRate, 0);
            if (units.TryGetValue(id, out var survivor) && survivor.Hp > 0) Wounded(id, move.Actor, 0, received);
        }
        blue = Math.Clamp(blue + move.SpGain, 0, rules.MaxSp);
        steps?.Add(new Step(move.Actor, [id], Snapshot()));
    }

    // 首段伤害致死时不再移动。碰撞停在障碍前一格，按被推者的最大生命计算对阻挡者的伤害。
    private void Displace(Skill skill, int id, int direction, int distance, double crashRate, int repeat)
    {
        if (!units.TryGetValue(id, out var pushed) || pushed.Hp == 0 || pushed.OnDestroyed != null) return;
        var grid = new Fighter?[battle.Rules.Cells];
        foreach (var u in player ? battle.Enemies : team)
            if (units.TryGetValue(u.Id, out var occupant)) grid[occupant.Cell] = occupant;
        int to = Targeting.Landing(grid, battle.Rules.Width, pushed.Cell, direction, distance, out var hit);
        if (player && skill.Costume == -1 && hit != null && !battle.AllowPushCollision) throw new CollisionException();
        units[id] = pushed with { Cell = to };
        RefreshAuras();
        if (hit is { Hp: > 0 } && crashRate > 0)
            Strike(skill, hit.Id, new Effect(0, 1, crashRate), repeat, crashHp: pushed.MaxHp);
    }

    // 先附加本次命中的持续效果，再统计命中者身上属于指定组的效果实例。
    private void ApplyCounted(int actor, int[] ids, GroupTrigger trigger)
    {
        if (trigger.Side is int side)
        {
            // 同一单位携带多条同组状态也只计一次。
            if (!units.TryGetValue(actor, out var caster) || caster.Hp == 0) return;
            int members = buffs.Where(b => units.TryGetValue(b.Target, out var u) && u.Hp > 0 &&
                u.OnDestroyed == null && Mod(b).Maker == 0 && Mod(b).Groups.Contains(trigger.Group) &&
                (side == 0 || team.Any(t => t.Id == u.Id) == (side == 1 ? player : !player)))
                .Select(b => b.Target).Distinct().Count();
            for (int i = 0; i < members; i++) Apply(trigger.Bonus, actor, actor);
            return;
        }
        int count = buffs.Count(b => ids.Contains(b.Target) && units[b.Target].Hp > 0 &&
            Mod(b).Groups.Contains(trigger.Group));
        if (count == 0) return;
        var mod = trigger.Bonus;
        int stacks = Math.Min(mod.MaxStacks, mod.StackGain * count);
        var effect = mod.Effect with { Rate = (double)((decimal)mod.Effect.Rate * stacks) };
        buffs.Add(new Buff(effect, actor, actor, 0, stacks));
    }

    private int[] Targets(Skill skill, out int mainTarget)
    {
        var rules = battle.Rules;
        mainTarget = skill.Actor;
        if (skill.Damage == null && !skill.InstantDeath && !skill.StatusAttack)
        {
            if (skill.Team.Length == 0) return [skill.Actor];
            var ids = new int[rules.Cells];
            foreach (var u in player ? team : battle.Enemies)
                if (u.OnDestroyed == null && units[u.Id].Hp > 0) ids[units[u.Id].Cell] = u.Id;
            return ids;
        }
        var grid = new Fighter?[rules.Cells];
        var side = player ? battle.Enemies : team;
        foreach (var u in side)
            if (units.TryGetValue(u.Id, out var unit) && (unit.Hp > 0 || previous.Units.Any(p => p.Id == u.Id && p.Hp == 0)))
                grid[unit.Cell] = unit;
        int main = MainTarget(grid, side, skill.Actor, skill.Skip);
        mainTarget = grid[main]!.Id;
        return Targeting.Area(rules, main, skill.Range, skill.Radius).Select(i => grid[i]?.Id ?? 0).ToArray();
    }

    private int MainTarget(Fighter?[] grid, Fighter[] side, int actor, bool skip)
    {
        // 集火优先于嘲讽。相同效果按行动顺序取目标，位移不改变该顺序。
        if (buffs.Count != 0)
        {
            Fighter? First(ModifierKind kind) => side.FirstOrDefault(u => Active(u.Id, kind).Any());
            var forced = First(ModifierKind.Focus) ?? First(ModifierKind.Taunt);
            if (forced != null) return units[forced.Id].Cell;
            // 避开主目标不影响范围命中。没有其他活目标时仍可被选中。
            if (buffs.Any(b => Mod(b).Kind == ModifierKind.AvoidTarget))
            {
                var visible = (Fighter?[])grid.Clone();
                foreach (var u in grid)
                    if (u != null && Active(u.Id, ModifierKind.AvoidTarget).Any()) visible[u.Cell] = null;
                if (visible.Any(u => u is { Hp: > 0 })) grid = visible;
            }
        }
        return Targeting.Main(grid, battle.Rules.Width, units[actor].Cell, skip);
    }

    // 目标效果按顺序执行完毕才触发受击。反击只扣血，不再递归触发受击和连锁。
    private void Wounded(int id, int attacker, int repeat, long received)
    {
        foreach (var b in Active(id, ModifierKind.Wounded).ToArray())
        {
            var m = Mod(b);
            if (m.SpOnHit != 0) ChangeSp(!player, m.SpOnHit);
            else if (b.OnHit is { } extra)
            {
                if (m.WoundedTarget == 2)
                {
                    foreach (var member in player ? battle.Enemies : team)
                        if (units.TryGetValue(member.Id, out var u) && u.Hp > 0 && u.OnDestroyed == null) Apply(extra, b.Source, u.Id);
                }
                else
                {
                    int target = m.WoundedTarget == 0 ? attacker : b.Source;
                    if (units.TryGetValue(target, out var recipient) && recipient.Hp > 0) Apply(extra, b.Source, target);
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

    private void ApplyHostile(Skill skill, int id, int repeat, bool beforeHit, int mainTarget = 0)
    {
        foreach (var m in skill.Hostile)
        {
            if (m.BeforeHit != beforeHit || repeat != 0 && m.Kind != ModifierKind.Dispel ||
                m.MainTarget is bool main && main != (id == mainTarget) ||
                m.TargetMagic is bool magic && magic != TargetMagic(id) || !MatchesCondition(m, id)) continue;
            int chain = units[id].Chain;
            if (m.Replacement is { ChainMinimum: > 0 } alternate &&
                chain + (beforeHit ? ChainGain(skill.Actor, id) : 0) >= alternate.ChainMinimum)
                Apply(alternate, skill.Actor, id);
            else Apply(m, skill.Actor, id);
            if (m.Kind == ModifierKind.Silence && player && actions.TryGetValue(id, out int action) && action != 0)
            {
                var reserved = battle.Opposing.Single(s => s.Actor == id).Reservations.Single(r => r.Costume == action);
                ChangeSp(false, reserved.SpReqCount);
                actions[id] = 0;
            }
        }
    }

    private int Dispel(Modifier cancel, int target)
    {
        int removed = 0;
        bool refresh = false;
        for (int i = buffs.Count - 1; i >= 0; i--)
        {
            if (buffs[i].Target != target) continue;
            var m = Mod(buffs[i]);
            if (m.CountType is 2 or 3 || m.Maker == 5) continue;
            if (cancel.SubType == 0)
            {
                if (!m.Groups.Contains((int)cancel.Effect.Rate)) continue;
            }
            else
            {
                if (m.Groups.Contains(cancel.ExcludedGroup)) continue;
                if (m.BuffType == null || m.Maker == null)
                    throw new NotSupportedException($"效果 {m.Effect.Id} 缺少驱散类型，需重新采样");
                if (cancel.SubType == 1 && m.BuffType != 0 || cancel.SubType is 2 or 6 && m.BuffType != 1 ||
                    cancel.SubType == 6 && m.Maker != 0) continue;
            }
            buffs.RemoveAt(i);
            removed++;
            refresh |= m.Kind is ModifierKind.Stat or ModifierKind.Pressure;
        }
        if (refresh) RefreshStats(target);
        RefreshAuras();
        return removed;
    }

    // 闪避以每段、每个目标为单位。成功时跳过伤害、连锁、附加状态和受击效果。
    private bool Evaded(int target)
    {
        if (Active(target, ModifierKind.DodgeIgnore).Any()) return false;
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

    private void Heal(Effect effect, int source, int target)
    {
        var recipient = units[target];
        if (recipient.Hp <= 0 || recipient.OnDestroyed != null) return;
        var healer = units[source];
        double amount = Simulator.Basis(battle.Rules, effect.TargetBasis ? recipient : healer, effect.Stat) * effect.Rate;
        if (healer.CritChance >= 1) amount *= 1 + healer.CritDamage;
        units[target] = recipient with { Hp = Math.Min(recipient.MaxHp, recipient.Hp + (long)(decimal)amount) };
    }

    private static bool CanExtend(Modifier extension, int source, Buff b, Modifier m) =>
        m is { Maker: 0, CountType: 0 } && m.Effect.Duration > 0 && (extension.SubType switch
        {
            1 => b.Target == source && m.BuffType == 0,
            2 => b.Source == source && m.BuffType == 1,
            3 => m.BuffType == 1,
            _ => false
        });

    private void Apply(Modifier m, int source, int target, int count = 1)
    {
        // 变身期间复用原技能，不刷新变身剩余回合。
        if (m.Kind == ModifierKind.Transformation && buffs.Any(b => b.Target == target && b.Effect.Id == m.Effect.Id)) return;
        // 禁疗只匹配配置指定的治疗组。获得禁疗时清除已有的普通治疗，随后拒绝同组的新治疗。
        if (m.Kind == ModifierKind.StatusImmunity)
            buffs.RemoveAll(b => b.Target == target && Mod(b) is { Kind: ModifierKind.Heal, Maker: 0, CountType: not (2 or 3) } heal &&
                heal.Groups.Contains(m.ExcludedGroup));
        if (m.Kind == ModifierKind.Heal && m.CountType is not (2 or 3) &&
            Active(target, ModifierKind.StatusImmunity).Any(b => m.Groups.Contains(Mod(b).ExcludedGroup))) return;
        if (m.Kind == ModifierKind.ExtendDuration)
        {
            for (int i = 0; i < buffs.Count; i++)
            {
                var current = buffs[i];
                if (current.Target == target && CanExtend(m, source, current, Mod(current)))
                    buffs[i] = current with { Effect = current.Effect with
                        { Duration = current.Effect.Duration + (int)m.Effect.Rate } };
            }
            return;
        }
        if (m.Kind == ModifierKind.Dispel)
        {
            Dispel(m, target);
            return;
        }
        if (m.Kind == ModifierKind.Cooldown)
        {
            int costume = m.SubType == 10 ? battle.Friendly.FirstOrDefault(s => s.Actor == target)?.Costume ??
                battle.Opposing.Single(s => s.Actor == target).Costume : 0;
            foreach (var key in turns.Keys.Where(k => k.Actor == target && (costume == 0 || costume == k.Costume)).ToArray())
                turns[key] += (int)m.Effect.Rate;
            return;
        }
        if (m.Kind == ModifierKind.Heal && m.Effect.Duration == 0)
        {
            Heal(m.Effect, source, target);
            return;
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
            MaxShield: shield) { OnHit = m.OnHit, Aura = m.Aura };
        int index = buffs.FindIndex(old => old.Target == target && old.Source == source && old.Effect.Id == m.Effect.Id);
        if (index >= 0)
        {
            b = b with { Stacks = Math.Min(m.MaxStacks, buffs[index].Stacks + m.StackGain) };
            buffs.RemoveAt(index);
        }
        buffs.Add(b);
        if (m.Aura != null) RefreshAuras();
        if (m.Kind is ModifierKind.Stat or ModifierKind.Pressure) RefreshStats(target);
    }

    private bool MatchesCondition(Modifier m, int id)
    {
        if (m.DebuffMinimum > 0) return StatusCount(id, 1) >= m.DebuffMinimum;
        if (m.BuffMinimum > 0) return StatusCount(id, 0) >= m.BuffMinimum;
        if (m.RequiredEffect != 0)
            return buffs.Any(b => b.Target == id && b.Effect.Id == m.RequiredEffect && b.Stacks >= m.RequiredStacks);
        return m.WhenGroups.Length == 0 ||
            m.UnlessGroups != buffs.Any(b => b.Target == id && Mod(b).Groups.Any(m.WhenGroups.Contains));
    }

    private void Strengthen(Skill skill, int count)
    {
        if (skill.Team.Length == 0 && skill.Self.Length == 0) return;
        Modifier Select(Modifier m, int id)
        {
            if (m.Replacement is not { } other || !MatchesCondition(other, id) ||
                other.TargetMagic is bool magic && magic != battle.FindSkill(id, summons).Magic ||
                other.TargetElement is int element && element != units[id].Element) return m;
            return other;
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
            ? Targeting.Area(battle.Rules, units[skill.Actor].Cell, skill.Range, skill.Radius) : null;
        int removed = 0;
        Modifier? reward = null;
        foreach (var original in player ? team : battle.Enemies)
        {
            int id = original.Id;
            if (original.OnDestroyed != null || units[id].Hp == 0 || skill.Team.Length == 0 && id != skill.Actor) continue;
            foreach (var m in skill.Team)
            {
                if (m.NextActor && next != id || m.AroundOwner && !cells!.Contains(units[id].Cell)) continue;
                if (m.Kind == ModifierKind.Dispel && m.SubType == 6)
                {
                    removed += Dispel(m, id);
                    reward = m.OnHit;
                }
                else Apply(Select(m, id), player && m.Kind == ModifierKind.Stat ? id : skill.Actor, id, count);
            }
            if (id == skill.Actor)
                foreach (var m in skill.Self)
                    if (MatchesCondition(m, id)) Apply(Select(m, id), id, id, count);
        }
        if (removed > 0 && reward != null)
            foreach (var ally in team)
                if (units[ally.Id].Hp > 0 && cells!.Contains(units[ally.Id].Cell))
                    for (int i = 0; i < removed; i++) Apply(reward, skill.Actor, ally.Id);
        if (skill.Damage == null && !skill.StatusAttack)
            foreach (var u in player ? battle.Enemies : team)
                if (u.OnDestroyed == null && units.TryGetValue(u.Id, out var victim) && victim.Hp > 0)
                    foreach (var m in skill.Hostile) Apply(m, u.Id, u.Id);
    }

    private void RefreshStats(int id)
    {
        int source = battle.FindPet(id, summons)?.Owner ?? id;
        var original = battle.InitialPets.FirstOrDefault(u => u.Id == id) ??
            battle.Allies.Concat(battle.Enemies).Single(u => u.Id == source);
        double death = deathLevel > 0 && Active(id, ModifierKind.DeathTime).Any()
            ? deathLevel * battle.Rules.DeathTime!.BuffValue : 0;
        double scale = Math.Max(0, 1 - Active(id, ModifierKind.Pressure).Sum(b => b.Effect.Rate));
        double Bonus(int stat)
        {
            double positive = 0, negative = 0;
            foreach (var b in Active(id, ModifierKind.Stat))
            {
                if (b.Effect.Stat != stat && !(stat is 3 or 4 && b.Effect.Stat == 12) &&
                    !(stat is 5 or 6 && b.Effect.Stat == 14) && !(stat is 7 or 9 && b.Effect.Stat == 11)) continue;
                var mod = Mod(b);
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

    private (long Value, bool Immortal, double? Vampire) DamageValue(Skill skill, int id, Effect effect,
        Buff? dot, Modifier? counter, long? crashHp, long? received, bool? trueOverride, bool reactive = false)
    {
        var target = units[id];
        double vulnerable = 0, boost = 0, barrier = 1;
        bool immune = false, immortal = false;
        foreach (var b in buffs)
        {
            if (b.Target != id && b.Target != skill.Actor) continue;
            var m = Mod(b);
            if (b.Target == id)
            {
                bool match = m.SubType == 0 || m.SubType == (skill.Magic ? 2 : 1);
                if (m.Kind == ModifierKind.Barrier && match) barrier *= 1 - b.Effect.Rate;
                if (m.Kind == ModifierKind.Vulnerable && (match || (m.SubType switch
                {
                    3 => units[skill.Actor].Element == 1,
                    4 => units[skill.Actor].Element == 0,
                    5 => units[skill.Actor].Element == 2,
                    6 => units[skill.Actor].Element == 4,
                    7 => units[skill.Actor].Element == 3,
                    8 => battle.FindPet(skill.Actor, summons) != null || units[skill.Actor].Spawned,
                    9 => effect.Groups?.Contains((int)m.MagicRate) == true,
                    _ => false
                }))) vulnerable += b.Effect.Rate * Math.Max(1, b.Stacks);
                immune |= m.Kind == ModifierKind.Immunity && m.SubType == (skill.Magic ? 8 : 7);
                immortal |= m.Kind == ModifierKind.Immortal;
            }
            if (b.Target != skill.Actor) continue;
            if (m.Kind == ModifierKind.DotBoost && dot != null)
                boost += m.Effect.Rate * Math.Max(1, b.Stacks);
            if (m.Kind == ModifierKind.NormalBoost && skill.Costume == 0 && dot == null && counter == null ||
                m.Kind == ModifierKind.DamageBoost && (m.SubType == 0 ||
                    m.SubType == 3 && target.Chain >= m.MagicRate ||
                    m.SubType == 4 && target.Chain <= m.MagicRate ||
                    m.SubType == 6 && buffs.Any(mark => mark.Target == id && Mod(mark).Groups.Contains((int)m.MagicRate)) ||
                    m.SubType == 11 && (double)target.Hp / target.MaxHp >= m.MagicRate ||
                    m.SubType == 12 && (double)target.Hp / target.MaxHp <= m.MagicRate))
                boost += b.Effect.Rate * (m.Kind == ModifierKind.DamageBoost ? Math.Max(1, b.Stacks) : 1);
        }
        var actor = units[skill.Actor];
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
        var vampire = !reactive && dot == null && counter == null && effect == skill.Damage ? skill.VampireHealRate : null;
        bool trueDamage = !reactive && counter == null && (dot == null ? trueOverride ?? skill.TrueDamage : Mod(dot).SubType == 1);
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
            Simulator.Damage(rules, crashHp is long max ? actor with { MaxHp = max } : actor, target, skill.Magic, effect,
            vulnerable, barrier, Math.Max(1, dot?.Stacks ?? 0), trueDamage,
            counter?.UseAttackerStat == true, rolled, deathLevel > 0 && Active(id, ModifierKind.DeathTime).Any()
                ? deathLevel * battle.Rules.DeathTime!.MagicValue : 0, boost, received, shieldBonus);
        return (immune ? 0 : value, immortal, vampire);
    }

    private long Strike(Skill skill, int id, Effect effect, int repeat, Buff? dot = null, Modifier? counter = null,
        long? crashHp = null, long? received = null, bool? trueOverride = null)
    {
        var actor = units[skill.Actor];
        var target = units[id];
        var (value, immortal, vampire) = DamageValue(skill, id, effect, dot, counter, crashHp, received, trueOverride);
        // 追加伤害使用标记施加者的面板，先结算普通伤害再乘系数。合并扣血，只触发一次连锁与受击。
        if (hasReactiveDamage && dot == null && counter == null && crashHp == null)
            foreach (var mark in Active(id, ModifierKind.ReactiveDamage))
            {
                var source = battle.FindSkill(mark.Source, summons);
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
        hits?.Add(new Hit(steps!.Count + (dot == null ? 1 : 0), skill.Actor, id, effect.Id, repeat,
            dot != null, value, target.Hp, hp, counter != null, crashHp != null));
        int chain = target.Chain;
        if (hp == 0)
        {
            var revive = Active(id, ModifierKind.Revival).SingleOrDefault();
            buffs.RemoveAll(b => b.Target == id && (revive == null || Mod(b).Kind != ModifierKind.DeathTime));
            if (revive == null) chain = 0;
            else
            {
                hp = Math.Min(target.MaxHp, (long)(decimal)(target.MaxHp * revive.Effect.Rate));
                units[id] = target with { Hp = hp };
                if (Mod(revive).OnRevive is { } extra) Apply(extra, revive.Source, id);
                hp = units[id].Hp;
            }
        }
        if (dot == null && counter == null && crashHp == null && units[skill.Actor].OnDestroyed == null)
        {
            chain += ChainGain(skill.Actor, id);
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
            foreach (int cell in Targeting.Area(battle.Rules, target.Cell, explosion.Range, explosion.Radius))
            {
                var other = battle.Enemies.FirstOrDefault(e => units.TryGetValue(e.Id, out var u) &&
                    u.Cell == cell && u.Hp > 0);
                if (other == null) continue;
                if (explosion.Damage != null) Strike(explosion, other.Id, explosion.Damage, 0);
                else if (explosion.Team.Length != 0) Apply(explosion.Team.Single(), id, other.Id);
                else if (other.OnDestroyed == null) ApplyHostile(explosion, other.Id, 0, beforeHit: false);
            }
            units.Remove(id);
        }
        return value;
    }

    private int ChainGain(int actor, int target) => 1 + (int)ChainBonus(actor, target, ModifierKind.Chain);

    private double ChainBonus(int actor, int target, ModifierKind kind)
    {
        double gain = 0;
        foreach (var b in buffs)
        {
            if (b.Target != actor && b.Target != target) continue;
            var m = Mod(b);
            if (m.Kind == kind && b.Target == (m.SubType == 0 ? actor : target))
                gain += b.Effect.Rate * (kind == ModifierKind.ChainBonus ? Math.Max(1, b.Stacks) : 1);
        }
        return gain;
    }

    private void Advance(int countType, int target = 0, HashSet<int>? revived = null)
    {
        for (int i = buffs.Count - 1; i >= 0; i--)
        {
            var b = buffs[i];
            var mod = Mod(b);
            bool auraShield = mod is { CountType: 3, Kind: ModifierKind.Shield };
            if ((auraShield ? 0 : mod.CountType) != countType || target != 0 && b.Target != target || revived?.Contains(b.Target) == true) continue;
            if (mod is { Kind: ModifierKind.Shield, SubType: 1 })
            {
                long gain = ShieldValue(b.Effect, b.Source, b.Target, mod.MagicRate);
                buffs[i] = b with { Shield = Math.Min(b.MaxShield, b.Shield + gain), Elapsed = b.Elapsed + 1 };
                continue;
            }
            if (b.Elapsed + 1 >= b.Effect.Duration)
            {
                buffs.RemoveAt(i);
                if (Mod(b).Kind is ModifierKind.Stat or ModifierKind.Pressure) RefreshStats(b.Target);
            }
            else buffs[i] = b with { Elapsed = b.Elapsed + 1 };
        }
    }

    private void EndTurn()
    {
        HashSet<int>? revived = null;
        // 按红方、蓝方各自的格号顺序，在效果到期前结算持续伤害和治疗。
        foreach (var side in new[] { battle.Enemies, team })
            foreach (var u in side.Where(u => units.ContainsKey(u.Id)).OrderBy(u => units[u.Id].Cell))
                foreach (var b in buffs.Where(b => b.Target == u.Id &&
                    Mod(b).Kind is ModifierKind.Dot or ModifierKind.Heal or ModifierKind.SpRegen).ToArray())
                {
                    if (!units.TryGetValue(u.Id, out var target) || target.Hp == 0) break;
                    if (Mod(b).Kind == ModifierKind.SpRegen)
                    {
                        ChangeSp(side != battle.Enemies, (int)b.Effect.Rate);
                        continue;
                    }
                    if (Mod(b).Kind == ModifierKind.Heal)
                    {
                        Heal(b.Effect, b.Source, b.Target);
                        continue;
                    }
                    var source = battle.Friendly.Concat(battle.Opposing).Single(s => s.Actor == b.Source);
                    bool canRevive = Active(u.Id, ModifierKind.Revival).Any();
                    Strike(source, u.Id, b.Effect, 0, b);
                    // 持续伤害触发复活时旧状态已清空，附带的新效果从下一回合开始计时。
                    if (canRevive && !Active(u.Id, ModifierKind.Revival).Any())
                    {
                        (revived ??= new()).Add(u.Id);
                        break;
                    }
                }
        Advance(0, revived: revived);
        RefreshAuras();
    }
}
