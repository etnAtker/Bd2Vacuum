using Avalonia.Media;
using Bd2Vacuum.Protocol;

namespace Bd2Vacuum.Gui;

public sealed record EquipmentQualityMark(bool Collected, bool Included)
{
    public string Symbol => Included ? Collected ? "✓" : "×" : "—";
    public string Label => Included ? Collected ? "已点亮" : "缺少" : $"未纳入目标（{(Collected ? "已点亮" : "缺少")}）";
    public IBrush Color => Included ? Collected ? Brushes.DarkGreen : Brushes.Firebrick : Brushes.Gray;
}

public sealed class EquipmentCollectionRow(int? recipeId, string name, string grade,
    EquipmentQualityMark normal, EquipmentQualityMark advanced, EquipmentQualityMark superior, EquipmentQualityMark legendary) : ObservableObject
{
    private bool current;
    private static readonly IBrush CurrentBackground = new SolidColorBrush(Avalonia.Media.Color.Parse("#E5F3EF"));
    public int? RecipeId { get; } = recipeId;
    public string Name { get; } = name;
    public string Grade { get; } = grade;
    public EquipmentQualityMark Normal { get; } = normal;
    public EquipmentQualityMark Advanced { get; } = advanced;
    public EquipmentQualityMark Superior { get; } = superior;
    public EquipmentQualityMark Legendary { get; } = legendary;
    public bool Current { get => current; set { if (Set(ref current, value)) { Notify(nameof(Background)); Notify(nameof(NameWeight)); } } }
    public IBrush Background => Current ? CurrentBackground : Brushes.Transparent;
    public FontWeight NameWeight => Current ? FontWeight.SemiBold : FontWeight.Normal;
}

public sealed record EquipmentMaterialRow(string Name, string Expected, string Quantile, string Owned,
    IBrush ExpectedColor, IBrush QuantileColor, IBrush OwnedColor);

public sealed class EquipmentCollectionPanelModel : RoutinePanelModel
{
    private EquipmentCollectionSettings settings;
    private EquipmentBatchPolicy batchPolicy;
    private Observation? observation;
    private RoutineStatus? runtimeStatus;
    private bool hasData, completeData, materialsExpanded;
    private string summary = "", expectedCrafts = "—", craftsQuantile = "—";
    private string expectedBatches = "—", batchesQuantile = "—";
    private string batchSummary = "";
    private string status = "请打开装备制造列表或制造详情";
    private string? estimateKey, rowsKey;
    private EquipmentCostEstimate? estimate;
    private IReadOnlyList<EquipmentCollectionRow> equipment = [];
    private IReadOnlyList<EquipmentMaterialRow> materials = [];
    public EquipmentCollectionPanelModel(EquipmentCollectionSettings? settings = null)
    {
        this.settings = (settings ?? new()) with { };
        batchPolicy = new(this.settings.AllowedExtraCraftPercent);
    }
    public bool HasData { get => hasData; private set => Set(ref hasData, value); }
    public bool MaterialsExpanded { get => materialsExpanded; set { if (Set(ref materialsExpanded, value)) Notify(nameof(MaterialsToggleLabel)); } }
    public string MaterialsToggleLabel => MaterialsExpanded ? "收起" : "展开";
    public string Summary { get => summary; private set => Set(ref summary, value); }
    public string ExpectedCrafts { get => expectedCrafts; private set => Set(ref expectedCrafts, value); }
    public string CraftsQuantile { get => craftsQuantile; private set => Set(ref craftsQuantile, value); }
    public string ExpectedBatches { get => expectedBatches; private set => Set(ref expectedBatches, value); }
    public string BatchesQuantile { get => batchesQuantile; private set => Set(ref batchesQuantile, value); }
    public string BatchSummary { get => batchSummary; private set { if (Set(ref batchSummary, value)) Notify(nameof(HasBatchSummary)); } }
    public bool HasBatchSummary => BatchSummary.Length > 0;
    public string QuantileLabel => $"{settings.EstimatePercentile}%分位";
    public string CraftsQuantileLabel => "剩余制造件数 · " + QuantileLabel;
    public string BatchesQuantileLabel => "剩余制造次数 · " + QuantileLabel;
    public string Status { get => status; private set { if (Set(ref status, value)) Notify(nameof(HasStatus)); } }
    public bool HasStatus => Status.Length > 0;
    public IReadOnlyList<EquipmentCollectionRow> Equipment { get => equipment; private set => Set(ref equipment, value); }
    public IReadOnlyList<EquipmentMaterialRow> Materials { get => materials; private set => Set(ref materials, value); }

    public void UpdateSettings(EquipmentCollectionSettings value)
    {
        if (settings == value) return;
        if (settings.AllowedExtraCraftPercent != value.AllowedExtraCraftPercent) batchPolicy = new(value.AllowedExtraCraftPercent);
        settings = value with { }; estimateKey = rowsKey = null;
        Notify(nameof(QuantileLabel)); Notify(nameof(CraftsQuantileLabel));
        Notify(nameof(BatchesQuantileLabel));
        UpdateObservation(observation);
    }

