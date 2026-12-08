using System.Text.Json;
using Bd2Vacuum.Protocol;
using YamlDotNet.RepresentationModel;

namespace Bd2Vacuum;

public sealed record RoutineDefinition(string Name, string Start, Watch Watch,
    IReadOnlyDictionary<string, StateDefinition> States, int StableFrames = 2);
public sealed record StateDefinition(string Id, string Name, bool Finish, long TimeoutMs, IReadOnlyList<Transition> Transitions);
public sealed record Transition(string To, Condition When, string? Click, Condition? Confirm, int TimeoutMs = 10000);
public sealed record Condition(string? Field = null, string? Eq = null, string? Same = null,
    string? Visible = null, string? Absent = null, IReadOnlyList<Condition>? All = null, IReadOnlyList<Condition>? Any = null,
    string? Present = null);
public sealed record RoutineStatus(string State, string Phase, string Message);

public static class RoutineYaml
{
    public static RoutineDefinition Parse(string text)
    {
        var yaml = new YamlStream(); yaml.Load(new StringReader(text));
        var root = Map(yaml.Documents.Single().RootNode);
        Check(root, "name", "start", "observe", "states", "stableFrames");
        var observe = Map(Required(root, "observe")); Check(observe, "topics", "targets");
        var watch = new Watch { Topics = Strings(Required(observe, "topics")), Targets = Strings(Required(observe, "targets")) };
        if (watch.Topics.Any(topic => topic is not ("quest" or "quicklyQuest" or "battle")))
            throw new InvalidDataException("存在尚未实现的观测数据组");
        var states = new Dictionary<string, StateDefinition>(StringComparer.Ordinal);
        foreach (var entry in Map(Required(root, "states")).Children)
        {
            var id = Text(entry.Key); var state = Map(entry.Value);
            Check(state, "name", "finish", "timeoutMs", "transitions");
            var transitions = new List<Transition>();
            if (Optional(state, "transitions") is { } list)
                foreach (var item in ((YamlSequenceNode)list).Children)
                {
                    var transition = Map(item); Check(transition, "to", "when", "click", "confirm", "timeoutMs");
                    var click = Value(transition, "click");
                    if (click != null && !watch.Targets.Contains(click)) throw new InvalidDataException("点击目标未声明观测：" + click);
                    transitions.Add(new(Text(Required(transition, "to")), ReadCondition(Required(transition, "when")), click,
                        Optional(transition, "confirm") is { } confirmation ? ReadCondition(confirmation) : null,
                        Number(transition, "timeoutMs", 10000)));
                }
            states.Add(id, new(id, Value(state, "name") ?? id, Value(state, "finish") == "true",
                Number(state, "timeoutMs", 1800000), transitions));
        }
        var start = Text(Required(root, "start"));
        if (!states.ContainsKey(start) || states.Values.SelectMany(state => state.Transitions).Any(t => !states.ContainsKey(t.To)))
            throw new InvalidDataException("任务引用了不存在的节点");
        var stable = Number(root, "stableFrames", 2);
        if (stable < 1) throw new InvalidDataException("stableFrames 必须大于零");
        return new(Text(Required(root, "name")), start, watch, states, stable);
    }

    private static Condition ReadCondition(YamlNode node)
    {
        var map = Map(node); Check(map, "field", "eq", "same", "visible", "absent", "all", "any", "present");
        var branches = new[] { "field", "visible", "absent", "all", "any", "present" }.Count(key => Optional(map, key) != null);
        if (branches != 1) throw new InvalidDataException("条件必须且只能使用一种判断");
        if (Optional(map, "field") != null && (Optional(map, "eq") == null) == (Optional(map, "same") == null))
            throw new InvalidDataException("字段条件必须指定 eq 或 same");
        IReadOnlyList<Condition>? Children(string key) => Optional(map, key) is YamlSequenceNode items
            ? items.Children.Select(ReadCondition).ToArray() : null;
        var condition = new Condition(Value(map, "field"), Value(map, "eq"), Value(map, "same"),
            Value(map, "visible"), Value(map, "absent"), Children("all"), Children("any"), Value(map, "present"));
        if (condition.All?.Count == 0 || condition.Any?.Count == 0) throw new InvalidDataException("组合条件不能为空");
        return condition;
    }
    private static YamlMappingNode Map(YamlNode node) => node as YamlMappingNode ?? throw new InvalidDataException("应为 YAML 映射");
    private static string Text(YamlNode node) => (node as YamlScalarNode)?.Value ?? throw new InvalidDataException("应为标量");
    private static YamlNode? Optional(YamlMappingNode node, string key) => node.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;
    private static YamlNode Required(YamlMappingNode node, string key) => Optional(node, key) ?? throw new InvalidDataException("缺少字段：" + key);
    private static string? Value(YamlMappingNode node, string key) => Optional(node, key) is { } value ? Text(value) : null;
    private static int Number(YamlMappingNode node, string key, int fallback)
    {
        var value = Value(node, key); var number = value == null ? fallback : int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        return number > 0 ? number : throw new InvalidDataException(key + " 必须大于零");
    }
    private static string[] Strings(YamlNode node) => ((YamlSequenceNode)node).Children.Select(Text).ToArray();
    private static void Check(YamlMappingNode node, params string[] allowed)
    {
        foreach (var key in node.Children.Keys.Select(Text))
            if (!allowed.Contains(key)) throw new InvalidDataException("未知配置字段：" + key);
    }
}

