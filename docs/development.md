# 开发与构建

[项目首页](../README.md) · [配置参考](settings.md) · [游戏状态与输入](game-state.md) · [游戏版本适配](probe-adaptation.md) · [文档维护规约](documentation.md)

[本地开发](#本地开发) · [业务包与备份](#业务包与备份) · [构建发行包](#构建发行包) · [发布到 GitHub](#发布到-github) · [编译与测试](#编译与测试) · [维护战术教材攻略](#维护战术教材攻略)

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

## 本地开发

在仓库根目录按需选择一条命令。日常构建和本地部署保持项目版本号。

```powershell
# 构建并测试开发包
dotnet run --project tools/Bd2Vacuum.Build -- --dev --test
# 构建、测试并安装开发包到本机游戏
dotnet run --project tools/Bd2Vacuum.Build -- --dev --deploy
# 构建、测试并安装正式包到本机游戏
dotnet run --project tools/Bd2Vacuum.Build -- --release --deploy
```

[构建工具](../tools/Bd2Vacuum.Build/Program.cs)默认生成开发包，输出到 `artifacts/publish/{业务版本}-win-x64/dev/`。部署时指定 `--dev --deploy` 或 `--release --deploy`，两者都会运行测试。目标目录取自 `Directory.Build.local.props` 的 `GameDirectory`，命令行 `--game-directory` 优先。部署前确认已安装 BepInEx。

开发版与正式版共用稳定壳。部署工具核对已安装稳定壳的程序集版本和 BepInEx 插件声明。版本达到业务包清单的 `minimumLoaderVersion` 时，即使随包版本更高，部署也会保留已安装的 DLL。稳定壳缺失、无效或版本过低时，须退出游戏后部署。要使用新版稳定壳的可选功能，退出游戏后按[安装步骤](../README.md#快速开始)合并完整包。

业务包清单的 `channel` 决定运行模式。游戏未运行时，部署直接安装到 `BepInEx/Bd2Vacuum/current.zip`。游戏运行时，部署将业务包写入同目录的 `pending.zip`，稳定壳每秒检查一次，空闲后交接。手动覆盖 `current.zip` 不会触发重载。

| 当前模式 | 本地部署开发包 | 本地部署正式包 |
|---|---|---|
| 开发版 | DLL 内容不同 | 直接切换 |
| 正式版 | 直接切换 | 版本号更高 |

稳定壳 `1.0.1` 起支持双向热切换。跨通道时允许业务版本相同、升高或降低，也允许 DLL 内容相同。仍须满足游戏 MVID 和最低稳定壳版本要求。[在线更新](#在线更新判定)只提供兼容的正式包。

### 版本与兼容性

| 标识 | 来源与用途 |
|---|---|
| `version` | [业务项目](../src/Bd2Vacuum/Bd2Vacuum.csproj)的 `Version`。仅正式发布时递增 |
| `gameVersion` | 业务项目的 `GameVersion`，用于标识客户端显示号 |
| `minimumLoaderVersion` | 业务项目独立维护的 `MinimumLoaderVersion`。缺失、格式不符合三段数字版本或高于随包稳定壳版本时，构建失败 |
| `gameMvid` | 构建目标目录中 `Assembly-CSharp.dll` 的 MVID。须与游戏进程加载的程序集一致 |
| `buildId` | 本次编译的 `Bd2Vacuum.Runtime.dll` 的 MVID |
| `size`、`sha256` | 业务 DLL 压缩前的字节数和 SHA-256 摘要 |
| `channel` | 构建时指定 `--release` 为 `release`，默认是 `dev` |
| 稳定壳版本 | [加载器项目](../src/Bd2Vacuum.Loader/Bd2Vacuum.Loader.csproj)的 `Version`。BepInEx 显示此版本 |

正式版显示三段业务版本号，如 `0.8.2`。开发构建追加 `+dev.` 和 `buildId` 的前八位，如 `0.8.2+dev.0123abcd`。后缀只标识构建，不参与版本排序。

### 业务包与备份

[包存储](../src/Bd2Vacuum.Loader/PackageStore.cs)使用游戏目录中的 `BepInEx/Bd2Vacuum/`。该目录与 `BepInEx/plugins/Bd2Vacuum/` 下的稳定壳分开。

| 文件 | 写入与恢复 |
|---|---|
| `current.zip` | 启动时读取的业务包。运行中以控制台和日志显示的已加载版本为准 |
| `pending.zip` | 本地部署或在线下载投递的待更新包。在线下载不会覆盖已有的待更新包 |
| `applying.zip` | 稳定壳空闲后领取的候选包。验证和初始化通过后替换 `current.zip`。中断后残留的文件不会在启动时自动执行 |
| `backup.zip` | 替换当前包时保留的上一份业务包。启动恢复成功后写回 `current.zip`，保留这份备份 |
| `previous-loader.dll` | 本地部署替换已有稳定壳时保存的旧 DLL，仅供退出游戏后人工恢复。恢复时核对业务包的最低稳定壳版本 |

游戏未运行时，部署工具直接完成业务包替换和备份，业务模块在下次启动时初始化。手动合并完整包不会生成上述备份。热重载过程中，候选初始化失败时先清理候选，再尝试重新加载内存中的原业务包。旧模块清理失败或等待超过 10 秒时停止交接，需重启游戏。

### 热重载验证

1. 在控制台切换任务与标签页，移动窗口。保持游戏运行，部署另一份业务构建。
2. 核对标题、窗口和状态条位置、标签页、选中任务及操作响应。检查 `BepInEx/LogOutput.log` 中的业务版本。任务暂停时应继续等待，停止后才切换。
3. 分别检查键盘、鼠标和任务输入，确认一次操作只触发一次。验证钓鱼长按松键、地图移动和材料预估时留意设备释放与后台计算结束。
4. 连续加载多个构建时观察内存。Mono 进程可能保留已停止模块的程序集，长时间调试后可重启游戏。
5. 在开发版中执行 `--release --deploy`，或在“通用配置”中手动检查并下载兼容正式版。切换成功后标题不含 `+dev.`，“通用配置”显示“自动检查更新”。
6. 保持游戏运行，执行 `--dev --deploy`。核对标题恢复 `+dev.` 构建标识，日志显示已加载的开发包，稳定壳文件保持不变。重启游戏核对所选通道仍生效。

## 构建发行包

1. 核对[业务项目](../src/Bd2Vacuum/Bd2Vacuum.csproj)的 `GameVersion` 和[混淆名称表](probe-symbols.md)中的客户端、游戏 MVID。客户端变化时先按[适配流程](probe-adaptation.md)验证。
2. 将业务项目的 `Version` 设为高于已发布正式版的三段数字版本，同步名称表中的业务版本。按[发版指南](release.md#最低加载器版本)独立核对业务项目的 `MinimumLoaderVersion`，非必要不提升。
3. 用 `git status --short` 检查待发布源码，确认目标提交包含[稳定壳项目](../src/Bd2Vacuum.Loader/)、[业务项目](../src/Bd2Vacuum/)和[更新测试](../tests/Bd2Vacuum.Tests/UpdateTests.cs)。从该提交构建正式包。以下命令强制运行测试，只生成本地文件。

```powershell
dotnet run --project tools/Bd2Vacuum.Build -- --release
```

正式包默认位于 `artifacts/publish/{业务版本}-win-x64/release/`，可用 `--output-directory` 指定。使用 `--agent` 时见 [Agent 构建与中间产物](#agent-构建与中间产物)。

### 发布到 GitHub

在 [Bd2Vacuum Releases](https://github.com/etnAtker/Bd2Vacuum/releases) 创建发行版。以业务版本 `0.8.2` 为例，按下表填写。

| 项目 | 填写要求 |
|---|---|
| 标签和目标提交 | 使用小写 `v` 加三段业务版本号，如 `v0.8.2`，指向构建所用的提交。去掉 `v` 后须与清单的 `version` 完全相同 |
| 标题 | 与标签一致，如 `v0.8.2`。标题不参与版本判断 |
| 发布说明 | 按[标题和正文](release.md#标题和正文)用短列表概括用户可见的变化。升级条件变化时补充必要提示 |
| 发布状态 | 附件齐全后发布为正式版。更新程序跳过草稿和预发布版，按数字版本排序，不依赖 Latest 标记 |

从同一次正式构建中选择以下三个附件，保持文件名和大小写。无需另传 `current.zip`、单独的 DLL、调试符号或 BepInEx 压缩包。

| 附件 | 内容 |
|---|---|
| `Bd2Vacuum-{业务版本}.zip` | BepInEx 压缩包、稳定壳与许可证、`BepInEx/Bd2Vacuum/current.zip` |
| `Bd2Vacuum.Runtime.zip` | 与初装包内 `current.zip` 一致，内含 `Bd2Vacuum.Runtime.dll` 和清单 |
| `manifest.json` | 与业务包内清单一致。`channel` 为 `release`，`buildId` 为业务程序集 MVID，`size` 和 `sha256` 对应包内业务 DLL |

发布前核对完整包内的 `current.zip` 与独立业务包的 SHA-256，再核对内外两份清单、业务 DLL 的大小和摘要。确认完整包内的稳定壳版本满足 `minimumLoaderVersion`，`gameMvid` 与目标客户端一致。

### 在线更新判定

[更新源](../src/Bd2Vacuum.Loader/ReleaseFeed.cs)读取 GitHub Releases 列表的前 100 项，按三段数字版本降序查找具有两个更新附件、游戏 MVID 相符且当前稳定壳能够加载的正式版本。要求更高稳定壳版本的包不阻止查找较早的兼容包；没有可用的兼容更新且有同一游戏版本的包要求更高稳定壳时，提示安装新版完整包。检查时只请求列表和清单。用户确认下载后，[验包逻辑](../src/Bd2Vacuum.Loader/Package.cs)检查包类型、固定条目、大小和摘要，并核对包内清单与所选更新一致。业务包只在内存中解压。

在线更新只替换业务包。正式版只检查更高的业务版本，单独提升稳定壳版本不会触发更新提醒。需要更新稳定壳时须退出游戏后安装完整包。[本地部署](#本地开发)会复用兼容的稳定壳。

### Agent 构建与中间产物

```powershell
$env:TEMP = $env:TMP = Join-Path (Get-Location) 'artifacts/agent/tmp'
New-Item -ItemType Directory -Force -Path $env:TEMP | Out-Null
dotnet run --project tools/Bd2Vacuum.Build -- --agent --test
```

默认构建开发包。构建正式发行附件时追加 `--release`。本地部署追加 `--dev --deploy` 或 `--release --deploy`。输出位于 `artifacts/builds/{业务版本}/{dev|release}/`，调试符号、临时工程和测试材料位于 `artifacts/agent/`。`--agent` 固定输出位置，不能与 `--output-directory` 同用。

## 编译与测试

```powershell
dotnet run --project tests/Bd2Vacuum.Tests -c Release
dotnet run --project tests/Bd2Vacuum.Tests -c Release -- --measure
```

离线测试可独立编译任务代码，完整构建的测试直接引用刚生成的插件 DLL。可选的 `--measure` 使用固定规模的合成输入测量路线搜索和材料预估。游戏内的实际帧耗、中文显示、覆盖层下点击、失焦和输入释放需要在匹配客户端由用户验证。

## 模块职责

- [稳定壳](../src/Bd2Vacuum.Loader/Loader.cs) 是唯一的 BepInEx 插件入口，通过[接口](../src/Bd2Vacuum.Loader/Contract.cs)在主线程分发更新与绘制。它只按程序集名定位游戏 MVID，不引用游戏业务类型。
- [模块切换](../src/Bd2Vacuum.Loader/RuntimeSwitcher.cs)按[业务包与备份](#业务包与备份)流程交接。它等待旧模块释放输入、撤销补丁和结束后台计算，再跨帧加载新副本。停用后保留控制器和清理任务，重新启用时仍须等待清理完成。
- [Plugin.cs](../src/Bd2Vacuum/Plugin.cs) 管理业务模块的启动校验、热键、调度、配置和日志。任务执行时通常每 100 毫秒决策一次，钓鱼每 40 毫秒一次。模拟输入按游戏帧推进。
- [Tasks](../src/Bd2Vacuum/Tasks/) 包含会话、业务值和纯数据规划。[TaskRunner](../src/Bd2Vacuum/Tasks/TaskRunner.cs) 保证同一时刻最多有一个未完成动作，按后续帧确认。地图搜索和装备预估在后台读取已提取的 C# 数据，按条件复用结果，过期任务取消。
- [Game](../src/Bd2Vacuum/Game/) 在 Unity 主线程访问游戏对象、定位控件和执行通用模拟输入。游戏版本变化遵循[适配 SOP](probe-adaptation.md)。
- [失焦静音](../src/Bd2Vacuum/Game/FocusAudio.cs)记录 Unity 的 `AudioListener.volume` 并将其设为零。FMOD 主总线就绪后，若尚未静音，插件将其静音。恢复焦点、关闭选项或停用插件时，恢复 Unity 原音量，只解除插件设置的总线静音。
- [UI](../src/Bd2Vacuum/UI/) 负责 IMGUI 界面。[表格](../src/Bd2Vacuum/UI/Tables.cs)中的表头与各行共用列坐标。左栏按 `TaskOrder` 排列，用 `TaskKind` 标识选中的任务。开始、排序和测试操作提交到 Update。设置控件只在值发生变化时请求保存，Update 在处理任务操作前写入配置，失焦和停用时提交尚未完成的数字编辑。面板内真实点击和拖动通过游戏输入适配器隔离，虚拟指针仍交给游戏 UI。

## 扩展任务

实现 [IRoutine 和 IRoutineSession](../src/Bd2Vacuum/Tasks/Routine.cs)，提供启动条件、会话推进和动作结果确认。按任务在 [GameReader.Read](../src/Bd2Vacuum/Game/GameReader.cs) 中读取必要状态，在 `TaskKind`、[Plugin](../src/Bd2Vacuum/Plugin.cs) 和左栏中注册任务，在 `AppSettings.TaskOrder` 中指定默认位置，验证已有配置加载后的任务顺序，在 UI 中实现看板与配置。参数由 [AppSettings](../src/Bd2Vacuum/Tasks/AppSettings.cs) 统一保存，写入成功后使用独立的配置副本，执行中的任务保留启动参数。使用的混淆成员须登记在[名称与含义](probe-symbols.md)。

## 维护战术教材攻略

每期手动清洗一次。运行时按游戏表 `TacticsBingoTable.GroupId` 匹配内嵌攻略，每组只保留一份。更新日期 `MMdd` 用于文件名和看板显示。

### 核对原始攻略

将原文保存为 `artifacts/resources/tactics/MMdd.jsonl`，每行一关。先对照游戏核实本期总关数和最后一关。工具会检查关号是否连续，无法发现文件末尾整关缺失。

| 原文字段 | 核对要点 |
|---|---|
| `title` | 标题以“战术教材”和关号结尾，如“战术教材 7”。关号从 1 开始，连续且不重复 |
| `roundInfos` | 按顺序对应我方第 1、3、5 … 回合 |
| `ourSortData`、`ourPositionData` | 前者为出手顺序，后者为 12 格站位。两处的角色按 `uniqueKey` 一一对应，动作须一致 |
| `actionType` | `repel` 击退、`damage` 普攻、`skills` 技能、`dead` 阵亡。除召唤物外，技能必须有 `currentSkin.name` |
| `remark` | 按我方回合和当回合的出手顺序指定 1–3 级爆发。“第3回合（2号位）2级爆发”指第二个出手的角色。角色资料中的 `burst` 仅描述技能能力 |

已核实固定阵容与原文服装名不同的，在[服装修正表](../tools/Bd2Vacuum.Tactics/CostumeOverrides.json)登记。工具按 `Date`、`Group`、`Stage`、`Name` 和原服装名 `Source` 精确匹配，写入 `Costume`。例如 1217 第 11 组第 7 关，杰尼斯的“罗宾汉”对应“神秘面纱兔女郎”。运行时的[唯一服装匹配](settings.md#战术教材)独立生效。

### 生成与验证

在仓库根目录运行[清洗工具](../tools/Bd2Vacuum.Tactics/Program.cs)，依次传入原文件、组号、出处标题和原文链接。**工具会覆盖同名输出文件。** 第 11 组的命令如下。

```powershell
dotnet run --project tools/Bd2Vacuum.Tactics -- artifacts/resources/tactics/1217.jsonl 11 "GameKee BD2 Wiki" "https://www.gamekee.com/zsca2/697611.html"
```

1. 打开生成的 `Resources/Tactics/MMdd.json`（如 [1217.json](../src/Bd2Vacuum/Resources/Tactics/1217.json)），检查 `group`、`source.title` 和 `source.url`，核对 `stages` 的关数、回合、技能服装和爆发号位。爆发说明解析失败时先核对原文。
2. 按期维护 [TacticsTests](../tests/Bd2Vacuum.Tests/TacticsTests.cs)，运行[离线测试](#编译与测试)。战斗中的站位换算与预约确认见[战术教材与战斗队列](game-state.md#战术教材与战斗队列)。
3. [业务项目](../src/Bd2Vacuum/Bd2Vacuum.csproj)将 `Resources/Tactics/*.json` 中的策略和出处以 `Tactics.MMdd.json` 嵌入业务 DLL。验包时确认原始 JSONL、清洗工具和修正表均未随包分发。

## 列表拖动与输入确认

控制台的左栏排序和章节优先级共用 [ListReorder](../src/Bd2Vacuum/Tasks/ListReorder.cs)。插入线按移除原条目前的间隙绘制，实际插入使用移除后的目标下标。拖动任务或章节靠近视区边缘时，`DragScroll` 在绘制前更新滚动偏移。在列表内松手保存顺序，按 Esc 或在列表外松手取消。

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

`EquipmentCollectionSettings` 以 16 个布尔字段保存各稀有度的品质目标，另存稀有度顺序、件数上限、结果等待超时、预估分位数和允许期望增耗。配置副本采用记录类型的值复制，编辑值与运行实例相互独立。缺少品质目标字段时使用默认矩阵。

`EquipmentBatchPolicy` 根据允许增耗预计算 16 个缺口状态的批量，单批最多 10 件。设逐件集齐时间为 T、允许增耗比例为 r，对候选批量 b 计算 E[min(T,b)]，选择满足下式的最大整数批量。

```text
b ≤ (1 + r) × E[min(T,b)]
```

状态仅会保持或转向缺口子集，据此递推装备件数、批次数的期望与各自的分布，两种分布分别以本批件数和一次提交为步长。累计期望装备增耗受 r 约束。执行时按实际资源、容量和运行额度进一步缩小批量。

`EquipmentCostEstimator` 使用同一批量策略，以 32768 份固定种子分层样本分别估算多个配方累计件数、累计制造次数与各材料总消耗的指定分位数，期望值使用策略的状态递推结果。材料按类型与 ID 汇总，同一份件数样本累计各项消耗。看板分别显示剩余制造件数与次数的期望和分位数，并根据收藏缺口更新增耗比例和制造轮数降幅，库存独立刷新。品质状态、当前配方高亮和材料折叠由任务视图维护。
