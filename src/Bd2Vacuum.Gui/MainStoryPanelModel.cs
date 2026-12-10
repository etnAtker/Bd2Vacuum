namespace Bd2Vacuum.Gui;

public sealed class MainStoryPanelModel : RoutinePanelModel
{
    private string? currentStage;
    public string? CurrentStage { get => currentStage; private set => Set(ref currentStage, value); }

    public override void UpdateStatus(RoutineStatus? status)
    {
        CurrentStage = status?.Phase is "running" or "confirming" ? status.State switch
        {
            "battle-entry" => "battle",
            "returning" => "exploration",
            var state => state
        } : null;
    }
}
