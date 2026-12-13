using Bd2Vacuum.Protocol;
using static Bd2Vacuum.MapResourcePlanner;

namespace Bd2Vacuum;

public sealed class MapResourceRoutine(MapResourceSettings options) : IRoutine
{
    public string Name => "收取地图资源";
    public Watch Watch { get; } = new() { Topics = ["mapResource", "battle"], Targets = ["map.controls", "reward.close"] };

    private static MapResourceRow? CurrentMap(MapResourceState state) =>
        state.Maps.FirstOrDefault(m => m.MapId == state.MapId);

    public string? CheckStart(Observation observation)
    {
        if (observation.MapResource is not { } state || CurrentMap(state) is not { } here)
            return "等待章节地图数据，请确认探针已更新并进入游戏场景";
        var target = here.IsHuntingGround ? "map.hunt.exit:" + here.MapId : "map.skills";
        if (observation.Loading || observation.Blocked || state.Busy || state.Navigating ||
            observation.Battle?.Playing == true || !state.FieldVisible || state.SkillsOpen || state.PackTab >= 0 ||
            state.TravelPageId > 0 || !RoutineMachine.CanClick(target, observation))
            return "请在可自由操作的地图场景开始，先结束当前交互或寻路";
        if (state.Packs.All(pack => options.DisabledPacks.Contains(pack.PackId))) return "没有已开放且启用的章节";
        if (state.Skills.Length == 0) return "未读取到可用于收取地图资源的天赋";
        return null;
    }

    public IRoutineSession CreateSession(Observation initial, ExecutionSettings settings)
    {
        options.Validate();
        settings.Validate();
        if (CheckStart(initial) is { } error) throw new InvalidOperationException(error);
        var state = initial.MapResource!;
        var order = options.Ordered(state.Packs).Where(p => !options.DisabledPacks.Contains(p.PackId)).ToArray();
        return new Session(settings with { }, order, state, options.ContinueOverwhelmAfterAbsorb);
    }

