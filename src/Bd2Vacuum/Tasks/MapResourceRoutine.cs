using static Bd2Vacuum.MapResourcePlanner;

namespace Bd2Vacuum;

public sealed class MapResourceRoutine(MapResourceSettings options) : IRoutine
{
    internal BackgroundWork<MapLeg[]>? Search { get; init; }
    public string Name => "收取地图资源";

    private static MapResourceRow? CurrentMap(MapResourceState state) =>
        state.Maps.FirstOrDefault(m => m.MapId == state.MapId);

    public string? CheckStart(GameFrame observation)
    {
        if (observation.MapResource is not { } state || CurrentMap(state) is not { } here)
            return "请进入章节地图";
        var target = here.IsHuntingGround ? "map.hunt.exit:" + here.MapId : "map.skills";
        if (observation.Loading || observation.Blocked || state.Busy || state.Expelling || state.Navigating ||
            observation.Battle?.Playing == true || !state.FieldVisible || state.SkillsOpen || state.PackTab >= 0 ||
            state.TravelPageId > 0 || !RoutineMachine.CanClick(target, observation))
            return "请结束交互或寻路，返回可自由移动的地图";
        if (state.Packs.All(pack => options.DisabledPacks.Contains(pack.PackId))) return "没有已开放且启用的章节";
        if (!state.Skills.Any(s => s.Kind != Stealth)) return "未读取到采集天赋";
        return null;
    }

    public IRoutineSession CreateSession(GameFrame initial, ExecutionSettings settings)
    {
        options.Validate();
        settings.Validate();
        if (CheckStart(initial) is { } error) throw new InvalidOperationException(error);
        var state = initial.MapResource!;
        var order = options.Ordered(state.Packs).Where(p => !options.DisabledPacks.Contains(p.PackId)).ToArray();
        return new Session(settings with { }, order, state, options.ContinueOverwhelmAfterAbsorb, Search);
    }

