using gamfs;
using Proto.Design.common;
using UnityEngine;
using UnityEngine.EventSystems;
using Currency = ὤὡὯὡὢὦὤὤὤὨὢ;
using FieldObjectType = ὪὢὭὧὭὨὯὪὬὩὧ;
using PlayerData = ὡὦὥὮὣὦὦὢὥὠὣ;

namespace Bd2Vacuum.Game;

internal sealed partial class GameReader
{
    private void ReadTravel(MapResourceState state)
    {
        var navigation = Singleton<QuestNavigationManager>.m_Instance;
        state.Navigating = navigation != null && navigation.ὤὠὡὬὤὫὧὮὮὨὮ;
        var pack = TravelPack();
        if (pack != null)
        {
            state.WaypointCost = pack.WaypointPriceUnitCount;
            state.PortalAffordable = PortalAffordable(pack);
            state.WaypointUses = !state.PortalAffordable ? 0 : pack.WaypointPriceUnitCount == 0 ? int.MaxValue :
                (int)Math.Min(int.MaxValue, PlayerData.ὮὨὤὩὫὩὨὤὡὥὮ.Gold / pack.WaypointPriceUnitCount);
        }

        var portal = Visible<WayPointUI>();
        state.PortalMode = portal != null && portal.ὯὦὢὧὨὬὥὨὫὢὣ > 0;
        state.WaypointMode = portal != null && !state.PortalMode;

        // 两种地图窗口均可翻页，预览页与人物所在的 MapId 分开记录。
        UIBase? page = portal != null ? portal : Visible<MapUI>();
        if (page == null || pack == null || Field(page, "_fieldMiniMap") is not FieldMiniMap map ||
            map.CurrentMap?.PackId != pack.Id) return;
        state.TravelPageId = map.CurrentMap.Id;
        var ids = (List<int>)Field(map, "_fieldMapIds")!;
        var disabled = portal == null ? null : Field(portal, "ὦὧὢὯὭὢὮὮὭὮὣ") as List<int>;
        state.TravelMapIds = ids.Where(id => disabled == null || !disabled.Contains(id)).ToArray();
    }

    internal static PackTable? TravelPack()
    {
        var pack = Singleton<PackManager>.m_Instance;
        var field = GameFieldManager.ὮὢὬὢὡὠὯὠὬὥὧ;
        if (pack == null || !pack.m_bInitialized || field == null || Singleton<RawDataManager>.m_Instance == null) return null;
        var row = pack.ὮὤὯὡὯὤὥὤὧὯὤ;
        return row != null && row.Id == pack.ὯὠὪὩὥὨὣὫὫὫὩ && row.Id == field.ὧὠὡὣὤὯὤὯὧὨὭ?.PackId ? row : null;
    }

    // 固定传送阵仅允许免费或余额足够的金币费用。
    private static bool PortalAffordable(PackTable pack)
    {
        var cost = pack.WaypointPriceUnitCount;
        return cost == 0 || cost > 0 && pack.WaypointPriceType == (int)Currency.Gold &&
            PlayerData.ὮὨὤὩὫὩὨὤὡὥὮ?.Gold >= cost;
    }

    private static bool UsableStation(WayPointController? station) =>
        station != null && station.isActiveAndEnabled && station.ὨὡὦὯὭὩὩὤὯὡὡ > 0 &&
        (station.ὥὮὯὥὧὭὬὬὧὬὩ <= 0 || ὠὬὣὮὡὩὬὡὭὧὩ.ὣὢὩὤὨὦὫὩὮὠὯ(station.ὥὮὯὥὧὭὬὬὧὬὩ));

    private bool StationMatches(WayPointController? station, int mapId) =>
        UsableStation(station) && WaypointMap(station!.ὨὡὦὯὭὩὩὤὯὡὡ) == mapId &&
        GameFieldManager.ὮὢὬὢὡὠὯὠὬὥὧ.GetWayPointController(station.ὨὡὦὯὭὩὩὤὯὡὡ) == station;