    private sealed class Session(ExecutionSettings settings, MapResourcePack[] order, MapResourceState initial,
        bool continueOverwhelmAfterAbsorb) : IRoutineSession
    {
        private sealed record Step(InputCommand Command, string Description, Func<MapResourceState, Observation, bool> Confirm,
            Action<MapResourceState>? Done = null, Action? Fallback = null, long Timeout = 0);

        private readonly HashSet<int> visited = [];
        private readonly HashSet<(int From, int To)> interruptedWalks = [];
        private bool needSummary = !initial.SummaryReady && order.Any(pack => pack.PackId != initial.PackId);
        private const int PickResponseTimeoutMs = 5000;
        private int index, destination, collected, skipped, retriedPickMap, checkedMap;
        private enum Route { Station, Walk, Gate, Direction }
        private readonly HashSet<MapLeg> blocked = [], traversed = [];
        private MapLeg? leg;
        private long progressSince;
        private float remaining;
        private string GateTarget(string suffix) => $"map.gate{suffix}:{leg!.Value.From}:{leg.Value.GateId}:{destination}";
        private string StopTarget(int map) => route == Route.Gate && leg is { } path
            ? $"map.gate.stop:{path.GateId}:{map}" : "map.nav.stop:" + map;
        private Route route;
        private bool approached, inFlight;
        private long lastSequence = -1, since;
        private string stableKey = "", lastSkip = "";
        private int frames, scrolls;
        private Step? pending;
        private MapResourcePack Pack => order[index];
        public RoutineStatus Status { get; private set; } = new("map", "running", "读取本次章节顺序和天赋次数");
        public bool Finished => Status.Phase is "completed" or "faulted" or "stopped";

        public InputCommand? Advance(long now, Observation observation)
        {
            if (inFlight || Finished || observation.Sequence <= lastSequence) return null;
            lastSequence = observation.Sequence;
            if (since == 0) since = now;
            var state = observation.MapResource;
            if (observation.Battle?.Playing == true) { Fail("途中进入战斗，已停止收取"); return null; }
            var ready = !observation.Loading && !observation.Blocked && state != null && !state.Busy;
            var timeout = pending is { Timeout: > 0 } step ? step.Timeout : settings.ConfirmationTimeoutMs;
            if (now - since >= timeout)
            {
                if (ready && pending?.Fallback is { } fallback)
                {
                    fallback();
                    ClearStep(now);
                }
                else Fail(Status.Message + "，等待游戏确认超时，请核对游戏状态后重新开始");
                return null;
            }
            if (!ready || state == null) { ResetObservations(); return null; }
            if (leg is { } active && pending != null && state.PackId == Pack.PackId && state.MapId != active.From &&
                state.FieldVisible && state.TravelPageId == 0 && CurrentMap(state) is { } landed &&
                (landed.IsHuntingGround || !active.Station && state.MapId != destination))
            {
                // 走到了不同的落点。先结束本段，按实际地图重新规划。
                if (!Stable($"landed:{state.MapId}", true)) return null;
                if (!landed.IsHuntingGround && state.Navigating && RoutineMachine.CanClick(StopTarget(state.MapId), observation))
                {
                    destination = state.MapId;
                    pending = null;
                    ResetObservations();
                }
                else
                {
                    RejectLeg();
                    ClearStep(now);
                    return null;
                }
            }
            // 仅在同一寻路列表项仍可点击时重开地图。弹窗、切图和实际行走沿用原确认期限。
            Step? next = null;
            if (now - since >= PickResponseTimeoutMs && state.TravelPageId > 0 &&
                pending?.Command.Target is { } pickTarget &&
                (pickTarget == "map.move.pick:" + state.TravelPageId ||
                    route == Route.Gate && leg != null && pickTarget == GateTarget(".pick")) &&
                !state.Navigating && !observation.VisibleUi.Contains("AutoMoveConfirmPopupUI") &&
                RoutineMachine.CanClick(pickTarget, observation))
            {
                var page = state.TravelPageId;
                next = retriedPickMap == page
                    ? LeaveMap(route, $"{Pack.Name} · {state.Maps.FirstOrDefault(m => m.MapId == destination)?.Name}")
                    : Click("map.close", "寻路列表未响应，退出地图后重试",
                        (s, _) => s.TravelPageId == 0 && s.FieldVisible,
                        _ => { retriedPickMap = page; approached = false; });
            }
            else if (route == Route.Gate && leg != null && pending?.Command.Target is { } gateTarget &&
                gateTarget.StartsWith("map.gate", StringComparison.Ordinal) &&
                now - since >= PickResponseTimeoutMs && state.MapId == leg.Value.From &&
                !state.Navigating && !observation.VisibleUi.Contains("AutoMoveConfirmPopupUI") &&
                (state.TravelPageId > 0 || state.FieldVisible))
            {
                // 可能点了图标仍停在原页，也可能原生导航结束时尚未触碰出口。
                if (state.TravelPageId > 0) next = LeaveMap(route, Pack.Name);
                else
                {
                    route = Route.Direction;
                    ClearStep(now);
                    return null;
                }
            }
            else if (pending != null)
            {
                if (!Stable("confirm", pending.Confirm(state, observation))) return null;
                pending.Done?.Invoke(state);
                ClearStep(now);
                return null;
            }
            if (CurrentMap(state) is not { } here || state.Skills.Length == 0 || state.Packs.Length == 0)
            {
                ResetObservations();
                return null;
            }
            next ??= Decide(now, state, here, observation);
            if (next == null) return null;
            var target = next.Command.Target!;
            var dragging = next.Command.Kind == "drag";
            var available = next.Command.Kind == "key" ? state.DirectionKeys :
                dragging ? RoutineMachine.CanDrag(target, observation) : RoutineMachine.CanClick(target, observation);
            Status = new($"map:{(index < order.Length ? Pack.PackId : state.PackId)}:{destination}", "running",
                dragging && !available ? "等待可用拖动起点 · " + next.Description : next.Description);
            if (!Stable($"{state.PackId}:{state.MapId}:{destination}:{target}:{next.Command.Key}:{Math.Sign(next.Command.DragX)}:{Math.Sign(next.Command.DragY)}",
                available)) return null;
            pending = next;
            scrolls = dragging ? scrolls + 1 : 0;
            since = now;
            inFlight = true;
            ResetObservations();
            Status = Status with { Phase = "confirming" };
            return next.Command;
        }

        private Step? Decide(long now, MapResourceState state, MapResourceRow here, Observation obs)
        {
            if (obs.Ui.ContainsKey("reward.close"))
                return Click("reward.close", "关闭收取结果", (_, o) => RoutineMachine.Absent("reward.close", o));

            if (here.IsHuntingGround)
                return Click("map.hunt.exit:" + here.MapId, "离开狩猎图 · " + here.Name,
                    (s, _) => s.PackId == state.PackId && s.MapId != here.MapId && s.FieldVisible &&
                        s.TravelPageId == 0 && CurrentMap(s) != null,
                    s =>
                    {
                        // 离开后回到同一路线的起点时，避免再次走进狩猎图。
                        if (leg != null) RejectLeg();
                        else if (interruptedWalks.Contains((s.MapId, destination)))
                            SkipDestination($"{Pack.Name} · {s.Maps.FirstOrDefault(m => m.MapId == destination)?.Name}");
                        destination = 0;
                        approached = false;
                        retriedPickMap = 0;
                    }, timeout: 90000);

            var planner = new MapResourcePlanner(state, continueOverwhelmAfterAbsorb);
            while (index < order.Length)
            {
                // 正在处理的章节先清理所在地图，准备切章时再看周汇总。
                if (needSummary && state.PackId != Pack.PackId)
                {
                    if (state.SummaryReady || !order.Any(planner.MayCollect)) needSummary = false;
                    else if (state.PackTab < 0) return OpenPacks();
                    else if (state.PackTab != 1 && obs.Ui.ContainsKey("map.tab:1"))
                        return Tab(obs, 1, "读取每周奖励汇总");
                    else if (state.PackTab == 1) { ResetObservations(); return null; }
                    else needSummary = false;
                }
                var pack = state.Packs.FirstOrDefault(p => p.PackId == Pack.PackId);
                if (pack != null && (pack.PackId == state.PackId || planner.MayCollect(pack)))
                {
                    if (state.PackId != pack.PackId) return Enter(state, obs);
                    if (state.PackTab >= 0) return ClosePacks();
                    if (destination > 0 && destination != state.MapId) return Travel(now, state, obs);
                    if (state.Navigating && route is Route.Walk or Route.Gate && destination == state.MapId &&
                        state.FieldVisible && state.TravelPageId == 0 && RoutineMachine.CanClick(StopTarget(destination), obs))
                        return Click(StopTarget(destination), "已进入目标地图，停止寻路", ArrivedAndIdle);
                    if (state.Navigating || !state.FieldVisible && !state.SkillsOpen) { ResetObservations(); return null; }
                    if (leg is { } done)
                    {
                        if (done.To == state.MapId) traversed.Add(done);
                        else RejectLeg();
                        leg = null;
                        destination = 0;
                    }
                    if (checkedMap != here.MapId)
                    {
                        // 章节记录先于场景对象就绪。奖励怪数量未知时不等，也不影响优先制伏。
                        bool waitOverwhelm = here.Overwhelm != 0 && state.ActiveOverwhelm == 0 && Select(state, Overwhelm) != null;
                        bool waitSummon = here.Summon > 0 && state.ActiveSummon == 0 &&
                            Select(state, Summon) != null && planner.NextSkill(here) == null;
                        if ((waitOverwhelm || waitSummon) && now - since < Math.Min(1000, settings.ConfirmationTimeoutMs / 2))
                        {
                            Status = new("map", "running", $"等待{(waitOverwhelm ? "制伏" : "召集")}目标出现 · {here.Name}");
                            ResetObservations();
                            return null;
                        }
                        checkedMap = here.MapId;
                    }
                    var goals = state.Maps.Where(m => m.MapId != here.MapId && !visited.Contains(m.MapId) && planner.NextSkill(m) != null).ToArray();
                    if (!visited.Contains(here.MapId) && planner.NextSkill(here) is { } skill)
                    {
                        destination = here.MapId;
                        if (skill.Kind == Absorb && state.ActiveBoxes < here.Normal + here.Hidden)
                        {
                            Status = new("map", "running", $"等待探查显形 · {here.Name} · {state.ActiveBoxes}/{here.Normal + here.Hidden}");
                            ResetObservations();
                            return null;
                        }
                        return UseSkill(state, obs, here, skill);
                    }
                    if (state.SkillsOpen) return CloseSkills();
                    // 切图后场景对象可能分帧激活，连续看到空地图才转往下一张。
                    if (!visited.Contains(state.MapId) && !Stable($"empty:{state.PackId}:{state.MapId}", true)) return null;
                    visited.Add(state.MapId);
                    if (goals.Length > 0)
                    {
                        approached = false;
                        retriedPickMap = 0;
                        progressSince = 0;
                        if (state.RoutesReady == false)
                        {
                            Fail($"未完整读取{Pack.Name}的出口表，请检查探针和游戏数据");
                            return null;
                        }
                        if (state.RoutesReady == null)
                        {
                            // 兼容未提供章节连接数据的旧探针。
                            destination = goals[0].MapId;
                            route = Route.Station;
                            return Travel(now, state, obs);
                        }
                        var path = MapRoutePlanner.Plan(state, goals, new HashSet<MapLeg>(blocked.Concat(traversed)), settings.HoldMs);
                        if (path.Length > 0)
                        {
                            leg = path[0];
                            destination = path[0].To;
                            route = path[0].Station ? Route.Station :
                                here.Gates.Any(g => g.Id == path[0].GateId && g.AutoMove) ? Route.Gate : Route.Direction;
                            return Travel(now, state, obs);
                        }
                        if (!Stable($"unreachable:{state.PackId}:{state.MapId}", true)) return null;
                        skipped += goals.Length;
                        lastSkip = $"{Pack.Name} · {goals[^1].Name}（没有可用路线）";
                    }
                }
                visited.Clear();
                interruptedWalks.Clear();
                blocked.Clear();
                traversed.Clear();
                leg = null;
                checkedMap = 0;
                destination = 0;
                index++;
            }
            if (state.PackTab >= 0) return ClosePacks();
            var extra = skipped > 0 ? $"，{skipped} 张地图未到达，最近一次为{lastSkip}" : "";
            var reason = planner.StopAfterChapter ? "今日吸取次数已耗尽，不再切章" : "当前无更多可执行目标";
            Status = new("map", "completed", $"本轮已结算 {collected} 次，{reason}{extra}");
            return null;
        }

        private Step? Enter(MapResourceState state, Observation obs)
        {
            int expected = Pack.PackId;
            string? Dock(Observation o) => o.Ui.Keys.FirstOrDefault(id => id.StartsWith($"map.dock:{expected}:", StringComparison.Ordinal));
            var dock = Dock(obs);
            bool EnteredOrNextReward(MapResourceState s, Observation o) =>
                s.PackId == expected && s.FieldVisible && s.PackTab < 0 && s.Maps.Length > 0 ||
                Dock(o) is { } next && next != dock;
            if (dock != null)
                return Click(dock, "领取章节插入奖励", EnteredOrNextReward, timeout: 90000);
            if (state.PackTab < 0) return OpenPacks();
            if (!state.ListedPacks.Contains(Pack.PackId) && state.PackTab != Pack.Tab)
                return Tab(obs, Pack.Tab, $"选择章节分类 · {Pack.Name}");
            var key = "map.pack:" + Pack.PackId;
            if (!RoutineMachine.CanClick(key, obs))
                return Scroll(obs, state.ListedPacks, expected, "map.packs.list", "map.pack:", state.PacksHorizontal, $"定位章节 · {Pack.Name}");
            return Click(key, $"进入章节 · {Pack.Name}", EnteredOrNextReward, timeout: 90000);
        }

        private static Step OpenPacks() => Click("map.packs", "打开章节列表", (s, _) => s.PackTab >= 0);
        private static Step ClosePacks() => Click("map.packs.close", "返回地图场景", (s, _) => s.PackTab < 0 && s.FieldVisible);
        private static Step CloseSkills() => Click("map.skills.close", "关闭天赋列表", (s, _) => !s.SkillsOpen);
        private Step? Tab(Observation obs, int tab, string message) =>
            !RoutineMachine.CanClick("map.tab:" + tab, obs) && obs.Ui.ContainsKey("map.packs.tabs")
                ? Scroll(obs, [0, 1, 2, 3, 4, 5, 6, 7], tab, "map.packs.tabs", "map.tab:", true, message)
                : Click("map.tab:" + tab, message, (s, _) => s.PackTab == tab && (tab != 1 || s.SummaryReady));

        private Step? UseSkill(MapResourceState state, Observation obs, MapResourceRow row, MapTalent skill)
        {
            var message = $"{Pack.Name} · {row.Name} · {Label(skill.Kind)}";
            var key = "map.skill:" + skill.CharacterId;
            if (!state.SkillsOpen)
                return Click("map.skills", "打开天赋列表 · " + message, (s, _) => s.SkillsOpen);
            if (!RoutineMachine.CanClick(key, obs))
                return Scroll(obs, state.ListedCharacters, skill.CharacterId, "map.skills.list", "map.skill:", state.SkillsHorizontal, message);

            // 技能使用会消耗次数。等新观测同时证明已扣次数、对应资源减少，不因控件消失重发。
            return Click(key, message, (s, _) =>
            {
                if (s.PackId != state.PackId || s.MapId != row.MapId ||
                    s.Maps.FirstOrDefault(m => m.MapId == row.MapId) is not { } current) return false;
                if (skill.Kind == Research) return s.ResearchActive;
                if (!s.Skills.Any(t => t.Kind == skill.Kind && t.GroupId == skill.GroupId && t.Used > skill.Used)) return false;
                return skill.Kind switch
                {
                    Absorb => current.Normal + current.Hidden < row.Normal + row.Hidden,
                    Summon => s.ActiveSummon < state.ActiveSummon,
                    Overwhelm => s.ActiveOverwhelm < state.ActiveOverwhelm,
                    _ => false
                };
            }, _ =>
            {
                if (skill.Kind != Research)
                {
                    collected++;
                    traversed.Clear();
                }
            }, timeout: 30000);
        }

        private Step? Travel(long now, MapResourceState state, Observation obs)
        {
            var target = state.Maps.FirstOrDefault(m => m.MapId == destination);
            if (target == null) { Fail("目标地图已变化"); return null; }
            string name = $"{Pack.Name} · {target.Name}";
            if (state.Navigating) { ResetObservations(); return null; }
            if (state.PortalMode || obs.VisibleUi.Contains("WayPointMakePopupUI")) { ResetObservations(); return null; }
            if (obs.VisibleUi.Contains("AutoMoveConfirmPopupUI")) return Walk(state, obs, name, true);
            bool stationAvailable = state.PortalAffordable && state.WaypointCost is >= 0 && target.HasWaypoint &&
                state.Maps.Any(row => row.MapId == state.MapId && row.HasWaypoint);
            if (leg is { } active && (active.From != state.MapId || active.Station && !stationAvailable ||
                !active.Station && CurrentMap(state)?.Gates.Any(g => g.Id == active.GateId && g.To == active.To) != true))
            {
                if (state.TravelPageId > 0)
                    return Click("map.close", "路线条件变化，重新规划", (s, _) => s.TravelPageId == 0, _ => RejectLeg());
                RejectLeg();
                return null;
            }
            if (state.TravelPageId > 0)
            {
                if (route == Route.Direction)
                    return Click("map.close", "关闭地图，改用场景移动", (s, _) => s.TravelPageId == 0);
                if (state.WaypointMode && (route != Route.Station || !stationAvailable))
                    return LeaveMap(Route.Station, name);
                if (route == Route.Station && !stationAvailable) route = Route.Walk;
                int page = route == Route.Gate || route == Route.Station && !state.WaypointMode ? state.MapId : destination;
                int from = Array.IndexOf(state.TravelMapIds, state.TravelPageId);
                int to = Array.IndexOf(state.TravelMapIds, page);
                if (to < 0 || from < 0) return LeaveMap(route, name);
                if (from != to)
                {
                    string turn = from < to ? "map.next" : "map.prev";
                    if (!RoutineMachine.CanClick(turn, obs)) return LeaveMap(route, name);
                    return Click(turn, "定位地图 · " + name, (s, _) => s.TravelPageId > 0 && s.TravelPageId != state.TravelPageId);
                }
                if (state.WaypointMode)
                {
                    var key = "map.waypoint:" + destination;
                    if (!RoutineMachine.CanClick(key, obs)) return LeaveMap(Route.Station, name);
                    return Click(key, $"固定传送阵前往 {name} · {state.WaypointCost} 金币", ArrivedAndIdle, timeout: 90000);
                }
                return Walk(state, obs, name, false);
            }
            if (state.SkillsOpen) return CloseSkills();
            if (route == Route.Station && stationAvailable)
            {
                var open = "map.waypoint.open:" + state.MapId;
                if (RoutineMachine.CanClick(open, obs))
                    return Click(open, "打开固定传送阵", (s, _) => s.WaypointMode && s.TravelPageId > 0,
                        fallback: () => Fallback(Route.Station, name));
                if (!approached) return OpenMap("寻找当前地图的固定传送阵");
                if (leg != null) { RejectLeg(); return null; }
            }
            if (route == Route.Gate) return OpenMap("定位本图出口 · " + name);
            if (route == Route.Direction && leg is { } walk)
            {
                if (!state.FieldVisible) { ResetObservations(); return null; }
                var here = CurrentMap(state)!;
                var path = here.Gates.First(g => g.Id == walk.GateId && g.To == destination).Path;
                if (state.DirectionKeys && path != null && path.Direction() is { Length: > 0 } key)
                {
                    if (progressSince == 0 || path.Length < remaining - 0.05f)
                    {
                        progressSince = now;
                        remaining = path.Length;
                    }
                    if (now - progressSince < PickResponseTimeoutMs)
                    {
                        double distance = double.Hypot(path.DeltaX, path.DeltaZ);
                        int hold = here.MoveSpeed > 0 ? (int)Math.Clamp(1000 * distance / here.MoveSpeed, 60, 500) :
                            Math.Min(settings.HoldMs, 500);
                        var command = new InputCommand { Kind = "key", Key = key, HoldMs = hold,
                            Target = $"map.step:{state.PackId}:{walk.From}:{walk.GateId}:{walk.To}" };
                        return new(command, $"走向出口 · {name} · 剩余 {path.Length:0.0}",
                            (s, _) => s.PackId == Pack.PackId && s.FieldVisible && CurrentMap(s) != null, Timeout: 90000);
                    }
                }
                // 无方向输入、没有完整路径或走不动时，再尝试相邻目标的原生寻路。
            }
            route = Route.Walk;
            return OpenMap("打开地图寻路 · " + name);
        }

        private static Step OpenMap(string message) => Click("map.open", message,
            (s, _) => s.TravelPageId > 0 && !s.PortalMode && !s.WaypointMode);

        private Step Walk(MapResourceState state, Observation obs, string name, bool confirm)
        {
            // 去本图传送阵需要走到交互范围。跨图只需进入目标场景，不能在途经地图提前取消。
            bool approach = route == Route.Station;
            int goal = approach ? state.MapId : destination;
            var pick = route == Route.Gate ? GateTarget(".pick") : "map.move.pick:" + goal;
            var key = route == Route.Gate
                ? confirm ? GateTarget(".confirm") : obs.Ui.ContainsKey(pick) ? pick : GateTarget("")
                : confirm ? "map.move.confirm:" + goal : obs.Ui.ContainsKey(pick) ? pick : "map.move:" + goal;
            if (confirm && leg != null && !obs.Ui.ContainsKey(key))
                return Click("map.move.cancel", "寻路确认目标变化，取消移动",
                    (_, o) => !o.VisibleUi.Contains("AutoMoveConfirmPopupUI"), _ => Fallback(route, name));
            if (!confirm && !RoutineMachine.CanClick(key, obs)) return LeaveMap(route, name);
            bool Reached(MapResourceState s, Observation o)
            {
                if (s.PackId != Pack.PackId || !s.FieldVisible || s.TravelPageId != 0 ||
                    CurrentMap(s) is not { } map || o.VisibleUi.Contains("AutoMoveConfirmPopupUI")) return false;
                return map.IsHuntingGround || s.MapId == goal &&
                    (!s.Navigating || !approach && RoutineMachine.CanClick(StopTarget(destination), o));
            }
            return Click(key, approach ? "寻路至本图传送阵" : "自动寻路至 " + name,
                (s, o) => Reached(s, o) || !confirm && (o.VisibleUi.Contains("AutoMoveConfirmPopupUI") ||
                    key != pick && o.Ui.ContainsKey(pick)),
                s =>
                {
                    if (approach) approached = true;
                    else if (CurrentMap(s)?.IsHuntingGround == true) interruptedWalks.Add((state.MapId, goal));
                }, timeout: 180000);
        }

        private bool ArrivedAndIdle(MapResourceState state, Observation obs) =>
            state.PackId == Pack.PackId && state.MapId == destination && state.FieldVisible && !state.Navigating &&
            state.Maps.Any(row => row.MapId == destination) && state.TravelPageId == 0 &&
            !obs.VisibleUi.Contains("WayPointMakePopupUI") && !obs.VisibleUi.Contains("AutoMoveConfirmPopupUI");

        private Step LeaveMap(Route failed, string name) =>
            Click("map.close", failed switch
                {
                    Route.Gate => "本图出口无可用图标，改用场景移动",
                    _ when leg != null => "当前路线不可用，重新规划 · " + name,
                    Route.Station => "固定传送阵不可用，改用普通寻路",
                    _ => "跳过无法寻路的地图 · " + name
                },
                (s, _) => s.TravelPageId == 0, _ => Fallback(failed, name));

        private void Fallback(Route failed, string name)
        {
            if (failed == Route.Gate) route = Route.Direction;
            else if (leg != null) RejectLeg();
            else if (failed == Route.Station) route = Route.Walk;
            else SkipDestination(name);
        }

        private void RejectLeg()
        {
            if (leg is { } failed) blocked.Add(failed);
            traversed.Clear();
            leg = null;
            destination = 0;
            ResetObservations();
        }

        private void SkipDestination(string name)
        {
            visited.Add(destination);
            destination = 0;
            skipped++;
            lastSkip = name;
        }

        private Step? Scroll(Observation obs, int[] order, int id, string list, string prefix, bool horizontal, string message)
        {
            Status = new("map", "running", "等待列表目标可用 · " + message);
            int index = Array.IndexOf(order, id);
            string Key(Observation o, int value) => prefix == "map.skill:" && !o.Ui.ContainsKey(prefix + value)
                ? "map.slot:" + value : prefix + value;
            var points = order.Select((value, i) => (Index: i, Key: Key(obs, value))).Where(p => obs.Ui.ContainsKey(p.Key)).ToArray();
            if (index < 0 || points.Length == 0 || !obs.Ui.TryGetValue(list, out var viewport))
            {
                ResetObservations();
                return null;
            }
            if (scrolls > order.Length + 2) { Fail("滚动后仍无法定位 · " + message); return null; }
            var nearest = points.MinBy(p => Math.Abs(p.Index - index));
            var point = obs.Ui[nearest.Key];
            float Axis(UiTarget t) => horizontal ? t.X : t.Y;
            // 按实际布局判断顺序方向，列表项被裁剪时仍能从绑定的索引确定滚动方向。
            int direction = Axis(obs.Ui[points[^1].Key]) < Axis(obs.Ui[points[0].Key]) ? -1 : 1;
            float size = horizontal ? obs.Width : obs.Height;
            float limit = size / 5f;
            float distance = nearest.Index == index ? Math.Clamp(Axis(viewport) - Axis(point), -limit, limit) :
                Math.Sign(nearest.Index - index) * direction * limit;
            if (size < 120) { ResetObservations(); return null; }
            distance = Math.Clamp(distance, -Axis(viewport), size - 1 - Axis(viewport));
            if (Math.Abs(distance) < 40) { ResetObservations(); return null; }
            var command = new InputCommand { Kind = "drag", Target = list, DragX = horizontal ? distance : 0, DragY = horizontal ? 0 : distance };
            bool Moved(MapResourceState state, Observation current)
            {
                if (state.PackTab != obs.MapResource!.PackTab) return false;
                if (RoutineMachine.CanClick(prefix + id, current)) return true;
                if (!current.Ui.TryGetValue(list, out var area)) return false;
                // 比较同一项相对视口的位移。列表清空、整体平移或单个池化条目消失都不能确认拖动。
                foreach (var item in points)
                {
                    if (!current.Ui.TryGetValue(item.Key, out var moved)) continue;
                    var delta = (Axis(moved) - Axis(area)) - (Axis(obs.Ui[item.Key]) - Axis(viewport));
                    if (Math.Sign(distance) * delta > 1) return true;
                }
                // 短列表窗口可能整页换掉，必须出现沿目标方向的新索引。
                int step = Math.Sign(index - nearest.Index);
                return step != 0 && order.Where((value, i) => step < 0 ? i < points[0].Index : i > points[^1].Index)
                    .Any(value => current.Ui.ContainsKey(Key(current, value)));
            }
            return new(command, "滚动定位 · " + message, Moved);
        }

        private static Step Click(string key, string message, Func<MapResourceState, Observation, bool> confirm,
            Action<MapResourceState>? done = null, Action? fallback = null, long timeout = 0) =>
            new(new() { Kind = "click", Target = key }, message, confirm, done, fallback, timeout);

        private void ClearStep(long now)
        {
            pending = null; since = now; ResetObservations();
        }

        private bool Stable(string key, bool ready)
        {
            if (!ready || stableKey != key) { stableKey = key; frames = 0; }
            return ready && ++frames >= settings.StableFrames;
        }

        public void ActionCompleted(long afterSequence, bool interrupted)
        {
            inFlight = false;
            lastSequence = Math.Max(lastSequence, afterSequence);
            ResetObservations();
            if (interrupted)
            {
                // 拖动不消耗次数，下一帧按最新位置重新规划。付费或消耗天赋的点击仍须确认结果。
                if (pending?.Command.Kind == "drag") pending = null;
                Status = Status with { Message = Status.Message + "，输入被打断，核对结果" };
            }
        }

        public void ResetObservations() { stableKey = ""; frames = 0; }
        public void Fail(string message) => Status = new("map", "faulted", message);
        public void Stop() => Status = new("map", "stopped", "已停止");
    }
}
