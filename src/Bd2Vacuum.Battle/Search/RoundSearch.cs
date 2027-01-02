namespace Bd2Vacuum.Battle;

// 每层包括一次我方行动和一次敌方响应。保留少量不同的敌方残血阵型，限制跨回合分支数。
internal static class RoundSearch
{
    private sealed record Node(Board State, Placement[][] Path, long EnemyHp, long AllyHp);

    // 只给首轮枚举排序。覆盖按出手前的格子估算，击退、嘲讽、击杀换目标仍由完整模拟决定。
    private static int[] PreferredColumns(Encounter battle, Board board, Fighter[] team)
    {
        var rules = battle.Rules;
        var enemies = new Fighter?[rules.Cells];
        foreach (var u in board.Units)
            if (!battle.IsAlly(u.Id) && u.Hp > 0) enemies[u.Cell] = u;
        var threats = battle.Opposing.Where(s => s.InitialAction > 0).Select(s => s.Actor).ToHashSet();
        var result = new int[team.Length];
        if (enemies.All(u => u == null)) return result;
        for (int i = 0; i < team.Length; i++)
        {
            int id = team[i].Id;
            var choice = new ActionChoices(battle, board, id, battle.FirstTurn);
            var skill = choice.Count > 0 && choice.BaseCost <= board.BlueSp ? choice.Skill : choice.Skill.Basic;
            if (skill?.Damage == null || skill.FixedCell.HasValue) continue;
            int best = -1;
            for (int col = 0; col < rules.Width; col++)
            {
                int main = Targeting.Main(enemies, rules.Width, col, skill.Skip);
                int score = 0;
                foreach (int cell in Targeting.Area(rules, main, skill.Range, skill.Radius))
                    if (enemies[cell] is { } target)
                        score += target.OnDestroyed != null ? 1 : threats.Contains(target.Id) ? 3 : 2;
                if (score <= best) continue;
                best = score;
                result[i] = col;
            }
        }
        return result;
    }

    private static bool HurtsOwnSide(Skill skill)
    {
        if (skill.SelfDestruct) return true;
        foreach (var m in skill.Team)
            if (m.Kind == ModifierKind.Dot || m.Replacement?.Kind == ModifierKind.Dot) return true;
        foreach (var m in skill.Self)
            if (m.Kind == ModifierKind.Dot || m.Replacement?.Kind == ModifierKind.Dot) return true;
        return false;
    }

    // 保留反击、持续伤害、敌方自爆和物件退场等可能在敌方回合获胜的盘面。
    internal static bool CanFinishOnResponse(Encounter battle, Board board)
    {
        foreach (var buff in board.Buffs)
            if (buff.Definition?.Kind is null or ModifierKind.Dot or ModifierKind.Wounded) return true;
        foreach (var enemy in battle.Enemies)
            if (enemy.OnDestroyed != null) return true;
        foreach (var skill in battle.Opposing)
            if (HurtsOwnSide(skill) || skill.Alternatives.Length != 0 || skill.Spawns.Length != 0) return true;
        return false;
    }

    // 六轮允许首轮使用的九回合冷却技能再次出手。
    internal static Solution? Solve(Encounter battle, SearchProfile profile, bool quickFirst, int maxRounds = 6,
        CancellationToken token = default, bool quickOnly = false, Func<Placement[], bool>? tried = null, Func<bool>? stop = null,
        bool compact = false)
    {
        int width = profile.Width;
        bool lethal = profile.Lethal;
        int openings = 0, followups = 0;
        if (quickFirst && !lethal && battle.Pets.Length == 0 && battle.Allies.Count(u => u.Hp > 0) >= 4)
        {
            var quick = Search(battle, width, maxRounds, token, lethal, true, ref openings, ref followups, tried, stop);
            if (quick != null) return quick;
        }
        if (quickOnly) return null;
        return Search(battle, width, maxRounds, token, lethal, false, ref openings, ref followups, tried, stop, compact);
    }

