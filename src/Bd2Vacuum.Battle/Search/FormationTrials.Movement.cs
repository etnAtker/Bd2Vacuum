namespace Bd2Vacuum.Battle;

public static partial class FormationTrials
{
    // 按存活队员保留上轮队列，新增召唤物在队尾。格号取实际推演盘面，包含击退。
    internal static Placement[] AfterTurn(Encounter battle, Board board, Placement[] previous)
    {
        var team = battle.Team(board);
        var result = new List<Placement>(team.Length);
        foreach (var before in previous)
            foreach (var u in team)
                if (u.Id == before.Actor) result.Add(new(u.Id, u.Cell));
        foreach (var u in team)
            if (!result.Any(m => m.Actor == u.Id)) result.Add(new(u.Id, u.Cell));
        return result.ToArray();
    }

    // 按执行器的目标顺序模拟拖动，交换两人的一次拖动只计一次。
    internal static (int Moves, int Sorts) Cost(Placement[] current, Placement[] goal)
    {
        Span<Placement> live = stackalloc Placement[current.Length];
        current.AsSpan().CopyTo(live);
        int moves = 0, sorts = 0;
        for (int i = 0; i < goal.Length; i++)
        {
            var m = goal[i];
            int j = i;
            while (live[j].Actor != m.Actor) j++;
            if (live[j].Cell != m.Cell)
            {
                for (int k = i; k < live.Length; k++)
                    if (live[k].Cell == m.Cell) { live[k] = live[k] with { Cell = live[j].Cell }; break; }
                live[j] = m;
                moves++;
            }
            if (j == i) continue;
            (live[i], live[j]) = (live[j], live[i]);
            sorts++;
        }
        return (moves, sorts);
    }

    internal static (int Known, int Moves, int Sorts) Operations(Encounter battle, TrialResult trial,
        Placement[][]? formations = null)
    {
        int known = 0, moves = 0, sorts = 0;
        var orders = trial.Plan.Orders;
        var board = BattleSequence.Initial(battle);
        var random = trial.CriticalSeed is int seed ? new Random(seed) : null;
        for (int i = 0; i < orders.Length; i++)
        {
            var current = i == 0 ? battle.Formation : AfterTurn(battle, board, orders[i - 1]);
            if (formations != null) formations[i] = current;
            if (MatchesTeam(battle, current, orders[i]))
            {
                var cost = Cost(current, orders[i]);
                known++;
                moves += cost.Moves;
                sorts += cost.Sorts;
            }
            if (i + 1 < orders.Length) board = ReplayRound(battle, board, i, orders[i], random, out _)!.Final;
        }
        return (known, moves, sorts);
    }

    internal static bool MatchesTeam(Encounter battle, Placement[] current, Placement[] goal) =>
        current.Length == goal.Length && FormationSearch.ValidPositions(current, battle.Rules) &&
        goal.All(m => current.Any(u => u.Actor == m.Actor));

    private static Solution? FinishInPlace(Encounter battle, Func<Placement[], bool>? tried, CancellationToken token)
    {
        var current = battle.Formation;
        if (current.Length == 0 || battle.Pets.Length != 0 || battle.Friendly.Any(s => s.Basic == null)) return null;
        var board = BattleSequence.Initial(battle);
        var team = battle.Team(board);
        if (team.Length != current.Length || !FormationSearch.ValidPositions(current, battle.Rules) ||
            team.Any(u => !current.Any(m => m.Actor == u.Id)) ||
            SearchProfile.Blocked(battle, board).Any(cell => current.Any(m => m.Cell == cell))) return null;
        // 按需要切换的动作、爆发点击次数排列原地候选。
        int Clicks(Dictionary<int, Placement> actions)
        {
            int clicks = 0;
            foreach (var m in current)
            {
                var goal = actions[m.Actor];
                if (goal.Normal != m.Normal || goal.Cast != m.Cast) clicks++;
                if (goal.Cast) clicks += Math.Abs(goal.Burst - m.Burst);
            }
            return clicks;
        }
        int tested = 0;
        foreach (var actions in RoundSearch.AllActions(battle, team, board, battle.FirstTurn, push: false)
            .Take(64).OrderBy(Clicks))
        {
            token.ThrowIfCancellationRequested();
            var order = current.Select(m => actions[m.Actor] with { Cell = m.Cell }).ToArray();
            if (tried?.Invoke(order) == true) continue;
            tested++;
            var attack = BattleSequence.Advance(battle, board, battle.FirstTurn, order, false);
            if (attack.Won && !battle.ViolatesCasualtyLimit(attack.Final) &&
                team.All(u => attack.Final.Units.Any(a => a.Id == u.Id && a.Hp > 0)) &&
                OpeningSearch.StableVictory(battle, order))
                return new Solution([order], tested, 0);
        }
        return null;
    }

