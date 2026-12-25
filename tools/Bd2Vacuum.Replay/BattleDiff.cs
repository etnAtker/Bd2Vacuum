using Bd2Vacuum.Battle;
using Newtonsoft.Json.Linq;

namespace Bd2Vacuum.Replay;

internal static class BattleDiff
{
    internal static string Position(Hit hit) =>
        $"行动 {hit.Action} · {hit.Actor} → {hit.Target} · 效果 {hit.Effect} · 段号 {hit.Repeat}" +
        (hit.Counter ? " · 反击" : hit.Dot ? " · 持续伤害" : "");

    internal static void CheckDamage(Hit hit, JToken actual)
    {
        int action = (int)actual["action"]!, actor = (int)actual["actor"]!, target = (int)actual["target"]!;
        long value = (long)actual["value"]!, before = (long)actual["before"]!, after = (long)actual["after"]!;
        bool critical = (bool)actual["critical"]!;
        if ((action, actor, target, value, before, after, critical) ==
            (hit.Action, hit.Actor, hit.Target, hit.Value, hit.Before, hit.After, false)) return;
        throw new InvalidDataException($"预测伤害 {hit.Value}，HP {hit.Before} → {hit.After}。" +
            $"实际行动 {action}，{actor} → {target}，伤害 {value}，HP {before} → {after}。" +
            (critical ? "客户端记录暴击，需单独核对暴击分支。" : ""));
    }
}
