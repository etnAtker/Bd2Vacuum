using Bd2Vacuum;
using Bd2Vacuum.Battle;

using Newtonsoft.Json.Linq;

internal static partial class FieldTests
{
    private static void TargetingTests(Action<string, Action> check)
    {
        static JObject Fixed(JObject data, int? cell)
        {
            var skill = (JObject)data["board"]!["red"]!["units"]!.Single(u => (int)u["id"]! == 5)["skill"]!;
            skill["MainTargetType"] = 1;
            skill["MainTargetValue"] = cell;
            return skill;
        }
        static JObject Conditional(JObject effect, object rule, JObject alternate)
        {
            effect["condition"] = JObject.FromObject(rule);
            effect["ConditionAddBuffId"] = alternate["Id"];
            effect["alternate"] = alternate;
            return effect;
        }
        check("固定格选敌忽略嘲讽，空格仍以该格为中心计算范围", () =>
        {
            var b = Duel((_, _) => { }, 0, data => Fixed(data, 1));
            var empty = Respond(b);
            Assert(empty.Steps.Single().Targets.SequenceEqual([0]) && empty.Hits.Length == 0);
            var area = CastEnemy(b with { Opposing = [b.Opposing[0] with { Range = 2, Radius = 1, Repeats = 1 }] });
            Assert(area.Steps.Single().Targets.SequenceEqual([0, 0, 3]) && area.Hits.Single().Target == 3);
            foreach (int? cell in new int?[] { null, -1, 12 })
            {
                try { Duel((_, _) => { }, 0, data => Fixed(data, cell)); }
                catch (NotSupportedException e) when (e.Message.Contains("固定选敌")) { continue; }
                throw new Exception("未拒绝无效的固定格");
            }
        });
        check("主目标集火与副目标易伤互斥，沉默替换只检查施放者的状态组", () =>
        {
            var b = Duel((_, enemy) =>
            {
                enemy.Add(Conditional(Status(801, "BuffParent", 0, 0, 4, 0, 3),
                    new { LogicalType = 0, SubTarget = 1 }, Status(802, "Vulnerable", 0, 1, 4, 0)));
                enemy.Add(Conditional(Status(803, "BuffParent", 0, 0, 4, 2, 4),
                    new { LogicalType = 0, BuffGroup = new[] { 2006 } }, Status(804, "StatBuff", 7, 1, 4, 2)));
            });
            var s = b.Opposing[0] with { Repeats = 1 };
            var first = CastEnemy(b with { Opposing = [s] }).Final;
            Assert(first.Buffs.Any(x => x.Effect.Id == 801 && x.Target == 3) &&
                first.Buffs.Any(x => x.Effect.Id == 803 && x.Target == 5 && x.Silence) &&
                !first.Buffs.Any(x => x.Effect.Id is 802 or 804));
            var other = CastEnemy(b with { Opposing = [s with { Range = 2, FixedCell = 1, Radius = 1 }] }).Final;
            Assert(other.Buffs.Any(x => x.Effect.Id == 802) && !other.Buffs.Any(x => x.Effect.Id == 801));
        });
        check("眩晕期间跳过整个行动，回合结束照常计时", () =>
        {
            var b = Duel((_, enemy) => enemy.Add(Status(805, "BuffParent", 0, 0, 2, 0, 1)));
            b = b with { Opposing = [b.Opposing[0] with { Repeats = 1 }] };
            var after = CastEnemy(b).Final;
            Assert(after.Buffs.Single(x => x.Effect.Id == 805).Elapsed == 1);
            var blocked = BattleSequence.Advance(b, after, 3, [new(3, 0, Normal: true)]);
            Assert(blocked.Steps.Length == 0 && blocked.Hits.Length == 0 && !blocked.Final.Buffs.Any(x => x.Effect.Id == 805));
        });
        check("死亡区域保留空格，主目标按条件承受直伤，禁用格跨回合倒计时", () =>
        {
            var b = Duel((_, enemy) => enemy[0] = Conditional(Status(806, "DeathZone", 0, 0, 3, 0),
                new { LogicalType = 0, MainTarget = 1 }, Status(807, "DotDamage", 4, 1, 0, 0)));
            b = b with { Opposing = [b.Opposing[0] with { Range = 2, Radius = 1, Repeats = 1 }] };
            var cast = CastEnemy(b);
            Assert(cast.Hits.Single().Effect == 807 && cast.Final.DeathCells.SequenceEqual([new DeathCell(1, 2)]));
            var after = BattleSequence.Advance(b, cast.Final, 3, [new(3, 0, Normal: true)]);
            Assert(after.Final.DeathCells.SequenceEqual([new DeathCell(1, 1)]));
            var end = BattleSequence.Advance(b, after.Final with { RedActions = new Dictionary<int, int> { [5] = 0 } }, 4, null);
            Assert(end.Final.DeathCells.Length == 0);
        });
        check("永久死亡区域覆盖偶数格并阻止再次布阵", () =>
        {
            var b = Duel((_, enemy) =>
            {
                var zone = Status(808, "DeathZone", 0, 0, 0, 0);
                zone["BuffCountType"] = 2;
                enemy[0] = zone;
            });
            b = b with { Opposing = [b.Opposing[0] with { Range = 28, Repeats = 1 }] };
            var cast = CastEnemy(b);
            Assert(cast.Final.Units.Single(u => u.Id == 3).Hp == 0 && cast.Hits.Length == 0);
            Assert(cast.Final.DeathCells.Select(z => z.Cell).SequenceEqual([0, 2, 4, 6, 8, 10]) &&
                cast.Final.DeathCells.All(z => z.Remaining == -1));
            var ready = b with { Rules = b.Rules with { DeathCells = cast.Final.DeathCells } };
            try { BattleSequence.Open(ready, [new(3, 0, true)]); }
            catch (NotSupportedException e) when (e.Message.Contains("死亡区域")) { return; }
            throw new Exception("未拒绝死亡区域布阵");
        });
        check("场地同时强化敌方并使我方全体易伤，重复施放只保留一组", () =>
        {
            var b = Duel((_, enemy) =>
            {
                var field = Status(809, "BattleAreaBuff", 0, 0, 0, 2);
                field["fields"] = JArray.FromObject(new[] {
                    new { TeamType = 1, effect = Status(810, "StatBuff", 4, 1, 10, 2) },
                    new { TeamType = 2, effect = Status(811, "Vulnerable", 0, 1, 10, 0) } });
                enemy.Add(field);
            });
            b = b with { Opposing = [b.Opposing[0] with { Repeats = 1 }] };
            var cast = CastEnemy(b);
            Assert(cast.Final.Units.Single(u => u.Id == 5).Magic == 200 &&
                cast.Final.Buffs.Single(x => x.Effect.Id == 811).Target == 3);
            var next = BattleSequence.Advance(b, cast.Final with { RedActions = new Dictionary<int, int> { [5] = b.Opposing[0].Costume } }, 4, null);
            Assert(next.Final.Buffs.Count(x => x.Effect.Id is 810 or 811) == 2);
        });
    }
}
