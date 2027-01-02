namespace Bd2Vacuum.Battle;

public sealed record Encounter(Rules Rules, double MaxDefense, Fighter[] Allies, Fighter[] Enemies,
    int BlueSp, int RedSp, Move[] Pushes, Skill[] Friendly, Skill[] Opposing)
{
    internal SearchMetrics? Metrics { get; init; }
    internal Placement[] Formation { get; init; } = [];
    public bool Incoming => Opposing.Any(s => s.Damage != null || s.DeathZoneTurns != null || s.InstantDeath || s.StatusAttack || s.Spawns.Length > 0);
    public Summon[] Pets { get; init; } = [];
    public Fighter[] InitialPets { get; init; } = [];
    public Summon? Pet => Pets.Length == 1 ? Pets[0] : null;
    public Summon[] InitialSummons { get; init; } = [];
    public Summon? PetFor(int id, Board? board = null) => FindPet(id, board?.Summons ?? InitialSummons);

    internal Summon? FindPet(int id, Summon[] instances)
    {
        foreach (var pet in instances)
            if (pet.Skill.Actor == id) return pet;
        foreach (var pet in Pets)
            if (pet.Skill.Actor == id) return pet;
        return null;
    }
    internal bool Summoner(int id) => Pets.Length != 0 && Pets.Any(p => p.Owner == id);
    public bool AllowPlayerCritical { get; init; } = true;
    internal bool AllowPushCollision { get; init; } = true;
    public bool AllowDeaths { get; init; } = true;
    internal Board? Prepared { get; init; }
    public Modifier[] ExternalEffects { get; init; } = [];
    public IReadOnlyDictionary<(int Actor, int Costume), int> InitialReductions { get; init; } = Board.NoTurns;
    public int FirstTurn { get; init; } = 1;
    public IReadOnlyDictionary<(int Actor, int Costume), int> InitialSkillTurns { get; init; }
        = Board.NoTurns;
    internal Skill SkillFor(int id, Board? board = null) => FindSkill(id, board?.Summons ?? InitialSummons);
    internal Skill FindSkill(int id, Summon[] instances)
    {
        if (FindPet(id, instances) is { } pet) return pet.Skill;
        foreach (var s in Friendly)
            if (s.Actor == id) return s;
        throw new InvalidOperationException($"缺少角色 {id} 的技能");
    }

    internal bool IsAlly(int id)
    {
        foreach (var a in Allies) if (a.Id == id) return true;
        return false;
    }

    // 只约束准备时存活的正式队员。阵亡格和召唤物退场不计入新增减员。
    internal bool ViolatesCasualtyLimit(Board board)
    {
        if (AllowDeaths) return false;
        foreach (var unit in board.Units)
            if (unit.Hp == 0)
                foreach (var ally in Allies)
                    if (unit.Id == ally.Id && ally.Hp > 0) return true;
        return false;
    }

    internal Fighter[] Team(Board board, bool livingOnly = true)
    {
        var team = new Fighter[Allies.Length + board.Summons.Length + Pets.Length];
        int count = 0;
        foreach (var unit in board.Units)
            if ((!livingOnly || unit.Hp > 0) && (IsAlly(unit.Id) || PetFor(unit.Id, board) != null))
                team[count++] = unit;
        if (count != team.Length) Array.Resize(ref team, count);
        return team;
    }

    internal TurnBuffers? Buffers { get; init; }
}
public sealed record Turn(Step[] Steps, Hit[] Hits, Board Final, bool Won)
{
    internal int ActionCount { get; init; }
    public IReadOnlyDictionary<int, int>? RedReservations { get; init; }
    public IReadOnlyDictionary<int, int> RedActions => Final.RedActions;
}

public static class BattleSequence
{
    public static Board Initial(Encounter battle) =>
        battle.Prepared ?? new(battle.Allies.Concat(battle.Enemies).Concat(battle.InitialPets).ToArray(), [], battle.BlueSp, battle.RedSp)
            { DeathCells = battle.Rules.DeathCells, CooldownReductions = battle.InitialReductions,
                SkillTurns = battle.InitialSkillTurns, Summons = battle.InitialSummons };

    public static Encounter Resume(Encounter battle, IEnumerable<Buff> active, Board? initial = null)
    {
        var board = initial ?? Initial(battle);
        var turn = new SkillTurn(WithSpawns(battle, board), board, null, battle.FirstTurn, false, null);
        return battle with { Prepared = turn.Restore(active) };
    }

