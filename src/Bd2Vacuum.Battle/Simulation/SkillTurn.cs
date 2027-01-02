namespace Bd2Vacuum.Battle;

// 只在一次同步搜索中复用。返回的 Board、技能记录和逐击快照不持有这些容器。
internal sealed class TurnBuffers(int cells)
{
    internal readonly Dictionary<int, Fighter> Units = new();
    internal readonly List<Buff> Buffs = new();
    internal readonly Dictionary<(int Cell, int Range, int Radius), int[]> Areas = new();
    internal readonly Fighter?[] Grid = new Fighter?[cells];
    internal readonly List<Fighter> EndOrder = new(cells);
    internal readonly List<Buff> EndEffects = new();
    internal readonly Dictionary<int, int> PetCosts = new();
    private readonly Dictionary<int, Skill[]> queues = new();
    private readonly Dictionary<(int Actor, int Cell), (Fighter Source, Fighter Placed)> positions = new();
    private readonly Dictionary<int, (Skill Source, Skill Push)> pushes = new();

    internal Skill[] Queue(int count)
    {
        if (!queues.TryGetValue(count, out var skills)) queues[count] = skills = new Skill[count];
        return skills;
    }

    // 编号相同的角色在下一节点可能已受伤或变身。仅复用来自同一实例的不可变副本。
    internal Fighter Position(Fighter actor, int cell)
    {
        var key = (actor.Id, cell);
        if (!positions.TryGetValue(key, out var entry) || !ReferenceEquals(entry.Source, actor))
            positions[key] = entry = (actor, actor with { Cell = cell });
        return entry.Placed;
    }

    internal Skill Push(Skill skill)
    {
        if (!pushes.TryGetValue(skill.Actor, out var entry) || !ReferenceEquals(entry.Source, skill))
            pushes[skill.Actor] = entry = (skill, skill with { Costume = -1, Cost = 0 });
        return entry.Push;
    }
}