    private IEnumerable<KeyValuePair<string, GameObject>> TravelControls()
    {
        var controls = new Dictionary<string, GameObject>();
        void Add(string id, GameObject? target)
        {
            if (target == null || !target.activeInHierarchy) return;
            // 多个相互遮挡的图标可以展开同一列表，保留实际能命中的入口。
            if (controls.TryGetValue(id, out var previous) && Point(id, previous) is { } point && Ready(id, previous, point)) return;
            controls[id] = target;
        }

        var pack = TravelPack();
        var currentId = pack == null ? 0 : GameFieldManager.ὮὢὬὢὡὠὯὠὬὥὧ.ὧὠὡὣὤὯὤὯὧὨὭ.Id;
        var portal = Visible<WayPointUI>();
        // 两种界面共享 WayPointUI，只有固定传送阵能作为移动目标。
        if (Visible<WayPointMakePopupUI>() != null || portal != null && portal.ὯὦὢὧὨὬὥὨὫὢὣ > 0) return controls;
        var confirm = Visible<AutoMoveConfirmPopupUI>();
        if (confirm != null)
        {
            Add("map.move.cancel", GameObjectOf(Field(confirm, "_buttonCancel") as Component));
            if (pack != null && MoveDestination(confirm, pack.Id, currentId) is { } key)
                Add(key, GameObjectOf(Field(confirm, "_buttonOk") as Component));
            return controls;
        }
        UIBase? page = portal != null ? portal : Visible<MapUI>();
        if (page == null)
        {
            var field = Visible<GameFieldDefaultUI>();
            if (field == null || pack == null) return controls;
            // 其他模式也会显示离开按钮。按角色所在地图复核，不能使用地图窗口的预览页。
            if (ὥὬὣὤὭὪὭὧὢὧὬ.ὮὠὡὢὧὧὬὭὫὥὠ(currentId))
            {
                if (field.GetFieldMiniMap() is { } miniMap)
                    Add("map.hunt.exit:" + currentId, GameObjectOf(Field(miniMap, "_buttonExit") as Component));
                return controls;
            }
            Add("map.open", GameObjectOf(Field(field, "_buttonOpenMap") as Component));
            var navigation = Singleton<QuestNavigationManager>.m_Instance;
            if (navigation != null && navigation.ὤὠὡὬὤὫὧὮὮὨὮ && !(bool)Field(navigation, "ὠὤὣὠὣὦὫὣὯὣὮ")! &&
                Field(field, "_autoMoveInfo") is { } auto)
            {
                var type = (FieldObjectType)Field(navigation, "ὠὮὢὢὥὤὮὭὪὣὬ")!;
                int id = (int)Field(navigation, "ὣὦὤὢὧὨὪὣὮὨὪ")!;
                var cancel = GameObjectOf(Field(auto, "_cancelButton") as Component);
                if (type == FieldObjectType.Gate) Add($"map.gate.stop:{id}:{currentId}", cancel);
                else if (WalkMap(type, id, pack.Id) is > 0 and var goal) Add("map.nav.stop:" + goal, cancel);
            }
            // 交互键会在相邻 NPC、传送阵等对象之间切换，按键前重新核对实际绑定。
            var interaction = field.ὡὮὪὯὠὡὦὠὣὧὬ;
            if (interaction != null && PortalAffordable(pack) &&
                StationMatches(Field(interaction, "ὥὣὪὪὣὧὫὪὧὦὬ") as WayPointController, currentId))
                Add("map.waypoint.open:" + currentId, Field(interaction, "_btnInteraction") as GameObject);
            return controls;
        }
        var back = Field(page, "_objBackButton") as GameObject;
        Add("map.close", IsVisible(back) ? back : Field(page, "_objSubBackButton") as GameObject);
        if (pack == null || Field(page, "_fieldMiniMap") is not FieldMiniMap map || map.CurrentMap?.PackId != pack.Id)
            return controls;
        if (portal != null && !PortalAffordable(pack)) return controls;
        var disabled = portal == null ? null : Field(portal, "ὦὧὢὯὭὢὮὮὭὮὣ") as List<int>;
        var previous = map.ὬὢὢὨὡὫὯὭὢὧὠ();
        var next = map.ὮὨὥὣὢὪὧὥὥὨὣ();
        if (previous > 0 && disabled?.Contains(previous) != true) Add("map.prev", Field(page, "_objMapPrevButton") as GameObject);
        if (next > 0 && disabled?.Contains(next) != true) Add("map.next", Field(page, "_objMapNextButton") as GameObject);

        var mapId = map.CurrentMap.Id;
        if (portal != null)
        {
            if (disabled?.Contains(mapId) == true || mapId == currentId ||
                Field(portal, "ὤὠὯὫὦὡὫὣὤὦὠ") is not WayPointController source || !StationMatches(source, currentId) ||
                source.ὨὡὦὯὭὩὩὤὯὡὡ != (int)Field(portal, "ὢὪὤὮὪὨὫὦὤὧὮ")!) return controls;
            foreach (var icon in (List<FieldMinimapInteractableWayPointIcon>)Field(map, "_interactableWayPointIconList")!)
            {
                // 游戏按图标根节点接收点击，_objWayPointClickable 仅是可用特效。
                if (icon == null || !IsVisible(Field(icon, "_objWayPointClickable") as GameObject) ||
                    ExecuteEvents.GetEventHandler<IPointerClickHandler>(icon.gameObject) != icon.gameObject ||
                    WaypointMap((int)Field(icon, "ὮὣὩὦὥὮὡὢὦὥὯ")!) != mapId) continue;
                // 固定阵点选落点后立即扣费。
                Add("map.waypoint:" + mapId, icon.gameObject);
            }
        }
        else if (Field(map, "_mapUIAutoMoveList") is MapUIAutoMoveList list && list != null && list.gameObject.activeInHierarchy)
        {
            foreach (var item in (List<MiniMapAutoMoveItem>)Field(list, "ὨὮὯὦὡὢὧὮὭὨὤ")!)
            {
                if (item == null || !item.gameObject.activeInHierarchy || (bool)Field(item, "ὫὨὫὬὪὣὫὫὢὠὯ")! ||
                    (bool)Field(item, "ὢὠὣὢὬὥὫὯὧὩὮ")!) continue;
                var type = (FieldObjectType)Field(item, "ὫὤὢὠὧὩὢὧὭὠὠ")!;
                var id = (int)Field(item, "ὣὪὣὢὧὠὠὠὡὬὪ")!;
                var normal = Field(item, "_goNormal") as GameObject;
                var button = IsVisible(normal) ? normal : Field(item, "_goScout") as GameObject;
                if (mapId == currentId && type == FieldObjectType.Gate && GateKey(".pick", currentId, id) is { } key)
                    Add(key, button);
                else if ((mapId != currentId || type == FieldObjectType.WayPoint) && WalkMap(type, id, pack.Id) == mapId)
                    Add("map.move.pick:" + mapId, button);
            }
        }
        else
        {
            // 图标重叠时点击会展开列表，下一帧按实际列表项重新确认目的地。
            foreach (var icon in (List<FieldMinimapObjectIcon>)Field(map, "_fieldAutoMoveObjectIcons")!)
            {
                if (icon == null || !icon.gameObject.activeInHierarchy || icon.ὫὣὬὠὣὩὨὠὮὤὫ != null) continue;
                var move = icon.ὪὡὫὢὥὠὫὣὤὤὮ;
                if (mapId == currentId)
                    foreach (var item in move.Dependency)
                        if ((FieldObjectType)item.Type == FieldObjectType.Gate && GateKey("", currentId, item.Id) is { } key)
                            Add(key, Field(move, "_objRoot") as GameObject);
                if (!move.Dependency.Any(item => (mapId != currentId || (FieldObjectType)item.Type == FieldObjectType.WayPoint) &&
                    IconDestination(item, pack.Id) == mapId)) continue;
                Add("map.move:" + mapId, Field(move, "_objRoot") as GameObject);
            }
        }
        return controls;
    }

