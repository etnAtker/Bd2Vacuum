namespace Bd2Vacuum;

public sealed record ExecutionSettings
{
    public int StableFrames { get; set; } = 2;
    public int ConfirmationTimeoutMs { get; set; } = 10000;
    public int HoldMs { get; set; } = 150;

    public void Validate()
    {
        if (StableFrames < 1) throw new InvalidDataException("连续稳定观测次数必须大于零");
        if (ConfirmationTimeoutMs < 1) throw new InvalidDataException("动作确认超时必须大于零");
        if (HoldMs is < 30 or > 2000) throw new InvalidDataException("输入按住时间须在 30 至 2000 毫秒之间");
    }
}

public sealed record MainStorySettings
{
    public int LocateTimeoutSeconds { get; set; } = 30;
    public int ExplorationTimeoutSeconds { get; set; } = 60;
    public int StoryTimeoutSeconds { get; set; } = 180;
    public int BattleEntryTimeoutSeconds { get; set; } = 60;
    public int BattleTimeoutSeconds { get; set; } = 600;
    public int SettlementTimeoutSeconds { get; set; } = 30;
    public int ReturnTimeoutSeconds { get; set; } = 30;
    public int RewardTimeoutSeconds { get; set; } = 30;

    public void Validate()
    {
        if (LocateTimeoutSeconds < 1 || ExplorationTimeoutSeconds < 1 || StoryTimeoutSeconds < 1 || BattleEntryTimeoutSeconds < 1 ||
            BattleTimeoutSeconds < 1 || SettlementTimeoutSeconds < 1 || ReturnTimeoutSeconds < 1 || RewardTimeoutSeconds < 1)
            throw new InvalidDataException("主线各阶段等待超时必须大于零");
    }
}
