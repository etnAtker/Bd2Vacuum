using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Proto.Net;
using Bd2Vacuum.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using gamfs;

namespace Bd2Vacuum.GameProbe;

internal sealed partial class GameReader
{
    private readonly Dictionary<string, FieldInfo> fields = new Dictionary<string, FieldInfo>();
    private readonly List<RaycastResult> hits = new List<RaycastResult>();
    private UIBase[] objects = Array.Empty<UIBase>();
    private StorySkipUI[] storyObjects = Array.Empty<StorySkipUI>();
    private float nextInventory;

    public Observation Capture(Watch watch)
    {
        Inventory();
        var visible = objects.Where(ui => ui != null && ui.gameObject.scene.IsValid() && ui.gameObject.activeInHierarchy).ToArray();
        var events = EventSystem.current;
        var module = events == null ? null : events.currentInputModule;
        var app = Singleton<AppManager>.m_Instance;
        var state = new Observation
        {
            Focused = Application.isFocused, Width = Screen.width, Height = Screen.height,
            InputModule = module == null ? "" : module.GetType().FullName ?? "",
            Loading = app == null || app.IsActiveUILoading(),
            Blocked = IsBlocked(),
            VisibleUi = visible.Select(ui => ui.GetType().Name).Distinct().OrderBy(name => name, StringComparer.Ordinal).ToArray()
        };
        if (watch.Topics.Contains("quest")) state.Quest = ReadQuest();
        if (watch.Topics.Contains("quicklyQuest")) state.QuicklyQuest = ReadQuicklyQuest(visible.OfType<QuicklyQuestUI>().FirstOrDefault());
        if (watch.Topics.Contains("battle")) state.Battle = ReadBattle(visible.OfType<BattleResultUI>().FirstOrDefault());
        if (watch.Topics.Contains("fishing") && !state.Loading && AccountDataReady())
        {
            state.Fishing = ReadFishing();
            if (state.Fishing?.Sale is { } sale) ObserveFishingSale(state, sale);
        }
        if ((watch.Topics.Contains("equipmentCollection") || watch.Topics.Contains("equipmentCrafting")) &&
            !state.Loading && AccountDataReady())
        {
            if (watch.Topics.Contains("equipmentCollection")) state.EquipmentCollection = ReadEquipmentCollection();
            if (watch.Topics.Contains("equipmentCrafting")) state.EquipmentCrafting = ReadEquipmentCrafting();
        }
        if (watch.Topics.Contains("mapResource") && !state.Loading && AccountDataReady())
        {
            state.MapResource = ReadMapResource();
            if (state.MapResource != null && watch.Targets.Contains("map.controls"))
                foreach (var pair in MapControls())
                    if (!state.Ui.ContainsKey(pair.Key)) ObserveTarget(state, pair.Key, pair.Value);
        }
        var targetIds = watch.Targets.Where(id => id != "craft.recipes" && id != "map.controls");
        if (watch.Targets.Contains("craft.recipes"))
            targetIds = targetIds.Concat(RecipeSlots().Select(slot => "craft.recipe:" +
                ((ὡὤὧὣὭὠὢὫὠὥὩ)slot.ὧὥὢὪὪὯὣὥὨὠὪ).ὩὭὠὭὠὠὫὯὮὢὭ));
        foreach (var id in targetIds.Distinct())
            ObserveTarget(state, id, Resolve(id));
        return state;
    }

