using Bd2Vacuum.Battle;
using Newtonsoft.Json.Linq;

namespace Bd2Vacuum.Replay;

internal static class BattleDiff
{
    internal static string Position(Hit hit) =>
        $"行动 {hit.Action} · {hit.Actor} → {hit.Target} · 效果 {hit.Effect} · 段号 {hit.Repeat}" +
        (hit.Counter ? " · 反击" : hit.Dot ? " · 持续伤害" : "");

    internal static void CheckEffect(Buff effect, JToken b)
    {
        if ((effect.Definition?.Kind == ModifierKind.Shield || effect.MaxShield > 0 || effect.Shield > 0) &&
            ((long?)b["shield"] == null || (long?)b["maxShield"] == null))
            throw new InvalidDataException($"角色 {effect.Target} 的效果 {effect.Effect.Id} 缺少护盾余额或上限");
        var recorded = BattleScenario.ReadBuff(b, (int)b["source"]!, effect.Target);
        void Check(string name, long expected, long actual)
        {
            if (expected != actual)
                throw new InvalidDataException($"角色 {effect.Target} 的效果 {effect.Effect.Id} {name}不符，预测 {expected}，实际 {actual}");
        }
        Check("来源", effect.Source, recorded.Source);
        Check("持续时间", effect.Effect.Duration, recorded.Effect.Duration);
        Check("已过回合", effect.Elapsed, recorded.Elapsed);
        Check("护盾余额", effect.Shield, recorded.Shield);
        Check("护盾上限", effect.MaxShield, recorded.MaxShield);
        Check("闪避次数", effect.Dodges, recorded.Dodges);
        if (effect.Definition is { Kind: ModifierKind.Stat, SubType: 10 })
            Check("命中人数", effect.TargetCount, recorded.TargetCount);
        if (Math.Abs(effect.TotalRate - recorded.TotalRate) > 0.000001)
            throw new InvalidDataException($"效果 {effect.Effect.Id} 的合计倍率不符，预测 {effect.TotalRate}，实际 {recorded.TotalRate}");
    }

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
