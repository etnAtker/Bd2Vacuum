namespace Bd2Vacuum.Battle;

public sealed class SearchMetrics
{
    public int Expansions { get; internal set; }
    public long? FirstWinMs { get; internal set; }
    public long PlanMs { get; internal set; }
    public int MovementExpansions { get; internal set; }
    internal readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
}

public sealed record TrialResult(Solution Plan, int? CriticalSeed, int Wins, int Samples)
{
    internal bool Continued { get; init; }
}

// 在有限预算内同时改变站位、出手顺序和施法时机。先按不触发随机暴击搜索，再独立复测候选。
public static partial class FormationTrials
{
    private const int SearchRounds = 6;
    private const int RepairRounds = SearchRounds + 2;
    private const int RankingSamples = 48;
    private const int CheckSamples = 128;
    private sealed record Node(Board State, Placement[][] Path, double Score, Approach Opening = Approach.Attack);

    private static bool ValidContinuation(Encounter battle, Placement[][] orders)
    {
        foreach (var order in orders)
        {
            if (order.Length == 0 || !FormationSearch.ValidPositions(order, battle.Rules)) return false;
            foreach (var m in order)
            {
                var skill = battle.Friendly.FirstOrDefault(s => s.Actor == m.Actor);
                if (skill == null || m.Normal && (m.Cast || skill.Basic == null) ||
                    !m.Cast && !m.Normal && !battle.Pushes.Any(p => p.Actor == m.Actor) ||
                    m.Burst < 0 || m.Burst > (m.Cast ? skill.Bursts.Length : 0)) return false;
            }
        }
        return true;
    }

    public static TrialResult? Solve(Encounter battle, CancellationToken token = default, int attempt = 0, SearchMetrics? metrics = null,
        int milliseconds = 30000, Func<Placement[], bool>? tried = null, Placement[][]? continuation = null)
    {
        token.ThrowIfCancellationRequested();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        battle = battle with { Metrics = metrics, Buffers = new(battle.Rules.Cells) };
        var profile = SearchProfile.Read(battle);
        var trial = Find(battle, profile, token, attempt, metrics, milliseconds, tried, continuation, clock);
        if (metrics != null) metrics.PlanMs = clock.ElapsedMilliseconds;
        if (trial == null) return null;
        if (metrics != null) metrics.FirstWinMs ??= metrics.PlanMs;
        int expansions = metrics?.Expansions ?? 0;
        long until = Math.Min(milliseconds * 95L / 100, clock.ElapsedMilliseconds + Math.Min(200, milliseconds / 10));
        var result = Simplify(battle, profile, trial, tried, token, () => clock.ElapsedMilliseconds >= until);
        if (metrics != null) metrics.MovementExpansions = metrics.Expansions - expansions;
        return result;
    }