    private static int WaypointMap(int id)
    {
        if (id <= 0 || !PlayerData.ὦὨὣὮὣὣὤὩὤὭὠ(id)) return 0;
        var mapId = ὪὥὢὡὬὥὮὣὯὢὦ.ὯὢὠὦὥὠὡὯὣὠὥ(id)?.ὤὦὨὥὪὦὩὥὨὢὪ ?? 0;
        // 狩猎场的快捷列表会走独立传送流程，临时传送门也无法仅凭表项确定落点。
        return mapId > 0 && !ὥὬὣὤὭὪὭὧὢὧὬ.ὮὠὡὢὧὧὬὭὫὥὠ(mapId) ? mapId : 0;
    }

    private static int IconDestination(FieldMinimapObjectIcon.AutoMoveIcon icon, int packId)
    {
        var type = (FieldObjectType)icon.Type;
        if (type != FieldObjectType.Gate) return WalkMap(type, icon.Id, packId);
        var row = ὠὡὠὭὠὦὫὠὨὭὯ.ὤὬὩὨὢὭὮὭὬὭὢ(icon.Id, type);
        if (row == null || row.AvailableAutoMove == 0) return 0;
        return row.AutoMoveInsideNpcId > 0 ? WalkMap(FieldObjectType.NPC, row.AutoMoveInsideNpcId, packId) : 0;
    }