// 从旧项目迁移确定性状态机的观测、动作、确认三个阶段；改为直接判断探针事实。
public sealed class RoutineMachine
{
    private readonly RoutineDefinition definition;
    private readonly Dictionary<Condition, int> consecutive = new(ReferenceEqualityComparer.Instance);
    private StateDefinition current;
    private Transition? pending;
    private bool actionInFlight;
    private bool interrupted;
    private int attempts;
    private long stateSince, pendingSince, lastSequence = -1;
    public RoutineStatus Status { get; private set; }
    public bool Finished => Status.Phase is "completed" or "faulted" or "stopped";

    public RoutineMachine(RoutineDefinition definition)
    {
        this.definition = definition; current = definition.States[definition.Start];
        Status = new(current.Id, current.Finish ? "completed" : "running", current.Name);
    }

    public string? Advance(long now, Observation observation)
    {
        if (Finished || actionInFlight) return null;
        if (stateSince == 0) stateSince = now;
        if (pending != null && now - pendingSince >= pending.TimeoutMs) { Fail("动作后的状态确认超时"); return null; }
        if (now - stateSince >= current.TimeoutMs) { Fail("任务节点等待超时"); return null; }
        if (lastSequence >= observation.Sequence) return null;
        lastSequence = observation.Sequence;
        var json = JsonSerializer.SerializeToElement(observation, WireJson.Default.Observation);
        if (pending != null)
        {
            // 先确认业务是否已推进，避免按下时已经生效的动作被重复执行。
            if ((pending.Confirm != null || !interrupted) && Satisfied(pending.Confirm, json, observation))
            {
                current = definition.States[pending.To]; pending = null; stateSince = now; consecutive.Clear();
                interrupted = false; attempts = 0;
                Status = new(current.Id, current.Finish ? "completed" : "running", current.Name);
                return null;
            }
            if (!interrupted) return null;
            if (pending.Click == null || !CanClick(pending.Click, observation))
            { consecutive.Remove(pending.When); return null; }
            if (!Satisfied(pending.When, json, observation)) return null;
            if (attempts >= 3) { Fail("点击连续被打断，已达到 3 次尝试上限"); return null; }
            attempts++; interrupted = false; actionInFlight = true; consecutive.Clear();
            Status = new(current.Id, "confirming", $"重新点击 {pending.Click} · 第 {attempts}/3 次");
            return pending.Click;
        }
        foreach (var transition in current.Transitions)
        {
            if (!Satisfied(transition.When, json, observation)) continue;
            if (transition.Click is { } target && !CanClick(target, observation)) continue;
            pending = transition; pendingSince = now; consecutive.Clear(); actionInFlight = transition.Click != null;
            interrupted = false; attempts = actionInFlight ? 1 : 0;
            Status = new(current.Id, "confirming", transition.Click == null ? $"转入 {definition.States[transition.To].Name}" :
                $"点击 {transition.Click} · 等待进入 {definition.States[transition.To].Name}");
            return transition.Click;
        }
        return null;
    }
    public void ActionCompleted(long afterSequence = -1, bool interrupted = false)
    {
        actionInFlight = false; lastSequence = Math.Max(lastSequence, afterSequence); consecutive.Clear();
        this.interrupted = interrupted;
        if (interrupted) Status = new(current.Id, "confirming", "点击被打断，等待新的可操作观测");
    }
    public void ResetObservations() => consecutive.Clear();
    public void Fail(string message) { actionInFlight = false; Status = new(current.Id, "faulted", message); }
    public void Stop() => Status = new(current.Id, "stopped", "已停止");
    private static bool CanClick(string target, Observation observation) => !observation.Loading && !observation.Blocked &&
        observation.Ui.TryGetValue(target, out var ui) && ui.Clickable;
    private bool Satisfied(Condition? condition, JsonElement state, Observation observation)
    {
        if (condition == null) return true;
        var raw = Evaluate(condition, state, observation);
        var count = raw ? consecutive.GetValueOrDefault(condition) + 1 : 0;
        consecutive[condition] = count;
        return count >= definition.StableFrames;
    }
    public static bool Evaluate(Condition condition, JsonElement state, Observation observation)
    {
        if (condition.All != null) return condition.All.All(child => Evaluate(child, state, observation));
        if (condition.Any != null) return condition.Any.Any(child => Evaluate(child, state, observation));
        if (condition.Present != null) return observation.Ui.ContainsKey(condition.Present);
        if (condition.Visible != null) return CanClick(condition.Visible, observation);
        if (condition.Absent != null) return !observation.Loading && !observation.Blocked && !observation.Ui.ContainsKey(condition.Absent);
        var value = Read(state, condition.Field!);
        if (value == null) return false;
        return condition.Same != null ? value == Read(state, condition.Same) : value == condition.Eq;
    }
    private static string? Read(JsonElement state, string field)
    {
        foreach (var part in field.Split('.'))
            if (state.ValueKind != JsonValueKind.Object || !state.TryGetProperty(part, out state)) return null;
        return state.ValueKind switch { JsonValueKind.Null => null, JsonValueKind.String => state.GetString(), _ => state.GetRawText() };
    }
}
