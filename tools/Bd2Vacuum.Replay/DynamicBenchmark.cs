using Bd2Vacuum.Battle;

namespace Bd2Vacuum.Replay;

// 固定输入首轮预约。后续每轮先抽取实际预约，再比较预览，求解和出手共用已观测的预约。
internal static class DynamicBenchmark
{
    internal sealed class Result
    {
        public int samples, wins, rounds, checks, matches, replannedRuns, replans, continued, noSolutions, rollbacks, restarts;
    }

    private sealed record Decision(Encounter Battle, Placement[] Order);

    internal static Result Run(Encounter initial, TrialResult? first, int count, int group = 0)
    {
        var result = new Result { samples = count };
        var seeds = new Random(75577);
        for (int i = 0; i < count; i++)
        {
            int before = result.replans;
            if (Play(initial, first, new Random(seeds.Next()), result, group)) result.wins++;
            if (result.replans != before) result.replannedRuns++;
        }
        return result;
    }

    private static bool Play(Encounter current, TrialResult? trial, Random random, Result result, int group)
    {
        var previous = new Stack<Encounter>();
        var submitted = new List<Decision>();
        int retries = 0;
        while (true)
        {
            if (trial == null)
            {
                if (retries >= 5) return false;
                if (previous.Count > 0)
                {
                    current = previous.Pop();
                    result.rollbacks++;
                }
                else
                {
                    if (group != 0 || current.FirstTurn != 1 || !BattleSequence.OpeningReservations(current).Any(r => r is { RandomUse: true }))
                        return false;
                    result.restarts++;
                    var restart = Observe(current, random);
                    if (restart.Opposing.Select(s => s.InitialAction).SequenceEqual(current.Opposing.Select(s => s.InitialAction)))
                        return false;
                    current = restart;
                }
                retries++;
                trial = Replan();
                continue;
            }

            Placement[][]? remaining = null;
            var basis = current;
            var preview = BattleSequence.Initial(basis);
            var predicted = trial.CriticalSeed is int seed ? new Random(seed) : null;
            for (int i = 0; ; i++)
            {
                int turn = current.FirstTurn;
                var order = trial.Plan.Orders[i];
                var forecast = BattleSequence.Advance(basis, preview, turn, order, predicted);
                if (i > 0)
                {
                    result.checks++;
                    if (NeedsBinding(basis, preview) || !Matches(current, preview, forecast.RedReservations!))
                    {
                        remaining = trial.Plan.Orders[i..];
                        break;
                    }
                    result.matches++;
                }
                previous.Push(current);
                submitted.Add(new(current, order));
                result.rounds++;
                var actual = BattleSequence.Advance(current, BattleSequence.Initial(current), turn, order, random);
                if (!actual.Won) actual = BattleSequence.Advance(current, actual.Final, turn + 1, null, random);
                if (current.ViolatesCasualtyLimit(actual.Final)) return false;
                if (actual.Won) return true;
                if (!actual.Final.Units.Any(u => u.Hp > 0 && current.IsAlly(u.Id))) return false;
                current = Next(current, actual.Final, random) with
                {
                    Formation = FormationTrials.AfterTurn(current, actual.Final, order)
                };
                if (i + 1 == trial.Plan.Orders.Length) break;
                preview = BattleSequence.Advance(basis, forecast.Final, turn + 1, null, predicted).Final;
                preview = BattleSequence.Prepare(basis, preview, turn + 2);
            }
            trial = Replan(remaining);
        }

        TrialResult? Replan(Placement[][]? continuation = null)
        {
            var history = submitted.Where(d => retries > 0 && d.Battle.FirstTurn == current.FirstTurn &&
                Matches(current, BattleSequence.Initial(d.Battle), d.Battle.Opposing.ToDictionary(s => s.Actor, s => s.InitialAction ?? 0)))
                .ToArray();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var next = FormationTrials.Solve(current, timeout.Token, retries,
                tried: history.Length == 0 ? null : order => history.Any(d => d.Order.SequenceEqual(order)), continuation: continuation);
            if (next?.Continued == true) result.continued++;
            else result.replans++;
            if (next == null) result.noSolutions++;
            return next;
        }
    }