    private static TrialResult? Find(Encounter battle, SearchProfile profile, CancellationToken token, int attempt,
        SearchMetrics? metrics, int milliseconds, Func<Placement[], bool>? tried, Placement[][]? continuation,
        System.Diagnostics.Stopwatch clock)
    {
        // 已有胜局时给独立复测预留剩余预算的两成。硬时限由调用方取消任务。
        bool TimeToFinish() => clock.ElapsedMilliseconds >= milliseconds * 4L / 5;
        long Remaining() => milliseconds <= 0 ? int.MaxValue : Math.Max(0, milliseconds * 4L / 5 - clock.ElapsedMilliseconds);
        // 预览有偏差时，从新盘面重新验证剩余指令。重新搜索未必能枚举到原来的站位。
        if (continuation is { Length: > 0 } && battle.Pets.Length == 0 && ValidContinuation(battle, continuation) &&
            tried?.Invoke(continuation[0]) != true &&
            !TimeToFinish() && Replay(battle, BattleSequence.Initial(battle), continuation, null, out _) == continuation.Length)
        {
            const int samples = 512;
            bool Reliable(Placement[][] orders) => Repeat(battle, orders, samples, 6000, token, out _, samples, TimeToFinish) == samples;
            if (Reliable(continuation))
            {
                var known = new Solution(continuation, 0, 0);
                var better = Improve(battle, profile, known, false, token, attempt * 16, tried, clock, milliseconds, continuing: true);
                if (better != known && Reliable(better.Orders))
                    return new TrialResult(better, null, samples, samples);
                return new TrialResult(known, null, samples, samples) { Continued = true };
            }
        }
        var (_, lethal, dodge, enemyRandom, playerRandom) = profile;
        if (milliseconds > 0 && !dodge && !TimeToFinish() && FinishInPlace(battle, tried, token) is { } ready)
        {
            if (metrics != null) metrics.FirstWinMs ??= clock.ElapsedMilliseconds;
            if (!playerRandom && !enemyRandom ||
                Repeat(battle, ready.Orders, CheckSamples, 1000, token, out _, CheckSamples, TimeToFinish) == CheckSamples)
                return new TrialResult(ready, null, 0, 0);
        }

        Solution Compare(Solution plan, bool sampled) =>
            Improve(battle, profile, plan, sampled, token, attempt * 16, tried, clock, milliseconds);

        TrialResult? Evaluate(Solution? plan, bool explore)
        {
            if (plan != null && metrics != null) metrics.FirstWinMs ??= metrics.Clock.ElapsedMilliseconds;
            bool refine = explore && battle.Pets.Length == 0 && (playerRandom || enemyRandom) && !TimeToFinish();
            if (plan != null && (!enemyRandom && (!playerRandom || plan.Orders.Length == 1 ||
                Repeat(battle, plan.Orders, 16, 0, token, out _) == 16) || !dodge && plan.Orders.Length == 1 &&
                BattleSequence.Advance(battle, BattleSequence.Initial(battle), battle.FirstTurn, plan.First, false).Won))
            {
                var selected = Compare(plan, false);
                if (!refine || Repeat(battle, selected.Orders, CheckSamples, 1000, token, out _, CheckSamples) == CheckSamples)
                    return new TrialResult(selected, null, 0, 0);
                plan = selected;
            }
            if (plan == null && !(explore && (playerRandom || enemyRandom))) return null;
            return Sample(battle, plan, explore, token, attempt * 16, TimeToFinish, Remaining, tried, enemyRandom,
                candidate => Compare(candidate, true));
        }

        if (battle.Pets.Length == 1 && battle.Pets[0].Skill.SelfDestruct || battle.Friendly.Any(s => s.Basic == null))
        {
            if (battle.Pets.Length == 1 && battle.Friendly.All(s => s.Basic != null) && battle.Allies.Length >= 2)
            {
                // 召唤队先试同列集火或短程分散布阵。限制试探用时，未命中继续完整搜索。
                var compact = battle with { AllowDeaths = lethal && battle.AllowDeaths };
                long until = clock.ElapsedMilliseconds + Math.Min(3000, milliseconds / 4);
                bool StopProbe() => milliseconds > 0 && clock.ElapsedMilliseconds >= until;
                var early = !lethal && battle.Allies.Length >= 4 && battle.Pushes.Length == battle.Allies.Length
                    ? Search(compact, 400, false, attempt * 16, token, StopProbe, tried: tried, maxRounds: 3).FirstOrDefault()
                    : RoundSearch.Solve(compact, profile, false, lethal ? 6 : 3, token, tried: tried, stop: StopProbe, compact: true);
                if (early != null && metrics != null) metrics.FirstWinMs ??= clock.ElapsedMilliseconds;
                if (early != null && (!enemyRandom && !playerRandom ||
                    Repeat(battle, early.Orders, CheckSamples, 1000, token, out _, CheckSamples, TimeToFinish) == CheckSamples) &&
                    Evaluate(early, false) is { } win) return win;
            }
            var plan = FormationSearch.Solve(battle, token, quickFirst: true, tried: tried, stopImproving: TimeToFinish);
            // 没有其他可行开局时仍允许重试随机分支。
            if (plan == null && tried != null) plan = FormationSearch.Solve(battle, token, quickFirst: true, stopImproving: TimeToFinish);
            return Evaluate(plan, false);
        }
        if (attempt == 0 && battle.FirstTurn == 1 && !battle.Incoming && battle.Pets.Length == 0 &&
            battle.Allies.Length <= 3 && battle.Allies.All(a => a.Hp > 0) && battle.Prepared == null &&
            battle.Opposing.All(s => s.InitialAction > 0) && battle.Friendly.Sum(s => s.Cost) > battle.BlueSp &&
            FormationSearch.SolveShort(battle with { AllowPushCollision = false }, token, 5000, tried) is { } setup &&
            Evaluate(setup, false) is { } verified) return verified;
        // 大队伍的即死战会枚举全部出手顺序和技能组合。先试一批布阵，给后续随机搜索留出时间。
        bool probe = lethal && battle.Allies.Count(u => u.Hp > 0) >= 4;
        Solution? Probe(int width, int index) =>
            Search(battle, width, false, attempt * 16 + index, token, tried: tried, remaining: Remaining).FirstOrDefault();
        var direct = probe ? Probe(1200, 0) : null;
        long deadline = clock.ElapsedMilliseconds + Math.Min(lethal ? 1500 : 800, milliseconds / 4);
        bool interrupted = false;
        bool EndOpening()
        {
            if (milliseconds <= 0 || clock.ElapsedMilliseconds < deadline) return false;
            interrupted = true;
            return true;
        }
        direct ??= RoundSearch.Solve(battle with { AllowDeaths = lethal && battle.AllowDeaths },
            profile, true, token: token, quickOnly: !lethal, tried: tried, stop: EndOpening);
        bool exhausted = lethal && direct == null && !interrupted;
        if (direct == null && !probe) direct = Probe(1200, 0);
        if (direct == null && !enemyRandom) direct = Probe(2400, 1);
        var result = Evaluate(direct, true);
        if (result != null || exhausted && attempt == 0) return result;
        var final = RoundSearch.Solve(battle, profile, false, token: token, tried: tried);
        if (final == null && tried != null) final = RoundSearch.Solve(battle, profile, false, token: token);
        return Evaluate(final, false);
    }

