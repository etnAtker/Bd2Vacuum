using static Bd2Vacuum.MapResourcePlanner;

namespace Bd2Vacuum;

// 一次任务推进中读取的业务值。控件首次使用时定位，动作分发时另行复核。
public sealed class GameFrame
{
    public long Sequence { get; set; }
    public bool Loading { get; set; }
    public bool Blocked { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string[] VisibleUi { get; set; } = Array.Empty<string>();
    public QuestState? Quest { get; set; }
    public QuicklyQuestState? QuicklyQuest { get; set; }
    internal TacticsState? Tactics { get; set; }
    public BattleState? Battle { get; set; }
    public EquipmentCollectionState? EquipmentCollection { get; set; }
    public EquipmentCraftingState? EquipmentCrafting { get; set; }
    public MapResourceState? MapResource { get; set; }
    public FishingState? Fishing { get; set; }
    public Dictionary<string, UiTarget> Ui { get; set; } = new();
    internal Func<string, UiTarget?>? Locate { get; set; }
    internal Action? LoadList { get; set; }
    internal Action? ReadRoutes { get; set; }

    public bool Has(string id) => TryTarget(id, out _);
    public bool TryTarget(string id, out UiTarget target)
    {
        if (Ui.TryGetValue(id, out target!)) return true;
        if (Locate?.Invoke(id) is not { } found) return false;
        Ui[id] = target = found;
        return true;
    }
    public Dictionary<string, UiTarget> ListControls()
    {
        LoadList?.Invoke();
        LoadList = null;
        return Ui;
    }
    public void EnsureRoutes()
    {
        ReadRoutes?.Invoke();
        ReadRoutes = null;
    }
}

public sealed class FishingState
{
    public int AreaId { get; set; }
    public string Phase { get; set; } = "";
    public bool Busy { get; set; }
    public int Count { get; set; }
    public int Capacity { get; set; }
    public FishingSaleState? Sale { get; set; }
    public bool CanCast { get; set; }
    public bool RequestPending { get; set; }
    public bool SupportsCastKey { get; set; }
    public float? HookProgress { get; set; }
    public string Zone { get; set; } = "";
    public float Needle { get; set; }
    public float NeedleSpeed { get; set; }
    public float WeakCenter { get; set; }
    public float WeakWidth { get; set; }
    public float NormalWidth { get; set; }
    public float ShrinkSpeed { get; set; }
    public bool NormalLocked { get; set; }
    public string? Distance { get; set; }
    public string? Seconds { get; set; }
    public string? CatchName { get; set; }
    public bool LevelUp { get; set; }
    public bool StaminaError { get; set; }

    public const float MinHookProgress = 0.25f;
    public static bool HookReady(float? progress, float target = MinHookProgress) =>
        progress is >= MinHookProgress and < 1f && progress >= target;

    // 顶点可能落在两帧之间。开始回落时结束本次蓄力，避免再等一整轮。
    public static bool ReleaseCharge(float current, float? previous, float target) =>
        current >= target || current < previous;

    // NetworkManager.OpenPacketErrorPopup 的文本编号为 100000 + FishingBiteEnd(504) × 100 + 2。
    public static bool IsStaminaError(string name, string? message) =>
        name == "ErrorMessagePopupUI(Clone)" && message?.EndsWith(", error:150402", StringComparison.Ordinal) == true;
}

public sealed class FishingSaleState
{
    public int Locked { get; set; }
    public bool InventoryOpen { get; set; }
    public bool ShopOpen { get; set; }
    public bool SellTab { get; set; }
    public bool Batch { get; set; }
    public bool AllSelected { get; set; }
    public int Selected { get; set; }
    public bool ConfirmOpen { get; set; }

    public bool ReadyToSell(int count) => !InventoryOpen && ShopOpen && SellTab && Batch && AllSelected &&
        Locked >= 0 && Selected > 0 && Selected <= count - Locked;
}

public sealed class FishingAim
{
    public const int DefaultMinPercent = 35, DefaultMaxPercent = 75;
    public const float DefaultMin = DefaultMinPercent / 100f, DefaultMax = DefaultMaxPercent / 100f;
    public float Min { get; set; }
    public float Max { get; set; }
    public float Target { get; set; }

    public static bool InRange(float value, float min = DefaultMin, float max = DefaultMax) =>
        min >= 0 && min < max && max <= 1 && value >= min && value <= max;
    public bool IsValid() => InRange(Target, Min, Max);

    // 从左向右量取区域比例。按运动方向判断是否到达目标，跨过整个允许区时不补按。
    public static bool Reached(float ratio, float target, float delta, float min = DefaultMin, float max = DefaultMax)
    {
        if (!InRange(ratio, min, max) || !InRange(target, min, max)) return false;
        if (delta > 0) return ratio >= target || ratio + delta > max;
        if (delta < 0) return ratio <= target || ratio + delta < min;
        return ratio == target;
    }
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

internal enum CollectibleKind { Normal, Special, Chest }
internal enum ResearchOutline { Other, Idle, Off, On }

internal static class Collectible
{
    // MapUI.GetOnceRewardInfos 同时统计收藏品和纯道具奖励。
    public static bool Uncollected(int collectionId, int rewardType, bool researched) =>
        !researched && (collectionId != 0 || rewardType != 0);

