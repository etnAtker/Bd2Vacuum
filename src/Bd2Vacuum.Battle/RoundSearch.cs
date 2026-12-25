namespace Bd2Vacuum.Battle;

// 每层包括一次我方行动和一次敌方响应。保留少量不同的敌方残血阵型，限制跨回合分支数。
internal static class RoundSearch
{
    private sealed record Node(Board State, Placement[][] Path, long EnemyHp, long AllyHp);

    // 六轮允许首轮使用的九回合冷却技能再次出手。
    internal static Solution? Solve(Encounter battle, int width, bool quickFirst, int maxRounds = 6,
        CancellationToken token = default, bool quickOnly = false)
    {
        bool lethal = battle.Opposing.Any(s => s.InstantDeath || s.Alternatives.Any(a => a.InstantDeath));
        int openings = 0, followups = 0;
        if (quickFirst && !lethal && battle.Pets.Length == 0 && battle.Allies.Count(u => u.Hp > 0) >= 4)
        {
            var quick = Search(battle, width, maxRounds, token, lethal, true, ref openings, ref followups);
            if (quick != null) return quick;
        }
        if (quickOnly) return null;
        return Search(battle, width, maxRounds, token, lethal, false, ref openings, ref followups);
    }

    private static Solution? Search(Encounter battle, int width, int maxRounds, CancellationToken token,
        bool lethal, bool quick, ref int openings, ref int followups)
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
        bool selfDestruct = battle.Opposing.Any(s => s.SelfDestruct || s.Alternatives.Any(a => a.SelfDestruct));
        bool counter = battle.Friendly.SelectMany(s => s.Self).Any(m => m.Kind == ModifierKind.Wounded && m.Effect.Rate > 0);
        var formations = new Dictionary<(int, bool), Placement[][]>();
        var frontier = new List<Node> { new(BattleSequence.Initial(battle), [], 0, 0) };
        for (int round = 1; round <= maxRounds && frontier.Count > 0; round++)
        {
            int turn = battle.FirstTurn + (round - 1) * 2;
            // 同号召唤物可同时在场。额外的召唤物会抬高队伍总 HP，给重召路线单独留候选，
            // 避免它们仅凭高血量淘汰留 SP、推迟召唤的路线。
            var regular = new List<Node>();
            var repeated = new List<Node>();
            foreach (var node in frontier)
            {
                token.ThrowIfCancellationRequested();
                var team = battle.Team(node.State);
                bool rows = !lethal && battle.Pets.Length != 0 && round <= 2 && team.Length <= 3;
                var blocked = node.State.Units.Where(u => Ally(u, node.State) && u.Hp == 0).Select(u => u.Cell).ToArray();
                // 减员后同样的人数可能对应不同的队员和空位，不能复用完整阵容的排法。
                IEnumerable<Placement[]> orders;
                if (quick && round == 1)
                {
                    // 首轮轮换先手，保留击退配合。后续先按固定顺序尝试技能与普攻。
                    orders = Enumerable.Range(0, team.Length).SelectMany(i => FormationSearch.Enumerate(
                        battle.Rules, [.. team.Skip(i), .. team.Take(i)], blocked: blocked, fixedOrder: true)).ToArray();
                }
                else if (blocked.Length > 0 || battle.Pets.Length != 0)
                    orders = FormationSearch.Enumerate(battle.Rules, team, rows, blocked, fixedOrder: quick);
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
                        var order = formation.Select(p => choice[p.Actor] with { Cell = p.Cell }).ToArray();
                        // 嘲讽角色独占后排，避免横向和向后攻击波及队友。
                        if (guard != null && team.Any(u => u.Id == guard.Actor))
                        {
                            int i = Array.FindIndex(order, m => m.Actor == guard.Actor);
                            int back = battle.Rules.Cells - battle.Rules.Width + order[i].Cell % battle.Rules.Width;
                            if (blocked.Contains(back) || order.Any(m => m.Actor != guard.Actor && m.Cell == back)) continue;
                            order[i] = order[i] with { Cell = back };
                        }
                        if (round == 1) openings++;
                        else followups++;
                        Turn attack;
                        try { attack = BattleSequence.Advance(battle, node.State, turn, order, trace: false); }
                        catch (CollisionException) { continue; }
                        if (attack.Won)
                        {
                            if (!battle.AllowDeaths && LostAlly(attack.Final)) continue;
                            if (round == 1 && randomCrit && dots.Count == 0 && !OpeningSearch.StableVictory(battle, order)) continue;
                            return new Solution([.. node.Path, order], openings, followups);
                        }
                        long hp = attack.Final.Units.Where(u => u.OnDestroyed == null && !u.Spawned && !Ally(u, attack.Final)).Sum(u => u.Hp);
                        var best = battle.Pets.Length != 0 && attack.Final.Summons.Any(p => battle.PetFor(p.Skill.Actor) == null)
                            ? repeated : regular;
                        bool pendingDamage = selfDestruct || counter || dots.Count > 0 && attack.Final.Buffs.Any(b => dots.Contains(b.Effect.Id));
                        if (!pendingDamage)
                        {
                            if (round == maxRounds) continue;
                            if (best.Count >= width)
                            {
                                long health = lethal ? attack.Final.Units.Where(u => Ally(u, attack.Final)).Sum(u => u.Hp) : 0;
                                if (Score(hp, health) > Score(best[^1].EnemyHp, best[^1].AllyHp)) continue;
                            }
                        }
                        foreach (var (moves, board) in FrontRows(order, attack.Final, battle.Rules.Width, lethal))
                        {
                            var response = BattleSequence.Advance(battle, board, turn + 1, null, trace: false);
                            if (response.Won && (battle.AllowDeaths || !LostAlly(response.Final))) return new Solution([.. node.Path, moves], openings, followups);
                            if (response.Won || round == maxRounds) continue;
                            var after = response.Final;
                            long remaining = pendingDamage ? after.Units.Where(u => u.OnDestroyed == null && !u.Spawned && !Ally(u, after)).Sum(u => u.Hp) : hp;
                            Keep(best, node, moves, after, remaining);
                        }
                    }
            }
            regular.AddRange(repeated);
            frontier = regular;
        }
        return null;

        // 即死战要保留能多行动一轮的队伍，避免只按当轮输出淘汰召唤路线。
        long Score(long hp, long health) => lethal ? hp - health : hp;

        bool LostAlly(Board board) => board.Units.Count(u => u.Hp > 0 && allies.Contains(u.Id)) < living;

        void Keep(List<Node> best, Node node, Placement[] order, Board after, long hp)
        {
            var team = after.Units.Where(u => Ally(u, after)).ToArray();
            // 续算时已经阵亡的队员仍占格，只检查本次求解后新增的减员。
            int survivors = team.Count(u => u.Hp > 0 && allies.Contains(u.Id));
            if (battle.AllowDeaths ? survivors == 0 : survivors < living) return;
            long health = team.Sum(u => u.Hp);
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

        bool Equivalent(Node node, long hp, Board next)
        {
            if ((lethal || battle.Pets.Length != 0) && !node.State.Units.Where(u => Ally(u, node.State) && u.Hp > 0).Select(u => u.Id)
                .SequenceEqual(next.Units.Where(u => Ally(u, next) && u.Hp > 0).Select(u => u.Id))) return false;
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
                return node.State.Units.Where(u => u.OnDestroyed == null && !Ally(u, node.State))
                    .Select(u => (u.Id, u.Cell, u.Hp > 0)).SequenceEqual(next.Units.Where(u => u.OnDestroyed == null && !Ally(u, next))
                        .Select(u => (u.Id, u.Cell, u.Hp > 0)));
            }
            return node.EnemyHp == hp && node.State.Units.Where(u => u.OnDestroyed == null && !Ally(u, node.State))
                .SequenceEqual(next.Units.Where(u => u.OnDestroyed == null && !Ally(u, next)));
        }
    }

    // 同列互换不改变我方选敌、出手顺序和召唤空格。只在敌方响应前展开前排人选。
    private static IEnumerable<(Placement[], Board)> FrontRows(Placement[] order, Board board, int width, bool lethal)
    {
        yield return (order, board);
        if (!lethal) yield break;
        for (int i = 1; i < order.Length; i++)
        {
            var back = order[i];
            int front = Array.FindIndex(order, m => m.Cell % width == back.Cell % width);
            if (front == i) continue;
            var first = order[front];
            var variant = order.ToArray();
            variant[front] = first with { Cell = back.Cell };
            variant[i] = back with { Cell = first.Cell };
            var units = board.Units.Select(u => u.Id == first.Actor ? u with { Cell = back.Cell } :
                u.Id == back.Actor ? u with { Cell = first.Cell } : u).ToArray();
            yield return (variant, board with { Units = units });
        }
    }

    // 可保留 SP 等待后续回合。按爆发等级从低到高尝试每个可支付的技能。
    private static IEnumerable<Dictionary<int, Placement>> AllActions(Encounter battle, Fighter[] team, Board board, int turn)
    {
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
            var skill = battle.SkillFor(id, board);
            if (BattleSequence.Available(board, skill, turn))
                for (int level = 0; level <= skill.Bursts.Length; level++)
                {
                    int cost = BattleSequence.Cost(battle, board, skill, level);
                    if (cost > sp) continue;
                    moves[id] = new Placement(id, -1, true, level);
                    foreach (var plan in Walk(index + 1, sp - cost)) yield return plan;
                }
            moves[id] = new Placement(id, -1, Normal: true);
            foreach (var plan in Walk(index + 1, sp)) yield return plan;
            moves[id] = new Placement(id, -1);
            foreach (var plan in Walk(index + 1, sp)) yield return plan;
        }
    }

    // 召唤物可保留到后续回合与高消耗技能配合。
    private static IEnumerable<Dictionary<int, Placement>> Actions(Encounter battle, Fighter[] team, Board board, int turn,
        bool skipPush)
    {
        // 召唤可以等到空格或 SP 充足时再用，历史记录只影响冷却。
        var available = team.Select(u => battle.SkillFor(u.Id, board)).Where(s =>
            (battle.Summoner(s.Actor) || s.Damage != null || s.StatusAttack || s.Team.Length > 0 || s.Self.Length > 0) &&
            BattleSequence.Available(board, s, turn)).ToArray();
        for (int mask = 0; mask < 1 << available.Length; mask++)
        {
            var casts = available.Where((s, i) => (mask & (1 << i)) != 0).ToArray();
            if (battle.Pets.Length == 1 && battle.InitialPets.Length == 0 && battle.Friendly.Any(s => s.Damage != null) &&
                casts.Any(s => s.SelfDestruct) &&
                !casts.Any(s => s.Damage != null && !s.SelfDestruct)) continue;
            int left = board.BlueSp - casts.Sum(s => BattleSequence.Cost(battle, board, s, 0));
            if (left < 0 || available.Except(casts).Any(s => !s.SelfDestruct &&
                (s.Damage != null || battle.Summoner(s.Actor) && !board.SkillTurns.ContainsKey((s.Actor, s.Costume))) &&
                BattleSequence.Cost(battle, board, s, 0) <= left)) continue;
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
