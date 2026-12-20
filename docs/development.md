# 开发与构建

[项目首页](../README.md) · [配置参考](settings.md) · [游戏状态与输入](game-state.md) · [游戏版本适配](probe-adaptation.md) · [文档维护规约](documentation.md)

## 开发环境

在 Windows x64 上使用 [global.json](../global.json) 指定的 .NET 10 SDK。以下命令从仓库根目录用 PowerShell 执行。插件目标为 Unity Mono 和 `netstandard2.1`，离线测试与构建工具使用 `net10.0`。

| 目标 | 准备 |
|---|---|
| 运行离线测试 | .NET SDK 和测试项目的 NuGet 依赖，无需启动或安装游戏 |
| 在 IDE 中编译插件 | 本机游戏客户端提供的 Managed 程序集，BepInEx 编译引用和本地游戏路径 |
| 构建发行包 | 目标客户端、.NET SDK、可用的 BepInEx 发行压缩包。首次构建按需下载并校验 SHA-256 |

### 配置本机游戏目录

本地配置文件受 Git 忽略。在文件不存在时从[示例](../Directory.Build.local.props.example)创建。

```powershell
if (-not (Test-Path -LiteralPath 'Directory.Build.local.props')) {
    Copy-Item -LiteralPath 'Directory.Build.local.props.example' -Destination 'Directory.Build.local.props'
}
```

把 `GameDirectory` 填为包含 `BrownDust II.exe` 的目录，确认存在 `BrownDust II_Data/Managed/Assembly-CSharp.dll`。仅需构建一次时也可通过 `--game-directory` 传入游戏根目录。

使用 IDE 时，先准备 [BepInEx 编译引用](../src/Bd2Vacuum/Bd2Vacuum.csproj)并还原项目。

```powershell
dotnet run --project tools/Bd2Vacuum.Build -- --prepare-dependencies
dotnet restore Bd2Vacuum.slnx
```

## 构建发行包

```powershell
dotnet run --project tools/Bd2Vacuum.Build -- --test
```

[构建工具](../tools/Bd2Vacuum.Build/Program.cs) 读取目标游戏程序集的 MVID，写入插件，编译后核对程序集版本、BepInEx 插件声明和内嵌 MVID。`--test` 使用编译出的插件 DLL 运行测试。直接编译项目仅用于编译检查，发行请使用构建工具。

成功构建的发行包默认输出到 `artifacts/publish/{插件版本}-win-x64/`。普通构建可通过 `--output-directory` 指定输出目录。构建过程不会启动游戏或安装插件。

| 发行目录内的路径 | 用途 |
|---|---|
| `BepInEx_win_x64_5.4.23.6.zip` | 首次安装加载器时解压到游戏根目录 |
| `BepInEx/plugins/Bd2Vacuum/Bd2Vacuum.dll` | 游戏内加载的插件 |
| `BepInEx/plugins/Bd2Vacuum/game-mvid.txt` | 标明构建对应的游戏程序集，运行时校验值内嵌于 DLL |
| 同目录的 `LICENSE`、`THIRD_PARTY_NOTICES.md` 和 `licenses/` | 项目和随包组件的许可文件 |

