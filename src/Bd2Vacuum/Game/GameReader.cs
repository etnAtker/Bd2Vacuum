using System.Reflection;
using Proto.Net;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using gamfs;

namespace Bd2Vacuum.Game;

internal sealed partial class GameReader
{
    private readonly Dictionary<string, FieldInfo> fields = new Dictionary<string, FieldInfo>();
    private readonly List<RaycastResult> hits = new List<RaycastResult>();
    private UIBase[] objects = Array.Empty<UIBase>();
    private StorySkipUI[] storyObjects = Array.Empty<StorySkipUI>();
    private float nextInventory;

    public GameFrame Read(IRoutine routine, bool directionKeys)
    {
        Inventory();
        var app = Singleton<AppManager>.m_Instance;
        var frame = new GameFrame
        {
            Sequence = Time.frameCount, Width = Screen.width, Height = Screen.height,
            Loading = app == null || app.IsActiveUILoading(), Blocked = IsBlocked(),
            VisibleUi = objects.Where(ui => ui != null && ui.gameObject.scene.IsValid() && ui.gameObject.activeInHierarchy)
                .Select(ui => ui.GetType().Name).Distinct().ToArray()
        };
        frame.Locate = id => Inspect(id, Resolve(id), frame.Loading);
        if (routine is MainStoryRoutine or MapResourceRoutine or TacticsRoutine or BattleSolverRoutine)
            frame.Battle = ReadBattle(Visible<BattleResultUI>());
        if (routine is MainStoryRoutine story)
        {
            frame.Quest = ReadQuest();
            frame.QuicklyQuest = ReadQuicklyQuest(Visible<QuicklyQuestUI>());
            if (story.UseBattleSolver && frame.Battle?.Playing == true && !frame.Loading && AccountDataReady())
                frame.Tactics = ReadSolverBattle(frame.Battle, allowTactics: false);
        }
        else if (!frame.Loading && AccountDataReady())
        {
            if (routine is TacticsRoutine tactics) frame.Tactics = ReadTactics(frame.Battle, tactics.UseOnlyCostume);
            if (routine is BattleSolverRoutine) frame.Tactics = ReadSolverBattle(frame.Battle, allowTactics: true);
            if (routine is FishingRoutine) frame.Fishing = ReadFishing();
            if (routine is EquipmentCollectionRoutine)
            {
                frame.EquipmentCollection = ReadEquipmentCollection();
                frame.EquipmentCrafting = ReadEquipmentCrafting();
                frame.LoadList = () =>
                {
                    foreach (var slot in RecipeSlots())
                        frame.Has("craft.recipe:" + ((ὯὮὥὡὩὯὦὯὭὡὤ)slot.ὩὠὬὬὭὣὪὣὭὦὪ).ὢὯὫὬὡὤὤὦὢὬὥ);
                };
            }
            if (routine is MapResourceRoutine && ReadMapResource() is { } map)
            {
                frame.MapResource = map;
                map.DirectionKeys = directionKeys;
                frame.ReadRoutes = () => LoadRoutes(map);
                frame.LoadList = () =>
                {
                    // 列表已完整枚举时，未渲染的章节不再逐个重扫整个场景。
                    frame.Locate = id => id.StartsWith("map.", StringComparison.Ordinal) ? null : Inspect(id, Resolve(id), false);
                    foreach (var pair in MapControls())
                        if (!frame.Ui.ContainsKey(pair.Key) && Inspect(pair.Key, pair.Value, false) is { } ui)
                            frame.Ui.Add(pair.Key, ui);
                };
            }
        }
        return frame;
    }

    internal void InspectControls(IRoutine routine, GameFrame frame)
    {
        string[] ids = routine switch
        {
            FishingRoutine => ["fishing.cast", "fishing.hook", "fishing.fight", "fishing.result", "fishing.level", "fishing.stamina"],
            EquipmentCollectionRoutine => ["craft.list", "craft.back", "craft.make", "craft.minimum", "craft.plus", "craft.minus", "craft.ten", "craft.result.close"],
            TacticsRoutine or BattleSolverRoutine => [],
            MapResourceRoutine => ["reward.close"],
            _ => ["field.quicklyQuest", "quicklyQuest.auto", "quicklyQuest.battle", "story.skip", "story.skipConfirm", "reward.close", "battle.auto", "battle.winExit"]
        };
        frame.ListControls();
        foreach (var id in ids) frame.Has(id);
    }

    private UiTarget? Inspect(string id, GameObject? target, bool loading)
    {
        if (target == null || !target.activeInHierarchy) return null;
        var ui = new UiTarget();
        if (Point(id, target) is not { } point) return ui;
        ui.X = point.x;
        ui.Y = Screen.height - point.y;
        if (UiTarget.IsScrollArea(id))
        {
            ui.Draggable = !loading && FindDragStart(id, target, Vector2.zero, out _, out _);
            return ui;
        }
        ui.Clickable = !loading && Ready(id, target, point);
        if (id.StartsWith("craft.recipe:", StringComparison.Ordinal))
            ui.Draggable = ui.Clickable && DragReceiver(id, target, point) != null;
        return ui;
    }

