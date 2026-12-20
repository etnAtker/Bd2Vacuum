using System;
using System.Diagnostics;
using BepInEx;
using Bd2Vacuum.Protocol;
using UnityEngine;

namespace Bd2Vacuum.GameProbe;

[BepInPlugin(PluginId, "棕色吸尘器", PluginVersion)]
public sealed class ProbePlugin : BaseUnityPlugin
{
    public const string PluginId = "io.github.bd2vacuum.gameprobe";
    private const string PluginVersion = "0.6.8";
    private readonly GameReader reader = new GameReader();
    private PipeHost? host;
    private UnityInput? input;
    private Watch watch = new Watch();
    private long sequence;
    private float nextSample, lastHeartbeat;
    private bool failed;

    private void Awake()
    {
        try
        {
            var expected = Config.Bind("Compatibility", "ExpectedModuleVersionId", "", "构建包记录的游戏程序集版本。").Value;
            var actual = typeof(PackManager).Assembly.ManifestModule.ModuleVersionId.ToString("D");
            if (actual != expected) throw new InvalidOperationException("游戏程序集版本不匹配，请重新构建和安装探针。实际 MVID：" + actual);
            host = new PipeHost(Process.GetCurrentProcess().Id, error => Logger.LogError(error));
            input = new UnityInput(reader, Reply, Record);
            Logger.LogInfo("棕色吸尘器探针已启动，等待本地管道连接。");
        }
        catch (Exception error) { Logger.LogError(error); Shutdown(); }
    }
    private void Update()
    {
        if (host == null || input == null) return;
        try
        {
            if (input.Active && (!host.Connected || Time.realtimeSinceStartup - lastHeartbeat > 2f)) input.Release();
            while (host.TryRead(out var packet)) Handle(packet!);
            input.Update();
            if (failed || !host.Connected || Time.realtimeSinceStartup < nextSample) return;
            var state = reader.Capture(watch);
            nextSample = Time.realtimeSinceStartup + (input.Active && state.Fishing != null ? 0.04f : 0.1f);
            state.Sequence = ++sequence; state.UtcTicks = DateTime.UtcNow.Ticks; state.Frame = Time.frameCount;
            state.InputActive = input.Active; state.VirtualMouseBound = input.MouseBound; state.VirtualKeyboardBound = input.KeyboardBound;
            if (state.MapResource != null) state.MapResource.DirectionKeys = input.Active && input.DirectionKeys;
            host.Send(new Packet { Type = "snapshot", State = state });
        }
        catch (Exception error)
        {
            input.Release(); failed = true;
            host.Send(new Packet { Type = "error", Error = error.ToString() });
            Logger.LogError(error);
        }
    }
    private void Handle(Packet packet)
    {
        try
        {
            switch (packet.Type)
            {
                case "connected":
                    input!.Release(); watch = new Watch(); lastHeartbeat = Time.realtimeSinceStartup;
                    host!.Send(new Packet { Type = "hello", Hello = new Hello { ProcessId = Process.GetCurrentProcess().Id,
                        PluginVersion = PluginVersion, GameMvid = typeof(PackManager).Assembly.ManifestModule.ModuleVersionId.ToString("D"),
                        InputSystemVersion = typeof(UnityEngine.InputSystem.InputSystem).Assembly.GetName().Version.ToString() } });
                    break;
                case "disconnected": input!.Release(); break;
                case "heartbeat": lastHeartbeat = Time.realtimeSinceStartup; break;
                case "watch":
                    var requested = packet.Watch ?? throw new InvalidOperationException("缺少观测声明");
                    foreach (var topic in requested.Topics)
                        if (topic != "quest" && topic != "quicklyQuest" && topic != "battle" &&
                            topic != "equipmentCollection" && topic != "equipmentCrafting" && topic != "mapResource" && topic != "fishing")
                            throw new InvalidOperationException("未知数据组：" + topic);
                    foreach (var target in requested.Targets) reader.Resolve(target);
                    watch = requested; nextSample = 0; break;
                case "command":
                    var command = packet.Command ?? throw new InvalidOperationException("缺少输入动作");
                    if (command.Kind == "release") { input!.Release(); Reply(packet.Id, true, null); }
                    else if (failed) throw new InvalidOperationException("观测已因读取错误停止，请检查错误报文并重新加载探针");
                    else if (command.Kind == "begin") { lastHeartbeat = Time.realtimeSinceStartup; input!.Begin(); Reply(packet.Id, true, null); }
                    else input!.Execute(packet);
                    break;
                default: throw new InvalidOperationException("未知报文：" + packet.Type);
            }
        }
        catch (Exception error)
        {
            if (packet.Type == "command") Reply(packet.Id, false, error.Message);
            else host!.Send(new Packet { Type = "error", Error = error.Message });
        }
    }
    private void Reply(long id, bool success, string? error, bool interrupted = false) => host?.Send(new Packet
        { Type = "result", Id = id, Result = new InputResult { Success = success, Interrupted = interrupted, AfterSequence = sequence, Error = error } });
    private void Record(InputRecord record)
    {
        if (host?.Connected != true) return;
        record.Sequence = ++sequence; record.UtcTicks = DateTime.UtcNow.Ticks; record.Frame = Time.frameCount;
        host.Send(new Packet { Type = "input", Input = record }); nextSample = 0;
    }
    private void OnDestroy() => Shutdown();
    private void OnApplicationQuit() => Shutdown();
    private void Shutdown()
    {
        failed = true; input?.Dispose(); input = null; host?.Dispose(); host = null;
    }
}