    internal static Board Prepare(Encounter battle, Board board, int number) =>
        battle.Rules.DeathTime?.Level(number) > 0
            ? new SkillTurn(WithSpawns(battle, board), board, null, number, false, null).Prepare()
            : board;

    internal static Encounter WithSpawns(Encounter battle, Board previous)
    {
        // 先把上回合已落地的召唤物接到队尾。当前行动中新生成的单位下轮才预约。
        if (previous.Spawns.Length != 0 || battle.Enemies.Any(u => u.Spawned))
        {
            bool Present(int id) => previous.Units.Any(u => u.Id == id);
            battle = battle with
            {
                Enemies = [.. battle.Enemies.Where(u => !u.Spawned || Present(u.Id)), .. previous.Spawns.Select(p => p.Unit)],
                Opposing = [.. battle.Opposing.Where(s => Present(s.Actor)), .. previous.Spawns.Select(p => p.Skill)]
            };
        }
        return battle;
    }

    // 从准备盘面重放，不复用搜索缓存。持续伤害可以在最后一轮敌方响应时结束战斗。
    public static Board VerifyVictory(Encounter battle, Placement[][] orders, int? criticalSeed = null)
    {
        var critical = criticalSeed is int seed ? new Random(seed) : null;
        var board = Initial(battle);
        for (int i = 0; i < orders.Length; i++)
        {
            int turn = battle.FirstTurn + 2 * i;
            var result = Advance(battle, board, turn, orders[i], critical);
            if (!result.Won) result = Advance(battle, result.Final, turn + 1, null, critical);
            if (battle.ViolatesCasualtyLimit(result.Final))
                throw new InvalidOperationException($"第 {turn} 回合的方案违反禁止减员设置");
            if (result.Won)
            {
                if (i + 1 != orders.Length) throw new InvalidOperationException("胜利后仍有行动指令");
                return result.Final;
            }
            board = result.Final;
        }
        throw new InvalidOperationException("从准备盘面重放方案未获胜");
    }

    // 我方在奇数回合预扣双方 SP，敌方在下一回合执行仍存活者的预约。
    public static Turn Advance(Encounter battle, Board previous, int number, Placement[]? order, Random? critical = null) =>
        Advance(battle, previous, number, order, trace: true, critical: critical);

    internal static Turn Advance(Encounter battle, Board previous, int number, Placement[]? order, bool trace,
        int actionLimit = int.MaxValue, Random? critical = null)
    {
        if (order != null && battle.Metrics != null) battle.Metrics.Expansions++;
        if (number < 1 || (number % 2 == 1) != (order != null)) throw new ArgumentException("回合与行动方不一致");
        battle = WithSpawns(battle, previous);
        Skill Basic(Skill s) => s.Basic ?? throw new NotSupportedException($"角色 {s.Actor} 缺少普攻配置");
        Skill Blue(Placement m)
        {
            var s = battle.SkillFor(m.Actor, previous);
            if (m.Normal && m.Cast || !m.Cast && m.Burst != 0) throw new ArgumentException("行动类型不合法");
            if (m.Cast)
            {
                int cost = Cost(battle, previous, s, m.Burst);
                var cast = s.AtLevel(m.Burst);
                return cost == cast.Cost ? cast : cast with { Cost = cost };
            }
            return m.Normal ? Basic(s) : battle.Buffers?.Push(s) ?? s with { Costume = -1, Cost = 0 };
        }
        Skill Red(Skill s, Fighter actor)
        {
            int action = previous.RedActions[s.Actor];
            return action == 0 ? Basic(s.ForCostume(actor.ActiveCostume)) : s.ForCostume(action);
        }
        int length = order == null ? battle.Opposing.Length : Math.Min(order.Length, actionLimit);
        var skills = battle.Buffers?.Queue(length) ?? new Skill[length];
        if (order != null)
        {
            for (int i = 0; i < skills.Length; i++) skills[i] = Blue(order[i]);
        }
        else
        {
            int count = 0;
            foreach (var s in battle.Opposing)
                foreach (var u in previous.Units)
                    if (u.Id == s.Actor && u.Hp > 0) { skills[count++] = Red(s, u); break; }
            if (count != skills.Length) Array.Resize(ref skills, count);
        }
        return new SkillTurn(battle, previous, order, number, trace, critical).Resolve(skills);
    }

