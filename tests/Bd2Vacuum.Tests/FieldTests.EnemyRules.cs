using Bd2Vacuum;
using Bd2Vacuum.Battle;

using Newtonsoft.Json.Linq;

internal static partial class FieldTests
{
    private static void EnemyRulesTests(Action<string, Action> check)
    {
        check("敌方范围吸收只清除范围内的普通减益，增伤按清除总数叠给范围内队员", () =>
        {
            var b = Duel((guard, enemy) =>
            {
                guard.Clear();
                guard.Add(Status(510, "DotDamage", 4, 1, 0, 0));
                var debuff = Status(511, "Vulnerable", 0, 0.2, 4, 0);
                debuff["BuffType"] = 1;
                guard.Add(debuff);
                enemy.Clear();
                enemy.Add(Status(512, "EnhancedDamage", 0, 1, 4, 3));
                var cancel = Status(513, "BuffGroupCancel", 0, 0, 0, 3, 6, 9000);
                var bonus = Status(514, "EnhancedDamage", 0, 0.1, 4, 3);
                bonus["OverLapCount"] = 1;
                bonus["OverLapMax"] = 10;
                cancel["AddBuffId"] = 514;
                cancel["counted"] = bonus;
                enemy.Add(cancel);
            }, 12);
            b = b with
            {
                Enemies = [b.Enemies[0], b.Enemies[0] with { Id = 6, Cell = 1 }, b.Enemies[0] with { Id = 7, Cell = 8 }],
                Opposing = [b.Opposing[0] with { Range = 12 }]
            };
            b = BattleSequence.Resume(b, new[] { 5, 6, 7 }.Select(id => new Buff(new Effect(511, 0, 0.2, 4), 3, id, 0)));
            var board = CastEnemy(b).Final;
            Assert(board.Buffs.Single(m => m.Effect.Id == 511).Target == 7);
            Assert(board.Buffs.Count(m => m.Effect.Id == 512) == 2);
            Assert(board.Buffs.Where(m => m.Effect.Id == 514 && m.Stacks == 2 && m.Source == 5)
                .Select(m => m.Target).Order().SequenceEqual([5, 6]));
            Assert(board.Buffs.All(m => m.Target != 3));
        });
        check("敌方自身吸收按普通减益条目附加易伤，检查叠层上限与续算", () =>
        {
            var b = Duel((guard, enemy) =>
            {
                guard.Clear();
                guard.Add(Status(515, "DotDamage", 4, 1, 0, 0));
                for (int id = 516; id < 520; id++)
                {
                    var debuff = Status(id, "Vulnerable", 0, 0.1, 4, 0);
                    debuff["BuffType"] = 1;
                    guard.Add(debuff);
                }
                enemy.Clear();
                var cancel = Status(520, "BuffGroupCancel", 0, 0, 0, 2, 6, 9000);
                var bonus = Status(521, "Vulnerable", 0, 5, 4, 2);
                bonus["BuffType"] = 1;
                bonus["OverLapCount"] = 1;
                bonus["OverLapMax"] = 3;
                cancel["AddBuffId"] = 521;
                cancel["counted"] = bonus;
                enemy.Add(cancel);
            }, 0);
            Assert(CastEnemy(b).Final.Buffs.Length == 0);
            var board = Respond(b).Final;
            var mark = board.Buffs.Single();
            Assert(mark.Effect.Id == 521 && mark.Target == 5 && mark.Stacks == 3);
            var resumed = BattleSequence.Resume(b, [new(mark.Effect, 5, 5, mark.Elapsed, mark.Stacks)]);
            Assert(BattleSequence.Open(resumed, [new(3, 0, true)]).Hits.First().Value == 1600);
        });
        check("敌方攻击给自身队伍施加连锁保留，下一次我方命中延续连锁", () =>
        {
            var b = Duel((guard, enemy) =>
            {
                guard.Clear();
                guard.Add(Status(522, "DotDamage", 4, 1, 0, 0));
                enemy.Add(Status(523, "ChainBuff", 0, 2, 6, 1, 1));
                enemy.Add(Status(524, "ChainKeeperBuff", 0, 100, 7, 1));
            });
            var reply = CastEnemy(b);
            Assert(reply.Final.Buffs.Count(m => m.Target == 5) == 2);
            var first = BattleSequence.Finish(b, reply.Final, [new(3, 0, true)]);
            int chain = first.Final.Units.Single(u => u.Id == 5).Chain;
            Assert(chain == 3 * b.Friendly[0].Repeats);
            var next = BattleSequence.Advance(b, first.Final, 4, null);
            Assert(next.Final.Units.Single(u => u.Id == 5).Chain == chain);
        });
        check("战斗求解尊重固定站位与顺序、禁用爆发和后续回合冷却", () =>
        {
            var data = Load();
            var options = new SolverSettings { Reposition = false, Reorder = false, Burst = false };
            foreach (var u in data["board"]!["red"]!["units"]!) u["hp"] = 1;
            var ally = data["board"]!["blue"]!["units"]![0]!;
            ally["skillTurns"]!["3203"] = 1;
            var plan = FieldPlan.Solve(data, default, options, 3);
            Assert(plan.Notices.Any(n => n.Contains("冷却")));
            var moves = plan.Turns.Single().Moves;
            Assert(moves.Select(m => m.Character).SequenceEqual([354, 324, 384, 6784, 6754]));
            Assert(moves.Select(m => m.Cell).SequenceEqual([1, 0, 2, 3, 4]));
            Assert(moves.All(m => m.Burst == 0 && m.Costume != 3203));
        });
        check("野外六名敌人和一个可破坏物按六人出手顺序求解，破坏时伤及相邻敌人", () =>
        {
            var data = Load("Destructible");
            var plan = FieldPlan.Solve(data, default, new(), 1);
            var turn = plan.Turns.Single();
            Assert(turn.Fighters.Count(f => !f.Ally && !f.Destructible) == 6);
            Assert(turn.Fighters.Single(f => f.Destructible).Cell == 7);
            Assert(plan.Notices.All(n => !n.Contains("Transformation") && !n.Contains("EnhancedDamage") &&
                !n.Contains("可破坏物") && !n.Contains("仅搜索本回合")));
            var battle = BattleScenario.Extract(new JObject(), data, data).OpeningOnly(new());
            Placement[] order = [new(5, 1, true), new(1, 0, true), new(4, 3, true),
                new(2, 2, Normal: true), new(3, 4, Normal: true)];
            var result = BattleSequence.Open(battle, order);
            Assert(result.Won && result.Steps[0].Board.Units.All(u => u.Id != 9));
            Assert(result.Steps[0].Board.Units.Single(u => u.Id == 12).Hp == 5175);
            var hits = result.Hits.Where(h => h.Actor == 9).ToArray();
            Assert(hits.Select(h => h.Target).Order().SequenceEqual([10, 12]) && hits.All(h => h.Value == 7425));
        });
        check("角色章节四对六保留可破坏物跨轮求解，物件不预约，我方闪避与嘲讽可同时生效", () =>
        {
            var data = Load("Dodge");
            var battle = BattleScenario.Extract(new JObject(), data, data).Encounter();
            var tank = battle.Friendly.Single(s => s.Actor == 1);
            Assert(tank.Self.Select(m => m.Kind).SequenceEqual([ModifierKind.Dodge, ModifierKind.Taunt]));
            Assert(battle.Opposing.Length == 6 && battle.Enemies.Single(e => e.OnDestroyed != null).Id == 10);
            var first = BattleSequence.Open(battle, [new(1, 0, true), new(2, 3, Normal: true),
                new(3, 6, Normal: true), new(4, 9, Normal: true)]);
            Assert(!first.RedActions.ContainsKey(10) && first.Final.Buffs.Count(b => b.Target == 1) == 2);
            var plan = FieldPlan.Solve(data, default, new(), 1);
            Assert(plan.Turns.Length > 1 && plan.Notices.Any(n => n.Contains("/128")) &&
                plan.Notices.All(n => !n.Contains("禁用") && !n.Contains("仅搜索本回合")));
        });
        check("敌方技能携带队伍无视闪避标记时，首段也不消耗我方闪避", () =>
        {
            var battle = Duel((guard, enemy) =>
            {
                guard.Clear();
                guard.Add(Status(291, "Dodge", 0, 1, 4, 2));
                enemy.Add(Status(292, "BuffParent", 0, 0, 4, 1, 9));
            });
            Assert(battle.Opposing.Single().Team.Single().Kind == ModifierKind.DodgeIgnore);
            var response = Respond(battle);
            Assert(response.Hits.Length == 4 && response.Final.Buffs.Single(b => b.Effect.Id == 291).Dodges == 0);
        });
        check("闪避成功按段降概率或消耗次数，不产生额外连锁，续算保留已成功次数", () =>
        {
            var battle = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(201, "Dodge", 0, 0.65, 4, 2, magic: 0.05));
            });
            var first = BattleSequence.Open(battle, [new(3, 0, true)]);
            var reply = BattleSequence.Advance(battle, first.Final, 2, null, new Roll(63));
            Assert(reply.Hits.Length == 3 && reply.Hits[0].Value == 100 && reply.Hits[0].Repeat == 1);
            var dodge = reply.Final.Buffs.Single();
            Assert(dodge.Dodges == 1 && dodge.Elapsed == 2);
            var restored = BattleSequence.Resume(battle, [dodge]);
            Assert(BattleSequence.Initial(restored).Buffs.Single().Dodges == 1);
            var counted = Duel((guard, _) =>
            {
                guard.Clear();
                var b = Status(202, "Dodge", 0, 1, 2, 2, 1);
                b["BuffCountType"] = 4;
                guard.Add(b);
            });
            var next = Respond(counted);
            Assert(next.Hits.Length == 2 && next.Hits[0].Repeat == 2 && next.Final.Buffs.Length == 0);
        });
        check("伤害取目标最大与当前生命，护盾续算按剩余量抵扣，纯粹伤害绕过护盾", () =>
        {
            Encounter Case(int stat, int sub) => Duel((guard, enemy) =>
            {
                guard.Clear();
                guard.Add(Status(203, "EnergyGuard", 1, 0.25, 4, 2));
                var hit = Status(204, "DotDamage", stat, 0.1, 0, 0, sub);
                hit["OwnerType"] = 1;
                enemy[0] = hit;
            });
            var battle = Case(1, 0);
            var first = BattleSequence.Open(battle, [new(3, 0, true)]);
            Assert(first.Final.Buffs.Single().Shield == 500);
            var remaining = first.Final.Buffs.Single() with { Shield = 120 };
            var resumed = BattleSequence.Resume(battle, [remaining]);
            var open = BattleSequence.Open(resumed, [new(3, 0, Normal: true)]);
            var reply = BattleSequence.EnemyTurn(resumed, open.Final);
            Assert(reply.Hits[0] is { Value: 200, After: 1920 } && reply.Final.Buffs.Length == 0);
            var pure = Respond(Case(2, 2));
            Assert(pure.Hits[0].After == 1800 && pure.Hits[1].Value == 198 && pure.Final.Buffs.Single().Shield == 500);
        });
        check("条件削攻按目标服装选择物攻或魔攻，双防分别取两项倍率", () =>
        {
            var b = Duel((_, enemy) =>
            {
                var stat = Status(240, "StatBuff", 3, -0.5, 4, 0);
                stat["ConditionAddBuffId"] = 241;
                stat["condition"] = JObject.FromObject(new { LogicalType = 0, AttackType = new[] { 1 } });
                stat["alternate"] = Status(241, "StatBuff", 4, -0.5, 4, 0);
                enemy.Add(stat);
                enemy.Add(Status(242, "StatBuff", 14, 0.3, 4, 2, magic: 0.6));
            });
            b = b with
            {
                Allies = [b.Allies[0] with { BaseMagic = 100, BasePhysical = 200, Physical = 200 }],
                Enemies = [b.Enemies[0] with { Defense = 0, MagicDefense = 0 }]
            };
            Board Case(bool magic) => CastEnemy(b with { Friendly = [b.Friendly[0] with { Magic = magic }] }).Final;
            var board = Case(true);
            Assert(board.Units.Single(u => u.Id == 3) is { Physical: 200, Magic: 50 });
            Assert(board.Units.Single(u => u.Id == 5) is { Defense: 0.3, MagicDefense: 0.6 });
            Assert(Case(false).Units.Single(u => u.Id == 3) is { Physical: 100, Magic: 100 });
            Assert(BattleSequence.Initial(BattleSequence.Resume(b, board.Buffs)).Units.Single(u => u.Id == 3).Magic == 50);
        });
        check("减伤区分物理与魔法，按受击次数到期，全队与自身范围独立", () =>
        {
            Turn Block(int sub)
            {
                var b = Duel((guard, _) =>
                {
                    var barrier = Status(243, "Barrier", 0, 0.5, 1, 2, sub);
                    barrier["BuffCountType"] = 1;
                    guard.Clear();
                    guard.Add(barrier);
                });
                return Respond(b);
            }
            Assert(Block(1).Hits[0].Value == 100 && Block(2).Hits[0].Value == 50 && Block(2).Hits[1].Value == 110);
            var around = Duel((_, enemy) => enemy[0] = Status(244, "Barrier", 0, 0.5, 4, 3), 12);
            var units = new[] { around.Enemies[0], around.Enemies[0] with { Id = 6, Cell = 4 },
                around.Enemies[0] with { Id = 7, Cell = 9 } };
            var turn = CastEnemy(around with { Enemies = units, Opposing = [around.Opposing[0] with { Range = 12 }] });
            Assert(turn.Final.Buffs.Select(m => m.Target).SequenceEqual([5, 6]));
            var all = Duel((_, enemy) => enemy[0] = Status(245, "Barrier", 0, 0.5, 4, 1), 6);
            Assert(CastEnemy(all with { Enemies = units }).Final.Buffs.Length == 3);
        });
        check("自身增伤在首段前生效，按每段命中前目标生命比例判定", () =>
        {
            var b = Duel((_, enemy) =>
            {
                enemy.Insert(0, Status(246, "EnhancedDamage", 0, 1, 4, 2, 11, 0.95));
                enemy.Add(Status(247, "EnhancedDamage", 0, 0.5, 4, 2));
            });
            var reply = CastEnemy(b);
            Assert(reply.Hits[0].Value == 250 && reply.Hits[1].Value == 165);
            var next = BattleSequence.Advance(b, reply.Final with { RedActions = new Dictionary<int, int> { [5] = 0 } }, 4, null);
            Assert(next.Hits[0].Value == 150);
        });
        check("易伤和增伤相加，真实伤害只取攻击方增伤，纯粹伤害穿过减伤", () =>
        {
            long Damage(int sub)
            {
                var b = Duel((_, enemy) =>
                {
                    enemy[0] = Status(250, "DotDamage", 4, 1, 0, 0, sub);
                    enemy.Insert(0, Status(251, "Vulnerable", 0, 0.5, 4, 0));
                    enemy.Insert(0, Status(252, "EnhancedDamage", 0, 0.5, 4, 2));
                });
                return Respond(b).Hits[0].Value;
            }
            Assert(Damage(0) == 60 && Damage(1) == 150 && Damage(2) == 200);
        });
        check("敌方预施法召唤在首轮就按剩余 SP 预约，后续回合不重复入队", () =>
        {
            var b = EnemySummoner();
            var caster = b.Opposing.Single() with { PriorityUse = true, Cost = 1 };
            b = b with { RedSp = 2, Opposing = [caster with { InitialAction = caster.Costume }] };
            var ready = new SkillTurn(b, BattleSequence.Initial(b), null, 1, false, null).PrecastEnemies();
            Assert(ready.RedSp == 1 && ready.Opposing.Select(s => s.InitialAction).SequenceEqual([0, 3000, 0]));
            var first = BattleSequence.Open(ready, [new(3, 0, Normal: true)]);
            Assert(first.Final.RedSp == 0 && first.Final.Units.Count(u => u.Spawned) == 2 &&
                first.RedReservations!.Count == 3 && first.Final.Spawns.Length == 0);
            Assert(BattleSequence.EnemyTurn(ready, first.Final).Steps.Length == 3);
        });
        check("敌方召唤按空格和编队倍率入场，队尾预约，SP 不足改普攻", () =>
        {
            var b = EnemySummoner();
            var first = CastEnemy(b);
            var adds = first.Final.Spawns;
            Assert(first.Steps.Length == 1 && adds.Length == 2 && adds[0].Unit.Cell == 1 && adds[1].Unit.Cell == 2);
            Assert(adds[0].Unit is { Hp: 600, MaxHp: 600, Magic: 150, Physical: 75 } &&
                adds.All(p => p.Unit.Id == p.Skill.Actor && p.Skill.Basic!.Actor == p.Unit.Id));
            var attack = BattleSequence.Finish(b, first.Final with { RedSp = 1 }, [new(3, 0, Normal: true)]);
            Assert(attack.RedReservations![adds[0].Unit.Id] == 3000 && attack.RedReservations[adds[1].Unit.Id] == 0);
            var next = BattleSequence.Advance(b, attack.Final, 4, null);
            Assert(next.Steps.Select(s => s.Actor).SequenceEqual([5, adds[0].Unit.Id, adds[1].Unit.Id]));
            Assert(next.Final.SkillTurns.ContainsKey((adds[0].Unit.Id, 3000)) &&
                !next.Final.SkillTurns.ContainsKey((adds[1].Unit.Id, 3000)));
        });
        check("跨回合恢复敌方召唤物的属性加成使用入场基础面板", () =>
        {
            var battle = EnemySummoner();
            var board = CastEnemy(battle).Final;
            var add = board.Spawns[0].Unit;
            var status = BattleScenario.IsolatedModifier(Status(713900002, "StatBuff", 4, 1, 4, 1));
            var restored = BattleSequence.Resume(battle with { FirstTurn = 3, ExternalEffects = [status] },
                [new(status.Effect, 5, add.Id, 0)], board);
            Assert(BattleSequence.Initial(restored).Units.Single(u => u.Id == add.Id).Magic == (long)(add.BaseMagic!.Value * 2));
        });
        check("敌方召唤不覆盖阵亡格，自爆退出队列，空位可复用且编号不重复", () =>
        {
            var b = EnemySummoner(selfDestruct: true);
            b = b with { Rules = b.Rules with { Cells = 3 }, Enemies = [b.Enemies[0], b.Enemies[0] with { Id = 7, Cell = 1, Hp = 0 }] };
            var first = CastEnemy(b);
            var add = first.Final.Spawns.Single();
            Assert(add.Unit.Cell == 2);
            var attack = BattleSequence.Finish(b, first.Final with { RedSp = 1 }, [new(3, 0, Normal: true)]);
            var next = BattleSequence.Advance(b, attack.Final, 4, null);
            Assert(next.Final.Spawns.Length == 0 && next.Final.Units.All(u => u.Id != add.Unit.Id));
            var repeat = BattleSequence.Advance(b, next.Final with
                { RedActions = new Dictionary<int, int> { [5] = b.Opposing[0].Costume } }, 6, null);
            Assert(repeat.Final.Spawns.Single().Unit.Cell == 2 && repeat.Final.Spawns.Single().Unit.Id > add.Unit.Id);
        });
        check("敌方召唤物仍在场时消灭全部普通敌人即胜利，击杀召唤物只移除该单位", () =>
        {
            var b = EnemySummoner();
            var board = CastEnemy(b).Final;
            var pet = board.Spawns[0].Unit;
            Turn Hit(int cell) => BattleSequence.Finish(b, board with
            {
                Units = board.Units.Select(u => u.Cell == cell && u.Id != 3 ? u with { Hp = 1 } : u).ToArray()
            }, [new(3, cell, Normal: true)]);
            var killPet = Hit(pet.Cell);
            Assert(!killPet.Won && killPet.Final.Spawns.Length == 1 && killPet.Final.Units.All(u => u.Id != pet.Id));
            var killOwner = Hit(0);
            Assert(killOwner.Won && killOwner.Final.Spawns.Length == 2 && killOwner.Final.Units.Single(u => u.Id == 5).Hp == 0);
        });
        check("敌方召唤快照缺少面板或编队倍率时明确拒绝推演", () =>
        {
            foreach (bool missingStats in new[] { false, true })
            {
                try { EnemySummoner(missingStats: missingStats, missingRates: !missingStats); }
                catch (NotSupportedException e) when (e.Message.Contains("重新采样")) { continue; }
                throw new Exception("未拒绝不完整召唤配置");
            }
        });
        check("敌方自身回复只加一次 SP，子类零忽略 MagicValue，吸取按段扣除", () =>
        {
            var b = Duel((_, enemy) =>
            {
                enemy.Add(Status(220, "SkillPointBuff", 0, 2, 0, 2, 1));
                enemy.Add(Status(221, "SkillPointBuff", 0, 0, 0, 0, magic: 5));
            });
            var turn = CastEnemy(b);
            Assert(turn.Hits.Length == 4 && turn.Final is { BlueSp: 5, RedSp: 7 });
            var drain = Duel((_, enemy) => enemy.Add(Status(222, "SkillPointBuff", 0, 1, 0, 0, 1, 2)));
            Assert(CastEnemy(drain).Final is { BlueSp: 0, RedSp: 9 });
        });
        check("即死前结算目标 SP 吸取，敌方自身回复与自身易伤同回合生效", () =>
        {
            var death = Duel((_, enemy) =>
            {
                enemy[0] = Status(223, "SkillPointBuff", 0, 5, 0, 0, 1, 5);
                enemy.Add(Status(224, "InstantDeath", 0, 0, 0, 0, 1));
            });
            var killed = CastEnemy(death);
            Assert(killed.Final is { BlueSp: 0, RedSp: 10 } && killed.Final.Units.Single(u => u.Id == 3).Hp == 0);
            var b = Duel((_, enemy) =>
            {
                enemy[0] = Status(225, "SkillPointBuff", 0, 15, 0, 2);
                enemy.Add(Status(226, "Vulnerable", 0, 0.5, 4, 2));
            }, enemyRange: 0);
            var result = CastEnemy(b);
            Assert(result.Final.RedSp == Math.Min(20, b.Rules.MaxSp) && result.Final.Buffs.Single().Target == 5);
            Turn Attack(Board board) => BattleSequence.Advance(b, board, 3, [new(3, 0, Normal: true)]);
            var baseDamage = Attack(result.Final with { Buffs = [] }).Hits[0].Value;
            Assert(Attack(result.Final).Hits[0].Value >= baseDamage * 1.5 - 1);
        });
        check("连锁数与连锁倍率区分来源，目标标记按技能顺序从本段或下段生效", () =>
        {
            Turn Case(bool before)
            {
                var b = Duel((_, enemy) =>
                {
                    enemy.Add(Status(227, "ChainBuff", 0, 1, 4, 2));
                    enemy.Insert(before ? 0 : 1, Status(228, "ChainBuff", 0, 2, 4, 0, 1));
                    enemy.Add(Status(229, "ChainBonusBuff", 0, 0.1, 4, 2));
                    enemy.Add(Status(230, "ChainBonusBuff", 0, 0.05, 4, 0, 1));
                });
                return CastEnemy(b with { Rules = b.Rules with { ChainRate = 0.1 } });
            }
            var early = Case(true);
            var late = Case(false);
            Assert(early.Hits[1].Value == 200 && late.Hits[1].Value == 150);
            Assert(early.Final.Units.Single(u => u.Id == 3).Chain == 16 &&
                late.Final.Units.Single(u => u.Id == 3).Chain == 14);
        });
        check("避开主目标仍受范围伤害，唯一存活目标可以被直接选中", () =>
        {
            var b = Duel((_, enemy) => enemy.Add(Status(231, "BuffParent", 0, 0, 4, 2, 6)));
            var board = CastEnemy(b).Final;
            var order = new Placement(3, 0, Normal: true);
            Assert(BattleSequence.Advance(b, board, 3, [order]).Hits[0].Target == 5);
            var other = b.Enemies[0] with { Id = 6, Cell = 1 };
            var attack = b.Friendly[0] with { Basic = b.Friendly[0].Basic! with { Range = 2, Radius = 1 } };
            b = b with { Enemies = [b.Enemies[0], other], Friendly = [attack] };
            var both = board with { Units = [.. board.Units, other] };
            var result = BattleSequence.Advance(b, both, 3, [order]);
            Assert(result.Hits.Select(h => h.Target).SequenceEqual([6, 5]));
        });
        check("无伤害的集火与沉默只施加给选中目标，不增加连锁", () =>
        {
            var b = Duel((_, enemy) =>
            {
                enemy[0] = Status(232, "BuffParent", 0, 0, 4, 0, 3);
                enemy.Add(Status(233, "BuffParent", 0, 0, 4, 0, 4));
            });
            b = b with { Allies = [b.Allies[0], b.Allies[0] with { Id = 4, Cell = 1 }] };
            var result = CastEnemy(b);
            Assert(result.Hits.Length == 0 && result.Final.Units.All(u => u.Chain == 0));
            Assert(result.Final.Buffs.Length == 2 && result.Final.Buffs.All(x => x.Target == 3) &&
                result.Final.Buffs.Single(x => x.Effect.Id == 233).Silence);
        });
        check("条件状态检查本次目标已有分组，主目标替换沉默，副目标保留易伤", () =>
        {
            var b = Duel((_, enemy) =>
            {
                var marker = Status(234, "BuffParent", 0, 0, 0, 2, 5);
                marker["ConditionAddBuffId"] = 235;
                marker["condition"] = JObject.FromObject(new { LogicalType = 0, BuffGroup = new[] { 100 } });
                marker["alternate"] = Status(235, "Vulnerable", 0, 0.5, 4, 2);
                enemy.Add(marker);
                var mark = Status(236, "Vulnerable", 0, 0.5, 4, 0);
                mark["ConditionAddBuffId"] = 237;
                mark["condition"] = JObject.FromObject(new { LogicalType = 0, MainTarget = 1 });
                mark["alternate"] = Status(237, "BuffParent", 0, 0, 4, 0, 4);
                enemy.Add(mark);
            });
            var s = b.Opposing[0] with { Range = 2, Radius = 1, Repeats = 1 };
            b = b with { Allies = [b.Allies[0], b.Allies[0] with { Id = 4, Cell = 1 }], Opposing = [s] };
            var buffs = CastEnemy(b).Final.Buffs;
            Assert(buffs.Length == 2 && buffs.Single(x => x.Target == 3).Silence &&
                buffs.Single(x => x.Target == 4).Effect.Id == 236);
            var active = new Buff(s.Hostile[0].Effect, 5, 5, 0);
            var resumed = BattleSequence.Resume(b, [active]);
            Assert(CastEnemy(resumed).Final.Buffs.Any(x => x.Effect.Id == 235 && x.Target == 5));
        });
        check("条件伤害用目标攻魔类型或计入本击增量后的连锁数切换", () =>
        {
            var b = Duel((_, enemy) =>
            {
                enemy[0]["ConditionAddBuffId"] = 238;
                enemy[0]["alternate"] = Status(238, "DotDamage", 4, 2, 0, 0);
                enemy[0]["condition"] = JObject.FromObject(new { LogicalType = 0, BuffGroup = Array.Empty<int>(),
                    AttackType = new[] { 1 }, ChainMore = 4, ChainMultiple = 0 });
                enemy.Add(Status(239, "ChainBuff", 0, 1, 4, 2));
            });
            Turn Case(bool magic) => CastEnemy(b with { Friendly = [b.Friendly[0] with { Magic = magic }] });
            var physical = Case(false);
            Assert(physical.Hits[0].Value == 100 && physical.Hits[1].Effect == 238 && Case(true).Hits[0].Value == 200);
        });
        check("敌方先强化全队再由下一个角色攻击，最大生命治疗立即生效并保留后续治疗", () =>
        {
            var data = Load("Dodge");
            var red = data["board"]!["red"]!["units"]!;
            var caster = red.Single(u => (int)u["id"]! == 5);
            caster["skill"]!["AttackRange"] = 6;
            var heal = Status(205, "Heal", 1, 0.2, 0, 1);
            heal["OwnerType"] = 1;
            var regen = Status(206, "Heal", 1, 0.1, 4, 1);
            regen["OwnerType"] = 1;
            caster["rules"]!["effects"] = new JArray(Status(207, "StatBuff", 3, 0.5, 4, 1), heal, regen);
            var b = BattleScenario.Extract(new JObject(), data, data).Encounter();
            b = b with
            {
                Enemies = b.Enemies.Where(u => u.Id is 5 or 6).Select(u => u with
                    { Hp = 500, MaxHp = 1000, Physical = 100, BasePhysical = 100, Element = 0 }).ToArray(),
                Opposing = b.Opposing.Where(s => s.Actor is 5 or 6).ToArray(),
                Allies = [b.Allies[0] with { Hp = 2000, MaxHp = 2000, Cell = 0, Defense = 0, Element = 0 }]
            };
            var board = BattleSequence.Initial(b) with { RedActions = b.Opposing.ToDictionary(s => s.Actor, s => s.Costume) };
            var reply = BattleSequence.EnemyTurn(b, board);
            Assert(reply.Steps[0].Board.Units.Single(u => u.Id == 6) is { Physical: 150, Hp: 700 });
            Assert(reply.Hits[0].Value == 37 && reply.Final.Units.Single(u => u.Id == 6).Hp == 800);
        });
        check("敌方复活按最大生命恢复，追加持续治疗，复活后不重复触发", () =>
        {
            var b = Duel((_, enemy) =>
            {
                var revival = Status(208, "Revival", 0, 0.5, 4, 2);
                revival["AddBuffId"] = 209;
                revival["revival"] = Status(209, "Heal", 1, 0.1, 4, 2);
                enemy.Add(revival);
            });
            b = b with { Enemies = [b.Enemies.Single() with { Hp = 1, Defense = 0 }] };
            var response = Respond(b);
            var attack = BattleSequence.Advance(b, response.Final, 3, [new(3, 0, Normal: true)]);
            Assert(attack.Hits[0].After == 0 && attack.Steps[0].Board.Units.Single(u => u.Id == 5).Hp == 1000);
            Assert(attack.Final.Units.Single(u => u.Id == 5).Hp == 1200);
            Assert(attack.Final.Buffs.All(x => x.Effect.Id != 208));
        });
        check("斜线、纵列与横排带斜角按主目标和边界保留命中顺序", () =>
        {
            var rules = new Rules(3, 12, 20, 1, 0.1, 50000);
            var actor = new Fighter(13, 1, 1000, 1000, 0, 0, 10, 10, 0, 0, 0, 0);
            var enemies = Enumerable.Range(0, 12).Select(i => actor with { Id = i + 1, Cell = i }).ToArray();
            int[] Cells(int range) => Simulator.Resolve(new Opening(rules, [actor], enemies, 0, 0,
                [new Move(13, true, false, new Effect(1, 3, 1), Range: range, Radius: 2)]))
                .Steps.Single().Targets.Select(id => id - 1).ToArray();
            Assert(Cells(9).SequenceEqual([4, 6]));
            Assert(Cells(10).SequenceEqual([4, 8]));
            Assert(Cells(11).SequenceEqual([4, 1]));
            Assert(Cells(17).SequenceEqual([4, 7, 3]));
            Assert(Cells(18).SequenceEqual([4, 7, 5]));
            Assert(Cells(22).SequenceEqual([4, 3, 5, 6, 7, 8, 9, 10, 11, 0, 1, 2]));
            Assert(Cells(23).SequenceEqual([4, 8, 0]));
            Assert(Cells(24).SequenceEqual([4, 6, 2]));
            Assert(Cells(26).SequenceEqual([4, 3, 5, 0, 2]));
            Assert(Cells(27).SequenceEqual([4, 7, 10, 3, 6, 9, 5, 8, 11]));
            Assert(Cells(31).SequenceEqual([4, 6, 8, 10]));
            Assert(Cells(33).SequenceEqual([4, 6, 7, 8, 9, 10, 11]));
            Assert(Cells(34).SequenceEqual([4, 5, 3, 6, 8, 0, 2]));
        });
        check("击退先命中再移到障碍前，碰撞按被推者最大生命计算，致死不移动", () =>
        {
            var b = Duel((_, enemy) =>
            {
                var push = Status(210, "KnockBack", 3, 0, 3, 0, 4, 0.25);
                enemy[0] = push;
            });
            var target = b.Allies.Single();
            b = b with
            {
                Allies = [target, target with { Id = 4, Cell = 6, MaxHp = 4000 }],
                Opposing = [b.Opposing.Single() with { Repeats = 1, Skip = false }]
            };
            Turn Push(long hp) => BattleSequence.EnemyTurn(b, BattleSequence.Initial(b) with
            {
                Units = [target with { Hp = hp }, b.Allies[1], b.Enemies.Single()],
                RedActions = new Dictionary<int, int> { [5] = b.Opposing.Single().Costume }
            });
            var reply = Push(2000);
            Assert(reply.Hits.Length == 2 && reply.Hits[1] is { Collision: true, Target: 4, Value: 500 });
            Assert(reply.Final.Units.Single(u => u.Id == 3).Cell == 3);
            var fatal = Push(1);
            Assert(fatal.Hits.Length == 1 && fatal.Final.Units.Single(u => u.Id == 3).Cell == 0);
        });
        check("存活物件击退后以新格为中心引爆，免疫击退时留在原格", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(525, "DotDamage", 4, 1, 0, 0));
            });
            var blast = b.Friendly[0] with { Actor = 6, Range = 5, Radius = 1, Repeats = 1, Magic = true };
            var item = b.Enemies[0] with { Id = 6, Cell = 4, Hp = 7, MaxHp = 7, OnDestroyed = blast };
            b = b with
            {
                Allies = [b.Allies[0], b.Allies[0] with { Id = 4, Cell = 4 }],
                Friendly = [b.Friendly[0], b.Friendly[0] with { Actor = 4, Range = 0, Repeats = 1, Skip = false }],
                Pushes = [new(3, false, false, new Effect(2011, 0, 1) { ClassType = "KnockBack", SubType = 4 }, 4, 1)],
                Enemies = [b.Enemies[0] with { Cell = 3 }, item]
            };
            Placement[] order = [new(3, 1), new(4, 4, true)];
            var moved = BattleSequence.Open(b, order);
            Assert(moved.Steps[0].Board.Units.Single(u => u.Id == 6) is { Cell: 7, Hp: 6 });
            Assert(moved.Hits.Any(h => h.Actor == 6 && h.Target == 5) && moved.Final.Units.All(u => u.Id != 6));
            var fixedItem = item with { Immunities = [new(null, "KnockBack", 0, 0)] };
            var blocked = BattleSequence.Open(b with { Enemies = [b.Enemies[0], fixedItem] }, order);
            Assert(blocked.Steps[0].Board.Units.Single(u => u.Id == 6) is { Cell: 4, Hp: 6 });
            Assert(blocked.Hits.All(h => h.Actor != 6));
        });
        check("物件退场时按周围目标生命治疗，沉默取消邻近敌人的预约并退回 SP", () =>
        {
            Turn Break(JObject effect)
            {
                var data = Load("Dodge");
                var item = data["board"]!["red"]!["units"]!.Single(u => (int)u["id"]! == 10);
                item["rules"]!["effects"] = new JArray(effect);
                item["skill"]!["AttackRange"] = 12;
                var b = BattleScenario.Extract(new JObject(), data, data).Encounter();
                var enemy = b.Enemies.Single(u => u.Id == 5) with { Cell = 4, Hp = 100, MaxHp = 500 };
                b = b with
                {
                    Allies = [b.Allies.Single(u => u.Id == 1)],
                    Enemies = [enemy, b.Enemies.Single(u => u.Id == 10) with { Cell = 1, Hp = 1 }],
                    Opposing = [b.Opposing.Single(s => s.Actor == 5)]
                };
                return BattleSequence.Open(b, [new(1, 1, Normal: true)]);
            }
            var heal = Status(211, "Heal", 1, 0.5, 0, 1);
            heal["OwnerType"] = 1;
            var healed = Break(heal);
            Assert(healed.Final.Units.Single(u => u.Id == 5).Hp == 350 && healed.Final.RedSp == 12);
            var silenced = Break(Status(212, "BuffParent", 0, 0, 8, 0, 4));
            Assert(silenced.RedActions[5] == 0 && silenced.Final.RedSp == 15 && silenced.Final.Buffs.Single().Silence);
        });
        check("可破坏物存活不阻止野外胜利", () =>
        {
            var data = Load("Destructible");
            var battle = BattleScenario.Extract(new JObject(), data, data).OpeningOnly(new());
            battle = battle with { Enemies = battle.Enemies.Where(u => u.Id is 6 or 9)
                .Select(u => u.Id == 6 ? u with { Hp = 1 } : u).ToArray() };
            var result = BattleSequence.Open(battle, [new(5, 0, Normal: true), new(1, 1, true),
                new(4, 3, true), new(2, 2, Normal: true), new(3, 4, Normal: true)]);
            Assert(result.Won && result.Final.Units.Single(u => u.Id == 9).Hp == 2880);
        });
        check("可破坏物不能掩盖敌人的出手顺序缺失", () =>
        {
            var data = Load("Destructible");
            data["board"]!["red"]!["order"]!.Last!.Remove();
            try { FieldPlan.Solve(data, default, new(), 1); }
            catch (InvalidDataException) { return; }
            throw new Exception("缺失出手单位未拒绝");
        });
    }
}
