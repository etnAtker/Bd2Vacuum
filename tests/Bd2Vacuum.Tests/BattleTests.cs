using Bd2Vacuum.Battle;
using Newtonsoft.Json.Linq;

internal static class BattleTests
{
    public static void Run(Action<string, Action> check)
    {
        check("教材九关配置不含我方解法，覆盖搜索保留 SP 缺口和合法格号", () =>
        {
            int[][] expected = [[6, 5], [7, 2], [2, 4, 5], [5, 6], [4, 4, 4], [5], [5, 1], [1, 4], [4, 4, 4]];
            for (int stage = 1; stage <= expected.Length; stage++)
            {
                var scenario = Load(stage);
                Assert((int)scenario.Data["stage"]! == stage && (int)scenario.Data["group"]! == 11);
                var blue = scenario.Data["blue"]!;
                Assert(blue["units"]!.Select(u => (int)u["id"]!).SequenceEqual(
                    blue["units"]!.Select(u => (int)u["id"]!).Order()));
                Assert(blue["order"] == null && blue["units"]!.All(u => u["action"] == null &&
                    u["cell"] == null && u["burst"] == null && u["rules"]!["bursts"] is JArray));
                Assert((double)scenario.Data["rules"]!["maxDefense"]! == 0.9);
                foreach (var unit in blue["units"]!.Concat(scenario.Data["red"]!["units"]!))
                    Assert(unit["rules"]!["effects"]!.All(e => e["groups"] is JArray &&
                        e["BuffCountType"] != null && e["OverLapCount"] != null && e["OverLapMax"] != null));
                var results = scenario.Coverage().ToArray();
                Assert(results.Select(r => r.Result.Targets.Length).SequenceEqual(expected[stage - 1]));
                if (stage == 6) Assert(results.Single().Missing == 3);
                foreach (var (_, _, _, result) in results)
                {
                    Assert(result.Order.All(m => m.Cell >= 0 && m.Cell < scenario.Rules.Cells));
                    Assert(result.Order.Select(m => m.Cell).Distinct().Count() == result.Order.Length);
                    Assert(result.Targets.Distinct().Count() == result.Targets.Length);
                    Assert(result.Targets.All(t => scenario.Fighters(false).Any(u => u.Id == t)));
                }
            }
        });
        check("教材首关完整普攻配置保留首轮击退蓄 SP 路线，搜索和重放隔离", () =>
        {
            var data = Load(1).Data;
            foreach (var u in data["blue"]!["units"]!.Concat(data["red"]!["units"]!)) u["rules"]!["range"] = 0;
            var battle = new BattleScenario(data).Encounter();
            var metrics = new SearchMetrics();
            var solution = FormationTrials.Solve(battle, metrics: metrics) ?? throw new Exception("完整盘面未找到胜局");
            Assert(solution.Plan.Orders.Length == 2 && metrics.Expansions > 0 && metrics.FirstWinMs.HasValue);
            Assert(FormationTrials.Validate(battle, solution.Plan, 16) == 16);
            Assert(BattleSequence.VerifyVictory(battle, solution.Plan.Orders).BlueSp == 0);
        });
        check("教材首关从敌我配置独立求解，复现嘲讽、三段条件伤害和胜利", () =>
        {
            var battle = Load(1).Encounter();
            var solution = FormationSearch.Solve(battle) ?? throw new Exception("没有找到首关解法");
            var first = BattleSequence.Open(battle, solution.First);
            var middle = BattleSequence.EnemyTurn(battle, first.Final);
            var end = BattleSequence.Finish(battle, middle.Final, solution.Second);
            Assert(first.Final.BlueSp == 11 && first.Final.RedSp == 9 && first.Hits.Length == 3);
            Assert(middle.Steps.Length == 6 && middle.Final.Units.All(u => u.Chain == 0));
            Assert(middle.Final.Units.Single(u => u.Id == 1) is { Physical: 3150, Defense: 0.9, Cell: 7 });
            Assert(end.Won && end.Final.BlueSp == 0 && end.Hits.Length == 38);
            Assert(end.Steps[1].Targets.SequenceEqual([1, 0, 6, 4, 5, 0]));
            Assert(end.Steps[2].Targets.SequenceEqual([1, 6, 0, 5, 2, 4, 0, 0, 3]));
            Assert(end.Hits.Where(h => h.Target == 1).Select(h => h.Value)
                .SequenceEqual([61L, 67, 146, 79, 85, 183, 97, 103, 27685]));
            Assert(end.Hits.TakeLast(5).All(h => h.Value == 15381 && h.After == 0));
            Assert(battle.Allies.All(u => u.Cell == -1) && battle.Enemies.All(u => u.Hp == u.MaxHp));
        });
        check("教材第 2 关按受击次数破除减伤，爆发追加段数并叠加持续伤害", () =>
        {
            var battle = Load(2).Encounter();
            var solution = FormationSearch.Solve(battle) ?? throw new Exception("没有找到第 2 关解法");
            var first = BattleSequence.Open(battle, solution.First);
            var middle = BattleSequence.EnemyTurn(battle, first.Final);
            var end = BattleSequence.Finish(battle, middle.Final, solution.Second);
            Assert(first.Final.BlueSp == 12 && first.Final.SkillTurns[(8, 304020)] == -13);
            Assert(middle.Final.Units.Single(u => u.Id == 9) is { Hp: 788, Chain: 12 });
            Assert(middle.Hits.Count(h => h.Dot) == 11 && middle.Hits.Count(h => h.Value == 58) == 3);
            Assert(solution.Second.Select(p => p.Burst).SequenceEqual([1, 2]));
            var plan = JObject.FromObject(Load(2).Plan(solution))["turns"]!;
            Assert((int)plan[0]![0]!["costume"]! == -1 && (int)plan[0]![1]!["costume"]! == 304020);
            Assert(plan[1]!.Select(m => (int)m["burst"]!).SequenceEqual([1, 2]));
            Assert(end.Steps[0].Board.Buffs.All(b => b.Effect.Id != 500300301));
            Assert(end.Steps[1].Board.Buffs.Count(b => b.Stacks == 2 && b.Effect.Rate == 3.1) == 7);
            Assert(end.Hits.Count(h => h.Dot && h.Value == 3853 && h.After == 0) == 3);
            Assert(end.Won && end.Final.BlueSp == 0 && end.Final.Units.Single(u => u.Id == 9).Hp == 524);
            Assert(first.Hits.Length + middle.Hits.Length + end.Hits.Length == 80);
            var weaker = solution.Second.Select(p => p with { Burst = 0 }).ToArray();
            Assert(!BattleSequence.Finish(battle, middle.Final, weaker).Won);
            Assert(FormationSearch.Solve(battle with { BlueSp = battle.BlueSp - 1 }) == null);
        });
        check("教材第 4 关复活保留连锁并清除旧易伤，敌方缩减冷却后可再次施法", () =>
        {
            var battle = Load(4).Encounter();
            var solution = FormationSearch.Solve(battle) ?? throw new Exception("没有找到第 4 关解法");
            var first = BattleSequence.Open(battle, solution.First);
            var middle = BattleSequence.EnemyTurn(battle, first.Final);
            var end = BattleSequence.Finish(battle, middle.Final, solution.Second);
            Assert(middle.Hits.Last() is { Before: 219, Value: 4320, After: 0 });
            Assert(middle.Final.Units.Single(u => u.Id == 8) is { Hp: 2572, Chain: 6 });
            Assert(middle.Final.Buffs.Select(b => b.Effect.Id).SequenceEqual([367800406, 718200302]));
            Assert(first.Final.SkillTurns[(8, 367840)] == 1 && middle.Final.SkillTurns[(8, 367840)] == -5);
            Assert(middle.Steps.Take(3).Select(s => s.Board.SkillTurns[(8, 367840)]).SequenceEqual([-1, -3, -5]));
            Assert(end.Final.Units.Single(u => u.Id == 7).Physical == 1196);
            Assert(end.Hits.TakeLast(6).All(h => h.After == 0 && h.Value is 9471 or 11840));
            Assert(end.Won && end.Final.BlueSp == 0 && end.Final.RedSp == 6);
            Assert(first.Hits.Length + middle.Hits.Length + end.Hits.Length == 112);
            var slow = battle with { Opposing = battle.Opposing.Select(s => s with { TargetCooldownChange = 0 }).ToArray() };
            Assert(FormationSearch.Solve(slow) == null);
        });
        check("教材第 9 关重新布阵并击退两次，零爆发覆盖全队，敌方按顺序预约备用服装", () =>
        {
            var scenario = Load(9);
            var battle = scenario.Encounter();
            var solution = FormationSearch.Solve(battle) ?? throw new Exception("没有找到第 9 关解法");
            var first = BattleSequence.Open(battle, solution.First);
            var middle = BattleSequence.EnemyTurn(battle, first.Final);
            var end = BattleSequence.Finish(battle, middle.Final, solution.Second);
            Assert(first.Final.BlueSp == 6 && first.Final.RedSp == 10);
            Assert(middle.Hits.Length == 13 && middle.Hits[0].Value == 704);
            Assert(solution.Second.Select(p => p.Cast).SequenceEqual([false, false, true]));
            Assert(solution.Second.All(p => p.Burst == 0) && end.Steps[2].Targets.Count(id => id > 0) == 5);
            Assert(end.Steps.Select(s => s.Board.BlueSp).SequenceEqual([3, 4, 4]));
            Assert(end.RedActions[1] == 718631 && end.RedActions.Values.Count(id => id != 0) == 1);
            Assert(end.Final.RedSp == 9 && end.Won && end.Hits.Length == 40);
            var units = scenario.Data["blue"]!["units"]!;
            int id = (int)units[0]!["id"]!;
            units[0]!["id"] = (int)units[1]!["id"]!;
            units[1]!["id"] = id;
            Assert(JToken.DeepEquals(scenario.Export(), Load(9).Data) && (int)units[1]!["id"]! == id);
        });
        check("教材第 9 关命中后按效果组计数，持续伤害加成只作用于回合末", () =>
        {
            var battle = Load(9).Encounter();
            var first = BattleSequence.Open(battle, [new(7, 10), new(6, 0), new(8, 1)]);
            var middle = BattleSequence.EnemyTurn(battle, first.Final);
            Placement[] last = [new(7, 10), new(6, 0), new(8, 2, true, 3)];
            var end = BattleSequence.Finish(battle, middle.Final, last);
            Assert(end.Won && end.Final.BlueSp == 2 && end.Hits.Length == 12);
            Assert(end.Final.Buffs.Single(b => b.Effect.Id == 368000207) is { Stacks: 5, Effect.Rate: 0.05, TotalRate: 0.25 });
            Assert(end.Hits.Skip(2).Take(5).Select(h => h.Value).SequenceEqual([3564L, 3564, 3564, 3920, 3920]));
            Assert(end.Hits.Where(h => h.Dot).Select(h => h.Value).SequenceEqual([4083L, 4083, 4454, 4083, 4454]));
            last[2] = last[2] with { Burst = 2 };
            Assert(!BattleSequence.Finish(battle, middle.Final, last).Won);
        });
        check("教材第 3 关从开局独立搜索，跨回合保留连锁强化、SP 与冷却", () =>
        {
            var scenario = Load(3);
            var battle = scenario.Encounter();
            var solution = FormationSearch.Solve(battle) ?? throw new Exception("没有找到第 3 关解法");
            var orders = solution.Orders;
            var plan = JObject.FromObject(scenario.Plan(solution))["turns"]!;
            Assert(orders.Length == 4 && plan.Count() == orders.Length);
            Assert(plan.SelectMany(turn => turn).Any(m => (int)m["costume"]! == 0));
            var board = BattleSequence.Initial(battle);
            for (int turn = 1; turn <= orders.Length * 2 - 1; turn++)
            {
                var next = BattleSequence.Advance(battle, board, turn, turn % 2 == 1 ? orders[turn / 2] : null);
                Assert(next.Won == (turn == orders.Length * 2 - 1));
                board = next.Final;
                if (turn == 1)
                {
                    Assert(board.BlueSp == 15 && board.RedSp == 0);
                    Assert(board.Units.Single(u => u.Id == 1) is { Hp: 3179, MagicDefense: 0 });
                    Assert(board.Buffs.Any(b => b.Effect.Id == 360400302 && b.Elapsed == 1));
                }
                if (turn == 4)
                {
                    Assert(next.Hits.All(h => h.Effect == 0) && board.RedSp == 2);
                    Assert(board.Units.Single(u => u.Id == 1).MagicDefense == 0.2);
                }
                if (turn == 6) Assert(board.Buffs.All(b => b.Effect.Id != 360400302));
            }
        });
        check("教材第 3 关敌方使用备用服装后，两套技能分别冷却", () =>
        {
            var battle = Load(3).Encounter();
            var first = BattleSequence.Open(battle,
                [new(6, 1), new(8, 2, Normal: true), new(9, 4, true), new(7, 5, true)]);
            Assert(first.Final.RedSp == 1);
            var second = BattleSequence.EnemyTurn(battle, first.Final);
            var third = BattleSequence.Finish(battle, second.Final,
                [new(7, 0, Normal: true), new(8, 2, Normal: true), new(9, 3, Normal: true), new(6, 6, true)]);
            Assert(third.RedActions[1] == 915931);
            var fourth = BattleSequence.Advance(battle, third.Final, 4, null);
            Assert(fourth.Hits.First().Value == 522 && fourth.Final.SkillTurns[(1, 915930)] == 2 &&
                fourth.Final.SkillTurns[(1, 915931)] == 4);
            var fifth = BattleSequence.Advance(battle, fourth.Final, 5,
                [new(8, 2, Normal: true), new(9, 0, Normal: true), new(6, 1, Normal: true), new(7, 3, Normal: true)]);
            Assert(fifth.RedActions[1] == 0 && fifth.RedActions[2] == 915730);
            var sixth = BattleSequence.Advance(battle, fifth.Final, 6, null);
            Assert(sixth.Final.Units.Single(u => u.Id == 7).Hp == 0);
        });
        check("教材第 5 关即死不产生伤害，阵亡角色占格，召唤物退场并结算目标方 SP", () =>
        {
            var battle = Load(5).Encounter();
            var first = BattleSequence.Open(battle, [new(6, 7), new(8, 10, true, 3), new(7, 4, true), new(5, 1, true)]);
            Assert(first.Final.BlueSp == 4 && first.Final.Units.Single(u => u.Id == 1) is { Hp: 9508, Cell: 7 });
            var second = BattleSequence.EnemyTurn(battle, first.Final);
            Assert(second.Hits.Length == 0 && second.Steps.Single().Targets.SequenceEqual([5, 0, 0]));
            Assert(second.Final.Units.Single(u => u.Id == 5) is { Hp: 0, Chain: 1, Cell: 1 });
            Placement[] next = [new(6, 11, true), new(8, 9, Normal: true), new(7, 0, true)];
            var third = BattleSequence.Finish(battle, second.Final, next);
            int pet = battle.Pet!.Skill.Actor;
            Assert(third.Final.BlueSp == 1 && third.Final.Units.Single(u => u.Id == pet).Cell == 2);
            var fourth = BattleSequence.Advance(battle, third.Final, 4, null);
            Assert(fourth.Hits.Length == 0 && fourth.Steps.Single().Targets.SequenceEqual([pet, 0, 0]));
            Assert(fourth.Final.BlueSp == 13 && fourth.Final.Units.All(u => u.Id != pet));
            Assert(fourth.Final.Units.Single(u => u.Id == 5) is { Hp: 0, Chain: 0, Cell: 1 });
            var fifth = BattleSequence.Advance(battle, fourth.Final, 5,
                [new(6, 0, Normal: true), new(8, 3, true, 3), new(7, 6, true)]);
            var sixth = BattleSequence.Advance(battle, fifth.Final, 6, null);
            Assert(sixth.Steps.Single().Targets.SequenceEqual([6, 5]) && sixth.Hits.Length == 0);
            Assert(sixth.Final.Units.Count(u => u.Id is 5 or 6 && u.Hp == 0 && u.Chain == 1) == 2);
            next[0] = next[0] with { Cell = 1 };
            try { BattleSequence.Finish(battle, second.Final, next); }
            catch (ArgumentException) { return; }
            throw new Exception("未识别占用阵亡角色格子的布阵");
        });
        check("自爆召唤队限量试探可重放的胜局，保留爆发与减员限制", () =>
        {
            foreach (int stage in new[] { 5, 6 })
            {
                var battle = Load(stage).Encounter();
                var metrics = new SearchMetrics();
                var trial = FormationTrials.Solve(battle, metrics: metrics)
                    ?? throw new Exception($"未找到第 {stage} 关的召唤路线");
                Assert(metrics.Expansions < 100000 && metrics.FirstWinMs.HasValue);
                Assert(trial.Plan.Orders.Length <= (stage == 5 ? 5 : 3));
                BattleSequence.VerifyVictory(battle, trial.Plan.Orders, trial.CriticalSeed);
            }
        });
        check("教材第 5 关从配置独立求解，减员后只安排存活角色行动", () =>
        {
            var scenario = Load(5);
            var battle = scenario.Encounter();
            var solution = FormationSearch.Solve(battle) ?? throw new Exception("没有找到第 5 关解法");
            BattleSequence.VerifyVictory(battle, solution.Orders);
            Assert(solution.Orders.Select(m => m.Length).SequenceEqual([4, 3, 3, 2, 1]));
            Assert(solution.Orders.SelectMany(m => m).Any(m => m.Burst == 3));
            var turns = JObject.FromObject(scenario.Plan(solution))["turns"]!;
            Assert((int)turns.Last!.Single()["character"]! == 36753);
        });
        check("教材第 6 关独立求解，召唤物入场后可参与布阵，先自爆再削减魔防", () =>
        {
            var scenario = Load(6);
            var battle = scenario.Encounter();
            var pet = battle.Pet ?? throw new Exception("缺少召唤物配置");
            var solution = FormationSearch.Solve(battle) ?? throw new Exception("没有找到第 6 关解法");
            var plan = JObject.FromObject(scenario.Plan(solution))["turns"]!;
            Assert(solution.Orders.Length == 3 && plan[0]!.Count() == 2);
            var moves = plan.SelectMany(turn => turn).Where(m => (bool?)m["pet"] == true).ToArray();
            Assert(moves.Length == 2 && moves.All(m => (int)m["character"]! == pet.Character));
            Assert((int)moves[0]["costume"]! == -1 && (int)moves[1]["costume"]! == pet.Skill.Costume);
            var board = BattleSequence.Initial(battle);
            int id = pet.Skill.Actor;
            Assert(board.Units.All(u => u.Id != id));
            for (int turn = 1; turn <= 5; turn++)
            {
                var next = BattleSequence.Advance(battle, board, turn, turn % 2 == 1 ? solution.Orders[turn / 2] : null);
                Assert(next.Won == (turn == 5));
                board = next.Final;
                if (turn == 1)
                {
                    var owner = battle.Allies.Single(u => u.Id == pet.Owner);
                    var summon = board.Units.Single(u => u.Id == id);
                    Assert(summon.Hp == owner.MaxHp && summon.Magic == owner.Magic && board.BlueSp == 3);
                    Assert(next.Steps.All(s => s.Actor != id));
                }
                if (turn == 3) Assert(board.BlueSp == 6 && next.Steps.Any(s => s.Actor == id));
                if (turn != 5) continue;
                var explosion = next.Steps.Single(s => s.Actor == id);
                Assert(explosion.Board.Units.All(u => u.Id != id) && explosion.Board.Buffs.All(b => b.Target != id));
                Assert(explosion.Board.Units.Single(u => u.Id == 1).MagicDefense == 0);
                Assert(next.Hits.Any(h => h.Actor == id && h.Effect == 0 && h.Value == 1013));
                Assert(!board.SkillTurns.Keys.Any(k => k.Actor == id) && board.BlueSp == 1);
            }
        });
        check("教材第 6 关召唤物落在首个空格，承伤后保留减防状态，静态配置缺失时拒绝推演", () =>
        {
            var scenario = Load(6);
            var battle = scenario.Encounter();
            int id = battle.Pet!.Skill.Actor;
            var first = BattleSequence.Open(battle, [new(8, 9, true), new(7, 6)]);
            Assert(first.Steps[0].Board.Units.Single(u => u.Id == id).Cell == 0);
            var second = BattleSequence.EnemyTurn(battle, first.Final);
            Assert(second.Final.Units.Single(u => u.Id == id) is { Hp: 554, Defense: 0 });
            Assert(second.Final.Buffs.Single(b => b.Target == id) is { Elapsed: 1, Effect.Stat: 5 });
            var occupied = BattleSequence.Open(battle, [new(8, 0, true), new(7, 1, Normal: true)]);
            Assert(occupied.Final.Units.Single(u => u.Id == id).Cell == 2);
            var effect = scenario.Data["blue"]!["units"]![1]!["rules"]!["effects"]![0]!;
            effect["summon"]!.Parent!.Remove();
            try { scenario.Encounter(); }
            catch (NotSupportedException) { return; }
            throw new Exception("未识别召唤物配置缺失");
        });
        check("教材第 8 关集火改变主目标，护盾逐击抵扣，回合末复活清除剩余持续伤害并附加嘲讽", () =>
        {
            var battle = Load(8).Encounter();
            var first = BattleSequence.Open(battle, [new(8, 1, true), new(10, 0, true, 1), new(9, 5, true)]);
            Assert(first.Final.BlueSp == 2 && first.Steps[1].Targets.SequenceEqual([7, 5, 4, 3]));
            Assert(first.Hits.Select(h => h.Value).SequenceEqual([73L, 161, 176, 191, 205, 220, 30800, 1732, 1732, 1732]));
            Assert(first.Final.Buffs.Single(b => b.Effect.Id == 366900202).Shield == 1375);
            var second = BattleSequence.EnemyTurn(battle, first.Final);
            Assert(second.Steps.All(s => s.Targets[0] == 9));
            Assert(second.Steps[0].Board.Buffs.Single(b => b.Effect.Id == 366900202).Shield == 505);
            Assert(second.Hits[4] is { Value: 369, Before: 4473, After: 4266 });
            Assert(second.Hits[6] is { Effect: 500400310, Value: 3648, After: 222 });
            Assert(second.Hits.Single(h => h.Dot) is { Actor: 1, Value: 561, After: 0 });
            Assert(second.Final.Units.Single(u => u.Id == 9) is { Hp: 4473, Chain: 7 });
            Assert(second.Final.Buffs.Single() is { Target: 9, Effect.Id: 366900206, Elapsed: 0 });
            var third = BattleSequence.Finish(battle, second.Final, [new(8, 1), new(10, 0, Normal: true), new(9, 5, Normal: true)]);
            Assert(third.Final.BlueSp == 5 && third.Final.Units.Single(u => u.Id == 6).Cell == 4);
            var fourth = BattleSequence.Advance(battle, third.Final, 4, null);
            Assert(fourth.Hits.All(h => h.Target == 9) && fourth.Final.Buffs.Length == 0);
            var end = BattleSequence.Advance(battle, fourth.Final, 5,
                [new(8, 1, true), new(10, 0, true, 1), new(9, 5, Normal: true)]);
            Assert(end.Won && end.Steps.Length == 2 && end.Final.BlueSp == 0);
        });
        check("教材第 8 关从开局独立搜索，分配爆发并刷新集火和易伤", () =>
        {
            var scenario = Load(8);
            var battle = scenario.Encounter();
            var solution = FormationSearch.Solve(battle) ?? throw new Exception("没有找到第 8 关解法");
            Assert(solution.Orders.Length == 3);
            var board = BattleSequence.Initial(battle);
            for (int turn = 1; turn <= 5; turn++)
            {
                var next = BattleSequence.Advance(battle, board, turn, turn % 2 == 1 ? solution.Orders[turn / 2] : null);
                Assert(next.Won == (turn == 5));
                board = next.Final;
                if (turn == 1) Assert(board.BlueSp == 6 && board.Units.Single(u => u.Id == 6).Cell == 4);
                if (turn == 2) Assert(next.Hits.Count(h => h.Dot) == 2 && board.Units.Single(u => u.Id == 8).Hp == 733);
                if (turn == 4) Assert(board.Units.Single(u => u.Id == 8).Hp == 141 && board.BlueSp == 4);
                if (turn != 5) continue;
                Assert(next.Steps[0].Board.Buffs.Where(b => b.Target == 6).Select(b => b.Effect.Id)
                    .SequenceEqual([361400902, 361400903]));
                Assert(next.Hits.Count(h => h.Actor == 8) == 8 && next.Hits.Any(h => h.Value == 26334));
            }
        });
        check("教材第 7 关费用修正从下回合生效，过期后按剩余修正预扣 SP 和计算伤害", () =>
        {
            var battle = Load(7).Encounter();
            var first = BattleSequence.Open(battle, [new(8, 0, true), new(7, 9, true), new(9, 7, true)]);
            Assert(first.Final.BlueSp == 3 && first.Hits.TakeLast(3).Select(h => h.Value).SequenceEqual([22425L, 7008, 7008]));
            var second = BattleSequence.EnemyTurn(battle, first.Final);
            Assert(second.Final.Units.Single(u => u.Id == 7).Hp == 75);
            Assert(second.Final.Buffs.Where(b => b.Target == 7).Sum(b => b.SpChange) == 4);
            var third = BattleSequence.Finish(battle, second.Final, [new(8, 2), new(7, 9, Normal: true), new(9, 8)]);
            Assert(third.Final.BlueSp == 6 && third.Final.Units.Single(u => u.Id == 2).Cell == 8);
            var fourth = BattleSequence.Advance(battle, third.Final, 4, null);
            Assert(fourth.Final.Units.Single(u => u.Id == 9).Hp == 4473);
            var fifth = BattleSequence.Advance(battle, fourth.Final, 5,
                [new(8, 2, true), new(7, 9, Normal: true), new(9, 8, Normal: true)]);
            Assert(fifth.Final.BlueSp == 8 && fifth.Final.Buffs.Where(b => b.Target == 7).Sum(b => b.SpChange) == 2);
            var sixth = BattleSequence.Advance(battle, fifth.Final, 6, null);
            Assert(sixth.Final.Units.Single(u => u.Id == 9).Hp == 85);
            Placement[] order = [new(8, 2, Normal: true), new(7, 9, true), new(9, 8, Normal: true)];
            var end = BattleSequence.Advance(battle, sixth.Final, 7, order);
            Assert(end.Won && end.Final.BlueSp == 3 && end.Hits.Select(h => h.Value).SequenceEqual([594L, 9622, 9622, 21169]));
            try { BattleSequence.Advance(battle, sixth.Final with { BlueSp = 5 }, 7, order); }
            catch (NotSupportedException e) when (e.Message.Contains("SP 不足")) { return; }
            throw new Exception("错误使用同回合的普攻收益支付技能");
        });
        check("教材第 7 关从开局独立搜索，保留 SP 并在最后一轮击退、范围攻击和爆发收尾", () =>
        {
            var battle = Load(7).Encounter();
            var solution = FormationSearch.Solve(battle) ?? throw new Exception("没有找到第 7 关解法");
            Assert(solution.Orders.Length == 4);
            var board = BattleSequence.Initial(battle);
            int[] sp = [7, 7, 9, 9, 10, 10, 4];
            for (int turn = 1; turn <= 7; turn++)
            {
                var next = BattleSequence.Advance(battle, board, turn, turn % 2 == 1 ? solution.Orders[turn / 2] : null);
                Assert(next.Won == (turn == 7) && next.Final.BlueSp == sp[turn - 1]);
                board = next.Final;
                if (turn == 6)
                {
                    Assert(board.Units.Single(u => u.Id == 7).Hp == 75);
                    Assert(board.Units.Single(u => u.Id == 9).Hp == 1259);
                }
                if (turn != 7) continue;
                Assert(next.Hits.Select(h => h.Value).SequenceEqual([1L, 9622, 10584, 87, 191, 205, 220, 235, 249, 264, 279]));
                Assert(next.Hits[^1] is { Target: 1, Before: 89, After: 0 });
            }
        });
        check("双人队无需指定开局技能，组号和关卡号不影响布阵，胜利后拒绝额外指令", () =>
        {
            var scenario = Load(8);
            var data = scenario.Data;
            data["blue"]!["units"]![1]!.Remove();
            var targets = (JArray)data["red"]!["units"]!;
            while (targets.Count > 1) targets.Last!.Remove();
            var battle = scenario.Encounter();
            var solution = FormationSearch.Solve(battle) ?? throw new Exception("双人队应能直接击败单体敌人");
            Assert(solution.Orders.Length == 1);
            BattleSequence.VerifyVictory(battle, solution.Orders);
            data["group"] = 90;
            data["stage"] = 91;
            var other = FormationSearch.Solve(scenario.Encounter());
            Assert(other != null && other.Orders.Length == 1 && solution.First.SequenceEqual(other.First));
            try { BattleSequence.VerifyVictory(battle, [solution.First, solution.First]); }
            catch (InvalidOperationException e) when (e.Message.Contains("胜利后")) { return; }
            throw new Exception("未识别胜利后多余的指令");
        });
        check("短程搜索识别首轮击退胜利，重放拒绝不能获胜的方案", () =>
        {
            var original = Load(1).Encounter();
            var battle = original with
            {
                Enemies = [original.Enemies[0] with { Hp = 1 }],
                Opposing = [original.Opposing[0]]
            };
            var solution = FormationSearch.Solve(battle) ?? throw new Exception("未识别首轮胜利");
            Assert(solution.Orders.Length == 1 && solution.Finishes == 0);
            BattleSequence.VerifyVictory(battle, solution.Orders);
            try { BattleSequence.VerifyVictory(battle with { Enemies = [original.Enemies[0]] }, solution.Orders); }
            catch (InvalidOperationException e) when (e.Message.Contains("未获胜")) { return; }
            throw new Exception("未拒绝伤害不足的方案");
        });
        check("持续伤害在敌方响应时获胜，方案只需要一轮我方指令", () =>
        {
            var source = Load(2).Encounter();
            var battle = source with { Enemies = [source.Enemies[0]], Opposing = [source.Opposing[0]] };
            Placement[] order = [new(9, 0), new(8, 1, true)];
            var opening = BattleSequence.Open(battle, order);
            Assert(!opening.Won && opening.Hits.Last().Dot);
            long damage = opening.Hits.Sum(h => h.Value);
            battle = battle with { Enemies = [source.Enemies[0] with { Hp = damage + 1 }] };
            var first = BattleSequence.Open(battle, order);
            Assert(!first.Won && BattleSequence.EnemyTurn(battle, first.Final).Won);
            BattleSequence.VerifyVictory(battle, [order]);
        });
        check("教材首关伤害不足时不返回攻略", () =>
        {
            var battle = Load(1).Encounter();
            var weak = battle with { Allies = battle.Allies.Select(u => u with { Magic = 1 }).ToArray() };
            Assert(FormationSearch.Solve(weak) == null);
        });
        var rules = new Rules(3, 12, 20, 1, 0.1, 50000);
        Fighter Unit(int id, int cell) => new(id, cell, 12036, 12036, 0, 0, 385, 99, 0.15, 0.2, 0.5, 0.25);
        var push = new Move(8, false, false, new Effect(1, 3, 0), Direction: 4, Distance: 1, SpGain: 1);
        var start = new Opening(rules, [Unit(8, 1), Unit(9, 4)], [Unit(1, 1), Unit(2, 7)], 11, 8, [push]);
        check("击退后按新位置跳过首个敌人，空格保留，持续伤害使用行动后的连锁", () =>
        {
            var skill = new Move(9, true, false, new Effect(2, 3, 4), Range: 32, Radius: 2,
                Dot: new Effect(3, 3, 1.8, 5), CooldownChange: -2, Costume: 90);
            var input = start with { Moves = [push, skill] };
            var result = Simulator.Resolve(input);
            Assert(result.Steps[1].Targets.SequenceEqual([2, 0, 0, 0, 0, 0, 1, 0]));
            Assert(result.Hits.Select(h => h.Value).SequenceEqual([1L, 1309, 1439, 706, 647]));
            Assert(result.SkillTurns[9] == (90, -3) && result.Final.BlueSp == 12 && result.Final.RedSp == 8);
            Assert(input.Enemies[0].Cell == 1 && result.Steps[0].Board.Units.Single(u => u.Id == 1).Hp == 12035);
            Assert(result.Final.Units.Single(u => u.Id == 1) is { Hp: 9890, Cell: 4, Chain: 2 });
            Assert(result.Final.Buffs.All(b => b.Elapsed == 1) && Simulator.Resolve(input).Hits.SequenceEqual(result.Hits));
        });
        check("最大生命值倍率逐段截断，连锁按目标独立增加", () =>
        {
            var skill = new Move(9, false, true, new Effect(2, 1, 0.16), Range: 13, Radius: 2,
                Repeats: 8, Revival: new Effect(3, 0, 0.5, 4), Costume: 90);
            var result = Simulator.Resolve(start with
            {
                Allies = [Unit(9, 4) with { Hp = 5000, MaxHp = 5145 }],
                Enemies = [Unit(1, 4) with { Chain = 1 }, Unit(2, 3)], Moves = [skill]
            });
            Assert(result.Steps.Single().Targets.SequenceEqual([1, 0, 0, 2, 0, 0, 0]));
            Assert(result.Hits.Length == 16 && result.Hits.Take(4).Select(h => h.Value).SequenceEqual([723L, 658, 789, 723]));
            Assert(result.Final.Buffs.Single() is { Target: 9, Elapsed: 1 });
        });
        check("本列无敌人时优先右列，横向击退不跨行，SP 有上限", () =>
        {
            var result = Simulator.Resolve(start with
            {
                BlueSp = 20, Enemies = [Unit(1, 0), Unit(2, 2)], Moves = [push with { Direction = 1, Skip = true }]
            });
            Assert(result.Hits.Single().Target == 2 && result.Final.BlueSp == 20);
            Assert(result.Final.Units.Single(u => u.Id == 2).Cell == 2);
        });
        check("击退碰撞、致死和未知攻击范围明确拒绝推演", () =>
        {
            Reject(start with { Enemies = [Unit(1, 1), Unit(2, 4)] });
            Reject(start with { Enemies = [Unit(1, 1) with { Hp = 1 }] });
            Reject(start with { Moves = [push with { Direction = 0, Range = 99 }] });
        });
    }

    private static BattleScenario Load(int stage)
    {
        using var file = typeof(BattleTests).Assembly.GetManifestResourceStream($"Battle.11.{stage}.json");
        using var reader = new StreamReader(file ?? throw new Exception($"缺少第 {stage} 关配置"));
        return new BattleScenario(JObject.Parse(reader.ReadToEnd()));
    }

    private static void Reject(Opening input)
    {
        try { Simulator.Resolve(input); }
        catch (NotSupportedException) { return; }
        throw new Exception("未识别不支持的规则");
    }

    private static void Assert(bool success)
    {
        if (!success) throw new Exception("战斗推演不符");
    }
}