    private static TrialResult? Sample(Encounter battle, Solution? direct, bool explore, CancellationToken token, int offset,
        Func<bool> finish, Func<long> remaining, Func<Placement[], bool>? tried, bool enemyRandom, Func<Solution, Solution> compare)
    {
        Solution? best = null;
        int most = 0;
        // 先复测已有路线。排序和最终报告使用不同样本，不能将一次偶然获胜直接作为预览。
        IEnumerable<Solution> Candidates()
        {
            if (direct != null) yield return direct;
            if (!explore) yield break;
            // 先用多组窄搜索比较路线。低胜率或仍无解时再扩大每轮候选量。
            for (int batch = 0; batch < 8; batch++)
            {
                if (best != null && finish()) yield break;
                int width = enemyRandom ? batch switch { 0 => 1600, 1 => 2400, _ => 4000 }
                    : batch < 5 ? 400 * (batch + 2) : 4000;
                foreach (var candidate in Search(battle, width, true, offset + batch + (enemyRandom ? 1 : 2), token,
                    () => best != null && finish(), tried: tried, remaining: remaining).Take(12))
                    yield return candidate;
            }
        }
        foreach (var candidate in Candidates())
        {
            if (battle.Metrics != null) battle.Metrics.FirstWinMs ??= battle.Metrics.Clock.ElapsedMilliseconds;
            int wins = Repeat(battle, candidate.Orders, RankingSamples, 0, token, out _, most + 1);
            if (wins <= most) continue;
            best = candidate;
            most = wins;
            if (finish() || most == RankingSamples || !enemyRandom && most * 3 >= RankingSamples * 2) break;
        }
        if (best == null) return null;
        // 不改变存活要求。局部替换动作或调换站位后，从最初盘面逐轮检查费用、冷却与选敌。
        if (explore && most < RankingSamples && !finish() && battle.Pets.Length == 0)
        {
            for (int step = best.Orders.Length - 1; step >= 0 && most < RankingSamples && !finish(); step--)
            {
                const int screening = 12;
                int baseline = Repeat(battle, best.Orders, screening, 0, token, out _);
                foreach (var moves in Variants(best.Orders[step], battle.Rules))
                {
                    if (finish() || most == RankingSamples) break;
                    if (step == 0 && tried?.Invoke(moves) == true) continue;
                    var orders = (Placement[][])best.Orders.Clone();
                    orders[step] = moves;
                    // 大量局部变体不影响结果，只在同一小批随机事件中有改善时才完整复测。
                    int early = Repeat(battle, orders, screening, 0, token, out _, baseline + 1);
                    if (early <= baseline) continue;
                    int wins = Repeat(battle, orders, RankingSamples, 0, token, out _, most + 1);
                    if (wins <= most) continue;
                    baseline = early;
                    best = best with { Orders = orders };
                    most = wins;
                }
            }
        }
        var selected = best;
        if (explore && !finish() && battle.Pets.Length == 0)
            selected = Restart(battle, selected, token, offset, finish, tried);
        selected = compare(selected);
        // 看板样本独立于初筛和两条路线的成对复测。
        const int reportSeed = 2000;
        int successes = Repeat(battle, selected.Orders, CheckSamples, reportSeed, token, out var preview);
        if (successes == 0 && !ReferenceEquals(selected, best))
        {
            selected = best;
            successes = Repeat(battle, selected.Orders, CheckSamples, reportSeed, token, out preview);
        }
        if (successes == 0) return null;
        // 看板样本可能全部提前获胜。额外寻找需要收尾的胜局，保留可重放的最长路线。
        if (preview.Length < selected.Orders.Length)
        {
            Repeat(battle, selected.Orders, 512, 6000, token, out var extra);
            if (extra.Length > preview.Length) preview = extra;
        }
        int? seed = preview.Seed;
        int length = preview.Length;
        if (length < selected.Orders.Length)
        {
            int steady = Replay(battle, BattleSequence.Initial(battle), selected.Orders, null, out _);
            if (steady > length) (length, seed) = (steady, null);
        }
        if (length < selected.Orders.Length) selected = selected with { Orders = selected.Orders[..length] };
        return new TrialResult(selected, seed, successes, CheckSamples);
    }

