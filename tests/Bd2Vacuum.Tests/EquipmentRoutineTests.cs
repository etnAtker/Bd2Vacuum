using Bd2Vacuum;
using Bd2Vacuum.Protocol;

internal static class EquipmentRoutineTests
{
    private static readonly EquipmentBatchPolicy ZeroExtraPolicy = new(0);
    public static void Run(Action<string, Action> check)
    {
        check("装备预估单品质期望与九十分位", () =>
        {
            var state = State();
            foreach (var entry in state.EquipmentCollection!.Entries.Take(3)) entry.Collected = true;
            var estimate = Estimate(state);
            Assert(Math.Abs(estimate.ExpectedCrafts - 20) < 1e-9 && estimate.CraftsQuantile == 45, "传说单品质预估错误");
            Assert(Math.Abs(estimate.ExpectedBatches - 20) < 1e-9 && estimate.BatchesQuantile == 45, "逐件制造的次数预估与件数不一致");
            var material = estimate.Materials.Single(item => item.Type == 8);
            Assert(Math.Abs(material.Expected - 40) < 1e-9 && material.Quantile == 90, "材料未按等待次数计费");
            Assert(Math.Abs(estimate.Materials.Single(item => item.Type == 12).Expected - 60) < 1e-9, "天赋药预估错误");
            Assert(Math.Abs(EquipmentCostEstimator.ExpectedCrafts(3) - (2 + 1 / 0.3 - 1 / 0.8)) < 1e-9,
                "多品质预估未考虑交集");
            Assert(EquipmentCostEstimator.ExpectedCrafts(15) > 20 && EquipmentCostEstimator.ExpectedCrafts(15) < 22,
                "四品质预估错误");
        });
        check("装备预估按材料合并且完成后为零", () =>
        {
            var state = State(); var craft = state.EquipmentCrafting!;
            var original = state.EquipmentCollection!.Entries;
            state.EquipmentCollection.Entries = original.Concat(original.Select(entry => new EquipmentCollectionEntry
            {
                EquipmentId = entry.EquipmentId + 10, GroupId = 2, Grade = 1, Quality = entry.Quality
            })).ToArray();
            craft.Recipes = [craft.Recipes[0], new() { Id = 2, CatalystCost = 3, EquipmentIds = [110, 111, 112, 113],
                Materials = [new() { Type = 8, Id = 1, Required = 4, Owned = 100 }] }];
            var estimate = Estimate(state);
            Assert(estimate.Materials.Count == 2 && Math.Abs(estimate.Materials[0].Expected - EquipmentCostEstimator.ExpectedCrafts(15) * 6) < 1e-8,
                "材料未汇总");
            Assert(estimate.CraftsQuantile > estimate.ExpectedCrafts && estimate.CraftsQuantile < 100, "总次数分位数错误");
            Assert(Estimate(state).CraftsQuantile == estimate.CraftsQuantile, "相同缺口预估不稳定");
            foreach (var entry in state.EquipmentCollection.Entries) entry.Collected = true;
            Assert(Estimate(state) is { ExpectedCrafts: 0, CraftsQuantile: 0, ExpectedBatches: 0, BatchesQuantile: 0 }, "完成后仍有剩余件数或次数");
        });
        check("装备制造先清空数量并用库存增加确认重复品质", () =>
        {
            var state = State(); var craft = state.EquipmentCrafting!; craft.Quantity = 10; craft.MaxQuantity = 10;
            foreach (var entry in state.EquipmentCollection!.Entries.Skip(1)) entry.Collected = true;
            var session = New(state);
            Assert(Tick(session, state)?.Target == "craft.minimum", "未先设为单件");
            session.ActionCompleted(state.Sequence, false); craft.Quantity = 1;
            Tick(session, state);
            Assert(Tick(session, state)?.Target == "craft.make", "未开始制造");
            session.ActionCompleted(state.Sequence, false);
            Assert(Tick(session, state) == null && Tick(session, state) == null, "未确认结果就重复制造");
            craft.EquipmentCount++;
            Assert(Tick(session, state) == null, "确认时发送输入");
            Assert(Tick(session, state)?.Target == "craft.make", "重复品质未继续补齐收藏");
        });
        check("装备制造回执前观测、暂停及遮罩不能确认结果", () =>
        {
            var state = State(); var session = New(state);
            _ = Tick(session, state); session.ActionCompleted(10, false);
            state.EquipmentCrafting!.EquipmentCount++; state.Sequence = 9;
            Assert(session.Advance(100, state) == null && session.Status.Phase == "confirming", "旧观测确认了结果");
            state.Sequence = 11; state.Blocked = true;
            Assert(session.Advance(110, state) == null && session.Status.Phase == "confirming", "遮罩期间确认了结果");
            session.ResetObservations(); state.Blocked = false;
            Assert(Tick(session, state) == null, "暂停后沿用旧观测次数");
        });
        check("装备制造确认超时及中断不重复消耗", () =>
        {
            var state = State(); var session = New(state);
            Assert(Tick(session, state)?.Target == "craft.make", "未制造");
            session.ActionCompleted(state.Sequence, false); state.Sequence++;
            Assert(session.Advance(40000, state) == null && session.Status.Phase == "faulted", "超时没有停止");
            session = New(state); _ = Tick(session, state); session.ActionCompleted(state.Sequence, true);
            Assert(session.Finished && Tick(session, state) == null, "中断仍重发制造");
        });
        check("装备列表选择、拖动定位与隐藏配方停止", () =>
        {
            var state = State(); var craft = state.EquipmentCrafting!;
            craft.DetailVisible = false; craft.SelectVisible = true; craft.ListedRecipeIds = [1];
            state.Ui["craft.recipe:1"] = new() { Clickable = true };
            var session = New(state);
            Assert(Tick(session, state)?.Target == "craft.recipe:1", "未选择配方");
            state.Ui["craft.recipe:1"] = new() { Clickable = false, Y = 1500 };
            state.Ui["craft.list"] = new() { Clickable = true, Y = 400 };
            state.Ui["craft.recipe:2"] = new() { Clickable = true, Y = 400 };
            session = New(state);
            Assert(Tick(session, state) is { Kind: "drag", Target: "craft.recipe:2", DragY: -300 }, "未从可操作配方处向上拖动定位");
            state.Ui["craft.recipe:2"].Draggable = false;
            state.Ui["craft.recipe:3"] = new() { Clickable = true, Draggable = true, Y = 450 };
            session = New(state);
            Assert(Tick(session, state) is { Kind: "drag", Target: "craft.recipe:3" }, "从只能点击的配方尝试了拖动");
            state.Ui["craft.recipe:1"].Y = -100;
            session = New(state);
            Assert(Tick(session, state) is { Kind: "drag", DragY: 300 }, "未向下拖动定位上方配方");
            craft.ListedRecipeIds = []; session = New(state);
            Assert(Tick(session, state) == null && session.Status.Message.Contains("筛选"), "筛选隐藏没有停止");
        });
        check("装备全部四品质完成、材料不足与更换角色停止", () =>
        {
            var state = State();
            foreach (var entry in state.EquipmentCollection!.Entries) entry.Collected = true;
            var session = New(state); _ = Tick(session, state);
            Assert(session.Status.Phase == "completed", "四品质完成未停止");
            state.EquipmentCollection.Entries[0].Collected = false;
            state.EquipmentCrafting!.Recipes[0].Materials[0].Owned = 0; session = New(state);
            Assert(Tick(session, state) == null && session.Status.Phase == "faulted", "材料不足仍执行");
            state.EquipmentCrafting.Recipes[0].Materials[0].Owned = 100; session = New(state);
            state.EquipmentCrafting.CharacterId = 2;
            Assert(Tick(session, state) == null && session.Status.Message.Contains("角色"), "更换角色仍执行");
        });
        check("装备预估分位数可配置且期望不随分位变化", () =>
        {
            var state = State();
            foreach (var entry in state.EquipmentCollection!.Entries.Take(3)) entry.Collected = true;
            var plan = EquipmentCollectionPlanner.Create(state.EquipmentCollection, state.EquipmentCrafting!);
            var median = EquipmentCostEstimator.Estimate(plan, ZeroExtraPolicy, 50); var high = EquipmentCostEstimator.Estimate(plan, ZeroExtraPolicy, 95);
            Assert(median.CraftsQuantile == 14 && high.CraftsQuantile == 59 && median.ExpectedCrafts == high.ExpectedCrafts,
                "分位数没有按参数变化，或改变了期望值");
            Assert(high.Materials.Single(item => item.Type == 8).Quantile == 118, "材料分位数未同步");
        });
        check("装备制造范围独立完成并按配置排序", () =>
        {
            var state = State(); var craft = state.EquipmentCrafting!;
            state.EquipmentCollection!.Entries = state.EquipmentCollection.Entries.Concat(Enumerable.Range(0, 4)
                .Select(quality => new EquipmentCollectionEntry { EquipmentId = 110 + quality, GroupId = 2, Grade = 4, Quality = quality })).ToArray();
            craft.Recipes = [craft.Recipes[0], new() { Id = 2, SortOrder = -1, CatalystCost = 1, EquipmentIds = [110, 111, 112, 113] }];
            var all = Scope(15, 15, 15, 15);
            var low = EquipmentCollectionPlanner.Create(state.EquipmentCollection, craft, all);
            var high = EquipmentCollectionPlanner.Create(state.EquipmentCollection, craft, all with { Order = EquipmentCraftOrder.HighGradeFirst });
            Assert(low.CandidateRecipes[0].Id == 1 && high.CandidateRecipes[0].Id == 2, "稀有度顺序未生效");
            var selected = Scope(0, 0, 0, 15);
            var scope = EquipmentCollectionPlanner.Create(state.EquipmentCollection, craft, selected);
            Assert(scope.Total == 4 && scope.CandidateRecipes.Single().Id == 2 && scope.WithoutRecipe.Count == 0, "范围外装备计入任务");
            foreach (var entry in state.EquipmentCollection.Entries.Where(entry => entry.Grade == 4 && entry.Quality < 3)) entry.Collected = true;
            var lowEstimate = EquipmentCostEstimator.Estimate(EquipmentCollectionPlanner.Create(state.EquipmentCollection, craft, all), ZeroExtraPolicy);
            var highEstimate = EquipmentCostEstimator.Estimate(EquipmentCollectionPlanner.Create(state.EquipmentCollection, craft,
                all with { Order = EquipmentCraftOrder.HighGradeFirst }), ZeroExtraPolicy);
            Assert(lowEstimate.CraftsQuantile == highEstimate.CraftsQuantile &&
                lowEstimate.ExpectedBatches == highEstimate.ExpectedBatches && lowEstimate.BatchesQuantile == highEstimate.BatchesQuantile &&
                lowEstimate.Materials.Select(item => item.Quantile).SequenceEqual(highEstimate.Materials.Select(item => item.Quantile)),
                "切换制造顺序改变了相同缺口的消耗预估");
            foreach (var entry in state.EquipmentCollection.Entries.Where(entry => entry.Grade == 4)) entry.Collected = true;
            var session = new EquipmentCollectionRoutine(selected).CreateSession(state, new() { StableFrames = 1 });
            _ = Tick(session, state);
            Assert(session.Status.Phase == "completed", "所选范围四品质齐全后未完成");
        });
        check("制造品质默认范围与各稀有度的十六种组合独立生效", () =>
        {
            var state = AllGradesState(); var collection = state.EquipmentCollection!; var craft = state.EquipmentCrafting!;
            var defaults = new EquipmentCollectionSettings();
            var plan = EquipmentCollectionPlanner.Create(collection, craft, defaults);
            Assert(plan.Total == 13 && plan.Missing.Count == 13 && Enumerable.Range(1, 4)
                .Select(grade => EquipmentCollectionPlanner.MissingQualities(plan, craft.Recipes[grade - 1])).SequenceEqual([15, 15, 7, 3]),
                "默认品质目标不符合 N/R 全选、SR 前三项、UR 前两项");
            for (var grade = 1; grade <= 4; grade++)
            {
                for (var mask = 0; mask < 16; mask++)
                {
                    var scope = Scope(grade == 1 ? mask : 0, grade == 2 ? mask : 0, grade == 3 ? mask : 0, grade == 4 ? mask : 0);
                    plan = EquipmentCollectionPlanner.Create(collection, craft, scope);
                    Assert(plan.Total == System.Numerics.BitOperations.PopCount((uint)mask) && plan.Missing.All(entry => entry.Grade == grade) &&
                        plan.CandidateRecipes.Count == (mask == 0 ? 0 : 1) &&
                        EquipmentCollectionPlanner.MissingQualities(plan, craft.Recipes[grade - 1]) == mask,
                        $"稀有度 {grade} 的品质组合 {mask} 影响了其他目标");
                }
            }
            foreach (var entry in collection.Entries.Where(entry => defaults.Includes(entry.Grade, entry.Quality))) entry.Collected = true;
            plan = EquipmentCollectionPlanner.Create(collection, craft, defaults);
            var completed = new EquipmentCollectionRoutine(defaults).CreateSession(state, new() { StableFrames = 1 });
            Assert(plan.Complete && plan.Collected == 13 && plan.CandidateRecipes.Count == 0 && Tick(completed, state) == null &&
                completed.Status.Phase == "completed", "未勾选的缺失品质阻止了默认范围完成");
        });
        check("十六个品质目标的件数批次材料预估与制造结束条件一致", () =>
        {
            double[] probabilities = [0.5, 0.3, 0.15, 0.05];
            var policy = new EquipmentBatchPolicy(5);
            for (var grade = 1; grade <= 4; grade++)
            {
                for (var quality = 0; quality < 4; quality++)
                {
                    var state = AllGradesState(); var craft = state.EquipmentCrafting!; var collection = state.EquipmentCollection!;
                    var mask = 1 << quality;
                    var scope = Scope(grade == 1 ? mask : 0, grade == 2 ? mask : 0, grade == 3 ? mask : 0, grade == 4 ? mask : 0);
                    scope.Validate();
                    var plan = EquipmentCollectionPlanner.Create(collection, craft, scope);
                    var estimate = EquipmentCostEstimator.Estimate(plan, ZeroExtraPolicy);
                    var expected = 1 / probabilities[quality];
                    var quantile = (long)Math.Ceiling(Math.Log(0.1) / Math.Log(1 - probabilities[quality]));
                    Assert(Math.Abs(estimate.ExpectedCrafts - expected) < 1e-8 && estimate.CraftsQuantile == quantile &&
                        Math.Abs(estimate.ExpectedBatches - expected) < 1e-8 && estimate.BatchesQuantile == quantile &&
                        Math.Abs(estimate.Materials.Single(item => item.Type == 8).Expected - expected * grade * 2) < 1e-8 &&
                        estimate.Materials.Single(item => item.Type == 8).Quantile == quantile * grade * 2 &&
                        Math.Abs(estimate.Materials.Single(item => item.Type == 12).Expected - expected * grade * 3) < 1e-8,
                        $"稀有度 {grade} 品质 {quality} 的预估未按真实概率和对应成本计算");
                    var batchEstimate = EquipmentCostEstimator.Estimate(plan, policy);
                    Assert(Math.Abs(batchEstimate.ExpectedCrafts - policy.ExpectedItems(mask)) < 1e-8 &&
                        Math.Abs(batchEstimate.ExpectedBatches - policy.ExpectedBatches(mask)) < 1e-8,
                        "筛选后的批量预估未使用目标缺口");
                    craft.SelectedRecipeId = grade; craft.Quantity = policy.BatchSize(mask);
                    var session = new EquipmentCollectionRoutine(scope).CreateSession(state, new() { StableFrames = 1 });
                    Assert(Tick(session, state)?.Target == "craft.make" && session.Status.State == "recipe:" + grade &&
                        session.Status.Message.StartsWith($"制造 {craft.Quantity} 件"), "实际配方或批量与目标预估不一致");
                    session.ActionCompleted(state.Sequence, false); craft.EquipmentCount += craft.Quantity;
                    collection.Entries.Single(entry => entry.Grade == grade && entry.Quality == (quality + 1) % 4).Collected = true;
                    _ = Tick(session, state);
                    Assert(Tick(session, state)?.Target == "craft.make", "随机产出非目标品质便提前停止");
                    session.ActionCompleted(state.Sequence, false); craft.EquipmentCount += craft.Quantity;
                    collection.Entries.Single(entry => entry.Grade == grade && entry.Quality == quality).Collected = true;
                    _ = Tick(session, state);
                    Assert(Tick(session, state) == null && session.Status.Phase == "completed", "目标品质点亮后仍继续制造");
                    estimate = EquipmentCostEstimator.Estimate(EquipmentCollectionPlanner.Create(collection, craft, scope), policy);
                    Assert(estimate.ExpectedCrafts == 0 && estimate.ExpectedBatches == 0 && estimate.Materials.All(item => item.Expected == 0),
                        "目标完成后预估未归零");
                }
            }
        });
        check("品质配置在创建任务时复制且运行实例不受后续修改影响", () =>
        {
            var state = AllGradesState(); var craft = state.EquipmentCrafting!;
            var scope = Scope(0, 0, 0, 1);
            craft.SelectedRecipeId = 4;
            var routine = new EquipmentCollectionRoutine(scope);
            scope.IncludeUrNormal = false; scope.IncludeUrLegendary = true;
            var session = routine.CreateSession(state, new() { StableFrames = 1 });
            Assert(Tick(session, state)?.Target == "craft.make", "任务未保留原来的 UR 普通目标与单件批量");
            var next = new EquipmentCollectionRoutine(scope).CreateSession(state, new() { StableFrames = 1 });
            Assert(Tick(next, state)?.Target == "craft.plus", "新任务未应用 UR 传说目标的两件批量");
        });
        check("装备制造上限在关闭结果后停止且参数快照独立", () =>
        {
            var state = State(); state.EquipmentCrafting!.MaxQuantity = 100; state.EquipmentCrafting.Quantity = 3;
            var settings = new EquipmentCollectionSettings { MaxCrafts = 3 };
            var session = new EquipmentCollectionRoutine(settings).CreateSession(state, new() { StableFrames = 1 });
            settings.MaxCrafts = 0;
            Assert(Tick(session, state)?.Target == "craft.make" && session.Status.State == "recipe:1", "当前配方状态未提供");
            session.ActionCompleted(state.Sequence, false); state.EquipmentCrafting!.EquipmentCount += 3;
            _ = Tick(session, state); state.Ui["craft.result.close"] = new() { Clickable = true };
            Assert(Tick(session, state)?.Target == "craft.result.close", "达到上限前未关闭制造结果");
            session.ActionCompleted(state.Sequence, false); state.Ui.Remove("craft.result.close");
            _ = Tick(session, state); _ = Tick(session, state);
            Assert(session.Status.Phase == "stopped" && session.Status.Message.Contains("3 件"), "上限失效、按批数计件或被运行后的配置修改覆盖");
        });
        check("装备制造结果等待使用专用超时", () =>
        {
            var state = State();
            var session = new EquipmentCollectionRoutine(new() { ResultTimeoutSeconds = 60 }).CreateSession(state,
                new() { StableFrames = 1, ConfirmationTimeoutMs = 1000 });
            _ = Tick(session, state); session.ActionCompleted(state.Sequence, false); state.Sequence++;
            _ = session.Advance(20000, state);
            Assert(!session.Finished, "制造等待误用了通用动作超时");
            state.Sequence++; _ = session.Advance(61000, state);
            Assert(session.Status.Phase == "faulted", "专用制造超时未生效");
        });
        check("装备专用配置统一序列化并校验范围", () =>
        {
            var settings = new AppSettings { EquipmentCollection = new() { EstimatePercentile = 95, MaxCrafts = 12,
                IncludeNNormal = false, IncludeRAdvanced = false, IncludeSrLegendary = true, IncludeUrSuperior = true,
                Order = EquipmentCraftOrder.HighGradeFirst, ResultTimeoutSeconds = 60, AllowedExtraCraftPercent = 7.5 } };
            var json = System.Text.Json.JsonSerializer.Serialize(settings, WireJson.Default.AppSettings);
            var loaded = System.Text.Json.JsonSerializer.Deserialize(json, WireJson.Default.AppSettings)!;
            Assert(loaded.EquipmentCollection == settings.EquipmentCollection && !json.Contains("orderIndex"), "专用配置丢失或存入了界面索引");
            var defaults = System.Text.Json.JsonSerializer.Deserialize("{}", WireJson.Default.AppSettings)!.EquipmentCollection;
            Assert(defaults.EstimatePercentile == 90 && defaults.MaxCrafts == 0 && defaults.AllowedExtraCraftPercent == 5 &&
                Enumerable.Range(1, 4).Select(defaults.QualityMask).SequenceEqual([15, 15, 7, 3]), "旧配置未获得默认值");
            var legacy = System.Text.Json.JsonSerializer.Deserialize(
                "{\"equipmentCollection\":{\"includeN\":false,\"includeUr\":true,\"maxCrafts\":12,\"estimatePercentile\":95}}", WireJson.Default.AppSettings)!.EquipmentCollection;
            Assert(legacy.MaxCrafts == 12 && legacy.EstimatePercentile == 95 &&
                Enumerable.Range(1, 4).Select(legacy.QualityMask).SequenceEqual([15, 15, 7, 3]), "旧制造范围未替换为默认品质矩阵，或其他参数丢失");
            foreach (var invalid in new EquipmentCollectionSettings[] { new() { EstimatePercentile = 100 },
                Scope(0, 0, 0, 0), new() { MaxCrafts = -1 },
                new() { ResultTimeoutSeconds = 0 }, new() { Order = (EquipmentCraftOrder)9 },
                new() { AllowedExtraCraftPercent = -1 }, new() { AllowedExtraCraftPercent = 101 }, new() { AllowedExtraCraftPercent = double.NaN } })
            {
                var rejected = false;
                try { invalid.Validate(); } catch (InvalidDataException) { rejected = true; }
                Assert(rejected, "错误配置被接受");
            }
        });
        check("批量查表覆盖全部缺口且满足期望增耗预算", () =>
        {
            foreach (var budget in new double[] { 0, 5, 10, 20, 100 })
            {
                var policy = new EquipmentBatchPolicy(budget);
                Assert(policy.BatchSize(0) == 0 && policy.ExpectedItems(0) == 0 && policy.ExpectedBatches(0) == 0, "已完成状态仍制造");
                for (var mask = 1; mask < 16; mask++)
                {
                    var baseline = EquipmentBatchPolicy.ExpectedSingleItems(mask);
                    Assert(policy.BatchSize(mask) is >= 1 and <= 10 && policy.ExpectedItems(mask) <= baseline * (1 + budget / 100) + 1e-8,
                        "查表批量越界或累计期望增耗超出预算");
                    if (budget == 0) Assert(Math.Abs(policy.ExpectedItems(mask) - baseline) < 1e-8, "零增耗策略仍多耗材料");
                }
            }
            var balanced = new EquipmentBatchPolicy(5);
            Assert(balanced.BatchSize(1) == 1 && balanced.BatchSize(8) == 2 && balanced.BatchSize(15) == 8, "5% 查表结果不正确");
            Assert(new EquipmentBatchPolicy(0).BatchSize(15) == 4 && new EquipmentBatchPolicy(10).BatchSize(8) == 4, "增耗设置未改变批量");
            Assert(Math.Abs(balanced.ExpectedItems(15) - 22.7087032142) < 1e-8 &&
                Math.Abs(balanced.ExpectedBatches(15) - 8.3171861681) < 1e-8, "批量策略期望统计不正确");
        });
        check("批量消耗分位数与加速比例使用同一策略", () =>
        {
            var state = State();
            foreach (var entry in state.EquipmentCollection!.Entries.Take(3)) entry.Collected = true;
            var plan = EquipmentCollectionPlanner.Create(state.EquipmentCollection, state.EquipmentCrafting!);
            var estimate = EquipmentCostEstimator.Estimate(plan, new(5));
            Assert(Math.Abs(estimate.ExpectedCrafts - 20.5128205128) < 1e-8 && estimate.CraftsQuantile == 46 &&
                estimate.Materials.Single(item => item.Type == 8).Quantile == 92, "预估仍按单件制造计算");
            Assert(Math.Abs(estimate.ExtraCraftPercent - 2.5641025641) < 1e-8 &&
                Math.Abs(estimate.ReducedBatchPercent - 48.7179487179) < 1e-8, "卡片增耗或轮数降幅不正确");
            Assert(Math.Abs(estimate.ExpectedBatches - 10.2564102564) < 1e-8 && estimate.BatchesQuantile == 23,
                "两件一批的制造次数没有独立预估");
            var high = EquipmentCostEstimator.Estimate(plan, new(5), 95);
            Assert(high.CraftsQuantile == 60 && high.BatchesQuantile == 30 && high.ExpectedBatches == estimate.ExpectedBatches,
                "件数与次数分位数未同步，或分位设置改变了期望");
        });
        check("制造次数分位汇总多个配方的等待分布", () =>
        {
            var state = State(); var craft = state.EquipmentCrafting!;
            foreach (var entry in state.EquipmentCollection!.Entries.Take(3)) entry.Collected = true;
            state.EquipmentCollection.Entries = state.EquipmentCollection.Entries.Concat(state.EquipmentCollection.Entries.Select(entry =>
                new EquipmentCollectionEntry { EquipmentId = entry.EquipmentId + 10, GroupId = 2, Grade = 1,
                    Quality = entry.Quality, Collected = entry.Collected })).ToArray();
            craft.Recipes = [craft.Recipes[0], new() { Id = 2, CatalystCost = 3, EquipmentIds = [110, 111, 112, 113] }];
            var estimate = EquipmentCostEstimator.Estimate(EquipmentCollectionPlanner.Create(state.EquipmentCollection, craft), new(5));
            var success = 1 - Math.Pow(0.95, 2);
            var quantile = 2;
            // 两个配方各等待一次成功，总轮数服从两次成功的负二项分布。
            while (1 - Math.Pow(1 - success, quantile) - quantile * success * Math.Pow(1 - success, quantile - 1) < 0.9) quantile++;
            Assert(Math.Abs(estimate.ExpectedBatches - 2 / success) < 1e-8 && Math.Abs(estimate.BatchesQuantile - quantile) <= 1,
                "多个配方的制造次数未按独立等待分布累计");
            Assert(estimate.CraftsQuantile == 2 * estimate.BatchesQuantile, "固定两件一批时件数与次数分位不一致");
        });
        check("批量数量调整和整批确认后按新缺口缩小批量", () =>
        {
            var state = State(); var craft = state.EquipmentCrafting!; craft.MaxQuantity = 100;
            var session = New(state);
            foreach (var step in new (string Target, int Quantity)[] { ("craft.ten", 10), ("craft.minus", 9), ("craft.minus", 8) })
            {
                Assert(Tick(session, state)?.Target == step.Target, "未使用已确认的数量按钮调整批量");
                session.ActionCompleted(state.Sequence, false); craft.Quantity = step.Quantity; _ = Tick(session, state);
            }
            Assert(Tick(session, state)?.Target == "craft.make" && session.Status.Message.Contains("8 件"), "未按缺口制造八件");
            session.ActionCompleted(state.Sequence, false);
            craft.EquipmentCount = 3; craft.Busy = false;
            Assert(Tick(session, state) == null && session.Status.Phase == "confirming", "部分结果到达便开始下一批");
            craft.EquipmentCount = 8; craft.Busy = true;
            Assert(Tick(session, state) == null && session.Status.Phase == "confirming", "游戏仍制造时确认了整批结束");
            craft.Busy = false; _ = Tick(session, state);
            foreach (var entry in state.EquipmentCollection!.Entries.Take(3)) entry.Collected = true;
            Assert(Tick(session, state)?.Target == "craft.minimum", "只剩传说时没有缩小批量");
            session.ActionCompleted(state.Sequence, false); craft.Quantity = 1; _ = Tick(session, state);
            Assert(Tick(session, state)?.Target == "craft.plus", "未切换至两件制造");
            session.ActionCompleted(state.Sequence, false); craft.Quantity = 2; _ = Tick(session, state);
            Assert(Tick(session, state)?.Target == "craft.make" && session.Status.Message.Contains("本次已制造 8 件"), "批量结果没有按实际件数累计");
        });
        check("批量按材料、天赋药、装备栏和游戏数量上限缩小", () =>
        {
            foreach (var kind in new[] { "material", "catalyst", "capacity", "quantity" })
            {
                var state = State(); var craft = state.EquipmentCrafting!;
                craft.MaxQuantity = 100; craft.Quantity = 2;
                switch (kind)
                {
                    case "material": craft.Recipes[0].Materials[0].Owned = 4; break;
                    case "catalyst": craft.Catalyst = 6; break;
                    case "capacity": craft.EquipmentCount = 98; break;
                    case "quantity": craft.MaxQuantity = 2; break;
                }
                var session = New(state);
                Assert(Tick(session, state)?.Target == "craft.make" && session.Status.Message.StartsWith("制造 2 件"), "未按可用资源缩小批量：" + kind);
            }
            var initial = State(); initial.EquipmentCrafting!.MaxQuantity = 100; initial.EquipmentCrafting.Quantity = 8;
            var configuration = new EquipmentCollectionSettings();
            var frozen = new EquipmentCollectionRoutine(configuration).CreateSession(initial, new() { StableFrames = 1 });
            configuration.AllowedExtraCraftPercent = 100;
            Assert(Tick(frozen, initial)?.Target == "craft.make" && frozen.Status.Message.StartsWith("制造 8 件"), "运行中增耗配置被外部修改");
        });
    }

