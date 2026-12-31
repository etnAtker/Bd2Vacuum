using gamfs;
using UnityEngine;
using ResearchType = ὤὣὠὮὦὪὪὨὠὡὫ;
using PlayerData = ὡὦὥὮὣὦὦὢὥὠὣ;

namespace Bd2Vacuum.Game;

internal sealed class CollectibleHighlight(Action<Exception> report)
{
    private HashSet<FieldResearchObjectController> highlighted = new(), pending = new();
    private float nextRead;

    public void Update(float now, bool enabled)
    {
        if (enabled)
        {
            if (now < nextRead) return;
            nextRead = now + 0.1f;
            try { HighlightCurrentMap(); }
            catch (Exception error)
            {
                nextRead = now + 2;
                report(error);
            }
        }
        else
        {
            nextRead = 0;
            if (highlighted.Count == 0) return;
        }

        foreach (var point in highlighted)
        {
            if (point == null || pending.Contains(point) || !point.isActiveAndEnabled) continue;
            try
            {
                if (!NativeHighlight(point) && point.GetComponent<Animator>() is { isInitialized: true })
                    point.ActiveHighlightedResearchObject(false);
            }
            catch (Exception error) { report(error); }
        }
        (highlighted, pending) = (pending, highlighted);
        pending.Clear();
    }

    private void HighlightCurrentMap()
    {
        var app = Singleton<AppManager>.m_Instance;
        var field = GameFieldManager.ὮὢὬὢὡὠὯὠὬὥὧ;
        if (app == null || app.IsActiveUILoading() || field == null || !field.ὣὩὩὥὡὣὩὫὭὨὣ ||
            GameReader.TravelPack() == null || field.ὯὧὥὮὣὯὥὦὩὨὨ is not { } points) return;
        foreach (var point in points)
        {
            if (point == null || !point.isActiveAndEnabled || point.ὥὨὯὮὡὢὩὩὦὬὥ is not { } data ||
                data.ὡὫὡὣὮὠὣὠὪὩὡ is not (ResearchType.Normal or ResearchType.Special) || NativeHighlight(point)) continue;
            var researched = PlayerData.ὫὧὭὫὭὭὨὨὪὫὯ(point.ὨὡὦὯὭὩὩὤὯὡὡ);
            if (!ResearchPoint.Uncollected(data.ὤὥὭὡὪὢὫὭὠὢὦ, data.ὬὪὨὢὮὮὬὩὧὤὣ, researched)) continue;
            var animator = point.GetComponent<Animator>();
            if (animator == null || !animator.isInitialized) continue;
            // 离开交互范围或探查结束时，游戏会主动播放 OutLineOFF。
            if (!highlighted.Contains(point) || animator.GetCurrentAnimatorStateInfo(0).IsName("OutLineOFF"))
                point.ActiveHighlightedResearchObject(true);
            pending.Add(point);
        }
    }

    private static bool NativeHighlight(FieldResearchObjectController point) =>
        ResearchPoint.NativeHighlight(point.ὥὨὯὮὡὢὩὩὦὬὥ?.ὡὫὡὣὮὠὣὠὪὩὡ == ResearchType.Special,
            point.ὢὦὮὩὤὮὬὭὠὦὡ, point.ὢὦὢὬὭὦὭὠὧὨὣ);
}