    private string? GateKey(string suffix, int currentId, int id)
    {
        var field = GameFieldManager.ὮὢὬὢὡὠὯὠὬὥὧ;
        if (mapObjectsPackId != field.ὧὠὡὣὤὯὤὯὧὨὭ.PackId ||
            field.ὠὭὪὭὡὪὠὣὫὯὧ?.Any(item => item != null && item.ὠὮὫὫὭὥὪὡὮὤὨ == id) == true) return null;
        var gate = mapObjects.FirstOrDefault(m => m.Id == currentId)?.Gates.FirstOrDefault(g => g.Id == id);
        if (gate == null) return null;
        int to = GateDestination(gate);
        if (to <= 0 || ActiveGate(field, id, to) == null) return null;
        var row = ὠὡὠὭὠὦὫὠὨὭὯ.ὤὬὩὨὢὭὮὭὬὭὢ(id, FieldObjectType.Gate);
        return row != null && row.AvailableAutoMove != 0 && row.AutoMoveInsideNpcId <= 0
            ? $"map.gate{suffix}:{currentId}:{id}:{to}" : null;
    }

    private static int WalkMap(FieldObjectType type, int id, int packId)
    {
        if (type == FieldObjectType.WayPoint) return WaypointMap(id);
        if (type != FieldObjectType.NPC || id <= 0) return 0;
        var npc = ὦὩὮὣὦὧὧὭὮὩὤ.ὭὯὦὤὠὩὬὠὥὬὯ(id);
        if (npc == null || npc.ὫὬὬὩὨὮὡὡὩὥὩ != packId || !PlayerData.ὢὫὯὣὬὫὡὣὤὤὫ(id)) return 0;
        var mapId = npc.ὫὢὧὭὨὠὠὦὥὬὦ;
        return mapId > 0 && !ὥὬὣὤὭὪὭὧὢὧὬ.ὮὠὡὢὧὧὬὭὫὥὠ(mapId) ? mapId : 0;
    }

    private string? MoveDestination(AutoMoveConfirmPopupUI popup, int packId, int currentId)
    {
        // 普通寻路和快速传送共用弹窗。只读两种地图点击回调捕获的目标，不调用回调。
        if ((AutoMoveConfirmPopupUI.ὧὪὦὣὡὫὬὯὫὥὨ)Field(popup, "ὣὧὮὧὯὦὦὯὣὯὬ")! !=
            AutoMoveConfirmPopupUI.ὧὪὦὣὡὫὬὯὫὥὨ.AutoMove) return null;
        var target = (Field(popup, "ὤὥὫὠὨὮὧὮὯὢὠ") as Action)?.Target;
        if (target == null || target.GetType().Name is not ("ὥὢὧὬὡὧὦὥὡὪὯ" or "ὨὠὣὮὯὥὫὮὦὠὣ")) return null;
        var type = (FieldObjectType)Field(target, "fieldObjectType")!;
        int id = (int)Field(target, "fieldObjectId")!;
        if (type == FieldObjectType.Gate) return GateKey(".confirm", currentId, id);
        var mapId = WalkMap(type, id, packId);
        return mapId > 0 && (mapId != currentId || type == FieldObjectType.WayPoint) ? "map.move.confirm:" + mapId : null;
    }
}