    public static Turn Open(Encounter battle, Placement[] order) => Advance(battle, Initial(battle), battle.FirstTurn, order);

    public static Turn EnemyTurn(Encounter battle, Board previous) =>
        Advance(battle, previous, battle.FirstTurn + 1, null);

    public static Turn Finish(Encounter battle, Board previous, Placement[] order) => Advance(battle, previous, battle.FirstTurn + 2, order);

    // 仅结算上一回合留下的费用修正，基础费用最低为零，爆发的额外费用单独加算。
    internal static int Cost(Encounter battle, Board board, Skill skill, int level)
    {
        if (Transformed(board, skill)) return 0;
        int cost = skill.AtLevel(level).Cost;
        int change = 0;
        foreach (var buff in board.Buffs)
            if (buff.Target == skill.Actor) change += buff.SpChange;
        if (change == 0) return cost;
        if (battle.Rules.SpReductionMin is not int min || battle.Rules.SpReductionMax is not int max)
            throw new NotSupportedException("缺少技能 SP 消耗修正上下限");
        return cost - skill.Cost + Math.Max(0, skill.Cost + Math.Clamp(change, min, max));
    }

    internal static int Reduction(Board board, int actor, int costume)
    {
        int current = 0;
        foreach (var b in board.Buffs)
            if (b.Target == actor && b.Definition?.Kind == ModifierKind.MaxCooldownReduction) current += (int)b.TotalRate;
        return board.CooldownReductions.TryGetValue((actor, costume), out int saved) ? Math.Max(saved, current) : current;
    }

    // 首回合按出手顺序共享 SP。不传随机源时，每个角色取首个可用预约。
    internal static IEnumerable<Reservation?> OpeningReservations(Encounter battle, Random? random = null,
        Func<Fighter, int>? observed = null)
    {
        var board = Initial(battle);
        int sp = board.RedSp;
        foreach (var skill in battle.Opposing)
        {
            var unit = board.Units.Single(u => u.Id == skill.Actor);
            var action = unit.Hp == 0 || unit.OnDestroyed != null ||
                board.Buffs.Any(b => b.Target == skill.Actor && (b.Silence || b.Stunned))
                ? null : Reserve(skill, sp, board.SkillTurns, battle.FirstTurn, observed?.Invoke(unit), random, board);
            sp -= action?.SpReqCount ?? 0;
            yield return action;
        }
    }

    public static Reservation? Reserve(Skill skill, int sp, IReadOnlyDictionary<(int Actor, int Costume), int> turns,
        int turn, int? observed = null, Random? random = null, Board? board = null)
    {
        // 首回合预施法已经结算并清空该单位的预约，不再用剩余 SP 补选备用服装。
        if (turn == 1 && skill.PriorityUse && turns.TryGetValue((skill.Actor, skill.Costume), out int cast) && cast == 1)
            return null;
        foreach (var r in skill.Reservations)
        {
            if (r.SpReqCount > sp || turns.TryGetValue((skill.Actor, r.Costume), out int used) && used + r.Cooldown > turn + (board == null ? 0 : Reduction(board, skill.Actor, r.Costume)))
                continue;
            // 客户端按服装顺序检查，使用率乘 100 后与 0..99 的整数做包含等号的比较。
            // 当前准备回合已有结果，只有概率预约可以跳过可用的前序技能。
            if (r.RandomUse && (observed.HasValue ? observed != r.Costume :
                random != null && r.SkillUseRate * 100 < random.Next(100))) continue;
            return r;
        }
        return null;
    }

    // 变身外观编号不参与技能查询。只有原服装的同一变身效果可免 SP、冷却。
    internal static bool Transformed(Board board, Skill skill)
    {
        foreach (var m in skill.Self)
            if (m.Kind == ModifierKind.Transformation)
                foreach (var b in board.Buffs)
                    if (b.Target == skill.Actor && b.Effect.Id == m.Effect.Id) return true;
        return false;
    }

    internal static bool Available(Board board, Skill skill, int turn)
    {
        if (!Transformed(board, skill) && board.SkillTurns.TryGetValue((skill.Actor, skill.Costume), out int used) &&
            used + skill.Cooldown > turn + Reduction(board, skill.Actor, skill.Costume)) return false;
        foreach (var buff in board.Buffs)
            if (buff.Target == skill.Actor && (buff.Silence || buff.Stunned)) return false;
        return true;
    }
}
