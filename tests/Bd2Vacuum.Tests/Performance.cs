using Bd2Vacuum;
using System.Diagnostics;
using static Bd2Vacuum.MapResourcePlanner;

internal static class Performance
{
    public static void Measure()
    {
        // 确定性的离线负载，不读取游戏。
        var rows = Enumerable.Range(1, 16).Select(id => new MapResourceRow
        {
            MapId = id, Normal = 1, MoveSpeed = 3,
            Gates = Enumerable.Range(1, 4).Select(n => new MapGate { Id = n, To = (id + n - 1) % 16 + 1 }).ToArray()
        }).ToArray();
        var state = new MapResourceState { Maps = rows, MapId = 1,
            Skills = [new() { Kind = Absorb, Available = true, Limit = 16 }] };
        var goals = rows.Skip(1).ToArray();
        var recipes = Enumerable.Range(1, 24).Select(id => new EquipmentCraftRecipe
        {
            Id = id, EquipmentIds = [id], CatalystCost = 1,
            Materials = [new() { Type = 1, Id = id % 6, Required = 3 }]
        }).ToArray();
        var missing = recipes.Select(r => new EquipmentCollectionEntry { EquipmentId = r.Id, Quality = 3 }).ToArray();
        var plan = new EquipmentCollectionPlan(24, 0, missing, [], recipes);
        var policy = new EquipmentBatchPolicy(5);
        Time("地图 16 图、每图 4 出口", () => MapRoutePlanner.Plan(state, goals, new HashSet<MapLeg>(), 150));
        Time("装备 24 配方、6 种材料", () => EquipmentCostEstimator.Estimate(plan, policy));
    }
    private static void Time(string name, Action action)
    {
        action();
        double[] times = new double[5];
        for (var i = 0; i < times.Length; i++)
        {
            var clock = Stopwatch.StartNew();
            action();
            times[i] = clock.Elapsed.TotalMilliseconds;
        }
        Array.Sort(times);
        Console.WriteLine($"{name}，5 次中位数 {times[2]:F1} ms");
    }
}
