namespace Bd2Vacuum.Battle;

// 仅在从外部快照还原时建立。正常推演产生的实例直接持有所用档位的定义。
internal sealed class EffectIndex
{
    private readonly Encounter battle;
    private readonly RetiredCaster[] retired;
    private readonly List<(Skill Skill, int Actor, int Burst)> actions = new();
    private readonly Dictionary<int, List<Entry>> definitions = new();
    private readonly record struct Entry(int Actor, int Costume, int Burst, Modifier Definition, Skill? Action = null);

    internal static Modifier DeathTime(DeathTimeRule rule) =>
        new(new Effect(rule.Id, 0, rule.BuffValue), ModifierKind.DeathTime, 0, [], 2, 0, 0, null);

    internal EffectIndex(Encounter battle, int deathLevel, Board? board = null)
    {
        this.battle = battle;
        retired = board?.Retired ?? [];
        if (deathLevel > 0 && battle.Rules.DeathTime is { } rule) Add(new(0, 0, 0, DeathTime(rule)));
        foreach (var m in battle.ExternalEffects) Add(new(0, 0, 0, m));
        var roots = battle.Friendly.Concat(battle.Opposing).Concat(battle.Pets.Select(p => p.Skill))
            .Concat(battle.Enemies.Where(u => u.OnDestroyed != null).Select(u => u.OnDestroyed!));
        if (board != null)
            roots = roots.Concat(board.Retired.Select(c => c.Skill)).Concat(board.Spawns.Select(s => s.Skill))
                .Concat(board.Summons.Select(s => s.Skill));
        foreach (var root in roots)
            foreach (var (skill, actor, burst) in Entries(root, root.Actor, 0))
            {
                if (actor > 0) actions.Add((skill, actor, burst));
                foreach (var m in Modifiers(skill)) Add(new(actor, skill.Costume, burst, m, skill));
            }
    }

    private void Add(Entry entry)
    {
        int id = entry.Definition.Effect.Id;
        if (!definitions.TryGetValue(id, out var choices)) definitions.Add(id, choices = new List<Entry>());
        choices.Add(entry);
    }

    internal static IEnumerable<Skill> Variants(Skill skill) =>
        Entries(skill, skill.Actor, 0).Select(entry => entry.Skill);

    // 共享的爆发配置属于沿途的施法者。备用服装保留角色，召唤则切换至新角色。
    private static IEnumerable<(Skill Skill, int Actor, int Burst)> Entries(Skill skill, int actor, int burst)
    {
        yield return (skill, actor, burst);
        foreach (var alt in skill.Alternatives)
            foreach (var child in Entries(alt, actor, 0)) yield return child;
        for (int i = 0; i < skill.Bursts.Length; i++)
            foreach (var child in Entries(skill.Bursts[i], actor, i + 1)) yield return child;
        foreach (var spawn in skill.Spawns)
            foreach (var child in Entries(spawn.Skill, spawn.Skill.Actor, 0)) yield return child;
    }

    internal static IEnumerable<Modifier> Modifiers(Skill skill)
    {
        foreach (var m in skill.Self.Concat(skill.Team).Concat(skill.Hostile))
            foreach (var item in Expand(m)) yield return item;
        if (skill.Trigger != null)
            foreach (var item in Expand(skill.Trigger.Bonus)) yield return item;

        static IEnumerable<Modifier> Expand(Modifier current)
        {
            yield return current;
            foreach (var m in new[] { current.Replacement, current.OnRevive, current.OnHit, current.Aura?.Child })
                if (m != null)
                    foreach (var item in Expand(m)) yield return item;
        }
    }

    internal static bool CanExtend(Modifier extension, int source, Buff b, Modifier m) =>
        m is { Maker: 0, CountType: 0 } && m.Effect.Duration > 0 && (extension.SubType switch
        {
            1 => m.BuffType == 0,
            2 => b.Source == source && m.BuffType == 1,
            3 => m.BuffType == 1,
            _ => false
        });

    internal Modifier? Resolve(Buff b, Buff[] active) => Resolve(b, active, out _);

