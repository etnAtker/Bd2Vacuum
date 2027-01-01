using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using FieldMapCoordinates = ὭὭὯὡὯὣὫὤὭὠὦ;
using InteractionIcon = ὧὯὤὫὣὢὠὬὮὡὢ;

namespace Bd2Vacuum.Game;

internal sealed class CollectibleMap(GameReader reader)
{
    private readonly Dictionary<FieldObjectBase, Image> icons = new();
    private readonly Dictionary<FieldObjectBase, Transform> native = new();
    private Transform? parent;
    private RectTransform? layer;
    private Transform? fog, playerIcon;
    private MapFogNode[]? cells;
    private int playerIndex = -1, placedIndex = -1;
    private UISprite? template;
    private Sprite? research, chest;
    private Texture2D? neutral;
    private Vector2 offset;
    private float scale, iconScale;

    public void Bind(object? map)
    {
        var root = map == null ? null : reader.Field(map, "_miniMapTransform") as Transform;
        if (root == null || !root.gameObject.activeInHierarchy)
        {
            Unbind();
            return;
        }
        if (root != parent || layer == null)
        {
            Unbind();
            parent = root;
            var origin = reader.Field(map!, "_originIcon");
            var icon = origin is GameObject obj ? obj.GetComponent<FieldMinimapObjectIcon>() : (FieldMinimapObjectIcon)origin!;
            template = (UISprite)reader.Field(icon, "_iconImage")!;
            var controller = reader.Field(map!, "_miniMapFogController") as MapFogController;
            if (controller != null) fog = controller.transform;
            if (map is FieldMiniMap && reader.Field(map, "_objCharIconParent") is GameObject player && player != null)
                playerIcon = player.transform;
            var group = new GameObject("Collectibles", typeof(RectTransform)) { layer = root.gameObject.layer };
            layer = (RectTransform)group.transform;
            layer.SetParent(root, false);
            layer.localPosition = Vector3.zero;
            layer.SetAsFirstSibling();
        }
        // 地图刷新会把 FogParent 重新放到末尾。标记组仍在原地图遮罩内，随底图平移和缩放。
        if (fog != null && fog.parent == root && layer.GetSiblingIndex() < fog.GetSiblingIndex())
            layer.SetSiblingIndex(fog.GetSiblingIndex());
        if (playerIcon != null && playerIcon.parent == root)
        {
            var current = playerIcon.GetSiblingIndex();
            var aboveFog = layer.GetSiblingIndex();
            if (!Collectible.CanRestorePlayer(placedIndex, current, aboveFog))
                playerIndex = placedIndex = -1;
            if (current < aboveFog)
            {
                playerIndex = current;
                // 从标记组之前移到紧随其后，保留其他原生图标的顺序。
                playerIcon.SetSiblingIndex(aboveFog);
                placedIndex = playerIcon.GetSiblingIndex();
            }
        }
        scale = (float)reader.Field(map!, "_mapScale")!;
        if (map is FieldMiniMap)
        {
            offset = (Vector2)reader.Field(map, "_offset")!;
            iconScale = 1f / ((Transform)reader.Field(map, "_miniMapParent")!).localScale.x;
        }
        else
        {
            offset = (Vector3)reader.Field(map!, "_mapOffset")!;
            iconScale = 1;
        }
        native.Clear();
        foreach (var icon in (List<FieldMinimapObjectIcon>)reader.Field(map!, "_iconList")!)
        {
            if (icon == null || !icon.isActiveAndEnabled || !icon.ὧὥὯὣὫὣὩὫὦὮὠ) continue;
            var target = icon.ὡὧὫὣὮὬὩὢὠὡὫ;
            if (target != null && target is (FieldResearchObjectController or FieldRewardObjectController))
                native[target] = icon.transform;
        }
    }

