using Bd2Vacuum.Protocol;

namespace Bd2Vacuum.Gui;

public sealed class FishingPanelModel(FishingSettings settings) : RoutinePanelModel
{
    private FishingStatus? progress;
    private Observation? observation;
    public FishingState? Fish => observation?.Fishing;
    public string Casts => settings.MaxCasts > 0 ? $"{progress?.Casts ?? 0} / {settings.MaxCasts}" : $"{progress?.Casts ?? 0}";
    public string Catches => $"{progress?.Catches ?? 0}";
    public string Sold => $"{progress?.Sold ?? 0}";
    public string SellPolicy => settings.AutoSell
        ? $"鱼篓达到 {settings.SellAtPercent}% 时自动卖出全部可售鱼，包括已有的稀有鱼。请提前锁定要保留的鱼。"
        : "自动卖鱼已关闭，鱼篓装满时停止并保留渔获。";
    public string Inventory => Fish is { } fish ? $"{fish.Count} / {fish.Capacity}" : "—";
    public string LastCatch => progress?.LastCatch ?? Fish?.CatchName ?? "—";
    public string Limit => settings.MaxCasts > 0 ? $"本轮最多 {settings.MaxCasts} 竿" : "不限竿数";
    public string Stage => Fish?.Phase switch
    {
        "None" when progress is { State: "selling", Phase: "running" or "confirming" } => "自动卖鱼",
        "None" when Fish.StaminaError || observation!.Ui.ContainsKey("fishing.stamina") => "鱼的耐力未耗尽",
        "None" when Fish.RequestPending || progress is { State: "settling", Phase: "running" } => "等待结算",
        "None" => Fish.CanCast ? "准备抛竿" : "等待就位",
        "Casting" => $"蓄力抛竿  {Fish.Charge:P0}",
        "WaitingForBite" => "等待咬钩",
        "BiteDetected" => "鱼已咬钩",
        "Fighting" => "正在收线",
        "Pause" => "收线间隔",
        "Caught" => "渔获结算",
        "Auto" => "游戏内挂机中",
        _ => "等待钓场"
    };
    public string Detail => progress?.Message ?? (observation == null ? "请先连接游戏探针" :
        FishingRoutine.StartIssue(observation, settings) ?? "钓点已就绪，可以开始执行");
    public string Distance => Fish?.Distance ?? "—";
    public string TimeLeft => Fish?.Seconds is { Length: > 0 } seconds ? $"{seconds} 秒" : "—";
    public string Zone => Fish?.Zone switch
    {
        "weak" => "弱点", "normal" => "普通", "blocked" => "普通区锁定", "freeze" => "冰冻",
        "shell" => "贝壳", "teeth" => "咬击", "trap" => "陷阱", "recovery" => "恢复",
        "hold" => "长按区", "outside" => "判定区外", _ => "—"
    };

    public void Apply(FishingSettings value)
    {
        settings = value;
        Notify(nameof(Casts)); Notify(nameof(Limit)); Notify(nameof(Detail)); Notify(nameof(SellPolicy));
    }

    public override void UpdateStatus(RoutineStatus? status)
    {
        if (status is FishingStatus current) progress = current;
        else if (progress?.Phase is "running" or "confirming") progress = null;
        Notify(nameof(Casts)); Notify(nameof(Catches)); Notify(nameof(Sold)); Notify(nameof(LastCatch)); Notify(nameof(Detail)); Notify(nameof(Stage));
    }

    public override void UpdateObservation(Observation? value)
    {
        observation = value;
        if (value == null) { progress = null; Notify(nameof(Casts)); Notify(nameof(Catches)); Notify(nameof(Sold)); }
        Notify(nameof(Fish)); Notify(nameof(Stage)); Notify(nameof(Detail)); Notify(nameof(Inventory));
        Notify(nameof(LastCatch)); Notify(nameof(Distance)); Notify(nameof(TimeLeft)); Notify(nameof(Zone));
    }
}
