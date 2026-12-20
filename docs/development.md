# 开发与构建

[返回 README](../README.md) · [使用指南](usage.md) · [通信与任务配置](protocol.md)

本指南覆盖本地编译环境、完整发行包、离线验证和 C# 任务接入。用户操作见[使用指南](usage.md)，报文与配置字段见[通信与任务配置](protocol.md)。

## 开发环境

| 工作 | 所需环境 |
|---|---|
| 构建桌面端、Core 或运行离线测试 | [global.json](../global.json) 指定的 .NET SDK，以及可还原 NuGet 包的环境 |
| 编译游戏内探针 | 上述 SDK、游戏的 Managed DLL、固定版本 BepInEx 编译引用 |
| 发布完整 Windows x64 发行包 | 上述依赖，以及 Visual Studio 或 Build Tools 的“使用 C++ 的桌面开发”工作负载和 Windows SDK |

桌面端目标为 .NET 10，发行时使用 NativeAOT；探针目标为 `netstandard2.1`，运行在游戏的 Unity Mono 中。开发不需要 Unity Editor，也不需要启动游戏。

游戏程序集只用于本机编译引用，不进入发行包。完整引用列表见[探针项目文件](../src/Bd2Vacuum.GameProbe/Bd2Vacuum.GameProbe.csproj)。

## 首次配置与 IDE

1. 将仓库根目录的 [Directory.Build.local.props.example](../Directory.Build.local.props.example) 复制为 `Directory.Build.local.props`。
2. 将其中的 `GameDirectory` 改为本机游戏安装目录的绝对路径。
3. 在仓库根目录准备固定版本依赖并还原项目。

```powershell
dotnet run --project tools/Bd2Vacuum.Build -- --prepare-dependencies
dotnet restore Bd2Vacuum.slnx
```

完成后，在 Rider 或 Visual Studio 中打开或重新加载 `Bd2Vacuum.slnx`。

[Directory.Build.props](../Directory.Build.props) 会导入本地配置，IDE 和命令行共用 `GameDirectory`。本地文件已被 Git 忽略，每位开发者独立填写，不需要环境变量。

`BepInExDirectory` 默认指向 `artifacts/deps/bepinex-5.4.23.6/unpacked`，与构建工具的默认缓存一致。`--prepare-dependencies` 只下载、校验并解压 BepInEx，不读取游戏程序集，不编译探针，也不进行 NativeAOT 发布，因此不需要游戏目录或 MSVC。

只开发桌面端时，可以单独打开或构建 `src/Bd2Vacuum.Gui/Bd2Vacuum.Gui.csproj`，无需配置游戏目录。运行安装功能仍需完整发行包中的 `probe/`。

## 构建发行包

在完成本地配置后运行：

```powershell
dotnet run --project tools/Bd2Vacuum.Build -- --test
```

[构建工具](../tools/Bd2Vacuum.Build/Program.cs)依次准备 BepInEx、编译探针、运行离线测试、发布 Windows x64 NativeAOT 应用，并组装探针包与许可证。默认输出为 `artifacts/publish/{主程序版本}-{插件版本}-{target}/`，当前 `target` 为 `win-x64`。两个版本均读取对应项目的 `Version`。省略 `--test` 可以只构建打包。

| 参数 | 用途 |
|---|---|
| `--prepare-dependencies` | 只准备固定版本 BepInEx 编译引用 |
| `--game-directory "<游戏安装目录>"` | 本次构建临时覆盖本地配置，不修改配置文件 |
| `--output-directory "<发行目录>"` | 指定发行目录，便于当前版本运行时另行打包 |
| `--agent` | 输出到 `artifacts/builds/{主程序版本}-{插件版本}/`，与 `--output-directory` 互斥 |
| `--test` | 在发布前运行离线测试 |

直接使用 `dotnet build` 或 `dotnet msbuild` 时，`-p:GameDirectory` 同样优先于本地配置。

发行包包含桌面应用、原生渲染库、`probe/`、MIT 许可证及第三方声明。探针包记录构建时游戏主程序集的 MVID，安装和启动时校验该值。构建只读取游戏程序集，不安装探针或操作游戏。

BepInEx 包固定为 5.4.23.6 Windows x64，首次下载后校验 SHA-256。依赖版本与许可证见[第三方声明](../THIRD_PARTY_NOTICES.md)。

### Agent 构建与中间产物