    private void Inventory()
    {
        if (Time.realtimeSinceStartup < nextInventory) return;
        objects = Resources.FindObjectsOfTypeAll<UIBase>();
        storyObjects = Resources.FindObjectsOfTypeAll<StorySkipUI>();
        nextInventory = Time.realtimeSinceStartup + 0.2f;
    }

    internal GameObject? Resolve(string id)
    {
        Inventory();
        if (id.StartsWith("map.", StringComparison.Ordinal))
            return MapControls().FirstOrDefault(pair => pair.Key == id).Value;
        if (id.StartsWith("tactics.", StringComparison.Ordinal)) return ResolveTactics(id);
        if (id.StartsWith("craft.", StringComparison.Ordinal)) return ResolveCraft(id);
        if (id.StartsWith("fishing.", StringComparison.Ordinal)) return ResolveFishing(id);
        var quick = Visible<QuicklyQuestUI>();
        return id switch
        {
            "field.quicklyQuest" => Child(GameObjectOf(Visible<GameFieldDefaultUI>()), "Button - QuicklyQuest"),
            "quicklyQuest.auto" => quick == null ? null : GameObjectOf(Field(quick, "_btnAuto") as Component),
            "quicklyQuest.battle" => quick == null ? null : GameObjectOf(Field(quick, "_btnBattle") as Component),
            "story.skip" => storyObjects.Where(ui => ui != null && ui.gameObject.scene.IsValid() && ui.gameObject.activeInHierarchy)
                .Select(ui => Child(ui.gameObject, "Button - Skip")).FirstOrDefault(obj => obj != null && obj.activeInHierarchy),
            "story.skipConfirm" => Child(GameObjectOf(Visible<StorySkipPopupUI>()), "Button - OKSingle"),
            "reward.close" => Child(GameObjectOf(Visible<RewardReceivePopupUI>()), "Button - background"),
            "battle.winExit" => Child(GameObjectOf(Visible<BattleResultUI>()), "Button - WinExit"),
            "battle.auto" => BattleChild("Button - Auto"),
            _ => throw new InvalidOperationException("未知控件：" + id)
        };
    }

    private GameObject? BattleChild(string name)
    {
        var battle = BattlePlayManager.ὮὢὬὢὡὠὯὠὬὥὧ;
        return battle == null ? null : Child(GameObjectOf(Field(battle, "_battleUI") as Component), name);
    }
    private T? Visible<T>() where T : UIBase => objects.OfType<T>().FirstOrDefault(ui => ui != null && ui.gameObject.scene.IsValid() && ui.gameObject.activeInHierarchy);
    // Unity 的已销毁对象通过重载 == 判空；?. 只检查托管引用，不能用于这些生命周期判断。
    private static GameObject? GameObjectOf(Component? component) => component == null ? null : component.gameObject;
    private static GameObject? Child(GameObject? owner, string name)
    {
        if (owner == null) return null;
        var transform = owner.GetComponentsInChildren<Transform>(true)
            .FirstOrDefault(item => item != null && item.name == name && item.gameObject.activeInHierarchy);
        return GameObjectOf(transform);
    }
    private static bool IsVisible(GameObject? obj) => obj != null && obj.activeInHierarchy;
    internal bool IsBlocked()
    {
        var app = Singleton<AppManager>.m_Instance;
        if (app == null) return true;
        return IsVisible(GameObjectOf(Field(app, "_indicatorUI") as Component)) ||
            IsVisible(Field(app, "_uiBlocker") as GameObject);
    }

    internal Vector2? Point(string id, GameObject target)
    {
        if (IsCell(id)) return GridPoint(target);
        // 奖励背景的几何中心被滚动列表占据，使用关闭提示区域作为落点。
        var anchor = id == "reward.close" ? Child(target, "Text - TouchInfo") :
            id == "craft.result.close" ? Child(target, "Text - TouchInfo") ?? target : target;
        if (UiTarget.IsScrollArea(id)) anchor = GameObjectOf(Viewport(target));
        if (id is "fishing.result" or "fishing.level") return PopupPoint(target);
        if (anchor == null) return null;
        var rect = anchor.transform as RectTransform;
        var canvas = anchor.GetComponentInParent<Canvas>();
        if (rect == null || canvas == null) return null;
        var world = rect.TransformPoint(rect.rect.center);
        return RectTransformUtility.WorldToScreenPoint(canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera, world);
    }

