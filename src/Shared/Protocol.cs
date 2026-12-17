using System;
using System.Collections.Generic;

namespace Bd2Vacuum.Protocol;

public static class ProtocolVersion
{
    public const int Current = 2;
}

// 桌面端与 Unity 插件共享模型，序列化分别使用源生成 System.Text.Json 和游戏自带 Newtonsoft.Json。
public sealed class Packet
{
    public int Version { get; set; } = ProtocolVersion.Current;
    public string Type { get; set; } = "";
    public long Id { get; set; }
    public Hello? Hello { get; set; }
    public Watch? Watch { get; set; }
    public Observation? State { get; set; }
    public InputCommand? Command { get; set; }
    public InputResult? Result { get; set; }
    public InputRecord? Input { get; set; }
    public string? Error { get; set; }
}

public sealed class Hello
{
    public int ProcessId { get; set; }
    public string PluginVersion { get; set; } = "";
    public string GameMvid { get; set; } = "";
    public string InputSystemVersion { get; set; } = "";
}

public sealed class Watch
{
    public string[] Topics { get; set; } = Array.Empty<string>();
    public string[] Targets { get; set; } = Array.Empty<string>();
}

public sealed class Observation
{
    public long Sequence { get; set; }
    public long UtcTicks { get; set; }
    public int Frame { get; set; }
    public bool Focused { get; set; }
    public bool Loading { get; set; }
    public bool Blocked { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string InputModule { get; set; } = "";
    public bool InputActive { get; set; }
    public bool VirtualMouseBound { get; set; }
    public bool VirtualKeyboardBound { get; set; }
    public string[] VisibleUi { get; set; } = Array.Empty<string>();
    public QuestState? Quest { get; set; }
    public QuicklyQuestState? QuicklyQuest { get; set; }
    public BattleState? Battle { get; set; }
    public EquipmentCollectionState? EquipmentCollection { get; set; }
    public EquipmentCraftingState? EquipmentCrafting { get; set; }
    public MapResourceState? MapResource { get; set; }
    public Dictionary<string, UiTarget> Ui { get; set; } = new Dictionary<string, UiTarget>();
}

public sealed class QuestState
{
    public int PackId { get; set; }
    public int Difficulty { get; set; }
    public int? Id { get; set; }
    public string? Kind { get; set; }
    public bool Complete { get; set; }
}

public sealed class QuicklyQuestState
{
    public int? SelectedQuestId { get; set; }
    public int Difficulty { get; set; }
    public bool Busy { get; set; }
    public string Objective { get; set; } = "";
}

public sealed class BattleState
{
    public bool Playing { get; set; }
    public bool Started { get; set; }
    public bool Auto { get; set; }
    public bool Ended { get; set; }
    public string? Result { get; set; }
    public bool WinVisible { get; set; }
    public bool LoseVisible { get; set; }
}

public sealed class EquipmentCollectionState
{
    public EquipmentCollectionEntry[] Entries { get; set; } = Array.Empty<EquipmentCollectionEntry>();
}

public sealed class EquipmentCollectionEntry
{
    public int CollectionId { get; set; }
    public int GroupId { get; set; }
    public int EquipmentId { get; set; }
    public string Name { get; set; } = "";
    public int Grade { get; set; }
    public int Quality { get; set; }
    public bool Collected { get; set; }
}

public sealed class EquipmentCraftingState
{
    public bool SelectVisible { get; set; }
    public bool DetailVisible { get; set; }
    public bool Busy { get; set; }
    public int? SelectedRecipeId { get; set; }
    public int Quantity { get; set; }
    public int MaxQuantity { get; set; }
    public int? CharacterId { get; set; }
    public int? TalentLevel { get; set; }
    public long Catalyst { get; set; }
    public string CatalystName { get; set; } = "";
    public int EquipmentCount { get; set; }
    public int EquipmentCapacity { get; set; }
    public int[] ListedRecipeIds { get; set; } = Array.Empty<int>();
    public EquipmentCraftRecipe[] Recipes { get; set; } = Array.Empty<EquipmentCraftRecipe>();
}

public sealed class EquipmentCraftRecipe
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int TalentLevel { get; set; }
    public int SortOrder { get; set; }
    public int? CatalystCost { get; set; }
    public int[] EquipmentIds { get; set; } = Array.Empty<int>();
    public EquipmentCraftMaterial[] Materials { get; set; } = Array.Empty<EquipmentCraftMaterial>();
}

public sealed class EquipmentCraftMaterial
{
    public int Type { get; set; }
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Required { get; set; }
    public int Owned { get; set; }
}

