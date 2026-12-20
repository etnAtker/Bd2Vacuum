using System.Diagnostics;
using Bd2Vacuum.Protocol;

namespace Bd2Vacuum;

public sealed class RoutineRunner(ProbeClient client)
{
    private readonly SemaphoreSlim input = new(1);
    private volatile bool paused;
    private readonly Stopwatch clock = new();
    private IRoutineSession? activeMachine;
    public bool Paused => paused;
    public event Action<RoutineStatus>? Updated;

    public async Task RunAsync(IRoutine routine, ExecutionSettings settings, CancellationToken token)
    {
        var initial = client.Latest ?? throw new InvalidOperationException("尚未收到游戏观测");
        settings = settings with { }; settings.Validate();
        var machine = routine.CreateSession(initial, settings); activeMachine = machine; clock.Restart();
        try
        {
            await client.WatchAsync(routine.Watch, token);
            await client.CommandAsync(new() { Kind = "begin" }, token);
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(routine is FishingRoutine ? 25 : 100));
            while (await timer.WaitForNextTickAsync(token))
            {
                if (!client.Connected || client.StateAgeMs > 1500) throw new IOException("探针观测已中断");
                await input.WaitAsync(token);
                try
                {
                    if (paused) continue;
                    var state = client.Latest!;
                    var command = machine.Advance(clock.ElapsedMilliseconds + 1, state);
                    Updated?.Invoke(machine.Status);
                    if (machine.Finished) break;
                    if (command == null) continue;
                    command.Width = state.Width; command.Height = state.Height;
                    if (command.Target?.StartsWith("fishing.", StringComparison.Ordinal) != true &&
                        (command.Kind != "key" || command.Target?.StartsWith("map.step:", StringComparison.Ordinal) != true))
                        command.HoldMs = settings.HoldMs;
                    var receipt = await client.CommandAsync(command, token);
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
