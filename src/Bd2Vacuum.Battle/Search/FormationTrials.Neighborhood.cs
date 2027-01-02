namespace Bd2Vacuum.Battle;

public static partial class FormationTrials
{
    // 只有复测出现败局才换起点。每次从完整初盘出发，轮换队员顺序和随机序列。
    private static Solution Restart(Encounter battle, Solution original, CancellationToken token, int offset,
        Func<bool> finish, Func<Placement[], bool>? tried)
    {
        const int seed = 1000;
        int most = Repeat(battle, original.Orders, CheckSamples, seed, token, out var summary, stop: finish);
        if (most == CheckSamples || finish()) return original;
        var best = original;
        int starts = most * 4 < CheckSamples * 3 ? 4 : 2;
        bool Consider(IEnumerable<Solution> candidates)
        {
            foreach (var candidate in candidates.Take(12))
            {
                int wins = Repeat(battle, candidate.Orders, CheckSamples, seed, token, out var score, most + 1, finish);
                if (wins <= most) continue;
                most = wins;
                best = candidate;
                summary = score;
                if (most == CheckSamples) return true;
            }
            return false;
        }

        for (int i = 1; i <= starts && !finish(); i++)
            if (Consider(Search(battle, 1200, i % 2 == 1, offset + i * 16, token, finish, tried: tried, rotation: i)))
                return best;

        // 从一次败局的最后可行动盘面向前扩大重搜范围。每条新路线都从初盘复测，包括保留的前缀。
        if (summary.Failure is int failure && !finish())
            foreach (var prefix in Prefixes(battle, best.Orders, failure))
            {
                if (finish()) break;
                if (Consider(Search(battle, 600, true, offset + 80 + prefix.Path.Length, token, finish, prefix: prefix)))
                    break;
            }

        // 同时改变相邻两轮的施法、出手顺序或站位。用小样本筛选后再计入整场比较。
        var random = new Random(offset + 96);
        for (int i = best.Orders.Length - 2; i >= 0 && most < CheckSamples && !finish(); i--)
        {
            var left = Variants(best.Orders[i], battle.Rules).ToArray();
            var right = Variants(best.Orders[i + 1], battle.Rules).ToArray();
            int baseline = Repeat(battle, best.Orders, 12, seed, token, out _);
            for (int n = 0; n < 24 && baseline < 12 && !finish(); n++)
            {
                var orders = (Placement[][])best.Orders.Clone();
                orders[i] = left[random.Next(left.Length)];
                orders[i + 1] = right[random.Next(right.Length)];
                if (i == 0 && tried?.Invoke(orders[i]) == true) continue;
                int early = Repeat(battle, orders, 12, seed, token, out _, baseline + 1);
                if (early <= baseline) continue;
                int prior = most;
                if (Consider([best with { Orders = orders }])) return best;
                if (most > prior) baseline = early;
            }
        }
        return best;
    }

    // 固定方案也可能提前结算。先用少量胜局筛选能缩短平均轮数的局部替换。
    private static void RefineTurns(Encounter battle, Solution best, CancellationToken token, Func<bool> stop,
        Func<Placement[], bool>? tried, Func<Solution, bool> consider)
    {
        const int screening = 4;
        Repeat(battle, best.Orders, screening, 0, token, out var current, stop: stop);
        for (int step = best.Orders.Length - 2; step >= 0 && !stop(); step--)
            foreach (var moves in Variants(best.Orders[step], battle.Rules))
            {
                if (stop()) return;
                if (step == 0 && tried?.Invoke(moves) == true) continue;
                var orders = (Placement[][])best.Orders.Clone();
                orders[step] = moves;
                if (Repeat(battle, orders, screening, 0, token, out var early, screening, stop) < screening ||
                    early.Rounds >= current.Rounds) continue;
                var candidate = best with { Orders = orders };
                if (!consider(candidate)) continue;
                best = candidate;
                current = early;
            }
    }

    private static IEnumerable<Node> Prefixes(Encounter battle, Placement[][] orders, int? seed)
    {
        var random = seed.HasValue ? new Random(seed.Value) : null;
        var board = BattleSequence.Initial(battle);
        var states = new List<Board>();
        for (int i = 0; i < orders.Length && i + 1 < RepairRounds; i++)
        {
            var next = ReplayRound(battle, board, i, orders[i], random, out _);
            if (next == null || next.Won || !next.Final.Units.Any(u => u.Hp > 0 && battle.IsAlly(u.Id))) break;
            board = next.Final;
            states.Add(board);
        }
        for (int length = states.Count; length > 0; length--)
            yield return new Node(states[length - 1], orders[..length], 0);
    }
}
