using gamfs;
using UnityEngine;
using ArrowColor = ὦὭὠὥὨὦὠὤὣὫὯ;
using BoxType = FieldRewardObjectController.ὠὢὦὬὬὭὬὤὯὩὯ;
using ResearchType = ὤὣὠὮὦὪὪὨὠὡὫ;
using PlayerData = ὡὦὥὮὣὦὦὢὥὠὣ;
using FieldUIAccess = ὬὮὣὮὧὩὧὯὠὬὪ;
using Object = UnityEngine.Object;

namespace Bd2Vacuum.Game;

internal sealed class CollectibleHighlight(GameReader reader, Action<Exception> report)
{
    private sealed class Marker(CollectibleKind kind)
    {
        public readonly CollectibleKind Kind = kind;
        public bool Outlined, Seen;
        public DirectionFieldIndicator? Arrow;
    }

    private readonly Dictionary<FieldObjectBase, Marker> markers = new();
    private readonly List<FieldObjectBase> removed = new();
    private readonly CollectibleMap map = new(reader);
    private PlayerController? player;
    private Texture2D? whiteArrow;
    private float nextRead;

    public void Update(float now, bool enabled)
    {
        try
        {
            if (!enabled)
            {
                nextRead = 0;
                if (player is not null || markers.Count != 0) Clear();
                return;
            }
            if (now >= nextRead)
            {
                nextRead = now + 0.1f;
                Refresh();
            }
            foreach (var marker in markers.Values)
                if (marker.Arrow != null && marker.Arrow.isActiveAndEnabled) marker.Arrow.UpdateDirection();
        }
        catch (Exception error)
        {
            nextRead = now + 2;
            report(error);
            Clear();
        }
    }

    private void Refresh()
    {
        var app = Singleton<AppManager>.m_Instance;
        var field = GameFieldManager.ὮὢὬὢὡὠὯὠὬὥὧ;
        if (app == null || app.IsActiveUILoading() || field == null || !field.ὣὩὩὥὡὣὩὫὭὨὣ ||
            GameReader.TravelPack() == null || field.ὥὥὬὫὪὫὫὭὮὭὤ == null)
        {
            Clear();
            return;
        }
        if (player is not null && player != field.ὥὥὬὫὪὫὫὭὮὭὤ) Clear();
        HighlightCurrentMap(field);
        removed.Clear();
        foreach (var pair in markers)
            if (!pair.Value.Seen) removed.Add(pair.Key);
        foreach (var target in removed) Remove(target);
        removed.Clear();
        if (markers.Count == 0)
        {
            if (player is not null) Clear();
            return;
        }

        player = field.ὥὥὬὫὪὫὫὭὮὭὤ;
        var current = field.ὧὠὡὣὤὯὤὯὧὨὭ;
        var hud = FieldUIAccess.ὬὬὮὤὩὣὬὬὧὬὥ<GameFieldDefaultUI>();
        var page = FieldUIAccess.ὬὬὮὤὩὣὬὬὧὬὥ<MapUI>();
        var expanded = page != null && page.isActiveAndEnabled;
        var visible = hud != null && hud.isActiveAndEnabled && !expanded;
        var preview = expanded ? reader.Field(page!, "_fieldMiniMap") as FieldMiniMap : null;
        if (preview?.CurrentMap is { } row && Collectible.CurrentPage(current.PackId, current.Id, row.PackId, row.Id))
            map.Bind(preview);
        else map.Bind(visible ? hud!.GetFieldMiniMap() : null);
        foreach (var (target, marker) in markers)
        {
            marker.Seen = false;
            if (target is FieldResearchObjectController point) Outline(point, marker, true);
            var detected = marker.Kind == CollectibleKind.Special && TalentSkillManager.ὮὢὬὢὡὠὯὠὬὥὧ is { } talents &&
                talents != null && talents.IsInRangeFieldObjectByTalentSkillResearch(target);
            Arrow(target, marker, visible && !detected);
            map.Show(target, marker.Kind);
        }
    }

    private void HighlightCurrentMap(GameFieldManager field)
    {
        if (field.ὯὧὥὮὣὯὥὦὩὨὨ is { } points)
            foreach (var point in points)
            {
                if (point == null || !point.isActiveAndEnabled || point.ὥὨὯὮὡὢὩὩὦὬὥ is not { } data ||
                    data.ὡὫὡὣὮὠὣὠὪὩὡ is not (ResearchType.Normal or ResearchType.Special)) continue;
                var researched = PlayerData.ὫὧὭὫὭὭὨὨὪὫὯ(point.ὨὡὦὯὭὩὩὤὯὡὡ);
                if (!Collectible.Uncollected(data.ὤὥὭὡὪὢὫὭὠὢὦ, data.ὬὪὨὢὮὮὬὩὧὤὣ, researched)) continue;
                Track(point, data.ὡὫὡὣὮὠὣὠὪὩὡ == ResearchType.Special ? CollectibleKind.Special : CollectibleKind.Normal);
            }
        if (field.ὡὪὬὥὣὡὠὤὤὩὫ is { } boxes)
            foreach (var box in boxes)
            {
                if (box == null || !box.isActiveAndEnabled || box.ὣὨὨὦὦὠὥὭὯὭὥ is not { } data ||
                    (BoxType)data.ὡὫὡὣὮὠὣὠὪὩὡ != BoxType.UniqueBox) continue;
                if (!Collectible.Unopened(data.ὧὣὡὣὫὥὬὦὢὯὮ == ὥὧὨὢὯὦὣὣὡὨὣ.ResetByOneTime, box.ὩὤὦὮὧὦὤὭὥὣὩ,
                    (bool)reader.Field(box, "ὩὥὠὧὢὣὢὥὥὣὭ")!)) continue;
                Track(box, CollectibleKind.Chest);
            }
    }

