namespace Bd2Vacuum.Battle;

// 单次搜索的固定条件。候选生成和复测都用当前节点的阵亡格与死亡区域。
internal readonly record struct SearchProfile(int Width, bool Lethal, bool Dodge, bool EnemyRandom, bool PlayerRandom)
{
    internal static double CriticalChange(Modifier m) => m.Kind != ModifierKind.Stat ? 0 :
        m.Effect.Stat switch { 7 => m.Effect.Rate, 11 => m.MagicRate, _ => 0 };

    internal static SearchProfile Read(Encounter battle)
    {
        static bool RandomCritical(Fighter u) => u.CritChance is > 0 and < 1;
        bool player = battle.Allies.Concat(battle.InitialPets).Any(RandomCritical);
        bool enemy = battle.Enemies.Any(RandomCritical);
        bool dodge = false, lethal = false;
        void Observe(Modifier m, bool friendly)
        {
            if (m.Kind == ModifierKind.Dodge && (m.Effect.Rate < 1 || m.MagicRate > 0)) dodge = true;
            if (CriticalChange(m) == 0) return;
            if (friendly) player = true;
            else enemy = true;
        }
        void Inspect(IEnumerable<Skill> roots, bool friendly)
        {
            foreach (var skill in roots.SelectMany(EffectIndex.Variants))
            {
                if (!friendly)
                {
                    lethal |= skill.InstantDeath || skill.Condition is ConditionalDeath || skill.DeathZoneTurns.HasValue;
                    enemy |= skill.Reservations.Any(r => r.RandomUse) || skill.Spawns.Any(p => RandomCritical(p.Unit));
                }
                foreach (var m in EffectIndex.Modifiers(skill)) Observe(m, friendly);
            }
        }
        Inspect(battle.Friendly.Concat(battle.Pets.Select(p => p.Skill)), true);
        Inspect(battle.Opposing.Concat(battle.Enemies.Where(u => u.OnDestroyed != null).Select(u => u.OnDestroyed!)), false);
        if (battle.Prepared is { } board)
            foreach (var b in board.Buffs)
                if (b.Definition != null) Observe(b.Definition, battle.IsAlly(b.Target) || battle.PetFor(b.Target, board) != null);
        return new(battle.Friendly.Any(s => s.Bursts.Length > 0) ? 24 : 6, lethal, dodge,
            enemy || dodge, player && battle.AllowPlayerCritical);
    }

    internal static IEnumerable<int> Blocked(Encounter battle, Board board)
    {
        foreach (var u in board.Units)
            if (u.Hp == 0 && (battle.IsAlly(u.Id) || battle.PetFor(u.Id, board) != null)) yield return u.Cell;
        foreach (var z in board.DeathCells) yield return z.Cell;
    }
}