Agent 使用 `--agent` 构建。一次性材料和工具链临时文件集中于 `artifacts/agent/`，构建前设置当前进程的临时目录：

```powershell
$agentTemp = Join-Path (Get-Location) 'artifacts/agent/tmp'
New-Item -ItemType Directory -Force -Path $agentTemp | Out-Null
$env:TEMP = $agentTemp
$env:TMP = $agentTemp
dotnet run --project tools/Bd2Vacuum.Build -- --agent --test
```

`--agent` 同时为构建工具及其子进程设置该临时目录，调试符号放入 `artifacts/agent/symbols/`。诊断工程、自检截图、采样日志和验证报告均放在 `artifacts/agent/` 内的独立子目录。

## 版本维护

| 对象 | 维护方式 |
|---|---|
| 桌面程序 | 在 `Bd2Vacuum.Gui.csproj` 的 `Version` 中维护，界面读取实际程序集版本 |
| 游戏内探针 | 独立维护版本，程序集、BepInEx 插件声明和 `hello.PluginVersion` 保持一致 |
| 通信协议 | `ProtocolVersion.Current` 表示通信兼容性，不兼容变更时提升 |
| 游戏程序集 | MVID 用于游戏适配校验 |

主程序与探针独立维护版本，修改对应组件代码时提升其版本。标题区显示“主程序 x.x.x | 插件 x.x.x”，其中插件版本取随包探针版本。探针代码或游戏适配变化时提升探针版本，并核对完整发行包内 DLL 的实际版本。桌面界面、任务决策、预估算法、设置和文档使用现有探针能力时，探针版本保持不变。

