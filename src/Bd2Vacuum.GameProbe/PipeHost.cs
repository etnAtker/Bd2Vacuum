using System;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Bd2Vacuum.Protocol;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace Bd2Vacuum.GameProbe;

internal sealed class PipeHost : IDisposable
{
    private readonly JsonSerializerSettings json = new JsonSerializerSettings
    {
        ContractResolver = new CamelCasePropertyNamesContractResolver(), NullValueHandling = NullValueHandling.Ignore
    };
    private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
    private readonly ConcurrentQueue<Tuple<int, Packet>> incoming = new ConcurrentQueue<Tuple<int, Packet>>();
    private readonly ConcurrentQueue<Packet> outgoing = new ConcurrentQueue<Packet>();
    private readonly Action<Exception> failed;
    private readonly string name;
    private NamedPipeServerStream? pipe;
    private Packet? latestState;
    private int generation;
    public bool Connected => pipe?.IsConnected == true;

    public PipeHost(int processId, Action<Exception> failed)
    {
        name = "bd2vacuum-" + processId; this.failed = failed;
        _ = Task.Run(RunAsync);
    }
    public bool TryRead(out Packet? packet)
    {
        while (incoming.TryDequeue(out var item))
            if (item.Item1 == Volatile.Read(ref generation)) { packet = item.Item2; return true; }
        packet = null; return false;
    }
    public void Send(Packet packet)
    {
        if (!Connected) return;
        if (packet.Type == "snapshot") Interlocked.Exchange(ref latestState, packet);
        else outgoing.Enqueue(packet);
    }
    private async Task RunAsync()
    {
        while (!lifetime.IsCancellationRequested)
        {
            var current = Interlocked.Increment(ref generation);
            try
            {
                using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                pipe = server;
                await server.WaitForConnectionAsync(lifetime.Token);
                using var session = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                incoming.Enqueue(Tuple.Create(current, new Packet { Type = "connected" }));
                var writer = Task.Run(async () =>
                {
                    using var stream = new StreamWriter(server, new UTF8Encoding(false), 4096, true) { AutoFlush = true, NewLine = "\n" };
                    try
                    {
                        while (!session.IsCancellationRequested)
                        {
                            while (outgoing.TryDequeue(out var packet)) await stream.WriteLineAsync(JsonConvert.SerializeObject(packet, json));
                            var state = Interlocked.Exchange(ref latestState, null);
                            if (state != null) await stream.WriteLineAsync(JsonConvert.SerializeObject(state, json));
                            await Task.Delay(20, session.Token);
                        }
                    }
                    catch (OperationCanceledException) { }
                    catch (IOException) { server.Dispose(); }
                });
                try
                {
                    using var reader = new StreamReader(server, new UTF8Encoding(false), false, 4096, true);
                    string? line;
                    while ((line = await reader.ReadLineAsync()) != null)
                    {
                        var packet = JsonConvert.DeserializeObject<Packet>(line, json) ?? throw new InvalidDataException("空报文");
                        if (packet.Version != ProtocolVersion.Current) throw new InvalidDataException("协议版本不一致，请同时更新应用与游戏探针");
                        incoming.Enqueue(Tuple.Create(current, packet));
                    }
                }
                finally { session.Cancel(); server.Dispose(); await writer; }
            }
            catch (Exception error) when (error is IOException || error is ObjectDisposedException || error is OperationCanceledException)
            { if (!lifetime.IsCancellationRequested && !(error is IOException)) failed(error); }
            catch (Exception error) { failed(error); }
            finally
            {
                pipe = null; Interlocked.Exchange(ref latestState, null);
                while (outgoing.TryDequeue(out _)) { }
                incoming.Enqueue(Tuple.Create(current, new Packet { Type = "disconnected" }));
            }
        }
    }
    public void Dispose() { lifetime.Cancel(); pipe?.Dispose(); }
}