    public override void UpdateStatus(RoutineStatus? value)
    {
        runtimeStatus = value; UpdateHint(); UpdateHighlight();
    }

    private void UpdateHint() => Status = runtimeStatus?.Message ?? (completeData ? "" : "请打开装备制造列表或制造详情");

    private void UpdateHighlight()
    {
        int? recipeId = runtimeStatus?.Phase is "running" or "confirming" &&
            runtimeStatus.State.StartsWith("recipe:", StringComparison.Ordinal) && int.TryParse(runtimeStatus.State.AsSpan(7), out var id) ? id : null;
        foreach (var row in Equipment) row.Current = recipeId.HasValue && row.RecipeId == recipeId;
    }

    public override void UpdateObservation(Observation? value)
    {
        observation = value;
        if (value?.EquipmentCollection is not { Entries.Length: > 0 } collection || value.EquipmentCrafting is not { Recipes.Length: > 0 } crafting)
        {
            HasData = completeData = false; ExpectedCrafts = CraftsQuantile = ExpectedBatches = BatchesQuantile = "—"; BatchSummary = "";
            Equipment = []; Materials = []; estimateKey = rowsKey = null; estimate = null;
            UpdateHint(); return;
        }
        HasData = true;
        var plan = EquipmentCollectionPlanner.Create(collection, crafting, settings);
        Summary = $"已点亮 {plan.Collected} / {plan.Total} · 缺少 {plan.Missing.Count} 个品质 · 装备栏 {crafting.EquipmentCount} / {crafting.EquipmentCapacity}";
        completeData = plan.Complete || (crafting.CharacterId.HasValue && crafting.TalentLevel.HasValue &&
            plan.CandidateRecipes.All(recipe => recipe.CatalystCost.HasValue));
        UpdateHint();
        var selected = collection.Entries.Where(entry => settings.Includes(entry.Grade)).ToArray();
        var nextRowsKey = string.Join(',', selected.Select(entry => $"{entry.EquipmentId}/{entry.Collected}"));
        if (nextRowsKey != rowsKey)
        {
            var groups = selected.GroupBy(entry => entry.GroupId).Select(group =>
            {
                var first = group.First();
                var recipe = crafting.Recipes.FirstOrDefault(item => item.EquipmentIds.Contains(first.EquipmentId));
                EquipmentQualityMark Quality(int quality) => new(group.FirstOrDefault(entry => entry.Quality == quality)?.Collected == true,
                    settings.Includes(first.Grade, quality));
                return (Grade: first.Grade, Sort: recipe?.SortOrder ?? int.MaxValue, Row: new EquipmentCollectionRow(recipe?.Id, first.Name,
                    first.Grade switch { 1 => "N", 2 => "R", 3 => "SR", 4 => "UR", _ => first.Grade.ToString() }, Quality(0), Quality(1), Quality(2), Quality(3)));
            });
            Equipment = groups.OrderBy(group => group.Grade * (settings.Order == EquipmentCraftOrder.HighGradeFirst ? -1 : 1))
                .ThenBy(group => group.Sort).Select(group => group.Row).ToArray();
            rowsKey = nextRowsKey; UpdateHighlight();
        }
        var key = string.Join(',', plan.Missing.Select(entry => entry.EquipmentId)) + ":" +
            string.Join(',', plan.CandidateRecipes.Select(recipe => $"{recipe.Id}/{recipe.CatalystCost}"));
        // 制造动画期间保留上一份估算，等待制造角色恢复。
        if (key != estimateKey && completeData)
        { estimate = EquipmentCostEstimator.Estimate(plan, batchPolicy, settings.EstimatePercentile); estimateKey = key; }
        if (estimate == null) return;
        ExpectedCrafts = estimate.ExpectedCrafts.ToString("N1"); CraftsQuantile = estimate.CraftsQuantile.ToString("N0");
        ExpectedBatches = estimate.ExpectedBatches.ToString("N1"); BatchesQuantile = estimate.BatchesQuantile.ToString("N0");
        BatchSummary = $"平均多制造{estimate.ExtraCraftPercent:0.0}%的装备，预计减少{estimate.ReducedBatchPercent:0.0}%的制造次数";
        var holdings = crafting.Recipes.SelectMany(recipe => recipe.Materials).GroupBy(material => (material.Type, material.Id))
            .ToDictionary(group => group.Key, group => (long)group.First().Owned);
        holdings[(12, 0)] = crafting.Catalyst;
        var nextMaterials = estimate.Materials.Select(material =>
        {
            var owned = holdings.GetValueOrDefault((material.Type, material.Id));
            var name = material.Type == 12 && crafting.CatalystName.Length > 0 ? crafting.CatalystName : material.Name;
            return new EquipmentMaterialRow(name, material.Expected.ToString("N1"), material.Quantile.ToString("N0"), owned.ToString("N0"),
                owned < material.Expected ? Brushes.Firebrick : Brushes.Black, owned < material.Quantile ? Brushes.Firebrick : Brushes.Black,
                owned < material.Quantile ? Brushes.Firebrick : Brushes.Black);
        }).ToArray();
        if (!Materials.SequenceEqual(nextMaterials)) Materials = nextMaterials;
    }
}
