namespace Bd2Vacuum.Loader;

// 两代业务模块只通过稳定壳共享值和字符串，不传递游戏对象、回调或运行中的任务。
public sealed class PanelState
{
    public bool Expanded, Hidden;
    public float Left, Top, BarLeft = 18, BarTop = 18, Zoom = 1;
    public bool Positioned;
    public int Tab;
    public string? TaskName, Draft;
}

public interface IRuntime
{
    void Initialize(IHost host, PanelState state);
    void Tick();
    void Draw();
    bool CanReload { get; }
    Task Shutdown(PanelState state);
}

public interface IHost
{
    string VersionLabel { get; }
    bool Development { get; }
    string UpdateStatus { get; }
    string? AvailableVersion { get; }
    bool CanCheck { get; }
    void Check();
    void Download();
    void Error(Exception error);
}
