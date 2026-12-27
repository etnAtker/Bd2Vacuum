namespace Bd2Vacuum.Battle;

public static partial class FormationTrials
{
    [Flags]
    private enum Approach { Attack = 0, Support = 1, Control = 2 }

    // 只为比较路线估值。实际治疗已计入存活者 HP，溢出治疗不计分。
    internal static double Reserve(Fighter current, Fighter basis, long shield, bool critical)
    {
        if (current.Hp <= 0) return 0;
        double gain = critical ? Math.Max(0, Math.Clamp(current.CritChance, 0, 1) - Math.Clamp(basis.CritChance, 0, 1)) : 0;
        return Math.Min(current.MaxHp, shield) * 0.2 + gain * current.CritDamage * Math.Max(current.Physical, current.Magic);
    }

    private sealed class Strategy
    {
        private readonly Dictionary<(int, int), Approach> roles = new();
        private readonly Dictionary<int, Fighter> allies;
        private readonly bool critical;
        internal readonly Approach Available;

        internal Strategy(Encounter battle)
        {
            allies = battle.Allies.ToDictionary(u => u.Id);
            critical = battle.AllowPlayerCritical;
            foreach (var root in battle.Friendly)
                for (int level = 0; level <= root.Bursts.Length; level++)
                {
                    var skill = root.AtLevel(level);
                    var role = Approach.Attack;
                    foreach (var m in EffectIndex.Modifiers(skill))
                    {
                        if (m.Kind is ModifierKind.Shield or ModifierKind.Heal or ModifierKind.Revival ||
                            critical && SearchProfile.CriticalChange(m) > 0)
                            role |= Approach.Support;
                        if (m.Kind is ModifierKind.Silence or ModifierKind.Stun) role |= Approach.Control;
                    }
                    roles[(root.Actor, level)] = role;
                    Available |= role;
                }
        }

        internal Approach Classify(Placement[] moves)
        {
            var role = Approach.Attack;
            foreach (var move in moves)
                if (move.Cast) role |= roles.GetValueOrDefault((move.Actor, move.Burst));
            return role;
        }

        internal double Value(Board board)
        {
            double score = 0;
            foreach (var u in board.Units)
            {
                if (u.Hp <= 0 || !allies.TryGetValue(u.Id, out var basis)) continue;
                long shield = 0;
                foreach (var b in board.Buffs)
                    if (b.Target == u.Id) shield += b.Shield;
                score += Reserve(u, basis, shield, critical);
            }
            return score;
        }
    }

    // 每种开局保留一个候选，其余名额按评分填满。相同开局的上限仍为四条。
    private static List<Node> Diverse(IEnumerable<Node> ranked)
    {
        var selected = new List<Node>();
        var others = new List<Node>();
        var seen = new HashSet<Approach>();
        foreach (var node in ranked)
            if (seen.Add(node.Opening)) selected.Add(node);
            else if (others.Count < 32) others.Add(node);
        selected.AddRange(others.Take(32 - selected.Count));
        return selected;
    }

    private struct TrialSummary
    {
        internal int Seed, Length;
        internal int? Failure;
        internal int Rounds;
        private int survivors;
        private long health;

        internal void Record(Encounter battle, Board board, int seed, int turns)
        {
            if (turns > Length) (Seed, Length) = (seed, turns);
            Rounds += turns;
            foreach (var unit in board.Units)
                if (unit.Hp > 0 && battle.IsAlly(unit.Id))
                {
                    survivors++;
                    health += unit.Hp;
                }
        }

        internal readonly bool BetterThan(TrialSummary other) =>
            (-Rounds, survivors, health).CompareTo((-other.Rounds, other.survivors, other.health)) > 0;
    }

