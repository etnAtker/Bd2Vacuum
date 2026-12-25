namespace Bd2Vacuum.Battle;

public sealed record TrialResult(Solution Plan, int? CriticalSeed, int Wins, int Samples);

// 在有限预算内同时改变站位、出手顺序和施法时机。先按不触发随机暴击搜索，再独立复测候选。
public static class FormationTrials
{
    private sealed record Node(Board State, Placement[][] Path, double Score);

    public static TrialResult? Solve(Encounter battle, CancellationToken token = default, int attempt = 0)
    {
        token.ThrowIfCancellationRequested();
        bool dodge = battle.Friendly.Concat(battle.Opposing).SelectMany(s => s.Alternatives.Concat(s.Bursts).Append(s))
            .Any(s => s.Self.Concat(s.Team).Any(m => m.Kind == ModifierKind.Dodge && (m.Effect.Rate < 1 || m.MagicRate > 0)));
        bool enemyRandom = dodge || battle.Enemies.Any(u => u.CritChance is > 0 and < 1) ||
            battle.Opposing.SelectMany(s => s.Alternatives.Append(s)).SelectMany(s => s.Spawns)
                .Any(p => p.Unit.CritChance is > 0 and < 1 || p.Skill.Reservations.Any(r => r.RandomUse)) ||
            battle.Opposing.Any(s => s.Reservations.Any(r => r.RandomUse) ||
                s.Self.Concat(s.Team).Any(m => m.Effect.Stat == 7));
        bool playerRandom = battle.AllowPlayerCritical && (battle.Allies.Any(u => u.CritChance is > 0 and < 1) ||
            battle.Friendly.Any(s => s.Team.Concat(s.Self).Any(m => m.Effect.Stat == 7)));
        TrialResult? Evaluate(Solution? plan, bool explore)
        {
            if (plan != null && (!enemyRandom || !dodge && plan.Orders.Length == 1 &&
                BattleSequence.Advance(battle, BattleSequence.Initial(battle), battle.FirstTurn, plan.First, false).Won))
                return new TrialResult(plan, null, 0, 0);
            if (plan == null && !(explore && (playerRandom || enemyRandom))) return null;
            return Sample(battle, plan, explore, token, attempt * 10);
        }

        if (battle.Pets.Length == 1 && battle.Pets[0].Skill.SelfDestruct || battle.Friendly.Any(s => s.Basic == null))
            return Evaluate(FormationSearch.Solve(battle, token, quickFirst: true), false);
        int width = battle.Friendly.Any(s => s.Bursts.Length > 0) ? 24 : 6;
        bool lethal = battle.Opposing.Any(s => s.InstantDeath || s.Alternatives.Any(a => a.InstantDeath));
        var direct = attempt == 0 ? RoundSearch.Solve(battle with { AllowDeaths = lethal && battle.AllowDeaths },
            width, true, token: token, quickOnly: !lethal) : null;
        direct ??= Search(battle, 2400, false, attempt * 10, token).FirstOrDefault();
        var result = Evaluate(direct, true);
        if (result != null || lethal && attempt == 0) return result;
        return Evaluate(RoundSearch.Solve(battle, width, false, token: token), false);
    }

    private static TrialResult? Sample(Encounter battle, Solution? direct, bool explore, CancellationToken token, int offset)
    {
        Solution? best = null;
        int most = 0;
        // 先复测已有路线。排序和最终报告使用不同样本，不能将一次偶然获胜直接作为预览。
        const int rankingSamples = 48;
        IEnumerable<Solution> Candidates()
        {
            if (direct != null) yield return direct;
            if (!explore) yield break;
            foreach (int seed in Enumerable.Range(1 + offset, 6))
                foreach (var candidate in Search(battle, 4000, true, seed, token).Take(12))
                    yield return candidate;
        }
        foreach (var candidate in Candidates())
        {
            int wins = Repeat(battle, candidate.Orders, rankingSamples, 0, token, out _);
            if (wins <= most) continue;
            best = candidate;
            most = wins;
            if (most == rankingSamples) break;
        }
        if (best == null) return null;
        const int samples = 128;
        int successes = Repeat(battle, best.Orders, samples, 1000, token, out var preview);
        if (successes == 0) return null;
        return new TrialResult(best with { Orders = best.Orders[..preview.Length] }, preview.Seed, successes, samples);
    }

