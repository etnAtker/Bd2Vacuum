using Bd2Vacuum;
using Bd2Vacuum.Battle;
using Bd2Vacuum.Replay;
using Newtonsoft.Json.Linq;

internal static partial class FieldTests
{
    private static void ContinuationTests(Action<string, Action> check)
    {
        static Fighter Unit(int id, int cell, long hp, int power) =>
            new(id, cell, hp, hp, 0, 0, power, power, 0, 0, 0, 0);
        static Skill Cast(int id)
        {
            var basic = new Skill(id, 0, 0, false, false, 0, 1, 1, new Effect(100, 3, 1), [], [], [], 0, 0, 0, []);
            return basic with { Costume = id + 1000, Basic = basic };
        }
        static Modifier Mod(int id, ModifierKind kind, int stat, double rate, int duration, int count = 0) =>
            new(new Effect(id, stat, rate, duration), kind, 0, [], count, 0, 0, null);
        var rules = new Rules(3, 12, 20, 1, 0, 100000);
        var duel = new Encounter(rules, 0.9, [Unit(1, 0, 400, 100)], [Unit(2, 0, 500, 70)],
            0, 0, [], [Cast(1)], [Cast(2)]);

        check("首个技能清场时取消后手击退，保留已选击退并避开已提交的开局", () =>
        {
            Placement[] order = [new(1, 0, true), new(3, 3)];
            var battle = duel with
            {
                Allies = [Unit(1, 0, 400, 100), Unit(3, 3, 400, 100)],
                Friendly = [Cast(1), Cast(3)],
                Enemies = [Unit(2, 0, 50, 10)],
                Pushes = [new(3, false, false, new(2, 3, 0.05), 4, 1, 1)]
            };
            var result = FormationTrials.Solve(battle, continuation: [order])!;
            Assert(result.Plan.First[1].Normal && !order[1].Normal);
            Assert(BattleSequence.Open(battle, result.Plan.First).Steps.Length == 1);
            var ready = battle with { Formation = result.Plan.First };
            Assert(FormationTrials.Solve(ready, continuation: [order])!.Plan.First[1].Normal);
            Assert(FormationTrials.Solve(battle with { Formation = order }, continuation: [order])!.Continued);
            Assert(FormationTrials.Solve(ready, tried: p => p[1].Normal, continuation: [order])!.Continued);
        });
        check("单个敌人时普攻可提前收尾，混合队列中保留能省去补刀的击退", () =>
        {
            Placement[] order = [new(1, 0), new(3, 3)];
            var battle = duel with
            {
                Allies = [Unit(1, 0, 400, 100), Unit(3, 3, 400, 100)],
                Friendly = [Cast(1), Cast(3)],
                Enemies = [Unit(2, 0, 90, 10)],
                Pushes = [new(1, false, false, new(2, 3, 0.05), 4, 1, 1),
                    new(3, false, false, new(2, 3, 1), 4, 1, 1)]
            };
            var result = FormationTrials.Solve(battle, continuation: [order])!;
            Assert(result.Plan.First.All(m => m.Normal));
            Assert(BattleSequence.Open(battle, order).Steps.Length == 2);
            Assert(BattleSequence.Open(battle, result.Plan.First).Steps.Length == 1);
            var strongPush = battle with
            {
                Pushes = [battle.Pushes[0] with { Damage = new(2, 3, 2) }, battle.Pushes[1]],
                Enemies = [Unit(2, 0, 150, 10)]
            };
            var mixed = FormationTrials.Solve(strongPush, continuation: [order])!.Plan.First;
            Assert(mixed[0] == order[0] && mixed[1].Normal);
            Assert(BattleSequence.Open(strongPush, mixed).Steps.Length == 1);
            Assert(BattleSequence.Open(strongPush, result.Plan.First) is { Won: true, Steps.Length: 2 });
        });

        check("单敌的次数闪避可用普攻消耗，但不能影响下一轮施法所需的 SP", () =>
        {
            var dodge = Mod(900, ModifierKind.Dodge, 0, 1, 1) with { SubType = 1 };
            var active = new Buff(dodge.Effect, 2, 2, 0) { Definition = dodge };
            var skill = Cast(1) with { Cost = 1, Basic = Cast(1).Basic! with { SpGain = 1 } };
            var battle = duel with
            {
                FirstTurn = 3, Friendly = [skill], Enemies = [Unit(2, 0, 90, 10)],
                Pushes = [new(1, false, false, new(2, 3, 0.05), 4, 1, 1)]
            };
            battle = battle with { Prepared = BattleSequence.Initial(battle) with { Buffs = [active] } };
            Placement[][] orders = [[new(1, 0)], [new(1, 0, true)]];
            var result = FormationTrials.Solve(battle, continuation: orders)!;
            Assert(result.Plan.First[0].Normal && result.Plan.Second[0].Cast);
            BattleSequence.VerifyVictory(battle, result.Plan.Orders);
            var needsPush = battle with { Friendly = [skill with { Basic = Cast(1).Basic }] };
            Assert(FormationTrials.Solve(needsPush, continuation: orders)!.Continued);
        });
        check("等效收尾保留前一轮站位和施法，禁用格与重试约束仍然生效", () =>
        {
            var battle = duel with
            {
                Enemies = [Unit(2, 0, 180, 10)],
                Pushes = [new(1, false, false, new(2, 3, 0.05), 4, 1, 1)]
            };
            Placement[][] orders = [[new(1, 10, Normal: true)], [new(1, 0, true)]];
            var result = FormationTrials.Solve(battle, continuation: orders)!;
            Assert(result.Plan.Second.Single() is { Cell: 10, Cast: true } && orders[1][0].Cell == 0);
            Assert(FormationTrials.Operations(battle, result) == (1, 0, 0));
            BattleSequence.VerifyVictory(battle, result.Plan.Orders, result.CriticalSeed);
            var ready = battle with { Formation = [new(1, 10)], Enemies = [Unit(2, 0, 75, 10)] };
            var retry = FormationTrials.Solve(ready, tried: moves => moves[0].Cell == 10)!;
            Assert(retry.Plan.First[0].Cell != 10);
            var blocked = ready with { Rules = rules with { DeathCells = [new(10, 1)] } };
            Assert(FormationTrials.Solve(blocked)!.Plan.First[0].Cell != 10);
        });
        check("连续沿用阵型时一起取消普攻轮的换位和调序，后续技能仍由原角色施放", () =>
        {
            var battle = duel with
            {
                Allies = [Unit(1, 0, 400, 100), Unit(3, 3, 400, 100)],
                Friendly = [Cast(1), Cast(3)],
                Pushes = [new(1, false, false, new(2, 3, 0.05), 4, 1, 1),
                    new(3, false, false, new(2, 3, 0.05), 4, 1, 1)],
                Enemies = [Unit(2, 0, 750, 10)]
            };
            Placement[][] orders =
            [
                [new(1, 0, true), new(3, 3, true)],
                [new(3, 6, Normal: true), new(1, 9, Normal: true)],
                [new(3, 6, true), new(1, 9, Normal: true)],
                [new(3, 6, Normal: true), new(1, 9, true)]
            ];
            var result = FormationTrials.Solve(battle, continuation: orders)!;
            Assert(FormationTrials.Operations(battle, result) == (3, 0, 0));
            for (int i = 0; i < orders.Length; i++)
                Assert(result.Plan.Orders[i].SequenceEqual(orders[0].Select(m =>
                    orders[i].Single(p => p.Actor == m.Actor) with { Cell = m.Cell })));
            Assert(orders[1][0].Actor == 3 && orders[3][1].Cell == 9);
            BattleSequence.VerifyVictory(battle, result.Plan.Orders, result.CriticalSeed);

            // 防御不同后，全队不动会增加承伤。保留一次让位即可让高防队员承伤。
            var guarded = battle with { Allies = [battle.Allies[0], battle.Allies[1] with { Defense = 0.5 }] };
            var partial = FormationTrials.Solve(guarded, continuation: orders)!;
            Assert(FormationTrials.Operations(guarded, partial) == (3, 1, 0));
            long Health(Placement[][] plan) => BattleSequence.VerifyVictory(guarded, plan).Units.Sum(u => u.Hp);
            Assert(Health(partial.Plan.Orders) == Health(orders) && Health(orders) > Health(result.Plan.Orders));
        });
        check("站位交换只计一次，部分复位不重叠且保持角色预约", () =>
        {
            Placement[] current = [new(1, 7), new(2, 8), new(3, 9)];
            Placement[] goal = [new(2, 7, true, 2), new(1, 8, Normal: true), new(3, 4)];
            Assert(FormationTrials.Cost(current, goal) == (2, 1));
            var options = FormationTrials.LessInput(current, goal, rules).ToArray();
            Assert(FormationTrials.Cost(current, options[0]) == (0, 0));
            Assert(options.Any(o => FormationTrials.Cost(current, o) == (1, 0)));
            Assert(options.All(o => FormationSearch.ValidPositions(o, rules) && o.All(m =>
                goal.Contains(m with { Cell = goal.Single(p => p.Actor == m.Actor).Cell }))));
            Placement[] clustered = [new(2, 0), new(1, 3), new(3, 6, true)];
            Placement[] start = [new(1, 1), new(2, 3), new(3, 0)];
            Assert(FormationTrials.LessInput(start, clustered, rules).Any(o =>
                o.All(m => m.Cell % 3 == 0) && FormationTrials.Cost(start, o).Moves == 1));
        });

        check("续算重新核对角色、站位、SP、冷却和已提交操作，任何一项冲突都不能沿用", () =>
        {
            var ready = duel with
            {
                FirstTurn = 3, BlueSp = 1, Enemies = [Unit(2, 0, 50, 10)],
                Friendly = [Cast(1) with { Cost = 1, Cooldown = 5 }],
                Pushes = [new(1, false, false, new(2, 3, 0.05), 4, 1, 1)]
            };
            Placement[][] orders = [[new(1, 0, true)]];
            bool Continued(Encounter b, bool tried = false) =>
                FormationTrials.Solve(b, continuation: orders, tried: m => tried && m.SequenceEqual(orders[0]))?.Continued == true;
            Assert(Continued(ready) && !Continued(ready, true));
            Assert(!Continued(ready with { BlueSp = 0 }));
            Assert(!Continued(ready with { InitialSkillTurns = new Dictionary<(int, int), int> { [(1, 1001)] = 1 } }));
            Assert(!Continued(ready with { Rules = rules with { DeathCells = [new(0, 1)] } }));
            foreach (var invalid in new Placement[][]
            {
                [new(5, 0, true)], [new(1, 12, true)], [new(1, 0, true, 1)], [new(1, 0, true, -1)],
                [new(1, 0, true, Normal: true)], [new(1, 0, true), new(1, 1, true)]
            })
                Assert(FormationTrials.Solve(ready, continuation: [invalid]) is { Continued: false });
            Assert(!FormationSearch.ValidPositions([new(1, 0), new(2, 0)], rules));
        });
        check("已验证的剩余路线仍会尝试更短的可靠收尾", () =>
        {
            var battle = duel with
            {
                FirstTurn = 3, Enemies = [Unit(2, 0, 150, 1)],
                Friendly = [Cast(1) with { Damage = new Effect(503, 3, 2) }],
                Pushes = [new(1, false, false, new(2, 3, 0.05), 4, 1, 1)]
            };
            Placement[][] longer = [[new(1, 0, Normal: true)], [new(1, 0, true)]];
            Assert(BattleSequence.VerifyVictory(battle, longer).Units.Single(u => u.Id == 2).Hp == 0);
            var trial = FormationTrials.Solve(battle, continuation: longer);
            Assert(trial is { Continued: false, Plan.Orders.Length: 1, Wins: 512, Samples: 512 });
        });
        check("短程收尾遭反击减员，搜索、验算与复测都遵守减员设置", () =>
        {
            var counter = Mod(803201002, ModifierKind.Wounded, 3, 1, 4);
            var guard = Cast(3) with { Damage = null, Self = [counter], Reservations = [new(1003, 0, 0)], InitialAction = 1003 };
            Skill Attack(int id) => Cast(id) with { Cost = 1, Basic = Cast(id).Basic! with { Damage = new(2, 3, 0.1) } };
            Move Push(int id) => new(id, false, false, new(2, 3, 0.1), 4, 1, 1);
            var battle = new Encounter(rules, 0.9, [Unit(1, 0, 80, 100), Unit(2, 1, 80, 100)], [Unit(3, 0, 150, 100)],
                0, 0, [Push(1), Push(2)], [Attack(1), Attack(2)], [guard]);
            var plan = FormationSearch.SolveShort(battle, default)!;
            Assert(BattleSequence.VerifyVictory(battle, plan.Orders).Units.Count(u => u.Hp > 0) == 1);
            var strict = battle with { AllowDeaths = false };
            Assert(FormationTrials.Validate(strict, plan, 8) == 0 && FormationSearch.SolveShort(strict, default) == null);
            var other = FormationTrials.Solve(strict, continuation: plan.Orders);
            Assert(other?.Continued != true);
            Assert(other == null || FormationTrials.Validate(strict, other.Plan, 8) == 8);
            try { BattleSequence.VerifyVictory(strict, plan.Orders); }
            catch (InvalidOperationException e) when (e.Message.Contains("减员")) { return; }
            throw new Exception("最终验算接受了禁止减员的阵亡方案");
        });
        check("首轮回合末持续伤害击杀可缩短路线，重试保留未提交的站位", () =>
        {
            var dot = Mod(72, ModifierKind.Dot, 3, 1, 2);
            var attack = Cast(1) with { Cost = 1, Cooldown = 5, Hostile = [dot] };
            var battle = duel with
            {
                Rules = rules with { ChainRate = 0.1 }, BlueSp = 1, Friendly = [attack],
                Pushes = [new(1, false, false, new(2, 3, 0.05), 4, 1, 1)],
                Enemies = [Unit(2, 0, 150, 10)]
            };
            var turn = BattleSequence.Open(battle, [new(1, 0, true)]);
            Assert(turn.Won && turn.Hits.Last() is { Dot: true, Value: 110 });
            Assert(OpeningSearch.Solve(battle, default, false, false)?.Orders.Length == 1);
            Assert(FormationTrials.Solve(battle)?.Plan.Orders.Length == 1);
            var retry = FormationTrials.Solve(battle with { Enemies = [Unit(2, 0, 150, 500)] },
                attempt: 1, tried: moves => moves[0].Cell == 0);
            Assert(retry?.Plan.Orders.Length == 1 && retry.Plan.First[0].Cell != 0);
        });

        check("回合末持续伤害引爆物件的连锁命中属于最后一步，完整结算后判胜", () =>
        {
            var dot = Mod(72, ModifierKind.Dot, 3, 1, 2);
            var battle = duel with
            {
                Friendly = [Cast(1) with { Hostile = [dot] }],
                Enemies = [Unit(2, 1, 50, 10), Unit(3, 0, 150, 100) with { OnDestroyed = Cast(3) with { Range = 12 } }]
            };
            Placement[] order = [new(1, 0, true)];
            var turn = BattleSequence.Open(battle, order);
            Assert(turn.Won && turn.Hits[^2].Dot && turn.Hits[^1] is { Actor: 3, Action: 1, Dot: false });
            Assert(OpeningSearch.StableVictory(battle, order));
        });
        check("导出保留已确认无免疫的空值，缺采样的规则保持缺失", () =>
        {
            var data = Load();
            var units = data["board"]!["blue"]!["units"]!;
            units[0]!["rules"]!["immunity"] = null;
            ((JObject)units[1]!["rules"]!).Remove("immunity");
            var exported = BattleScenario.Extract(new JObject(), data, data).Export()["blue"]!["units"]!;
            JToken RulesFor(int index) => exported.Single(u => (int)u["character"]! == (int)units[index]!["character"]!)["rules"]!;
            Assert(RulesFor(0)["immunity"]?.Type == JTokenType.Null && RulesFor(1)["immunity"] == null);
        });
        check("闪避使预览失配时在新盘面复核剩余行动，全胜无需另搜或回退", () =>
        {
            var data = Load("Dodge");
            var battle = BattleScenario.Extract(new JObject(), data, data).ReadPreparation(1).Build();
            var trial = FormationTrials.Solve(battle)!;
            Assert(FormationTrials.Validate(battle, trial.Plan, 16) == 16);
            var result = DynamicBenchmark.Run(battle, trial, 2);
            Assert(result.checks > result.matches && result.continued == 2 && result.replans == 0);
            Assert(result.wins == 2 && result.noSolutions == 0 && result.rollbacks == 0);
            var failed = DynamicBenchmark.Run(duel, null, 1);
            Assert(failed.wins == 0 && failed.rounds == 0 && failed.replans == 0);
            var book = duel with { Opposing = [Cast(2) with { Reservations = [new(1002, 0, 0) { SkillUseRate = 0.5 }] }] };
            Assert(BattleSequence.OpeningReservations(book).Single() is { RandomUse: true });
            Assert(DynamicBenchmark.Run(book, null, 1, group: 11).restarts == 0);
        });

        check("服装免疫组 12 保留击退伤害、连锁和 SP，横推不移位，后推不碰撞", () =>
        {
            var target = Unit(2, 1, 5145, 70) with
            {
                Immunities = OpeningReader.Immunities(JObject.Parse("""
                    {"immunity":{"Id":12,"BuffClassType":["KnockBack","BuffParent"],
                        "BuffSubType":[0,4],"BuffGroupType":[1005,1003]}}
                    """))
            };
            var push = OpeningReader.Push(1, JObject.Parse("""
                {"targetType":0,"attackType":0,"rangeCount":1,"spGain":1,
                 "knockback":{"Id":2002,"ClassType":"KnockBack","SubType":2,"StatType":3,"BuffValue":0,
                    "BuffTurn":1,"MagicValue":0.25,"ConditionAddBuffId":0,"OwnerType":0,"groups":[101,200,300,1005]}}
                """));
            var battle = duel with
            {
                Enemies = [target, Unit(3, 4, 1012, 50)], Opposing = [Cast(2), Cast(3)], Pushes = [push]
            };
            var left = BattleSequence.Open(battle, [new(1, 1)]);
            Assert(left.Hits.Single() is { Target: 2, Value: 1 } && left.Final.BlueSp == 1);
            Assert(left.Final.Units.Single(u => u.Id == 2) is { Cell: 1, Hp: 5144, Chain: 1 });
            var back = push with { Direction = 4, Damage = push.Damage with { SubType = 4 } };
            var rear = BattleSequence.Open(battle with { Pushes = [back] }, [new(1, 1)]);
            Assert(rear.Hits.Single().Target == 2 && rear.Final.Units.Single(u => u.Id == 3).Hp == 1012);
            var opening = Simulator.Resolve(new Opening(rules, [duel.Allies[0] with { Cell = 1 }], battle.Enemies, 0, 0, [back]));
            Assert(opening.Hits.Single().Value == 1 && opening.Final.Units.Single(u => u.Id == 2).Cell == 1);
            var skill = Cast(1) with { Damage = back.Damage, Knockback = new Displacement(4, 1, 0.25) };
            Assert(BattleSequence.Open(battle with { Friendly = [skill] }, [new(1, 1, true)]).Hits.Length == 1);
            var other = back with { Damage = back.Damage with { Groups = [101] } };
            var normal = BattleSequence.Open(battle with { Pushes = [other] }, [new(1, 1)]);
            Assert(normal.Hits.Any(h => h.Collision && h.Target == 3 && h.After == 0));
        });
        check("固有免疫按当前服装、效果类型、子类型和组匹配，驱散零值须精确匹配", () =>
        {
            var target = duel.Enemies[0] with
            {
                Immunities = OpeningReader.Immunities(JObject.Parse("""
                    {"immunity":{"BuffClassType":["BuffParent"],"BuffSubType":[4],"BuffGroupType":[1003]},
                     "reservations":[{"costume":101,"alternate":{"basic":{"immunity":{
                        "BuffClassType":["BuffGroupCancel"],"BuffSubType":[0],"BuffGroupType":[0]}}}}]}
                    """))
            };
            var silence = new Effect(10, 0, 0, 4) { ClassType = "BuffParent", SubType = 4, Groups = [1003] };
            Assert(target.ImmuneTo(silence) && !target.ImmuneTo(silence with { SubType = 3 }));
            Assert(!target.ImmuneTo(silence with { CountType = 2 }) && !target.ImmuneTo(silence with { CountType = 3 }));
            target = target with { ActiveCostume = 101 };
            var dispel = new Effect(11, 0, 0) { ClassType = "BuffGroupCancel", Groups = [0] };
            Assert(!target.ImmuneTo(silence) && target.ImmuneTo(dispel));
            Assert(!target.ImmuneTo(dispel with { SubType = 1 }) && !target.ImmuneTo(dispel with { Groups = [101] }));
        });
        check("本回合阵亡单位保留范围目标格，施法者周围的增益只作用于范围内存活单位", () =>
        {
            var shield = Mod(31, ModifierKind.Barrier, 0, 0.2, 4) with { AroundOwner = true };
            var battle = duel with
            {
                Allies = [duel.Allies[0], Unit(4, 1, 400, 100)],
                Friendly = [Cast(1) with { Skip = true }, Cast(4) with { Range = 12 }],
                Enemies = [Unit(2, 1, 500, 70), Unit(3, 4, 1, 10), Unit(5, 7, 500, 70)],
                Opposing = [Cast(2) with { Damage = null, Range = 12, Team = [shield], InitialAction = 1002,
                    Reservations = [new Reservation(1002, 0, 1)] }, Cast(3), Cast(5)]
            };
            var start = BattleSequence.Open(battle, [new(1, 1, true), new(4, 4, true)]);
            Assert(start.Hits.First() is { Target: 3, After: 0 });
            Assert(start.Steps[1].Targets.SequenceEqual([2, 0, 0, 3, 0, 0]));
            var reply = BattleSequence.Advance(battle, start.Final, 2, null);
            Assert(reply.Steps[0].Targets.SequenceEqual([2, 0, 0, 3, 0, 0]));
            Assert(reply.Steps[0].Board.Buffs.Single().Target == 2);
        });

        check("可破坏物退场后的沉默保留来源，续算不恢复占格", () =>
        {
            var status = Mod(950400001, ModifierKind.Silence, 0, 0, 8);
            var explosion = Cast(3) with { Damage = null, Range = 12, Hostile = [status] };
            var battle = duel with
            {
                Enemies = [duel.Enemies[0] with { Cell = 1 }, Unit(3, 0, 1, 1) with { OnDestroyed = explosion }]
            };
            var after = BattleSequence.Open(battle, [new(1, 0, true)]).Final;
            Assert(after.Units.All(u => u.Id != 3) && after.Retired.Single().Unit.Id == 3);
            var resume = BattleSequence.Resume(battle with { FirstTurn = 3 }, after.Buffs, after with { Buffs = [] });
            Assert(BattleSequence.Initial(resume).Buffs.Single() is { Target: 2, Source: 3, Silence: true });
            Assert(DynamicBenchmark.NeedsBinding(battle, after) && !DynamicBenchmark.NeedsBinding(resume, after));
            var source = after.Retired.Single();
            var copy = source.Unit with { OnDestroyed = explosion with { Hostile = [status] } };
            var same = after with { Retired = [source with { Unit = copy }] };
            Assert(TurnEvidence.From(after, battle, id => id).Matches(TurnEvidence.From(same, battle, id => id)));
        });
        check("技能自身的无视闪避覆盖首段和纯状态，普通攻击仍受闪避影响", () =>
        {
            var dodge = Mod(900, ModifierKind.Dodge, 0, 1, 4);
            var mark = Mod(901, ModifierKind.DodgeIgnore, 0, 0, 4) with { SubType = 9 };
            var active = new Buff(dodge.Effect, 2, 2, 0) { Definition = dodge };
            var skill = Cast(1) with { Repeats = 3, Hostile = [mark] };
            var battle = duel with { Friendly = [skill], Prepared = BattleSequence.Initial(duel) with { Buffs = [active] } };
            var basic = BattleSequence.Open(battle, [new(1, 0, Normal: true)]);
            Assert(basic.Hits.Length == 0 && basic.Final.Buffs.Single().Dodges == 1);
            var cast = BattleSequence.Open(battle, [new(1, 0, true)]);
            Assert(cast.Hits.Length == 3 && cast.Final.Buffs.Any(b => b.Effect.Id == mark.Effect.Id));
            Assert(cast.Final.Buffs.Single(b => b.Effect.Id == dodge.Effect.Id).Dodges == 0);
            var teamMark = skill with { Hostile = [], Team = [mark] };
            Assert(BattleSequence.Open(battle with { Friendly = [teamMark] }, [new(1, 0, true)]).Hits.Length == 3);
            var status = BattleSequence.Open(battle with { Friendly = [skill with { Damage = null, StatusAttack = true }] },
                [new(1, 0, true)]);
            Assert(status.Final.Buffs.Any(b => b.Effect.Id == mark.Effect.Id));
        });
        check("首轮预约按顺序扣费，按频数合并开局且不改变准备快照", () =>
        {
            var chance = new Reservation(1002, 3, 1) { SkillUseRate = 0.5 };
            var mandatory = new Reservation(1003, 3, 1);
            var battle = duel with
            {
                RedSp = 3, Enemies = [duel.Enemies[0], Unit(3, 1, 100, 10)],
                Opposing = [Cast(2) with { Reservations = [chance], InitialAction = 0 },
                    Cast(3) with { Reservations = [mandatory], InitialAction = 1003 }]
            };
            var groups = CharacterPack.Openings(battle, 32).ToArray();
            Assert(groups.Length == 2 && groups.Sum(g => g.Weight) == 32);
            Assert(CharacterPack.Openings(battle, 1, 42).Single().Weight == 1);
            Assert(groups.All(g => g.Battle.Opposing.Count(s => s.InitialAction > 0) == 1));
            Assert(battle.Opposing[0].InitialAction == 0 && battle.Opposing[1].InitialAction == 1003);
            Assert(!BattleSequence.OpeningReservations(battle with { RedSp = 0 }).Any(a => a != null));
            var fixedFirst = battle with { Opposing = battle.Opposing.Reverse().ToArray() };
            Assert(CharacterPack.Openings(fixedFirst, 32).Single().Weight == 32);
            Assert(!BattleSequence.OpeningReservations(fixedFirst).Any(a => a?.RandomUse == true));
        });
        check("即死战先试探大型队伍的开局，过滤已提交的行动", () =>
        {
            int[] ids = [1, 3, 4, 5, 6];
            var battle = duel with
            {
                Allies = ids.Select((id, cell) => Unit(id, cell, 400, 100)).ToArray(),
                Friendly = ids.Select(Cast).ToArray(),
                Pushes = ids.Select(id => new Move(id, false, false, new Effect(215, 3, 0.1), 4, 1)).ToArray(),
                Opposing = [Cast(2) with { InstantDeath = true }],
                Enemies = [Unit(2, 0, 700, 1)]
            };
            var metrics = new SearchMetrics();
            var trial = FormationTrials.Solve(battle, metrics: metrics, tried: moves => moves[0].Actor == 1)!;
            Assert(trial.Plan.First[0].Actor != 1 && metrics.Expansions < 5000);
            BattleSequence.VerifyVictory(battle, trial.Plan.Orders, trial.CriticalSeed);
        });
        check("暴击不足时保留已验证的前缀，续搜第七轮后从头复测", () =>
        {
            var battle = duel with
            {
                Allies = [Unit(1, 0, 2000, 100) with { CritChance = 0.15, CritDamage = 0.1 }],
                Enemies = [Unit(2, 0, 605, 1)],
                Pushes = [new Move(1, false, false, new Effect(215, 3, 0.1), 4, 1)]
            };
            var trial = FormationTrials.Solve(battle, tried: moves => moves[0].Cell == 0)!;
            Assert(trial.Plan.First[0].Cell != 0 && trial.Plan.Orders.Length == 7);
            Assert(trial.Wins == 128 && FormationTrials.Validate(battle, trial.Plan, 256) == 256);
            BattleSequence.VerifyVictory(battle, trial.Plan.Orders, trial.CriticalSeed);
        });
        check("复用布阵和击退时按当前面板和技能实例区分同编号角色", () =>
        {
            var buffers = new TurnBuffers(rules.Cells);
            var actor = duel.Allies[0];
            var placed = buffers.Position(actor, 2);
            Assert(ReferenceEquals(placed, buffers.Position(actor, 2)));
            Assert(buffers.Position(actor with { Hp = 10 }, 2).Hp == 10 && placed.Hp == 400);
            var skill = duel.Friendly[0];
            var push = buffers.Push(skill);
            Assert(ReferenceEquals(push, buffers.Push(skill)));
            Assert(buffers.Push(skill with { Magic = true }) is { Magic: true, Costume: -1, Cost: 0 } && !push.Magic);
        });
        check("护盾估值有上限，暴击收益按实际可提升的概率和开关计算", () =>
        {
            var unit = Unit(1, 0, 400, 100) with { CritChance = 0.8, CritDamage = 0.5 };
            var boosted = unit with { CritChance = 1.3 };
            double Value(long shield, bool critical) => FormationTrials.Reserve(boosted, unit, shield, critical);
            Assert(Value(100, false) > 0 && Value(400, false) == Value(1000, false));
            Assert(Math.Abs(Value(0, true) - 10) < 0.00001 && Value(0, false) == 0);
            Assert(FormationTrials.Reserve(boosted with { Hp = 0 }, unit, 400, true) == 0);
        });
        check("纯输出队全胜后继续找短路线，只有允许减员时才用自爆提前一轮获胜", () =>
        {
            int[] ids = [1, 3, 4, 5];
            var battle = duel with
            {
                Allies = ids.Select((id, cell) => Unit(id, cell, 400, 40)).ToArray(),
                Friendly = [Cast(1) with { Repeats = 5, SelfDestruct = true }, Cast(3), Cast(4), Cast(5)],
                Pushes = ids.Select(id => new Move(id, false, false, new Effect(215, 3, 0.1), 4, 1)).ToArray(),
                Enemies = [Unit(2, 0, 250, 70)]
            };
            var direct = FormationTrials.Solve(battle, milliseconds: 0)!.Plan;
            var fast = FormationTrials.Solve(battle)!.Plan;
            var safe = FormationTrials.Solve(battle with { AllowDeaths = false })!.Plan;
            Assert(direct.Orders.Length == 2 && fast.Orders.Length == 1 && safe.Orders.Length == 2);
            Assert(BattleSequence.VerifyVictory(battle, fast.Orders).Units.Single(u => u.Id == 1).Hp == 0);
            Assert(BattleSequence.VerifyVictory(battle, safe.Orders).Units.Where(u => battle.IsAlly(u.Id)).All(u => u.Hp > 0));
            Assert(FormationTrials.Validate(battle, fast, 16, out int rounds) == 16 && rounds == 16);
        });
        check("提前结束只统计实际获胜轮数，依赖暴击的单轮路线不能替代稳定胜局", () =>
        {
            var battle = duel with
            {
                Allies = [duel.Allies[0] with { CritChance = 0.5, CritDamage = 1 }],
                Enemies = [Unit(2, 0, 180, 1)]
            };
            var normal = new Placement(1, 0, Normal: true);
            var fast = new Solution([[normal]], 1, 0);
            var steady = new Solution([[normal], [normal]], 1, 1);
            int immediate = FormationTrials.Validate(battle, fast, 128, out int early);
            Assert(immediate is > 0 and < 128 && early == immediate);
            Assert(FormationTrials.Validate(battle, steady, 128, out int rounds) == 128 && rounds == 256 - immediate);
            Assert(FormationTrials.Confirm(battle, steady, fast, true, default, () => false) == steady);
        });
        check("同为两轮获胜时优先保留生命，护盾不能挤掉当回合击杀", () =>
        {
            var support = Cast(1) with { Damage = null, Team = [Mod(214, ModifierKind.Shield, 1, 1, 4)] };
            var battle = duel with
            {
                Allies = [Unit(1, 0, 400, 40), Unit(3, 1, 400, 40), Unit(4, 2, 400, 40), Unit(5, 3, 400, 40)],
                Friendly = [support, Cast(3), Cast(4), Cast(5)],
                Enemies = [Unit(2, 0, 210, 70)],
                Pushes = new[] { 1, 3, 4, 5 }.Select(id => new Move(id, false, false, new Effect(215, 3, 0.1), 4, 1)).ToArray()
            };
            var basic = FormationTrials.Solve(battle, milliseconds: 0)!.Plan;
            var guarded = FormationTrials.Solve(battle)!.Plan;
            Assert(basic.Orders.Length == 2 && guarded.Orders.Length == 2);
            Assert(!basic.First.Single(m => m.Actor == 1).Cast && guarded.First.Single(m => m.Actor == 1).Cast);
            var final = BattleSequence.VerifyVictory(battle, guarded.Orders);
            Assert(final.Units.Where(u => battle.IsAlly(u.Id)).All(u => u.Hp == u.MaxHp));
            var heal = support with { Team = [Mod(216, ModifierKind.Heal, 1, 1, 0)] };
            var recovery = battle with { Friendly = [heal, Cast(3), Cast(4), Cast(5)] };
            var healed = FormationTrials.Solve(recovery)!.Plan;
            var recovered = BattleSequence.VerifyVictory(recovery, healed.Orders);
            Assert(healed.Orders.Length == 2 && healed.Orders[1].Single(m => m.Actor == 1).Cast);
            Assert(recovered.Units.Where(u => recovery.IsAlly(u.Id)).All(u => u.Hp == u.MaxHp));
            var shortBattle = battle with { Enemies = [Unit(2, 0, 155, 70)] };
            var fast = FormationTrials.Solve(shortBattle)!.Plan;
            Assert(fast.Orders.Length == 1 && !fast.First.Single(m => m.Actor == 1).Cast);
        });
        check("额外复测识别低概率暴击战败，比较超时保留原胜局", () =>
        {
            var guard = Cast(1) with { Self = [Mod(217, ModifierKind.Shield, 1, 0.5, 4), Mod(218, ModifierKind.Heal, 1, 1, 0)] };
            var battle = duel with
            {
                Allies = [Unit(1, 0, 100, 100)], Friendly = [guard],
                Enemies = [Unit(2, 0, 180, 70) with { CritChance = 0.005, CritDamage = 1 }]
            };
            var normal = new Placement(1, 0, Normal: true);
            var safer = new Solution([[new Placement(1, 0, true)], [normal]], 1, 1);
            // 后手治疗通常能以满血获胜，但敌方首轮暴击时来不及治疗。
            var risk = new Solution([[normal], [new Placement(1, 0, true)]], 1, 1);
            long Hp(Solution plan) => BattleSequence.VerifyVictory(battle, plan.Orders).Units.Single(u => u.Id == 1).Hp;
            Assert(Hp(safer) == 80 && Hp(risk) == 100);
            Assert(FormationTrials.Confirm(battle, safer, risk, true, default, () => false) == safer);
            Assert(FormationTrials.Confirm(battle, risk, safer, true, default, () => false) == safer);
            Assert(FormationTrials.Confirm(battle, risk, safer, true, default, () => true) == risk);
        });
        check("敌方召唤物退场后，持续伤害保留原施法面板至到期", () =>
        {
            var dot = Mod(201, ModifierKind.Dot, 3, 1, 3);
            var battle = duel with
            {
                Enemies = [Unit(2, 1, 500, 70), Unit(3, 0, 1, 20) with { Spawned = true }],
                Opposing = [Cast(2), Cast(3) with { Hostile = [dot] }]
            };
            battle = BattleSequence.Resume(battle, [new Buff(dot.Effect, 3, 1, 1)]);
            var first = BattleSequence.Open(battle, [new Placement(1, 0, Normal: true)]);
            Assert(first.Final.Units.All(u => u.Id != 3) && first.Final.Retired.Single().Unit.Id == 3);
            Assert(first.Hits.Single(h => h.Dot) is { Actor: 3, Target: 1, Value: 20 });
            var next = BattleSequence.EnemyTurn(battle, first.Final);
            Assert(next.Hits.Single(h => h.Dot) is { Actor: 3, Value: 20 });
            Assert(next.Final.Retired.Length == 0 && next.Final.Buffs.Length == 0);
        });
        check("持续伤害保留施放服装的效果，按创建者当前服装选择防御", () =>
        {
            var dot = Mod(210, ModifierKind.Dot, 4, 1, 4);
            var main = Cast(3) with { Hostile = [dot] };
            var alt = main with
            {
                Magic = true, Costume = 1103, Damage = null, StatusAttack = true,
                Basic = main.Basic! with { Magic = true, Damage = new Effect(100, 4, 1) }
            };
            var battle = duel with
            {
                Allies = [duel.Allies[0] with { MagicDefense = 0.5 }],
                Enemies = [Unit(2, 1, 500, 0), Unit(3, 0, 1, 20) with { Spawned = true }],
                Opposing = [Cast(2), main with { Alternatives = [alt] }]
            };
            var input = BattleSequence.Initial(battle) with { RedActions = new Dictionary<int, int> { [2] = 0, [3] = alt.Costume } };
            var applied = BattleSequence.EnemyTurn(battle, input);
            Assert(applied.Hits.Single(h => h.Dot).Value == 10);
            Assert(applied.Final.Units.Single(u => u.Id == 3).ActiveCostume == alt.Costume);
            var normal = BattleSequence.EnemyTurn(battle, applied.Final);
            Assert(normal.Hits.Single(h => h.Actor == 3 && !h.Dot).Value == 10);
            Assert(normal.Hits.Single(h => h.Dot).Value == 10);
            var switched = battle with { Opposing = [Cast(2), Cast(3) with { Alternatives = [alt] }] };
            var back = BattleSequence.EnemyTurn(switched, applied.Final with
            {
                RedActions = new Dictionary<int, int> { [2] = 0, [3] = main.Costume }
            });
            Assert(back.Hits.Single(h => h.Dot).Value == 20);
            Assert(back.Final.Units.Single(u => u.Id == 3).ActiveCostume == null);
            var killed = BattleSequence.Advance(battle, applied.Final, 3, [new Placement(1, 0, Normal: true)], null);
            Assert(killed.Final.Retired.Length == 1 && killed.Hits.Single(h => h.Dot).Value == 10);
            var raw = killed.Final.Buffs.Single() with { Definition = null, SourceAction = null };
            Assert(raw.SourceCostume == alt.Costume);
            var restored = BattleSequence.Resume(battle, [raw], killed.Final with { Buffs = [] });
            var again = BattleSequence.EnemyTurn(battle, BattleSequence.Initial(restored));
            Assert(again.Hits.Single(h => h.Dot).Value == 10);
            Assert(BattleSequence.Initial(restored).Buffs.Single().SourceAction?.Costume == alt.Costume);
            try { BattleSequence.Resume(battle, [raw with { SourceCostume = null }], killed.Final with { Buffs = [] }); }
            catch (NotSupportedException) { return; }
            throw new Exception("攻型不同且无服装来源时未拒绝歧义");
        });
        check("外部持续伤害按来源服装恢复，使用退场时的服装选择防御", () =>
        {
            var row = Status(211, "DotDamage", 4, 1, 4, 0);
            row["BuffMakerType"] = 6;
            var dot = BattleScenario.ExternalModifier(row);
            var main = Cast(3);
            var alt = main with { Costume = 1103, Magic = true };
            var battle = duel with
            {
                Allies = [duel.Allies[0] with { MagicDefense = 0.5 }],
                ExternalEffects = [dot]
            };
            var initial = BattleSequence.Initial(battle) with
            {
                Retired = [new RetiredCaster(Unit(3, -1, 0, 20) with { Spawned = true },
                    main with { Alternatives = [alt] }, 70, 300)]
            };
            var raw = new Buff(dot.Effect, 3, 1, 0) { SourceCostume = alt.Costume };
            var resumed = BattleSequence.Resume(battle, [raw], initial);
            var turn = BattleSequence.Open(resumed, [new Placement(1, 0, Normal: true)]);
            Assert(turn.Hits.Single(h => h.Dot).Value == 20);
            Assert(BattleSequence.Initial(resumed).Buffs.Single().SourceAction?.Costume == alt.Costume);
            var current = initial.Retired.Single() with { Skill = alt with { Alternatives = [main] } };
            var changed = BattleSequence.Resume(battle, [raw], initial with { Retired = [current] });
            Assert(BattleSequence.Open(changed, [new Placement(1, 0, Normal: true)]).Hits.Single(h => h.Dot).Value == 10);
            foreach (int? costume in new int?[] { null, 88888 })
            {
                try { BattleSequence.Resume(battle, [raw with { SourceCostume = costume }], initial); }
                catch (NotSupportedException) { continue; }
                throw new Exception("未拒绝来源服装不明的外部持续伤害");
            }
        });
        check("单只新召唤物按唯一实例绑定，多个同号候选需要重算", () =>
        {
            var evidence = TurnEvidence.From(BattleSequence.Initial(duel), duel, id => id);
            var plan = new FieldTurn(5, 0, [new FieldUnit(true, 5030, 503001, -1, 100)],
                [new FieldMove(5030, 3, 503001, 0, true)], evidence);
            var live = new TacticsState
            {
                Sp = 5, Fighters = [plan.Fighters[0] with { PetBattleId = 18 }],
                Units = [new TacticsUnit(5030, "召唤物", 3, 0, null, 0, true, BattleId: 18)]
            };
            Assert(plan.Matches(live));
            var pet = new Summon(1, 5030, 0, Cast(5), new Move(5, false, false, new Effect(206, 3, 1)));
            var start = BattleSequence.Initial(duel);
            var solo = start with { Summons = [pet], Units = [.. start.Units, Unit(5, 1, 10, 10)] };
            var pair = solo with { Summons = [pet, pet.ForActor(6)], Units = [.. solo.Units, Unit(6, 2, 10, 10)] };
            Assert(!DynamicBenchmark.NeedsBinding(duel, pair with { Units = solo.Units }));
            Assert(!DynamicBenchmark.NeedsBinding(duel with { Prepared = solo },
                pair with { Units = pair.Units.Where(u => u.Id != 5).ToArray() }));
            Assert(!DynamicBenchmark.NeedsBinding(duel, solo) && DynamicBenchmark.NeedsBinding(duel, pair));
            Assert(!DynamicBenchmark.NeedsBinding(duel with { Prepared = pair }, pair));
            var bound = plan.BindInstances(live);
            Assert(bound.Moves[0].PetBattleId == 18 && bound.Fighters[0].PetBattleId == 18);
            live.Units = [live.Units[0], live.Units[0] with { BattleId = 19 }];
            Assert(!plan.Matches(live));
        });
        check("准备快照单独恢复退场召唤物的持续伤害，不能占格或混用战斗编号", () =>
        {
            var data = Load("Precast");
            var board = data["board"]!;
            var removed = (JObject)board["red"]!["units"]![0]!.DeepClone();
            removed["spawned"] = true;
            removed["id"] = 10;
            removed["battleId"] = 77;
            removed["hp"] = 0;
            removed["baseStats"] = removed["buffs"] = null;
            removed["pet"] = removed["destructible"] = null;
            removed["rules"]!["immunity"] = JObject.Parse("""
                {"Id":1,"BuffClassType":["KnockBack"],"BuffSubType":[0],"BuffGroupType":[1005]}
                """);
            removed["rules"]!["effects"] = new JArray(Status(911, "DotDamage", 4, 0.1, 4, 0));
            board["retired"] = new JArray(removed);
            var target = board["blue"]!["units"]![0]!;
            target["baseStats"] = target["stats"]!.DeepClone();
            var dot = JObject.FromObject(new { id = 911, source = 77, sourceUnit = 10, type = "DotDamage",
                value = 0.1, stacks = 0, duration = 4, elapsed = 1, sourceCostume = (int)removed["costume"]! });
            target["buffs"] = new JArray(dot);
            var normal = BattleSequence.Initial(BattleScenario.Extract(new JObject(), data, data).ReadPreparation(3).Build());
            Assert(normal.Buffs.Single(b => b.Effect.Id == 911).SourceAction?.Actor == 10);
            Assert(removed["baseStats"]?.Type == JTokenType.Null && normal.Retired.Single().Unit.BaseMagic == null);
            dot["sourceBurst"] = 1;
            var external = Status(912, "DotDamage", 4, 0.1, 4, 0);
            external["BuffMakerType"] = 6;
            dot["id"] = 912;
            dot["external"] = external;
            removed["rules"]!["bursts"] = new JArray(JObject.FromObject(new
            {
                Id = 1, ModifyAttackRange = 0, ModifyAttackRangeCount = 0, ModifyAttackType = 0,
                SpReqCount = 0, ModifyRepeatCount = 0, CooldownDecreaseValue = 0, ModifyValue = Array.Empty<double>(),
                BuffPriority = Array.Empty<int>(), effects = Array.Empty<JObject>()
            }));
            var ready = BattleScenario.Extract(new JObject(), data, data).ReadPreparation(3);
            var battle = ready.Build();
            var initial = BattleSequence.Initial(battle);
            Assert(initial.Buffs.Single(b => b.Effect.Id == 912).SourceAction?.BurstLevel == 1);
            Assert(initial.Retired.Single().BattleId == 77 && initial.Units.All(u => u.Id != 10));
            var attack = BattleSequence.Open(battle, battle.Allies.Select((u, i) => new Placement(u.Id, i, Normal: true)).ToArray());
            Assert(attack.Hits.Any(h => h.Dot && h.Actor == 10 && h.Value > 0));
            var evidence = TurnEvidence.From(ready);
            Assert(evidence.Matches(TurnEvidence.Capture(data, 3)));
            removed["id"] = dot["sourceUnit"] = 20;
            Assert(evidence.Matches(TurnEvidence.Capture(data, 3)));
            removed["stats"]!["CST_MAGICDAMAGE"] = 999;
            Assert(!evidence.Matches(TurnEvidence.Capture(data, 3)));
            dot["source"] = 88;
            try { TurnEvidence.Capture(data, 3); }
            catch (NotSupportedException) { return; }
            throw new Exception("未拒绝冲突的退场来源");
        });
        check("同一目标的护盾顺序决定剩余盾量，不能复用调序前的方案", () =>
        {
            var a = Mod(202, ModifierKind.Shield, 3, 1, 1);
            var b = Mod(203, ModifierKind.Shield, 3, 1, 4);
            var battle = duel with { Friendly = [Cast(1) with { Self = [a, b] }] };
            var ready = BattleSequence.Initial(battle) with { RedActions = new Dictionary<int, int> { [2] = 0 } };
            var shortShield = new Buff(a.Effect, 1, 1, 0, Shield: 50, MaxShield: 50);
            var longShield = new Buff(b.Effect, 1, 1, 0, Shield: 50, MaxShield: 50);
            Board Restore(params Buff[] buffs) => BattleSequence.Initial(BattleSequence.Resume(battle, buffs, ready));
            var left = Restore(shortShield, longShield);
            var right = Restore(longShield, shortShield);
            Assert(!TurnEvidence.From(left, battle, id => id).Matches(TurnEvidence.From(right, battle, id => id)));
            Assert(BattleSequence.EnemyTurn(battle, left).Final.Buffs.Sum(b => b.Shield) == 30);
            Assert(BattleSequence.EnemyTurn(battle, right).Final.Buffs.Sum(b => b.Shield) == 0);
        });
        check("回合末差分核对护盾余额、上限和闪避次数", () =>
        {
            var expected = new Buff(new Effect(202, 3, 1, 1), 1, 1, 0, Shield: 50, MaxShield: 50);
            var row = JObject.FromObject(new { id = 202, source = 1, duration = 1, elapsed = 0, stacks = 0,
                value = 1, shield = 50, maxShield = 50, dodges = 0 });
            BattleDiff.CheckEffect(expected, row);
            foreach (string field in new[] { "shield", "maxShield", "dodges" })
            {
                var changed = (JObject)row.DeepClone();
                changed[field] = 5;
                try { BattleDiff.CheckEffect(expected, changed); }
                catch (InvalidDataException) { continue; }
                throw new Exception($"差分未识别 {field} 改变");
            }
        });
        check("可回复护盾余额为零时，回放必须区分显式零值、缺失和空值", () =>
        {
            var expected = new Buff(new Effect(207, 3, 1, 1), 1, 1, 0, Shield: 0, MaxShield: 50);
            var row = JObject.FromObject(new { id = 207, source = 1, duration = 1, elapsed = 0, stacks = 0,
                value = 1, shield = 0, maxShield = 50 });
            BattleDiff.CheckEffect(expected, row);
            foreach (string field in new[] { "shield", "maxShield" })
            foreach (bool missing in new[] { true, false })
            {
                var changed = (JObject)row.DeepClone();
                if (missing) changed.Remove(field);
                else changed[field] = null;
                try { BattleDiff.CheckEffect(expected, changed); }
                catch (InvalidDataException) { continue; }
                throw new Exception($"差分漏检护盾字段 {field}");
            }
        });
        check("即死战换位先重新计算光环覆盖，再选择敌方响应", () =>
        {
            var aura = Mod(204, ModifierKind.Aura, 0, 1, 5) with
            {
                Aura = new SkillAura(4, 1, Mod(205, ModifierKind.Stat, 3, 2, 0, 3))
            };
            var battle = duel with
            {
                Allies = [Unit(1, 0, 400, 10), Unit(3, 3, 400, 0), Unit(4, 1, 400, 20)],
                Enemies = [Unit(2, 1, 500, 70)],
                Friendly = [Cast(1) with { Self = [aura], Damage = null }, Cast(3), Cast(4)],
                Opposing = [Cast(2) with { InstantDeath = true, Damage = null }]
            };
            Placement[] order = [new(1, 0, Cast: true), new(3, 3, Normal: true), new(4, 1, Normal: true)];
            Assert(!RoundSearch.ColumnsOnly(battle));
            var swapped = RoundSearch.SwapFront(order, rules.Width, 1)!;
            long Hp(Placement[] actions) => BattleSequence.Open(battle, actions).Final.Units.Single(u => u.Id == 2).Hp;
            Assert(Hp(order) == 439 && Hp(swapped) == 479);
        });
        check("动态续算按在场召唤物重建基础面板，主人冷却时允许单独自爆收尾", () =>
        {
            var pet = new Summon(1, 5, 0, Cast(5) with { SelfDestruct = true, Damage = new(201, 3, 4) },
                new Move(5, false, false, new Effect(206, 3, 0.1), 4, 1, 1));
            var battle = duel with
            {
                Enemies = [Unit(2, 0, 350, 5000)], Pets = [pet],
                Pushes = [new(1, false, false, new(200, 3, 0.1), 4, 1, 1)],
                Friendly = [Cast(1) with { Cooldown = 9 }],
                Opposing = [Cast(2) with { Damage = null, InitialAction = 1002, Reservations = [new(1002, 0, 9)] }]
            };
            var complete = FormationTrials.Solve(battle);
            Assert(complete is { Plan.Orders.Length: 2 } && complete.Plan.Second.Single(m => m.Cast).Actor == 5);
            BattleSequence.VerifyVictory(battle, complete!.Plan.Orders, complete.CriticalSeed);
            var opening = BattleSequence.Open(battle, [new(1, 0, true)]);
            var board = BattleSequence.EnemyTurn(battle, opening.Final).Final;
            var current = DynamicBenchmark.Next(battle, board, new Random(0));
            Assert(current.InitialPets.Single() is { Id: 5, Physical: 100 } && current.InitialSummons.Single() == pet);
            var plan = FormationTrials.Solve(current)!.Plan;
            Assert(plan.Orders.Length == 1 && plan.First.Single(m => m.Cast).Actor == 5);
            var final = BattleSequence.VerifyVictory(current, plan.Orders);
            var retired = DynamicBenchmark.Next(current, final, new Random(0));
            Assert(retired.InitialPets.Length == 0 && retired.InitialSummons.Length == 0);
        });
        check("单只自爆召唤物重试时优先选择未尝试的首轮", () =>
        {
            var pet = new Summon(1, 5, 0, Cast(5) with { SelfDestruct = true },
                new Move(5, false, false, new Effect(206, 3, 1)));
            var battle = duel with { Enemies = [Unit(2, 0, 1, 10)], Pets = [pet] };
            var first = FormationTrials.Solve(battle)!.Plan.First;
            var retry = FormationTrials.Solve(battle, attempt: 1, tried: moves => moves.SequenceEqual(first));
            Assert(retry != null && !retry.Plan.First.SequenceEqual(first));
        });
    }
}
