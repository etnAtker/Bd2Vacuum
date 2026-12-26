namespace Bd2Vacuum.Battle;

// 仅在同一准备盘面内复用。费用包含持续效果、变身和爆发，是否保留 SP 由搜索决定。
internal readonly struct ActionChoices
{
    internal readonly Skill Skill;
    private readonly int[] costs;

    internal ActionChoices(Encounter battle, Board board, int actor, int turn)
    {
        Skill = battle.SkillFor(actor, board);
        if (!BattleSequence.Available(board, Skill, turn))
        {
            costs = [];
            return;
        }
        costs = new int[Skill.Bursts.Length + 1];
        for (int i = 0; i < costs.Length; i++)
            costs[i] = BattleSequence.Cost(battle, board, Skill, i);
    }

    internal int Count => costs.Length;
    internal int Cost(int level) => costs[level];
    internal int BaseCost => Count == 0 ? int.MaxValue : costs[0];

    internal int PickLevel(int sp, Random random)
    {
        if (Count == 0) return -1;
        int selected = BaseCost <= sp ? 0 : -1;
        int affordable = selected + 1;
        for (int i = 1; i < Count; i++)
            if (costs[i] <= sp && random.Next(++affordable) == 0) selected = i;
        return selected;
    }
}