安装区比较随包探针与磁盘已安装探针的版本，当前加载版本从运行中探针的 `hello` 读取并显示在 Debug 中。项目不定义最低探针版本。维护规则见 [AGENTS.md](../AGENTS.md#版本维护)。

## 编译与测试

使用本地配置编译整个解决方案：

```powershell
dotnet build Bd2Vacuum.slnx -c Release
```

单独运行离线测试：

```powershell
dotnet run --project tests/Bd2Vacuum.Tests -c Release
```

测试覆盖状态转移、观测确认、点击中断重试、输入释放、命名管道、装备四品质收藏缺口与配方匹配、批量制造确认、次数和材料预估、地图资源调度与寻路、钓鱼判定与结算，以及安装器的文件写入范围。测试使用离线观测。

可对包含点击按住期间出现遮罩的会话日志进行离线回放：

```powershell
dotnet run --project tests/Bd2Vacuum.Tests -c Release -- --trace "<会话 JSONL>"
```

发行程序支持独立 GUI 自检，输出放入 `artifacts/agent/` 下的独立目录。使用已生成的 Agent 构建包：

```powershell
$mainVersion = dotnet msbuild src/Bd2Vacuum.Gui/Bd2Vacuum.Gui.csproj -nologo -getProperty:Version
$probeVersion = dotnet msbuild src/Bd2Vacuum.GameProbe/Bd2Vacuum.GameProbe.csproj -nologo -getProperty:Version
$checkDirectory = Join-Path 'artifacts/agent' ('gui-check-' + [guid]::NewGuid().ToString('N'))
& "./artifacts/builds/$mainVersion-$probeVersion/Bd2Vacuum.exe" --self-test $checkDirectory
```

自检使用隔离命名管道和临时配置，检查任务面板、可选配置页、参数绑定与统一保存、主线业务图、交互配色、内存历史上限和日志开关的即时启停，不连接真实游戏或发送游戏点击。

涉及输入或任务逻辑的修改，还应在用户授权下验证真实游戏中的剧情、直接开战、战前剧情、自动战斗、结算和奖励流程。后台及遮挡场景、暂停、停止和异常断连的输入释放也需要实际验证；离线测试不能替代这些行为检查。

## 模块职责

| 路径 | 职责 |
|---|---|
| [src/Bd2Vacuum.Gui](../src/Bd2Vacuum.Gui/) | Avalonia 界面、任务看板与设置页、版本展示和报文观测 |
| [src/Bd2Vacuum.Core](../src/Bd2Vacuum.Core/) | C# 内置任务、执行器、统一配置、协议客户端和安装器 |
| [src/Bd2Vacuum.GameProbe](../src/Bd2Vacuum.GameProbe/) | Unity 主线程上的状态读取、控件定位、通用模拟输入和管道服务 |
| [src/Shared](../src/Shared/) | 桌面端与探针共享的协议模型 |
| [tests/Bd2Vacuum.Tests](../tests/Bd2Vacuum.Tests/) | 独立状态机、协议与安装测试 |
| [tools/Bd2Vacuum.Build](../tools/Bd2Vacuum.Build/) | 固定依赖准备、编译、NativeAOT 发布和打包 |
| [tools/Clear-CommunicationLogs.ps1](../tools/Clear-CommunicationLogs.ps1) | 通信日志清理与 `-WhatIf` 预览 |

桌面端使用 System.Text.Json 源生成、显式任务注册和编译绑定保持 NativeAOT 兼容。探针使用游戏自带 Newtonsoft.Json，不把桌面端的 .NET 运行时注入游戏。

## 扩展任务

### 任务与执行会话

任务接口见 [Routine.cs](../src/Bd2Vacuum.Core/Routine.cs)。实现 `IRoutine`，声明名称、`Watch` 订阅和启动校验，通过 `CreateSession` 创建独立的 `IRoutineSession`。会话读取强类型观测、决定动作并保存运行进度；状态机形式的任务可以复用 `RoutineMachine` 的状态转移、稳定观测、动作确认和中断重试。

### 看板与配置页

在 [MainViewModel](../src/Bd2Vacuum.Gui/MainViewModel.cs) 中显式注册 `RoutineItem`，提供任务工厂、专属面板模型及可选的配置对象，通过编译的 `DataTemplate` 关联任务视图。任务面板自行决定布局，流程图由需要它的任务维护展示阶段和连线。提供配置对象的任务在“任务设置”中拥有专用子页。

配置页由任务实现。参数统一纳入 `AppSettings`，通过主界面的保存入口校验并写入 `settings.json`，新类型会由已有 JSON 源生成上下文收集。以 `ExecutionSettings` 保存通用执行参数，专用参数使用任务自己的强类型对象。每次执行复制参数，启动后的配置修改在下一次执行时生效。

`CommonSettingsView` 通过编译绑定展示 `ExecutionDraft` 和应用级通信日志开关。`AppSettings.WriteTrafficLog` 的保存时机与任务参数相同，文件记录的启停则立即生效。

### 桌面端与探针边界

主线进度、章节难度范围和战败判断属于 `MainStoryRoutine`。统一执行器负责输入生命周期、观测中断和暂停时钟，任务会话负责自身业务约束。所需数据组或控件尚未接入时，同时扩展共享模型和探针读取。流程决策留在桌面端，协议细节见[通信与任务配置](protocol.md)。

## 列表拖动与输入确认

[GameReader.Scroll](../src/Bd2Vacuum.GameProbe/GameReader.Scroll.cs) 统一处理章节、分类、天赋列表及装备配方的拖动。Unity 的拖动接收者可以是滚动容器自身，也可以是通过 `EventTrigger` 把拖动开始、移动和结束事件转发给同一容器的条目。观测与执行共用选点逻辑，按下前核对接收者，抬起时核对 `pointerDrag` 和 `dragging`。桌面端独立确认列表位移，不能仅凭池化条目消失判定滚动成功。地图任务的拖动中断后按新快照重新定位，消耗类点击仍需等待实际结果。

## 钓鱼与条件输入

[FishingRoutine](../src/Bd2Vacuum.Core/FishingRoutine.cs) 按钓场编号限定会话范围。任务按入水确认统计竿数，在渔获或升级弹窗中以鱼篓数量增量确认收获。完成判断在结算和升级弹窗处理后执行。桌面端决定蓄力目标、允许的判定区、区内随机落点和按住时限。同一次收线的条件按键超时重试时保留原落点。

桌面端按整条蓄力条的上下限抽取截断正态分布目标，均值为区间中点，标准差为区间宽度的四分之一。抛竿被上一竿结算弹窗打断时复用目标。探针仅对当前钓场的长按组件提供虚拟空格输入。游戏检查松键时读取当前蓄力值，达到目标或越过峰值开始回落时报告松键。提竿通过按钮点击完成。

[商店观测](../src/Bd2Vacuum.GameProbe/GameReader.FishingSale.cs) 在商店遮住钓场时继续读取鱼篓和商店出售页。桌面端依次点击“一键出售”和“全选”，由游戏筛选可售鱼。探针读取全选标志并用 `HasSellItem` 统计实际勾选数。商店与背包共用 `AvatarFishingSellConfirmPopupUI`，仅处理本任务从钓场打开的商店。确认命令只发一次，核对库存减少量后关闭商店，返回钓场更新计数基准。

提竿读取 `FishingHookWaiter._sliderGauge`，按 `1 - normalizedValue` 计算已过进度。每次进入咬钩阶段随机选择 25%～50% 的提竿目标。收线瞄准弱点时，用指针到区内目标的距离除以速度估算抵达时间，给同一次按键留出覆盖目标的时间，减少松键和重发之间的空档。

渔获、升级和耐力提示的关闭条件由探针只读查询 `UIBase.CanCloseUI()`，同时检查点击位置和接收者。成功回执表示 Unity 已分发点击。桌面端持续核对窗口和控件，窗口仍在且持续可操作时才再次点击。窗口消失、按钮消失和按钮暂时不可用分别处理。提竿成功时游戏先关闭咬钩计时条，再等待服务器响应，因此以计时条是否可见约束重试。抛竿结果不明时禁止重发。

收线计时结束后，游戏可能先回到 `None`，随后才处理末次耐力更新。该请求没有加载遮罩，回调完成前仍在请求队列中。未钓获时，桌面端等待队列清空和抛竿控件稳定，探针在按下前复查队列。仅通过 `MessagePopupUI._textMessage` 的错误号和窗口名匹配本竿耐力提示，通过 `_buttonOK` 确认。按钮抬起前再次匹配，其他通用提示不代为处理。

[GameReader.Fishing](../src/Bd2Vacuum.GameProbe/GameReader.Fishing.cs) 从当前钓鱼界面和管理器读取阶段、鱼篓、浮漂与判定条。技能碰撞区的检查顺序与游戏一致。游戏读取空格键时，将当前指针矩形中心转换到对应判定区的局部坐标，再按本帧区域宽度计算比例。黄色弱点使用桌面端指定的暴击区上下限和目标，默认 35%～75%。普通区、咬击和恢复标记使用各自区域的 35%～75%。探针不执行游戏命中、提竿或结算回调。

[UnityInput.Fishing](../src/Bd2Vacuum.GameProbe/UnityInput.Fishing.cs) 通过 Harmony 将抛竿与收线的空格读取接入虚拟键盘。核对 `gamfs.HoldInputBinder.Update()` 中 `Input.GetKeyDown(KeyCode)` 和 `Input.GetKeyUp(KeyCode)` 各一处，核对[收线更新方法](probe-symbols.md#自动钓鱼)中 `Input.GetKeyDown(KeyCode)` 一处。输入中断后，原长按组件下次读键时收到一次松键。后台蓄力、咬钩窗口、各类技能碰撞和停止时松开输入需要游戏内验证。

## 地图资源与移动

### 章节来源与场景数据

地图任务只在订阅 `mapResource` 时采集下列数据。相关字段见[地图资源与页面状态](protocol.md#地图资源与页面状态)。

| 探针入口 | 数据来源与用途 |
|---|---|
| [GameReader.MapResource](../src/Bd2Vacuum.GameProbe/GameReader.MapResource.cs) | 遍历游戏章节表，过滤隐藏、未开放及不在有效期的活动章节，保留主线、大师、角色和活动章节。读取周奖励缓存和当前分类绑定的条目顺序 |
| [GameReader.MapObjects](../src/Bd2Vacuum.GameProbe/GameReader.MapObjects.cs) | 按章缓存地图布置和狩猎场标记，每次观测重新核对已取记录、刷新时间和场景对象 |
| [GameReader.MapTalents](../src/Bd2Vacuum.GameProbe/GameReader.MapTalents.cs) | 读取角色、技能组、天赋等阶与经验、可用性、次数、探查效果及自用天赋菜单 |
| [GameReader.MapTravel](../src/Bd2Vacuum.GameProbe/GameReader.MapTravel.cs) | 区分角色位置、地图预览页和移动弹窗目的地，定位狩猎图出口和固定传送阵 |
| [GameReader.MapRoutes](../src/Bd2Vacuum.GameProbe/GameReader.MapRoutes.cs) | 按任务条件解析有向出口，核对场景出口和传送阵，测量导航路径 |

章节设置与任务排序使用章节内部 ID。切换章节时，先核对分类绑定的完整顺序，再从已渲染条目判断拖动方向和点击目标。列表只渲染部分卡片时，不能据此删减章节。编译章节标签需要游戏自带的 `TheraBytes.BetterUi.Runtime` 引用。

### 章节和技能调度

桌面端由 [MapResourcePlanner](../src/Bd2Vacuum.Core/MapResourcePlanner.cs) 按每次观测核算次数、检查资源并选择天赋。[MapResourceRoutine](../src/Bd2Vacuum.Core/MapResourceRoutine.cs) 创建会话时固定已启用章节的顺序和跨章制伏开关。看板和执行逻辑共用判定。吸取总上限大于零且各组剩余次数均为零时，默认在本章处理完毕后停止切章。本章的路线规划和技能选择始终按各自剩余次数判断。临时禁用、天赋药不足或未读取到吸取天赋时，不据此判断次数耗尽。

制伏、吸取和召集按天赋类型筛选可用、次数未耗尽且天赋药足够的角色，依次按等阶升序、本阶经验未满优先、本阶经验降序、角色 ID 升序选人。探针从累计经验 `TalentExp` 中扣除较低各阶的 `NeedExp`，保留本阶溢出的经验。桌面端以 `Exp < NeedExp` 判定本阶经验未满。临时角色和满阶角色没有可增长的本阶经验条，仍可参与选人。

探查按等阶降序、角色 ID 升序选人。需要探查时，先预留所选探查角色的天赋药，确认余量够至少一名角色吸取，才施放探查。探查生效后按最新观测选择吸取角色。

仅本轮保留已检查地图和未到达统计。消耗类动作等待新观测，探查需生效，其他收取需同时看到同组使用次数增加、对应目标减少和结算结束。章节筛选只考虑吸取及制伏。本章的其他地图仅在 `Summon > 0` 且召集可用时才因奖励怪加入路线。同图多只奖励怪按一次召集规划。已确认有奖励怪而场景尚未激活、没有其他天赋可先执行时，最多等待 1 秒且不超过确认超时的一半。施放仍要求 `ActiveSummon > 0`。

探针按游戏的狩猎场判定标记各地图，仅在实际所在地图是狩猎图时提供场景小地图的离开按钮。桌面端跳过狩猎图目标，若落在狩猎图先离开，确认切图后从实际落点重新规划。在待收取的普通地图优先制伏。进图时若怪物余量非零或未知、制伏可用但场景目标尚未出现，最多等待 1 秒，且不超过动作确认超时的一半。只按场景实际可制伏目标施放。

### 章节连接图与路线选择

进章后探针按 `MapTable.GateId` 确定出口所属地图，按 `ShowQuestId`、路障和收集条件过滤，依据 `PositionQuestId` 在 `BeforeMapId` 和 `AfterMapId` 中选择目的地。当前地图还要核对实际启用的出口和碰撞体。场景对象表提供其他地图的出口和阵点坐标，无需逐图加载。地图预览页只用于定位控件。

[MapRoutePlanner](../src/Bd2Vacuum.Core/MapRoutePlanner.cs) 在入图路段、已收集地图集合和剩余次数组成的状态空间上执行 Dijkstra 搜索。每个路段由起点、落点和出口编号标识，出口编号为 0 表示固定阵。同一对地图之间的不同出口分别参与搜索。技能次数按组去重，付费传送次数按可用金币计算。

规划器优先覆盖更多目标。覆盖数量相同时，依次比较切图次数、距离未知的路段数、预计步行与阵点操作时间、付费传送次数，取较小者。单次搜索最多保留 16000 个状态，达到上限时选已找到的最佳路线。桌面端每次只执行第一段，到达后重新计算。

| 估算项 | 数据来源与算法 |
|---|---|
| 当前地图 | 探针用独立的 `NavMeshPath` 计算完整路径，累加相邻拐点的距离 |
| 其他地图 | 用已知落点到出口或阵点的直线距离估算。缺少落点且反向出口唯一时，以该出口位置估算。缺少必要坐标时标记距离未知 |
| 步行与传送 | 步行时间为距离除以移动速度，固定阵交互和选择落点计入两次按住时间。加载只计切图次数，不使用历史耗时 |

### 移动执行与确认

出发前复核出口、图标、重叠列表和确认弹窗中的目标。点击列表项 5 秒后原项仍可点击且未开始寻路时，退出并重开地图一次。出口图标不可用或自动寻路结束仍未过门时，桌面端可按当前路径的下一拐点短按虚拟方向键。探针按下前重新核对地图、出口、画面尺寸和方向，切图或失去场景操作条件时提前松键。5 秒没有接近出口则尝试相邻地图的普通寻路。

固定阵交互和付款前核对绑定对象、解锁状态、费用及目标地图。点击落点直接提交，结果未确认时不重发。路线失效时只排除失败路段，同一目的地可改走其他入口。探针未提供 `routesReady` 字段时，桌面端通过预览页定位目标。各步骤的确认条件和超时见[地图任务配置](protocol.md#收取地图资源)。

[地图离线测试](../tests/Bd2Vacuum.Tests/MapResourceTests.cs)通过协议往返构造独立观测，覆盖吸取耗尽后的两种策略、制伏优先、已确认和未知的召集目标、狩猎图落点、滚动定位、固定传送阵和寻路重试。界面自检验证章节显示编号、全选与全不选、拖动排序、边缘滚动、取消拖动、跨章制伏开关的保存和看板刷新。实际游戏中的控件命中、技能动画与切图仍需在匹配的客户端单独验证。

## 装备补缺与预估

`EquipmentCollectionPlanner` 根据稀有度与品质的 4×4 勾选组合计算目标缺口，通过配方产物 ID 匹配收藏，按配置顺序选择角色等级、材料和天赋药足够的配方。统计、预估、批量执行及完成条件共用筛选后的计划，未选品质不计入目标缺口。

`EquipmentCollectionRoutine` 使用普通数量按钮和制造按钮执行批量制造。装备库存增量达到本批数量且游戏制造结束后才确认；件数上限按实际库存增量累计。列表目标不可点击时，从当前可操作的配方处朝目标拖动，每次最多移动画面高度的四分之一，并确认后续观测中的配方位置变化。

`EquipmentCollectionSettings` 以 16 个布尔字段保存各稀有度的品质目标，另存稀有度顺序、件数上限、结果等待超时、预估分位数和允许期望增耗。配置副本采用记录类型的值复制，保存草稿与运行实例相互独立。缺少品质目标字段时使用默认矩阵。

`EquipmentBatchPolicy` 根据允许增耗预计算 16 个缺口状态的批量，单批最多 10 件。设逐件集齐时间为 T、允许增耗比例为 r，对候选批量 b 计算 E[min(T,b)]，选择满足以下条件的最大整数：

```text
b ≤ (1 + r) × E[min(T,b)]
```

状态仅会保持或转向缺口子集，据此递推装备件数、批次数的期望与各自的分布；两种分布分别以本批件数和一次提交为步长。累计期望装备增耗受 r 约束。执行时按实际资源、容量和运行额度进一步缩小批量。

`EquipmentCostEstimator` 使用同一批量策略，以 32768 份固定种子分层样本分别估算多个配方累计件数、累计制造次数与各材料总消耗的指定分位数，期望值使用策略的状态递推结果。材料按类型与 ID 汇总，同一份件数样本累计各项消耗。看板分别显示剩余制造件数与次数的期望和分位数，并根据收藏缺口更新增耗比例和制造轮数降幅，库存独立刷新。品质状态、当前配方高亮和材料折叠由任务视图维护。

## 通信历史与文件记录

`TrafficHistory` 在锁内维护最近 300 条、原始 JSON 文本最多 16 MiB 的内存窗口，文本大小按 UTF-16 字符数计算。历史列表在窗口变化且未暂停显示时同步；暂停只冻结界面，后台窗口继续更新。

`AppSettings.WriteTrafficLog` 默认关闭。`MainViewModel` 在连接或保存配置时决定是否创建记录文件，在关闭开关、断连和应用关闭时释放文件。开关由设置页控制，启停不受构建配置影响。文件格式与路径见[通信与任务配置](protocol.md#输入记录与日志)。

## 仓库文件

源码、任务、配置模板、文档和许可证进入版本控制。[.gitignore](../.gitignore) 排除本地游戏目录配置、IDE 状态和构建产物。依赖位于 `artifacts/deps/`，常规发行包位于 `artifacts/publish/`，Agent 构建包位于 `artifacts/builds/`，Agent 中间产物及自检输出位于 `artifacts/agent/`。应用配置及用户开启的通信日志使用系统用户数据目录。
