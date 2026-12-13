using Bd2Vacuum;
using Bd2Vacuum.Protocol;
using static Bd2Vacuum.MapResourcePlanner;

internal static class MapResourceTests
{
    public static void Run(Action<string, Action> check)
    {
        check("地图资源按技能组去重，独立核算每日次数", () =>
        {
            var s = new Scene();
            s.Map.Skills = [Skill(Absorb, 3, 3), Skill(Absorb, 3, 5), Skill(Summon, 1, 4), Skill(Overwhelm, 1, 1)];
            Assert(Budget(s.Map, Absorb) == (2, 5) && Budget(s.Map, Summon) == (3, 4) &&
                Budget(s.Map, Overwhelm) == (0, 1), "同组次数被重复统计");
            Assert(Select(s.Map, Absorb)?.Limit == 5 && Select(s.Map, Overwhelm) == null, "已耗尽的天赋仍可选");
            s.Map.ActiveSummon = 1;
            Assert(new MapResourcePlanner(s.Map).NextSkill(s.Map.Maps[0]) == null, "只剩召集时仍启动了收取");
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
            var list = s.Observation.Ui["map.packs.list"];
            list.Clickable = true;
            list.Draggable = false;
            s.Wait();
            Assert(s.Session.Status.Message.Contains("拖动起点"), "将不可拖动的列表当作可操作目标");
            list.Clickable = false;
            list.Draggable = true;
            Assert(!RoutineMachine.CanClick("map.packs.list", s.Observation), "列表不应响应普通点击");
            var drag = s.Expect("map.packs.list");
            Assert(drag is { Kind: "drag", DragX: > 40 and < 569, DragY: 0 }, "第 1 章在视口左侧时未向右拖动");
            s.Wait();
            s.Observation.Ui["map.pack:1"] = new() { X = 133, Y = 829, Clickable = true };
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
            s.Observation.Ui.Remove("map.pack:2");
            s.Wait(); s.Wait();
            foreach (var item in s.Observation.Ui.Values) item.X += 20;
            s.Wait(); s.Wait();
            s.Observation.Ui["map.pack:4"].X -= 60;
            s.Wait(); s.Wait();
            var item3 = s.Observation.Ui["map.pack:3"];
            var list = s.Observation.Ui["map.packs.list"];
            s.Show("map.packs.list");
            s.Wait(); s.Wait();
            Assert(s.Session.Status.Phase == "confirming", "丢失控件被当作滚动完成");
            s.Observation.Ui["map.packs.list"] = list;
            s.Observation.Ui["map.pack:3"] = item3;
            item3.X += 120;
            s.Wait(); s.Expect("map.packs.list");
        });
        check("拖动中断时按新布局重新定位，不重复发送已完成的动作", () =>
        {
            var s = ChapterList();
            s.Expect("map.packs.list", interrupted: true);
            foreach (var (key, item) in s.Observation.Ui)
                if (key.StartsWith("map.pack:")) item.X = s.Observation.Width - item.X;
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
            s.Observation.Ui["map.tab:3"] = new() { X = 1350, Y = 350 };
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
        check("吸取已耗尽时默认跳过本图制伏、跨图和切章，开启后仍可制伏", () =>
        {
            var s = new Scene();
            s.Map.Skills = [Skill(Absorb, 2, 2), Skill(Overwhelm), Skill(Summon)];
            s.Map.Packs = [Pack(1), Pack(2)];
            s.Map.Maps = [new() { MapId = 11, Overwhelm = 1 }, new() { MapId = 12, Overwhelm = 2 }];
            s.Map.ActiveOverwhelm = s.Map.ActiveSummon = 1;
            s.Start();
            s.Wait();
            Assert(s.Session.Status.Phase == "completed" && s.Session.Status.Message.Contains("吸取次数已耗尽"),
                "吸取已用尽仍在检查制伏");
            s.Start(new() { ContinueOverwhelmAfterAbsorb = true });
            s.Cast(Overwhelm);
        });
        check("最后一次吸取仍顺手召集，仅在开启继续制伏时前往其他地图", () =>
        {
            foreach (bool enabled in new[] { false, true })
            {
                var s = new Scene();
                s.Map.Skills = [Skill(Absorb, 1, 2), Skill(Overwhelm), Skill(Summon)];
                s.Map.Maps = [new() { MapId = 11, Normal = 1 }, new() { MapId = 12, Overwhelm = 2 }];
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
                s.Wait();
                if (enabled) s.Expect("map.open");
                else
                {
                    s.Wait();
                    Assert(s.Session.Status.Phase == "completed" && s.Session.Status.Message.Contains("2 次"), "结算后仍在跨图");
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
            s.Start();
            s.Wait();
            Assert(s.Session.Finished, "所有吸取组都已用尽仍然制伏");
        });
        check("本章仅剩奖励怪时不召集也不跨图", () =>
        {
            var s = new Scene();
            s.Map.Maps = [new() { MapId = 11, Summon = 1 }, new() { MapId = 12, Summon = 2 }];
            s.Map.Skills = [Skill(Summon), Skill(Overwhelm), Skill(Research), Skill(Absorb)];
            s.Map.ActiveSummon = 1;
            s.Start();
            s.Wait();
            Assert(s.Session.Status.Phase == "completed", "为召集单独开启天赋或移动");
        });
        check("最后一次吸取后顺手召集，不为其他地图的奖励怪移动", () =>
        {
            var s = new Scene();
            s.Map.Maps = [new() { MapId = 11, Normal = 1 }, new() { MapId = 12, Summon = 2 }];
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
            s.Wait(); s.Wait();
            Assert(s.Session.Status.Phase == "completed" && s.Session.Status.Message.Contains("2 次"), "顺手召集后仍跨图");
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
            s.Observation.Battle = new() { Playing = true };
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
            s.Observation.Ui["map.slot:9"].Clickable = false;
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
                s.Observation.VisibleUi = ["AutoMoveConfirmPopupUI"];
                s.Show("map.move.confirm:12");
                s.Wait(); s.Expect("map.move.confirm:12");
                s.Map.TravelPageId = 0;
                s.Observation.VisibleUi = [];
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
                s.Observation.VisibleUi = ["AutoMoveConfirmPopupUI"];
                s.Show("map.move.confirm:" + page);
                s.Wait(500); s.Expect("map.move.confirm:" + page);
                s.Observation.VisibleUi = [];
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
                s.Observation.Ui["map.close"] = new() { Clickable = true };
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
            s.Observation.Ui["map.close"] = new() { Clickable = true };
            s.Wait(); s.Expect("map.move.pick:12");
            s.Map.Navigating = true;
            s.Wait(15000);
            s.Map.TravelPageId = 0;
            s.Map.MapId = 12;
            s.Map.Navigating = false;
            s.Show("map.skills");
            s.Wait(); s.Expect("map.skills");
        });
        check("旧探针仍上报人物开阵时直接走固定阵或普通寻路", () =>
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
            s.Observation.Loading = true;
            s.Wait(); s.Wait();
            s.Observation.Loading = false;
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
            s.Observation.VisibleUi = ["AutoMoveConfirmPopupUI"];
            s.Show("map.move.confirm:11");
            s.Wait(); s.Expect("map.move.confirm:11");
            s.Observation.VisibleUi = [];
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
                    s.Wait(); s.Expect("map.open");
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
    }

    private static MapResourcePack Pack(int id) => new() { PackId = id, Name = $"章节{id}", Tab = 3 };

    private static Scene ChapterList()
    {
        var s = new Scene();
        s.Observation.Width = 1706;
        s.Observation.Height = 959;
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
        s.Observation.Ui["map.packs.list"] = new() { X = 853, Y = 840, Draggable = true };
        for (int i = 2; i <= 10; i++)
            s.Observation.Ui["map.pack:" + i] = new() { X = 133.19f + (i - 2) * 159.83f, Y = 829, Clickable = true };
        s.Wait();
        return s;
    }
    private static MapTalent Skill(int kind, int used = 0, int limit = 2) => new()
        { Kind = kind, GroupId = kind, CharacterId = kind, Cost = 1, Used = used, Limit = limit, Available = true };

    private static Scene Travel(bool stations = false)
    {
        var s = new Scene();
        s.Map.Maps = [new() { MapId = 11, HasWaypoint = stations }, new() { MapId = 12, Normal = 1, HasWaypoint = stations }];
        s.Map.WaypointCost = 100;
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
        public Observation Observation { get; } = new()
        {
            Width = 1280, Height = 720,
            MapResource = new() { PackId = 1, MapId = 11, FieldVisible = true, Catalyst = 10,
                Packs = [Pack(1)], Maps = [new() { MapId = 11, Normal = 1 }], Skills = [Skill(Research), Skill(Absorb)] }
        };
        public MapResourceState Map => Observation.MapResource!;
        public IRoutineSession Session { get; private set; } = null!;
        private long now;

        public void Start(MapResourceSettings? options = null, int frames = 1)
        {
            if (Map.Maps.Any(m => m.MapId == Map.MapId && m.IsHuntingGround))
                Show("map.hunt.exit:" + Map.MapId);
            else Show("map.skills", "map.packs", "map.open");
            Session = new MapResourceRoutine(options ?? new()).CreateSession(Observation, new() { StableFrames = frames });
        }
        public void Show(params string[] keys)
        {
            Observation.Ui.Clear();
            foreach (var key in keys) Observation.Ui[key] = new() { Clickable = true, X = 640, Y = 360 };
        }
        private InputCommand? Tick(int ms = 100)
        {
            Observation.Sequence++;
            var snapshot = WireJson.Decode(WireJson.Encode(new() { Type = "snapshot", State = Observation })).State!;
            return Session.Advance(now += ms, snapshot);
        }
        public void Wait(int ms = 100)
        {
            if (Tick(ms) is { } command) throw new InvalidOperationException("意外输入 " + command.Target);
        }
        public InputCommand Expect(string key, bool interrupted = false)
        {
            var command = Tick();
            Assert(command?.Target == key, $"预期 {key}，实际 {command?.Target}，{Session.Status.Message}");
            Session.ActionCompleted(Observation.Sequence, interrupted);
            return command!;
        }
        public void Cast(int kind, bool interrupted = false)
        {
            Expect("map.skills");
            Map.SkillsOpen = true;
            Map.ListedCharacters = [kind];
            Show("map.skill:" + kind);
            Wait(); Expect("map.skill:" + kind, interrupted);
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