    public static bool NativeHighlight(bool special, bool nearby, bool detected) => special ? detected : nearby;

    public static bool CanSwitchOutline(bool show, bool owned, ResearchOutline current, bool transitioning)
    {
        if (transitioning) return false;
        return current switch
        {
            ResearchOutline.Idle or ResearchOutline.Off => show,
            ResearchOutline.On => !show && owned,
            _ => false
        };
    }

    public static bool CanRestorePlayer(int placed, int current, int layer) =>
        placed > 0 && current == placed && layer == placed - 1;

    public static bool Unopened(bool once, bool available, bool opening) => once && available && !opening;

    public static bool CurrentPage(int pack, int map, int previewPack, int previewMap) =>
        pack == previewPack && map == previewMap;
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
    public long StealthMs { get; set; }
    public bool HasGuards { get; set; }
    public bool Expelling { get; set; }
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
    public bool PortalAffordable { get; set; }
    public int WaypointUses { get; set; }
    public bool RoutesReady { get; set; }
    public bool DirectionKeys { get; set; }

    internal string StatusBarText()
    {
        string Count(int kind)
        {
            var (remaining, limit) = Budget(this, kind);
            return $"{Label(kind)} {remaining}/{limit}";
        }

        var chapter = Packs.FirstOrDefault(p => p.PackId == PackId)?.ShortLabel ?? $"章节 ID {PackId}";
        return $"{chapter} · {Count(Overwhelm)} · {Count(Absorb)} · {Count(Summon)}";
    }
}

public sealed class MapResourcePack
{
    public int PackId { get; set; }
    public int DisplayNumber { get; set; }
    public string Name { get; set; } = "";
    public int Tab { get; set; }
    public int? Boxes { get; set; }
    public int? Monsters { get; set; }

    public string Label => string.IsNullOrEmpty(Name) ? ShortLabel : $"{ShortLabel} · {Name}";

    internal string ShortLabel
    {
        get
        {
            var category = Tab switch { 2 => "大师", 3 => "主线", 4 => "角色", 7 => "活动", _ => "章节" };
            if (Tab is 2 or 3 or 4 && DisplayNumber > 0) category += $" {DisplayNumber}";
            return category;
        }
    }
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

// 遭遇距离独立于视野，背对玩家也可能触发近身遣返。
internal readonly record struct GuardRange(double Sight, double SightCos, double Contact, double ContactCos)
{
    public double Radius => Math.Max(Sight, Contact);
    public bool Sees(double distance, double facing) => distance < Sight && facing > SightCos;
    public bool Reaches(double distance, double facing) => distance < Contact && facing > ContactCos;
}

public sealed class MapWalk
{
    public static double Distance(double x, double z) => Math.Sqrt(x * x + z * z);

    public float Length { get; set; }
    public float DeltaX { get; set; }
    public float DeltaZ { get; set; }
    public float? GuardAt { get; set; }
    public float GuardEnd { get; set; }
    public float? GuardNear { get; set; }
    public MapWalk? Detour { get; set; }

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
    public bool Draggable { get; set; }
    public static bool IsScrollArea(string id) => id is "map.packs.list" or "map.packs.tabs" or "map.skills.list" or "craft.list";
    // Unity 渲染区域物理像素，左上原点。输入端转换为 Unity 左下原点。
    public float X { get; set; }
    public float Y { get; set; }
}

public sealed class GameAction
{
    public string Kind { get; set; } = "";
    public string? Target { get; set; }
    internal TacticsState? Tactics { get; set; }
    internal string? Destination { get; set; }
    public string? Key { get; set; }
    public float DragX { get; set; }
    public float DragY { get; set; }
    public int HoldMs { get; set; } = 150;
    // 条件输入的 HoldMs 为上限。长按按读数松开，按键在指定区域内触发一次。
    public float? ReleaseAt { get; set; }
    public string[]? PressOn { get; set; }
    public float? AimRatio { get; set; }
    public FishingAim? WeakAim { get; set; }
    public int? SellCount { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }

    public bool ValidFishingKey() => Kind == "key" && Key == "Space" && (Target switch
    {
        "fishing.cast" => ReleaseAt is >= 0 and <= 1 && PressOn == null && AimRatio == null && WeakAim == null,
        "fishing.fight" => ReleaseAt == null && PressOn is { Length: > 0 } &&
            (AimRatio == null || FishingAim.InRange(AimRatio.Value)) &&
            (WeakAim == null || WeakAim.IsValid() && Array.IndexOf(PressOn, "weak") >= 0),
        _ => false
    });

    public bool AimReached(string zone, float ratio, float delta) =>
        zone == "weak" && WeakAim is { } weak
            ? FishingAim.Reached(ratio, weak.Target, delta, weak.Min, weak.Max)
            : FishingAim.Reached(ratio, AimRatio ?? 0.55f, delta);
}
