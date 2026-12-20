using System.Reflection;
using gamfs;
using Proto.Design.common;
using Proto.Design.pack1;
using Proto.Net;
using BoxType = FieldRewardObjectController.ὬὮὢὮὢὫὧὯὪὤὢ;
using FieldData = ὪὥὯὫὧὤὫὨὯὫὮ;

namespace Bd2Vacuum.Game;

internal sealed partial class GameReader
{
    private sealed class MapObjects
    {
        public int Id;
        public string Name = "";
        public bool IsHuntingGround;
        public bool MissingMonster;
        public readonly List<(int Id, BoxType Type, int Total)> Groups = new();
        public readonly List<int> Summon = new();
        public readonly List<int> Overwhelm = new();
        public readonly List<int> Waypoints = new();
        public double Speed;
        public bool MissingGates;
        public readonly List<FieldGateTable> Gates = new();
        public readonly Dictionary<(ὧὩὮὩὩὬὢὬὫὣὢ Type, int Id), MapPoint> Positions = new();
    }

    private int mapObjectsPackId;
    private MapObjects[] mapObjects = Array.Empty<MapObjects>();

    // 只缓存章节布置。已取记录、怪物刷新时间和场景激活状态每次重新读取。
    private static MapObjects[]? LoadMapObjects(RawDataManager raw, int packId)
    {
        var ids = raw.GetMapTableIdsByPackId(packId);
        if (ids == null || ids.Count == 0) return null;
        var groups = raw.GetFieldRewardObjectGroupSummaryDicByPackId(packId);
        if (groups == null) return null;
        var byId = raw.CheckExistDataTableInDB(ὩὠὪὧὦὤὣὯὩὨὠ.DB_PACK, "FieldMonsterTable")
            ? raw.GetTableList<FieldMonsterTable>(ὩὠὪὧὦὤὣὯὩὨὠ.DB_PACK, "FieldMonsterTable", packId)?.ToDictionary(monster => monster.Id)
            : null;
        var hasScenes = raw.CheckExistDataTableInDB(ὩὠὪὧὦὤὣὯὩὨὠ.DB_FILED_OBJECT_SCENE, "FieldObjectSceneData", packId);
        var gates = raw.CheckExistDataTableInDB(ὩὠὪὧὦὤὣὯὩὨὠ.DB_PACK, "FieldGateTable")
            ? raw.GetTableList<FieldGateTable>(ὩὠὪὧὦὤὣὯὩὨὠ.DB_PACK, "FieldGateTable", packId)?.ToDictionary(g => g.Id)
            : null;
        var waypoints = ὩὫὫὫὭὯὭὯὫὡὦ.ὧὫὫὧὧὨὯὥὬὬὬ()
            ? raw.GetTableList<FieldWaypointTable>(ὩὠὪὧὦὤὣὯὩὨὠ.DB_PACK, "FieldWaypointTable", packId)?.ToLookup(w => w.MapId)
            : null;
        var result = new List<MapObjects>();
        foreach (var id in ids)
        {
            var map = raw.GetValueObject<MapTable>(ὩὠὪὧὦὤὣὯὩὨὠ.DB_COMMON, "MapTable", id);
            if (map == null || map.PackId != packId) return null;
            var objects = new MapObjects { Id = id, IsHuntingGround = ὭὣὩὮὦὡὬὩὥὮὠ.ὢὬὮὬὠὣὮὢὥὡὦ(id),
                Name = map.MapNameTextId > 0 ? ὢὦὢὥὣὭὤὩὯὬὨ.ὣὪὡὢὥὭὨὥὪὭὩ(map.MapNameTextId) : "" };
            result.Add(objects);
            objects.Speed = map.MaxSpeed;
            if (!objects.IsHuntingGround)
            {
                foreach (var gateId in map.GateId)
                {
                    if (gateId <= 0) continue;
                    if (gates != null && gates.TryGetValue(gateId, out var gate)) objects.Gates.Add(gate);
                    else objects.MissingGates = true;
                }
                if (hasScenes && !string.IsNullOrEmpty(map.MapScenePath))
                    foreach (var item in ὠὯὦὠὬὠὪὣὢὧὨ.ὩὫὩὯὯὮὫὫὨὦὤ(packId, map.MapScenePath))
                        if (item.ὬὣὠὪὫὤὯὦὧὭὧ is ὧὩὮὩὩὬὢὬὫὣὢ.Gate or ὧὩὮὩὩὬὢὬὫὣὢ.WayPoint)
                            objects.Positions[(item.ὬὣὠὪὫὤὯὦὧὭὧ, item.ὫὪὧὥὨὣὩὯὯὮὠ)] = PointOnMap(item.ὨὠὯὥὠὡὤὨὩὥὦ);
            }
            if (waypoints != null && !objects.IsHuntingGround)
                foreach (var waypoint in waypoints[id]) objects.Waypoints.Add(waypoint.Id);
            if (groups.TryGetValue(id, out var boxes))
                foreach (var box in boxes)
                {
                    var type = (BoxType)box.ὫὯὩὯὭὡὦὡὣὪὪ;
                    if (type is BoxType.NormalBox or BoxType.HiddenBox)
                        objects.Groups.Add((box.ὫὫὦὤὭὪὢὧὤὫὥ, type, box.ὬὥὬὮὦὤὪὠὠὧὭ));
                }
            if (!hasScenes) { objects.MissingMonster = true; continue; }
            foreach (var monsterId in raw.GetFieldObjectSceneTableIdsBySceneName(packId, map.MapScenePath, ὧὩὮὩὩὬὢὬὫὣὢ.Monster))
            {
                if (byId == null || !byId.TryGetValue(monsterId, out var monster))
                {
                    objects.MissingMonster = true;
                    continue;
                }
                var type = (Define_MonsterType)monster.Type;
                if (type == Define_MonsterType.MonsterFieldReward) objects.Summon.Add(monsterId);
                // 地图统计排除冲撞怪，实际制伏还会排除奖励怪和追逐怪。
                else if (monster.UseBattleSkip == 1 && monster.RegenId > 0 &&
                    type is not (Define_MonsterType.MonsterFieldRush or Define_MonsterType.MonsterFieldChase))
                    objects.Overwhelm.Add(monsterId);
            }
        }
        return result.ToArray();
    }

