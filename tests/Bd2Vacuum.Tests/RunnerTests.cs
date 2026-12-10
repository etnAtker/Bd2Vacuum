using System.IO.Pipes;
using System.Text;
using Bd2Vacuum;
using Bd2Vacuum.Protocol;

internal static class RunnerTests
{
    public static async Task RunAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var id = Random.Shared.Next(2000000, 3000000);
        using var pipe = new NamedPipeServerStream("bd2vacuum-" + id, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var commands = new List<InputCommand>();
        var server = ServeAsync();
        await using (var client = new ProbeClient())
        {
            await client.ConnectAsync(id, timeout.Token);
            while (client.Latest == null) await Task.Delay(10, timeout.Token);
            var runner = new RoutineRunner(client);
            RoutineStatus? status = null;
            runner.Updated += value => status = value;
            await runner.RunAsync(new ClickRoutine(), new() { HoldMs = 321 }, timeout.Token);
            if (status?.Phase != "completed") throw new Exception("无主线进度任务未完成：" + status);
        }
        await server;
        var click = commands.Single(command => command.Kind == "click");
        if (click.HoldMs != 321 || click.Width != 1920 || click.Height != 1080 || commands[^1].Kind != "release")
            throw new Exception("通用输入设置、尺寸或任务结束释放缺失");

        async Task ServeAsync()
        {
            await pipe.WaitForConnectionAsync(timeout.Token);
            using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            using var gate = new SemaphoreSlim(1);
            using var session = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            long sequence = 0;
            var clicked = false;
            async Task Send(Packet packet)
            {
                await gate.WaitAsync(timeout.Token);
                try { await writer.WriteLineAsync(WireJson.Encode(packet)); }
                finally { gate.Release(); }
            }
            var snapshots = Task.Run(async () =>
            {
                using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
                while (await timer.WaitForNextTickAsync(session.Token))
                    await Send(new() { Type = "snapshot", State = new()
                    {
                        Sequence = Interlocked.Increment(ref sequence), Width = 1920, Height = 1080,
                        Battle = new() { LoseVisible = true },
                        Ui = Volatile.Read(ref clicked) ? new() : new() { ["test.click"] = new() { Clickable = true } }
                    } });
            }, timeout.Token);
            try
            {
                while (await reader.ReadLineAsync(timeout.Token) is { } line)
                {
                    var request = WireJson.Decode(line);
                    if (request.Command is not { } command) continue;
                    commands.Add(command);
                    if (command.Kind == "click") Volatile.Write(ref clicked, true);
                    await Send(new() { Type = "result", Id = request.Id,
                        Result = new() { Success = true, AfterSequence = sequence } });
                }
            }
            finally
            {
                session.Cancel();
                try { await snapshots; } catch (OperationCanceledException) { }
            }
        }
    }

    private sealed class ClickRoutine : IRoutine
    {
        public string Name => "无主线依赖的测试任务";
        public Watch Watch { get; } = new() { Targets = ["test.click"] };
        public string? CheckStart(Observation observation) => null;
        public IRoutineSession CreateSession(Observation initial, ExecutionSettings settings) => new RoutineMachine(
            new("click", new Dictionary<string, StateDefinition>
            {
                ["click"] = new("click", "点击", false, 5000,
                    [new("done", state => RoutineMachine.CanClick("test.click", state), "test.click",
                        state => RoutineMachine.Absent("test.click", state))]),
                ["done"] = new("done", "完成", true, 1, [])
            }), settings);
    }
}