    private static Solution? Search(Encounter battle, int width, int maxRounds, CancellationToken token,
        bool lethal, bool quick, ref int openings, ref int followups, Func<Placement[], bool>? tried, Func<bool>? stop,
        bool compact = false)
    {
        var allies = battle.Allies.Select(u => u.Id).ToHashSet();
        int living = battle.Allies.Count(u => u.Hp > 0);
        bool Ally(Fighter u, Board board) => allies.Contains(u.Id) || battle.PetFor(u.Id, board) != null;
        var guard = battle.Friendly.FirstOrDefault(s => s.Self.Any(m => m.Kind == ModifierKind.Shield) &&
            s.Self.Any(m => m.Kind == ModifierKind.Taunt));
        bool saveSp = battle.Friendly.Any(s => s.RatePerSp > 0);
        bool randomCrit = battle.Allies.Any(u => u.CritChance is > 0 and < 1);
        var dots = battle.Friendly.SelectMany(s => s.Bursts.Append(s)).SelectMany(s => s.Hostile)
            .Where(m => m.Kind == ModifierKind.Dot).Select(m => m.Effect.Id).ToHashSet();
        bool selfDamage = battle.Opposing.Any(s => HurtsOwnSide(s) || s.Alternatives.Any(HurtsOwnSide));
        bool counter = battle.Friendly.SelectMany(s => s.Self).Any(m => m.Kind == ModifierKind.Wounded && m.Effect.Rate > 0);
        bool columnsOnly = lethal && ColumnsOnly(battle);
        var formations = new Dictionary<(int, bool), Placement[][]>();
        var frontier = new List<Node> { new(BattleSequence.Initial(battle), [], 0, 0) };
        for (int round = 1; round <= maxRounds && frontier.Count > 0; round++)
        {
            int turn = battle.FirstTurn + (round - 1) * 2;
            // 同号召唤物可同时在场。额外的召唤物会抬高队伍总 HP，给重召路线单独留候选，
            // 避免它们仅凭高血量淘汰留 SP、推迟召唤的路线。
            var regular = new List<Node>();
            var repeated = new List<Node>();
            // 单独自爆可直接收尾，也可能因当轮伤害高挤掉留到下一轮配合降防的路线。
            var exploded = new List<Node>();
            foreach (var node in frontier)
            {
                token.ThrowIfCancellationRequested();
                var team = battle.Team(node.State);
                bool share = columnsOnly && node.State.Buffs.Length == 0;
                bool rows = !lethal && battle.Pets.Length != 0 && round <= 2 && team.Length <= 3;
                var blocked = SearchProfile.Blocked(battle, node.State).ToArray();
                // 减员后同样的人数可能对应不同的队员和空位，不能复用完整阵容的排法。
                IEnumerable<Placement[]> orders;
                if (quick && round == 1)
                {
                    // 首轮轮换先手，保留击退配合。后续先按固定顺序尝试技能与普攻。
                    orders = Enumerable.Range(0, team.Length).SelectMany(i => FormationSearch.Enumerate(
                        battle.Rules, [.. team.Skip(i), .. team.Take(i)], blocked: blocked, fixedOrder: true));
                }
                else if (round == 1 && !lethal && battle.Pets.Length == 0 && team.Length >= 4)
                    orders = FormationSearch.Enumerate(battle.Rules, team, blocked: blocked,
                        preferred: PreferredColumns(battle, node.State, team));
                else if (blocked.Length > 0 || battle.Pets.Length != 0)
                    orders = FormationSearch.Enumerate(battle.Rules, team, rows, blocked, fixedOrder: quick,
                        singleColumn: compact && team.Length >= 3);
                else
                {
                    if (!formations.TryGetValue((team.Length, rows), out var cached))
                        formations[(team.Length, rows)] = cached = FormationSearch.Enumerate(battle.Rules, team, rows,
                            fixedOrder: quick).ToArray();
                    orders = cached;
                }
                var choices = (!lethal && (battle.Pets.Length != 0 || team.Length >= 4)
                    ? Actions(battle, team, node.State, turn, quick && round > 1)
                    : AllActions(battle, team, node.State, turn)).ToArray();
                foreach (var formation in orders)
                    foreach (var choice in choices)
                    {
                        token.ThrowIfCancellationRequested();
                        if (stop?.Invoke() == true) return null;
                        var order = new Placement[formation.Length];
                        for (int k = 0; k < order.Length; k++)
                        {
                            var place = formation[k];
                            order[k] = choice[place.Actor] with { Cell = place.Cell };
                        }
                        // 嘲讽角色独占后排，避免横向和向后攻击波及队友。
                        if (guard != null && team.Any(u => u.Id == guard.Actor))
                        {
                            int i = Array.FindIndex(order, m => m.Actor == guard.Actor);
                            int back = battle.Rules.Cells - battle.Rules.Width + order[i].Cell % battle.Rules.Width;
                            if (blocked.Contains(back) || order.Any(m => m.Actor != guard.Actor && m.Cell == back)) continue;
                            order[i] = order[i] with { Cell = back };
                        }
                        // 只在行动完全不读取我方行号时共享结算。光环等位置相关技能按新站位从头推演。
                        Turn? shared = null;
                        for (int i = 0; i < (lethal ? order.Length : 1); i++)
                        {
                            var moves = i == 0 ? order : SwapFront(order, battle.Rules.Width, i);
                            if (moves == null) continue;
                            if (round == 1 && tried?.Invoke(moves) == true) continue;
                            if (round == 1) openings++;
                            else followups++;
                            Turn attack;
                            if (shared != null) attack = shared;
                            else
                            {
                                try { attack = BattleSequence.Advance(battle, node.State, turn, moves, trace: false); }
                                catch (CollisionException) { continue; }
                                if (i == 0 && share && AllPresent(team, attack.Final)) shared = attack;
                            }
                            if (attack.Won)
                            {
                                if (battle.ViolatesCasualtyLimit(attack.Final)) continue;
                                if (round == 1 && randomCrit && dots.Count == 0 && !OpeningSearch.StableVictory(battle, moves)) continue;
                                return new Solution([.. node.Path, moves], openings, followups);
                            }
                            long hp = Health(attack.Final, false);
                            var best = regular;
                            if (battle.Pets.Length != 0)
                            {
                                if (attack.Final.Summons.Any(p => battle.PetFor(p.Skill.Actor) == null)) best = repeated;
                                else if (!lethal && moves.Any(m => m.Cast && battle.PetFor(m.Actor, node.State)?.Skill.SelfDestruct == true) &&
                                    !moves.Any(m => m.Cast && battle.IsAlly(m.Actor) && battle.SkillFor(m.Actor).Damage != null))
                                    best = exploded;
                            }
                            bool pendingDamage = round == maxRounds ? CanFinishOnResponse(battle, attack.Final) :
                                selfDamage || counter || dots.Count > 0 && attack.Final.Buffs.Any(b => dots.Contains(b.Effect.Id));
                            if (!pendingDamage)
                            {
                                if (round == maxRounds) continue;
                                if (best.Count >= width)
                                {
                                    long health = lethal ? Health(attack.Final, true) : 0;
                                    if (Score(hp, health) > Score(best[^1].EnemyHp, best[^1].AllyHp)) continue;
                                }
                            }
                            var board = i > 0 && shared != null ? Reposition(shared.Final, moves) : attack.Final;
                            var response = BattleSequence.Advance(battle, board, turn + 1, null, trace: false);
                            if (response.Won && !battle.ViolatesCasualtyLimit(response.Final)) return new Solution([.. node.Path, moves], openings, followups);
                            if (response.Won || round == maxRounds) continue;
                            var after = response.Final;
                            long remaining = pendingDamage ? Health(after, false) : hp;
                            Keep(best, node, moves, after, remaining);
                        }
                    }
            }
            regular.AddRange(repeated);
            regular.AddRange(exploded);
            frontier = regular;
        }
        return null;

        // 即死战要保留能多行动一轮的队伍，避免只按当轮输出淘汰召唤路线。
        long Score(long hp, long health) => lethal ? hp - health : hp;

        long Health(Board board, bool friendly)
        {
            long hp = 0;
            foreach (var unit in board.Units)
                if (friendly ? Ally(unit, board) : unit.OnDestroyed == null && !unit.Spawned && !Ally(unit, board))
                    hp += unit.Hp;
            return hp;
        }

        void Keep(List<Node> best, Node node, Placement[] order, Board after, long hp)
        {
            int survivors = 0;
            long health = 0;
            foreach (var u in after.Units)
            {
                if (Ally(u, after)) health += u.Hp;
                if (u.Hp > 0 && allies.Contains(u.Id)) survivors++;
            }
            if (battle.AllowDeaths ? survivors == 0 : survivors < living) return;

            int same = best.FindIndex(b => Equivalent(b, hp, after));
            if (same >= 0)
            {
                var other = best[same];
                if (saveSp && other.State.BlueSp != after.BlueSp)
                {
                    if (other.State.BlueSp > after.BlueSp) return;
                }
                else if (Score(other.EnemyHp, other.AllyHp) < Score(hp, health) ||
                    other.EnemyHp == hp && other.AllyHp >= health) return;
                best.RemoveAt(same);
            }
            int index = best.FindIndex(b => Score(b.EnemyHp, b.AllyHp) > Score(hp, health) ||
                b.EnemyHp == hp && b.AllyHp < health);
            best.Insert(index < 0 ? best.Count : index, new Node(after, [.. node.Path, order], hp, health));
            if (best.Count > width) best.RemoveAt(width);
        }

        // 同一节点会和队列中的多个盘面比较，直接按原顺序遍历，避免逐次创建筛选序列。
        bool SameSide(Board left, Board right, bool friendly, bool exact = false)
        {
            Fighter? Next(Board board, ref int index)
            {
                while (index < board.Units.Length)
                {
                    var u = board.Units[index++];
                    if (friendly ? u.Hp > 0 && Ally(u, board) : u.OnDestroyed == null && !Ally(u, board)) return u;
                }
                return null;
            }
            int i = 0, j = 0;
            while (true)
            {
                var a = Next(left, ref i);
                var b = Next(right, ref j);
                if (a == null || b == null) return a == b;
                if (a.Id != b.Id || exact && a != b) return false;
                if (!friendly && (a.Cell != b.Cell || (a.Hp > 0) != (b.Hp > 0))) return false;
            }
        }

        bool Equivalent(Node node, long hp, Board next)
        {
            if ((lethal || battle.Pets.Length != 0) && !SameSide(node.State, next, true)) return false;
            // 为后续范围技能保留不同的击退结果，避免同一阵型的伤害差异占满候选。
            if (battle.Pets.Length != 0 || guard != null)
            {
                // 耗费决定伤害时同一阵型优先蓄 SP，分开保留已开盾和未开盾的路线。
                if (saveSp && guard != null)
                {
                    var key = (guard.Actor, guard.Costume);
                    if (node.State.SkillTurns.ContainsKey(key) != next.SkillTurns.ContainsKey(key)) return false;
                }
                else if (node.State.BlueSp != next.BlueSp) return false;
                return SameSide(node.State, next, false);
            }
            return node.EnemyHp == hp && SameSide(node.State, next, false, exact: true);
        }
    }