    internal Modifier? Resolve(Buff b, Buff[] active, out Skill? action)
    {
        action = null;
        if (!definitions.TryGetValue(b.Effect.Id, out var choices)) return null;
        bool Match(Modifier m)
        {
            if (m.Effect.Id != b.Effect.Id || Math.Abs(m.Effect.Rate - b.Effect.Rate) > 0.000001) return false;
            if (m.Aura is { } aura && active.Any(child => child.Effect.Id == aura.Child.Effect.Id &&
                child.Target == b.Target && Math.Abs(child.Effect.Rate - aura.Child.Effect.Rate) > 0.000001)) return false;
            int extra = b.Effect.Duration - m.Effect.Duration;
            if (extra <= 0) return extra == 0;
            bool enemy = battle.Enemies.Any(u => u.Id == b.Target);
            return battle.Friendly.SelectMany(s => s.Bursts.Append(s)).Concat(battle.Opposing.SelectMany(s => s.Alternatives.Append(s)))
                .Any(s => (enemy == battle.Enemies.Any(u => u.Id == s.Actor) ? s.Self.Concat(s.Team) : s.Hostile)
                    .Any(extension => extension.Kind == ModifierKind.ExtendDuration &&
                    extra % (int)extension.Effect.Rate == 0 && CanExtend(extension, s.Actor, b, m)));
        }
        var owner = battle.Friendly.FirstOrDefault(s => s.Actor == b.Source);
        if (b.SourceBurst is int level && owner != null && choices.All(c => c.Actor != 0) &&
            (b.SourceCostume is > 0 && b.SourceCostume != owner.Costume || level > owner.Bursts.Length))
            throw new NotSupportedException($"持续效果 {b.Effect.Id} 的来源服装或爆发档位不符");

        // 同号可能来自不同服装及爆发档位。来源不完整时拒绝有不同后续行为的候选。
        bool knownSource = retired.Any(c => c.Unit.Id == b.Source) || choices.Any(c => c.Actor != 0 && c.Actor == b.Source);
        Modifier? found = null;
        foreach (var entry in choices)
        {
            if (knownSource && entry.Action != null && entry.Actor != b.Source) continue;
            if (entry.Actor != 0)
            {
                if (b.SourceBurst.HasValue && entry.Burst != b.SourceBurst.Value) continue;
                if (b.SourceCostume is > 0 && entry.Costume != b.SourceCostume) continue;
            }
            var candidate = entry.Definition;
            if (!Match(candidate)) continue;
            if (found != null && (found.Kind != candidate.Kind || found.SubType != candidate.SubType ||
                found.Effect.Stat != candidate.Effect.Stat || found.MagicRate != candidate.MagicRate ||
                found.OnHit?.Effect != candidate.OnHit?.Effect || found.OnRevive?.Effect != candidate.OnRevive?.Effect ||
                found.Aura?.Child.Effect != candidate.Aura?.Child.Effect)) return null;
            if (entry.Actor == b.Source && entry.Action is { } origin)
            {
                if (action != null && action.Magic != origin.Magic &&
                    candidate.Kind is ModifierKind.Dot or ModifierKind.ReactiveDamage or ModifierKind.Wounded)
                    return null;
                action = origin.Actor == b.Source ? origin : origin with { Actor = b.Source };
            }
            found = candidate;
        }
        // 外部效果不一定列在施法技能上，仍须按创建者的实际服装选择攻型。
        if (found is { Kind: ModifierKind.Dot or ModifierKind.ReactiveDamage } && action == null)
        {
            foreach (var (skill, actor, burst) in actions)
            {
                if (actor != b.Source || b.SourceCostume is > 0 && skill.Costume != b.SourceCostume ||
                    b.SourceBurst.HasValue && burst != b.SourceBurst.Value) continue;
                if (action != null && action.Magic != skill.Magic) return null;
                action = skill.Actor == actor ? skill : skill with { Actor = actor };
            }
            if (action == null) return null;
        }
        return found;
    }
}