public sealed class MapResourceState
{
    public int PackId { get; set; }
    public int MapId { get; set; }
    public bool FieldVisible { get; set; }
    public bool Busy { get; set; }
    public bool SummaryReady { get; set; }
    public MapResourcePack[] Packs { get; set; } = Array.Empty<MapResourcePack>();
    public MapResourceRow[] Maps { get; set; } = Array.Empty<MapResourceRow>();
    public int ActiveBoxes { get; set; }
    public int ActiveSummon { get; set; }
    public int ActiveOverwhelm { get; set; }
    public long Catalyst { get; set; }
    public MapTalent[] Skills { get; set; } = Array.Empty<MapTalent>();
    public bool ResearchActive { get; set; }
    public bool SkillsOpen { get; set; }
    public bool SkillsHorizontal { get; set; }
    public int[] ListedCharacters { get; set; } = Array.Empty<int>();
    public int PackTab { get; set; } = -1;
    public int[] ListedPacks { get; set; } = Array.Empty<int>();
    public bool PacksHorizontal { get; set; }
    public int[] TravelMapIds { get; set; } = Array.Empty<int>();
    public int TravelPageId { get; set; }
    public bool Navigating { get; set; }
    public bool PortalMode { get; set; }
    public bool WaypointMode { get; set; }
    public int? WaypointCost { get; set; }
    public int WaypointCurrency { get; set; }
    public bool PortalAffordable { get; set; }
    public int? WaypointUses { get; set; }
    public bool? RoutesReady { get; set; }
    public bool DirectionKeys { get; set; }
}

public sealed class MapResourcePack
{
    public int PackId { get; set; }
    public int DisplayNumber { get; set; }
    public string Name { get; set; } = "";
    public int Tab { get; set; }
    public int? Boxes { get; set; }
    public int? Monsters { get; set; }
}

public sealed class MapResourceRow
{
    public int MapId { get; set; }
    public bool IsHuntingGround { get; set; }
    public bool HasWaypoint { get; set; }
    public MapPoint? WaypointPosition { get; set; }
    public MapWalk? WaypointPath { get; set; }
    public double MoveSpeed { get; set; }
    public MapGate[] Gates { get; set; } = Array.Empty<MapGate>();
    public string Name { get; set; } = "";
    public int Normal { get; set; }
    public int Hidden { get; set; }
    public int Summon { get; set; }
    public int Overwhelm { get; set; }
}

public sealed class MapGate
{
    public int Id { get; set; }
    public int To { get; set; }
    public MapPoint? Position { get; set; }
    public MapPoint? Arrival { get; set; }
    public bool AutoMove { get; set; }
    public MapWalk? Path { get; set; }
}

public sealed class MapPoint
{
    public float X { get; set; }
    public float Z { get; set; }
}

public sealed class MapWalk
{
    public float Length { get; set; }
    public float DeltaX { get; set; }
    public float DeltaZ { get; set; }

    // 游戏的方向输入沿世界坐标 X/Z。仅将到下个拐点的向量量化为八方向。
    public string Direction()
    {
        if (DeltaX == 0 && DeltaZ == 0) return "";
        return ((int)Math.Round(Math.Atan2(DeltaZ, DeltaX) * 4 / Math.PI) & 7) switch
        {
            0 => "D", 1 => "WD", 2 => "W", 3 => "WA", 4 => "A", 5 => "SA", 6 => "S", _ => "SD"
        };
    }
}

public sealed class MapTalent
{
    public int CharacterId { get; set; }
    public int GroupId { get; set; }
    public int Kind { get; set; }
    public string Name { get; set; } = "";
    public int Level { get; set; }
    public int Exp { get; set; }
    public int NeedExp { get; set; }
    public int Used { get; set; }
    public int Limit { get; set; }
    public int Cost { get; set; }
    public bool Available { get; set; }
}

public sealed class UiTarget
{
    public bool Clickable { get; set; }
    // 旧探针用 Clickable 表示列表可拖动，配方则从可点击的条目起拖。
    public bool? Draggable { get; set; }
    public static bool IsScrollArea(string id) => id is "map.packs.list" or "map.packs.tabs" or "map.skills.list" or "craft.list";
    public bool CanDrag() => Draggable ?? Clickable;
    // Unity 渲染区域物理像素，左上原点。输入端转换为 Unity 左下原点。
    public float X { get; set; }
    public float Y { get; set; }
}

public sealed class InputCommand
{
    public string Kind { get; set; } = "";
    public string? Target { get; set; }
    public string? Key { get; set; }
    public float DragX { get; set; }
    public float DragY { get; set; }
    public int HoldMs { get; set; } = 150;
    public int Width { get; set; }
    public int Height { get; set; }
}

public sealed class InputResult
{
    public bool Success { get; set; }
    public bool Interrupted { get; set; }
    public long AfterSequence { get; set; }
    public string? Error { get; set; }
}

public sealed class InputRecord
{
    public long Sequence { get; set; }
    public long UtcTicks { get; set; }
    public int Frame { get; set; }
    public string Source { get; set; } = "";
    public string Kind { get; set; } = "";
    public string? Target { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public long CommandId { get; set; }
}