    private static Solution Improve(Encounter battle, SearchProfile profile, Solution original, bool sampled,
        CancellationToken token, int offset, Func<Placement[], bool>? tried, System.Diagnostics.Stopwatch clock, int milliseconds, bool continuing = false)
    {
        long start = clock.ElapsedMilliseconds;
        long until = Math.Min(milliseconds * 4L / 5, start + Math.Min(350, milliseconds / 10));
        long searchUntil = until - (until - start) / 5;
        bool Stop() => clock.ElapsedMilliseconds >= searchUntil;
        if (original.Orders.Length == 1 || Stop() || battle.Pets.Length != 0 || battle.Friendly.Any(s => s.Basic == null))
            return original;
        var strategy = new Strategy(battle);

        // 与原方案共用排名样本。确定性方案的替代者必须无随机事件也能胜利，并通过全部复测。
        int count = profile.PlayerRandom || profile.EnemyRandom ? RankingSamples : 1;
        var best = original;
        int most = Repeat(battle, best.Orders, count, 0, token, out var rank, stop: Stop);
        bool Consider(Solution candidate)
        {
            if (Stop()) return false;
            int wins = Repeat(battle, candidate.Orders, count, 0, token, out var score, sampled ? most : count, stop: Stop);
            if (wins == 0 || !sampled && wins != count || wins < most || wins == most && !score.BetterThan(rank)) return false;
            if (continuing && (candidate.Orders.Length > original.Orders.Length ||
                Replay(battle, BattleSequence.Initial(battle), candidate.Orders, null, out _) != candidate.Orders.Length)) return false;
            best = candidate;
            most = wins;
            rank = score;
            return true;
        }

        // 从实际盘面轮换先手。相同的方案长度也可能在暴击后提前收尾。
        if (continuing && !profile.Lethal && original.First.Length >= 4 && !Stop())
        {
            var quick = RoundSearch.Solve(battle with { AllowDeaths = false }, profile, true, original.Orders.Length,
                token, quickOnly: true, tried: tried, stop: Stop);
            if (quick != null) Consider(quick);
        }
        // 让快速搜索单独尝试未被原开局采用的辅助或控场技能，保留原路线作比较。
        var missing = strategy.Available & ~strategy.Classify(original.First);
        if (missing != Approach.Attack && !profile.Lethal && original.First.Length >= 4 && !Stop())
        {
            bool Skip(Placement[] moves) => (strategy.Classify(moves) & missing) == 0 || tried?.Invoke(moves) == true;
            var other = RoundSearch.Solve(battle with { AllowDeaths = false }, profile, true, original.Orders.Length,
                token, quickOnly: true, tried: Skip, stop: Stop);
            if (other != null) Consider(other);
        }
        if (strategy.Available != Approach.Attack && !Stop())
            foreach (var candidate in Search(battle, 800, sampled, offset + 12, token, Stop, strategy, tried).Take(8))
                Consider(candidate);

        // 每次只展开比当前胜局短的路线。先从初盘重排，再保留前几轮重搜收尾。
        void Shorten(Node? prefix, int width, int seed, bool random)
        {
            int limit = best.Orders.Length - 1;
            if ((prefix?.Path.Length ?? 0) >= limit || Stop()) return;
            foreach (var candidate in Search(battle, width, random, seed, token, Stop, tried: tried,
                prefix: prefix, maxRounds: limit).Take(16))
                if (Consider(candidate) || Stop()) break;
        }
        Shorten(null, best.Orders.Length == 2 ? 400 : 1200, offset + 13, sampled);
        if (best.Orders.Length > 2)
            Shorten(null, 640, offset + 14, false);
        if (best.Orders.Length > 2 && !Stop())
            foreach (var prefix in Prefixes(battle, best.Orders, sampled ? rank.Seed : null))
            {
                if (Stop()) break;
                Shorten(prefix, 240, offset + 32 + prefix.Path.Length, false);
            }
        if ((sampled || continuing) && most == count && best.Orders.Length > 1 && !Stop())
            RefineTurns(battle, best, token, Stop, tried, Consider);
        if (ReferenceEquals(best, original) || count == 1) return best;

        return Confirm(battle, original, best, sampled, token, () => clock.ElapsedMilliseconds >= until);
    }

    // 排名样本可能漏掉低概率的战败。额外复测也占比较预算，未完成就沿用原方案。
    internal static Solution Confirm(Encounter battle, Solution original, Solution best, bool sampled,
        CancellationToken token, Func<bool> stop)
    {
        const int checkSeed = 1000;
        int baseline = Repeat(battle, original.Orders, CheckSamples, checkSeed, token, out var before, stop: stop);
        int wins = Repeat(battle, best.Orders, CheckSamples, checkSeed, token, out var after,
            sampled ? baseline : CheckSamples, stop);
        if (stop() || wins == 0 || !sampled && wins != CheckSamples) return original;
        // 全胜方案不能靠少量样本中的提前暴击换取更短轮数。独立抽样，遇到败局立即停止。
        if (baseline == CheckSamples && wins == baseline && after.Rounds < before.Rounds)
        {
            const int extra = 512;
            if (Repeat(battle, best.Orders, extra, 4000, token, out _, extra, stop) != extra) return original;
        }
        return wins > baseline || wins == baseline && after.BetterThan(before) ? best : original;
    }
}
