using System.IO.Pipes;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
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
        return new(Path.Combine(root, "sessions"), Path.Combine(root, "settings.json"));
    }

    public static async Task RunAsync(MainWindow window, string outputDirectory)
    {
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var server = new NamedPipeServerStream("bd2vacuum-" + Environment.ProcessId, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        Task? peer = null;
        try
        {
            Directory.CreateDirectory(outputDirectory);
            CheckTrafficHistory();
            var model = window.Model;
            var tabs = window.FindControl<TabControl>("MainTabs")!;
            var installation = window.FindControl<StackPanel>("InstallPanel")!;
            if (model.Routines.Count == 0 || tabs.SelectedIndex != 0 || !installation.IsEffectivelyVisible)
                throw new InvalidDataException("默认状态页、左栏安装区或任务加载失败");
            if (!tabs.Items.OfType<TabItem>().Select(tab => tab.Header?.ToString()).SequenceEqual(["任务面板", "任务设置", "Debug"]))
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
            var graph = window.GetVisualDescendants().OfType<MainStoryGraph>().Single();
            if (graph.HasCurrentState) throw new InvalidDataException("待命时仍有当前节点高亮");

            var mainTask = model.SelectedRoutine!;
            model.SelectedRoutine = model.Routines.Single(task => task.Panel is FishingPanelModel);
            var fishing = (FishingPanelModel)model.SelectedRoutine.Panel;
            fishing.UpdateObservation(new()
            {
                Fishing = new() { AreaId = 1, Phase = "Fighting", Count = 17, Capacity = 30, BarWidth = 720, Needle = -144,
                    NormalCenter = -36, NormalWidth = 210, WeakCenter = 132, WeakWidth = 76, Zone = "outside", Seconds = "14", Distance = "220cm" }
            });
            fishing.UpdateStatus(new FishingStatus("Fighting", "running", "瞄准弱点", 8, 6, "龙鱼 x1"));
            await Render(window, "fishing.png");
            if (fishing.Casts != "8" || fishing.Inventory != "17 / 30" ||
                window.GetVisualDescendants().OfType<FishingGauge>().Single().State?.WeakWidth != 76)
                throw new InvalidDataException("钓鱼进度或判定区绑定失败");
            fishing.UpdateObservation(new() { Fishing = new() { Phase = "None", CanCast = true, RequestPending = true } });
            if (fishing.Stage != "等待结算") throw new InvalidDataException("钓鱼回执未完成时显示可抛竿");
            fishing.UpdateObservation(new() { Fishing = new() { Phase = "None" }, Ui = { ["fishing.stamina"] = new() } });
            if (fishing.Stage != "鱼的耐力未耗尽") throw new InvalidDataException("未显示耐力提示");
            tabs.SelectedIndex = 1;
            window.FindControl<TabControl>("TaskSettingsTabs")!.SelectedIndex = 4;
            await Render(window, "settings-fishing.png");
            NumericUpDown FishingInput(string name) => window.GetVisualDescendants().OfType<NumericUpDown>().Single(input => input.Name == name);
            var castInput = FishingInput("MaxCastsInput");
            var autoSell = window.GetVisualDescendants().OfType<CheckBox>().Single(input => input.Name == "AutoSellInput");
            var sellAt = FishingInput("SellAtInput");
            if (autoSell.IsChecked != true || sellAt.Value != 90 || !sellAt.IsEnabled || !fishing.SellPolicy.Contains("90%"))
                throw new InvalidDataException("自动卖鱼默认值或提示错误");
            sellAt.Value = 85;
            autoSell.IsChecked = false;
            if (sellAt.IsEnabled) throw new InvalidDataException("自动卖鱼关闭后阈值仍可编辑");
            var chargeMin = FishingInput("ChargeMinInput");
            var chargeMax = FishingInput("ChargeMaxInput");
            var min = FishingInput("WeakMinInput");
            var max = FishingInput("WeakMaxInput");
            if (castInput.Value != 0 || chargeMin.Value != 70 || chargeMax.Value != 90 || min.Value != 35 || max.Value != 75)
                throw new InvalidDataException("钓鱼竿数、蓄力或暴击区默认值错误");
            castInput.Value = 12;
            chargeMin.Value = 58; chargeMax.Value = 92;
            min.Value = 15; max.Value = 65;
            await model.SaveSettingsAsync();
            var savedFishing = AppSettings.Load(Path.Combine(outputDirectory, "settings.json")).Fishing;
            if (savedFishing is not { MaxCasts: 12, AutoSell: false, SellAtPercent: 85, ChargeMinPercent: 58, ChargeMaxPercent: 92,
                WeakMinPercent: 15, WeakMaxPercent: 65 } || fishing.Limit != "本轮最多 12 竿")
                throw new InvalidDataException("钓鱼竿数、自动卖鱼、蓄力或暴击区保存失败");
            chargeMax.Value = 58;
            try { await model.SaveSettingsAsync(); throw new InvalidOperationException("蓄力上下限相等时仍允许保存"); }
            catch (InvalidDataException error) when (error.Message.Contains("蓄力")) { }
            chargeMax.Value = 92;
            min.Value = 80;
            try { await model.SaveSettingsAsync(); throw new InvalidOperationException("暴击区范围倒置时仍允许保存"); }
            catch (InvalidDataException error) when (error.Message.Contains("暴击区")) { }
            min.Value = 15;
            if (AppSettings.Load(Path.Combine(outputDirectory, "settings.json")).Fishing != savedFishing)
                throw new InvalidDataException("无效暴击区范围覆盖了已保存的钓鱼设置");
            tabs.SelectedIndex = 0;
            model.SelectedRoutine = model.Routines.Single(task => task.Panel is MapResourcePanelModel);
            var mapPanel = (MapResourcePanelModel)model.SelectedRoutine.Panel;
            var mapObservation = new Observation
            {
                MapResource = new()
                {
                    PackId = 1, MapId = 11, Catalyst = 120, ActiveSummon = 2,
                    Packs = [new() { Tab = 3, PackId = 1, DisplayNumber = 7, Name = "山谷", Boxes = 5, Monsters = 3 },
                        new() { Tab = 3, PackId = 2, DisplayNumber = 8, Name = "港口" }],
                    Maps = [new() { MapId = 11, Name = "城镇", Normal = 2, Hidden = 1 },
                        new() { MapId = 12, Name = "森林", Hidden = 2, Summon = -1, Overwhelm = 3 }],
                    Skills = new[] { MapResourcePlanner.Absorb, MapResourcePlanner.Summon, MapResourcePlanner.Overwhelm,
                        MapResourcePlanner.Research }.Select(kind => new MapTalent
                        { Kind = kind, GroupId = kind, Limit = 10, Used = 2, Available = true }).ToArray()
                }
            };
            mapPanel.UpdateObservation(mapObservation);
            await Render(window, "map-resource.png");
            var resourcePanel = window.GetVisualDescendants().OfType<MapResourcePanel>().Single();
            if (!resourcePanel.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "章节列表") ||
                mapPanel.Summary != "主线 7 · 山谷" || mapPanel.AbsorbBudget != "8 / 10" ||
                mapPanel.Maps[0].Summon != "2" || mapPanel.Maps[1].Summon != "—")
                throw new InvalidDataException("地图资源看板或天赋次数显示不正确");
            tabs.SelectedIndex = 1;
            window.FindControl<TabControl>("TaskSettingsTabs")!.SelectedIndex = 3;
            await Render(window, "map-settings.png");
            var mapSettings = window.GetVisualDescendants().OfType<MapResourceSettingsView>().Single();
            var continueOverwhelm = mapSettings.FindControl<CheckBox>("ContinueOverwhelmInput")!;
            mapObservation.MapResource.Skills.Single(skill => skill.Kind == MapResourcePlanner.Absorb).Used = 10;
            mapPanel.UpdateObservation(mapObservation);
            if (continueOverwhelm.IsChecked != false || mapPanel.Maps[1].State != "待核对" || mapPanel.Packs[1].State != "跳过")
                throw new InvalidDataException("吸取耗尽后默认应完成本章制伏并停止切章");
            var remote = mapObservation.MapResource.Maps[1];
            remote.Overwhelm = 0;
            mapPanel.UpdateObservation(mapObservation);
            if (mapPanel.Maps[1].State != "跳过") throw new InvalidDataException("未确认奖励怪仍计划跨图");
            remote.Summon = 1;
            mapPanel.UpdateObservation(mapObservation);
            if (mapPanel.Maps[1].State != "待核对") throw new InvalidDataException("已确认奖励怪未纳入本章路线");
            remote.Summon = -1;
            remote.Overwhelm = 3;
            mapPanel.UpdateObservation(mapObservation);
            continueOverwhelm.IsChecked = true;
            void SelectChapters(string label, bool enabled)
            {
                mapSettings.GetVisualDescendants().OfType<Button>().Single(button => button.Content?.ToString() == label)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (model.MapDraft.Chapters.Any(chapter => chapter.Enabled != enabled))
                    throw new InvalidDataException($"章节{label}失败");
            }
            SelectChapters("全不选", false);
            SelectChapters("全选", true);
            mapSettings.FindControl<ItemsControl>("ChapterList")!.GetVisualDescendants().OfType<CheckBox>().First().IsChecked = false;
            var handles = mapSettings.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("grip")).ToArray();
            var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
            var down = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
            var start = handles[0].TranslatePoint(new Point(10, 10), window)!.Value;
            var end = handles[1].TranslatePoint(new Point(10, handles[1].Bounds.Height - 2), window)!.Value;
            handles[0].RaiseEvent(new PointerPressedEventArgs(handles[0], pointer, window, start, 1, down, KeyModifiers.None, 1));
            handles[0].RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, handles[0], pointer, window, end, 2, down, KeyModifiers.None));
            if (!mapSettings.FindControl<Border>("InsertionLine")!.IsVisible) throw new InvalidDataException("拖动时未显示插入位置");
            handles[0].RaiseEvent(new PointerReleasedEventArgs(handles[0], pointer, window, end, 3,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
            await model.SaveSettingsAsync();
            var savedChapters = AppSettings.Load(Path.Combine(outputDirectory, "settings.json")).MapResource;
            if (!savedChapters.PackOrder.SequenceEqual([2, 1]) || !savedChapters.DisabledPacks.SequenceEqual([1]))
                throw new InvalidDataException("章节排序或启用设置保存失败");
            if (!new MapResourceDraft(savedChapters).ContinueOverwhelmAfterAbsorb ||
                mapPanel.Maps[1].State != "待核对" || mapPanel.Packs[0].State != "待核对")
                throw new InvalidDataException("继续制伏设置未保存或看板未刷新");
            model.MapDraft.LoadChapters(Enumerable.Range(3, 20).Select(i =>
                new MapResourcePack { Tab = 4, PackId = i, DisplayNumber = i - 2, Name = "测试章节" }).ToArray());
            await Render(window, "map-long-list.png");
            var viewport = mapSettings.FindAncestorOfType<ScrollViewer>()!;
            var handle = mapSettings.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("grip"));
            var edge = viewport.TranslatePoint(new Point(100, viewport.Viewport.Height - 10), window)!.Value;
            handle.RaiseEvent(new PointerPressedEventArgs(handle, pointer, window, start, 4, down, KeyModifiers.None, 1));
            handle.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, handle, pointer, window, edge, 5, down, KeyModifiers.None));
            await WaitUntil(() => viewport.Offset.Y > 0);
            pointer.Capture(null);
            if (mapSettings.FindControl<Border>("InsertionLine")!.IsVisible || model.MapDraft.Chapters[0].Id != 2)
                throw new InvalidDataException("取消拖动后插入线未清除或顺序意外变化");
            viewport.Offset = default;
            while (model.MapDraft.Chapters.Count > 2) model.MapDraft.Chapters.RemoveAt(2);
            tabs.SelectedIndex = 0;
            var equipmentTask = model.Routines.Single(task => task.Panel is EquipmentCollectionPanelModel);
            model.SelectedRoutine = equipmentTask;
            var equipmentPanel = (EquipmentCollectionPanelModel)equipmentTask.Panel;
            equipmentPanel.UpdateObservation(new()
            {
                EquipmentCollection = new() { Entries = Enumerable.Range(0, 4).Select(quality => new EquipmentCollectionEntry
                { EquipmentId = 100 + quality, GroupId = 1, Name = "佣兵剑", Grade = 1, Quality = quality, Collected = quality < 3 }).ToArray() },
                EquipmentCrafting = new() { EquipmentCount = 232, EquipmentCapacity = 2000, CharacterId = 1, TalentLevel = 5, Catalyst = 59021, CatalystName = "天赋神药",
                    Recipes = [new() { Id = 1, Name = "佣兵剑", EquipmentIds = [100, 101, 102, 103], CatalystCost = 3,
                        Materials = [new() { Type = 8, Id = 1, Name = "木材", Required = 3, Owned = 50 },
                            new() { Type = 8, Id = 2, Name = "铁矿石", Required = 3, Owned = 8000 }] }] }
            });
            await Render(window, "equipment-collection.png");
            if (equipmentPanel.ExpectedCrafts != "20.5" || equipmentPanel.CraftsQuantile != "46" ||
                equipmentPanel.ExpectedBatches != "10.3" || equipmentPanel.BatchesQuantile != "23" ||
                equipmentPanel.Materials[0].Owned != "50" || equipmentPanel.Materials[0].OwnedColor != Brushes.Firebrick ||
                equipmentPanel.Materials.Last().Name != "天赋神药" ||
                !window.GetVisualDescendants().OfType<EquipmentCollectionPanel>().Any() || model.SettingsTabs.Count != 5)
                throw new InvalidDataException("装备看板、件数和次数预估、库存不足颜色或可选设置页不正确");
            var equipmentLabels = window.GetVisualDescendants().OfType<EquipmentCollectionPanel>().Single()
                .GetVisualDescendants().OfType<TextBlock>().Select(control => control.Text).ToArray();
            if (!new[] { "剩余制造件数 · 期望", "剩余制造件数 · 90%分位", "剩余制造次数 · 期望", "剩余制造次数 · 90%分位" }
                .All(equipmentLabels.Contains)) throw new InvalidDataException("件数与次数的四项预估标签不正确");
            if (equipmentPanel.BatchSummary != "平均多制造2.6%的装备，预计减少48.7%的制造次数")
                throw new InvalidDataException("批量增耗与制造轮数对比未按实际策略计算");
            if (equipmentPanel.HasStatus || equipmentPanel.Equipment[0].Normal.Symbol != "✓" ||
                equipmentPanel.Equipment[0].Normal.Color != Brushes.DarkGreen || equipmentPanel.Equipment[0].Legendary.Symbol != "×" ||
                equipmentPanel.Equipment[0].Legendary.Color != Brushes.Firebrick)
                throw new InvalidDataException("完整数据仍显示打开提示，或品质符号及颜色不正确");
            equipmentPanel.UpdateStatus(new("recipe:1", "confirming", "制造 佣兵剑"));
            if (!equipmentPanel.Equipment.Single().Current) throw new InvalidDataException("当前制造项未高亮");
            var materialsToggle = window.GetVisualDescendants().OfType<Button>().Single(control => control.Name == "EquipmentMaterialsToggle");
            var materialsContent = window.GetVisualDescendants().OfType<StackPanel>().Single(control => control.Name == "EquipmentMaterialsContent");
            if (materialsContent.IsEffectivelyVisible || materialsToggle.Content?.ToString() != "展开") throw new InvalidDataException("材料预估未默认折叠");
            materialsToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Render(window, "equipment-highlight-expanded.png");
            if (!equipmentPanel.MaterialsExpanded || !materialsContent.IsEffectivelyVisible || materialsToggle.Content?.ToString() != "收起")
                throw new InvalidDataException("材料卡片展开按钮未生效");
            equipmentPanel.UpdateStatus(null);
            if (equipmentPanel.HasStatus || equipmentPanel.Equipment.Single().Current) throw new InvalidDataException("停止后提示或高亮未清除");
            equipmentPanel.UpdateSettings(new() { EstimatePercentile = 95 });
            if (equipmentPanel.QuantileLabel != "95%分位" || equipmentPanel.CraftsQuantile != "60" ||
                equipmentPanel.BatchesQuantile != "30" || equipmentPanel.ExpectedBatches != "10.3" ||
                equipmentPanel.BatchesQuantileLabel != "剩余制造次数 · 95%分位")
                throw new InvalidDataException("分位数修改未更新看板");
            var qualityPanel = new EquipmentCollectionPanelModel();
            qualityPanel.UpdateObservation(new()
            {
                EquipmentCollection = new() { Entries = Enumerable.Range(0, 4).Select(quality => new EquipmentCollectionEntry
                { EquipmentId = 100 + quality, GroupId = 1, Name = "测试装备", Grade = 4, Quality = quality, Collected = quality < 2 }).ToArray() },
                EquipmentCrafting = new() { CharacterId = 1, TalentLevel = 5,
                    Recipes = [new() { Id = 1, EquipmentIds = [100, 101, 102, 103], CatalystCost = 3 }] }
            });
            if (qualityPanel.ExpectedCrafts != "0.0" || qualityPanel.ExpectedBatches != "0.0" ||
                !qualityPanel.Summary.StartsWith("已点亮 2 / 2 · 缺少 0 个品质") ||
                qualityPanel.Equipment.Single().Superior.Symbol != "—" || qualityPanel.Equipment.Single().Superior.Color != Brushes.Gray ||
                !qualityPanel.Equipment.Single().Superior.Label.Contains("未纳入目标"))
                throw new InvalidDataException("看板未按默认 UR 品质筛选统计、归零或标灰");
            qualityPanel.UpdateSettings(new() { IncludeUrSuperior = true });
            if (qualityPanel.Equipment.Single().Superior.Symbol != "×" || qualityPanel.ExpectedCrafts == "0.0" ||
                !qualityPanel.Summary.StartsWith("已点亮 2 / 3 · 缺少 1 个品质"))
                throw new InvalidDataException("保存品质目标后看板未重算缺口和预估");
            qualityPanel.UpdateSettings(new() { IncludeUrNormal = false, IncludeUrAdvanced = false });
            if (qualityPanel.Equipment.Count != 0) throw new InvalidDataException("全行未勾选的稀有度仍显示在目标看板");
            equipmentPanel.UpdateObservation(null);
            if (equipmentPanel.Materials.Count != 0 || equipmentPanel.ExpectedBatches != "—" || equipmentPanel.BatchesQuantile != "—")
                throw new InvalidDataException("断连后装备库存或次数预估仍显示旧值");
            model.SelectedRoutine = mainTask;
            await Render(window, "home-restored.png");
            graph = window.GetVisualDescendants().OfType<MainStoryGraph>().Single();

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
            var sessionDirectory = Path.Combine(Path.GetFullPath(outputDirectory), "sessions");
            if (model.WriteTrafficLogDraft || Directory.Exists(sessionDirectory) || model.CanOpenLogs)
                throw new InvalidDataException("默认关闭日志时仍创建了会话目录或开启了落盘");
            var execution = model.StartAsync();
            await WaitUntil(() => ((MainStoryPanelModel)model.SelectedRoutine!.Panel).CurrentStage == "battle" && model.IsRunning);
            if (window.FindControl<ComboBox>("GameSelector")!.IsEnabled || window.FindControl<ComboBox>("RoutineSelector")!.IsEnabled)
                throw new InvalidDataException("执行期间下拉框未锁定");

            await Render(window, "flow-connected.png");
            if (graph.NodeCount != 7 || !graph.HasCurrentState || graph.EdgeCount == 0)
                throw new InvalidDataException("状态图节点、连线或当前高亮缺失");
            tabs.SelectedIndex = 2;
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

            var originalTask = model.SelectedRoutine!;
            var panelHost = window.FindControl<ContentControl>("TaskPanelHost")!;
            if (panelHost.Content != originalTask.Panel || panelHost.GetVisualDescendants().OfType<Border>().Any(border => border.Classes.Contains("card")))
                throw new InvalidDataException("任务面板内容被统一卡片包裹或装配失败");
            var taskWithoutSettings = new RoutineItem("无专用设置的自检任务", originalTask.Create, new MainStoryPanelModel());
            model.RegisterRoutine(taskWithoutSettings);
            model.SelectedRoutine = taskWithoutSettings;
            await Render(window, "task-switch.png");
            if (panelHost.Content != taskWithoutSettings.Panel || model.SettingsTabs.Count != 5)
                throw new InvalidDataException("任务切换失败或无配置任务生成了设置页");
            model.SelectedRoutine = originalTask; model.Routines.Remove(taskWithoutSettings);

            tabs.SelectedIndex = 1;
            var settingsTabs = window.FindControl<TabControl>("TaskSettingsTabs")!;
            if (!model.SettingsTabs.Select(tab => tab.Name).SequenceEqual(["通用配置", "自动主线探索", "珍藏集装备补缺", "收取地图资源", "自动钓鱼"]))
                throw new InvalidDataException("任务设置子页不符合约定");
            settingsTabs.SelectedIndex = 0;
            await Render(window, "settings-common.png");
            var stableInput = window.GetVisualDescendants().OfType<NumericUpDown>().Single(input => input.Name == "StableFramesInput");
            var loggingInput = window.GetVisualDescendants().OfType<CheckBox>().Single(input => input.Name == "WriteTrafficLogInput");
            if (loggingInput.IsChecked != false) throw new InvalidDataException("通信日志开关未默认关闭");
            loggingInput.IsChecked = true;
            if (!model.WriteTrafficLogDraft || Directory.Exists(sessionDirectory))
                throw new InvalidDataException("日志开关绑定失效或未保存就开始落盘");
            await model.SaveSettingsAsync();
            await WaitUntil(() => File.Exists(model.LogPath) && new FileInfo(model.LogPath).Length > 0);
            var trafficLog = model.LogPath;
            if (!AppSettings.Load(Path.Combine(outputDirectory, "settings.json")).WriteTrafficLog || !model.CanOpenLogs)
                throw new InvalidDataException("日志开关未统一保存或会话目录不可用");
            model.MonitorPaused = true;
            var frozenPacket = model.Packets.LastOrDefault();
            loggingInput.IsChecked = false;
            await model.SaveSettingsAsync();
            var logLength = new FileInfo(trafficLog).Length;
            await Task.Delay(350);
            if (new FileInfo(trafficLog).Length != logLength || !ReferenceEquals(frozenPacket, model.Packets.LastOrDefault()))
                throw new InvalidDataException("关闭日志后仍写入文件，或暂停历史时列表仍刷新");
            using (var firstLog = System.Text.Json.JsonDocument.Parse(File.ReadLines(trafficLog).First()))
            {
                if (!firstLog.RootElement.TryGetProperty("utc", out _) || !firstLog.RootElement.TryGetProperty("direction", out _) ||
                    !firstLog.RootElement.TryGetProperty("packet", out _)) throw new InvalidDataException("通信日志格式不正确");
            }
            using (File.Open(trafficLog, FileMode.Open, FileAccess.Read, FileShare.None)) { }
            model.MonitorPaused = false;
            await WaitUntil(() => !ReferenceEquals(frozenPacket, model.Packets.LastOrDefault()));
            model.ClearPacketsCommand.Execute(null);
            if (model.Packets.Count != 0 || model.SelectedPacket != null) throw new InvalidDataException("清空历史未清除列表或选择");
            var commonInputX = stableInput.TranslatePoint(default, window)!.Value.X;
            var frame = window.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "SettingsContentFrame");
            var header = settingsTabs.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "通用配置");
            if (Math.Abs(frame.TranslatePoint(default, window)!.Value.X - header.TranslatePoint(default, window)!.Value.X) > 1)
                throw new InvalidDataException("设置内容边框与 Tab 标题未左对齐");
            var save = window.FindControl<Button>("SaveSettingsButton")!;
            if (Math.Abs(save.TranslatePoint(new(save.Bounds.Width, 0), window)!.Value.X -
                frame.TranslatePoint(new(frame.Bounds.Width, 0), window)!.Value.X) > 1)
                throw new InvalidDataException("保存按钮与设置内容边框未右对齐");
            stableInput.Value = 3;
            if (model.ExecutionDraft.StableFrames != 3) throw new InvalidDataException("通用配置绑定未写回参数");
            settingsTabs.SelectedIndex = 1;
            await Render(window, "settings-main-story.png");
            var storyInput = window.GetVisualDescendants().OfType<NumericUpDown>().Single(input => input.Name == "StoryTimeoutInput");
            if (Math.Abs(storyInput.TranslatePoint(default, window)!.Value.X - commonInputX) > 1)
                throw new InvalidDataException("通用和主线配置页的输入列未对齐");
            storyInput.Value = 240;
            if (model.MainStoryDraft.StoryTimeoutSeconds != 240) throw new InvalidDataException("主线配置绑定未写回参数");
            settingsTabs.SelectedIndex = 2;
            await Render(window, "settings-equipment.png");
            var equipmentSettingsView = window.GetVisualDescendants().OfType<EquipmentCollectionSettingsView>().Single();
            var qualityInputs = equipmentSettingsView.GetVisualDescendants().OfType<CheckBox>().ToArray();
            if (qualityInputs.Length != 16) throw new InvalidDataException("制造品质设置不是 4×4 勾选矩阵");
            string[] gradeNames = ["N", "R", "Sr", "Ur"], qualityNames = ["Normal", "Advanced", "Superior", "Legendary"];
            for (var grade = 0; grade < 4; grade++)
            {
                for (var quality = 0; quality < 4; quality++)
                {
                    var input = qualityInputs.Single(control => control.Name == $"Equipment{gradeNames[grade]}{qualityNames[quality]}Input");
                    var expected = grade < 2 || grade == 2 && quality < 3 || grade == 3 && quality < 2;
                    if (input.IsChecked != expected) throw new InvalidDataException("品质矩阵默认勾选错误：" + input.Name);
                    var before = model.EquipmentCollectionDraft with { };
                    input.IsChecked = !expected;
                    for (var otherGrade = 0; otherGrade < 4; otherGrade++)
                        for (var otherQuality = 0; otherQuality < 4; otherQuality++)
                            if (model.EquipmentCollectionDraft.Includes(otherGrade + 1, otherQuality) !=
                                (otherGrade == grade && otherQuality == quality ? !expected : before.Includes(otherGrade + 1, otherQuality)))
                                throw new InvalidDataException("品质矩阵编译绑定失效或影响了其他勾选：" + input.Name);
                    input.IsChecked = expected;
                }
            }
            qualityInputs.Single(control => control.Name == "EquipmentUrLegendaryInput").IsChecked = true;
            qualityInputs.Single(control => control.Name == "EquipmentSrSuperiorInput").IsChecked = false;
            qualityInputs.Single(control => control.Name == "EquipmentNNormalInput").IsChecked = false;
            var percentileInput = window.GetVisualDescendants().OfType<NumericUpDown>().Single(input => input.Name == "EquipmentPercentileInput");
            percentileInput.Value = 95;
            if (model.EquipmentCollectionDraft.EstimatePercentile != 95) throw new InvalidDataException("装备分位数编译绑定未写回参数");
            var extraCraftInput = window.GetVisualDescendants().OfType<NumericUpDown>().Single(input => input.Name == "EquipmentExtraCraftInput");
            if (extraCraftInput.Value != 5) throw new InvalidDataException("期望增耗默认值不是 5%");
            extraCraftInput.Value = 7.5m;
            if (model.EquipmentCollectionDraft.AllowedExtraCraftPercent != 7.5) throw new InvalidDataException("期望增耗编译绑定未写回参数");
            await model.SaveSettingsAsync();
            var settingsFile = Path.Combine(Path.GetFullPath(outputDirectory), "settings.json");
            var saved = AppSettings.Load(settingsFile);
            if (saved.Execution.StableFrames != 3 || saved.MainStory.StoryTimeoutSeconds != 240 || saved.EquipmentCollection.EstimatePercentile != 95 ||
                saved.EquipmentCollection.AllowedExtraCraftPercent != 7.5 || saved.EquipmentCollection != model.EquipmentCollectionDraft)
                throw new InvalidDataException("通用和任务专用配置未统一保存");
            foreach (var input in qualityInputs) input.IsChecked = false;
            model.SaveSettingsCommand.Execute(null);
            await WaitUntil(() => model.SaveSettingsCommand.CanExecute(null));
            if (!model.SettingsFeedback.Contains("至少选择一个装备品质目标") || AppSettings.Load(settingsFile).EquipmentCollection != saved.EquipmentCollection)
                throw new InvalidDataException("品质全不选未被拒绝，或覆盖了已保存配置");
            for (var grade = 0; grade < 4; grade++)
                for (var quality = 0; quality < 4; quality++)
                    qualityInputs.Single(control => control.Name == $"Equipment{gradeNames[grade]}{qualityNames[quality]}Input").IsChecked =
                        saved.EquipmentCollection.Includes(grade + 1, quality);
            model.ExecutionDraft.HoldMs = 1;
            model.SaveSettingsCommand.Execute(null);
            await WaitUntil(() => model.SaveSettingsCommand.CanExecute(null));
            if (!model.SettingsFeedback.Contains("30 至 2000") || AppSettings.Load(settingsFile).Execution.HoldMs != 150)
                throw new InvalidDataException("无效配置没有被拒绝或覆盖了已保存值");
            model.ExecutionDraft.HoldMs = 150;
            model.MainStoryDraft.StoryTimeoutSeconds = 300;
            if (AppSettings.Load(settingsFile).MainStory.StoryTimeoutSeconds != 240)
                throw new InvalidDataException("未保存的配置写入了文件");
            tabs.SelectedIndex = 0;
            await Render(window, "idle.png");
            if (peer.IsCompleted) await peer;
            await model.DisconnectAsync();
            if (new FileInfo(trafficLog).Length != logLength || AppSettings.Load(settingsFile).WriteTrafficLog)
                throw new InvalidDataException("关闭日志设置后仍落盘或开关未保存");
            // 主动关闭客户端后，模拟端写入最后一帧或刷新写入器可能遇到断开的管道。
            try { await peer.WaitAsync(TimeSpan.FromSeconds(3)); } catch (IOException) { }
            File.WriteAllText(Path.Combine(outputDirectory, "result.txt"),
                $"通过：任务面板、任务设置和 Debug 主 Tab，任务切换与无专用设置页，通用与主线参数编译绑定及统一保存，4×4 品质矩阵默认值与独立绑定、统一保存、全不选拒绝、看板范围与预估刷新及未选品质标灰，无效配置拒绝，独立安装按钮、长目录换行、同版本无需更新，控件交互配色，执行中下拉框，主线业务图 {graph.NodeCount} 节点与 {graph.EdgeCount} 连线及高亮，待命和停止无高亮，Debug 实时/历史/控件点击测试，内存历史容量与文本上限，日志默认不落盘、设置绑定及保存后立即启停、关闭时释放文件。\n仅使用隔离命名管道。\n");
        }
        catch (Exception error)
        {
            File.WriteAllText(Path.Combine(outputDirectory, "error.txt"), error.ToString()); Failed = true;
        }
        finally
        {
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
    private static void CheckTrafficHistory()
    {
        var history = new TrafficHistory(3, 1024);
        var revision = -1L;
        for (var index = 0; index < 5; index++) history.Add(new("", "", "snapshot", index.ToString()));
        if (!history.TryRead(ref revision, out var window) || !window.Select(item => item.Json).SequenceEqual(["2", "3", "4"]) ||
            history.TryRead(ref revision, out _)) throw new InvalidDataException("内存历史未淘汰最旧报文或重复刷新");
        history.Clear();
        if (!history.TryRead(ref revision, out window) || window.Length != 0) throw new InvalidDataException("内存历史未清空");
        history = new TrafficHistory(300, 16);
        foreach (var label in new[] { "1", "2", "3" }) history.Add(new(label, "", "snapshot", "四个汉字"));
        if (!history.TryRead(ref revision, out window) || !window.Select(item => item.Time).SequenceEqual(["2", "3"]))
            throw new InvalidDataException("内存历史没有按 UTF-16 文本大小限制");
        history.Add(new("", "", "snapshot", new string('大', 9)));
        if (!history.TryRead(ref revision, out window) || window.Length != 0) throw new InvalidDataException("超大报文突破了历史文本上限");
        history = new TrafficHistory(300, 1024);
        Parallel.For(0, 2000, index =>
        {
            history.Add(new("", "", "snapshot", index.ToString("D4")));
            var seen = -1L;
            if (history.TryRead(ref seen, out var items) && (items.Length > 300 || items.Sum(item => item.Json.Length * 2L) > 1024))
                throw new InvalidDataException("并发收发突破内存历史上限");
        });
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
                await render(window, "controls-" + state + ".png");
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