    private void Track(FieldObjectBase target, CollectibleKind kind)
    {
        if (!markers.TryGetValue(target, out var marker)) markers.Add(target, marker = new(kind));
        marker.Seen = true;
    }

    private static void Outline(FieldResearchObjectController point, Marker marker, bool show)
    {
        if (NativeHighlight(point)) { marker.Outlined = false; return; }
        var animator = point.GetComponent<Animator>();
        if (animator == null || !animator.isActiveAndEnabled || !animator.isInitialized || animator.layerCount == 0) return;
        var state = animator.GetCurrentAnimatorStateInfo(0);
        // 普通点和隐藏点首次触发前都处于 ObjectOutLineIdle，离开或探查结束后才进入 OutLineOFF。
        var current = state.IsName("OutLineON") ? ResearchOutline.On :
            state.IsName("OutLineOFF") ? ResearchOutline.Off :
            state.IsName("ObjectOutLineIdle") ? ResearchOutline.Idle : ResearchOutline.Other;
        if (Collectible.CanSwitchOutline(show, marker.Outlined, current, animator.IsInTransition(0)))
        {
            point.ActiveHighlightedResearchObject(show);
            marker.Outlined = show;
        }
        else if (current != ResearchOutline.On) marker.Outlined = false;
    }

    private static bool NativeHighlight(FieldResearchObjectController point) =>
        Collectible.NativeHighlight(point.ὥὨὯὮὡὢὩὩὦὬὥ?.ὡὫὡὣὮὠὣὠὪὩὡ == ResearchType.Special,
            point.ὢὦὮὩὤὮὬὭὠὦὡ, point.ὢὦὢὬὭὦὭὠὧὨὣ);

    private void Arrow(FieldObjectBase target, Marker marker, bool show)
    {
        if (show && marker.Arrow == null)
        {
            var source = (GameObject)reader.Field(player!, "_objOrinDirectionIndicator")!;
            var parent = (Transform)reader.Field(player!, "_directionIndicatorParentTr")!;
            if (source == null || parent == null) return;
            var arrow = Object.Instantiate(source.GetComponent<DirectionFieldIndicator>(), parent, false);
            marker.Arrow = arrow;
            var color = marker.Kind == CollectibleKind.Chest ? ArrowColor.Blue : ArrowColor.Green;
            arrow.Init(player!.transform, target, color);
            arrow.gameObject.SetActive(true);
            if (marker.Kind == CollectibleKind.Normal)
            {
                var children = (GameObject[])reader.Field(arrow, "_childIndicatorObjs")!;
                var renderer = children[(int)ArrowColor.Green].GetComponent<MeshRenderer>();
                if (whiteArrow == null)
                    whiteArrow = CollectibleTint.Neutral(renderer.sharedMaterial.GetTexture("_BaseMap"), new Rect(0, 0, 1, 1));
                var tint = new MaterialPropertyBlock();
                tint.SetTexture("_BaseMap", whiteArrow);
                tint.SetTexture("_EmissionMap", whiteArrow);
                tint.SetColor("_EmissionColor", Color.white * renderer.sharedMaterial.GetColor("_EmissionColor").maxColorComponent);
                renderer.SetPropertyBlock(tint);
            }
        }
        if (marker.Arrow != null && marker.Arrow.gameObject.activeSelf != show)
            marker.Arrow.gameObject.SetActive(show);
    }

    private void Remove(FieldObjectBase target)
    {
        var marker = markers[target];
        markers.Remove(target);
        map.Remove(target);
        if (marker.Arrow != null)
        {
            marker.Arrow.gameObject.SetActive(false);
            Object.Destroy(marker.Arrow.gameObject);
        }
        if (!marker.Outlined || target is not FieldResearchObjectController point ||
            point == null || !point.isActiveAndEnabled) return;
        try { Outline(point, marker, false); }
        catch (Exception error) { report(error); }
    }

    private void Clear()
    {
        removed.Clear();
        removed.AddRange(markers.Keys);
        foreach (var target in removed) Remove(target);
        removed.Clear();
        map.Clear();
        if (whiteArrow != null) Object.Destroy(whiteArrow);
        whiteArrow = null;
        player = null;
    }
}