    // 新退场且仍有持续效果的来源只有模拟编号。实机下次读盘才能取得战斗编号，重算后可复用。
    internal static bool NeedsBinding(Encounter basis, Board preview)
    {
        var initial = BattleSequence.Initial(basis);
        if (preview.Retired.Any(source => source.BattleId == 0 &&
            !initial.Retired.Any(known => known.Unit.Id == source.Unit.Id))) return true;
        // 预览中新增的召唤物只能按唯一角色号绑定，同号并存时须重新读取实例编号。
        bool Present(Summon pet) => preview.Units.Any(u => u.Id == pet.Skill.Actor && u.Hp > 0);
        return preview.Summons.Any(p => Present(p) && !initial.Summons.Any(known => known.Skill.Actor == p.Skill.Actor) &&
            preview.Summons.Any(other => other.Character == p.Character && other.Skill.Actor != p.Skill.Actor && Present(other)));
    }

    private static Encounter Observe(Encounter battle, Random random) => battle with
    {
        Opposing = BattleSequence.OpeningReservations(battle, random)
            .Select((r, i) => battle.Opposing[i] with { InitialAction = r?.Costume ?? 0 }).ToArray()
    };

    internal static Encounter Next(Encounter battle, Board board, Random random)
    {
        int turn = battle.FirstTurn + 2;
        board = BattleSequence.Prepare(battle, board, turn);
        battle = BattleSequence.WithSpawns(battle, board);
        // 保留基础属性，避免把已生效的属性增益再次叠到基础面板。
        Fighter Update(Fighter unit)
        {
            var live = board.Units.Single(u => u.Id == unit.Id);
            return unit with { Hp = live.Hp, Cell = live.Cell, ActiveCostume = live.ActiveCostume };
        }
        // Board 保留入场历史以分配编号，准备盘面只列出仍在场的实例。基础面板不能从已叠加增益的单位复制。
        var present = board.Summons.Where(p => board.Units.Any(u => u.Id == p.Skill.Actor && u.Hp > 0)).ToArray();
        Fighter Pet(Summon pet) => Update(battle.InitialPets.FirstOrDefault(u => u.Id == pet.Skill.Actor) ??
            pet.CreateUnit(battle.Allies.Single(a => a.Id == pet.Owner), -1));
        return Observe(battle with
        {
            FirstTurn = turn, Prepared = board with { Spawns = [] }, BlueSp = board.BlueSp, RedSp = board.RedSp, Formation = [],
            Allies = battle.Allies.Select(Update).ToArray(),
            Enemies = battle.Enemies.Where(e => e.OnDestroyed == null || board.Units.Any(u => u.Id == e.Id))
                .Select(Update).ToArray(),
            InitialSkillTurns = board.SkillTurns, InitialReductions = board.CooldownReductions,
            InitialSummons = present, InitialPets = present.Select(Pet).ToArray()
        }, random);
    }

    private static bool Matches(Encounter battle, Board expected, IReadOnlyDictionary<int, int> actions)
    {
        var board = BattleSequence.Initial(battle);
        if (board.BlueSp != expected.BlueSp || board.RedSp != expected.RedSp ||
            board.Units.Count(u => u.Hp > 0) != expected.Units.Count(u => u.Hp > 0)) return false;
        foreach (var u in board.Units.Where(u => u.Hp > 0))
        {
            var p = expected.Units.FirstOrDefault(v => v.Id == u.Id);
            if (p == null || p.Hp != u.Hp || p.ActiveCostume != u.ActiveCostume) return false;
            if (battle.IsAlly(u.Id) || battle.PetFor(u.Id, board) != null) continue;
            if (u.Cell != p.Cell) return false;
        }
        foreach (var skill in battle.Opposing)
            if (board.Units.Any(u => u.Id == skill.Actor && u.Hp > 0) &&
                (!actions.TryGetValue(skill.Actor, out int action) || action != (skill.InitialAction ?? 0))) return false;
        TurnEvidence Evidence(Board b) => TurnEvidence.From(b, battle, id => battle.PetFor(id, b)?.Character ?? id, id => id);
        return Evidence(expected).Matches(Evidence(board));
    }
}