    internal static bool ColumnsOnly(Encounter battle)
    {
        if (battle.Enemies.Any(u => u.OnDestroyed != null)) return false;
        var roots = battle.Friendly.Concat(battle.Pets.Concat(battle.InitialSummons).Select(p => p.Skill));
        foreach (var root in roots)
            foreach (var skill in EffectIndex.Variants(root))
            {
                if (skill.Basic is { Team.Length: > 0 } or { Self.Length: > 0 } or { Hostile.Length: > 0 }) return false;
                if (skill.Team.Length > 0 || skill.Self.Length > 0 || skill.Trigger != null ||
                    skill.DeathZoneTurns.HasValue || skill.Spawns.Length != 0) return false;
                foreach (var m in EffectIndex.Modifiers(skill))
                    if (m.Kind is not (ModifierKind.Stat or ModifierKind.Dispel or ModifierKind.Vulnerable)) return false;
            }
        return true;
    }

    // 退场会改变后续召唤的空格，即使同一轮又补入新单位也不能共享。
    private static bool AllPresent(Fighter[] team, Board board)
    {
        foreach (var u in team)
        {
            bool present = false;
            foreach (var current in board.Units)
                if (u.Id == current.Id) { present = true; break; }
            if (!present) return false;
        }
        return true;
    }

