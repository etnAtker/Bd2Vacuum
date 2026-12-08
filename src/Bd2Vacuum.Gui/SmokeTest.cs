using System.IO.Pipes;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Bd2Vacuum.Protocol;

namespace Bd2Vacuum.Gui;

// 使用隔离命名管道验证本应用，不连接或操作真实游戏。
internal static class SmokeTest
{
    internal static bool Failed { get; private set; }
    public static MainViewModel CreateModel(string outputDirectory)
    {
        var root = Path.GetFullPath(outputDirectory);
        var routines = Path.Combine(root, "routines"); Directory.CreateDirectory(routines);
        foreach (var source in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "routines"), "*.routine.yaml", SearchOption.AllDirectories))
            File.Copy(source, Path.Combine(routines, Path.GetFileName(source)), true);
        return new(Path.Combine(root, "sessions"), routines);
    }

    public static async Task RunAsync(MainWindow window, string outputDirectory)
    {
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var server = new NamedPipeServerStream("bd2vacuum-" + Environment.ProcessId, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        Task? peer = null;
        RoutineEditor? editor = null;
        try
        {
            Directory.CreateDirectory(outputDirectory);
            var model = window.Model;
            var tabs = window.FindControl<TabControl>("MainTabs")!;
            var installation = window.FindControl<StackPanel>("InstallPanel")!;
            if (model.Routines.Count == 0 || tabs.SelectedIndex != 0 || !installation.IsEffectivelyVisible)
                throw new InvalidDataException("默认状态页、左栏安装区或任务加载失败");
            if (!tabs.Items.OfType<TabItem>().Select(tab => tab.Header?.ToString()).SequenceEqual(["状态与任务", "Debug"]))
                throw new InvalidDataException("主 Tab 布局不符合约定");
            var debugTabs = window.FindControl<TabControl>("DebugTabs")!;
            if (!debugTabs.Items.OfType<TabItem>().Select(tab => tab.Header?.ToString()).SequenceEqual(["实时状态", "历史报文", "控件点击测试"]))
                throw new InvalidDataException("Debug 子页布局不符合约定");
            if (window.FindControl<Button>("InstallBepInExButton")?.Command != model.InstallBepInExCommand ||
                window.FindControl<Button>("InstallButton")?.Command != model.InstallCommand)
                throw new InvalidDataException("两个安装按钮未分别绑定命令");
            if (!Version.TryParse(model.PackageVersion, out _)) throw new InvalidDataException("发布包探针版本读取失败");
            await Render(window, "home.png");
            if (installation.TranslatePoint(default, window)!.Value.X >= tabs.TranslatePoint(default, window)!.Value.X)
                throw new InvalidDataException("安装区不在左栏");
            var graph = window.FindControl<RoutineGraph>("FlowGraph")!;
            if (graph.HasCurrentState) throw new InvalidDataException("待命时仍有当前节点高亮");

            var originalDirectory = model.GameDirectory;
            var fixture = Path.Combine(Path.GetFullPath(outputDirectory), "game-installation-directory-with-a-long-name");
            var fixtureProbe = Path.Combine(fixture, "BepInEx/plugins/Bd2Vacuum/Bd2Vacuum.GameProbe.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(fixtureProbe)!);
            File.Copy(Path.Combine(AppContext.BaseDirectory, "probe/files/BepInEx/plugins/Bd2Vacuum/Bd2Vacuum.GameProbe.dll"), fixtureProbe, true);
            try
            {
                model.GameDirectory = fixture;
                if (model.ProbeVersionText != "无需更新：" + model.PackageVersion || !model.CanConnect)
                    throw new InvalidDataException("同版本提示不正确或阻止了重新安装");
                await Render(window, "long-directory.png");
                var installButton = window.FindControl<Button>("InstallButton")!;
                if (!installButton.IsEnabled || installButton.Content?.ToString() != "安装 / 更新探针")
                    throw new InvalidDataException("同版本时安装按钮被改动");
                var box = window.FindControl<TextBox>("GameDirectoryBox")!;
                if (box.GetVisualDescendants().OfType<TextPresenter>().Single().TextLayout.TextLines.Count < 2)
                    throw new InvalidDataException("长目录未换行显示");
                File.Delete(fixtureProbe); model.GameDirectory = fixture;
                if (model.ProbeVersionText != $"待安装版本：{model.PackageVersion}\n游戏内版本：未安装" || !model.CanConnect)
                    throw new InvalidDataException("未安装时的版本提示不正确");
            }
            finally { model.GameDirectory = originalDirectory; }

            peer = ServeMockAsync(server, model.PackageVersion, lifetime.Token);
            model.Games.Clear();
            var game = new GameProcess(Environment.ProcessId, "BrownDust II", "");
            model.Games.Add(game); model.SelectedGame = game;
            await CheckInteractionStylesAsync(window, Render);
            await model.ConnectAsync();
            await WaitUntil(() => model.LoadedVersion == model.PackageVersion);
            await WaitUntil(() => model.CanStart);
            var execution = model.StartAsync();
            await WaitUntil(() => model.CurrentStateId == "battle" && model.IsRunning);
            if (window.FindControl<ComboBox>("GameSelector")!.IsEnabled || window.FindControl<ComboBox>("RoutineSelector")!.IsEnabled)
                throw new InvalidDataException("执行期间下拉框未锁定");

            await Render(window, "flow-connected.png");
            if (graph.NodeCount != model.Definition!.States.Count || !graph.HasCurrentState || graph.EdgeCount == 0)
                throw new InvalidDataException("状态图节点、连线或当前高亮缺失");
            tabs.SelectedIndex = 1;
            debugTabs.SelectedIndex = 2; await Render(window, "click-test.png");
            if (!window.FindControl<ListBox>("ClickTestTargets")!.IsEffectivelyVisible)
                throw new InvalidDataException("控件点击测试未显示在 Debug 子页");
            debugTabs.SelectedIndex = 0; await Render(window, "debug-live.png");
            debugTabs.SelectedIndex = 1;
            model.SelectedPacket = model.Packets.LastOrDefault(packet => packet.Type == "snapshot");
            await Render(window, "debug-history.png");
            if (model.RawState.Length == 0 || model.PacketText.Length == 0 || !model.ConnectionText.StartsWith("探针 ", StringComparison.Ordinal))
                throw new InvalidDataException("Debug 观测缺失或连接状态未随新观测恢复");
            await model.StopAsync(); await execution;
            tabs.SelectedIndex = 0;
            await Render(window, "stopped.png");
            if (graph.HasCurrentState) throw new InvalidDataException("停止后仍有当前节点高亮");

            var original = model.RawYaml;
            editor = new(model) { ShowActivated = false };
            var dialog = editor.ShowDialog<bool>(window);
            editor.Model.Text = original + "\n# 未保存编辑\n";
            await Render(editor, "editor.png");
            await CheckInteractionStylesAsync(editor, Render);
            editor.Close(false); await dialog; editor = null;
            if (model.RawYaml != original || File.ReadAllText(model.SelectedRoutine!.Path) != original)
                throw new IOException("取消编辑修改了任务");

            editor = new(model) { ShowActivated = false };
            dialog = editor.ShowDialog<bool>(window);
            editor.Model.Text = original + "\nunknown: invalid\n";
            editor.Model.SaveCommand.Execute(null);
            await WaitUntil(() => editor.Model.SaveCommand.CanExecute(null));
            if (editor.Model.Feedback.Length == 0 || model.RawYaml != original)
                throw new InvalidDataException("无效 YAML 保存未被拒绝");
            editor.Model.Text = original + "\n# GUI 自检保存\n";
            editor.Model.SaveCommand.Execute(null);
            await dialog.WaitAsync(TimeSpan.FromSeconds(4)); editor = null;
            if (!model.RawYaml.EndsWith("# GUI 自检保存\n", StringComparison.Ordinal) ||
                File.ReadAllText(model.SelectedRoutine!.Path) != model.RawYaml || graph.NodeCount != model.Definition!.States.Count)
                throw new IOException("YAML 保存或图更新失败");
            await Render(window, "idle.png");
            if (graph.HasCurrentState) throw new InvalidDataException("编辑后待命时仍有当前节点高亮");

            File.AppendAllText(model.SelectedRoutine.Path, "# 外部编辑\n");
            var refused = false;
            try { await model.SaveYamlAsync(model.RawYaml + "# 新草稿\n"); }
            catch (IOException) { refused = true; }
            if (!refused) throw new IOException("未保护外部编辑");
            await model.DisconnectAsync(); await peer.WaitAsync(TimeSpan.FromSeconds(3));
            File.WriteAllText(Path.Combine(outputDirectory, "result.txt"),
                $"通过：默认状态页、独立安装按钮、长目录换行、同版本无需更新、控件普通/hover/按下/焦点/禁用及下拉展开的文字对比度、已连接和执行中下拉框、状态图 {graph.NodeCount} 节点与 {graph.EdgeCount} 连线及高亮、待命和停止无高亮、Debug 实时/历史/控件点击测试子页、编辑取消、无效 YAML、保存刷新、外部编辑保护。\n仅使用隔离命名管道，未连接或操作真实游戏。\n");
        }
        catch (Exception error)
        {
            File.WriteAllText(Path.Combine(outputDirectory, "error.txt"), error.ToString()); Failed = true;
        }
        finally
        {
            editor?.Close(false);
            await window.Model.ShutdownAsync();
            lifetime.Cancel(); server.Dispose();
            if (peer != null)
                try { await peer; } catch (Exception error) when (error is OperationCanceledException or IOException or ObjectDisposedException) { }
            window.Close();
        }

        async Task Render(Control surface, string file)
        {
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            await Task.Delay(200);
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)surface.Bounds.Width, (int)surface.Bounds.Height));
            bitmap.Render(surface); bitmap.Save(Path.Combine(outputDirectory, file), PngBitmapEncoderOptions.Default);
        }
    }
    private static async Task CheckInteractionStylesAsync(Window window, Func<Control, string, Task> render)
    {
        var controls = window.GetVisualDescendants().OfType<Control>()
            .Where(control => control.IsEffectivelyVisible && control is Button { Content: string } or ComboBox or TextBox).ToArray();
        var enabled = controls.Select(control => control.IsEnabled).ToArray();
        string[] pseudoClasses = [":pointerover", ":pressed", ":focus", ":focus-visible"];
        try
        {
            foreach (var state in new[] { "normal", "hover", "pressed", "focus", "disabled" })
            {
                foreach (var control in controls)
                {
                    control.SetCurrentValue(InputElement.IsEnabledProperty, state != "disabled");
                    var classes = (IPseudoClasses)control.Classes;
                    foreach (var name in pseudoClasses) classes.Remove(name);
                    if (state is "hover" or "pressed") classes.Add(":pointerover");
                    if (state == "pressed") { classes.Add(":pressed"); classes.Add(":focus"); }
                    if (state == "focus") { classes.Add(":focus"); classes.Add(":focus-visible"); }
                }
                await render(window, (window is RoutineEditor ? "editor-controls-" : "controls-") + state + ".png");
                foreach (var control in controls)
                {
                    if (control is Button button)
                    {
                        var content = button.GetTemplateDescendants().OfType<ContentPresenter>().Single(part => part.Name == "PART_ContentPresenter");
                        CheckContrast(content.Foreground, content.Background, $"按钮 {button.Content} / {state}");
                    }
                    else if (control is ComboBox combo)
                    {
                        var background = combo.GetTemplateDescendants().OfType<Border>().Single(part => part.Name == "Background");
                        var content = combo.GetTemplateDescendants().OfType<ContentControl>().Single(part => part.Name == "ContentPresenter");
                        CheckContrast(content.Foreground, background.Background, $"下拉框 {combo.Name} / {state}");
                    }
                    else if (control is TextBox box)
                    {
                        var background = box.GetTemplateDescendants().OfType<Border>().Single(part => part.Name == "PART_BorderElement");
                        CheckContrast(box.Foreground, background.Background, $"输入框 {box.Name} / {state}");
                    }
                }
            }
        }
        finally
        {
            for (var index = 0; index < controls.Length; index++)
            {
                foreach (var name in pseudoClasses) ((IPseudoClasses)controls[index].Classes).Remove(name);
                controls[index].SetCurrentValue(InputElement.IsEnabledProperty, enabled[index]);
            }
        }
        if (window is RoutineEditor) return;
        var selector = window.FindControl<ComboBox>("RoutineSelector")!;
        selector.IsDropDownOpen = true;
        try
        {
            await Task.Delay(100);
            var popup = selector.GetTemplateDescendants().OfType<Popup>().Single();
            await render(popup.Child!, "dropdown.png");
            var item = (ComboBoxItem)selector.ContainerFromIndex(0)!;
            var content = item.GetTemplateDescendants().OfType<ContentPresenter>().Single();
            CheckContrast(content.Foreground, content.Background, "下拉列表选中项");
        }
        finally { selector.IsDropDownOpen = false; }
    }
    private static void CheckContrast(IBrush? foreground, IBrush? background, string description)
    {
        if (foreground is not ISolidColorBrush ink || background is not ISolidColorBrush fill)
            throw new InvalidDataException("未能读取颜色：" + description);
        static double Luminance(Color color)
        {
            static double Linear(byte channel) { var value = channel / 255d; return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4); }
            return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        }
        static Color Composite(ISolidColorBrush brush, Color paper)
        {
            var alpha = brush.Color.A / 255d * brush.Opacity;
            byte Channel(byte value, byte behind) => (byte)Math.Round(value * alpha + behind * (1 - alpha));
            return Color.FromRgb(Channel(brush.Color.R, paper.R), Channel(brush.Color.G, paper.G), Channel(brush.Color.B, paper.B));
        }
        var paper = Composite(fill, Colors.White);
        var first = Luminance(Composite(ink, paper)); var second = Luminance(paper);
        var ratio = (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
        if (ratio < 4.5) throw new InvalidDataException($"文字对比度不足：{description}，{ink.Color} / {fill.Color}，{ratio:F2}:1");
    }
    private static async Task WaitUntil(Func<bool> ready)
    {
        for (var index = 0; index < 50; index++) { if (ready()) return; await Task.Delay(50); }
        throw new TimeoutException("GUI 自检等待条件超时");
    }
    private static async Task ServeMockAsync(NamedPipeServerStream pipe, string version, CancellationToken token)
    {
        await pipe.WaitForConnectionAsync(token);
        using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        using var writing = new SemaphoreSlim(1);
        using var session = CancellationTokenSource.CreateLinkedTokenSource(token);
        long sequence = 0;
        async Task Send(Packet packet)
        {
            await writing.WaitAsync(token);
            try { await writer.WriteLineAsync(WireJson.Encode(packet)); }
            finally { writing.Release(); }
        }
        await Send(new() { Type = "hello", Hello = new() { ProcessId = Environment.ProcessId, PluginVersion = version, InputSystemVersion = "自检" } });
        var snapshots = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
            while (await timer.WaitForNextTickAsync(session.Token))
                await Send(new() { Type = "snapshot", State = new()
                {
                    Sequence = Interlocked.Increment(ref sequence), UtcTicks = DateTime.UtcNow.Ticks, Frame = (int)sequence,
                    Width = 1920, Height = 1080, InputModule = "隔离自检",
                    Quest = new() { PackId = 1, Difficulty = 0, Id = 4, Kind = "TargetBattle" },
                    Battle = new() { Playing = true, Started = true, Auto = true },
                    Ui = new() { ["battle.auto"] = new() { Clickable = true, X = 1600, Y = 60 } }
                } });
        }, token);
        try
        {
            while (await reader.ReadLineAsync(token) is { } line)
            {
                var packet = WireJson.Decode(line);
                if (packet.Type != "command") continue;
                if (packet.Command!.Kind is not ("begin" or "release")) throw new InvalidOperationException("GUI 自检不应发送点击或按键");
                await Send(new() { Type = "result", Id = packet.Id, Result = new() { Success = true, AfterSequence = sequence } });
            }
        }
        finally
        {
            session.Cancel();
            try { await snapshots; } catch (OperationCanceledException) { }
        }
    }
}
