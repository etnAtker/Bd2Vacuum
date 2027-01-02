using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace Bd2Vacuum;

[JsonConverter(typeof(StringEnumConverter))]
public enum TaskKind { MapResource, Fishing, MainStory, EquipmentCollection, Tactics, BattleSolver }

public sealed record WindowPosition(float X, float Y)
{
    internal static (float X, float Y) Fit(WindowPosition? position, float maxX, float maxY) =>
        position == null ? (maxX / 2, maxY / 2) : (Math.Min(position.X, maxX), Math.Min(position.Y, maxY));

    internal void Validate()
    {
        if (!float.IsFinite(X) || !float.IsFinite(Y) || X < 0 || Y < 0)
            throw new InvalidDataException("窗口坐标须为非负有限数");
    }
}

public sealed class SolverSettings
{
    public int Seconds { get; set; } = 30;
    public bool Reposition { get; set; } = true;
    public bool Reorder { get; set; } = true;
    public bool Burst { get; set; } = true;
    public bool AllowCasualties { get; set; } = true;
    public bool AllowCritical { get; set; } = true;
    public int RetryLimit { get; set; } = 5;
}

public sealed class AppSettings
{
    public const int MinOpacity = 30;
    public const int MinZoom = 70, MaxZoom = 200;
    public TaskKind[] TaskOrder { get; set; } =
        [TaskKind.MapResource, TaskKind.Fishing, TaskKind.Tactics, TaskKind.BattleSolver, TaskKind.MainStory, TaskKind.EquipmentCollection];
    public int WindowOpacity { get; set; } = 100;
    public int WindowZoom { get; set; } = 100;
    public WindowPosition? PanelPosition { get; set; }
    public WindowPosition BarPosition { get; set; } = new(18, 18);
    public string SolveKey { get; set; } = "F7";
    public string ToggleKey { get; set; } = "F8";
    public string PauseKey { get; set; } = "F9";
    public string StopKey { get; set; } = "F10";
    public bool AutoCheckUpdates { get; set; } = true;
    public bool WriteLog { get; set; }
    public bool MuteOnFocusLoss { get; set; }
    public bool RightClickBack { get; set; }
    public bool CounselingHint { get; set; } = true;
    public bool CollectibleHighlight { get; set; } = true;
    public ExecutionSettings Execution { get; set; } = new();
    public MainStorySettings MainStory { get; set; } = new();
    public EquipmentCollectionSettings EquipmentCollection { get; set; } = new();
    public MapResourceSettings MapResource { get; set; } = new();
    public bool TacticsUseOnlyCostume { get; set; } = true;
    public SolverSettings Solver { get; set; } = new();
    public FishingSettings Fishing { get; set; } = new();

    private static readonly JsonSerializerSettings Json = new()
    {
        ContractResolver = new CamelCasePropertyNamesContractResolver(),
        NullValueHandling = NullValueHandling.Ignore,
        Formatting = Formatting.Indented
    };
    public static string DirectoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Bd2Vacuum");
    private static string SettingsFile => Path.Combine(DirectoryPath, "settings.json");
    public void Validate()
    {
        if (TaskOrder.Length != Enum.GetValues(typeof(TaskKind)).Length ||
            TaskOrder.Distinct().Count() != TaskOrder.Length || TaskOrder.Any(task => !Enum.IsDefined(typeof(TaskKind), task)))
            throw new InvalidDataException("任务顺序须包含所有任务，且不能重复");
        if (WindowOpacity is < MinOpacity or > 100)
            throw new InvalidDataException($"窗口不透明度须在 {MinOpacity}% 到 100% 之间");
        if (WindowZoom is < MinZoom or > MaxZoom)
            throw new InvalidDataException($"窗口缩放须在 {MinZoom}% 到 {MaxZoom}% 之间");
        PanelPosition?.Validate();
        BarPosition.Validate();
        string[] keys = [SolveKey, ToggleKey, PauseKey, StopKey];
        if (keys.Any(string.IsNullOrWhiteSpace) || keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != keys.Length)
            throw new InvalidDataException("求解并执行、面板、暂停和停止快捷键不能为空或重复");
        Execution.Validate();
        if (Solver.RetryLimit is < 0 or > 99) throw new InvalidDataException("重新挑战次数须为 0 至 99 次");
        if (Solver.Seconds is < 1 or > 300) throw new InvalidDataException("求解时限须为 1 至 300 秒");
        MainStory.Validate();
        EquipmentCollection.Validate();
        MapResource.Validate();
        Fishing.Validate();
    }

    // 左栏排序只保存已生效的设置，写入成功后再更新显示顺序。
    internal void MoveTask(int from, int to, string? file = null)
    {
        var order = TaskOrder.ToList();
        ListReorder.Move(order, from, to);
        var next = (AppSettings)MemberwiseClone();
        next.TaskOrder = order.ToArray();
        next.Save(file);
        TaskOrder = next.TaskOrder;
    }

    public string Serialize() => JsonConvert.SerializeObject(this, Json);
    public static AppSettings Parse(string text)
    {
        var data = JObject.Parse(text);
        var value = data.ToObject<AppSettings>(JsonSerializer.Create(Json)) ?? throw new InvalidDataException("配置不能为空");
        // 旧配置可能已把 F7 分给其他操作，保留原绑定，避免意外启动战斗。
        if (data.GetValue(nameof(SolveKey), StringComparison.OrdinalIgnoreCase) == null &&
            new[] { value.ToggleKey, value.PauseKey, value.StopKey }.Contains(value.SolveKey, StringComparer.OrdinalIgnoreCase))
            value.SolveKey = "None";
        if (value.TaskOrder.Length == 4 && !value.TaskOrder.Contains(TaskKind.Tactics))
            value.TaskOrder = [.. value.TaskOrder.Take(2), TaskKind.Tactics, .. value.TaskOrder.Skip(2)];
        if (value.TaskOrder.Length == 5 && !value.TaskOrder.Contains(TaskKind.BattleSolver))
        {
            int index = Array.IndexOf(value.TaskOrder, TaskKind.Tactics) + 1;
            value.TaskOrder = [.. value.TaskOrder.Take(index), TaskKind.BattleSolver, .. value.TaskOrder.Skip(index)];
        }
        return value;
    }
    public static AppSettings Load(string? file = null)
    {
        file ??= SettingsFile;
        var value = File.Exists(file) ? Parse(File.ReadAllText(file)) : new();
        value.Validate();
        return value;
    }
    // 界面继续编辑自己的副本。写入成功后才把独立的配置交给任务。
    internal AppSettings SaveChanges(AppSettings current, string? file = null)
    {
        var json = Serialize();
        if (json == current.Serialize()) return current;
        var next = Parse(json);
        next.Write(json, file);
        return next;
    }

    public void Save(string? file = null) => Write(Serialize(), file);

    private void Write(string json, string? file)
    {
        Validate();
        file ??= SettingsFile;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var temp = file + ".new";
        File.WriteAllText(temp, json + "\n");
        if (File.Exists(file)) File.Replace(temp, file, null);
        else File.Move(temp, file);
    }
}