    private static Board Reposition(Board board, Placement[] moves)
    {
        var units = (Fighter[])board.Units.Clone();
        for (int i = 0; i < units.Length; i++)
            foreach (var move in moves)
                if (units[i].Id == move.Actor && units[i].Cell != move.Cell)
                    units[i] = units[i] with { Cell = move.Cell };
        return board with { Units = units };
    }

    internal static Placement[]? SwapFront(Placement[] order, int width, int index)
    {
        var back = order[index];
        for (int i = 0; i < index; i++)
        {
            var first = order[i];
            if (first.Cell % width != back.Cell % width) continue;
            var variant = order.ToArray();
            variant[i] = first with { Cell = back.Cell };
            variant[index] = back with { Cell = first.Cell };
            return variant;
        }
        return null;
    }

    // 可保留 SP 等待后续回合。按爆发等级从低到高尝试每个可支付的技能。
    internal static IEnumerable<Dictionary<int, Placement>> AllActions(Encounter battle, Fighter[] team, Board board, int turn,
        bool push = true)
    {
        var options = team.Select(u => new ActionChoices(battle, board, u.Id, turn)).ToArray();
        var moves = new Dictionary<int, Placement>();
        return Walk(0, board.BlueSp);

        IEnumerable<Dictionary<int, Placement>> Walk(int index, int sp)
        {
            if (index == team.Length)
            {
                yield return new Dictionary<int, Placement>(moves);
                yield break;
            }
            int id = team[index].Id;
            var choice = options[index];
            for (int level = 0; level < choice.Count; level++)
            {
                int cost = choice.Cost(level);
                if (cost > sp) continue;
                moves[id] = new Placement(id, -1, true, level);
                foreach (var plan in Walk(index + 1, sp - cost)) yield return plan;
            }
            moves[id] = new Placement(id, -1, Normal: true);
            foreach (var plan in Walk(index + 1, sp)) yield return plan;
            if (!push) yield break;
            moves[id] = new Placement(id, -1);
            foreach (var plan in Walk(index + 1, sp)) yield return plan;
        }
    }