    private static IEnumerable<Placement[]> Variants(Placement[] moves, Rules rules)
    {
        for (int i = 0; i < moves.Length; i++)
        {
            var move = moves[i];
            foreach (var variant in new[] { new Placement(move.Actor, move.Cell, true),
                new Placement(move.Actor, move.Cell, Normal: true), new Placement(move.Actor, move.Cell) })
            {
                if (variant == move) continue;
                var changed = moves.ToArray();
                changed[i] = variant;
                yield return changed;
            }
            for (int cell = 0; cell < rules.Cells; cell++)
            {
                if (moves.Any(m => m.Cell == cell)) continue;
                var shifted = moves.ToArray();
                shifted[i] = move with { Cell = cell };
                yield return shifted;
            }
            for (int j = 0; j < i; j++)
            {
                var reordered = moves.ToArray();
                (reordered[i], reordered[j]) = (reordered[j], reordered[i]);
                yield return reordered;
                var changed = moves.ToArray();
                changed[i] = move with { Cell = moves[j].Cell };
                changed[j] = moves[j] with { Cell = move.Cell };
                yield return changed;
            }
        }
    }

    private static IEnumerable<Solution> Search(Encounter battle, int budget, bool sampleCritical, int seed, CancellationToken token,
        Func<bool>? stop = null, Strategy? strategy = null, Func<Placement[], bool>? tried = null, int rotation = 0,
        Node? prefix = null, int? maxRounds = null, Func<long>? remaining = null)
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
        // 按初始阵容的索引分桶，跨回合存活与技能历史分别比较，局部编号不参与位移。
        var initial = BattleSequence.Initial(battle);
        var slots = initial.Units.Select((u, i) => (u.Id, i)).ToDictionary(x => x.Id, x => x.i);
        (ulong, ulong, int) Bucket(Board board)
        {
            ulong livingMask = 0, used = 0;
            foreach (var u in board.Units)
            {
                if (u.Hp == 0) continue;
                if (slots.TryGetValue(u.Id, out int slot)) livingMask |= 1UL << slot;
                else livingMask |= 1UL << (battle.PetFor(u.Id, board) == null ? 62 : 63);
            }
            foreach (var s in battle.Friendly)
                used = used * 257 + (uint)board.SkillTurns.GetValueOrDefault((s.Actor, s.Costume));
            return (livingMask, used, board.BlueSp / 5);
        }
        var frontier = new List<Node> { prefix ?? new(initial, [], 0) };
        int openings = 0, followups = 0;
        int horizon = maxRounds ?? (prefix == null ? SearchRounds : RepairRounds);
        for (int round = prefix?.Path.Length ?? 0; round < horizon && frontier.Count > 0; round++)
        {
            long start = remaining?.Invoke() ?? 0;
            int turn = battle.FirstTurn + round * 2;
            var candidates = new Dictionary<((ulong Living, ulong Used, int Sp), Approach), Node>();
            foreach (var node in frontier)
            {
                var board = node.State;
                var team = battle.Team(board);
                if (rotation > 0 && team.Length > 1)
                {
                    Array.Sort(team, (a, b) => a.Id.CompareTo(b.Id));
                    int pivot = rotation % team.Length;
                    team = [.. team.Skip(pivot), .. team.Take(pivot)];
                }
                var cells = Enumerable.Range(0, battle.Rules.Cells).Except(SearchProfile.Blocked(battle, board)).ToArray();
                if (cells.Length < team.Length) continue;
                var choices = team.Select(u => new ActionChoices(battle, board, u.Id, turn)).ToArray();
                var indices = Enumerable.Range(0, team.Length).ToArray();
                // 同一盘面的小队会反复抽到相同行动。随机结算必须逐次消耗随机数，不能合并。
                var seen = !sampleCritical && team.Length <= 3
                    ? new HashSet<(Placement, Placement, Placement)>() : null;
                for (int attempt = 0; attempt < budget / frontier.Count; attempt++)
                {
                    token.ThrowIfCancellationRequested();
                    if (stop != null && stop()) yield break;
                    int sp = board.BlueSp;
                    var order = new Placement[team.Length];
                    for (int i = 0; i < team.Length; i++)
                    {
                        int j = random.Next(i, cells.Length);
                        (cells[i], cells[j]) = (cells[j], cells[i]);
                        j = random.Next(i, indices.Length);
                        (indices[i], indices[j]) = (indices[j], indices[i]);
                        int k = indices[i];
                        var choice = choices[k];
                        int level = choice.PickLevel(sp, random);
                        bool cast = level >= 0 && random.Next(100) < (choice.Skill.Damage == null ? 40 : 75);
                        if (cast) sp -= choice.Cost(level);
                        order[i] = new Placement(team[k].Id, cells[i], cast, cast ? level : 0, !cast && random.Next(100) < 80);
                    }
                    if (round == 0 && tried?.Invoke(order) == true) continue;
                    if (seen != null && !seen.Add((order[0], order.Length > 1 ? order[1] : default,
                        order.Length > 2 ? order[2] : default))) continue;
                    if (round == 0) openings++;
                    else followups++;
                    Turn result;
                    try { result = BattleSequence.Advance(battle, board, turn, order, false, critical: sampleCritical ? random : null); }
                    catch (CollisionException) { continue; }
                    bool direct = result.Won;
                    if (!direct)
                    {
                        if (!sampleCritical && maxRounds.HasValue && round + 1 == horizon &&
                            !RoundSearch.CanFinishOnResponse(battle, result.Final)) continue;
                        result = BattleSequence.Advance(battle, result.Final, turn + 1, null, false, critical: sampleCritical ? random : null);
                    }
                    var after = result.Final;
                    int survivors = 0;
                    foreach (var u in after.Units) if (u.Hp > 0 && allies.Contains(u.Id)) survivors++;
                    if (survivors == 0 || !battle.AllowDeaths && survivors < living) continue;
                    if (result.Won)
                    {
                        if (direct && !sampleCritical && round == 0 && !OpeningSearch.StableVictory(battle, order)) continue;
                        yield return new Solution([.. node.Path, order], openings, followups);
                        if (round > 0) break;
                        continue;
                    }
                    if (round + 1 == horizon) continue;
                    // 估计下一轮真正能出手的队员和敌方威胁，保留控场、等待冷却与蓄 SP 的路线。
                    double score = Math.Min(after.BlueSp, 10) * basic / 3;
                    foreach (var u in after.Units)
                    {
                        if (u.Hp <= 0 || u.OnDestroyed != null || battle.PetFor(u.Id, after) != null) continue;
                        if (allies.Contains(u.Id))
                        {
                            var skill = battle.SkillFor(u.Id, after);
                            bool ready = BattleSequence.Available(after, skill, turn + 2) &&
                                BattleSequence.Cost(battle, after, skill, 0) <= after.BlueSp;
                            score += u.Hp * 0.4 + basic * 1.5 + power[u.Id] * (ready ? 0.8 : 0.55);
                        }
                        else
                        {
                            double threat = u.Spawned ? Math.Max(u.Physical, u.Magic) : power[u.Id];
                            bool silenced = false;
                            foreach (var b in after.Buffs)
                                if (b.Target == u.Id && b.Silence) { silenced = true; break; }
                            // 有更短的轮数上限时，优先压低敌方总血量。
                            double hp = u.Spawned ? 0 : u.Hp * (maxRounds.HasValue ? 5.0 : 1.0);
                            score -= hp + threat * (silenced ? 0.15 : 0.45);
                        }
                    }
                    var opening = round == 0 && strategy != null ? strategy.Classify(order) : node.Opening;
                    if (strategy != null) score += strategy.Value(after);
                    var key = (Bucket(after), opening);
                    if (!candidates.TryGetValue(key, out var other) || score > other.Score)
                        candidates[key] = new Node(after, [.. node.Path, order], score, opening);
                }
            }
            // 控制同一开局占用的名额，避免偶然的高伤害主导后续复测。
            var ranked = candidates.Values.GroupBy(n => n.Path[0]).SelectMany(g => g.OrderByDescending(n => n.Score).Take(4))
                .OrderByDescending(n => n.Score);
            int width = 32;
            if (remaining != null && round + 1 < horizon)
            {
                long left = remaining();
                long perRound = left / (horizon - round - 1);
                long elapsed = start - left;
                // 按刚完成的一层估计后续吞吐量。同步减少候选和每层试探量，保留深入搜索的机会。
                if (elapsed > perRound && elapsed > 0)
                {
                    budget = Math.Max(64, (int)(budget * perRound / elapsed));
                    width = Math.Min(width, budget / 8);
                }
            }
            frontier = strategy == null ? ranked.Take(width).ToList() : Diverse(ranked);
        }
    }

    // 每次均从原盘面按同一套行动重放。暴击引起的减员、选敌或 SP 变化可能使后续行动失效。
    public static int Validate(Encounter battle, Solution solution, int samples, CancellationToken token = default) =>
        Validate(battle, solution, samples, out _, token);

    internal static int Validate(Encounter battle, Solution solution, int samples, out int winningRounds,
        CancellationToken token = default)
    {
        int wins = Repeat(battle, solution.Orders, samples, 75577, token, out var summary);
        winningRounds = summary.Rounds;
        return wins;
    }

    private static int Repeat(Encounter battle, Placement[][] orders, int count, int start, CancellationToken token,
        out TrialSummary preview, int minimumWins = 1, Func<bool>? stop = null)
    {
        preview = default;
        int wins = 0;
        var initial = BattleSequence.Initial(battle);
        var seeds = new Random(start);
        for (int i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            if (stop?.Invoke() == true) return 0;
            if (wins + count - i < minimumWins) break;
            int seed = seeds.Next();
            int length = Replay(battle, initial, orders, new Random(seed), out var board);
            if (length == 0) { preview.Failure ??= seed; continue; }
            wins++;
            preview.Record(battle, board, seed, length);
        }
        return wins;
    }

    private static int Replay(Encounter battle, Board initial, Placement[][] orders, Random? random, out Board board) =>
        Replay(battle, initial, orders, random, out board, out _);

    private static int Replay(Encounter battle, Board initial, Placement[][] orders, Random? random, out Board board,
        out int actions, bool directFinish = false)
    {
        board = initial;
        actions = 0;
        for (int step = 0; step < orders.Length; step++)
        {
            var result = ReplayRound(battle, board, step, orders[step], random, out int count, directFinish && step + 1 == orders.Length);
            if (result == null) break;
            actions += count;
            board = result.Final;
            if (result.Won) return step + 1;
        }
        return 0;
    }

    private static Turn? ReplayRound(Encounter battle, Board board, int step, Placement[] order, Random? random,
        out int actions, bool direct = false)
    {
        actions = 0;
        int turn = battle.FirstTurn + step * 2;
        int living = 0, sp = board.BlueSp;
        foreach (var unit in board.Units)
        {
            if (!battle.IsAlly(unit.Id) && battle.PetFor(unit.Id, board) == null) continue;
            if (unit.Hp == 0)
            {
                foreach (var m in order) if (m.Cell == unit.Cell) return null;
                continue;
            }
            living++;
            int index = 0;
            while (index < order.Length && order[index].Actor != unit.Id) index++;
            if (index == order.Length) return null;
            if (!order[index].Cast) continue;
            var skill = battle.SkillFor(unit.Id, board);
            if (!BattleSequence.Available(board, skill, turn)) return null;
            sp -= BattleSequence.Cost(battle, board, skill, order[index].Burst);
        }
        if (living != order.Length || sp < 0) return null;
        foreach (var zone in board.DeathCells)
            foreach (var m in order) if (m.Cell == zone.Cell) return null;
        Turn result;
        try { result = BattleSequence.Advance(battle, board, turn, order, false, critical: random); }
        catch (CollisionException) { return null; }
        actions = result.ActionCount;
        if (!result.Won && !direct) result = BattleSequence.Advance(battle, result.Final, turn + 1, null, false, critical: random);
        return battle.ViolatesCasualtyLimit(result.Final) ? null : result;
    }
}
