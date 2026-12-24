using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

if (args.Length != 4 || string.IsNullOrWhiteSpace(args[2]) || !Uri.IsWellFormedUriString(args[3], UriKind.Absolute) || !int.TryParse(args[1], out var group) || group <= 0)
    throw new ArgumentException("参数为攻略 JSONL 路径、游戏 BingoGroupId、出处标题、链接");
var date = Path.GetFileNameWithoutExtension(args[0]);
if (!Regex.IsMatch(date, @"^\d{4}$")) throw new InvalidDataException("文件名须为更新日期 MMdd");
var overrides = JsonSerializer.Deserialize<CostumeOverride[]>(
    File.ReadAllText(Path.Combine("tools", "Bd2Vacuum.Tactics", "CostumeOverrides.json")))!
    .Where(o => o.Date == date && o.Group == group).ToDictionary(o => (o.Stage, o.Name, o.Source), o => o.Costume);
var stages = new SortedDictionary<int, List<Move[]>>();
foreach (var line in File.ReadLines(args[0]).Where(l => !string.IsNullOrWhiteSpace(l)))
{
    using var json = JsonDocument.Parse(line);
    var root = json.RootElement;
    var title = root.GetProperty("title").GetString()!;
    var stage = int.Parse(Regex.Match(title, @"战术教材\s*(\d+)$").Groups[1].Value);
    var turns = new List<Move[]>();
    stages.Add(stage, turns);
    foreach (var round in root.GetProperty("roundInfos").EnumerateArray())
    {
        var grid = round.GetProperty("ourPositionData").EnumerateArray().ToArray();
        if (grid.Length != 12) throw new InvalidDataException($"{title} 站位数量异常");
        var positions = grid.Select((unit, index) => (unit, index)).Where(p => p.unit.TryGetProperty("uniqueKey", out _))
            .ToDictionary(p => p.unit.GetProperty("uniqueKey").GetString()!);
        var moves = new List<Move>();
        foreach (var unit in round.GetProperty("ourSortData").EnumerateArray())
        {
            string? Text(string key) => unit.GetProperty(key).GetString();
            var action = Text("actionType")!;
            if (!positions.Remove(Text("uniqueKey")!, out var p) || p.unit.GetProperty("actionType").GetString() != action ||
                action is not ("repel" or "damage" or "skills" or "dead"))
                throw new InvalidDataException($"{title} 站位与行动不一致");
            var pet = Text("type") == "pet";
            var costume = action != "skills" || pet ? null : unit.GetProperty("currentSkin").GetProperty("name").GetString();
            if (action == "skills" && !pet && string.IsNullOrWhiteSpace(costume))
                throw new InvalidDataException($"{title} 未指定技能服装");
            var name = Text("name")!;
            if (costume != null && overrides.TryGetValue((stage, name, costume), out var fixedCostume))
                costume = fixedCostume;
            moves.Add(new(name, p.index, action, costume, pet, 0));
        }
        if (positions.Count != 0 || moves.Count == 0) throw new InvalidDataException($"{title} 存在未编排角色");
        turns.Add(moves.ToArray());
    }
    if (turns.Count == 0) throw new InvalidDataException($"{title} 缺少回合");
    // 备注中的号位按当回合出手顺序编号。同一行可指定多名角色。
    foreach (var note in root.GetProperty("remark").GetString()!.Split('\n'))
    {
        var text = note.Replace("不开爆发", "").Replace("无爆发", "");
        if (!text.Contains("爆发")) continue;
        var round = Regex.Match(text, @"第?(\d+)回合");
        var bursts = Regex.Matches(text, @"[（(](\d+)号位[）)]\s*([123])级爆发");
        if (!round.Success || bursts.Count != Regex.Count(text, "爆发") || int.Parse(round.Groups[1].Value) % 2 != 1)
            throw new InvalidDataException($"{title} 请核对爆发说明 {note}");
        var moves = turns[int.Parse(round.Groups[1].Value) / 2];
        foreach (Match match in bursts)
        {
            var i = int.Parse(match.Groups[1].Value) - 1;
            if (moves[i].Action != "skills" || moves[i].Burst != 0) throw new InvalidDataException($"{title} 爆发号位异常");
            moves[i] = moves[i] with { Burst = int.Parse(match.Groups[2].Value) };
        }
    }
}
if (stages.Count == 0 || !stages.Keys.SequenceEqual(Enumerable.Range(1, stages.Count)))
    throw new InvalidDataException("须提供本期全部关卡，关号从 1 开始连续编号");
var options = new JsonSerializerOptions
{
    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault
};
var path = Path.Combine("src", "Bd2Vacuum", "Resources", "Tactics", date + ".json");
Directory.CreateDirectory(Path.GetDirectoryName(path)!);
var source = JsonSerializer.Serialize(new { title = args[2], url = args[3] }, options);
var rows = stages.Values.Select(turns => "    [\n" + string.Join(",\n", turns.Select(t => "      " + JsonSerializer.Serialize(t, options))) + "\n    ]");
File.WriteAllText(path, $"{{\n  \"group\": {group},\n  \"source\": {source},\n  \"stages\": [\n{string.Join(",\n", rows)}\n  ]\n}}\n");
Console.WriteLine($"{path} · {stages.Count} 关 · {stages.Values.Sum(t => t.Count)} 个我方回合");

record CostumeOverride(string Date, int Group, int Stage, string Name, string Source, string Costume);
record Move(string Name, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int Cell, string Action, string? Costume, bool Pet, int Burst);