    private static EquipmentCostEstimate Estimate(Observation state) => EquipmentCostEstimator.Estimate(
        EquipmentCollectionPlanner.Create(state.EquipmentCollection!, state.EquipmentCrafting!), ZeroExtraPolicy);
    private static EquipmentCollectionSettings Scope(int n, int r, int sr, int ur) => new()
    {
        IncludeNNormal = (n & 1) != 0, IncludeNAdvanced = (n & 2) != 0, IncludeNSuperior = (n & 4) != 0, IncludeNLegendary = (n & 8) != 0,
        IncludeRNormal = (r & 1) != 0, IncludeRAdvanced = (r & 2) != 0, IncludeRSuperior = (r & 4) != 0, IncludeRLegendary = (r & 8) != 0,
        IncludeSrNormal = (sr & 1) != 0, IncludeSrAdvanced = (sr & 2) != 0, IncludeSrSuperior = (sr & 4) != 0, IncludeSrLegendary = (sr & 8) != 0,
        IncludeUrNormal = (ur & 1) != 0, IncludeUrAdvanced = (ur & 2) != 0, IncludeUrSuperior = (ur & 4) != 0, IncludeUrLegendary = (ur & 8) != 0
    };
    private static Observation AllGradesState()
    {
        var state = State();
        state.EquipmentCollection!.Entries = Enumerable.Range(1, 4).SelectMany(grade => Enumerable.Range(0, 4)
            .Select(quality => new EquipmentCollectionEntry { EquipmentId = grade * 100 + quality, GroupId = grade, Grade = grade, Quality = quality })).ToArray();
        var craft = state.EquipmentCrafting!;
        craft.MaxQuantity = 100; craft.Catalyst = 10000;
        craft.Recipes = Enumerable.Range(1, 4).Select(grade => new EquipmentCraftRecipe
        {
            Id = grade, TalentLevel = 1, CatalystCost = grade * 3, EquipmentIds = Enumerable.Range(grade * 100, 4).ToArray(),
            Materials = [new() { Type = 8, Id = 1, Name = "木材", Required = grade * 2, Owned = 10000 }]
        }).ToArray();
        return state;
    }
    private static IRoutineSession New(Observation state) => new EquipmentCollectionRoutine().CreateSession(state, new() { StableFrames = 1 });
    private static InputCommand? Tick(IRoutineSession session, Observation state) { state.Sequence++; return session.Advance(state.Sequence * 10 + 1, state); }
    private static Observation State() => new()
    {
        Width = 2000, Height = 1200,
        EquipmentCollection = new() { Entries = Enumerable.Range(0, 4).Select(quality => new EquipmentCollectionEntry
        { CollectionId = quality + 1, EquipmentId = 100 + quality, GroupId = 1, Grade = 1, Quality = quality }).ToArray() },
        EquipmentCrafting = new() { DetailVisible = true, CharacterId = 1, TalentLevel = 1, Quantity = 1, MaxQuantity = 1,
            EquipmentCapacity = 100, Catalyst = 100,
            Recipes = [new() { Id = 1, TalentLevel = 1, CatalystCost = 3, EquipmentIds = [100, 101, 102, 103],
                Materials = [new() { Type = 8, Id = 1, Name = "木材", Required = 2, Owned = 100 }] }], SelectedRecipeId = 1 },
        Ui = new() { ["craft.make"] = new() { Clickable = true }, ["craft.minimum"] = new() { Clickable = true },
            ["craft.plus"] = new() { Clickable = true }, ["craft.minus"] = new() { Clickable = true }, ["craft.ten"] = new() { Clickable = true } }
    };
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
}
