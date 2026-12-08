using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using Bd2Vacuum.Protocol;

namespace Bd2Vacuum;

public sealed class ProbeClient : IAsyncDisposable
{
    private readonly ConcurrentDictionary<long, TaskCompletionSource<Packet>> pending = new();
    private readonly SemaphoreSlim writing = new(1);
    private readonly CancellationTokenSource lifetime = new();
    private NamedPipeClientStream? connection;
    private StreamWriter? writer;
    private Task? reading, heartbeat;
    private long nextId;
    private Observation? latest;
    private long receivedAt;
    private volatile bool disposing;
    public bool Connected => connection?.IsConnected == true && !lifetime.IsCancellationRequested;
    public Observation? Latest => Volatile.Read(ref latest);
    public double StateAgeMs => receivedAt == 0 ? double.PositiveInfinity : Stopwatch.GetElapsedTime(Interlocked.Read(ref receivedAt)).TotalMilliseconds;
    public event Action<bool, string>? Traffic;
    public event Action<Packet>? Received;
    public event Action<Exception>? Disconnected;

    public async Task ConnectAsync(int processId, CancellationToken cancellationToken = default)
    {
        connection = new(".", "bd2vacuum-" + processId, PipeDirection.InOut, PipeOptions.Asynchronous);
        await connection.ConnectAsync(3000, cancellationToken);
        writer = new(connection, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
        reading = ReadAsync();
        heartbeat = HeartbeatAsync();
    }

    public Task WatchAsync(Watch watch, CancellationToken token = default) => SendAsync(new() { Type = "watch", Watch = watch }, token);

    public async Task<InputResult> CommandAsync(InputCommand command, CancellationToken token = default)
    {
        var id = Interlocked.Increment(ref nextId);
        var completion = new TaskCompletionSource<Packet>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id] = completion;
        try
        {
            await SendAsync(new() { Type = "command", Id = id, Command = command }, token);
            var response = await completion.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            if (response.Result == null || (!response.Result.Success && !response.Result.Interrupted))
                throw new InvalidOperationException(response.Result?.Error ?? "输入失败");
            return response.Result;
        }
        finally { pending.TryRemove(id, out _); }
    }

    private async Task SendAsync(Packet packet, CancellationToken token)
    {
        await writing.WaitAsync(token);
        try
        {
            var line = WireJson.Encode(packet);
            await (writer ?? throw new IOException("探针未连接")).WriteLineAsync(line.AsMemory(), token);
            Traffic?.Invoke(true, line);
        }
        finally { writing.Release(); }
    }

    private async Task ReadAsync()
    {
        try
        {
            using var reader = new StreamReader(connection!, new UTF8Encoding(false), leaveOpen: true);
            while (await reader.ReadLineAsync(lifetime.Token) is { } line)
            {
                var packet = WireJson.Decode(line);
                if (packet.Version != ProtocolVersion.Current) throw new InvalidDataException("协议版本不一致，请同时更新应用与游戏探针");
                if (packet.State != null)
                {
                    Volatile.Write(ref latest, packet.State);
                    Interlocked.Exchange(ref receivedAt, Stopwatch.GetTimestamp());
                }
                Traffic?.Invoke(false, line);
                if (packet.Type == "result" && pending.TryGetValue(packet.Id, out var completion)) completion.TrySetResult(packet);
                Received?.Invoke(packet);
            }
            if (!lifetime.IsCancellationRequested) throw new EndOfStreamException("游戏探针已断开");
        }
        catch (Exception error) when (error is not OperationCanceledException || !lifetime.IsCancellationRequested)
        {
            lifetime.Cancel(); connection?.Dispose();
            foreach (var completion in pending.Values) completion.TrySetException(error);
            if (!disposing) Disconnected?.Invoke(error);
        }
        catch (OperationCanceledException) { }
    }

    private async Task HeartbeatAsync()
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
            while (await timer.WaitForNextTickAsync(lifetime.Token)) await SendAsync(new() { Type = "heartbeat" }, lifetime.Token);
        }
        catch (OperationCanceledException) { }
        catch (IOException) { /* 读取循环统一报告断连。 */ }
        catch (ObjectDisposedException) when (lifetime.IsCancellationRequested) { }
    }

    public async ValueTask DisposeAsync()
    {
        disposing = true;
        if (Connected)
        {
            try { await CommandAsync(new() { Kind = "release" }).WaitAsync(TimeSpan.FromSeconds(1)); }
            catch (Exception error) when (error is IOException or TimeoutException or OperationCanceledException or InvalidOperationException) { }
        }
        lifetime.Cancel(); connection?.Dispose();
        if (reading != null) await reading;
        if (heartbeat != null) await heartbeat;
        foreach (var completion in pending.Values) completion.TrySetCanceled();
        lifetime.Dispose(); writing.Dispose();
    }
}