    public void Show(FieldObjectBase target, CollectibleKind kind)
    {
        if (layer == null || template == null) return;
        if (native.TryGetValue(target, out var original) && !Covered(original)) { Remove(target); return; }
        if (!icons.TryGetValue(target, out var image) || image == null)
        {
            if (kind == CollectibleKind.Chest && chest == null)
                chest = SpriteFrom(template, FieldObjectBase.GetSpriteNameByObjectType(InteractionIcon.UniqueBox));
            else if (kind != CollectibleKind.Chest && research == null)
            {
                var sprite = SpriteFrom(template, "icon_research");
                try
                {
                    var uv = sprite.uv;
                    neutral = CollectibleTint.Neutral(sprite.texture, Rect.MinMaxRect(uv.Min(p => p.x), uv.Min(p => p.y),
                        uv.Max(p => p.x), uv.Max(p => p.y)));
                    research = Sprite.Create(neutral, new Rect(0, 0, neutral.width, neutral.height), new Vector2(0.5f, 0.5f),
                        sprite.pixelsPerUnit, 0, SpriteMeshType.FullRect);
                }
                finally { Object.Destroy(sprite); }
            }

            var node = new GameObject("Collectible", typeof(RectTransform), typeof(Image));
            node.layer = layer.gameObject.layer;
            image = node.GetComponent<Image>();
            icons[target] = image;
            image.raycastTarget = false;
            image.preserveAspect = true;
            image.sprite = kind == CollectibleKind.Chest ? chest : research;
            image.color = kind == CollectibleKind.Special ? new Color(0.35f, 1f, 0.5f) : Color.white;
            image.rectTransform.SetParent(layer, false);
            image.rectTransform.sizeDelta = template.rectTransform.rect.size;
        }
        image.rectTransform.localScale = Vector3.one * iconScale;
        image.rectTransform.localPosition = FieldMapCoordinates.ὨὯὦὮὤὮὪὭὨὠὩ(target.ὪὮὣὮὥὥὦὯὭὦὤ, scale, offset);
    }

    private bool Covered(Transform original)
    {
        if (fog == null || !fog.gameObject.activeInHierarchy || original.parent != fog.parent ||
            original.GetSiblingIndex() > fog.GetSiblingIndex())
            return false;
        // 迷雾贴图边缘相互重叠，按格心定位，避免已探索的相邻格重复显示探查图标。
        cells ??= fog.GetComponentsInChildren<MapFogNode>(true);
        var local = fog.InverseTransformPoint(original.position);
        MapFogNode? nearest = null;
        var distance = float.PositiveInfinity;
        foreach (var cell in cells)
        {
            if (cell == null) continue;
            var squared = (cell.transform.localPosition - local).sqrMagnitude;
            if (squared >= distance) continue;
            distance = squared;
            nearest = cell;
        }
        return nearest != null && nearest.gameObject.activeInHierarchy;
    }

    private static Sprite SpriteFrom(UISprite image, string name)
    {
        var atlas = image.ὥὧὮὠὬὯὨὡὦὡὫ;
        var sprite = atlas != null ? atlas.GetSprite(name) : null;
        return sprite != null ? sprite : throw new InvalidOperationException($"一次性收集指示器找不到图标 {name}");
    }

    public void Remove(FieldObjectBase target)
    {
        if (icons.Remove(target, out var image)) Release(image);
    }

    private static void Release(Image image)
    {
        if (image == null) return;
        image.gameObject.SetActive(false);
        Object.Destroy(image.gameObject);
    }

    private void Unbind()
    {
        if (playerIndex >= 0 && playerIcon != null && playerIcon.parent == parent && layer != null &&
            Collectible.CanRestorePlayer(placedIndex, playerIcon.GetSiblingIndex(), layer.GetSiblingIndex()))
            playerIcon.SetSiblingIndex(playerIndex);
        if (layer != null)
        {
            layer.gameObject.SetActive(false);
            Object.Destroy(layer.gameObject);
        }
        layer = null;
        fog = playerIcon = null;
        playerIndex = placedIndex = -1;
        cells = null;
        icons.Clear();
        native.Clear();
        parent = null;
        template = null;
    }

    public void Clear()
    {
        Unbind();
        if (research != null) Object.Destroy(research);
        if (chest != null) Object.Destroy(chest);
        if (neutral != null) Object.Destroy(neutral);
        neutral = null;
        research = chest = null;
    }
}
