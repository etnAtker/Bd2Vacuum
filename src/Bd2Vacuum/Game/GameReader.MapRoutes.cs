using gamfs;
using gamfs.Thread;
using Proto.Design.pack1;
using UnityEngine;
using UnityEngine.AI;
using FieldObjectType = ὪὢὭὧὭὨὯὪὬὩὧ;
using PlayerData = ὡὦὥὮὣὦὦὢὥὠὣ;

namespace Bd2Vacuum.Game;

internal sealed partial class GameReader
{
    private NavMeshPath? walkPath;

    private static MapPoint PointOnMap(Vector3 position) => new() { X = position.x, Z = position.z };

    // MapTable.GateId 定义出发地图。两个候选落点由当前任务进度选择。
    private int GateDestination(FieldGateTable gate)
    {
        if (gate.Type == 1 || gate.ShowQuestId > 0 && !ὠὬὣὮὡὩὬὡὭὧὩ.ὣὢὩὤὨὦὫὩὮὠὯ(gate.ShowQuestId)) return 0;
        var to = gate.PositionQuestId > 0 && ὠὬὣὮὡὩὬὡὭὧὩ.ὣὢὩὤὨὦὫὩὮὠὯ(gate.PositionQuestId)
            ? gate.AfterMapId : gate.BeforeMapId;
        if (to <= 0 || !mapObjects.Any(m => m.Id == to && !m.IsHuntingGround)) return 0;
        if (gate.EnableCollectionId > 0 && ὭὭὯὡὯὣὫὤὭὠὦ.ὦὫὧὧὤὮὦὯὨὥὮ(to)?.MapType != 1 &&
            PlayerData.ὤὫὯὭὦὣὨὮὤὮὨ()?.ContainsKey(gate.EnableCollectionId) != true) return 0;
        return to;
    }

    private static GateSpotData? ActiveGate(GameFieldManager field, int id, int to)
    {
        var spot = field.ὤὧὩὯὩὯὪὥὢὮὣ?.FirstOrDefault(g => g != null && g.ὨὡὦὯὭὩὩὤὯὡὡ == id &&
            g.gameObject.activeInHierarchy && g.ὣὣὩὯὤὥὡὦὡὦὦ != null && g.ὣὣὩὯὤὥὡὦὡὦὦ.enabled);
        return spot != null && spot.ὧὬὬὮὪὯὢὢὡὧὦ != null && spot.ὪὩὦὩὧὭὩὢὢὭὩ == to ? spot : null;
    }

    private void ReadRoutes(GameFieldManager field, MapObjects map, MapResourceRow row, bool here, Guard[] guards)
    {
        row.MoveSpeed = map.Speed;
        if (here && field.ὥὥὬὫὪὫὫὭὮὭὤ.ὣὯὦὭὫὫὨὤὮὭὯ != null && field.ὥὥὬὫὪὫὫὭὮὭὤ.ὣὯὦὭὫὫὨὤὮὭὯ.ὤὡὫὮὧὣὥὣὫὨὩ > 0)
            row.MoveSpeed = field.ὥὥὬὫὪὫὫὭὮὭὤ.ὣὯὦὭὫὫὨὤὮὭὯ.ὤὡὫὮὧὣὥὣὫὨὩ;
        foreach (var id in map.Waypoints)
        {
            if (!PlayerData.ὦὨὣὮὣὣὤὩὤὭὠ(id)) continue;
            if (here)
            {
                var station = field.GetWayPointController(id);
                if (!UsableStation(station)) continue;
                row.WaypointPosition = PointOnMap(station.ὪὮὣὮὥὥὦὯὭὦὤ);
                row.WaypointPath = MeasureWalk(field, station.ὪὮὣὮὥὥὦὯὭὦὤ, guards);
            }
            else if (map.Positions.TryGetValue((FieldObjectType.WayPoint, id), out var point))
                row.WaypointPosition = point;
            row.HasWaypoint = true;
            break;
        }
        var gates = new List<MapGate>();
        foreach (var gate in map.Gates)
        {
            int to = GateDestination(gate);
            if (to == 0 || to == map.Id) continue;
            var exit = new MapGate { Id = gate.Id, To = to };
            if (here)
            {
                var spot = ActiveGate(field, gate.Id, to);
                if (spot == null) continue;
                exit.Position = PointOnMap(spot.ὪὮὣὮὥὥὦὯὭὦὤ);
                // 部分特殊出口随机出生，不能读取会消耗随机数的 MapPositionData 访问器。
                if (!(bool)Field(spot, "_isRandomSpawn")! && spot.ὦὪὢὮὦὨὩὤὦὬὩ is { } arrival)
                    exit.Arrival = PointOnMap(arrival.movePlayerPosition);
                exit.Path = MeasureWalk(field, spot.ὪὮὣὮὥὥὦὯὭὦὤ, guards);
                if (ὠὡὠὭὠὦὫὠὨὭὯ.ὠὧὫὨὢὨὭὣὢὫὪ(gate.Id, FieldObjectType.Gate))
                {
                    var icon = ὠὡὠὭὠὦὫὠὨὭὯ.ὤὬὩὨὢὭὮὭὬὭὢ(gate.Id, FieldObjectType.Gate);
                    exit.AutoMove = icon != null && icon.AvailableAutoMove != 0 && icon.AutoMoveInsideNpcId <= 0 &&
                        !string.IsNullOrEmpty(icon.IconSpriteName);
                }
            }
            else if (map.Positions.TryGetValue((FieldObjectType.Gate, gate.Id), out var position))
                exit.Position = position;
            gates.Add(exit);
        }
        row.Gates = gates.ToArray();
    }