    // 召唤物可保留到后续回合与高消耗技能配合。
    private static IEnumerable<Dictionary<int, Placement>> Actions(Encounter battle, Fighter[] team, Board board, int turn,
        bool skipPush)
    {
        // 召唤可以等到空格或 SP 充足时再用，历史记录只影响冷却。
        var options = team.ToDictionary(u => u.Id, u => new ActionChoices(battle, board, u.Id, turn));
        var available = options.Values.Select(c => c.Skill).Where(s =>
            (battle.Summoner(s.Actor) || s.Damage != null || s.StatusAttack || s.Team.Length > 0 || s.Self.Length > 0) &&
            options[s.Actor].Count > 0).ToArray();
        for (int mask = 0; mask < 1 << available.Length; mask++)
        {
            var casts = available.Where((s, i) => (mask & (1 << i)) != 0).ToArray();
            int left = board.BlueSp - casts.Sum(s => options[s.Actor].BaseCost);
            if (left < 0 || available.Except(casts).Any(s => !s.SelfDestruct &&
                (s.Damage != null || battle.Summoner(s.Actor) && !board.SkillTurns.ContainsKey((s.Actor, s.Costume))) &&
                options[s.Actor].BaseCost <= left)) continue;
            var moves = team.ToDictionary(u => u.Id, u =>
            {
                bool cast = casts.Any(s => s.Actor == u.Id);
                return new Placement(u.Id, -1, cast, Normal: !cast);
            });
            yield return moves;
            if (skipPush || casts.Length == 0 && battle.Pets.Length == 0) continue;
            var basics = moves.Values.Where(m => m.Normal).ToArray();
            for (int bits = 1; bits < 1 << basics.Length; bits++)
            {
                var plan = new Dictionary<int, Placement>(moves);
                for (int i = 0; i < basics.Length; i++)
                    if ((bits & (1 << i)) != 0) plan[basics[i].Actor] = basics[i] with { Normal = false };
                yield return plan;
            }
        }
    }
}
