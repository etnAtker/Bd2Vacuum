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

public sealed record FishingSettings
{
    public int MaxCasts { get; set; }
    public bool AutoSell { get; set; } = true;
    public int SellAtPercent { get; set; } = 90;
    public int ChargeMinPercent { get; set; } = 70;
    public int ChargeMaxPercent { get; set; } = 90;
    public int WeakMinPercent { get; set; } = FishingAim.DefaultMinPercent;
    public int WeakMaxPercent { get; set; } = FishingAim.DefaultMaxPercent;
    internal bool CustomWeakAim => WeakMinPercent != FishingAim.DefaultMinPercent || WeakMaxPercent != FishingAim.DefaultMaxPercent;

    internal bool ShouldSell(FishingState fish) => AutoSell && fish.Sale is { } sale &&
        fish.Count > sale.Locked && (long)fish.Count * 100 >= (long)fish.Capacity * SellAtPercent;

    public void Validate()
    {
        if (ValidationIssue() is { } issue) throw new InvalidDataException(issue);
    }

    internal string? ValidationIssue()
    {
        if (MaxCasts < 0) return "本轮竿数上限不能为负数";
        if (SellAtPercent is < 1 or > 100) return "自动卖鱼的鱼篓占用率须在 1%～100% 之间";
        if (ChargeMinPercent < 0 || ChargeMaxPercent > 100 || ChargeMinPercent >= ChargeMaxPercent)
            return "抛竿蓄力范围须在 0%～100% 之间，下限须小于上限";
        if (WeakMinPercent < 0 || WeakMaxPercent > 100 || WeakMinPercent >= WeakMaxPercent)
            return "收杆暴击区范围须在 0%～100% 之间，下限须小于上限";
        return null;
    }
}

public sealed record MainStorySettings
{
    public bool UseBattleSolver { get; set; }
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
