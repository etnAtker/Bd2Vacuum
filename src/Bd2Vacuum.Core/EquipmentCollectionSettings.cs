using System.Text.Json.Serialization;

namespace Bd2Vacuum;

public enum EquipmentCraftOrder { LowGradeFirst, HighGradeFirst }

public sealed record EquipmentCollectionSettings
{
    public int EstimatePercentile { get; set; } = 90;
    public double AllowedExtraCraftPercent { get; set; } = 5;
    public bool IncludeNNormal { get; set; } = true;
    public bool IncludeNAdvanced { get; set; } = true;
    public bool IncludeNSuperior { get; set; } = true;
    public bool IncludeNLegendary { get; set; } = true;
    public bool IncludeRNormal { get; set; } = true;
    public bool IncludeRAdvanced { get; set; } = true;
    public bool IncludeRSuperior { get; set; } = true;
    public bool IncludeRLegendary { get; set; } = true;
    public bool IncludeSrNormal { get; set; } = true;
    public bool IncludeSrAdvanced { get; set; } = true;
    public bool IncludeSrSuperior { get; set; } = true;
    public bool IncludeSrLegendary { get; set; }
    public bool IncludeUrNormal { get; set; } = true;
    public bool IncludeUrAdvanced { get; set; } = true;
    public bool IncludeUrSuperior { get; set; }
    public bool IncludeUrLegendary { get; set; }
    public EquipmentCraftOrder Order { get; set; }
    public int MaxCrafts { get; set; }
    public int ResultTimeoutSeconds { get; set; } = 30;
    [JsonIgnore]
    public int OrderIndex { get => (int)Order; set => Order = (EquipmentCraftOrder)value; }

    public int QualityMask(int grade) => grade switch
    {
        1 => Mask(IncludeNNormal, IncludeNAdvanced, IncludeNSuperior, IncludeNLegendary),
        2 => Mask(IncludeRNormal, IncludeRAdvanced, IncludeRSuperior, IncludeRLegendary),
        3 => Mask(IncludeSrNormal, IncludeSrAdvanced, IncludeSrSuperior, IncludeSrLegendary),
        4 => Mask(IncludeUrNormal, IncludeUrAdvanced, IncludeUrSuperior, IncludeUrLegendary),
        _ => 0
    };
    public bool Includes(int grade) => QualityMask(grade) != 0;
    public bool Includes(int grade, int quality) => quality is >= 0 and <= 3 && (QualityMask(grade) & 1 << quality) != 0;

    private static int Mask(bool normal, bool advanced, bool superior, bool legendary) =>
        (normal ? 1 : 0) | (advanced ? 2 : 0) | (superior ? 4 : 0) | (legendary ? 8 : 0);

    public void Validate()
    {
        if (EstimatePercentile is < 1 or > 99) throw new InvalidDataException("预估分位数须在 1% 至 99% 之间");
        if (!double.IsFinite(AllowedExtraCraftPercent) || AllowedExtraCraftPercent is < 0 or > 100)
            throw new InvalidDataException("允许期望增耗须在 0% 至 100% 之间");
        if (!Enumerable.Range(1, 4).Any(Includes)) throw new InvalidDataException("请至少选择一个装备品质目标");
        if (!Enum.IsDefined(Order)) throw new InvalidDataException("制造顺序无效");
        if (MaxCrafts < 0) throw new InvalidDataException("本次制造上限不能小于零");
        if (ResultTimeoutSeconds < 1) throw new InvalidDataException("制造结果等待超时必须大于零");
    }
}
