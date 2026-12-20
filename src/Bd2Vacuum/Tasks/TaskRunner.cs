using System.Diagnostics;

namespace Bd2Vacuum;

// 每轮只允许一个未完成的动作。观测序号取 Unity 帧号，暂停期间不累计超时。
internal sealed class TaskRunner
{
    private readonly Stopwatch clock = new();
    private IRoutineSession? session;
    private int hold;
    public bool Running => session is { Finished: false };
    public bool Paused { get; private set; }
    public bool Pending { get; private set; }
    public RoutineStatus? Status => session?.Status;
    public TimeSpan Elapsed => clock.Elapsed;

    public void Start(IRoutine task, GameFrame first, ExecutionSettings settings)
    {
        if (Running) throw new InvalidOperationException("已有任务正在运行");
        settings.Validate();
        session = task.CreateSession(first, settings);
        hold = settings.HoldMs;
        Pending = Paused = false;
        clock.Restart();
    }

    public GameAction? Tick(GameFrame frame)
    {
        if (!Running || Paused || Pending) return null;
        var action = session!.Advance(clock.ElapsedMilliseconds + 1, frame);
        if (!Running) { clock.Stop(); return null; }
        if (action == null) return null;
        action.Width = frame.Width;
        action.Height = frame.Height;
        if (action.Target?.StartsWith("fishing.", StringComparison.Ordinal) != true &&
            action.Target?.StartsWith("map.step:", StringComparison.Ordinal) != true)
            action.HoldMs = hold;
        Pending = true;
        return action;
    }

    public void Complete(long frame, bool interrupted)
    {
        if (!Pending) return;
        Pending = false;
        session!.ActionCompleted(frame, interrupted);
        if (!Running) clock.Stop();
    }

    public void Pause(bool pause)
    {
        if (Pending || !Running) return;
        Paused = pause;
        session!.ResetObservations();
        if (pause) clock.Stop(); else clock.Start();
    }

    public void Stop(string? error = null)
    {
        if (Running)
        {
            if (error != null) session!.Fail(error);
            else session!.Stop();
        }
        clock.Stop();
        Paused = Pending = false;
    }

    public void Clear() { Stop(); session = null; clock.Reset(); }
}
