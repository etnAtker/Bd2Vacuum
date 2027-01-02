using Proto.Net;
using UnityEngine;
using UnityEngine.AI;

namespace Bd2Vacuum.Game;

internal sealed partial class GameReader
{
    private readonly record struct Guard(Vector3 Position, Vector3 Forward, GuardRange Range, bool IgnoreWall);

    private Guard[] ReadGuards(GameFieldManager field)
    {
        List<Guard>? guards = null;
        foreach (var monster in field.ὨὢὧὢὠὣὢὧὨὫὢ)
        {
            if (monster == null || !monster.gameObject.activeInHierarchy ||
                monster.ὪὫὮὡὥὫὣὤὭὢὬ?.ὡὫὡὣὮὠὣὠὪὩὡ != (int)Define_MonsterType.MonsterFieldGuard) continue;
            var ai = monster.GetComponent<AIController>();
            if (ai == null || ai.ὤὡὫὧὫὪὥὯὤὦὮ == null || Field(ai, "_aiMoveInfo") is not AIController.AIMoveInfo info)
                throw new InvalidOperationException("无法读取驱逐守卫的移动与侦测范围");
            var range = new GuardRange(info.isMoveAi && !info.detectionType.Contains(1) ? info.detectionDistance : 0,
                Math.Cos(info.detectionAngle * Math.PI / 360), info.encountDistance, Math.Cos(info.encountAngle * Math.PI / 360));
            (guards ??= new()).Add(new(ai.transform.position, ai.ὤὡὫὧὫὪὥὯὤὦὮ.ὧὩὠὠὣὤὮὨὥὨὨ, range, info.detectionIgnoreWall));
        }
        return guards?.ToArray() ?? Array.Empty<Guard>();
    }

    // 只采样路径与守卫最大半径相交的部分。局部绕行只需知道是否安全，命中即返回。
    private static Guard? ScanGuards(Vector3[] corners, Guard[] guards, MapWalk? path = null)
    {
        Guard? first = null;
        float walked = 0;
        for (int i = 1; i < corners.Length; i++)
        {
            var start = corners[i - 1];
            var delta = corners[i] - start;
            float length = delta.magnitude;
            if (length <= 0) continue;
            var direction = delta / length;
            foreach (var guard in guards)
            {
                var relative = guard.Position - start;
                var projection = Vector3.Dot(relative, direction);
                var radius = (float)guard.Range.Radius;
                var squared = radius * radius - (relative - projection * direction).sqrMagnitude;
                if (squared <= 0) continue;
                var half = Mathf.Sqrt(squared);
                var from = Mathf.Max(0, projection - half);
                var to = Mathf.Min(length, projection + half);
                if (to <= from) continue;
                if (path != null && (path.GuardNear == null || walked + from < path.GuardNear)) path.GuardNear = walked + from;
                int count = Mathf.CeilToInt((to - from) / 0.2f);
                for (int j = 0; j < count; j++)
                {
                    float along = from + (to - from) * (j + 0.5f) / count;
                    var offset = direction * along - relative;
                    var distance = offset.magnitude;
                    var facing = Vector3.Dot(offset.normalized, guard.Forward);
                    if (!guard.Range.Reaches(distance, facing) && (!guard.Range.Sees(distance, facing) ||
                        !guard.IgnoreWall && Physics.Raycast(guard.Position + Vector3.up * 0.5f, offset, distance,
                            1 << LayerMask.NameToLayer("WallLayer")))) continue;
                    if (path == null) return guard;
                    if (path.GuardAt == null || walked + along < path.GuardAt)
                    {
                        first = guard;
                        path.GuardAt = walked + along;
                    }
                    path.GuardEnd = Mathf.Max(path.GuardEnd, walked + along);
                }
            }
            walked += length;
        }
        return first;
    }

    private MapWalk? FindDetour(Guard guard, Guard[] guards, Vector3 start, Vector3 end, int mask)
    {
        // 侧绕或从背后通过。到候选点必须能直走，后半程必须有完整路径且两段均无守卫威胁。
        var side = Vector3.Cross(Vector3.up, end - start).normalized;
        float radius = (float)guard.Range.Radius + 0.5f;
        MapWalk? best = null;
        foreach (var offset in new[] { side * radius, -side * radius, -guard.Forward * ((float)guard.Range.Contact + 0.5f) })
        {
            if (!NavMesh.SamplePosition(guard.Position + offset, out var candidate, 0.5f, mask) ||
                NavMesh.Raycast(start, candidate.position, out _, mask)) continue;
            var delta = candidate.position - start;
            if (delta.sqrMagnitude < 0.04f || ScanGuards([start, candidate.position], guards) != null ||
                !NavMesh.CalculatePath(candidate.position, end, mask, walkPath!) ||
                walkPath!.status != NavMeshPathStatus.PathComplete) continue;
            var corners = walkPath.corners;
            if (ScanGuards(corners, guards) != null) continue;
            var length = delta.magnitude;
            for (int i = 1; i < corners.Length; i++) length += Vector3.Distance(corners[i - 1], corners[i]);
            if (best == null || length < best.Length)
                best = new() { DeltaX = delta.x, DeltaZ = delta.z, Length = length };
        }
        return best;
    }
}