安装时复制完整插件文件夹，详见[首次安装](usage.md#首次安装)。

### Agent 构建与中间产物

```powershell
$env:TEMP = $env:TMP = Join-Path (Get-Location) 'artifacts/agent/tmp'
New-Item -ItemType Directory -Force -Path $env:TEMP | Out-Null
dotnet run --project tools/Bd2Vacuum.Build -- --agent --test
```

发行目录为 `artifacts/builds/{插件版本}/`。调试符号、临时工程和测试材料位于 `artifacts/agent/`。`--agent` 和 `--output-directory` 互斥。

## 编译与测试

```powershell
dotnet run --project tests/Bd2Vacuum.Tests -c Release
dotnet run --project tests/Bd2Vacuum.Tests -c Release -- --measure
```

离线测试可独立编译任务代码，完整构建的测试直接引用刚生成的插件 DLL。可选的 `--measure` 使用固定规模的合成输入测量路线搜索和材料预估。游戏内的实际帧耗、中文显示、覆盖层下点击、失焦和输入释放需要在匹配客户端由用户验证。

## 模块职责

- [Plugin.cs](../src/Bd2Vacuum/Plugin.cs) 管理启动校验、生命周期、热键、调度、配置和日志。任务执行时通常每 100 毫秒决策一次，钓鱼每 40 毫秒一次。模拟输入按游戏帧推进。
- [Tasks](../src/Bd2Vacuum/Tasks/) 包含会话、业务值和纯数据规划。[TaskRunner](../src/Bd2Vacuum/Tasks/TaskRunner.cs) 保证同一时刻最多有一个未完成动作，按后续帧确认。地图搜索和装备预估在后台读取已提取的 C# 数据，按条件复用结果，过期任务取消。
- [Game](../src/Bd2Vacuum/Game/) 在 Unity 主线程访问游戏对象、定位控件和执行通用模拟输入。游戏版本变化遵循[适配 SOP](probe-adaptation.md)。
- [UI](../src/Bd2Vacuum/UI/) 负责 IMGUI 界面。[表格](../src/Bd2Vacuum/UI/Tables.cs)中的表头与各行共用列坐标。左栏按 `TaskOrder` 排列，用 `TaskKind` 标识选中的任务。开始、排序、保存和测试操作提交到 Update。面板内真实点击和拖动通过游戏输入适配器隔离，虚拟指针仍交给游戏 UI。

## 扩展任务

实现 [IRoutine 和 IRoutineSession](../src/Bd2Vacuum/Tasks/Routine.cs)，提供启动条件、会话推进和动作结果确认。按任务在 [GameReader.Read](../src/Bd2Vacuum/Game/GameReader.cs) 中读取必要状态，在 `TaskKind`、[Plugin](../src/Bd2Vacuum/Plugin.cs) 和左栏中注册任务，验证任务顺序和配置加载，在 UI 中实现看板与配置。参数由 [AppSettings](../src/Bd2Vacuum/Tasks/AppSettings.cs) 统一保存，编辑草稿与执行参数分离。使用的混淆成员须登记在[名称与含义](probe-symbols.md)。

## 列表拖动与输入确认

控制台的左栏排序和章节优先级共用 [ListReorder](../src/Bd2Vacuum/Tasks/ListReorder.cs)。插入线按移除原条目前的间隙绘制，实际插入使用移除后的目标下标。章节自动滚动在绘制视区前更新偏移。左栏排序直接保存，章节排序写入编辑草稿。

游戏控件的位置、拖动接收者和动作完成条件见[控件标识与坐标](game-state.md#控件标识与坐标)及[动作确认](game-state.md#动作确认)。

[GameReader.Scroll](../src/Bd2Vacuum/Game/GameReader.Scroll.cs) 统一处理章节、分类、天赋列表及装备配方的拖动。Unity 的拖动接收者可以是滚动容器自身，也可以是通过 `EventTrigger` 把拖动开始、移动和结束事件转发给同一容器的条目。观测与执行共用选点逻辑，按下前核对接收者，抬起时核对 `pointerDrag` 和 `dragging`。任务独立确认列表位移，不能仅凭池化条目消失判定滚动成功。地图任务的拖动中断后按新快照重新定位，消耗类点击仍需等待实际结果。

## 钓鱼与条件输入

[FishingRoutine](../src/Bd2Vacuum/Tasks/FishingRoutine.cs) 按钓场编号限定会话范围。任务按入水确认统计竿数，在渔获或升级弹窗中以鱼篓数量增量确认收获。完成判断在结算和升级弹窗处理后执行。任务决定蓄力目标、允许的判定区、区内随机落点和按住时限。同一次收线的条件按键超时重试时保留原落点。

任务按整条蓄力条的上下限抽取截断正态分布目标，均值为区间中点，标准差为区间宽度的四分之一。抛竿被上一竿结算弹窗打断时复用目标。插件仅对当前钓场的长按组件提供虚拟空格输入。游戏检查松键时读取当前蓄力值，达到目标或越过峰值开始回落时报告松键。提竿通过按钮点击完成。

[商店观测](../src/Bd2Vacuum/Game/GameReader.FishingSale.cs) 在商店遮住钓场时继续读取鱼篓和商店出售页。任务依次点击“一键出售”和“全选”，由游戏筛选可售鱼。插件读取全选标志并用 `HasSellItem` 统计实际勾选数。商店与背包共用 `AvatarFishingSellConfirmPopupUI`，仅处理本任务从钓场打开的商店。确认命令只发一次，核对库存减少量后关闭商店，返回钓场更新计数基准。

提竿读取 `FishingHookWaiter._sliderGauge`，按 `1 - normalizedValue` 计算已过进度。每次进入咬钩阶段随机选择 25%～50% 的提竿目标。收线瞄准弱点时，用指针到区内目标的距离除以速度估算抵达时间，给同一次按键留出覆盖目标的时间，减少松键和重发之间的空档。

渔获、升级和耐力提示的关闭条件由插件只读查询 `UIBase.CanCloseUI()`，同时检查点击位置和接收者。Unity 分发点击后仍需确认业务结果。任务持续核对窗口和控件，窗口仍在且持续可操作时才再次点击。窗口消失、按钮消失和按钮暂时不可用分别处理。提竿成功时游戏先关闭咬钩计时条，再等待服务器响应，因此以计时条是否可见约束重试。抛竿结果不明时禁止重发。

收线计时结束后，游戏可能先回到 `None`，随后才处理末次耐力更新。该请求没有加载遮罩，回调完成前仍在请求队列中。未钓获时，任务等待队列清空和抛竿控件稳定，插件在按下前复查队列。仅通过 `MessagePopupUI._textMessage` 的错误号和窗口名匹配本竿耐力提示，通过 `_buttonOK` 确认。按钮抬起前再次匹配，其他通用提示不代为处理。

[GameReader.Fishing](../src/Bd2Vacuum/Game/GameReader.Fishing.cs) 从当前钓鱼界面和管理器读取阶段、鱼篓、浮漂与判定条。技能碰撞区的检查顺序与游戏一致。游戏读取空格键时，将当前指针矩形中心转换到对应判定区的局部坐标，再按本帧区域宽度计算比例。黄色弱点使用任务指定的暴击区上下限和目标，默认 35%～75%。普通区、咬击和恢复标记使用各自区域的 35%～75%。插件不执行游戏命中、提竿或结算回调。

[UnityInput.Fishing](../src/Bd2Vacuum/Game/UnityInput.Fishing.cs) 通过 Harmony 将抛竿与收线的空格读取接入虚拟键盘。核对 `gamfs.HoldInputBinder.Update()` 中 `Input.GetKeyDown(KeyCode)` 和 `Input.GetKeyUp(KeyCode)` 各一处，核对[收线更新方法](probe-symbols.md#自动钓鱼)中 `Input.GetKeyDown(KeyCode)` 一处。输入中断后，原长按组件下次读键时收到一次松键。后台蓄力、咬钩窗口、各类技能碰撞和停止时松开输入需要游戏内验证。

## 地图资源与移动

### 章节来源与场景数据

选中“地图资源”时按需采集下列数据。相关字段见[地图资源与页面状态](game-state.md#地图资源与页面状态)。

| 插件入口 | 数据来源与用途 |
|---|---|
| [GameReader.MapResource](../src/Bd2Vacuum/Game/GameReader.MapResource.cs) | 遍历游戏章节表，过滤隐藏、未开放及不在有效期的活动章节，保留主线、大师、角色和活动章节。读取周奖励缓存和当前分类绑定的条目顺序 |
| [GameReader.MapObjects](../src/Bd2Vacuum/Game/GameReader.MapObjects.cs) | 按章缓存地图布置和狩猎场标记，每次观测重新核对已取记录、刷新时间和场景对象 |
| [GameReader.MapTalents](../src/Bd2Vacuum/Game/GameReader.MapTalents.cs) | 读取角色、技能组、天赋等阶与经验、可用性、次数、探查效果及自用天赋菜单 |
| [GameReader.MapTravel](../src/Bd2Vacuum/Game/GameReader.MapTravel.cs) | 区分角色位置、地图预览页和移动弹窗目的地，定位狩猎图出口和固定传送阵 |
| [GameReader.MapRoutes](../src/Bd2Vacuum/Game/GameReader.MapRoutes.cs) | 按任务条件解析有向出口，核对场景出口和传送阵，测量导航路径 |

地图资源的章节勾选和章节排序使用章节内部 ID。切换章节时，先核对分类绑定的完整顺序，再从已渲染条目判断拖动方向和点击目标。列表只渲染部分卡片时，不能据此删减章节。编译章节标签需要游戏自带的 `TheraBytes.BetterUi.Runtime` 引用。

### 章节和技能调度

任务由 [MapResourcePlanner](../src/Bd2Vacuum/Tasks/MapResourcePlanner.cs) 按每次观测核算次数、检查资源并选择天赋。[MapResourceRoutine](../src/Bd2Vacuum/Tasks/MapResourceRoutine.cs) 创建会话时固定已启用章节的顺序和跨章制伏开关。看板和执行逻辑共用判定。吸取总上限大于零且各组剩余次数均为零时，默认在本章处理完毕后停止切章。本章的路线规划和技能选择始终按各自剩余次数判断。临时禁用、天赋药不足或未读取到吸取天赋时，不据此判断次数耗尽。

制伏、吸取和召集按天赋类型筛选可用、次数未耗尽且天赋药足够的角色，依次按等阶升序、本阶经验未满优先、本阶经验降序、角色 ID 升序选人。插件从累计经验 `TalentExp` 中扣除较低各阶的 `NeedExp`，保留本阶溢出的经验。任务以 `Exp < NeedExp` 判定本阶经验未满。临时角色和满阶角色没有可增长的本阶经验条，仍可参与选人。

探查按等阶降序、角色 ID 升序选人。需要探查时，先预留所选探查角色的天赋药，确认余量够至少一名角色吸取，才施放探查。探查生效后按最新观测选择吸取角色。

仅本轮保留已检查地图和未到达统计。消耗类动作等待新观测，探查需生效，其他收取需同时看到同组使用次数增加、对应目标减少和结算结束。章节筛选只考虑吸取及制伏。本章的其他地图仅在 `Summon > 0` 且召集可用时才因奖励怪加入路线。同图多只奖励怪按一次召集规划。已确认有奖励怪而场景尚未激活、没有其他天赋可先执行时，最多等待 1 秒且不超过确认超时的一半。施放仍要求 `ActiveSummon > 0`。

插件按游戏的狩猎场判定标记各地图，仅在实际所在地图是狩猎图时提供场景小地图的离开按钮。任务跳过狩猎图目标，若落在狩猎图先离开，确认切图后从实际落点重新规划。在待收取的普通地图优先制伏。进图时若怪物余量非零或未知、制伏可用但场景目标尚未出现，最多等待 1 秒，且不超过动作确认超时的一半。只按场景实际可制伏目标施放。

### 章节连接图与路线选择

进章后插件按 `MapTable.GateId` 确定出口所属地图，按 `ShowQuestId`、路障和收集条件过滤，依据 `PositionQuestId` 在 `BeforeMapId` 和 `AfterMapId` 中选择目的地。当前地图还要核对实际启用的出口和碰撞体。场景对象表提供其他地图的出口和阵点坐标，无需逐图加载。地图预览页只用于定位控件。

[MapRoutePlanner](../src/Bd2Vacuum/Tasks/MapRoutePlanner.cs) 在入图路段、已收集地图集合和剩余次数组成的状态空间上执行 Dijkstra 搜索。每个路段由起点、落点和出口编号标识，出口编号为 0 表示固定阵。同一对地图之间的不同出口分别参与搜索。技能次数按组去重，付费传送次数按可用金币计算。

规划器优先覆盖更多目标。覆盖数量相同时，依次比较切图次数、距离未知的路段数、预计步行与阵点操作时间、付费传送次数，取较小者。单次搜索最多保留 16000 个状态，达到上限时选已找到的最佳路线。任务每次只执行第一段，到达后重新计算。

| 估算项 | 数据来源与算法 |
|---|---|
| 当前地图 | 插件用独立的 `NavMeshPath` 计算完整路径，累加相邻拐点的距离 |
| 其他地图 | 用已知落点到出口或阵点的直线距离估算。缺少落点且反向出口唯一时，以该出口位置估算。缺少必要坐标时标记距离未知 |
| 步行与传送 | 步行时间为距离除以移动速度，固定阵交互和选择落点计入两次按住时间。加载只计切图次数，不使用历史耗时 |

### 移动执行与确认

出发前复核出口、图标、重叠列表和确认弹窗中的目标。点击列表项 5 秒后原项仍可点击且未开始寻路时，退出并重开地图一次。出口图标不可用或自动寻路结束仍未过门时，任务可按当前路径的下一拐点短按虚拟方向键。插件按下前重新核对地图、出口、画面尺寸和方向，切图或失去场景操作条件时提前松键。5 秒没有接近出口则尝试相邻地图的普通寻路。

固定阵交互和付款前核对绑定对象、解锁状态、费用及目标地图。点击落点直接提交，结果未确认时不重发。路线失效时只排除失败路段，同一目的地可改走其他入口。各步骤的确认条件和超时见[地图动作确认](game-state.md#地图资源)。

[地图离线测试](../tests/Bd2Vacuum.Tests/MapResourceTests.cs)通过独立的帧数据，覆盖吸取耗尽后的两种策略、制伏优先、已确认和未知的召集目标、狩猎图落点、滚动定位、固定传送阵和寻路重试。实际游戏中的控件命中、技能动画与切图仍需在匹配的客户端单独验证。

## 装备补缺与预估

`EquipmentCollectionPlanner` 根据稀有度与品质的 4×4 勾选组合计算目标缺口，通过配方产物 ID 匹配收藏，按配置顺序选择角色等级、材料和天赋药足够的配方。统计、预估、批量执行及完成条件共用筛选后的计划，未选品质不计入目标缺口。

`EquipmentCollectionRoutine` 使用普通数量按钮和制造按钮执行批量制造。装备库存增量达到本批数量且游戏制造结束后才确认，件数上限按实际库存增量累计。列表目标不可点击时，从当前可操作的配方处朝目标拖动，每次最多移动画面高度的四分之一，并确认后续观测中的配方位置变化。

`EquipmentCollectionSettings` 以 16 个布尔字段保存各稀有度的品质目标，另存稀有度顺序、件数上限、结果等待超时、预估分位数和允许期望增耗。配置副本采用记录类型的值复制，保存草稿与运行实例相互独立。缺少品质目标字段时使用默认矩阵。

`EquipmentBatchPolicy` 根据允许增耗预计算 16 个缺口状态的批量，单批最多 10 件。设逐件集齐时间为 T、允许增耗比例为 r，对候选批量 b 计算 E[min(T,b)]，选择满足下式的最大整数批量。

```text
b ≤ (1 + r) × E[min(T,b)]
```

状态仅会保持或转向缺口子集，据此递推装备件数、批次数的期望与各自的分布，两种分布分别以本批件数和一次提交为步长。累计期望装备增耗受 r 约束。执行时按实际资源、容量和运行额度进一步缩小批量。

`EquipmentCostEstimator` 使用同一批量策略，以 32768 份固定种子分层样本分别估算多个配方累计件数、累计制造次数与各材料总消耗的指定分位数，期望值使用策略的状态递推结果。材料按类型与 ID 汇总，同一份件数样本累计各项消耗。看板分别显示剩余制造件数与次数的期望和分位数，并根据收藏缺口更新增耗比例和制造轮数降幅，库存独立刷新。品质状态、当前配方高亮和材料折叠由任务视图维护。
