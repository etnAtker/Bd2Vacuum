using System.Text.Json.Serialization;

namespace Bd2Vacuum;

public enum EquipmentCraftOrder { LowGradeFirst, HighGradeFirst }

public sealed record EquipmentCollectionSettings
{
    public int EstimatePercentile { get; set; } = 90;
    public double AllowedExtraCraftPercent { get; set; } = 5;
    public bool IncludeN { get; set; } = true;
    public bool IncludeR { get; set; } = true;
    public bool IncludeSr { get; set; } = true;
    public bool IncludeUr { get; set; } = true;
    public EquipmentCraftOrder Order { get; set; }
    public int MaxCrafts { get; set; }
    public int ResultTimeoutSeconds { get; set; } = 30;
    [JsonIgnore]
    public int OrderIndex { get => (int)Order; set => Order = (EquipmentCraftOrder)value; }

    public bool Includes(int grade) => grade switch { 1 => IncludeN, 2 => IncludeR, 3 => IncludeSr, 4 => IncludeUr, _ => false };

    public void Validate()
    {
        if (EstimatePercentile is < 1 or > 99) throw new InvalidDataException("预估分位数须在 1% 至 99% 之间");
        if (!double.IsFinite(AllowedExtraCraftPercent) || AllowedExtraCraftPercent is < 0 or > 100)
            throw new InvalidDataException("允许期望增耗须在 0% 至 100% 之间");
        if (!IncludeN && !IncludeR && !IncludeSr && !IncludeUr) throw new InvalidDataException("请至少选择一种装备稀有度");
        if (!Enum.IsDefined(Order)) throw new InvalidDataException("制造顺序无效");
        if (MaxCrafts < 0) throw new InvalidDataException("本次制造上限不能小于零");
        if (ResultTimeoutSeconds < 1) throw new InvalidDataException("制造结果等待超时必须大于零");
    }
}