    private static int AvailableMonsters(List<int> ids, long now)
    {
        var available = 0;
        foreach (var id in ids)
        {
            var monster = FieldData.ὠὡὭὣὠὯὩὯὮὪὧ(id);
            // 尚未生成的记录不能证明已经收完。切图时可能只保留下一次刷新时间。
            if (monster == null)
            {
                if (FieldData.ὡὨὦὥὥὠὮὤὯὠὣ(id) > now) continue;
                return -1;
            }
            if (monster.ActiveFlag && monster.RespawnTime <= now) available++;
        }
        return available;
    }

    private bool OverwhelmPending(string name)
    {
        var key = typeof(FieldData).FullName + ":" + name;
        if (!fields.TryGetValue(key, out var field))
        {
            field = typeof(FieldData).GetField(name, BindingFlags.Static | BindingFlags.NonPublic)
                ?? throw new MissingFieldException(typeof(FieldData).FullName, name);
            fields.Add(key, field);
        }
        return ((Queue<ὭὫὪὯὨὥὮὡὯὠὣ>)field.GetValue(null)!).Count != 0;
    }

    // 当前决策确需出发或检查路段时才测量 NavMesh 路径。
    private void LoadRoutes(MapResourceState state)
    {
        var field = GameFieldManager.ὯὥὣὭὮὡὯὠὨὭὦ;
        if (field == null || mapObjectsPackId != state.PackId || state.Maps.Length != mapObjects.Length) return;
        for (int i = 0; i < state.Maps.Length; i++)
        {
            var row = state.Maps[i];
            if (!row.IsHuntingGround) ReadRoutes(field, mapObjects[i], row, row.MapId == state.MapId);
        }
    }