    private static IEnumerable<Solution> Search(Encounter battle, int budget, bool sampleCritical, int seed, CancellationToken token)
    {
        var random = new Random(seed);
        var allies = battle.Allies.Select(u => u.Id).ToHashSet();
        int living = battle.Allies.Count(u => u.Hp > 0);
        double basic = battle.Allies.Average(u => Math.Max(u.Physical, u.Magic));
        // 用面板、段数和范围粗估后续输出能力，实际存活与胜负均以双方完整结算为准。
        var power = battle.Friendly.Concat(battle.Opposing).ToDictionary(s => s.Actor, s =>
        {
            var actor = battle.Allies.Concat(battle.Enemies).Single(u => u.Id == s.Actor);
            return Math.Max(actor.Physical, actor.Magic) * (1 + (s.Damage?.Rate ?? 0) * s.Repeats * (s.Range == 0 ? 1 : 2));
        });
        var frontier = new List<Node> { new(BattleSequence.Initial(battle), [], 0) };
        int openings = 0, followups = 0;
        for (int round = 0; round < 6 && frontier.Count > 0; round++)
        {
            int turn = battle.FirstTurn + round * 2;
            var candidates = new Dictionary<string, Node>();
            foreach (var node in frontier)
            {
                var board = node.State;
                var team = battle.Team(board);
                var blocked = board.Units.Where(u => u.Hp == 0 && allies.Contains(u.Id)).Select(u => u.Cell);
                var cells = Enumerable.Range(0, battle.Rules.Cells).Except(blocked).ToArray();
                var skills = team.Select(u => battle.SkillFor(u.Id, board)).ToArray();
                var costs = skills.Select(s => BattleSequence.Available(board, s, turn)
                    ? BattleSequence.Cost(battle, board, s, 0) : int.MaxValue).ToArray();
                var indices = Enumerable.Range(0, team.Length).ToArray();
                for (int attempt = 0; attempt < budget / frontier.Count; attempt++)
                {
                    token.ThrowIfCancellationRequested();
                    int sp = board.BlueSp;
                    var order = new Placement[team.Length];
                    for (int i = 0; i < team.Length; i++)
                    {
                        int j = random.Next(i, cells.Length);
                        (cells[i], cells[j]) = (cells[j], cells[i]);
                        j = random.Next(i, indices.Length);
                        (indices[i], indices[j]) = (indices[j], indices[i]);
                        int k = indices[i];
                        bool cast = costs[k] <= sp && random.Next(100) < (skills[k].Damage == null ? 40 : 75);
                        if (cast) sp -= costs[k];
                        order[i] = new Placement(team[k].Id, cells[i], cast, Normal: !cast && random.Next(100) < 80);
                    }
                    if (round == 0) openings++;
                    else followups++;
                    Turn result;
                    try { result = BattleSequence.Advance(battle, board, turn, order, false, critical: sampleCritical ? random : null); }
                    catch (CollisionException) { continue; }
                    if (!result.Won) result = BattleSequence.Advance(battle, result.Final, turn + 1, null, false, critical: sampleCritical ? random : null);
                    var after = result.Final;
                    var blue = after.Units.Where(u => u.Hp > 0 && allies.Contains(u.Id)).ToArray();
                    if (blue.Length == 0 || !battle.AllowDeaths && blue.Length < living) continue;
                    if (result.Won)
                    {
                        if (!sampleCritical && round == 0 && !OpeningSearch.StableVictory(battle, order)) continue;
                        yield return new Solution([.. node.Path, order], openings, followups);
                        if (round > 0) break;
                        continue;
                    }
                    var red = after.Units.Where(u => u.Hp > 0 && u.OnDestroyed == null && !allies.Contains(u.Id) && battle.PetFor(u.Id, after) == null);
                    double score = blue.Sum(u => u.Hp * 0.4 + basic * 1.5 + power[u.Id] * 0.55) +
                        Math.Min(after.BlueSp, 10) * basic / 3 - red.Sum(u => (u.Spawned ? 0 : u.Hp) +
                            (u.Spawned ? Math.Max(u.Physical, u.Magic) : power[u.Id]) * 0.45);
                    // 不同存活阵容、用技回合和剩余 SP 分开竞争，避免只保留当轮伤害最高的路线。
                    string key = string.Join(",", after.Units.Where(u => u.Hp > 0).Select(u => u.Id)) + "/" +
                        string.Join(",", blue.Select(u => after.SkillTurns.GetValueOrDefault((u.Id, battle.SkillFor(u.Id).Costume)))) +
                        "/" + after.BlueSp / 5;
                    if (!candidates.TryGetValue(key, out var other) || score > other.Score)
                        candidates[key] = new Node(after, [.. node.Path, order], score);
                }
            }
            // 控制同一开局占用的名额，避免偶然的高伤害主导后续复测。
            frontier = candidates.Values.GroupBy(n => n.Path[0]).SelectMany(g => g.OrderByDescending(n => n.Score).Take(4))
                .OrderByDescending(n => n.Score).Take(32).ToList();
        }
    }

    // 每次均从原盘面按同一套行动重放。暴击引起的减员、选敌或 SP 变化可能使后续行动失效。
    private static int Repeat(Encounter battle, Placement[][] orders, int count, int start, CancellationToken token,
        out (int Seed, int Length) preview)
    {
        preview = default;
        int wins = 0;
        var seeds = new Random(start);
        for (int i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            int seed = seeds.Next();
            var random = new Random(seed);
            var board = BattleSequence.Initial(battle);
            for (int step = 0; step < orders.Length; step++)
            {
                int turn = battle.FirstTurn + step * 2;
                var order = orders[step];
                var team = battle.Team(board, livingOnly: false);
                if (team.Count(u => u.Hp > 0) != order.Length ||
                    order.Any(m => !team.Any(u => u.Hp > 0 && u.Id == m.Actor) ||
                        team.Any(u => u.Hp == 0 && u.Cell == m.Cell))) break;
                var casts = order.Where(m => m.Cast).Select(m => (Skill: battle.SkillFor(m.Actor, board), m.Burst)).ToArray();
                if (casts.Any(s => !BattleSequence.Available(board, s.Skill, turn)) ||
                    casts.Sum(s => BattleSequence.Cost(battle, board, s.Skill, s.Burst)) > board.BlueSp) break;
                Turn result;
                try { result = BattleSequence.Advance(battle, board, turn, order, false, critical: random); }
                catch (CollisionException) { break; }
                if (!result.Won) result = BattleSequence.Advance(battle, result.Final, turn + 1, null, false, critical: random);
                board = result.Final;
                if (!battle.AllowDeaths && battle.Allies.Any(a => a.Hp > 0 &&
                    board.Units.Any(u => u.Id == a.Id && u.Hp == 0))) break;
                if (!result.Won) continue;
                wins++;
                if (step + 1 > preview.Length) preview = (seed, step + 1);
                break;
            }
        }
        return wins;
    }
}
