using System;
using System.Linq;
using Bd2Vacuum.Protocol;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Bd2Vacuum.GameProbe;

internal sealed partial class GameReader
{
    private static RectTransform? Viewport(GameObject owner)
    {
        var loop = owner.GetComponent<LoopScrollRectBase>();
        if (loop != null && loop.ὦὫὠὡὭὮὡὨὯὫὨ != null) return loop.ὦὫὠὡὭὮὡὨὯὫὨ;
        var scroll = owner.GetComponent<ScrollRect>();
        return scroll != null && scroll.viewport != null ? scroll.viewport : owner.transform as RectTransform;
    }

    internal bool FindDragStart(string id, GameObject target, Vector2 delta, out Vector2 point, out GameObject? receiver)
    {
        point = default;
        receiver = null;
        if (IsBlocked() || !target.activeInHierarchy) return false;
        if (!UiTarget.IsScrollArea(id))
        {
            if (!id.StartsWith("craft.recipe:", StringComparison.Ordinal) || Point(id, target) is not { } center ||
                !OnScreen(center + delta) || !Ready(id, target, center)) return false;
            point = center;
            receiver = DragReceiver(id, target, center);
            return receiver != null;
        }

        var viewport = Viewport(target);
        if (viewport == null) return false;
        var canvas = viewport.GetComponentInParent<Canvas>();
        if (canvas == null) return false;
        var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        Vector2 Center(RectTransform rect) => RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center));
        var origin = Center(viewport);
        // 中心可能是两张卡片间的空隙。改用实际可见条目的中心，从离视口中心最近的开始试。
        if (OnScreen(origin + delta))
        {
            point = origin;
            receiver = DragReceiver(id, target, origin);
            if (receiver != null) return true;
        }
        var items = id == "map.packs.tabs"
            ? viewport.GetComponentsInChildren<IndexedToggleTabComponent>().Cast<Component>()
            : viewport.GetComponentsInChildren<LoopScrollItemBase>();
        foreach (var candidate in items.Select(item => item.transform).OfType<RectTransform>()
            .Select(Center).OrderBy(p => (p - origin).sqrMagnitude))
        {
            if (!OnScreen(candidate + delta) || !RectTransformUtility.RectangleContainsScreenPoint(viewport, candidate, camera)) continue;
            point = candidate;
            receiver = DragReceiver(id, target, point);
            if (receiver != null) return true;
        }
        return false;
    }

    internal GameObject? DragReceiver(string id, GameObject target, Vector2 point)
    {
        if (IsBlocked() || !target.activeInHierarchy) return null;
        var hit = TopHit(point);
        if (hit == null || !hit.transform.IsChildOf(target.transform)) return null;
        var receiver = ExecuteEvents.GetEventHandler<IDragHandler>(hit);
        if (receiver == null) return null;

        var recipe = target.GetComponent<EquipmentMakingSelectLoopScrollItem>();
        var expected = recipe != null ? GameObjectOf(Field(recipe, "_scrollRect") as ScrollRect) : target;
        var owner = NearestScroll(hit.transform);
        if (owner == null || !owner.isActiveAndEnabled || owner.gameObject != expected) return null;
        if (receiver == expected) return receiver;
        if (!receiver.transform.IsChildOf(owner.transform) || !ForwardsDrag(receiver)) return null;

        // 游戏给池化条目内的按钮注册 EventTrigger，由条目把三个拖动事件转给关联列表。
        if (id == "map.packs.tabs")
        {
            var list = receiver.GetComponentInParent<PackListUI>();
            var tab = receiver.GetComponentInParent<IndexedToggleTabComponent>();
            return list != null && tab != null && Field(list, "_tabGroupComponent") is IndexedToggleTabGroupComponent tabs &&
                tabs.ὦὤὭὩὯὢὮὫὤὨὥ == owner ? receiver : null;
        }
        var slot = receiver.GetComponentInParent<LoopScrollItemBase>();
        if (slot == null || !slot.isActiveAndEnabled) return null;
        if (slot is EquipmentMakingSelectLoopScrollItem equipment)
            return (recipe == null || recipe == equipment) && Field(equipment, "_scrollRect") as ScrollRect == owner ? receiver : null;
        if (id == "map.packs.list" && slot is PackListLoopScrollItem ||
            id == "map.skills.list" && slot is QuickMenuTalentSkillLoopScrollItem)
            return Field(slot, "_loopScrollRect") as LoopScrollRect == owner ? receiver : null;
        return null;
    }

    // 从命中处向上只认最近的滚动容器，不能把嵌套列表或浮层的拖动归给外层。
    private static Behaviour? NearestScroll(Transform hit)
    {
        for (var item = hit; item != null; item = item.parent)
        {
            if (item.TryGetComponent<LoopScrollRectBase>(out var loop)) return loop;
            if (item.TryGetComponent<ScrollRect>(out var scroll)) return scroll;
        }
        return null;
    }

    private static bool ForwardsDrag(GameObject receiver)
    {
        var trigger = receiver.GetComponent<EventTrigger>();
        if (trigger == null || !trigger.isActiveAndEnabled) return false;
        var events = trigger.triggers;
        return events.Exists(entry => entry.eventID == EventTriggerType.BeginDrag && entry.callback != null) &&
            events.Exists(entry => entry.eventID == EventTriggerType.Drag && entry.callback != null) &&
            events.Exists(entry => entry.eventID == EventTriggerType.EndDrag && entry.callback != null);
    }
}
