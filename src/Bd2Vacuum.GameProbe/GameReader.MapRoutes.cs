using System;
using System.Collections.Generic;
using System.Linq;
using Bd2Vacuum.Protocol;
using gamfs;
using Proto.Design.pack1;
using UnityEngine;
using UnityEngine.AI;
using FieldObjectType = ὤὧὭὥὫὬὫὡὧὧὮ;
using PlayerData = ὬὥὥὫὢὣὮὢὡὨὭ;

namespace Bd2Vacuum.GameProbe;

internal sealed partial class GameReader
{
    private NavMeshPath? walkPath;

    private static MapPoint PointOnMap(Vector3 position) => new() { X = position.x, Z = position.z };

    // MapTable.GateId 定义出发地图。两个候选落点由当前任务进度选择。
    private int GateDestination(FieldGateTable gate)
    {
        if (gate.Type == 1 || gate.ShowQuestId > 0 && !ὡὨὠὤὮὨὦὢὩὫὫ.ὣὩὧὡὣὭὣὡὨὭὢ(gate.ShowQuestId)) return 0;
        var to = gate.PositionQuestId > 0 && ὡὨὠὤὮὨὦὢὩὫὫ.ὣὩὧὡὣὭὣὡὨὭὢ(gate.PositionQuestId)
            ? gate.AfterMapId : gate.BeforeMapId;
        if (to <= 0 || !mapObjects.Any(m => m.Id == to && !m.IsHuntingGround)) return 0;
        if (gate.EnableCollectionId > 0 && ὦὨὯὢὨὯὣὫὯὨὪ.ὭὭὯὠὦὭὯὦὯὮὯ(to)?.MapType != 1 &&
            PlayerData.ὡὦὭὠὩὦὠὪὧὩὭ()?.ContainsKey(gate.EnableCollectionId) != true) return 0;
        return to;
    }

    private static GateSpotData? ActiveGate(GameFieldManager field, int id, int to)
    {
        var spot = field.ὡὦὣὫὯὦὪὮὣὡὢ?.FirstOrDefault(g => g != null && g.ὤὨὣὣὫὭὯὢὭὨὯ == id &&
            g.gameObject.activeInHierarchy && g.ὤὬὬὭὪὠὨὦὠὪὤ != null && g.ὤὬὬὭὪὠὨὦὠὪὤ.enabled);
        return spot != null && spot.ὪὦὤὭὢὯὣὭὫὬὬ != null && spot.ὢὯὤὥὡὮὬὬὩὨὣ == to ? spot : null;
    }

    private void ReadRoutes(GameFieldManager field, MapObjects map, MapResourceRow row, bool here)
    {
        row.MoveSpeed = map.Speed;
        if (here && field.ὭὭὬὣὠὡὯὢὭὠὬ.ὦὦὫὪὮὬὭὥὢὡὭ != null && field.ὭὭὬὣὠὡὯὢὭὠὬ.ὦὦὫὪὮὬὭὥὢὡὭ.ὯὥὮὢὥὯὢὨὭὪὧ > 0)
            row.MoveSpeed = field.ὭὭὬὣὠὡὯὢὭὠὬ.ὦὦὫὪὮὬὭὥὢὡὭ.ὯὥὮὢὥὯὢὨὭὪὧ;
        foreach (var id in map.Waypoints)
        {
            if (!PlayerData.ὣὧὬὨὡὡὩὨὪὠὥ(id)) continue;
            if (here)
            {
                var station = field.GetWayPointController(id);
                if (!UsableStation(station)) continue;
                row.WaypointPosition = PointOnMap(station.ὫὥὯὬὪὣὪὭὮὥὮ);
                row.WaypointPath = MeasureWalk(field, station.ὫὥὯὬὪὣὪὭὮὥὮ);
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
                exit.Position = PointOnMap(spot.ὫὥὯὬὪὣὪὭὮὥὮ);
                // 部分特殊出口随机出生，不能读取会消耗随机数的 MapPositionData 访问器。
                if (!(bool)Field(spot, "_isRandomSpawn")! && spot.ὪὫὯὮὣὢὬὢὬὦὫ is { } arrival)
                    exit.Arrival = PointOnMap(arrival.movePlayerPosition);
                exit.Path = MeasureWalk(field, spot.ὫὥὯὬὪὣὪὭὮὥὮ);
                if (ὦὠὦὨὩὬὡὬὢὯὯ.ὫὮὣὯὬὣὠὢὤὫὣ(gate.Id, FieldObjectType.Gate))
                {
                    var icon = ὦὠὦὨὩὬὡὬὢὯὯ.ὠὪὮὧὨὮὨὦὫὫὡ(gate.Id, FieldObjectType.Gate);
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
    private MapWalk? MeasureWalk(GameFieldManager field, Vector3 target)
    {
        var player = field.ὭὭὬὣὠὡὯὢὭὠὬ;
        if (player == null || player.ὦὦὫὪὮὬὭὥὢὡὭ == null) return null;
        var agent = player.ὦὦὫὪὮὬὭὥὢὡὭ.ὭὢὮὡὬὢὨὧὥὢὦ;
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
        return result;
    }

    // 虚拟键盘只允许在同一场景、同一可用出口、同一导航方向下短按。
    internal bool StepReady(InputCommand command, bool checkDirection)
    {
        var parts = command.Target?.Split(':');
        if (parts == null || parts.Length != 5 || parts[0] != "map.step" || string.IsNullOrEmpty(command.Key) ||
            !int.TryParse(parts[1], out int pack) || !int.TryParse(parts[2], out int from) ||
            !int.TryParse(parts[3], out int id) || !int.TryParse(parts[4], out int to) ||
            command.Width != Screen.width || command.Height != Screen.height || command.HoldMs > 500 ||
            mapObjectsPackId != pack || TravelPack()?.Id != pack || IsBlocked() ||
            Singleton<AppManager>.m_Instance.IsActiveUILoading() || ὨὡὨὩὪὩὦὯὣὩὣ.ὡὣὩὫὮὢὥὦὩὥὣ is not GameFieldDefaultUI ||
            Singleton<QuestNavigationManager>.m_Instance?.ὦὨὤὧὦὯὪὮὪὮὯ == true) return false;
        var field = GameFieldManager.ὦὣὨὬὯὭὭὦὧὢὡ;
        if (!field.ὪὢὯὦὦὤὯὢὦὤὫ || field.ὬὩὤὦὧὬὥὤὨὭὦ.Id != from || field.ὭὭὬὣὠὡὯὢὭὠὬ == null) return false;
        var gate = mapObjects.FirstOrDefault(m => m.Id == from)?.Gates.FirstOrDefault(g => g.Id == id);
        if (gate == null || to <= 0 || GateDestination(gate) != to) return false;
        var spot = ActiveGate(field, id, to);
        return spot != null && (!checkDirection || MeasureWalk(field, spot.ὫὥὯὬὪὣὪὭὮὥὮ)?.Direction() == command.Key);
    }
}