    private sealed class Session(ExecutionSettings settings, MapResourcePack[] order, MapResourceState initial,
        bool continueOverwhelmAfterAbsorb, BackgroundWork<MapLeg[]>? search) : IRoutineSession
    {
        private sealed record Step(GameAction Command, string Description, Func<MapResourceState, GameFrame, bool> Confirm,
            Action<MapResourceState>? Done = null, Action? Fallback = null, long Timeout = 0);

        private readonly HashSet<int> visited = [];
        private bool needSummary = !initial.SummaryReady && order.Any(pack => pack.PackId != initial.PackId);
        private const int PickResponseTimeoutMs = 5000;
        private int index, destination, collected, skipped, retriedPickMap, checkedMap;
        private enum Route { Station, Walk, Gate, Direction }
        private readonly HashSet<MapLeg> blocked = [], traversed = [];
        private readonly HashSet<MapLeg> expelled = [];
        private bool recovering, repeated;
        private long waitingSince, nextGuardCheck;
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

        public GameAction? Advance(long now, GameFrame observation)
        {
            if (inFlight || Finished || observation.Sequence <= lastSequence) return null;
            lastSequence = observation.Sequence;
            if (since == 0) since = now;
            var state = observation.MapResource;
            if (observation.Battle?.Playing == true) { Fail("途中进入战斗，已停止收取"); return null; }
            var ready = !observation.Loading && !observation.Blocked && state != null && !state.Busy && !state.Expelling;
            // 遣返动画会隐藏场景并打断导航，须在检查遮罩和动作确认之前记录。消耗类点击仍等原结果。
            if (state?.Expelling == true && !recovering && leg is { } hit && state.MapId == hit.From &&
                state.PackId == Pack.PackId && pending?.Command.Target?.StartsWith("map.skill:", StringComparison.Ordinal) != true &&
                pending?.Command.Target?.StartsWith("map.waypoint:", StringComparison.Ordinal) != true)
            {
                repeated = !expelled.Add(hit);
                recovering = true;
                ClearStep(now);
                Status = new("map", "running", "守卫驱逐，等待返回场景");
            }
            var timeout = recovering ? 30000 : pending is { Timeout: > 0 } step ? step.Timeout :
                waitingSince > 0 && pending == null ? 15000 : settings.ConfirmationTimeoutMs;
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
            if (recovering && pending == null && !state.Navigating)
            {
                if (!Stable("returned", state.FieldVisible && state.TravelPageId == 0 && CurrentMap(state) != null)) return null;
                if (repeated) RejectLeg();
                else { leg = null; destination = 0; }
                recovering = false;
                ClearStep(now);
                return null;
            }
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
            Step? next = StopForGuard(now, state, observation);
            if (next == null && recovering && pending == null) return null;
            if (next == null && now - since >= PickResponseTimeoutMs && state.TravelPageId > 0 &&
                pending?.Command.Target is { } pickTarget &&
                (pickTarget == "map.move.pick:" + state.TravelPageId ||
                    route == Route.Gate && leg != null && pickTarget == GateTarget(".pick")) &&
                !state.Navigating && !observation.VisibleUi.Contains("AutoMoveConfirmPopupUI") &&
                RoutineMachine.CanClick(pickTarget, observation))
            {
                var page = state.TravelPageId;
                next = retriedPickMap == page
                    ? LeaveMap(route, $"{Pack.Label} · {state.Maps.FirstOrDefault(m => m.MapId == destination)?.Name}")
                    : Click("map.close", "寻路列表未响应，退出地图后重试",
                        (s, _) => s.TravelPageId == 0 && s.FieldVisible,
                        _ => { retriedPickMap = page; approached = false; });
            }
            else if (next == null && route == Route.Gate && leg != null && pending?.Command.Target is { } gateTarget &&
                gateTarget.StartsWith("map.gate", StringComparison.Ordinal) &&
                now - since >= PickResponseTimeoutMs && state.MapId == leg.Value.From &&
                !state.Navigating && !observation.VisibleUi.Contains("AutoMoveConfirmPopupUI") &&
                (state.TravelPageId > 0 || state.FieldVisible))
            {
                // 可能点了图标仍停在原页，也可能原生导航结束时尚未触碰出口。
                if (state.TravelPageId > 0) next = LeaveMap(route, Pack.Label);
                else
                {
                    route = Route.Direction;
                    ClearStep(now);
                    return null;
                }
            }
            else if (next == null && pending != null)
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

        private Step? Decide(long now, MapResourceState state, MapResourceRow here, GameFrame obs)
        {
            if (obs.Has("reward.close"))
                return Click("reward.close", "关闭收取结果", (_, o) => RoutineMachine.Absent("reward.close", o));

            if (here.IsHuntingGround)
                return Click("map.hunt.exit:" + here.MapId, "离开狩猎图 · " + here.Name,
                    (s, _) => s.PackId == state.PackId && s.MapId != here.MapId && s.FieldVisible &&
                        s.TravelPageId == 0 && CurrentMap(s) != null,
                    _ =>
                    {
                        if (leg != null) RejectLeg();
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
                    else if (state.PackTab != 1 && obs.Has("map.tab:1"))
                        return Tab(obs, 1, "读取每周奖励汇总");
                    else if (state.PackTab == 1) { ResetObservations(); return null; }
                    else needSummary = false;
                }
                var pack = state.Packs.FirstOrDefault(p => p.PackId == Pack.PackId);
                if (pack != null && (pack.PackId == state.PackId || planner.MayCollect(pack)))
                {
                    if (state.PackId != pack.PackId) return Enter(state, obs);
                    if (state.PackTab >= 0) return ClosePacks();
                    if (leg != null && destination != state.MapId) return Travel(now, state, obs);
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
                        waitingSince = 0;
                        if (!state.RoutesReady)
                        {
                            Fail($"未完整读取{Pack.Label}的出口表，请检查插件和游戏数据");
                            return null;
                        }
                        obs.EnsureRoutes();
                        var excluded = new HashSet<MapLeg>(blocked.Concat(traversed));
                        var hold = settings.HoldMs;
                        MapLeg[] Plan(CancellationToken token) => MapRoutePlanner.Plan(state, goals, excluded, hold, token);
                        var path = search == null ? Plan(default) : search.Get(RouteKey(state, goals, excluded), Plan);
                        if (path == null)
                        {
                            Status = new("map", "running", $"规划路线 · {here.Name}");
                            return null;
                        }
                        if (path.Length > 0)
                        {
                            search?.Dispose();
                            leg = path[0];
                            destination = path[0].To;
                            route = path[0].Station ? Route.Station :
                                here.Gates.Any(g => g.Id == path[0].GateId && g.AutoMove) ? Route.Gate : Route.Direction;
                            return Travel(now, state, obs);
                        }
                        if (!Stable($"unreachable:{state.PackId}:{state.MapId}", true)) return null;
                        skipped += goals.Length;
                        lastSkip = $"{Pack.Label} · {goals[^1].Name}（没有可用路线）";
                    }
                }
                visited.Clear();
                blocked.Clear();
                traversed.Clear();
                expelled.Clear();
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

        private static string RouteKey(MapResourceState state, MapResourceRow[] goals, HashSet<MapLeg> excluded)
        {
            // 搜索只使用本次读取的普通 C# 数据。落点和可用资源变化时不得复用原路线。
            var key = new System.Text.StringBuilder();
            key.Append($"{state.PackId}:{state.MapId}:{state.PortalAffordable}:{state.WaypointCost}:{state.WaypointUses}:{state.Catalyst}");
            foreach (var row in goals) key.Append($"|{row.MapId}:{row.Normal}:{row.Hidden}:{row.Overwhelm}:{row.Summon}");
            foreach (var skill in state.Skills)
                key.Append($"/{skill.Kind}:{skill.GroupId}:{skill.Limit}:{skill.Used}:{skill.Available}:{skill.Cost}");
            foreach (var row in state.Maps)
            {
                key.Append($"#{row.MapId}:{row.HasWaypoint}:{row.IsHuntingGround}:{row.WaypointPath?.GuardAt != null}:{row.WaypointPath?.Detour != null}");
                foreach (var gate in row.Gates) key.Append($">{gate.Id}:{gate.To}:{gate.Path?.GuardAt != null}:{gate.Path?.Detour != null}");
            }
            foreach (var step in excluded) key.Append($"!{step.From}:{step.To}:{step.GateId}");
            return key.ToString();
        }

        private Step? Enter(MapResourceState state, GameFrame obs)
        {
            int expected = Pack.PackId;
            string? Dock(GameFrame o) => o.ListControls().Keys.FirstOrDefault(id => id.StartsWith($"map.dock:{expected}:", StringComparison.Ordinal));
            var dock = Dock(obs);
            bool EnteredOrNextReward(MapResourceState s, GameFrame o) =>
                s.PackId == expected && s.FieldVisible && s.PackTab < 0 && s.Maps.Length > 0 ||
                Dock(o) is { } next && next != dock;
            if (dock != null)
                return Click(dock, "领取章节插入奖励", EnteredOrNextReward, timeout: 90000);
            if (state.PackTab < 0) return OpenPacks();
            if (!state.ListedPacks.Contains(Pack.PackId) && state.PackTab != Pack.Tab)
                return Tab(obs, Pack.Tab, $"选择章节分类 · {Pack.Label}");
            var key = "map.pack:" + Pack.PackId;
            if (!RoutineMachine.CanClick(key, obs))
                return Scroll(obs, state.ListedPacks, expected, "map.packs.list", "map.pack:", state.PacksHorizontal, $"定位章节 · {Pack.Label}");
            return Click(key, $"进入章节 · {Pack.Label}", EnteredOrNextReward, timeout: 90000);
        }

        private static Step OpenPacks() => Click("map.packs", "打开章节列表", (s, _) => s.PackTab >= 0);
        private static Step ClosePacks() => Click("map.packs.close", "返回地图场景", (s, _) => s.PackTab < 0 && s.FieldVisible);
        private static Step CloseSkills() => Click("map.skills.close", "关闭天赋列表", (s, _) => !s.SkillsOpen);
        private Step? Tab(GameFrame obs, int tab, string message) =>
            !RoutineMachine.CanClick("map.tab:" + tab, obs) && obs.Has("map.packs.tabs")
                ? Scroll(obs, [0, 1, 2, 3, 4, 5, 6, 7], tab, "map.packs.tabs", "map.tab:", true, message)
                : Click("map.tab:" + tab, message, (s, _) => s.PackTab == tab && (tab != 1 || s.SummaryReady));

        private Step? UseSkill(MapResourceState state, GameFrame obs, MapResourceRow row, MapTalent skill)
        {
            var message = $"{Pack.Label} · {row.Name} · {Label(skill.Kind)}";
            var key = "map.skill:" + skill.CharacterId;
            if (!state.SkillsOpen)
                return Click("map.skills", "打开天赋列表 · " + message, (s, _) => s.SkillsOpen);
            if (!RoutineMachine.CanClick(key, obs))
                return Scroll(obs, state.ListedCharacters, skill.CharacterId, "map.skills.list", "map.skill:", state.SkillsHorizontal, message);

            // 持续天赋核对效果，收取天赋核对次数和目标变化，均不因控件消失重发。
            return Click(key, message, (s, _) =>
            {
                if (s.PackId != state.PackId || s.MapId != row.MapId ||
                    s.Maps.FirstOrDefault(m => m.MapId == row.MapId) is not { } current) return false;
                if (skill.Kind == Research) return s.ResearchActive;
                if (skill.Kind == Stealth) return s.StealthMs > 0;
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
                if (skill.Kind == Stealth) progressSince = waitingSince = 0;
                else if (skill.Kind != Research)
                {
                    collected++;
                    traversed.Clear();
                }
            }, timeout: 30000);
        }

        private static MapWalk? PathTo(MapResourceRow here, MapLeg walk) => walk.Station ? here.WaypointPath :
            here.Gates.FirstOrDefault(g => g.Id == walk.GateId && g.To == walk.To)?.Path;

        private Step? StopForGuard(long now, MapResourceState state, GameFrame obs)
        {
            if (!state.Navigating || !state.FieldVisible || state.TravelPageId != 0 || leg is not { } walk ||
                state.MapId != walk.From || state.PackId != Pack.PackId || pending?.Command.Target is { } key &&
                key.Contains(".stop:", StringComparison.Ordinal)) return null;
            if (!recovering)
            {
                if (!state.HasGuards || pending == null || now < nextGuardCheck || CurrentMap(state) is not { } here) return null;
                obs.EnsureRoutes();
                var path = PathTo(here, walk);
                if (path?.GuardAt is not { } distance || distance > Math.Max(1, here.MoveSpeed * 1.2) ||
                    state.StealthMs > 0 && (distance <= 0.5 || state.StealthMs * here.MoveSpeed >= 1000 * path.GuardEnd))
                {
                    nextGuardCheck = now + 100;
                    return null;
                }
            }
            var stop = StopTarget(route == Route.Walk ? destination : state.MapId);
            return !RoutineMachine.CanClick(stop, obs) ? null :
                Click(stop, "守卫附近停止寻路", (s, _) => !s.Navigating,
                    _ => { if (!walk.Station && state.DirectionKeys) route = Route.Direction; approached = false; });
        }

        private Step? Travel(long now, MapResourceState state, GameFrame obs)
        {
            var target = state.Maps.FirstOrDefault(m => m.MapId == destination);
            if (target == null) { Fail("目标地图已变化"); return null; }
            string name = $"{Pack.Label} · {target.Name}";
            if (state.Navigating) { ResetObservations(); return null; }
            if (state.PortalMode || obs.VisibleUi.Contains("WayPointMakePopupUI")) { ResetObservations(); return null; }
            if (obs.VisibleUi.Contains("AutoMoveConfirmPopupUI")) return Walk(state, obs, name, true);
            obs.EnsureRoutes();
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
            if (leg is not { } walk || CurrentMap(state) is not { } here) return null;
            if (route == Route.Station && stationAvailable && !state.SkillsOpen)
            {
                var open = "map.waypoint.open:" + state.MapId;
                if (RoutineMachine.CanClick(open, obs))
                    return Click(open, "打开固定传送阵", (s, _) => s.WaypointMode && s.TravelPageId > 0,
                        fallback: RejectLeg);
            }
            var path = PathTo(here, walk);
            bool detour = false;
            bool guarded = false;
            if (path != null && (path.GuardAt != null || path.GuardNear != null && expelled.Contains(walk)))
            {
                var skill = Select(state, Stealth);
                // 已经被驱逐过的路段，即使守卫此刻背对玩家，也在接近侦测半径时准备潜行。
                var danger = expelled.Contains(walk) && skill != null ? path.GuardNear ?? path.GuardAt : path.GuardAt;
                guarded = danger != null;
                if (guarded && state.StealthMs == 0 && state.DirectionKeys && path.Detour != null &&
                    (skill == null || !expelled.Contains(walk)))
                {
                    path = path.Detour;
                    detour = true;
                }
                else if (danger is { } distance && (!state.DirectionKeys || distance <= Math.Max(1, here.MoveSpeed)))
                {
                    bool fading = state.StealthMs > 0 && here.MoveSpeed > 0 && distance > 0.5 &&
                        state.StealthMs * here.MoveSpeed < 1000 * path.GuardEnd && state.StealthMs <= 2000;
                    if (state.StealthMs == 0 && skill != null)
                        return UseSkill(state, obs, here, skill);
                    if (state.StealthMs == 0 || fading)
                    {
                        if (state.SkillsOpen) return CloseSkills();
                        if (waitingSince == 0) since = waitingSince = now;
                        if (now - waitingSince >= 8000)
                        {
                            RejectLeg();
                            ClearStep(now);
                            return null;
                        }
                        Status = new("map", "running", fading ? $"等待潜行结束 · {name}" : $"等待守卫让路 · {name}");
                        ResetObservations();
                        return null;
                    }
                }
            }
            if (waitingSince > 0) progressSince = waitingSince = 0;
            if (state.SkillsOpen) return CloseSkills();
            if (guarded && state.DirectionKeys && !walk.Station) route = Route.Direction;
            if (route == Route.Station && (!guarded || !state.DirectionKeys))
            {
                if (!approached) return OpenMap("寻找当前地图的固定传送阵");
                RejectLeg();
                return null;
            }
            if (route == Route.Gate) return OpenMap("定位本图出口 · " + name);
            if (route == Route.Direction || walk.Station)
            {
                if (!state.FieldVisible) { ResetObservations(); return null; }
                if (state.DirectionKeys && path != null && path.Direction() is { Length: > 0 } key)
                {
                    if (progressSince == 0 || path.Length < remaining - 0.05f)
                    {
                        progressSince = now;
                        remaining = path.Length;
                    }
                    if (now - progressSince < PickResponseTimeoutMs)
                    {
                        double distance = MapWalk.Distance(path.DeltaX, path.DeltaZ);
                        int hold = here.MoveSpeed > 0 ? (int)Math.Clamp(1000 * distance / here.MoveSpeed, 60, 500) :
                            Math.Min(settings.HoldMs, 500);
                        var command = new GameAction { Kind = "key", Key = key, HoldMs = hold,
                            Target = $"map.step:{state.PackId}:{walk.From}:{walk.GateId}:{walk.To}" + (detour ? ":detour" : "") };
                        var action = detour ? "绕开守卫" : walk.Station ? "走向固定传送阵" : "走向出口";
                        return new(command, $"{action} · {name} · 剩余 {path.Length:0.0}",
                            (s, _) => s.PackId == Pack.PackId && s.FieldVisible && CurrentMap(s) != null, Timeout: 90000);
                    }
                }
                if (walk.Station || guarded && state.StealthMs == 0)
                {
                    RejectLeg();
                    return null;
                }
                // 无方向输入、没有完整路径或走不动时，再尝试相邻目标的原生寻路。
            }
            route = Route.Walk;
            return OpenMap("打开地图寻路 · " + name);
        }

        private static Step OpenMap(string message) => Click("map.open", message,
            (s, _) => s.TravelPageId > 0 && !s.PortalMode && !s.WaypointMode);

        private Step Walk(MapResourceState state, GameFrame obs, string name, bool confirm)
        {
            // 去本图传送阵需要走到交互范围。跨图只需进入目标场景，不能在途经地图提前取消。
            bool approach = route == Route.Station;
            int goal = approach ? state.MapId : destination;
            var pick = route == Route.Gate ? GateTarget(".pick") : "map.move.pick:" + goal;
            var key = route == Route.Gate
                ? confirm ? GateTarget(".confirm") : obs.Has(pick) ? pick : GateTarget("")
                : confirm ? "map.move.confirm:" + goal : obs.Has(pick) ? pick : "map.move:" + goal;
            if (confirm && !obs.Has(key))
                return Click("map.move.cancel", "寻路确认目标变化，取消移动",
                    (_, o) => !o.VisibleUi.Contains("AutoMoveConfirmPopupUI"), _ => Fallback(route));
            if (!confirm && !RoutineMachine.CanClick(key, obs)) return LeaveMap(route, name);
            bool Reached(MapResourceState s, GameFrame o)
            {
                if (s.PackId != Pack.PackId || !s.FieldVisible || s.TravelPageId != 0 ||
                    CurrentMap(s) is not { } map || o.VisibleUi.Contains("AutoMoveConfirmPopupUI")) return false;
                return map.IsHuntingGround || s.MapId == goal &&
                    (!s.Navigating || !approach && RoutineMachine.CanClick(StopTarget(destination), o));
            }
            return Click(key, approach ? "寻路至本图传送阵" : "自动寻路至 " + name,
                (s, o) => Reached(s, o) || !confirm && (o.VisibleUi.Contains("AutoMoveConfirmPopupUI") ||
                    key != pick && o.Has(pick)),
                _ => { if (approach) approached = true; }, timeout: 180000);
        }

        private bool ArrivedAndIdle(MapResourceState state, GameFrame obs) =>
            state.PackId == Pack.PackId && state.MapId == destination && state.FieldVisible && !state.Navigating &&
            state.Maps.Any(row => row.MapId == destination) && state.TravelPageId == 0 &&
            !obs.VisibleUi.Contains("WayPointMakePopupUI") && !obs.VisibleUi.Contains("AutoMoveConfirmPopupUI");

        private Step LeaveMap(Route failed, string name) =>
            Click("map.close", failed == Route.Gate ? "本图出口无可用图标，改用场景移动" : "当前路线不可用，重新规划 · " + name,
                (s, _) => s.TravelPageId == 0, _ => Fallback(failed));

        private void Fallback(Route failed)
        {
            if (failed == Route.Gate) route = Route.Direction;
            else RejectLeg();
        }

        private void RejectLeg()
        {
            if (leg is { } failed) blocked.Add(failed);
            traversed.Clear();
            leg = null;
            destination = 0;
            ResetObservations();
        }

        private Step? Scroll(GameFrame obs, int[] order, int id, string list, string prefix, bool horizontal, string message)
        {
            Status = new("map", "running", "等待列表目标可用 · " + message);
            int index = Array.IndexOf(order, id);
            string Key(GameFrame o, int value) => prefix == "map.skill:" && !o.Has(prefix + value)
                ? "map.slot:" + value : prefix + value;
            obs.ListControls();
            var points = order.Select((value, i) => (Index: i, Key: Key(obs, value))).Where(p => obs.Has(p.Key)).ToArray();
            if (index < 0 || points.Length == 0 || !obs.TryTarget(list, out var viewport))
            {
                ResetObservations();
                return null;
            }
            if (scrolls > order.Length + 2) { Fail("滚动后仍无法定位 · " + message); return null; }
            var nearest = points.OrderBy(p => Math.Abs(p.Index - index)).First();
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
            var command = new GameAction { Kind = "drag", Target = list, DragX = horizontal ? distance : 0, DragY = horizontal ? 0 : distance };
            bool Moved(MapResourceState state, GameFrame current)
            {
                if (state.PackTab != obs.MapResource!.PackTab) return false;
                current.ListControls();
                if (RoutineMachine.CanClick(prefix + id, current)) return true;
                if (!current.TryTarget(list, out var area)) return false;
                // 比较同一项相对视口的位移。列表清空、整体平移或单个池化条目消失都不能确认拖动。
                foreach (var item in points)
                {
                    if (!current.TryTarget(item.Key, out var moved)) continue;
                    var delta = (Axis(moved) - Axis(area)) - (Axis(obs.Ui[item.Key]) - Axis(viewport));
                    if (Math.Sign(distance) * delta > 1) return true;
                }
                // 短列表窗口可能整页换掉，必须出现沿目标方向的新索引。
                int step = Math.Sign(index - nearest.Index);
                return step != 0 && order.Where((value, i) => step < 0 ? i < points[0].Index : i > points[^1].Index)
                    .Any(value => current.Has(Key(current, value)));
            }
            return new(command, "滚动定位 · " + message, Moved);
        }

        private static Step Click(string key, string message, Func<MapResourceState, GameFrame, bool> confirm,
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