    private void ReadMapObjects(MapResourceState state, long now)
    {
        var field = GameFieldManager.ὯὥὣὭὮὡὯὠὨὭὦ;
        var raw = Singleton<RawDataManager>.m_Instance;
        if (field == null || !field.ὭὮὣὬὢὥὠὬὩὦὨ || field.ὮὮὧὧὩὤὯὥὢὦὤ?.PackId != state.PackId ||
            field.ὥὦὪὨὯὫὨὨὦὪὥ == null || field.ὪὠὢὯὮὪὪὬὫὧὣ == null ||
            raw == null || !raw.m_bInitialized) return;
        if (mapObjectsPackId != state.PackId)
        {
            var maps = LoadMapObjects(raw, state.PackId);
            if (maps == null) return;
            mapObjects = maps;
            mapObjectsPackId = state.PackId;
        }
        var current = mapObjects.FirstOrDefault(map => map.Id == state.MapId);
        if (current == null) return;

        var rows = new MapResourceRow[mapObjects.Length];
        state.RoutesReady = !mapObjects.Any(m => m.MissingGates);
        for (var i = 0; i < mapObjects.Length; i++)
        {
            var map = mapObjects[i];
            var row = new MapResourceRow { MapId = map.Id, Name = map.Name, IsHuntingGround = map.IsHuntingGround,
                Summon = map.MissingMonster ? -1 : AvailableMonsters(map.Summon, now),
                Overwhelm = map.MissingMonster ? -1 : AvailableMonsters(map.Overwhelm, now) };
            foreach (var group in map.Groups)
            {
                // 游戏的已取集合访问器会为缺失的组创建集合，先查存在性以保持观测只读。
                var taken = FieldData.ὭὮὯὥὪὡὯὠὠὡὪ(state.PackId, group.Id)
                    ? FieldData.ὥὮὬὮὧὠὡὧὦὩὬ(group.Id).Count : 0;
                if (taken > group.Total) return;
                if (group.Type == BoxType.NormalBox) row.Normal += group.Total - taken;
                else row.Hidden += group.Total - taken;
            }
            rows[i] = row;
        }

        // 施放时按当前场景可用目标复核，不能把其他地图的估算值当成可点击依据。
        foreach (var box in field.ὥὦὪὨὯὫὨὨὦὪὥ)
            if (box != null && box.gameObject.activeSelf && box.ὬὫὮὧὢὪὤὥὬὨὨ != null &&
                (BoxType)box.ὬὫὮὧὢὪὤὥὬὨὨ.ὧὦὠὮὥὫὢὭὫὭὫ is BoxType.NormalBox or BoxType.HiddenBox) state.ActiveBoxes++;
        foreach (var monster in field.ὪὠὢὯὮὪὪὬὫὧὣ)
        {
            if (monster == null || !monster.gameObject.activeSelf) continue;
            var id = monster.ὮὭὥὯὭὢὦὪὪὧὯ;
            if (monster.ὭὩὧὨὩὫὪὫὡὭὡ?.ὧὦὠὮὥὫὢὭὫὭὫ == (int)Define_MonsterType.MonsterFieldReward)
            {
                if (!monster.ὠὠὮὨὯὦὭὡὦὡὤ && FieldData.ὠὡὭὣὠὯὩὯὮὪὧ(id)?.RespawnTime < now) state.ActiveSummon++;
            }
            else if (monster.ὭὩὧὨὩὫὪὫὡὭὡ is { } data && data.ὩὬὮὫὢὫὦὪὥὧὫ > 0 &&
                (Define_MonsterType)data.ὧὦὠὮὥὫὢὭὫὭὫ is not (Define_MonsterType.MonsterFieldRush or Define_MonsterType.MonsterFieldChase) &&
                monster.gameObject.activeInHierarchy &&
                !monster.ὩὬὫὩὣὩὯὢὡὩὭ && !monster.IsBattlePlay() && monster.IsCanOverwhelm() &&
                (bool)Field(monster, "ὨὥὮὩὫὦὩὧὢὧὨ")! && (bool)Field(monster, "ὮὫὣὦὤὯὪὫὯὥὫ")!) state.ActiveOverwhelm++;
        }
        // 制伏先让场景怪物消失，随后才异步结算，待提交和等待结果的队列都要清空。
        state.Busy |= OverwhelmPending("ὬὯὮὮὡὣὢὧὧὬὬ") || OverwhelmPending("ὩὢὫὩὨὦὥὮὭὫὠ");
        state.Maps = rows;
    }
}
