using System.Text.Json;
using System.Text.Json.Serialization;
using Bd2Vacuum.Protocol;

namespace Bd2Vacuum;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, WriteIndented = false)]
[JsonSerializable(typeof(Packet))]
[JsonSerializable(typeof(Observation))]
[JsonSerializable(typeof(AppSettings))]
public partial class WireJson : JsonSerializerContext
{
    public static string Encode(Packet packet) => JsonSerializer.Serialize(packet, Default.Packet);
    public static Packet Decode(string line) => JsonSerializer.Deserialize(line, Default.Packet)
        ?? throw new InvalidDataException("报文为空");
}

public sealed class AppSettings
{
    public string GameDirectory { get; set; } = "";
    public bool WriteTrafficLog { get; set; }
    public ExecutionSettings Execution { get; set; } = new();
    public MainStorySettings MainStory { get; set; } = new();
    public EquipmentCollectionSettings EquipmentCollection { get; set; } = new();
    public MapResourceSettings MapResource { get; set; } = new();
    public FishingSettings Fishing { get; set; } = new();
    public static string DirectoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Bd2Vacuum");
    public static AppSettings Load(string? file = null)
    {
        file ??= Path.Combine(DirectoryPath, "settings.json");
        return File.Exists(file) ? JsonSerializer.Deserialize(File.ReadAllText(file), WireJson.Default.AppSettings)! : new();
    }
    public void Save(string? file = null)
    {
        file ??= Path.Combine(DirectoryPath, "settings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        File.WriteAllText(file, JsonSerializer.Serialize(this, WireJson.Default.AppSettings) + "\n");
    }
}
