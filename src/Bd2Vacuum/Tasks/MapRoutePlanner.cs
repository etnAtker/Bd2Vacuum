using System.Numerics;
using static Bd2Vacuum.MapResourcePlanner;

namespace Bd2Vacuum;

// 同一对地图可以有多个出口。GateId 为零专指已激活的固定阵。
public readonly record struct MapLeg(int From, int To, int GateId)
{
    public bool Station => GateId == 0;
}

public static class MapRoutePlanner
{
    private readonly record struct BudgetLeft(int Boxes, int Monsters, int Summons, int Transfers);
    private readonly record struct Node(MapLeg Entry, BigInteger Collected, BudgetLeft Left);
    private sealed record Visit(Node Node, MapPoint? Arrival, Visit? Previous, int Count);
    private readonly record struct Link(MapLeg Leg, MapPoint? Exit, MapPoint? Arrival, MapWalk? Path);

    // 每次只执行第一段。极大章节限制搜索空间，保留已找到的最大覆盖路线，到下一张图重新规划。
    private const int MaxStates = 16000;

    public static MapLeg[] Plan(MapResourceState state, MapResourceRow[] goals, ISet<MapLeg> blocked, int holdMs,
        CancellationToken token = default)
    {
        var maps = state.Maps.Where(m => !m.IsHuntingGround).ToDictionary(m => m.MapId);
        if (!maps.ContainsKey(state.MapId) || goals.Length == 0) return [];
        var targets = goals.Select((m, i) => (m.MapId, Flag: BigInteger.One << i))
            .ToDictionary(t => t.MapId, t => t.Flag);
        var stations = maps.Values.Where(m => m.HasWaypoint).ToArray();
        var links = maps.Values.ToDictionary(m => m.MapId, m => Departures(m).ToArray());

        IEnumerable<Link> Departures(MapResourceRow map)
        {
            foreach (var gate in map.Gates)
            {
                if (gate.Id <= 0 || map.MapId == gate.To || !maps.TryGetValue(gate.To, out var to)) continue;
                var leg = new MapLeg(map.MapId, to.MapId, gate.Id);
                if (blocked.Contains(leg)) continue;
                // 非当前场景没有真实出生点，仅在唯一反向出口已知时用其位置估算。
                var arrival = gate.Arrival;
                if (arrival == null)
                {
                    var reverse = to.Gates.Where(g => g.To == map.MapId).Take(2).ToArray();
                    if (reverse.Length == 1) arrival = reverse[0].Position;
                }
                yield return new(leg, gate.Position, arrival, gate.Path);
            }
            if (!map.HasWaypoint || !state.PortalAffordable || state.WaypointCost is not >= 0) yield break;
            foreach (var to in stations)
            {
                var leg = new MapLeg(map.MapId, to.MapId, 0);
                if (to.MapId != map.MapId && !blocked.Contains(leg))
                    yield return new(leg, map.WaypointPosition, to.WaypointPosition, map.WaypointPath);
            }
        }

        int Available(int kind) => state.Skills.Where(s => s.Kind == kind && s.Available && s.Cost <= state.Catalyst)
            .GroupBy(s => s.GroupId).Sum(g => Math.Max(0, g.Max(s => s.Limit) - g.Max(s => s.Used)));
        var transfers = state.WaypointUses;
        if (state.WaypointCost == 0 || transfers >= maps.Count * (goals.Length + 1)) transfers = int.MaxValue;
        var start = new Node(new(0, state.MapId, 0), 0,
            new(Available(Absorb), Available(Overwhelm), Available(Summon), transfers));
        var best = new Visit(start, null, null, 0);
        // Dijkstra 在「落点、已收集集合、剩余次数」上搜索。不要求返回起点，空图也能通行。
        // 同成本节点按入队顺序取出，保留所有入口。
        var queue = new SortedDictionary<(int Guards, int Changes, int Unknown, double Seconds, int Paid, int Order), Visit>();
        int serial = 0;
        var costs = new Dictionary<Node, (int Guards, int Changes, int Unknown, double Seconds, int Paid)> { [start] = default };
        queue.Add(default, best);
        while (queue.Count != 0)
        {
            token.ThrowIfCancellationRequested();
            var item = queue.First();
            queue.Remove(item.Key);
            var visit = item.Value;
            var cost = (item.Key.Guards, item.Key.Changes, item.Key.Unknown, item.Key.Seconds, item.Key.Paid);
            var node = visit.Node;
            if (cost != costs[node]) continue;
            if (visit.Count > best.Count) best = visit;
            if (best.Count == goals.Length) break;
            if (node.Left is { Boxes: 0, Monsters: 0, Summons: 0 }) continue;
            var map = maps[node.Entry.To];
            foreach (var link in links[map.MapId])
            {
                var leg = link.Leg;
                var left = node.Left;
                if (leg.Station)
                {
                    if (left.Transfers <= 0) continue;
                    if (left.Transfers != int.MaxValue) left = left with { Transfers = left.Transfers - 1 };
                }
                var collected = node.Collected;
                int count = visit.Count;
                if (targets.TryGetValue(leg.To, out var bit) && (collected & bit).IsZero)
                {
                    var target = maps[leg.To];
                    bool box = target.Normal + target.Hidden > 0 && left.Boxes > 0;
                    bool monster = target.Overwhelm != 0 && left.Monsters > 0;
                    bool summon = target.Summon > 0 && left.Summons > 0;
                    if (box || monster || summon)
                    {
                        if (box) left = left with { Boxes = left.Boxes - 1 };
                        if (monster) left = left with { Monsters = left.Monsters - 1 };
                        if (summon) left = left with { Summons = left.Summons - 1 };
                        collected |= bit;
                        count++;
                    }
                }

                double? distance = visit.Previous == null ? link.Path?.Length : null;
                if (distance == null && visit.Arrival is { } a && link.Exit is { } b)
                    distance = MapWalk.Distance(a.X - b.X, a.Z - b.Z);
                double? seconds = map.MoveSpeed > 0 ? distance / map.MoveSpeed : null;
                // 切图次数单列，缺测不虚构秒数。固定阵至少需要交互和选落点两次输入。
                // 只计本图可观测的守卫。折返本图走同一出口也要计入，避免绕圈。
                var guarded = map.MapId == state.MapId && link.Path?.GuardAt != null &&
                    (!state.DirectionKeys || link.Path.Detour == null);
                var nextCost = (cost.Guards + (guarded ? 1 : 0), cost.Changes + 1, cost.Unknown + (seconds == null ? 1 : 0),
                    cost.Seconds + (seconds ?? 0) + (leg.Station ? 2 * holdMs / 1000d : 0),
                    cost.Paid + (leg.Station && state.WaypointCost > 0 ? 1 : 0));
                var next = new Node(leg, collected, left);
                if (costs.TryGetValue(next, out var old) ? old.CompareTo(nextCost) <= 0 : costs.Count >= MaxStates) continue;
                costs[next] = nextCost;
                queue.Add((nextCost.Item1, nextCost.Item2, nextCost.Item3, nextCost.Item4, nextCost.Item5, ++serial),
                    new(next, link.Arrival, visit, count));
            }
        }

        var path = new List<MapLeg>();
        for (var item = best; item.Previous != null; item = item.Previous) path.Add(item.Node.Entry);
        path.Reverse();
        return path.ToArray();
    }
}
