using System.Diagnostics;
using Bd2Vacuum.Protocol;

namespace Bd2Vacuum;

public sealed class RoutineRunner(ProbeClient client)
{
    private readonly SemaphoreSlim input = new(1);
    private volatile bool paused;
    private readonly Stopwatch clock = new();
    private RoutineMachine? activeMachine;
    public bool Paused => paused;
    public event Action<RoutineStatus>? Updated;

    public async Task RunAsync(RoutineDefinition definition, CancellationToken token)
    {
        var initial = client.Latest ?? throw new InvalidOperationException("尚未收到游戏观测");
        if (initial.Quest == null) throw new InvalidOperationException("当前没有可读取的主线进度");
        var scope = (initial.Quest.PackId, initial.Quest.Difficulty);
        var machine = new RoutineMachine(definition); activeMachine = machine; clock.Restart();
        try
        {
            await client.WatchAsync(definition.Watch, token);
            await client.CommandAsync(new() { Kind = "begin" }, token);
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
            while (await timer.WaitForNextTickAsync(token))
            {
                if (!client.Connected || client.StateAgeMs > 1500) throw new IOException("探针观测已中断");
                await input.WaitAsync(token);
                try
                {
                    if (paused) continue;
                    var state = client.Latest!;
                    if (state.Battle?.LoseVisible == true) throw new InvalidOperationException("战斗失败，请手动处理");
                    if (state.Quest != null && (state.Quest.PackId, state.Quest.Difficulty) != scope)
                        throw new InvalidOperationException("章节或难度已变化，任务已停止");
                    var target = machine.Advance(clock.ElapsedMilliseconds + 1, state);
                    Updated?.Invoke(machine.Status);
                    if (machine.Finished) break;
                    if (target == null) continue;
                    var receipt = await client.CommandAsync(new() { Kind = "click", Target = target, Width = state.Width, Height = state.Height }, token);
                    machine.ActionCompleted(Math.Max(receipt.AfterSequence, client.Latest?.Sequence ?? -1), receipt.Interrupted);
                }
                finally { input.Release(); }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { machine.Stop(); }
        catch (Exception error) { machine.Fail(error.Message); }
        finally
        {
            if (client.Connected)
            {
                try { await client.CommandAsync(new() { Kind = "release" }); }
                catch (Exception error) { machine.Fail("释放输入失败：" + error.Message); }
            }
            Updated?.Invoke(machine.Status);
        }
    }

    public async Task PauseAsync()
    {
        paused = true;
        await input.WaitAsync();
        try { clock.Stop(); activeMachine?.ResetObservations(); await client.CommandAsync(new() { Kind = "release" }); }
        finally { input.Release(); }
    }
    public async Task ResumeAsync()
    {
        await input.WaitAsync();
        try { await client.CommandAsync(new() { Kind = "begin" }); activeMachine?.ResetObservations(); clock.Start(); paused = false; }
        finally { input.Release(); }
    }
}
