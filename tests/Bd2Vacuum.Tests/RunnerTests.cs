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
            var fishing = new FishingRoutine(new() { MaxCasts = 1, WeakMinPercent = 80, WeakMaxPercent = 93 });
            await client.WatchAsync(fishing.Watch, timeout.Token);
            while (client.Latest?.Fishing == null) await Task.Delay(10, timeout.Token);
            await runner.RunAsync(fishing, new() { HoldMs = 321 }, timeout.Token);
            if (status is not FishingStatus { Phase: "completed", Casts: 1, Catches: 1, Sold: 16 })
                throw new Exception("钓鱼管道会话未完成：" + status);
        }
        await server;
        var click = commands.Single(command => command.Target == "test.click");
        if (click.HoldMs != 321 || click.Width != 1920 || click.Height != 1080 || commands[^1].Kind != "release")
            throw new Exception("通用输入设置、尺寸或任务结束释放缺失");
        var actions = commands.Where(command => command.Target?.StartsWith("fishing.") == true).ToArray();
        if (actions is not [{ Kind: "key", Target: "fishing.cast", Key: "Space", HoldMs: 2000, ReleaseAt: >= 0.7f and <= 0.9f },
            { Kind: "click", Target: "fishing.hook", HoldMs: 50 },
            { Kind: "key", Target: "fishing.fight", Key: "Space", PressOn: not null, AimRatio: >= 0.35f and <= 0.75f,
                WeakAim: { Min: 0.8f, Max: 0.93f, Target: >= 0.8f and <= 0.93f } },
            { Target: "fishing.result", HoldMs: 100 },
            { Target: "fishing.result", HoldMs: 100 },
            { Target: "fishing.sale.open" }, { Target: "fishing.sale.batch" }, { Target: "fishing.sale.all" },
            { Target: "fishing.sale.review" }, { Target: "fishing.sale.confirm", SellCount: 16 },
            { Target: "fishing.sale.close" }] || actions.Any(action => action.HoldMs == 321 ||
                action.Width != 1920 || action.Height != 1080))
            throw new Exception("钓鱼专用输入时序、判定区或尺寸传递失败");

        async Task ServeAsync()
        {
            await pipe.WaitForConnectionAsync(timeout.Token);
            using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            using var gate = new SemaphoreSlim(1);
            using var session = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            long sequence = 0;
            var clicked = false;
            var fishingStep = -1;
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
                {
                    var state = new Observation
                    {
                        Sequence = Interlocked.Increment(ref sequence), Width = 1920, Height = 1080,
                        Battle = new() { LoseVisible = true },
                        Ui = Volatile.Read(ref clicked) ? new() : new() { ["test.click"] = new() { Clickable = true } }
                    };
                    var step = Volatile.Read(ref fishingStep);
                    if (step >= 0)
                    {
                        var (phase, target) = step switch
                        {
                            0 or 11 => ("None", "cast"),
                            1 => ("BiteDetected", "hook"),
                            2 => ("Fighting", "fight"),
                            // 首次点击确实分发，但窗口仍在。第二次操作后才恢复待机。
                            3 or 4 => ("Caught", "result"),
                            5 => ("None", "sale.open"),
                            6 => ("None", "sale.batch"),
                            7 => ("None", "sale.all"),
                            8 => ("None", "sale.review"),
                            9 => ("None", "sale.confirm"),
                            10 => ("None", "sale.close"),
                            _ => throw new InvalidOperationException("钓鱼输入超出本轮范围")
                        };
                        state.Fishing = new() { AreaId = 1, Phase = phase, CanCast = phase == "None",
                            SupportsCastKey = phase == "None",
                            SupportsWeakAim = phase == "None",
                            Sale = phase == "None" ? new()
                            {
                                Locked = 2, ShopOpen = step is >= 6 and <= 10, SellTab = step is >= 6 and <= 10,
                                Batch = step is >= 7 and <= 9, AllSelected = step is 8 or 9, Selected = step is 8 or 9 ? 16 : 0,
                                ConfirmOpen = step == 9
                            } : null,
                            HookProgress = phase == "BiteDetected" ? 0.5f : null,
                            Capacity = 20, Count = step >= 10 ? 2 : step >= 3 ? 18 : 17, Zone = "weak" };
                        if (step == 5) state.Ui["fishing.cast"] = new() { Clickable = true };
                        state.Ui["fishing." + target] = new() { Clickable = true };
                    }
                    await Send(new() { Type = "snapshot", State = state });
                }
            }, timeout.Token);
            try
            {
                while (await reader.ReadLineAsync(timeout.Token) is { } line)
                {
                    var request = WireJson.Decode(line);
                    if (request.Watch?.Topics.Contains("fishing") == true)
                        Interlocked.CompareExchange(ref fishingStep, 0, -1);
                    if (request.Command is not { } command) continue;
                    commands.Add(command);
                    if (command.Target == "test.click") Volatile.Write(ref clicked, true);
                    if (command.Target?.StartsWith("fishing.") == true) Interlocked.Increment(ref fishingStep);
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