    private void ObserveTarget(Observation state, string id, GameObject? target)
    {
        if (target == null || !target.activeInHierarchy) return;
        var point = Point(id, target);
        var ui = new UiTarget();
        state.Ui[id] = ui;
        if (point == null) return;
        ui.X = point.Value.x;
        ui.Y = Screen.height - point.Value.y;
        if (UiTarget.IsScrollArea(id))
        {
            // 列表坐标始终是视口中心，拖动起点单独查找。保留旧桌面端的可操作标记。
            ui.Clickable = !state.Loading && FindDragStart(id, target, Vector2.zero, out _, out _);
            ui.Draggable = ui.Clickable;
            return;
        }
        ui.Clickable = !state.Loading && Ready(id, target, point.Value);
        if (id.StartsWith("craft.recipe:", StringComparison.Ordinal))
            ui.Draggable = ui.Clickable && DragReceiver(id, target, point.Value) != null;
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
        if (id == "map.controls") return null;
        if (id.StartsWith("map.", StringComparison.Ordinal))
            return MapControls().FirstOrDefault(pair => pair.Key == id).Value;
        if (id.StartsWith("craft.", StringComparison.Ordinal)) return ResolveCraft(id);
        if (id.StartsWith("fishing.", StringComparison.Ordinal)) return ResolveFishing(id);
        var quick = Visible<QuicklyQuestUI>();
        return id switch
        {
            "field.quicklyQuest" => Child(GameObjectOf(Visible<GameFieldDefaultUI>()), "Button - QuicklyQuest"),
            "quicklyQuest.auto" => quick == null ? null : GameObjectOf(Field(quick, "_btnAuto") as Component),
            "quicklyQuest.battle" => quick == null ? null : GameObjectOf(Field(quick, "_btnBattle") as Component),
            "quicklyQuest.back" => Child(GameObjectOf(quick), "Button - Back"),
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
        var battle = BattlePlayManager.ὯὥὣὭὮὡὯὠὨὭὦ;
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

    internal bool Ready(string id, GameObject target, Vector2 point, InputCommand? command = null)
    {
        if (id.StartsWith("map.slot:", StringComparison.Ordinal) || UiTarget.IsScrollArea(id)) return false;
        if (IsBlocked() || !target.activeInHierarchy) return false;
        if (id.StartsWith("fishing.", StringComparison.Ordinal) && !FishingReady(id, command)) return false;
        var selectable = target.GetComponent<Selectable>();
        if (selectable != null && !selectable.IsInteractable()) return false;
        var onOff = target.GetComponent<ButtonOnOffComponent>();
        if (onOff != null && !onOff.IsOn()) return false;
        if (id == "craft.make")
        {
            var detail = Visible<EquipmentMakingUI>();
            if (detail == null || (bool)Field(detail, "ὮὡὭὧὠὪὡὠὬὭὨ")! ||
                ((CraftButton)Field(detail, "_craftButton")!).objDisableButton.activeInHierarchy) return false;
        }
        var quick = Visible<QuicklyQuestUI>();
        if (id.StartsWith("quicklyQuest.", StringComparison.Ordinal) && quick != null && (bool)Field(quick, "ὠὪὧὬὢὣὤὡὤὫὥ")!) return false;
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
    internal string? Hit(Vector2 point)
    {
        var hit = TopHit(point);
        return hit == null ? null : Path(hit.transform);
    }
    internal static string Path(Transform transform)
    {
        var parts = new List<string>();
        for (var item = transform; item != null; item = item.parent) parts.Add(item.name);
        parts.Reverse(); return string.Join("/", parts);
    }
    private QuestState? ReadQuest()
    {
        var pack = Singleton<PackManager>.m_Instance;
        if (pack == null || !pack.m_bInitialized) return null;
        var quest = pack.GetCurrentPackQuest(ὡὠὮὨὢὣὣὡὠὢὡ.Main);
        var packId = pack.ὬὣὧὪὥὡὨὮὣὫὬ;
        // 新难度的首个任务尚未完成时，进度记录可能仍停留在上一难度。
        var level = quest == null ? ὫὤὬὮὡὣὯὮὮὩὮ.ὧὭὨὬὥὩὡὠὠὮὥ(packId) :
            ὫὤὬὮὡὣὯὮὮὩὮ.ὭὮὯὧὥὡὪὬὢὨὦ(packId, quest.QuestLevel);
        var dto = quest == null ? null : ὯὨὨὨὬὪὦὩὡὬὮ.ὯὯὥὪὥὩὨὯὮὤὠ(quest.Id);
        return new QuestState { PackId = packId, Difficulty = quest?.QuestLevel ?? level?.QuestLevel ?? 0,
            Id = quest?.Id, Complete = level?.IsLevelComplete == true,
            Kind = dto == null ? null : ((Define_QuestConditionType)dto.ὮὪὠὦὧὪὣὩὮὬὦ).ToString() };
    }
    private QuicklyQuestState? ReadQuicklyQuest(QuicklyQuestUI? ui)
    {
        if (ui == null) return null;
        var dto = ui.GetQuestDtoByIndex(ui.ὭὠὠὩὥὪὢὮὮὠὭ);
        var objective = Field(ui, "_txtQuestTitle") as TMP_Text;
        return new QuicklyQuestState { SelectedQuestId = dto?.ὮὯὣὨὬὮὣὨὮὭὩ,
            Difficulty = (int)ui.ὪὡὭὦὮὡὯὭὮὪὫ,
            Busy = (bool)Field(ui, "ὠὪὧὬὢὣὤὡὤὫὥ")!,
            Objective = objective == null ? "" : objective.text };
    }
    private BattleState? ReadBattle(BattleResultUI? result)
    {
        var battle = BattlePlayManager.ὯὥὣὭὮὡὯὠὨὭὦ;
        if (battle == null) return null;
        var playing = battle.ὡὩὮὥὥὫὫὩὢὪὧ;
        return new BattleState { Playing = playing, Started = battle.IsCompleteBattleStart,
            Auto = playing && battle.GetAutoBattleFlag(), Ended = playing && battle.IsBattleEnd(),
            Result = playing ? battle.GetBattleResultType().ToString() : null,
            WinVisible = result != null && IsVisible(Field(result, "_winObject") as GameObject),
            LoseVisible = result != null && IsVisible(Field(result, "_loseObject") as GameObject) };
    }
    private object? Field(object owner, string name)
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
