using Bd2Vacuum;
using static Bd2Vacuum.MapResourcePlanner;

internal static class MapResourceTests
{
    public static void Run(Action<string, Action> check)
    {
        check("一次性收集指示器覆盖收藏品和纯道具，排除无奖励和已调查对象", () =>
        {
            Assert(Collectible.Uncollected(12, 0, false) && Collectible.Uncollected(0, 3, false) &&
                Collectible.Uncollected(12, 3, false), "漏掉未收集的一次性奖励");
            Assert(!Collectible.Uncollected(0, 0, false) && !Collectible.Uncollected(12, 0, true) &&
                !Collectible.Uncollected(0, 3, true) && !Collectible.Uncollected(12, 3, true),
                "无奖励或已调查对象仍有高亮");
        });
        check("普通调查点靠近时保留游戏描边，特殊调查点由探查状态决定", () =>
        {
            Assert(Collectible.NativeHighlight(false, true, false) && !Collectible.NativeHighlight(false, false, true),
                "普通调查点没有按交互距离判定");
            Assert(Collectible.NativeHighlight(true, false, true) && !Collectible.NativeHighlight(true, true, false),
                "特殊调查点没有按探查状态判定");
        });
        check("首次进图无需触发调查点，待机稳定后即可点亮", () =>
        {
            Assert(Collectible.CanSwitchOutline(true, false, ResearchOutline.Idle, false), "遗漏初始待机的调查点");
            Assert(!Collectible.CanSwitchOutline(true, false, ResearchOutline.Idle, true), "打断待机过渡");
            Assert(!Collectible.CanSwitchOutline(false, true, ResearchOutline.Idle, false), "撤下提示时覆盖了待机动画");
        });
        check("调查点只切换稳定的描边状态，保留其他动画和游戏自身的描边", () =>
        {
            Assert(Collectible.CanSwitchOutline(true, false, ResearchOutline.Off, false), "未能从关闭状态开启描边");
            Assert(Collectible.CanSwitchOutline(false, true, ResearchOutline.On, false), "未能撤下插件描边");
            Assert(!Collectible.CanSwitchOutline(false, false, ResearchOutline.On, false), "撤下了游戏原生描边");
            Assert(!Collectible.CanSwitchOutline(true, true, ResearchOutline.On, false), "重复播放描边");
            foreach (var show in new[] { true, false })
            {
                Assert(!Collectible.CanSwitchOutline(show, true, ResearchOutline.Other, false), "打断了其他动画");
                Assert(!Collectible.CanSwitchOutline(show, true, show ? ResearchOutline.Off : ResearchOutline.On, true),
                    "打断了动画过渡");
            }
        });
        check("展开地图只在玩家图标仍处于插件设置的位置时恢复层级", () =>
        {
            Assert(Collectible.CanRestorePlayer(7, 7, 6), "未恢复插件调整的顺序");
            Assert(!Collectible.CanRestorePlayer(-1, 7, 6) && !Collectible.CanRestorePlayer(7, 8, 7) &&
                !Collectible.CanRestorePlayer(7, 7, 5), "覆盖了游戏刷新后的顺序");
        });
        check("一次性收集指示器只标记可领取且尚未开始开箱的一次性宝箱", () =>
        {
            Assert(Collectible.Unopened(true, true, false), "遗漏一次性宝箱");
            Assert(!Collectible.Unopened(false, true, false) && !Collectible.Unopened(true, false, false) &&
                !Collectible.Unopened(true, true, true), "误标可再生奖励、已开启或正在开启的宝箱");
        });
        check("一次性收集指示器只在当前章节的所在地图显示", () =>
        {
            Assert(Collectible.CurrentPage(1, 2, 1, 2) && !Collectible.CurrentPage(1, 2, 1, 3) &&
                !Collectible.CurrentPage(1, 2, 2, 2), "预览其他地图时误用当前场景坐标");
        });
        check("章节标签按类型区分同号章节，拖动顺序不改变章号", () =>
        {
            MapResourcePack[] packs = [
                new() { PackId = 11, Tab = 3, DisplayNumber = 1, Name = "甲" },
                new() { PackId = 22, Tab = 2, DisplayNumber = 1, Name = "乙" },
                new() { PackId = 33, Tab = 4, DisplayNumber = 1, Name = "丙" },
                new() { PackId = 44, Tab = 7, DisplayNumber = 77, Name = "丁" }
            ];
            var options = new MapResourceSettings { PackOrder = [33, 11, 44, 22] };
            Assert(options.Ordered(packs).Select(p => p.Label).SequenceEqual(
                ["角色 1 · 丙", "主线 1 · 甲", "活动 · 丁", "大师 1 · 乙"]), "分类、章号或排序有误");
            Assert(new MapResourcePack { Tab = 3, DisplayNumber = 2 }.Label == "主线 2", "缺少名称时应保留章号");
        });
        check("地图资源状态条显示所在章号和三项天赋的今日剩余次数与上限", () =>
        {
            var map = new MapResourceState
            {
                PackId = 42,
                Packs = [new() { PackId = 42, Tab = 3, DisplayNumber = 13, Name = "雪之歌" }],
                Skills = [Skill(Absorb, 11, 21), Skill(Absorb, 11, 15), Skill(Summon, 10, 17),
                    Skill(Overwhelm, 55, 55), Skill(Research)]
            };
            Assert(map.StatusBarText() == "主线 13 · 制伏 0/55 · 吸取 10/21 · 召集 7/17", "章节简称或天赋次数有误");
        });
        check("地图资源按技能组去重，独立核算每日次数", () =>
        {
            var s = new Scene();
            s.Map.Skills = [Skill(Absorb, 3, 3), Skill(Absorb, 3, 5), Skill(Summon, 1, 4), Skill(Overwhelm, 1, 1)];
            Assert(Budget(s.Map, Absorb) == (2, 5) && Budget(s.Map, Summon) == (3, 4) &&
                Budget(s.Map, Overwhelm) == (0, 1), "同组次数被重复统计");
            Assert(Select(s.Map, Absorb)?.Limit == 5 && Select(s.Map, Overwhelm) == null, "已耗尽的天赋仍可选");
            s.Map.ActiveSummon = 1;
            Assert(new MapResourcePlanner(s.Map).NextSkill(s.Map.Maps[0])?.Kind == Summon, "本图可召集时未选择召集");
        });
        check("制伏、吸取、召集优先低阶，同阶优先本阶经验未满且经验高的角色", () =>
        {
            foreach (var kind in new[] { Overwhelm, Absorb, Summon })
            {
                var s = new Scene();
                s.Map.Skills = [
                    Skill(kind, characterId: 10, level: 3, exp: 90),
                    Skill(kind, characterId: 11, level: 2, exp: 100),
                    Skill(kind, characterId: 12, level: 2, exp: 120),
                    Skill(kind, characterId: 20, level: 2, exp: 50),
                    Skill(kind, characterId: 40, level: 2, exp: 80),
                    Skill(kind, characterId: 30, level: 2, exp: 80)
                ];
                s.Map.ResearchActive = true;
                s.Map.ActiveBoxes = s.Map.ActiveOverwhelm = s.Map.ActiveSummon = 1;
                s.Start();
                s.Expect("map.skills");
                s.Map.SkillsOpen = true;
                s.Map.ListedCharacters = s.Map.Skills.Select(t => t.CharacterId).ToArray();
                s.Show(s.Map.ListedCharacters.Select(id => "map.skill:" + id).ToArray());
                s.Wait(); s.Expect("map.skill:30");
            }
        });
        check("按各自等阶的经验上限选人，低阶全满时仍优先低阶", () =>
        {
            var s = new Scene();
            var first = Skill(Absorb, characterId: 1, level: 2, exp: 90);
            var second = Skill(Absorb, characterId: 2, level: 2, exp: 110, needExp: 120);
            var high = Skill(Absorb, characterId: 3, level: 3, exp: 99);
            s.Map.Skills = [first, second, high];
            Assert(Select(s.Map, Absorb) == second, "未使用角色自身的本阶经验上限");
            second.Exp = second.NeedExp;
            Assert(Select(s.Map, Absorb) == first, "本阶经验刚满时未改选同阶未满角色");
            first.Exp = first.NeedExp;
            Assert(Select(s.Map, Absorb)?.Level == 2, "低阶全满时跳过了可用的低阶角色");
            s.Map.Skills = [Skill(Absorb, level: 5, needExp: 0)];
            Assert(Select(s.Map, Absorb) != null, "只有满阶角色时无法使用天赋");
        });
        check("低阶角色受限、次数耗尽或天赋药不足时选择可用角色", () =>
        {
            var s = new Scene();
            var low = Skill(Overwhelm, characterId: 1, level: 1);
            var high = Skill(Overwhelm, characterId: 2, level: 2);
            s.Map.Skills = [low, high];
            low.Available = false;
            Assert(Select(s.Map, Overwhelm) == high, "选择了不可用的低阶角色");
            low.Available = true;
            low.Used = high.Used = low.Limit = 1;
            Assert(Select(s.Map, Overwhelm) == high, "同组低阶角色已达上限仍被选择");
            low.Limit = 2;
            low.Cost = 11;
            Assert(Select(s.Map, Overwhelm) == high, "未排除天赋药不足的低阶角色");
        });
        check("探查优先高阶且同阶按角色编号，吸取按探查后的天赋药选人", () =>
        {
            var s = new Scene();
            var low = Skill(Absorb, characterId: 40, level: 1);
            low.Cost = 2;
            s.Map.Skills = [
                Skill(Research, characterId: 10, level: 1, exp: 90),
                Skill(Research, characterId: 30, level: 2, exp: 80),
                Skill(Research, characterId: 20, level: 2, exp: 50),
                low, Skill(Absorb, characterId: 50, level: 2)
            ];
            s.Map.Catalyst = 2;
            s.Start();
            s.Cast(20);
            s.Map.ResearchActive = true;
            s.Map.ActiveBoxes = 1;
            s.Map.Catalyst--;
            s.Wait(); s.Cast(50);
        });
        check("章节排序禁用与启动时重新规划", () =>
        {
            var s = new Scene();
            s.Map.Packs = [Pack(1), Pack(2), Pack(3), Pack(4)];
            var options = new MapResourceSettings { PackOrder = [3, 2, 1], DisabledPacks = [3] };
            Assert(options.Ordered(s.Map.Packs).Select(p => p.PackId).SequenceEqual([3, 2, 1, 4]), "新章节未追加到末尾");
            s.Start(options);
            s.Expect("map.packs");
            s.Map.PackTab = 0;
            s.Show("map.tab:1");
            s.Wait(); s.Expect("map.tab:1");
            s.Map.PackTab = 1;
            s.Wait();
            s.Map.SummaryReady = true;
            s.Map.ListedPacks = [1, 2, 3];
            s.Show("map.pack:1", "map.pack:2", "map.pack:3");
            s.Wait(); s.Expect("map.pack:2");
            s.Map.PackTab = -1;
            s.Map.Packs[1].Boxes = 0;
            s.Show("map.skills");
            s.Start(options);
            s.Expect("map.skills");
            s.Map.Skills[1].Used = 2;
            s.Start(options);
            s.Wait();
            Assert(s.Session.Finished && s.Session.Status.Phase == "completed", "次数已用完仍然切换章节");
        });
        check("第 2 章打开主线仅出现第 2 到 10 章，向右拖动后进入第 1 章", () =>
        {
            var s = ChapterList();
            var list = s.Frame.Ui["map.packs.list"];
            list.Clickable = true;
            list.Draggable = false;
            s.Wait();
            Assert(s.Session.Status.Message.Contains("拖动起点"), "将不可拖动的列表当作可操作目标");
            list.Clickable = false;
            list.Draggable = true;
            Assert(!RoutineMachine.CanClick("map.packs.list", s.Frame), "列表不应响应普通点击");
            var drag = s.Expect("map.packs.list");
            Assert(drag is { Kind: "drag", DragX: > 40 and < 569, DragY: 0 }, "第 1 章在视口左侧时未向右拖动");
            s.Wait();
            s.Frame.Ui["map.pack:1"] = new() { X = 133, Y = 829, Clickable = true };
            s.Wait();
            Assert(s.Expect("map.pack:1").Kind == "click", "目标可见后仍在拖动");
            s.Map.PackTab = -1;
            s.Map.PackId = 1;
            s.Map.MapId = 11;
            s.Map.Maps = [new() { MapId = 11, Normal = 1 }];
            s.Show("map.skills");
            s.Wait(); s.Expect("map.skills");
        });
        check("滚动确认排除列表清空、参照项回收、整体平移及反向移动", () =>
        {
            var s = ChapterList();
            s.Expect("map.packs.list");
            s.Frame.Ui.Remove("map.pack:2");
            s.Wait(); s.Wait();
            foreach (var item in s.Frame.Ui.Values) item.X += 20;
            s.Wait(); s.Wait();
            s.Frame.Ui["map.pack:4"].X -= 60;
            s.Wait(); s.Wait();
            var item3 = s.Frame.Ui["map.pack:3"];
            var list = s.Frame.Ui["map.packs.list"];
            s.Show("map.packs.list");
            s.Wait(); s.Wait();
            Assert(s.Session.Status.Phase == "confirming", "丢失控件被当作滚动完成");
            s.Frame.Ui["map.packs.list"] = list;
            s.Frame.Ui["map.pack:3"] = item3;
            item3.X += 120;
            s.Wait(); s.Expect("map.packs.list");
        });
        check("拖动中断时按新布局重新定位，不重复发送已完成的动作", () =>
        {
            var s = ChapterList();
            s.Expect("map.packs.list", interrupted: true);
            foreach (var (key, item) in s.Frame.Ui)
                if (key.StartsWith("map.pack:")) item.X = s.Frame.Width - item.X;
            var retry = s.Expect("map.packs.list", interrupted: true);
            Assert(retry.DragX < -40, "中断重试未按反向布局重新计算");
            s.Show("map.pack:1");
            s.Expect("map.pack:1");
        });
        check("跨分类横向滚动时，切换分类前须确认目标标签可操作", () =>
        {
            var s = new Scene();
            s.Map.Packs = [Pack(1), Pack(2)];
            s.Map.SummaryReady = true;
            s.Start(new() { DisabledPacks = [1] });
            s.Expect("map.packs");
            s.Map.PackTab = 0;
            s.Show("map.packs.tabs", "map.tab:0", "map.tab:3");
            s.Frame.Ui["map.tab:3"] = new() { X = 1350, Y = 350 };
            s.Wait();
            Assert(s.Expect("map.packs.tabs").DragX < -40, "分类滚动方向错误");
            s.Wait();
            s.Show("map.packs.tabs", "map.tab:3");
            s.Wait(); s.Expect("map.tab:3");
            s.Map.PackTab = 3;
            s.Map.ListedPacks = [1, 2];
            s.Show("map.pack:2");
            s.Wait(); s.Expect("map.pack:2");
        });
        check("切章插入奖励逐次确认，最后一次等待进入目标章节", () =>
        {
            var s = new Scene();
            s.Map.Packs = [Pack(1), Pack(2)];
            s.Map.SummaryReady = true;
            s.Start(new() { DisabledPacks = [1] });
            s.Expect("map.packs");
            s.Map.PackTab = 0;
            s.Show("map.tab:3");
            s.Wait(); s.Expect("map.tab:3");
            s.Map.PackTab = 3;
            s.Map.ListedPacks = [1, 2];
            s.Show("map.pack:2");
            s.Wait(); s.Expect("map.pack:2");
            s.Show("map.dock:2:2");
            s.Wait(); s.Expect("map.dock:2:2");
            s.Show("map.dock:2:1");
            s.Wait(); s.Expect("map.dock:2:1");
            s.Map.PackTab = -1;
            s.Show("map.packs");
            s.Wait(12000); s.Wait();
            Assert(s.Session.Status.Phase == "confirming", "插入奖励消失时误判切章成功");
            s.Map.PackId = 2;
            s.Map.MapId = 21;
            s.Map.Maps = [new() { MapId = 21, Normal = 1 }];
            s.Show("map.skills");
            s.Wait(); s.Expect("map.skills");
        });
        check("召集不单独触发切章，吸取和制伏仍按周汇总与次数判断", () =>
        {
            var s = new Scene();
            var pack = new MapResourcePack { PackId = 1, Boxes = 0, Monsters = 0 };
            s.Map.Skills = [Skill(Research), Skill(Absorb), Skill(Overwhelm), Skill(Summon)];
            var planner = new MapResourcePlanner(s.Map);
            Assert(!planner.MayCollect(pack) && planner.MayCollect(Pack(3)), "空章节或未知汇总判断错误");
            s.Map.PackId = 2;
            s.Map.Packs = [pack, Pack(2)];
            s.Map.SummaryReady = true;
            s.Start();
            s.Expect("map.skills");
            s.Map.Skills = [Skill(Summon)];
            Assert(!new MapResourcePlanner(s.Map).MayCollect(Pack(3)), "只剩召集次数仍要切章");
            s.Map.Skills = [Skill(Research), Skill(Absorb)];
            s.Map.Catalyst = 1;
            planner = new MapResourcePlanner(s.Map);
            Assert(!planner.MayCollect(Pack(2)) && planner.NextSkill(s.Map.Maps[0]) == null, "未给吸取预留天赋药");
        });
        check("启动时吸取已耗尽也先完成本图制伏和召集，再清理本章其他地图", () =>
        {
            var s = new Scene();
            s.Map.Skills = [Skill(Absorb, 2, 2), Skill(Overwhelm), Skill(Summon)];
            s.Map.Packs = [Pack(1), Pack(2)];
            s.Map.Maps = [new() { MapId = 11, Overwhelm = 1, Gates = [Door(31, 12)] }, new() { MapId = 12, Overwhelm = 2 }];
            s.Map.ActiveOverwhelm = s.Map.ActiveSummon = 1;
            s.Start();
            s.Cast(Overwhelm);
            s.Map.Skills[1].Used++;
            s.Map.ActiveOverwhelm = 0;
            s.Wait(); s.Cast(Summon);
            s.Map.Skills[2].Used++;
            s.Map.ActiveSummon = 0;
            s.Show("map.open");
            s.Wait(); s.Expect("map.open");
        });
        check("最后一次吸取后清完本章制伏再按启动时的开关决定是否切章", () =>
        {
            foreach (bool enabled in new[] { false, true })
            {
                var s = new Scene();
                s.Map.Skills = [Skill(Absorb, 1, 2), Skill(Overwhelm), Skill(Summon)];
                s.Map.Maps = [new() { MapId = 11, Normal = 1, Gates = [Door(31, 12)] }, new() { MapId = 12, Overwhelm = 2 }];
                s.Map.Packs = [Pack(1), new() { PackId = 2, Monsters = 2, Boxes = 0 }];
                s.Map.SummaryReady = true;
                s.Map.ActiveBoxes = s.Map.ActiveSummon = 1;
                s.Map.ResearchActive = true;
                var options = new MapResourceSettings { ContinueOverwhelmAfterAbsorb = enabled };
                s.Start(options);
                options.ContinueOverwhelmAfterAbsorb = !enabled;
                s.Cast(Absorb);
                s.Map.Skills[0].Used++;
                s.Wait();
                Assert(s.Session.Status.Phase == "confirming", "未确认最后一次吸取就结束任务");
                s.Map.ActiveBoxes = s.Map.Maps[0].Normal = 0;
                s.Wait(); s.Cast(Summon);
                s.Map.Skills[2].Used++;
                s.Map.ActiveSummon = 0;
                s.Show("map.open");
                s.Wait(); s.Expect("map.open");
                s.Page(12, "map.move:12");
                s.Wait(); s.Expect("map.move:12");
                s.Map.TravelPageId = 0;
                s.Map.MapId = 12;
                s.Map.ActiveOverwhelm = 2;
                s.Show("map.skills");
                s.Wait(); s.Cast(Overwhelm);
                s.Map.Skills[1].Used++;
                s.Map.ActiveOverwhelm = 0;
                s.Show("map.packs");
                s.Wait();
                if (enabled) s.Expect("map.packs");
                else
                {
                    s.Wait();
                    Assert(s.Session.Status.Phase == "completed" && s.Session.Status.Message.Contains("3 次"), "本章结算后仍在切章");
                }
            }
        });
        check("仅在开启继续制伏时为其他章节的怪物切章", () =>
        {
            var s = new Scene();
            s.Map.SummaryReady = true;
            s.Map.Packs = [Pack(1), new() { PackId = 2, Boxes = 0, Monsters = 4 }];
            s.Map.Skills = [Skill(Absorb, 2, 2), Skill(Overwhelm)];
            s.Start();
            s.Wait();
            Assert(s.Session.Finished, "默认仍为制伏切章");
            s.Start(new() { ContinueOverwhelmAfterAbsorb = true });
            s.Expect("map.packs");
        });
        check("吸取按各组剩余次数判断，临时不可用或天赋药不足不算耗尽", () =>
        {
            var s = new Scene();
            var other = Skill(Absorb, 1, 2);
            other.GroupId++;
            other.Available = false;
            other.Cost = 100;
            s.Map.Skills = [Skill(Absorb, 2, 2), other, Skill(Overwhelm)];
            s.Map.ActiveOverwhelm = 1;
            s.Start();
            s.Cast(Overwhelm);
            other.Used++;
            var planner = new MapResourcePlanner(s.Map);
            Assert(planner.StopAfterChapter && !planner.MayCollect(Pack(2)) &&
                planner.NextSkill(s.Map.Maps[0])?.Kind == Overwhelm, "吸取耗尽只应阻止跨章制伏");
        });
        check("本章仅剩奖励怪时先召集本图再前往已确认的地图，不为未知目标跑图", () =>
        {
            var s = new Scene();
            s.Map.DirectionKeys = true;
            s.Map.Maps = [new() { MapId = 11, Summon = 1, Gates = [Door(31, 12), Door(33, 13)] },
                new() { MapId = 12, Summon = 2, Gates = [Door(34, 13)] }, new() { MapId = 13, Summon = -1 }];
            s.Map.Skills = [Skill(Summon, limit: 3)];
            s.Map.ActiveSummon = 1;
            s.Start();
            s.Cast(Summon);
            s.Map.Skills[0].Used++;
            s.Map.ActiveSummon = s.Map.Maps[0].Summon = 0;
            s.Wait(); s.Expect("map.step:1:11:31:12");
            s.Map.MapId = 12;
            s.Wait(); s.Wait();
            Assert(s.Session.Status.Message.Contains("等待召集"), "未等场景里的奖励怪激活");
            s.Map.ActiveSummon = 2;
            s.Cast(Summon);
            s.Map.Skills[0].Used++;
            s.Map.ActiveSummon = s.Map.Maps[1].Summon = 0;
            s.Wait(); s.Wait();
            Assert(s.Session.Status.Phase == "completed" && s.Session.Status.Message.Contains("2 次"), "召集后仍搜索未知地图");
        });
        check("无次数、无天赋药、未知奖励怪和狩猎图均不会触发召集寻路", () =>
        {
            foreach (var reason in new[] { "次数", "天赋药", "未知", "狩猎图", "禁用" })
            {
                var s = new Scene();
                s.Map.Maps = [new() { MapId = 11 }, new() { MapId = 12, Summon = reason == "未知" ? -1 : 1,
                    IsHuntingGround = reason == "狩猎图" }];
                s.Map.Skills = [Skill(Summon, reason == "次数" ? 2 : 0)];
                s.Map.Skills[0].Available = reason != "禁用";
                if (reason == "天赋药") s.Map.Catalyst = 0;
                s.Start();
                s.Wait();
                Assert(s.Session.Finished, reason + "仍触发召集寻路");
            }
        });
        check("奖励怪记录为正但场景未激活时不空放技能，未知目标不等待", () =>
        {
            var s = new Scene();
            s.Map.Maps = [new() { MapId = 11, Summon = 1 }];
            s.Map.Skills = [Skill(Summon)];
            s.Start();
            s.Wait();
            Assert(!s.Session.Finished, "场景刚就绪即跳过召集");
            s.Wait(1100);
            Assert(s.Session.Finished, "持续等待未激活的目标");
            s.Map.Maps[0].Summon = -1;
            s.Start();
            s.Wait();
            Assert(s.Session.Finished, "不应等待未知目标");
        });
        check("最后一次吸取后继续为本章已确认的奖励怪移动", () =>
        {
            var s = new Scene();
            s.Map.Maps = [new() { MapId = 11, Normal = 1, Gates = [Door(31, 12)] }, new() { MapId = 12, Summon = 2 }];
            s.Map.ActiveBoxes = s.Map.ActiveSummon = 1;
            s.Map.ResearchActive = true;
            s.Map.Skills = [Skill(Absorb, 1, 2), Skill(Summon)];
            s.Start();
            s.Cast(Absorb);
            s.Map.Skills[0].Used++;
            s.Map.ActiveBoxes = s.Map.Maps[0].Normal = 0;
            s.Wait(); s.Cast(Summon);
            s.Map.Skills[1].Used++;
            s.Map.ActiveSummon = 0;
            s.Show("map.open");
            s.Wait(); s.Expect("map.open");
        });
        check("耗尽吸取后的本章路线覆盖召集和制伏，清完再停止切章", () =>
        {
            var s = new Scene();
            s.Map.DirectionKeys = true;
            s.Map.Packs = [Pack(1), new() { PackId = 2, Monsters = 2, Boxes = 0 }];
            s.Map.Maps = [new() { MapId = 11, Hidden = 1, Gates = [Door(51, 12)] },
                new() { MapId = 12, Summon = 1, Gates = [Door(52, 13)] }, new() { MapId = 13, Overwhelm = 1 }];
            s.Map.ActiveBoxes = 1;
            s.Map.ResearchActive = true;
            s.Map.Skills = [Skill(Absorb, 1, 2), Skill(Summon), Skill(Overwhelm)];
            s.Start();
            s.Cast(Absorb);
            s.Map.Skills[0].Used++;
            s.Map.ActiveBoxes = s.Map.Maps[0].Hidden = 0;
            s.Wait(); s.Expect("map.step:1:11:51:12");
            s.Map.MapId = 12;
            s.Map.ActiveSummon = 1;
            s.Wait(); s.Cast(Summon);
            s.Map.Skills[1].Used++;
            s.Map.ActiveSummon = s.Map.Maps[1].Summon = 0;
            s.Wait(); s.Expect("map.step:1:12:52:13");
            s.Map.MapId = 13;
            s.Map.ActiveOverwhelm = 1;
            s.Wait(); s.Cast(Overwhelm);
            s.Map.Skills[2].Used++;
            s.Map.ActiveOverwhelm = s.Map.Maps[2].Overwhelm = 0;
            s.Show("map.packs");
            s.Wait(); s.Wait();
            Assert(s.Session.Status.Phase == "completed" && s.Session.Status.Message.Contains("3 次") &&
                s.Session.Status.Message.Contains("不再切章"), "本章路线或停止时机不正确");
        });
        check("普通和隐藏资源都先探查，显形并扣次数且资源减少才确认", () =>
        {
            foreach (var hidden in new[] { 0, 1 })
            {
                var s = new Scene();
                s.Map.Maps[0].Hidden = hidden;
                s.Start();
                s.Cast(Research);
                s.Map.ResearchActive = true;
                s.Wait();
                s.Wait();
                s.Map.ActiveBoxes = 1 + hidden;
                s.Cast(Absorb);
                s.Map.Skills[1].Used++;
                s.Wait();
                Assert(s.Session.Status.Phase == "confirming", "只扣次数就确认成功");
                s.Map.Maps[0].Normal = s.Map.Maps[0].Hidden = 0;
                s.Map.Busy = true;
                s.Wait();
                s.Map.Busy = false;
                s.Wait();
                s.Show("reward.close");
                s.Expect("reward.close");
                s.Show("map.skills");
                s.Wait(); s.Wait();
                Assert(s.Session.Status.Phase == "completed" && s.Session.Status.Message.Contains("1 次"), "吸取结算数错误");
            }
        });
        check("进图制伏优先于周汇总、探查、吸取和顺手召集", () =>
        {
            var s = new Scene();
            s.Map.Packs = [Pack(1), Pack(2)];
            s.Map.Skills = [Skill(Summon), Skill(Overwhelm), Skill(Research), Skill(Absorb)];
            s.Map.Maps[0].Overwhelm = 2;
            s.Map.ActiveSummon = 1;
            s.Start();
            s.Wait(); s.Wait(400);
            s.Map.ActiveOverwhelm = 2;
            s.Cast(Overwhelm);
            s.Map.ActiveOverwhelm = s.Map.Maps[0].Overwhelm = 0;
            s.Wait();
            Assert(s.Session.Status.Phase == "confirming", "只看目标减少就确认成功");
            s.Map.Skills[1].Used++;
            s.Wait();
            s.Cast(Research);
            s.Map.ResearchActive = true;
            s.Map.ActiveBoxes = 1;
            s.Wait(); s.Cast(Absorb);
            s.Map.Skills[3].Used++;
            s.Map.ActiveBoxes = s.Map.Maps[0].Normal = 0;
            s.Wait(); s.Cast(Summon);
            s.Map.Skills[0].Used++;
            s.Wait();
            Assert(s.Session.Status.Phase == "confirming", "召集目标还在时误判成功");
            s.Map.ActiveSummon = 0;
            s.Show("map.packs");
            s.Wait(); s.Expect("map.packs");
        });
        check("最后一次制伏后仍可顺手召集", () =>
        {
            var s = new Scene();
            s.Map.Skills = [Skill(Summon), Skill(Overwhelm, 1, 2)];
            s.Map.ActiveOverwhelm = s.Map.ActiveSummon = 1;
            s.Start();
            s.Cast(Overwhelm);
            s.Map.Skills[1].Used++;
            s.Map.ActiveOverwhelm = 0;
            s.Wait(); s.Cast(Summon);
            s.Map.Skills[0].Used++;
            s.Map.ActiveSummon = 0;
            s.Wait(); s.Wait();
            Assert(s.Session.Status.Message.Contains("2 次"), "未完成两类结算");
        });
        check("制伏用尽或没有实际目标时继续吸取，不误点其他模式的离开", () =>
        {
            foreach (var exhausted in new[] { true, false })
            {
                var s = new Scene();
                s.Map.Maps[0].Overwhelm = 1;
                s.Map.ActiveBoxes = 1;
                s.Map.ResearchActive = true;
                s.Map.Skills = [Skill(Absorb), Skill(Overwhelm, exhausted ? 2 : 0)];
                s.Map.ActiveOverwhelm = exhausted ? 1 : 0;
                s.Start();
                s.Show("map.hunt.exit:11", "map.skills");
                if (!exhausted) { s.Wait(); s.Wait(900); }
                s.Cast(Absorb);
            }
        });
        check("从狩猎图启动先离开，确认实际切图后优先制伏，不再规划狩猎图", () =>
        {
            var s = new Scene();
            s.Map.Maps = [new() { MapId = 11, IsHuntingGround = true, Normal = 1, Overwhelm = -1 },
                new() { MapId = 12, Normal = 1 }];
            s.Map.Skills = [Skill(Research), Skill(Absorb), Skill(Overwhelm)];
            s.Map.ActiveOverwhelm = 2;
            s.Start();
            s.Expect("map.hunt.exit:11");
            s.Wait(); s.Wait();
            s.Map.MapId = 12;
            s.Map.FieldVisible = false;
            s.Wait();
            s.Map.FieldVisible = true;
            s.Show("map.skills");
            s.Wait(); s.Cast(Overwhelm);
            s.Map.Skills[2].Used++;
            s.Map.ActiveOverwhelm = s.Map.Maps[1].Normal = 0;
            s.Wait(); s.Wait();
            Assert(s.Session.Status.Phase == "completed", "狩猎图仍被当作收取目标");
        });
        check("切章落在狩猎图时等待本图离开按钮，不从狩猎图寻路", () =>
        {
            var s = ChapterList();
            s.Show("map.pack:1");
            s.Expect("map.pack:1");
            s.Map.PackTab = -1;
            s.Map.PackId = 1;
            s.Map.MapId = 18;
            s.Map.Maps = [new() { MapId = 11, Normal = 1 }, new() { MapId = 18, IsHuntingGround = true }];
            s.Show("map.open", "map.skills", "map.hunt.exit:26");
            s.Wait(); s.Wait();
            s.Show("map.hunt.exit:18");
            s.Expect("map.hunt.exit:18");
            s.Frame.Battle = new() { Playing = true };
            s.Wait();
            Assert(s.Session.Status.Phase == "faulted", "进入战斗后仍在操作地图");
        });
        check("普通寻路误入狩猎图时立即离开，按实际落点重新检查", () =>
        {
            foreach (int landing in new[] { 11, 12, 13 })
            {
                var s = Travel();
                s.Expect("map.open");
                s.Page(12, "map.move:12");
                s.Wait(); s.Expect("map.move:12");
                s.Map.TravelPageId = 0;
                s.Map.Navigating = true;
                s.Map.MapId = 18;
                s.Map.Maps = [.. s.Map.Maps, new() { MapId = 18, IsHuntingGround = true }, new() { MapId = 13 }];
                s.Show("map.hunt.exit:18");
                s.Wait(); s.Expect("map.hunt.exit:18");
                s.Map.MapId = landing;
                s.Map.Navigating = false;
                s.Show("map.skills", "map.open");
                s.Wait();
                if (landing == 11)
                {
                    s.Wait();
                    Assert(s.Session.Finished && s.Session.Status.Message.Contains("1 张地图未到达"), "回到起点后重复走进狩猎图");
                }
                else if (landing == 12) s.Cast(Research);
                else
                {
                    s.Map.ActiveOverwhelm = 7;
                    s.Map.Skills = [.. s.Map.Skills, Skill(Overwhelm)];
                    s.Cast(Overwhelm);
                }
            }
        });
        check("已生效探查不重复使用，输入中断和结果超时不重发吸取", () =>
        {
            var s = new Scene();
            s.Map.ResearchActive = true;
            s.Map.ActiveBoxes = 1;
            s.Start();
            s.Cast(Absorb, true);
            s.Wait();
            s.Wait(31000);
            Assert(s.Session.Status.Phase == "faulted", "消耗结果不明时仍然继续");
        });
        check("天赋列表按绑定角色横向滚动并等待位置变化", () =>
        {
            var s = new Scene();
            s.Start();
            s.Expect("map.skills");
            s.Map.SkillsOpen = s.Map.SkillsHorizontal = true;
            s.Map.ListedCharacters = [9, 6];
            s.Show("map.skills.list", "map.slot:9");
            s.Frame.Ui["map.slot:9"].Clickable = false;
            s.Wait();
            var drag = s.Expect("map.skills.list");
            Assert(drag.Kind == "drag" && drag.DragX < -40 && drag.DragY == 0, "天赋列表滚动方向错误");
            s.Wait();
            s.Show("map.skill:6");
            s.Wait(); s.Expect("map.skill:6");
        });
        check("固定阵缺失或余额不足走普通寻路，途经其他场景不重发", () =>
        {
            foreach (var station in new[] { false, true })
            {
                var s = Travel(station);
                s.Map.PortalAffordable = !station;
                s.Expect("map.open");
                s.Page(11, "map.next");
                s.Wait(); s.Expect("map.next");
                s.Page(12, "map.move:12");
                s.Wait(); s.Expect("map.move:12");
                s.Frame.VisibleUi = ["AutoMoveConfirmPopupUI"];
                s.Show("map.move.confirm:12");
                s.Wait(); s.Expect("map.move.confirm:12");
                s.Map.TravelPageId = 0;
                s.Frame.VisibleUi = [];
                s.Map.Navigating = true;
                s.Show("map.skills");
                s.Wait();
                s.Map.MapId = 12;
                s.Wait();
                s.Map.Navigating = false;
                s.Wait(); s.Expect("map.skills");
            }
        });
        check("寻路列表点击无响应时退出地图后沿原路线重试一次", () =>
        {
            foreach (var station in new[] { false, true })
            {
                var s = Travel(station);
                var page = station ? 11 : 12;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    s.Expect("map.open");
                    s.Page(page, "map.move:" + page);
                    s.Wait(); s.Expect("map.move:" + page);
                    s.Show("map.move.pick:" + page, "map.close");
                    s.Wait(); s.Expect("map.move.pick:" + page);
                    s.Wait(4900);
                    if (attempt == 0)
                    {
                        s.Expect("map.close");
                        s.Map.TravelPageId = 0;
                        s.Show("map.open");
                        s.Wait();
                    }
                }
                s.Frame.VisibleUi = ["AutoMoveConfirmPopupUI"];
                s.Show("map.move.confirm:" + page);
                s.Wait(500); s.Expect("map.move.confirm:" + page);
                s.Frame.VisibleUi = [];
                s.Map.TravelPageId = 0;
                s.Map.Navigating = true;
                s.Show("map.open");
                s.Wait(30000);
                s.Map.Navigating = false;
                s.Map.MapId = page;
                var target = station ? "map.waypoint.open:11" : "map.skills";
                s.Show(target);
                s.Wait(); s.Expect(target);
            }
        });
        check("寻路列表重试仍无响应时跳过，已开始行走时不重开地图", () =>
        {
            var s = Travel();
            for (int attempt = 0; attempt < 2; attempt++)
            {
                s.Expect("map.open");
                s.Page(12, "map.move.pick:12");
                s.Frame.Ui["map.close"] = new() { Clickable = true };
                s.Wait(); s.Expect("map.move.pick:12");
                s.Wait(4900); s.Expect("map.close");
                s.Map.TravelPageId = 0;
                s.Show("map.open");
                s.Wait();
            }
            s.Wait();
            Assert(s.Session.Finished && s.Session.Status.Message.Contains("1 张地图未到达"), "同一目标反复重开地图");

            s = Travel();
            s.Expect("map.open");
            s.Page(12, "map.move.pick:12");
            s.Frame.Ui["map.close"] = new() { Clickable = true };
            s.Wait(); s.Expect("map.move.pick:12");
            s.Map.Navigating = true;
            s.Wait(15000);
            s.Map.TravelPageId = 0;
            s.Map.MapId = 12;
            s.Map.Navigating = false;
            s.Show("map.skills");
            s.Wait(); s.Expect("map.skills");
        });
        check("角色具备开阵技能时仍只走固定阵或普通寻路", () =>
        {
            foreach (var station in new[] { false, true })
            {
                var s = Travel(station);
                s.Map.Skills = [.. s.Map.Skills, Skill(15)];
                s.Show("map.open", "map.skills", "map.waypoint.open:11");
                s.Expect(station ? "map.waypoint.open:11" : "map.open");
            }
        });
        check("人物开阵窗口不能误当作固定传送阵", () =>
        {
            var s = Travel(true);
            s.Show("map.waypoint.open:11");
            s.Expect("map.waypoint.open:11");
            s.Map.PortalMode = true;
            s.Page(12, "map.waypoint:12");
            s.Wait(); s.Wait();
            Assert(s.Session.Status.Phase == "confirming", "人物开阵窗口被当作固定阵");
        });
        check("跨图只在目的地加载完成时取消寻路，停稳后再收取", () =>
        {
            var s = Travel();
            s.Expect("map.open");
            s.Page(12, "map.move:12");
            s.Wait(); s.Expect("map.move:12");
            s.Map.Navigating = true;
            s.Map.TravelPageId = 0;
            s.Show("map.nav.stop:11", "map.nav.stop:12");
            s.Wait(); s.Wait();
            s.Map.MapId = 12;
            s.Frame.Loading = true;
            s.Wait(); s.Wait();
            s.Frame.Loading = false;
            s.Map.FieldVisible = false;
            s.Wait(); s.Wait();
            s.Map.FieldVisible = true;
            s.Wait(); s.Expect("map.nav.stop:12");
            s.Show("map.skills");
            s.Wait();
            s.Map.Navigating = false;
            s.Wait(); s.Expect("map.skills");
        });
        check("固定传送阵支持免费和金币费用，点击后等待实际切图", () =>
        {
            foreach (var cost in new[] { 0, 100 })
            {
                var s = Travel(true);
                s.Map.WaypointCost = cost;
                s.Show("map.open", "map.waypoint.open:11");
                s.Expect("map.waypoint.open:11");
                s.Map.WaypointMode = true;
                s.Page(11, "map.next");
                s.Wait(); s.Expect("map.next");
                s.Page(12, "map.waypoint:12");
                s.Wait(); s.Expect("map.waypoint:12");
                s.Wait(); s.Wait();
                s.Map.WaypointMode = false;
                s.Map.TravelPageId = 0;
                s.Show("map.skills");
                s.Wait();
                s.Map.MapId = 12;
                s.Wait(); s.Expect("map.skills");
            }
        });
        check("寻路到本图传送阵并核对交互范围", () =>
        {
            var s = Travel(true);
            s.Expect("map.open");
            s.Page(11, "map.move:11");
            s.Wait(); s.Expect("map.move:11");
            s.Show("map.move.pick:11");
            s.Wait(); s.Expect("map.move.pick:11");
            s.Frame.VisibleUi = ["AutoMoveConfirmPopupUI"];
            s.Show("map.move.confirm:11");
            s.Wait(); s.Expect("map.move.confirm:11");
            s.Frame.VisibleUi = [];
            s.Map.TravelPageId = 0;
            s.Map.Navigating = true;
            s.Show("map.nav.stop:11", "map.open");
            s.Wait(); s.Wait();
            s.Map.Navigating = false;
            s.Show("map.waypoint.open:11");
            s.Wait(); s.Expect("map.waypoint.open:11");
        });
        check("传送阵锁定、到达后交互不可用或费用不明时改走普通寻路", () =>
        {
            foreach (var reason in new[] { "未激活", "费用不明", "金币不足", "无法交互" })
            {
                var s = Travel(true);
                if (reason == "未激活") s.Map.Maps[1].HasWaypoint = false;
                if (reason == "费用不明") s.Map.WaypointCost = null;
                if (reason == "金币不足") s.Map.PortalAffordable = false;
                s.Expect("map.open");
                if (reason == "无法交互")
                {
                    s.Page(11, "map.move:11");
                    s.Wait(); s.Expect("map.move:11");
                    s.Map.TravelPageId = 0;
                    s.Show("map.open");
                    s.Wait(); // 到达阵点
                    s.Wait(); // 阵点无法交互，排除该路段
                    s.Expect("map.open");
                }
                s.Page(11, "map.next");
                s.Wait(); s.Expect("map.next");
            }
        });
        check("固定传送阵付款前复核余额及落点，付款后确认超时不重发", () =>
        {
            foreach (var reason in new[] { "金币变化", "落点不符", "超时" })
            {
                var s = Travel(true);
                s.Show("map.waypoint.open:11");
                s.Expect("map.waypoint.open:11");
                s.Map.WaypointMode = true;
                s.Page(12, "map.waypoint:12");
                s.Wait();
                if (reason == "超时")
                {
                    s.Expect("map.waypoint:12");
                    s.Wait(91000);
                    Assert(s.Session.Status.Phase == "faulted", "传送结果不明仍继续执行");
                    continue;
                }
                s.Map.PortalAffordable = reason != "金币变化";
                s.Show("map.close", reason == "金币变化" ? "map.waypoint:12" : "map.waypoint:13");
                s.Expect("map.close");
                s.Map.TravelPageId = 0;
                s.Map.WaypointMode = false;
                s.Show("map.open", "map.waypoint.open:11");
                s.Wait(); s.Expect("map.open");
            }
        });
        check("无免费寻路目标时报告跳过且不会循环，空场景须连续确认", () =>
        {
            var s = Travel();
            s.Expect("map.open");
            s.Page(12, "map.close");
            s.Wait(); s.Expect("map.close");
            s.Map.TravelPageId = 0;
            s.Wait(); s.Wait();
            Assert(s.Session.Finished && s.Session.Status.Message.Contains("1 张地图未到达"), "未报告无法寻路的地图");
            s = new Scene();
            s.Map.Skills = [Skill(Overwhelm)];
            s.Start(frames: 2);
            s.Wait();
            s.Map.ActiveOverwhelm = 1;
            s.Wait(); s.Expect("map.skills");
        });
        check("第六章按楼层连通关系规划，五层和二层都可作为独立终点", () =>
        {
            var s = new Scene();
            s.Map.MapId = 606;
            s.Map.TravelMapIds = [601, 606, 608, 615];
            s.Map.Skills = [Skill(Research), Skill(Absorb, limit: 5)];
            s.Map.Maps = Enumerable.Range(601, 6).Select(id => new MapResourceRow
            {
                MapId = id, Normal = id is 601 or 602 or 605 ? 1 : 0, HasWaypoint = id is 601 or 606,
                Gates = id > 601 ? [Door(id, id - 1)] : []
            }).ToArray();
            s.Map.PortalAffordable = true;
            s.Map.WaypointCost = 10;
            s.Map.WaypointUses = 1;
            var plan = Plan(s);
            Assert(plan.Select(p => p.To).SequenceEqual([605, 604, 603, 602, 601]), "先传至一层会错过五层和二层");
            s.Map.Maps[0].Normal = 0;
            Assert(Plan(s)[^1].To == 602, "应在二层停止");
            s.Map.Maps[1].Normal = 0;
            Assert(Plan(s) is [{ To: 605 }], "只有五层需要收取时不能依赖其他导航目标");
        });
        check("第十章大殿没有可选图标时，按出发地图的真实出口走，经过空图后重新定位", () =>
        {
            var s = new Scene();
            s.Map.PackId = 10;
            s.Map.Packs = [Pack(10)];
            s.Map.MapId = 102;
            s.Map.DirectionKeys = true;
            // 测试用连接关系，不假定游戏内地下直达大殿。
            s.Map.Maps = [new() { MapId = 102, Gates = [Door(51, 104)], MoveSpeed = 4 },
                new() { MapId = 103, Hidden = 6, Normal = 4, Overwhelm = 5 },
                new() { MapId = 104, Gates = [Door(55, 103)] }];
            s.Map.Skills = [Skill(Research), Skill(Absorb), Skill(Overwhelm)];
            s.Start();
            var input = s.Expect("map.step:10:102:51:104");
            Assert(input is { Kind: "key", Key: "D", HoldMs: 250 }, "第一段应按距离控制方向键");
            s.Map.MapId = 104;
            s.Map.Maps[2].Gates[0].Path = new() { Length = 3, DeltaX = -1, DeltaZ = 1 };
            s.Wait();
            Assert(s.Expect("map.step:10:104:55:103").Key == "WA", "中转后必须读取当前场景路径");
            s.Map.MapId = 103;
            s.Map.ActiveOverwhelm = 5;
            s.Wait();
            s.Cast(Overwhelm);
        });
        check("已激活固定阵可以作为中转，费用不足和单向出口都参与搜索", () =>
        {
            var s = Travel(true);
            s.Map.Maps = [new() { MapId = 11, Gates = [Door(1, 13), Door(2, 14)] },
                new() { MapId = 12, Normal = 1, HasWaypoint = true }, new() { MapId = 13, HasWaypoint = true },
                new() { MapId = 14, Gates = [Door(3, 15)] }, new() { MapId = 15, Gates = [Door(4, 12)] }];
            Assert(Plan(s) is [{ To: 13 }, { Station: true, To: 12 }], "没有规划步行至中转阵");
            s.Map.WaypointUses = 0;
            Assert(Plan(s) is [{ To: 14 }, { To: 15 }, { To: 12 }], "金币不足时未改走普通路");
            s.Map.Maps[4].Gates = [];
            s.Map.Maps[1].Gates = [Door(5, 15)];
            Assert(Plan(s).Length == 0, "不能推断单向门反向也可通行");
        });
        check("固定阵和出口在相同切图次数下比较本图实际路径，平局节省金币", () =>
        {
            var s = Travel(true);
            var from = s.Map.Maps[0];
            from.Gates = [Door(42, 12)];
            from.MoveSpeed = 4;
            from.WaypointPath = new() { Length = 40 };
            Assert(!Plan(s)[0].Station, "近门应步行");
            from.Gates[0].Path!.Length = 70;
            Assert(Plan(s)[0].Station, "近阵应传送");
            from.WaypointPath = from.Gates[0].Path = null;
            Assert(!Plan(s)[0].Station, "缺少距离不应强制使用付费阵");
        });
        check("同图不同落点影响后续路径，不能把狩猎图当中转站", () =>
        {
            var s = Travel();
            var far = Door(5, 13);
            far.Arrival = new() { X = 100 };
            var near = Door(6, 13);
            near.Arrival = new() { X = 1 };
            var exit = Door(7, 12);
            exit.Position = new() { X = 2 };
            s.Map.Maps = [new() { MapId = 11, Gates = [Door(4, 14), far, near], MoveSpeed = 4 },
                new() { MapId = 12, Normal = 1 }, new() { MapId = 13, Gates = [exit], MoveSpeed = 4 },
                new() { MapId = 14, IsHuntingGround = true, Gates = [Door(8, 12)] }];
            Assert(Plan(s)[0].GateId == 6, "没有保留不同进门落点");
        });
        check("吸取次数只够一次时选近图，仍为本章制伏规划路径", () =>
        {
            var s = Travel();
            s.Map.Skills = [Skill(Absorb, limit: 1), Skill(Overwhelm), Skill(Research)];
            s.Map.Maps = [new() { MapId = 11, Gates = [Door(1, 13)] }, new() { MapId = 12, Normal = 1 },
                new() { MapId = 13, Normal = 1, Gates = [Door(2, 14)] },
                new() { MapId = 14, Overwhelm = 1, Gates = [Door(3, 12)] }];
            Assert(Plan(s) is [{ To: 13 }, { To: 14 }], "吸取耗尽后的本章制伏未纳入规划");
        });
        check("召集按技能组和地图扣减预算，同图多只怪共用一次，未知地图不作为终点", () =>
        {
            var s = Travel();
            s.Map.Skills = [Skill(Summon, limit: 1), Skill(Summon, limit: 1)];
            s.Map.Maps = [new() { MapId = 11, Gates = [Door(1, 12)] },
                new() { MapId = 12, Summon = 3, Gates = [Door(2, 13)] },
                new() { MapId = 13, Summon = 1, Gates = [Door(3, 14)] },
                new() { MapId = 14, Summon = -1 }];
            Assert(Plan(s) is [{ To: 12 }], "重复计算了同组次数");
            s.Map.Skills[1].GroupId++;
            Assert(Plan(s) is [{ To: 12 }, { To: 13 }], "同图奖励怪被拆分成多次召集");
        });
        check("出口图标、重叠列表和确认弹窗始终核对同一扇门，无需目标预览页", () =>
        {
            var s = GateScene();
            s.Expect("map.open");
            s.Page(11, "map.gate:11:31:12");
            s.Map.TravelMapIds = [11];
            s.Wait(); s.Expect("map.gate:11:31:12");
            s.Show("map.gate.pick:11:31:12", "map.gate.pick:11:32:12");
            s.Wait(); s.Expect("map.gate.pick:11:31:12");
            s.Frame.VisibleUi = ["AutoMoveConfirmPopupUI"];
            s.Show("map.gate.confirm:11:31:12");
            s.Wait(); s.Expect("map.gate.confirm:11:31:12");
            s.Frame.VisibleUi = [];
            s.Map.TravelPageId = 0;
            s.Map.MapId = 12;
            s.Map.Navigating = true;
            s.Show("map.gate.stop:31:12");
            s.Wait(); s.Expect("map.gate.stop:31:12");
            s.Map.Navigating = false;
            s.Show("map.skills");
            s.Wait(); s.Expect("map.skills");
        });
        check("出口无法点击时关闭地图后改用方向键，没有进展时退出短按", () =>
        {
            var s = GateScene();
            s.Expect("map.open");
            s.Page(11, "map.close");
            s.Wait(); s.Expect("map.close");
            s.Map.TravelPageId = 0;
            s.Show("map.open");
            s.Wait(); s.Expect("map.step:1:11:31:12");
            s.Wait(5100); s.Expect("map.open");
        });
        check("固定阵失效后仍可使用相同目的地的普通出口", () =>
        {
            var s = GateScene();
            foreach (var row in s.Map.Maps) row.HasWaypoint = true;
            s.Map.Maps[0].MoveSpeed = 1;
            s.Map.Maps[0].WaypointPath = new() { Length = 0 };
            s.Show("map.waypoint.open:11");
            s.Expect("map.waypoint.open:11");
            s.Map.WaypointMode = true;
            s.Page(12, "map.close");
            s.Wait(); s.Expect("map.close");
            s.Map.WaypointMode = false;
            s.Map.TravelPageId = 0;
            s.Show("map.open");
            s.Wait(); s.Expect("map.open");
            s.Page(11, "map.gate:11:31:12");
            s.Wait(); s.Expect("map.gate:11:31:12");
        });
        check("一个出口无法到达时保留目标并改走另一扇门", () =>
        {
            var s = GateScene();
            s.Map.Maps[0].Gates = [new() { Id = 31, To = 12 }, Door(32, 13)];
            s.Map.Maps = [.. s.Map.Maps, new() { MapId = 13, Gates = [Door(33, 12)] }];
            s.Expect("map.open");
            s.Page(11, "map.close");
            s.Map.TravelMapIds = [11];
            s.Wait(); s.Expect("map.close");
            s.Map.TravelPageId = 0;
            s.Show("map.open");
            s.Wait(); s.Expect("map.step:1:11:32:13");
        });
        check("出口导航结束但没有切图，五秒后按实际路径接近，切图后不再按键", () =>
        {
            var s = GateScene();
            s.Expect("map.open");
            s.Page(11, "map.gate:11:31:12");
            s.Wait(); s.Expect("map.gate:11:31:12");
            s.Map.TravelPageId = 0;
            s.Map.Navigating = true;
            s.Show("map.open");
            s.Wait(6000);
            s.Map.Navigating = false;
            s.Wait();
            s.Expect("map.step:1:11:31:12");
            s.Map.MapId = 12;
            s.Show("map.skills");
            s.Wait(); s.Expect("map.skills");
        });
        check("出口确认窗换成另一扇门时取消，避免点击错误入口", () =>
        {
            var s = GateScene();
            s.Expect("map.open");
            s.Page(11, "map.gate:11:31:12");
            s.Wait(); s.Expect("map.gate:11:31:12");
            s.Frame.VisibleUi = ["AutoMoveConfirmPopupUI"];
            s.Show("map.gate.confirm:11:33:12", "map.move.cancel");
            s.Wait(); s.Expect("map.move.cancel");
            s.Frame.VisibleUi = [];
            s.Show("map.close");
            s.Wait(); s.Expect("map.close");
            s.Map.TravelPageId = 0;
            s.Show("map.open");
            s.Wait(); s.Expect("map.step:1:11:31:12");
        });
        check("出口表缺失时明确报错，误入狩猎场后屏蔽原出口并重新规划", () =>
        {
            var s = GateScene();
            s.Map.RoutesReady = false;
            s.Wait();
            Assert(s.Session.Status.Phase == "faulted" && s.Session.Status.Message.Contains("出口表"), "缺少出口表未报告");
            s = GateScene();
            s.Map.Maps[0].Gates = [Door(1, 12), Door(2, 13)];
            s.Map.Maps = [.. s.Map.Maps, new() { MapId = 13, Gates = [Door(3, 12)] },
                new() { MapId = 18, IsHuntingGround = true }];
            s.Expect("map.step:1:11:1:12");
            s.Map.MapId = 18;
            s.Show("map.hunt.exit:18");
            s.Wait(); s.Expect("map.hunt.exit:18");
            s.Map.MapId = 11;
            s.Show("map.open");
            s.Wait(); s.Expect("map.step:1:11:2:13");
        });
        check("守卫视野和近身遭遇分别按距离与朝向判断", () =>
        {
            var range = new GuardRange(4, Math.Cos(Math.PI / 4), 1.4, -1);
            Assert(range.Sees(3, 1) && !range.Sees(4, 1) && !range.Sees(2, 0), "视野边界不符");
            Assert(range.Reaches(1, -0.9) && !range.Reaches(1.5, 1), "忽略背后近身遭遇");
        });
        check("覆盖相同时优先绕过守卫，折返同一出口不能规避路线成本", () =>
        {
            var s = GuardScene();
            var here = s.Map.Maps[0];
            s.Map.Maps = [.. s.Map.Maps, new() { MapId = 13, Gates = [Door(33, 11)] }];
            here.Gates = [.. here.Gates, Door(32, 13)];
            Assert(Plan(s).Single().GateId == 31, "绕圈回到守卫面前");
            s.Map.Maps[2].Gates = [Door(34, 12)];
            Assert(Plan(s)[0].GateId == 32, "忽略安全的中转图");
            here.Gates = [.. here.Gates, Door(35, 12)];
            Assert(Plan(s).Single().GateId == 35, "同图安全出口未优先");
        });
        check("接近守卫才潜行，确认生效后穿过必经路段，潜行不计收取", () =>
        {
            var s = GuardScene();
            var path = s.Map.Maps[0].Gates[0].Path!;
            path.GuardAt = 8;
            path.GuardEnd = 10;
            s.Expect("map.step:1:11:31:12");
            s.Wait();
            path.GuardAt = 2;
            path.GuardEnd = 4;
            s.Cast(Stealth, interrupted: true);
            s.Wait(600);
            s.Map.StealthMs = 5000;
            s.Wait(); s.Expect("map.step:1:11:31:12");
            s.Map.MapId = 12;
            s.Map.Maps[1].Normal = 0;
            s.Wait(); s.Wait();
            Assert(s.Session.Finished && s.Session.Status.Message.Contains("结算 0 次"), "潜行被算作收取");
        });
        check("潜行不足以穿过守卫时在视野外等到可重新施放", () =>
        {
            var s = GuardScene();
            s.Map.StealthMs = 200;
            s.Wait();
            s.Map.StealthMs = 0;
            s.Cast(Stealth);
        });
        check("守卫转身拦住原生导航时先取消对应出口，再潜行", () =>
        {
            var s = GateScene();
            s.Expect("map.open");
            s.Page(11, "map.gate:11:31:12");
            s.Wait(); s.Expect("map.gate:11:31:12");
            s.Map.TravelPageId = 0;
            s.Map.Navigating = s.Map.HasGuards = true;
            s.Map.Maps[0].Gates[0].Path!.GuardAt = 1;
            s.Map.Skills = [.. s.Map.Skills, Skill(Stealth, limit: 0)];
            s.Show("map.gate.stop:32:11");
            s.Wait();
            s.Show("map.gate.stop:31:11");
            s.Expect("map.gate.stop:31:11");
            s.Wait();
            s.Map.Navigating = false;
            s.Show("map.skills");
            s.Wait(); s.Cast(Stealth);
        });
        check("遣返跨遮罩只记录一次，重走同一出口时提前潜行，反复遣返排除该路段", () =>
        {
            var s = GuardScene();
            var path = s.Map.Maps[0].Gates[0].Path!;
            path.GuardAt = 6;
            s.Expect("map.step:1:11:31:12");
            s.Map.Expelling = s.Frame.Blocked = true;
            s.Map.FieldVisible = false;
            s.Wait(); s.Wait(2500);
            s.Map.Expelling = s.Frame.Blocked = false;
            s.Map.FieldVisible = true;
            path.GuardAt = null;
            path.GuardNear = 2;
            s.Wait(); s.Cast(Stealth);
            s.Map.StealthMs = 5000;
            s.Wait(); s.Expect("map.step:1:11:31:12");
            s.Map.Expelling = true;
            s.Wait();
            s.Map.Expelling = false;
            s.Wait(); s.Wait();
            Assert(s.Session.Finished && s.Session.Status.Message.Contains("1 张地图未到达"), "遣返后无限重试");
        });
        check("遣返后残留的跨图寻路按原目标取消，再按当前落点规划", () =>
        {
            var s = Travel();
            s.Expect("map.open");
            s.Page(12, "map.move:12");
            s.Wait(); s.Expect("map.move:12");
            s.Map.TravelPageId = 0;
            s.Map.Navigating = s.Map.Expelling = true;
            s.Wait();
            s.Map.Expelling = false;
            s.Show("map.nav.stop:11");
            s.Wait();
            s.Show("map.nav.stop:12");
            s.Expect("map.nav.stop:12");
            s.Map.Navigating = false;
            s.Map.DirectionKeys = true;
            s.Map.Maps[0].Gates = [Door(32, 12)];
            s.Wait(); s.Wait(); s.Expect("map.step:1:11:32:12");
        });
        check("没有方向键时先潜行再开启出口导航，已生效的潜行不重发", () =>
        {
            var s = GuardScene();
            s.Map.DirectionKeys = false;
            s.Cast(Stealth);
            s.Map.StealthMs = 5000;
            s.Show("map.open");
            s.Wait(); s.Expect("map.open");
            s.Page(11, "map.gate:11:31:12");
            s.Wait(); s.Expect("map.gate:11:31:12");
            s.Map.TravelPageId = 0;
            s.Map.Navigating = true;
            s.Show("map.gate.stop:31:11");
            s.Wait();
        });
        check("潜行不可用时可局部绕行或等守卫转身，无通路时结束本段", () =>
        {
            var s = GuardScene();
            s.Map.Skills = [Skill(Absorb), Skill(Research)];
            var path = s.Map.Maps[0].Gates[0].Path!;
            path.Detour = new() { DeltaZ = 1, Length = 7 };
            Assert(s.Expect("map.step:1:11:31:12:detour").Key == "W", "未使用绕行方向");
            path.Detour = null;
            s.Wait(); s.Wait();
            path.GuardAt = null;
            s.Expect("map.step:1:11:31:12");
            s = GuardScene();
            s.Map.Skills[^1].Cost = 11;
            s.Wait(); s.Wait(8100); s.Wait();
            Assert(s.Session.Finished && s.Session.Status.Message.Contains("未到达"), "缺药时无限等待");
        });
        check("通往固定阵的守卫同样触发潜行，到达交互范围后打开固定阵", () =>
        {
            var s = Travel(true);
            s.Map.DirectionKeys = s.Map.HasGuards = true;
            s.Map.Maps[0].Gates = [];
            s.Map.Maps[0].WaypointPath = new() { GuardAt = 1, GuardEnd = 3, Length = 5, DeltaX = 5 };
            s.Map.Skills = [.. s.Map.Skills, Skill(Stealth, limit: 0)];
            s.Cast(Stealth);
            s.Map.StealthMs = 5000;
            s.Wait(); s.Expect("map.step:1:11:0:12");
            s.Show("map.waypoint.open:11");
            s.Wait(); s.Expect("map.waypoint.open:11");
        });
        check("金币只能传一次时，不能计划第二次扣费", () =>
        {
            var s = Travel(true);
            s.Map.Maps[0].Gates = []; // 三张地图之间只能传送。
            s.Map.Maps = [.. s.Map.Maps, new() { MapId = 13, Normal = 1, HasWaypoint = true }];
            s.Map.WaypointUses = 1;
            Assert(Plan(s).Length == 1, "重复使用同一笔金币");
            s.Map.WaypointCost = 0;
            Assert(Plan(s).Length == 2, "免费阵误用余额限制");
        });
    }

    private static MapGate Door(int id, int to) => new()
        { Id = id, To = to, Path = new() { Length = 1, DeltaX = 1 } };

    private static Scene GuardScene()
    {
        var s = GateScene();
        s.Map.HasGuards = true;
        s.Map.Maps[0].Gates[0].Path = new() { Length = 12, DeltaX = 12, GuardAt = 2, GuardEnd = 4 };
        s.Map.Skills = [.. s.Map.Skills, Skill(Stealth, limit: 0)];
        return s;
    }

    private static Scene GateScene()
    {
        var s = Travel();
        s.Map.DirectionKeys = true;
        s.Map.Maps[0].Gates = [Door(31, 12)];
        s.Map.Maps[0].Gates[0].AutoMove = true;
        return s;
    }

    private static MapLeg[] Plan(Scene s) => MapRoutePlanner.Plan(s.Map,
        s.Map.Maps.Where(m => m.Normal + m.Hidden + m.Overwhelm > 0 || m.Summon != 0).ToArray(), new HashSet<MapLeg>(), 150);

    private static MapResourcePack Pack(int id) => new() { PackId = id, Name = $"章节{id}", Tab = 3 };

    private static Scene ChapterList()
    {
        var s = new Scene();
        s.Frame.Width = 1706;
        s.Frame.Height = 959;
        s.Map.PackId = 2;
        s.Map.MapId = 26;
        s.Map.Maps = [new() { MapId = 26 }];
        s.Map.Packs = [Pack(1), Pack(2)];
        s.Map.SummaryReady = true;
        s.Start();
        s.Expect("map.packs");
        s.Map.PackTab = 3;
        s.Map.PacksHorizontal = true;
        s.Map.ListedPacks = Enumerable.Range(1, 20).ToArray();
        s.Show("map.packs.list");
        s.Frame.Ui["map.packs.list"] = new() { X = 853, Y = 840, Draggable = true };
        for (int i = 2; i <= 10; i++)
            s.Frame.Ui["map.pack:" + i] = new() { X = 133.19f + (i - 2) * 159.83f, Y = 829, Clickable = true };
        s.Wait();
        return s;
    }
    private static MapTalent Skill(int kind, int used = 0, int limit = 2, int? characterId = null,
        int level = 0, int exp = 0, int needExp = 100) => new()
    {
        Kind = kind, GroupId = kind, CharacterId = characterId ?? kind, Level = level, Exp = exp, NeedExp = needExp,
        Cost = 1, Used = used, Limit = limit, Available = true
    };

    private static Scene Travel(bool stations = false)
    {
        var s = new Scene();
        s.Map.Maps = [
            new() { MapId = 11, Gates = [new() { Id = 31, To = 12 }], MoveSpeed = 4,
                HasWaypoint = stations, WaypointPath = stations ? new MapWalk { Length = 1 } : null },
            new() { MapId = 12, Normal = 1, HasWaypoint = stations }
        ];
        s.Map.WaypointCost = 100;
        s.Map.WaypointUses = 1;
        s.Map.PortalAffordable = true;
        s.Start();
        return s;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Scene
    {
        public GameFrame Frame { get; } = new()
        {
            Width = 1280, Height = 720,
            MapResource = new() { PackId = 1, MapId = 11, FieldVisible = true, Catalyst = 10, RoutesReady = true,
                Packs = [Pack(1)], Maps = [new() { MapId = 11, Normal = 1 }], Skills = [Skill(Research), Skill(Absorb)] }
        };
        public MapResourceState Map => Frame.MapResource!;
        public IRoutineSession Session { get; private set; } = null!;
        private long now;

        public void Start(MapResourceSettings? options = null, int frames = 1)
        {
            if (Map.Maps.Any(m => m.MapId == Map.MapId && m.IsHuntingGround))
                Show("map.hunt.exit:" + Map.MapId);
            else Show("map.skills", "map.packs", "map.open");
            Session = new MapResourceRoutine(options ?? new()).CreateSession(Frame, new() { StableFrames = frames });
        }
        public void Show(params string[] keys)
        {
            Frame.Ui.Clear();
            foreach (var key in keys) Frame.Ui[key] = new() { Clickable = true, Draggable = UiTarget.IsScrollArea(key), X = 640, Y = 360 };
        }
        private GameAction? Tick(int ms = 100)
        {
            Frame.Sequence++;
            var snapshot = Newtonsoft.Json.JsonConvert.DeserializeObject<GameFrame>(Newtonsoft.Json.JsonConvert.SerializeObject(Frame))!;
            return Session.Advance(now += ms, snapshot);
        }
        public void Wait(int ms = 100)
        {
            if (Tick(ms) is { } command) throw new InvalidOperationException("意外输入 " + command.Target);
        }
        public GameAction Expect(string key, bool interrupted = false)
        {
            var command = Tick();
            Assert(command?.Target == key, $"预期 {key}，实际 {command?.Target}，{Session.Status.Message}");
            Session.ActionCompleted(Frame.Sequence, interrupted);
            return command!;
        }
        public void Cast(int characterId, bool interrupted = false)
        {
            Expect("map.skills");
            Map.SkillsOpen = true;
            Map.ListedCharacters = [characterId];
            Show("map.skill:" + characterId);
            Wait(); Expect("map.skill:" + characterId, interrupted);
            Map.SkillsOpen = false;
            Show("map.skills");
        }
        public void Page(int page, string target)
        {
            Map.TravelMapIds = [11, 12];
            Map.TravelPageId = page;
            Show(target);
        }
    }
}