    // 独立计算路径，不修改角色的目的地、移动模式或游戏正在使用的导航路径。
    private MapWalk? MeasureWalk(GameFieldManager field, Vector3 target, Guard[] guards)
    {
        var player = field.ὥὥὬὫὪὫὫὭὮὭὤ;
        if (player == null || player.ὣὯὦὭὫὫὨὤὮὭὯ == null) return null;
        var agent = player.ὣὯὦὭὫὫὨὤὮὭὯ.ὦὬὦὪὣὦὦὮὡὨὤ;
        var mask = agent != null ? agent.areaMask :
            (1 << NavMesh.GetAreaFromName("Walkable")) | (1 << NavMesh.GetAreaFromName("QuestFloor"));
        var origin = player.transform.position;
        walkPath ??= new NavMeshPath();
        if (!NavMesh.SamplePosition(origin, out var start, 1f, mask) ||
            !NavMesh.SamplePosition(target, out var end, agent != null ? agent.height * 2f : 1f, mask) ||
            !NavMesh.CalculatePath(start.position, end.position, mask, walkPath) ||
            walkPath.status != NavMeshPathStatus.PathComplete) return null;
        var corners = walkPath.corners;
        var result = new MapWalk();
        var delta = target - origin;
        bool found = false;
        for (var i = 1; i < corners.Length; i++)
        {
            result.Length += Vector3.Distance(corners[i - 1], corners[i]);
            var next = corners[i] - origin;
            if (found || next.x * next.x + next.z * next.z < 0.01f) continue;
            delta = next;
            found = true;
        }
        result.DeltaX = delta.x;
        result.DeltaZ = delta.z;
        if (guards.Length > 0 && ScanGuards(corners, guards, result) is { } guard)
            result.Detour = FindDetour(guard, guards, start.position, end.position, mask);
        return result;
    }

    // 虚拟键盘只允许在同一场景、同一可用出口、同一导航方向下短按。
    internal bool StepReady(GameAction command, bool checkDirection)
    {
        var parts = command.Target?.Split(':');
        if (parts == null || parts.Length is not (5 or 6) || parts.Length == 6 && parts[5] != "detour" ||
            parts[0] != "map.step" || string.IsNullOrEmpty(command.Key) ||
            !int.TryParse(parts[1], out int pack) || !int.TryParse(parts[2], out int from) ||
            !int.TryParse(parts[3], out int id) || !int.TryParse(parts[4], out int to) ||
            command.Width != Screen.width || command.Height != Screen.height || command.HoldMs > 500 ||
            mapObjectsPackId != pack || TravelPack()?.Id != pack || IsBlocked() ||
            Singleton<AppManager>.m_Instance.IsActiveUILoading() || ὬὮὣὮὧὩὧὯὠὬὪ.ὯὢὣὤὥὮὨὪὯὮὪ is not GameFieldDefaultUI ||
            Singleton<QuestNavigationManager>.m_Instance?.ὤὠὡὬὤὫὧὮὮὨὮ == true ||
            Singleton<FieldEncountManager>.m_Instance?.ὯὭὩὥὯὥὥὠὡὡὪ == true) return false;
        var field = GameFieldManager.ὮὢὬὢὡὠὯὠὬὥὧ;
        if (!field.ὣὩὩὥὡὣὩὫὭὨὣ || field.ὧὠὡὣὤὯὤὯὧὨὭ.Id != from || field.ὥὥὬὫὪὫὫὭὮὭὤ == null) return false;
        var map = mapObjects.FirstOrDefault(m => m.Id == from);
        if (map == null || to <= 0) return false;
        Vector3 target;
        if (id == 0)
        {
            var station = map.Waypoints.Where(i => PlayerData.ὦὨὣὮὣὣὤὩὤὭὠ(i))
                .Select(i => field.GetWayPointController(i)).FirstOrDefault(UsableStation);
            if (station == null || !StationMatches(station, from)) return false;
            target = station.ὪὮὣὮὥὥὦὯὭὦὤ;
        }
        else
        {
            var gate = map.Gates.FirstOrDefault(g => g.Id == id);
            if (gate == null || GateDestination(gate) != to || ActiveGate(field, id, to) is not { } spot) return false;
            target = spot.ὪὮὣὮὥὥὦὯὭὦὤ;
        }
        if (!checkDirection) return true;
        if (field.ὨὢὧὢὠὣὢὧὨὫὢ == null) return false;
        var guards = ReadGuards(field);
        var path = MeasureWalk(field, target, guards);
        if ((parts.Length == 6 ? path?.Detour : path)?.Direction() != command.Key) return false;
        if (guards.Length == 0) return true;
        // 八方向短按可能偏离导航折线，按实际按键复查将要走过的一段。
        var player = field.ὥὥὬὫὪὫὫὭὮὭὤ;
        var speed = player.ὣὯὦὭὫὫὨὤὮὭὯ.ὤὡὫὮὧὣὥὣὫὨὩ;
        var direction = new Vector3(command.Key.Contains('D') ? 1 : command.Key.Contains('A') ? -1 : 0,
            0, command.Key.Contains('W') ? 1 : command.Key.Contains('S') ? -1 : 0);
        var start = player.transform.position;
        var end = start + direction.normalized * (float)((speed > 0 ? speed : map.Speed) * command.HoldMs / 1000);
        if (ScanGuards([start, end], guards) == null) return true;
        var timer = Singleton<TimerManager>.m_Instance;
        var manager = TalentSkillManager.ὮὢὬὢὡὠὯὠὬὥὧ;
        return timer != null && manager != null && StealthRemaining(manager, MapServerMilliseconds(timer)) > command.HoldMs;
    }
}