    // 优先整队不动。只改变格号和顺序，动作、费用与爆发始终绑定原角色。
    internal static IEnumerable<Placement[]> LessInput(Placement[] current, Placement[] goal, Rules rules, bool reorder = true)
    {
        var original = Cost(current, goal);
        if (original == (0, 0)) yield break;
        var placed = current.ToDictionary(m => m.Actor, m => m.Cell);
        var changed = Enumerable.Range(0, goal.Length).Where(i => goal[i].Cell != placed[goal[i].Actor]).ToArray();
        // 大量重复召唤时只尝试整队复位或仅复原队列。
        int count = changed.Length <= 5 ? 1 << changed.Length : 2;
        var options = new List<((int, int) Cost, Placement[] Order)>();
        void Add(Placement[] order)
        {
            if (!FormationSearch.ValidPositions(order, rules)) return;
            if (reorder && original.Sorts > 0)
            {
                var natural = current.Select(m => order.Single(p => p.Actor == m.Actor)).ToArray();
                var sorted = Cost(current, natural);
                if (sorted.CompareTo(original) < 0) options.Add((sorted, natural));
            }
            var cost = Cost(current, order);
            if (cost.CompareTo(original) < 0) options.Add((cost, order));
        }
        for (int mask = 0; mask < count; mask++)
        {
            var order = goal.ToArray();
            for (int i = 0; i < changed.Length && mask != count - 1; i++)
            {
                if ((mask & (1 << i)) != 0) continue;
                var m = goal[changed[i]];
                order[changed[i]] = m with { Cell = placed[m.Actor] };
            }
            Add(order);
        }
        // 同列可交换前后排来让出原格。敌方响应和光环可能依赖深度，仍需重放。
        var aligned = goal.ToArray();
        foreach (int i in changed)
        {
            int cell = placed[aligned[i].Actor];
            if (aligned[i].Cell == cell || aligned[i].Cell % rules.Width != cell % rules.Width) continue;
            int j = Array.FindIndex(aligned, m => m.Cell == cell);
            if (j >= 0) aligned[j] = aligned[j] with { Cell = aligned[i].Cell };
            aligned[i] = aligned[i] with { Cell = cell };
        }
        if (aligned.Any(m => m.Cell != placed[m.Actor] && !goal.Contains(m))) Add(aligned);
        foreach (var option in options.OrderBy(o => o.Cost)) yield return option.Order;
    }

    // 后续沿用同一阵型时，单改本轮往往只会把拖动推迟一轮。先一起改，再尝试只改本轮。
    private static IEnumerable<(Placement[][] Orders, bool Joint)> Alternatives(Placement[][] plan, int start,
        Placement[] current, Rules rules, bool reorder)
    {
        var goal = plan[start];
        int end = start + 1;
        while (end < plan.Length)
        {
            var next = plan[end];
            if (next.Length != goal.Length) break;
            int i = 0;
            while (i < goal.Length && next[i].Actor == goal[i].Actor && next[i].Cell == goal[i].Cell) i++;
            if (i != goal.Length) break;
            end++;
        }
        foreach (var option in LessInput(current, goal, rules, reorder))
        {
            var orders = (Placement[][])plan.Clone();
            orders[start] = option;
            if (end > start + 1)
            {
                var joint = (Placement[][])orders.Clone();
                for (int j = start + 1; j < end; j++) joint[j] = new Placement[option.Length];
                for (int i = 0; i < option.Length; i++)
                {
                    int index = 0;
                    while (goal[index].Actor != option[i].Actor) index++;
                    for (int j = start + 1; j < end; j++)
                        joint[j][i] = plan[j][index] with { Cell = option[i].Cell };
                }
                yield return (joint, true);
            }
            yield return (orders, false);
        }
    }