// 每个单方回合独占一份盘面。动作开始前预约双方技能，击退与普攻在执行后才恢复 SP。
internal sealed partial class SkillTurn
{
    private Encounter battle;
    private EnemySpawn[] spawns;
    private RetiredCaster[] retired;
    private Summon[] summons;
    private int lastSpawnId;
    private Dictionary<int, int>? pendingPetCosts;
    private readonly Board previous;
    private readonly bool player;
    private bool ending;
    private readonly int number;
    private readonly int deathLevel;
    private readonly Random? critical;
    private readonly Dictionary<int, Fighter> units;
    private Fighter[] team;
    private readonly Dictionary<(int Actor, int Costume), int> turns;
    private readonly Dictionary<int, int> actions;
    private readonly List<Buff> buffs;
    private readonly List<Step>? steps;
    private readonly List<Hit>? hits;
    private readonly Placement[]? order;
    private bool hasAura;
    private bool hasChainAdd;
    private bool hasChainLimit;
    private bool hasImmunity;
    private Dictionary<(int Actor, int Costume), int>? reductions;
    private DeathCell[] deathCells;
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
        retired = previous.Retired;
        summons = previous.Summons;
        lastSpawnId = previous.LastSpawnId;
        this.order = order;
        player = order != null;
        this.number = number;
        deathLevel = battle.Rules.DeathTime?.Level(number) ?? 0;
        this.critical = critical;
        team = battle.Team(previous, livingOnly: player);
        units = battle.Buffers?.Units ?? new Dictionary<int, Fighter>(previous.Units.Length);
        buffs = battle.Buffers?.Buffs ?? new List<Buff>(previous.Buffs.Length);
        if (previous.CooldownReductions.Count > 0) reductions = new(previous.CooldownReductions);
        deathCells = previous.DeathCells;
        units.Clear();
        buffs.Clear();
        buffs.AddRange(previous.Buffs);
        foreach (var b in buffs) Observe(Mod(b));
        foreach (var u in previous.Units) units.Add(u.Id, u);
        turns = new Dictionary<(int, int), int>(previous.SkillTurns);
        actions = new Dictionary<int, int>(previous.RedActions);
        if (order != null)
        {
            foreach (var zone in deathCells)
                foreach (var move in order)
                    if (zone.Cell == move.Cell) throw new CollisionException("不能在死亡区域布阵");
            foreach (var a in battle.Allies)
                if (units[a.Id].Hp == 0)
                    foreach (var move in order)
                        if (move.Cell == units[a.Id].Cell) throw new ArgumentException("布阵占用阵亡角色的格子");
            if (order.Length != team.Length || !FormationSearch.ValidPositions(order, battle.Rules))
                throw new ArgumentException("出手队列或站位不合法");
            foreach (var move in order)
            {
                if (!units.TryGetValue(move.Actor, out var actor) || actor.Hp <= 0 ||
                    !battle.IsAlly(actor.Id) && battle.PetFor(actor.Id, previous) == null)
                    throw new ArgumentException("出手队列或站位不合法");
                if (actor.Cell != move.Cell)
                    units[actor.Id] = battle.Buffers?.Position(actor, move.Cell) ?? actor with { Cell = move.Cell };
            }
        }
        blue = previous.BlueSp;
        red = previous.RedSp;
    }

    private Board Snapshot(bool final = false) => new(units.Values.ToArray(), buffs.ToArray(), blue, red)
    {
        CooldownReductions = reductions == null ? Board.NoTurns : final ? reductions : new Dictionary<(int, int), int>(reductions),
        Retired = retired.Length == 0 ? [] : retired.Where(c => buffs.Any(b => b.Source == c.Unit.Id)).ToArray(),
        DeathCells = deathCells, Spawns = spawns, Summons = summons, LastSpawnId = lastSpawnId,
        SkillTurns = final ? turns : new Dictionary<(int, int), int>(turns), RedActions = final ? actions : Board.NoActions
    };
    private bool Dead(Fighter[] side)
    {
        foreach (var u in side)
            if (u.OnDestroyed == null && !u.Spawned && units[u.Id].Hp > 0) return false;
        return true;
    }

    private int[] Area(int cell, int range, int radius)
    {
        var cache = battle.Buffers?.Areas;
        if (cache == null) return Targeting.Area(battle.Rules, cell, range, radius);
        var key = (cell, range, radius);
        if (!cache.TryGetValue(key, out var cells))
            cache.Add(key, cells = Targeting.Area(battle.Rules, cell, range, radius));
        return cells;
    }

    private bool Has(int id, ModifierKind kind)
    {
        foreach (var b in buffs)
            if (b.Target == id && Mod(b).Kind == kind) return true;
        return false;
    }
    private static Modifier Mod(Buff b) => b.Definition ??
        throw new NotSupportedException($"持续效果 {b.Effect.Id} 缺少定义，请先还原准备盘面");
    private IEnumerable<Buff> Active(int id, ModifierKind kind) =>
        buffs.Where(b => b.Target == id && Mod(b).Kind == kind);

    private bool HasSilence(int id)
    {
        foreach (var b in buffs) if (b.Target == id && (b.Silence || b.Stunned)) return true;
        return false;
    }

    internal Board Prepare()
    {
        UpdateDeathTime();
        return Snapshot(final: true);
    }

    private void UpdateDeathTime()
    {
        if (deathLevel > 0 && battle.Rules.DeathTime is { } rule)
        {
            // 关卡效果独立于服装。准备快照可能已有此效果，后续只更新倍率。
            var definition = EffectIndex.DeathTime(rule);
            foreach (var u in previous.Units)
            {
                if (u.Hp <= 0 || u.OnDestroyed != null) continue;
                if (!buffs.Any(b => b.Target == u.Id && b.Effect.Id == rule.Id))
                    buffs.Add(new Buff(definition.Effect, u.Id, u.Id, 0) { Definition = definition });
                RefreshStats(u.Id);
            }
        }
    }

    // 角色章节配置从开战前开始。预施法结算召唤、强化和费用，不推进回合或持续时间。
    internal Encounter PrecastEnemies()
    {
        foreach (var skill in battle.Opposing)
        {
            if (!skill.PriorityUse || skill.InitialAction != skill.Costume) continue;
            if (skill.Damage != null || skill.InstantDeath || skill.StatusAttack || skill.DeathZoneTurns != null ||
                skill.Hostile.Length != 0 || skill.CooldownChange != 0 || skill.SpGain != 0)
                throw new NotSupportedException($"敌方预施法 {skill.Costume} 需实机核对");
            foreach (var template in skill.Spawns) SpawnEnemies(template);
            var ids = Targets(skill, out _, out _, out _);
            Strengthen(skill, ids.Count(id => id != 0 && units[id].Hp > 0), ids);
            red -= skill.Cost;
            turns[(skill.Actor, skill.Costume)] = 1;
        }
        // SpawnEnemies 已将召唤物加入队尾，首轮直接用剩余 SP 预约，避免下一回合重复入队。
        var ready = battle with
        {
            RedSp = red, Prepared = Snapshot(final: true) with { Spawns = [] }, InitialSkillTurns = turns
        };
        var observed = battle.Opposing.ToDictionary(s => s.Actor, s => s.InitialAction ?? s.Costume);
        var opening = BattleSequence.OpeningReservations(ready, observed: u => observed[u.Id]);
        return ready with { Opposing = opening.Select((r, i) => ready.Opposing[i] with { InitialAction = r?.Costume ?? 0 }).ToArray() };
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
            foreach (var s in skills) blue -= s.Cost;
            foreach (var s in battle.Opposing)
            {
                if (units[s.Actor].Hp == 0) continue;
                var next = HasSilence(s.Actor) ? null :
                    BattleSequence.Reserve(s, red, turns, number, number == battle.FirstTurn ? s.InitialAction : null, critical, previous);
                actions[s.Actor] = next?.Costume ?? 0;
                red -= next?.SpReqCount ?? 0;
            }
            if (blue < 0 || red < 0) throw new NotSupportedException("预约技能 SP 不足");
        }
        // 预扣整队费用后，只有首个消耗剩余 SP 的施法者取得余量。本轮出手回复的 SP 不参与倍率。
        Skill? spender = null;
        if (player)
            foreach (var s in skills)
                if (s.Costume > 0 && s.RatePerRemainingSp != 0) { spender = s; break; }
        int remaining = spender == null ? 0 : blue;
        blue -= remaining;
        // 保存出手前的预约供准备画面核对，沉默会在我方行动中取消预约。
        var reserved = player && steps != null ? new Dictionary<int, int>(actions) : null;
        foreach (var u in previous.Units)
        {
            if (u.Chain == 0) continue;
            int cap = 0;
            foreach (var mark in buffs)
                if (mark.Target == u.Id && Mod(mark).Kind == ModifierKind.ChainKeeper) cap += (int)mark.Effect.Rate;
            if (u.Chain > cap) units[u.Id] = units[u.Id] with { Chain = cap };
        }
        RefreshAuras();
        if (player) UpdateDeathTime();
        if (player && battle.Pets.Length > 0)
        {
            pendingPetCosts = battle.Buffers?.PetCosts ?? new();
            pendingPetCosts.Clear();
            foreach (var s in skills)
                if (s.Cost > 0 && battle.FindPet(s.Actor, summons) != null) pendingPetCosts.Add(s.Actor, s.Cost);
        }
        int actionCount = 0;
        foreach (var skill in skills)
        {
            pendingPetCosts?.Remove(skill.Actor);
            if (Dead(battle.Enemies) || Dead(battle.Allies)) break;
            if (!units.TryGetValue(skill.Actor, out var actor) || actor.Hp == 0 || Has(skill.Actor, ModifierKind.Stun)) continue;
            actionCount++;
            if (skill.Costume == -1)
            {
                Push(battle.FindPet(skill.Actor, summons)?.Push ?? battle.Pushes.Single(m => m.Actor == skill.Actor));
                continue;
            }
            if (!player && skill.Costume > 0 && skill.Costume != actor.ActiveCostume)
            {
                foreach (var primary in battle.Opposing)
                {
                    if (primary.Actor != actor.Id) continue;
                    if (primary.Costume != skill.Costume || actor.ActiveCostume != null)
                        units[actor.Id] = actor with { ActiveCostume = primary.Costume == skill.Costume ? null : skill.Costume };
                    break;
                }
            }
            var ids = Targets(skill, out int mainTarget, out int[] zoneCells, out int mainCell);
            if (skill.Costume > 0)
                foreach (var pet in battle.Pets)
                    if (pet.Owner == skill.Actor) Spawn(pet);
            int count = 0;
            foreach (int target in ids) if (target != 0 && units[target].Hp > 0) count++;
            if (skill.Costume != 0 && !BattleSequence.Transformed(previous, skill))
            {
                var key = (skill.Actor, skill.Costume);
                turns[key] = number + skill.CooldownChange * count;
                reductions?.Remove(key);
                if (Has(skill.Actor, ModifierKind.MaxCooldownReduction))
                {
                    int value = Active(skill.Actor, ModifierKind.MaxCooldownReduction).Sum(b => (int)b.TotalRate);
                    (reductions ??= new())[key] = value;
                }
            }
            if (!player) actions[skill.Actor] = 0;
            foreach (var template in skill.Spawns) SpawnEnemies(template);
            // 客户端先分离自身和队伍效果，再逐段遍历目标效果。两组各自保留表内顺序。
            Strengthen(skill, count, ids);
            if (skill.DeathZoneTurns is int duration)
                CreateDeathZone(skill, zoneCells, ids, mainCell, duration);
            if (skill.StatusAttack) ResolveStatuses(skill, ids, mainTarget);
            if (skill.InstantDeath) ResolveInstantDeath(skill, ids);
            if (skill.Damage != null)
                ResolveHits(skill, ids, mainTarget, count, ReferenceEquals(skill, spender) ? remaining : 0);
            ChangeSp(player, skill.SpGain);
            steps?.Add(new Step(skill.Actor, ids, Snapshot()));
        }
        if (!Dead(battle.Enemies) && !Dead(battle.Allies)) EndTurn();
        return new Turn(steps?.ToArray() ?? [], hits?.ToArray() ?? [], Snapshot(true),
            Dead(battle.Enemies) && !Dead(battle.Allies)) { RedReservations = reserved, ActionCount = actionCount };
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

    private bool Magic(int id)
    {
        if (!battle.Enemies.Any(u => u.Id == id)) return battle.FindSkill(id, summons).Magic;
        var unit = units[id];
        // 本回合击杀搜索没有敌方行动队列，攻型直接来自当前服装。
        if (battle.Opposing.Length == 0 && unit.OnDestroyed == null)
            return unit.MagicAttack ?? throw new NotSupportedException($"缺少敌方角色 {id} 的攻型");
        return (unit.OnDestroyed ?? battle.Opposing.Single(s => s.Actor == id)).ForCostume(unit.ActiveCostume).Magic;
    }

    private void Kill(int id, int actor, bool purge)
    {
        if (units[id].Hp == 0)
        {
            units[id] = units[id] with { Chain = NextChain(actor, id, 0) };
            return;
        }
        if (purge) Dispel(1, 0, -1, id);
        var target = units[id];
        int chain = target.Chain;
        long hp = Has(id, ModifierKind.Immortal) ? 1 : ResolveDeath(target, ref chain);
        units[id] = units[id] with { Hp = hp, Chain = NextChain(actor, id, chain) };
        if (hp > 0) RefreshStats(id);
        else if (battle.FindPet(id, summons) != null) RemovePet(id);
        else RemoveSummons(id);
        RefreshAuras();
    }

    private void ChangeSp(bool ally, int delta)
    {
        if (ally) blue = Math.Clamp(blue + delta, 0, battle.Rules.MaxSp);
        else red = Math.Clamp(red + delta, 0, battle.Rules.MaxSp);
    }

    private Fighter?[] EmptyGrid()
    {
        if (battle.Buffers == null) return new Fighter?[battle.Rules.Cells];
        var grid = battle.Buffers.Grid;
        Array.Clear(grid, 0, grid.Length);
        return grid;
    }

    private void Push(Move move)
    {
        var rules = battle.Rules;
        var grid = EmptyGrid();
        foreach (var enemy in battle.Enemies)
            if (units.TryGetValue(enemy.Id, out var target)) grid[target.Cell] = target;
        int from = MainTarget(grid, battle.Enemies, move.Actor, move.Skip);
        int id = grid[from]!.Id;
        if (!Evaded(id))
        {
            var owner = battle.FindSkill(move.Actor, summons);
            var push = (owner.Basic ?? owner) with { Costume = -1, Magic = move.Magic, TrueDamage = false, VampireHealRate = null };
            int chain = grid[from]!.Chain;
            long received = Strike(push, id, move.Damage, 0);
            int gain = hasChainAdd && units.TryGetValue(id, out var hit) ? hit.Chain - chain : 0;
            Displace(push, id, move.Damage, move.Direction, move.Distance, move.CrashRate, 0);
            if (units.TryGetValue(id, out var survivor) && survivor.Hp > 0) Wounded(id, move.Actor, 0, received);
            ApplyChainGain(move.Actor, gain);
        }
        blue = Math.Clamp(blue + move.SpGain, 0, rules.MaxSp);
        steps?.Add(new Step(move.Actor, [id], Snapshot()));
    }

    // 首段伤害致死时不再移动。碰撞停在障碍前一格，按被推者的最大生命计算对阻挡者的伤害。
    private void Displace(Skill skill, int id, Effect effect, int direction, int distance, double crashRate, int repeat)
    {
        // 击退免疫保留已结算的直接伤害和连锁，不移动目标，也不触发碰撞。
        if (!units.TryGetValue(id, out var pushed) || pushed.Hp == 0 || Immune(pushed, effect)) return;
        var grid = EmptyGrid();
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
        buffs.Add(new Buff(mod.Effect, actor, actor, 0, stacks) { Definition = mod });
    }

    private void CreateDeathZone(Skill skill, int[] cells, int[] ids, int mainTargetCell, int duration)
    {
        var active = deathCells.ToDictionary(z => z.Cell, z => z.Remaining);
        for (int i = 0; i < cells.Length; i++)
        {
            int cell = cells[i];
            if (skill.DamageOnMain == true && cell == mainTargetCell) continue;
            int id = ids[i];
            if (id != 0 && units.TryGetValue(id, out var victim) && victim.Hp > 0)
            {
                Dispel(1, 0, -1, id);
                buffs.RemoveAll(b => b.Target == id);
                if (battle.FindPet(id, summons) != null) RemovePet(id);
                else
                {
                    units[id] = victim with { Hp = 0, Chain = 0 };
                    RemoveSummons(id);
                }
            }
            if (duration == 0) continue;
            active.TryGetValue(cell, out int old);
            active[cell] = old == -1 || duration == -1 ? -1 : Math.Max(old, duration);
        }
        deathCells = active.Select(p => new DeathCell(p.Key, p.Value)).ToArray();
        RefreshAuras();
    }

    private int[] Targets(Skill skill, out int mainTarget, out int[] zoneCells, out int mainCell)
    {
        zoneCells = [];
        mainCell = -1;
        var rules = battle.Rules;
        mainTarget = skill.Actor;
        if (skill.Damage == null && !skill.InstantDeath && !skill.StatusAttack && skill.DeathZoneTurns == null)
        {
            if (skill.Team.Length == 0) return [skill.Actor];
            var ids = new int[rules.Cells];
            bool around = skill.Team.All(m => m.AroundOwner);
            foreach (var u in player ? team : battle.Enemies)
                if (u.OnDestroyed == null && (around || units[u.Id].Hp > 0)) ids[units[u.Id].Cell] = u.Id;
            if (around)
                return Area(units[skill.Actor].Cell, skill.Range, skill.Radius).Select(cell => ids[cell]).ToArray();
            return ids;
        }
        var grid = EmptyGrid();
        var side = player ? battle.Enemies : team;
        // 主目标只从存活单位选择，范围格保留本回合刚阵亡的单位。
        foreach (var u in side)
            if (units.TryGetValue(u.Id, out var unit))
                grid[unit.Cell] = unit;
        int main = skill.FixedCell ?? MainTarget(grid, side, skill.Actor, skill.Skip);
        if ((uint)main >= (uint)rules.Cells) throw new NotSupportedException($"固定目标格 {main} 超出当前棋盘");
        mainTarget = grid[main]?.Id ?? 0;
        var cells = Area(main, skill.Range, skill.Radius);
        mainCell = main;
        if (skill.DeathZoneTurns != null) zoneCells = cells;
        var targets = new int[cells.Length];
        for (int i = 0; i < cells.Length; i++) targets[i] = grid[cells[i]]?.Id ?? 0;
        return targets;
    }

    private int MainTarget(Fighter?[] grid, Fighter[] side, int actor, bool skip)
    {
        // 集火优先于嘲讽。相同效果按行动顺序取目标，位移不改变该顺序。
        if (buffs.Count != 0)
        {
            Fighter? First(ModifierKind kind)
            {
                foreach (var u in side) if (Has(u.Id, kind)) return u;
                return null;
            }
            var forced = First(ModifierKind.Focus) ?? First(ModifierKind.Taunt);
            if (forced != null) return units[forced.Id].Cell;
            // 避开主目标不影响范围命中。没有其他活目标时仍可被选中。
            if (buffs.Any(b => Mod(b).Kind == ModifierKind.AvoidTarget))
            {
                var visible = (Fighter?[])grid.Clone();
                foreach (var u in grid)
                    if (u != null && Has(u.Id, ModifierKind.AvoidTarget)) visible[u.Cell] = null;
                if (visible.Any(u => u is { Hp: > 0 })) grid = visible;
            }
        }
        return Targeting.Main(grid, battle.Rules.Width, units[actor].Cell, skip);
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
        ending = true;
        if (deathCells.Length != 0)
            deathCells = deathCells.Where(z => z.Remaining != 1)
                .Select(z => z.Remaining < 0 ? z : z with { Remaining = z.Remaining - 1 }).ToArray();
        HashSet<int>? revived = null;
        if (buffs.Count == 0) return;
        if (buffs.Exists(b => Mod(b).Kind is ModifierKind.Dot or ModifierKind.Heal or ModifierKind.SpRegen))
            ResolveEndEffects(ref revived);
        Advance(0, revived: revived);
        RefreshAuras();
    }

    private void ResolveEndEffects(ref HashSet<int>? revived)
    {
        // 按红方、蓝方各自的格号顺序，在效果到期前结算持续伤害和治疗。
        var ordered = battle.Buffers?.EndOrder ?? new();
        var effects = battle.Buffers?.EndEffects ?? new();
        var allies = team;
        for (int pass = 0; pass < 2; pass++)
        {
            ordered.Clear();
            foreach (var u in pass == 0 ? battle.Enemies : allies)
            {
                if (!units.TryGetValue(u.Id, out var unit)) continue;
                int index = ordered.Count;
                while (index > 0 && ordered[index - 1].Cell > unit.Cell) index--;
                ordered.Insert(index, unit);
            }
            foreach (var u in ordered)
            {
                // 结算可能清除旧效果或触发新效果，逐目标冻结本次要结算的列表。
                effects.Clear();
                foreach (var b in buffs)
                    if (b.Target == u.Id && Mod(b).Kind is ModifierKind.Dot or ModifierKind.Heal or ModifierKind.SpRegen)
                        effects.Add(b);
                foreach (var b in effects)
                {
                    if (!units.TryGetValue(u.Id, out var target) || target.Hp == 0) break;
                    if (Mod(b).Kind == ModifierKind.SpRegen)
                    {
                        ChangeSp(pass == 1, (int)b.Effect.Rate);
                        continue;
                    }
                    if (Mod(b).Kind == ModifierKind.Heal)
                    {
                        Heal(b.Effect, b.Source, b.Target);
                        continue;
                    }
                    var source = b.SourceAction ?? SourceSkill(b.Source);
                    bool canRevive = Has(u.Id, ModifierKind.Revival);
                    Strike(source, u.Id, b.Effect, 0, b);
                    // 持续伤害触发复活时旧状态已清空，附带的新效果从下一回合开始计时。
                    if (canRevive && !Has(u.Id, ModifierKind.Revival))
                    {
                        (revived ??= new()).Add(u.Id);
                        break;
                    }
                }
            }
        }
    }
}