    internal bool Ready(string id, GameObject target, Vector2 point, GameAction? command = null)
    {
        if (id.StartsWith("map.slot:", StringComparison.Ordinal) || UiTarget.IsScrollArea(id)) return false;
        if (IsBlocked() || !target.activeInHierarchy) return false;
        if (id.StartsWith("fishing.", StringComparison.Ordinal) && !FishingReady(id, command)) return false;
        if (command?.Tactics != null && !TacticsCurrent(command.Tactics)) return false;
        if (IsCell(id)) return GridHit(target, point);
        var selectable = target.GetComponent<Selectable>();
        if (selectable != null && !selectable.IsInteractable()) return false;
        var onOff = target.GetComponent<ButtonOnOffComponent>();
        if (onOff != null && !onOff.IsOn()) return false;
        if (id == "craft.make")
        {
            var detail = Visible<EquipmentMakingUI>();
            if (detail == null || (bool)Field(detail, "ὨὫὥὭὪὢὢὡὡὪὮ")! ||
                ((CraftButton)Field(detail, "_craftButton")!).objDisableButton.activeInHierarchy) return false;
        }
        var quick = Visible<QuicklyQuestUI>();
        if (id.StartsWith("quicklyQuest.", StringComparison.Ordinal) && quick != null && (bool)Field(quick, "ὮὬὢὡὣὮὭὪὯὫὠ")!) return false;
        var hit = TopHit(point);
        if (hit == null || !hit.transform.IsChildOf(target.transform)) return false;
        if (id != "reward.close" && !id.StartsWith("map.", StringComparison.Ordinal) &&
            !id.StartsWith("fishing.", StringComparison.Ordinal)) return true;
        var receiver = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit);
        var expected = ExecuteEvents.GetEventHandler<IPointerClickHandler>(target);
        return expected != null && receiver == expected;
    }

    private static bool OnScreen(Vector2 point) => point.x >= 0 && point.y >= 0 && point.x < Screen.width && point.y < Screen.height;

    private GameObject? TopHit(Vector2 point)
    {
        if (EventSystem.current == null || !OnScreen(point)) return null;
        hits.Clear();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
        return hits.Count == 0 ? null : hits[0].gameObject;
    }
    private QuestState? ReadQuest()
    {
        var pack = Singleton<PackManager>.m_Instance;
        if (pack == null || !pack.m_bInitialized) return null;
        var quest = pack.GetCurrentPackQuest(ὤὢὨὧὠὮὧὪὥὪὣ.Main);
        var packId = pack.ὯὠὪὩὥὨὣὫὫὫὩ;
        // 新难度的首个任务尚未完成时，进度记录可能仍停留在上一难度。
        var level = quest == null ? ὠὬὣὮὡὩὬὡὭὧὩ.ὣὦὣὦὭὬὣὮὤὬὤ(packId) :
            ὠὬὣὮὡὩὬὡὭὧὩ.ὢὯὯὡὫὤὧὭὯὮὪ(packId, quest.QuestLevel);
        var dto = quest == null ? null : ὬὯὥὮὡὢὤὨὮὯὩ.ὫὠὪὤὩὥὣὭὯὭὦ(quest.Id);
        return new QuestState { PackId = packId, Difficulty = quest?.QuestLevel ?? level?.QuestLevel ?? 0,
            Id = quest?.Id, Complete = level?.IsLevelComplete == true,
            Kind = dto == null ? null : ((Define_QuestConditionType)dto.ὠὪὬὡὬὧὬὥὪὤὫ).ToString() };
    }
    private QuicklyQuestState? ReadQuicklyQuest(QuicklyQuestUI? ui)
    {
        if (ui == null) return null;
        var dto = ui.GetQuestDtoByIndex(ui.ὩὤὭὡὣὣὣὣὥὫὤ);
        var objective = Field(ui, "_txtQuestTitle") as TMP_Text;
        return new QuicklyQuestState { SelectedQuestId = dto?.ὦὬὫὠὩὦὯὠὦὢὫ,
            Difficulty = (int)ui.ὮὣὪὡὠὮὥὡὪὫὬ,
            Busy = (bool)Field(ui, "ὮὬὢὡὣὮὭὪὯὫὠ")!,
            Objective = objective == null ? "" : objective.text };
    }
    private BattleState? ReadBattle(BattleResultUI? result)
    {
        var battle = BattlePlayManager.ὮὢὬὢὡὠὯὠὬὥὧ;
        if (battle == null) return null;
        var playing = battle.ὮὡὭὬὠὤὡὩὦὧὡ;
        return new BattleState { Playing = playing, Started = battle.IsCompleteBattleStart,
            Auto = playing && battle.GetAutoBattleFlag(), Ended = playing && battle.IsBattleEnd(),
            Result = playing ? battle.GetBattleResultType().ToString() : null,
            WinVisible = result != null && IsVisible(Field(result, "_winObject") as GameObject),
            LoseVisible = result != null && IsVisible(Field(result, "_loseObject") as GameObject) };
    }
    internal object? Field(object owner, string name)
    {
        var key = owner.GetType().FullName + ":" + name;
        if (!fields.TryGetValue(key, out var field))
        {
            for (var type = owner.GetType(); type != null; type = type.BaseType)
            {
                field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null) break;
            }
            if (field == null) throw new MissingFieldException(owner.GetType().FullName, name);
            fields.Add(key, field);
        }
        return field.GetValue(owner);
    }
}