    private static TrialResult Simplify(Encounter battle, SearchProfile profile, TrialResult trial,
        Func<Placement[], bool>? tried, CancellationToken token, Func<bool> stop)
    {
        var original = trial.Plan.Orders;
        if (stop()) return trial;
        var formations = new Placement[original.Length][];
        var cost = Operations(battle, trial, formations);
        var initial = BattleSequence.Initial(battle);
        var best = trial;
        bool shortSearch = battle.Friendly.Any(s => s.Basic == null);
        // 短程配置可能没有敌方普攻。收尾替换只接受我方直接击杀，不扩展到未配置的响应。
        bool Equivalent(Placement[][] orders, int? seed, bool replacePush)
        {
            var baseline = replacePush ? best.Plan.Orders : original;
            int length = Replay(battle, initial, baseline, seed.HasValue ? new Random(seed.Value) : null, out var a, out int before);
            int compared = Replay(battle, initial, orders, seed.HasValue ? new Random(seed.Value) : null, out var b, out int after, shortSearch);
            if (length != compared) return false;
            if (length == 0) return true;
            if (replacePush && after > before) return false;
            var left = new TrialSummary();
            var right = new TrialSummary();
            left.Record(battle, a, 0, length);
            right.Record(battle, b, 0, length);
            return !left.BetterThan(right) && !right.BetterThan(left);
        }

        bool Confirm(Placement[][] orders, bool joint, bool replacePush)
        {
            if (!profile.PlayerRandom && !profile.EnemyRandom) return true;
            // 同种子逐场核对，保留原有报告的胜场和轮数。
            int samples = Math.Max(CheckSamples, trial.Samples);
            var seeds = new Random(trial.Samples == 512 ? 6000 : trial.Samples > 0 ? 2000 : 1000);
            for (int i = 0; i < (joint ? 512 : samples); i++)
            {
                token.ThrowIfCancellationRequested();
                // 连续改变多轮时，用续算样本补足 512 场，检查低概率的选敌和伤害偏差。
                if (i == samples) seeds = new Random(6000);
                if (stop() || !Equivalent(orders, seeds.Next(), replacePush)) return false;
            }
            return true;
        }

        bool Accept(Placement[][] orders, bool joint, bool replacePush)
        {
            token.ThrowIfCancellationRequested();
            if (orders[0] != best.Plan.First && tried?.Invoke(orders[0]) == true) return false;
            if (!Equivalent(orders, trial.CriticalSeed, replacePush)) return false;
            if (orders.Length == 1 && trial.Samples == 0 && profile.PlayerRandom &&
                !OpeningSearch.StableVictory(battle, orders[0])) return false;
            var candidate = trial with { Plan = trial.Plan with { Orders = orders }, Continued = false };
            var next = Operations(battle, candidate);
            int change = (next.Moves, next.Sorts).CompareTo((cost.Moves, cost.Sorts));
            if (next.Known != cost.Known || change > 0 || change == 0 && !replacePush) return false;
            if (!Confirm(orders, joint, replacePush)) return false;
            cost = next;
            best = candidate;
            return true;
        }

        // 先独立确认末轮，避免前面某轮的调序改变选敌后丢掉已经验证的原地收尾。
        for (int i = original.Length - 1; i >= 0 && cost.Moves + cost.Sorts > 0; i--)
        {
            if (shortSearch && i < original.Length - 1) break;
            if (!MatchesTeam(battle, formations[i], original[i])) continue;
            foreach (var (orders, joint) in Alternatives(best.Plan.Orders, i, formations[i], battle.Rules, trial.Wins == trial.Samples))
            {
                if (stop()) return best;
                if (Accept(orders, joint, false)) break;
            }
        }

        // 仅首轮有实机预约，已选的击退无需切换。后续轮次及独立配置默认优先普攻。
        if (shortSearch || trial.Wins != trial.Samples || stop()) return best;
        var pushes = new List<(int Round, int Index)>();
        for (int i = original.Length - 1; i >= 0; i--)
        {
            var order = best.Plan.Orders[i];
            for (int j = 0; j < order.Length; j++)
            {
                var m = order[j];
                if (m.Cast || m.Normal || !battle.IsAlly(m.Actor)) continue;
                if (i == 0 && battle.Formation.Any(p => p.Actor == m.Actor && !p.Cast && !p.Normal)) continue;
                pushes.Add((i, j));
            }
        }
        if (pushes.Count == 0) return best;

        // 一次重放尽量覆盖全部击退。有战术用途的击退阻止整批替换时，从收尾开始逐个核对。
        bool Replace(IEnumerable<(int Round, int Index)> changes, bool joint)
        {
            var plan = best.Plan.Orders;
            var orders = (Placement[][])plan.Clone();
            foreach (var (round, index) in changes)
            {
                if (orders[round] == plan[round]) orders[round] = plan[round].ToArray();
                orders[round][index] = orders[round][index] with { Normal = true };
            }
            return Accept(orders, joint, true);
        }
        if (Replace(pushes, pushes[0].Round != pushes[^1].Round) || pushes.Count == 1) return best;
        foreach (var push in pushes)
        {
            if (stop()) break;
            Replace([push], false);
        }
        return best;
    }
}
