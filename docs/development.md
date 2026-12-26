# 开发与构建

[项目首页](../README.md) · [配置参考](settings.md) · [游戏状态与输入](game-state.md) · [游戏版本适配](probe-adaptation.md) · [文档维护规约](documentation.md)

[本地开发](#本地开发) · [业务包与备份](#业务包与备份) · [构建发行包](#构建发行包) · [发布到 GitHub](#发布到-github) · [编译与测试](#编译与测试) · [战斗开发与验证](#战斗开发与验证) · [战斗采样](#战斗采样) · [独立战斗求解](#独立战斗求解) · [角色章节与批量评测](#角色章节与批量评测) · [教材配置与求解](#教材配置与求解) · [维护战术教材攻略](#维护战术教材攻略)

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

正式版显示三段业务版本号，如 `0.9.1`。开发构建追加 `+dev.` 和 `buildId` 的前八位，如 `0.9.1+dev.0123abcd`。后缀只标识构建，不参与版本排序。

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

## 战斗开发与验证

| 目标 | 从哪里开始 | 判断依据 |
|---|---|---|
| 复现已知场景 | [战斗回归样本](../tests/Bd2Vacuum.Tests/Cases/README.md) | 按样本索引运行离线测试，查看对应断言 |
| 从教材配置搜索胜局 | [教材配置与求解](#教材配置与求解) | `coverage` 只检查几何覆盖，`solve` 搜索并从开局重放获胜方案 |
| 排查独立求解失败 | [独立战斗求解](#独立战斗求解) | 先核对面板提示，再用准备快照复现预约、效果解析和搜索限制 |
| 检查客户端结算 | [战斗采样](#战斗采样) | `--battle-trace` 对照客户端逻辑与表现，`verify` 和 `verify-battle` 对照模拟结果与客户端逻辑 |
| 统计技能和效果 | [扫描战斗表](#扫描战斗表) | 导出公共表与所在章节编队，离线核对引用、机制组合和解析限制 |

离线回归可以直接运行。只有采集新盘面、记录实际回合或向游戏发送指令才需要加载采样包。评估新关卡时遵循[独立验证方法](../tests/Bd2Vacuum.Tests/Cases/README.md#独立验证)。

### 战斗采样

采样包用于本机战术教材与野外战斗诊断。构建时写入本仓库的采样目录。普通开发包和正式包不包含[采样器](../src/Bd2Vacuum/Game/BattleProbe.cs)和[指令入口](../src/Bd2Vacuum/Plugin.BattleProbe.cs)。以下命令会向游戏目录投递开发包，先核对目标客户端和当前任务，等待日志确认加载。

```powershell
dotnet run --project tools/Bd2Vacuum.Build -- --agent --test --dev --battle-probe --deploy
```

**数字指令、`play`、`resume`、`arrange-field` 和 `play-field` 会实际操作游戏。除仅布阵的 `arrange-field` 外，还会提交回合并推进战斗。** 在 `artifacts/agent/battle/` 先发送 `status`，核对当前任务、画面和准备状态。独立求解诊断先在面板选择“战斗求解”。教材单关核对组号与关号，按攻略连打时还需核对通关记录。每次只发一条，等待 `response.json` 更新后再发送。加载采样包时会清除遗留的 `request.txt`。

```powershell
$dir = 'artifacts/agent/battle'
Set-Content -LiteralPath "$dir/next.txt" -Value 'status' -Encoding utf8
Move-Item -LiteralPath "$dir/next.txt" -Destination "$dir/request.txt"
```

| 指令 | 行为 |
| --- | --- |
| `status` | 查看当前界面、教材状态、任务消息和采样错误。战斗中检测到剧情时，`story.skip` 和 `story.confirm` 分别表示跳过和确认按钮是否可点击。收到响应后先检查 `error` 和 `captureError`。`active` 表示正在记录战斗，`running` 表示任务运行中。启动成功不代表任务已完成 |
| 正整数 | 从教材列表或指定关的我方准备回合启动。使用内嵌攻略和现有模拟输入，胜利后回到列表结束。通常任务仍跳过已通关关卡 |
| `play` | 在匹配的教材组列表读取同目录的 `plan.json`，实际操作指定关卡。使用方案给出的角色、客户端格号和行动。胜利后回到列表 |
| `resume` | 在对应关卡的我方准备回合继续执行完整方案。按当前回合取动作，方案必须覆盖当前回合并匹配存活阵容。会产生从当前回合开始的独立采样，无法单独用作首回合输入 |
| `perf` | 读取并重置开发采样包的帧统计。首次从加载后开始，连续查询排除查询所在帧。可在任务运行中使用，不触发额外的战场读取 |
| `export-tables` | 在已加载的章节地图、任务和采样空闲时[导出战斗表](#扫描战斗表)。主线程一次性读取，可能短暂卡顿，不提交回合 |
| `export-all-tables` | 空闲地图上按帧读取本机章节库和公共表。保持地图不变，等待 `response.json` 返回结果，详见[扫描战斗表](#扫描战斗表) |
| `snapshot-field` | 在野外或教材准备界面读取求解输入，教材快照另含 `group`、`stage`，覆盖采样目录的 `field.json`，不布阵、不提交回合 |
| `solve-field` | 在野外或教材准备界面启动看板求解。等待 `running` 为假，查看 `solver.Turns`、`solver.Critical` 和 `solver.Notices`，不提交回合 |
| `arrange-field` | 实际应用当前求解结果，调序、布阵和预约技能，等待玩家提交 |
| `play-field` | 实际执行当前方案并记录战斗。会提交回合并推进游戏，胜负确定时停止。末回合可能只有逻辑结果。野外记录的组号和关号为 0，教材取当前关卡表中的值 |
| `stop` | 停止教材采样或独立求解任务并释放输入。游戏继续执行已提交的回合 |
| `arm`、`off` | 开始、结束手动采样。由玩家操作教材，等待单方回合表现结束再关闭 |
| `arm-field` | 在野外或教材首个我方准备回合开始记录。由玩家手动选择行动和提交回合，等待表现结束后发 `off`。指令本身不布阵、不提交 |

`perf` 的 `performance` 中，`frame` 是相邻两次更新的间隔，`plugin` 是业务模块 `update` 和 `draw` 的合计。任务轮询读数 `read` 已包含在 `update` 中。各项给出次数、平均和最大毫秒数、超过 25 和 50 毫秒的次数。插件计时不包含后台线程、游戏调用的输入回调和 GPU 渲染。比较时核对前台帧数 `focusedFrames`、任务运行帧数 `runningFrames` 和面板展开帧数 `panelFrames`。

启用战斗记录后，采样器生成一份以 UTC 时间命名的 JSONL。`status`、`perf`、`export-tables`、`export-all-tables`、`snapshot-field` 和 `solve-field` 不启动战斗记录。首行 `session` 记录格式版本、游戏 MVID 和业务版本。每个单方回合按下表核对，字段入口见[混淆名称表](probe-symbols.md#战斗采样)。

| 记录 | 读取时点与含义 |
| --- | --- |
| `before` | `ProcessBattleStart` 入口的表现盘面。包括两队 SP、出手队列、战斗内唯一号、客户端格号、HP、有效面板、预约动作、爆发、当前服装基础技能表、技能使用回合与常规效果。表中技能消耗和范围不保证包含所有动态修正 |
| `ready` | 格式 2 的 V2 首次行动入口。记录预扣 SP 后的逻辑盘面、战场尺寸、伤害常量、技能 SP 消耗修正上下限、角色的普攻配置和当前服装技能效果。效果包含分组、计数方式、叠层参数、条件替换、复活、受击、光环与命中计数的附加效果和场地配置。召唤技能按角色表读取召唤物的默认服装、属性、普攻、击退与基础技能。我方另记录当前服装各级爆发的 SP 消耗、段数和效果修正。敌方按预约顺序记录服装号、基础消耗、冷却及备用服装技能配置 |
| `action` | V2 单次行动返回时的角色、目标、双方 SP 和累计事件数。目标号 0 表示空位。格式 2 同时记录双方角色的格号、HP、连锁和效果号 |
| `calculated` | V2 同步结算返回时的逻辑盘面与事件字典。字典枚举顺序不能用作时间轴 |
| `damage` | 每次受伤调用的来源、目标、传入伤害、暴击、扣血前后 HP。`logic` 为逻辑结算，`display` 为表现。伤害量与实际 HP 损失可因护盾或溢出而不同 |
| `displayed` | 回合更新后或战斗结算入口的表现盘面，V2 同时记录尚未消费的事件 |

采样结束后可用以下命令核对 V2 文件。检查按行动序号、来源、目标、伤害值和暴击标志统计正伤害的出现次数，分别与逻辑扣血、表现扣血加剩余事件比对。文件不完整或计数不符时命令失败。双方 HP、站位、SP 和胜负的差异单独列出，胜利时需检查剩余持续伤害。此检查只对照客户端内部数据。验证后清理临时记录，按[本地开发](#本地开发)切回常用业务包。

```powershell
$sample = Get-ChildItem -LiteralPath $dir -Filter '*.jsonl' | Sort-Object Name | Select-Object -Last 1
dotnet run --project tests/Bd2Vacuum.Tests -c Release -- --battle-trace $sample.FullName
```

### 扫描战斗表

按[战斗采样](#战斗采样)加载开发采样包。在已加载的章节地图发送 `status`，确认没有加载、任务和采样，再发送 `export-all-tables`。保持地图和输入空闲，收到同名 `response.json` 后核对 `error`。采集期间不要再写入请求。批量文件为 `tables-1218-all.json`（格式 2），单章命令 `export-tables` 写入 `tables-1218.json`（格式 1）。同名文件在写完后替换。

[导出器](../src/Bd2Vacuum/Game/GameReader.BattleTables.cs)从公共库读取角色、队伍、成长、等级、服装、技能、效果、条件、场地和爆发表。角色章节还读取 `QuestTable{章节号}`，用于[还原默认队伍](#角色章节与批量评测)。批量采集按 `PackTable` 的正数 ID 检查本地文件，每帧最多读取一章。客户端 1218 在 `ServerGameData` 模式下可按库名同步打开本地文件。采集复用打开的连接，临时打开的连接在本帧内释放，保留原有的已关闭对象。当前章节或连接变化时停止。编队保留角色、等级、位置、配置顺序、主备服装、生命与伤害倍率、系统效果起始回合 `DeathTimeStartTurnPvE`。技能表的 `SkillUseRate` 用于核对概率预约。

以下命令在仓库根目录离线运行。可省略末尾的样本目录，此时不关联回归样本。

```powershell
$dir = 'artifacts/agent/battle'
dotnet run --project tools/Bd2Vacuum.Replay -c Release -- scan "$dir/tables-1218-all.json" tests/Bd2Vacuum.Tests/Cases > "$dir/catalog-1218-all.json"
if ($LASTEXITCODE -ne 0) { throw '扫描失败' }
$report = Get-Content -Raw -Encoding utf8 "$dir/catalog-1218-all.json" | ConvertFrom-Json
$report.totals
$report.packs | Group-Object status
$report.kindCoverage | Format-Table kind,packs,decks,skillsParsed,staticPass
($report.kindCoverage | Where-Object kind -eq PackChar).priorities | Select-Object -First 10 | Format-Table
$report.decks | Where-Object { -not $_.StaticPass } | Format-Table -Wrap
$report.priorities | Select-Object -First 10 | Format-Table
```

扫描敌方召唤技能时，`characters` 中的类型 5 角色需要有 `stats`。每个召唤效果按角色号关联默认服装、普攻、技能组和 0 级效果。缺少面板时需用采样包重新导出。编队表记录的 `DamageRate`、`HealthRate` 用于实战推演，静态扫描不执行战斗。

先看 `missing` 中未取到或为空的表，再查 `issues` 和各配置的 `Issues`。技能主键是组号与等级，效果按 ID 去重。`unreferencedSkills` 和 `unreferencedEffects` 只表示从本次扫描的服装和关联路径无法到达。编队 `sources` 保留角色、主服装和备用服装，不能据此推断实际出手顺序。

| 清单 | 读法 |
|---|---|
| `packs` | 批量导出按章节记录类型、状态和编队数。`ok` 有编队，`empty` 返回空表，`missing` 未找到本地文件，`error` 读取失败。后三类不计入编队分母 |
| `packCoverage`、`kindCoverage` | 分章节和类型统计有编队的章节。`PackStory` 为主线，`PackChar` 为角色章节，`PackMasterStory` 为大师章节。编队按章节号与编队号共同定位 |
| `deckPriorities`、`kindCoverage[].priorities` | 全表和分类型统计同一原因影响的编队数。`soleBlockerDecks` 只计算仅剩该原因的编队，多种原因共同出现的编队会计入各自的 `decks`，不能直接相加 |
| `decks` | 每组编队按主备服装号去重，核对敌方 0 级技能。`SkillsParsed` 表示均有技能效果且解析完整。`StaticPass` 还要求角色齐全，且可破坏物的退场技能满足整场推演的限制。分母是对应范围内已读取的编队数，不按遭遇概率加权 |
| `variants` | 按阵营、服装、技能组、技能等级、累计爆发等级定位。角色类型 0、1 归我方，类型 2 或本章敌方编队中的服装归敌方，双方均适用时分列。未归类、无技能效果、引用异常的配置单列，三者可能重叠 |
| `mechanisms`、`combinations` | 分别查看单个效果和按顺序组合的技能。字段顺序见 `mechanismFields` 与 `targetFields`。击退单独追踪。样本按效果号关联，需再核对对应断言 |
| `Whole`、`Opening` | [共享解析器](../src/Bd2Vacuum.Battle/Parsing/BattleScenario.cs)检查整场与我方首轮的静态限制。空数组表示未发现该范围的解析阻塞，敌方首轮不检查。`Diagnostics` 保留效果号和具体原因，`Review` 标出需核对的驱散语义 |
| `priorities`、`jointBlockers` | 按整场解析阻塞原因和组合统计去重服装数。`soleBlockerCostumes` 指至少一个配置只报该类原因的服装数，同一服装可能出现在多行 |

敌方编队按 `decks[].StaticPass` 统计。无技能效果的服装不计入有效技能组合，但其编队保留在编队分母中。静态扫描读取固定选敌格号，不据此推断该模式的棋盘尺寸、关卡入口或实机可执行性。我方按 `variants` 中 `Side` 为“我方”且 `HasEffects` 为真的记录统计，服装、技能组、等级和爆发档位分别计数。`Whole` 和 `Issues` 都为空才算整场静态解析通过。`Review` 中的驱散仍需核对分组、排除组和条件分支。章节编队表不能确定剧情允许的我方阵容，应以准备快照为准。

扫描会递归记录引用。解析器只接收[准备快照](../src/Bd2Vacuum/Game/BattleSnapshot.cs)实际展开的层级。静态检查不含完整队伍的预约、潜能修正、搜索命中和客户端结算。核对实机一致性需另采行动与结算事件。

### 对照实际行动

用 `arm-field` 记录野外战斗或用 `arm` 记录教材。确认 `active` 为真且无错误后，由玩家提交首回合。提交会推进战斗。用 `off` 结束采样后选择对应时间的 JSONL。采样头记录业务程序集 MVID，便于区分同版本构建。

```powershell
$sample = Get-ChildItem artifacts/agent/battle -Filter '*.jsonl' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
dotnet run --project tools/Bd2Vacuum.Replay -c Release -- diff $sample.FullName
```

`diff` 适用于可解析整场规则的 V2 战斗。它按实际布阵与行动从首回合连续推演，逐击检查来源、目标、数值和扣血前后 HP。发生差异时报告回合、行动、预测效果号与段号。客户端标为暴击的伤害单独提示，不用随机结果补写预测。行动后核对双方 SP、站位、HP、连锁和效果，回合末核对属性、状态、技能使用回合、胜负和伤害事件。事件字典按效果号、段号和出现次数核对。

记录可以在已完成的单方回合结束，末回合须至少包含 `calculated`。仅逻辑一致时不能认定整场胜利或表现一致。完整胜局使用 `verify-battle`，逻辑与表现的核对使用 `--battle-trace`。

实机对照先固定程序集版本、起始盘面与每个回合的实际行动。优先定位第一个差异，记录行动者、主目标、命中目标、效果号与段号。按[样本索引](../tests/Bd2Vacuum.Tests/Cases/README.md#实机核对要点)区分缺少事件、规则差异与随机分支。只在有对应结算记录时判定实机一致。

### 离线推演首回合

[计算库](../src/Bd2Vacuum.Battle/)面向 `netstandard2.1`，只使用传入的盘面和行动，不加载游戏程序集。[命令行程序](../tools/Bd2Vacuum.Replay/)使用 .NET 10，输入为客户端 1218 的格式 2 采样文件。业务模块直接编译战斗核心源码，发行包无须单独安装计算库或命令行工具。运行以下命令不操作游戏。

```powershell
dotnet run --project tools/Bd2Vacuum.Replay -c Release -- predict $sample.FullName
dotnet run --project tools/Bd2Vacuum.Replay -c Release -- verify $sample.FullName
```

文件名传 `-` 可从标准输入读取。`predict` 只读取开头的 `session`、`before`、`ready`，通过前两行识别版本和先手方，用第三行的逻辑盘面独立计算，输出 JSON。`verify` 继续读到第一个 `calculated`，比较出手顺序、目标含空位、逐击伤害和 HP、伤害事件的效果号与段号、每步站位、连锁、效果号、双方 SP、回合末效果来源与时间、倍率和我方技能回合。缺少记录、规则不支持或结果不同均返回非零状态。其他回合和表现层使用[战斗采样](#战斗采样)中的全文件核对命令。

`predict` 和 `verify` 适用于 V2 我方先手、无初始效果和技能使用记录、无暴击概率和爆发的首个单方回合。出手队列支持连续单体击退，末位可用当前服装释放直接伤害技能。可计算多段、回合末持续伤害、按受击目标数调整冷却和自身复活效果的附加。发生碰撞、死亡或遇到未实现的效果时停止。输入使用已预扣的 SP。整场推演和方案搜索见[教材配置与求解](#教材配置与求解)。

### 独立战斗求解

[战斗求解](usage.md#战斗求解)在业务模块中运行。野外与战术教材单关共用 `ReadSolverBattle`。教材的组号和关号参与方案复用、回合执行和重试校验。独立求解不读取攻略，也不负责进入下一关。主线探索调用同一入口时禁用教材。主线程读取[战斗快照](../src/Bd2Vacuum/Game/BattleSnapshot.cs)，把独立数据交给 [FieldPlan.Solve](../src/Bd2Vacuum/Tasks/FieldPlan.cs) 后台计算。结果回到主线程后再解析角色与服装名称，按[执行条件](game-state.md#独立战斗求解)复核盘面。

| 搜索范围 | 选择条件与限制 |
|---|---|
| [多回合搜索](../src/Bd2Vacuum.Battle/Search/FormationSearch.cs) | 我方准备回合，站位和顺序都可调整，双方机制可解析，按敌方队列、SP、冷却、沉默和技能使用率核对当前预约 |
| [本回合搜索](../src/Bd2Vacuum.Battle/Search/OpeningSearch.cs) | 固定站位或顺序，或整场配置解析遇到未支持的技能、物件退场效果等机制。按行动前缀尝试普攻、击退和各级技能，按施法者集合分组，每组最多保留 96 个候选，优先压低敌方总 HP，再保留更多 SP |

准备回合直接读取每个敌人的预约。按服装顺序跳过不可用的技能，只有概率使用的技能允许被跳过。客户端 1218 在 SP 和冷却检查通过后比较 `SkillUseRate × 100` 与 0 到 99 的随机整数，前者大于或等于后者时预约。后续回合的随机复测按此规则逐项抽样，只有被选中的技能预扣 SP。未采样时按第一个可用技能推演，旧快照缺少使用率时按必用处理。

[准备盘面解析](../src/Bd2Vacuum.Battle/Parsing/Preparation.cs)在独立副本中还原基础属性，保留采样原值用于核对。解析器按本次快照的局部编号和服装号读取双方 `skillTurns`，包括首回合准备前已施放的技能。敌方预约、技能冷却、方案重放和各轮预览都使用实际回合号。阵亡角色保留格号，跳过出手和技能预约。

[效果索引](../src/Bd2Vacuum.Battle/Simulation/EffectIndex.cs)只在还原快照时建立。相同效果号按施法者、服装、爆发档位和实例数值匹配。命中多个后续行为不同的定义时停止还原。回合内新增的状态直接保存命中的定义。持续伤害按施放服装和爆发档位还原效果，普通持续伤害按结算时创建者的当前服装选择物防或魔防。创建者退场后沿用退场时的服装。受击追加伤害按施加效果的服装攻型选择防御。仅有外部效果定义时，按创建者的服装号和爆发档位查找对应技能。来源服装缺失且候选攻型冲突时停止还原。连续推演时，召唤物退场即移出队列并释放格子。其他角色身上仍有它施加的效果时，保留退场时的属性和技能供持续伤害、治疗、护盾回复和追加伤害结算。最后一条关联效果消失后释放来源。独立准备快照在 `board.retired` 中保留仍被引用的退场召唤物，按战斗编号和局部编号绑定原属性与技能。它们不加入场上队列。来源缺失或编号冲突时停止求解。

持续效果按双方角色对象定位来源，`sourceUnit` 保存局部编号。`source` 为正时再按 `battleId` 映射，两个来源必须一致。编号为零且缺少局部来源时停止。准备快照按下列字段还原效果。回合末差分核对护盾时要求同时提供余额和上限，可回复护盾耗尽后余额应为 `0`。

| 状态 | 读取与核对 |
|---|---|
| 倍率和层数 | `perStack` 为单层值。`stacks` 记录原始层数，`effectiveStacks` 为按上下限截断的有效层数。单层值乘有效层数须等于合计值 `value`。叠层减伤按合计倍率计算，各条减伤的剩余伤害系数相乘。缺少单层值的旧快照按合计值与层数反推，仍须匹配配置 |
| 施放档位 | `sourceCostume` 和 `sourceBurst` 记录原服装和施放时的爆发档位。我方先匹配已施放的效果及其受击附加、光环等子效果，再按设置限制后续爆发。旧快照无法区分附加倍率时停止 |
| 命中人数 | `StatBuff` 子类 10 使用效果实例的 `targetCount`，按当次命中人数计算物攻增幅。人数缺失或无效时停止 |
| 计数与余额 | `duration` 和 `elapsed` 随效果的计数方式结算。护盾保留 `shield` 和 `maxShield`，闪避保留成功次数 `dodges`。缺少必要的剩余量或历史记录时停止 |

固定站位或顺序时，本回合搜索仍排除冷却中的服装。

续算时，所有带持续效果的单位都从原始基础值重算面板，包括仅有减伤的单位。物攻和魔攻在计算全部倍率后向零取整，后续重算保留基础值的小数部分。实机求解和离线评测共用面板核对，攻防、暴击率、暴击伤害、属性伤害或抗性与快照不符时停止。

普通野外战斗从当前战斗处理器取得编队表 `BattleDeckTable`。没有编队表或 `DeathTimeStartTurnPvE` 为 -1 时不启用 `DeathTime`。开启时从战斗常量 `DeathTimeBuffId` 查效果表，把编队号、起始回合、效果号、`BuffValue` 和 `MagicValue` 写入快照的 `deathTime`。未带该配置的离线快照不推定触发回合，遇到无法还原的活动效果时停止。

普通我方先手战斗在我方准备时更新双方存活单位，达到起始回合后每两回合增加一层。每层按 `BuffValue` 增加基础攻击和魔法力的倍率、扣减双防，按基础属性与其余效果一起重算。普通伤害按目标层数乘以 `1 + 层数 × MagicValue`，真实伤害跳过该项。回合中途求解使用已生效的效果来源和面板校验，跨回合预测使用同一份编队配置。

即时吸血 `Vampire` 支持子类 0、目标当前生命值基准（`OwnerType = 1`、`StatType = 2`）、直接命中且无附加或条件效果的配置。每个目标按命中前 HP 和生命倍率上限取较小值，乘以 `BuffValue` 后按真实伤害结算属性与连锁。吸血不暴击，跳过防御、减伤和 `DeathTime` 的额外承伤。每次命中按伤害事件数值乘以 `MagicValue` 截断，回复施法者生命，最多回到满血。备用服装按预约顺序、SP 和独立冷却参与推演。敌人实际施放技能时切换服装，后续普攻和普通持续伤害按当前服装结算。预约后未出手时保持原服装。备用服装的普攻配置取自 `alternate.basic`。1218 旧快照缺少该字段时，同攻型的双服装编队共用主服装的普攻配置。

游戏内整场求解和离线评测共用 [FormationTrials.Solve](../src/Bd2Vacuum.Battle/Search/FormationTrials.cs)。[搜索条件](../src/Bd2Vacuum.Battle/Search/SearchProfile.cs)包含备用服装、爆发和召唤物的即死与随机效果，保留准备盘面上的闪避和暴击强化。生成站位和复测路线时均排除我方阵亡格和死亡区域。我方至少四人存活且敌方有即死威胁时，先抽样布阵并按不触发随机暴击的条件推演。首段队列搜索最多使用总时限的四分之一，有即死威胁时上限 1500 毫秒，其余情况上限 800 毫秒。随机搜索分批扩大候选量，改变站位和出手顺序，按冷却和 SP 在普攻、击退和可用的各级技能间抽样。评分考虑双方剩余 HP、存活角色的输出能力、SP、下轮可用技能和敌方是否被沉默。每层保留至多 32 个候选，同一开局至多占 4 个名额。重新挑战按次数改变随机序列，回到相同盘面时优先避开已提交的首轮行动。

[多起点与跨回合重搜](../src/Bd2Vacuum.Battle/Search/FormationTrials.Neighborhood.cs)适用于普攻配置完整、无召唤技能的队伍。常规搜索最多推演六个我方回合。随机路线在 128 次比较中出现败局时，按角色编号轮换候选生成顺序，换两组随机序列重新搜索。胜率低于 75% 时试四组。仍有败局时，从失败回放中保留可执行的前几轮，逐轮缩短保留部分，重新规划至多八个我方回合（含保留部分）。还会成对调整相邻两轮的行动，先用 12 组样本筛选。候选从原始盘面完整复测，只有在同组 128 次比较中获胜次数更多时才替换原方案。

同一盘面的一人或两人队抽样布阵时，确定性结算跳过重复的站位和行动组合。随机结算保留每次抽样。布阵和击退只在单次搜索内复用同一角色或技能实例生成的副本。

[胜局比较](../src/Bd2Vacuum.Battle/Search/FormationTrials.Comparison.cs)用于有辅助或控场技能的多回合方案。首轮已能获胜、我方有召唤技能或缺少普攻配置时跳过比较。辅助与控场比较最多使用求解预算的 10%，上限 350 毫秒，累计用时达到预算的 80% 时停止比较。

比较时按首轮是否使用护盾、治疗、复活、暴击强化和沉默、眩晕区分辅助、控场、混合及其他开局。每种已生成的开局类型先留一个候选，再按评分填满本层。剩余护盾按每人最多一条生命值上限估算，治疗只计入实际恢复的 HP。开启“考虑暴击”时按暴击率的有效增量、暴击伤害和攻击力估算后续收益。

同组复测优先选获胜次数多的方案，平手时依次比较胜局中我方存活人数、所需我方行动轮数和剩余 HP。有随机因素时，优选路线与原方案还要用同一批新的 128 组随机序列再次比较。替代确定性方案的路线须在不触发随机事件时获胜，并通过全部复测。未完成比较时沿用原方案。

技能自身携带无视闪避标记（`BuffParent` 子类 9）时，直接伤害和纯状态技能从首段起跳过闪避判定。后续攻击按目标身上尚未到期的标记判断。必中不消耗闪避次数。

野外整场执行首轮未找到胜局时，[开局预约](../src/Bd2Vacuum.Battle/BattleSequence.cs)按敌方出手顺序、可用 SP、冷却和控制状态检查是否存在可变预约。每名敌人只需检查首个可用技能，确定预约会占用后续角色的 SP。重新挑战后核对敌方格号、角色和 SP。预约变化并通过共享 SP、冷却、控制状态和技能顺序校验后，要求界面和快照的预约一致，盘面连续稳定至少两帧且达到设置的稳定帧数，再计入次数并用同一份快照求解。仅求解、仅布阵、教材首轮及仅搜索本回合击杀时不换开局。

“考虑暴击”控制我方普通攻击和直接伤害技能的随机暴击。敌方有随机暴击或概率预约时，涉及敌方响应的方案也要复测。双方的闪避独立于我方暴击开关参与复测。每次可暴击的直接命中按攻击者当时的面板独立抽样，双方行动和后续预约共用同一次重放的随机序列。击退、反击、持续伤害和治疗沿用常规计算。候选用相同的 48 组随机序列排名，达不到本轮入选所需的获胜次数时提前停止。局部调整站位和出手顺序时先用 12 组筛选，有改善再按 48 组排名。已有胜局且用时达到时限的 80% 时停止扩展随机候选，看板用独立于排名和方案比较的 128 组随机序列检验选中的固定行动。复测不重新规划，只有实际模拟获胜的分支才能用于预览。复测频数只描述模型内的结果，随机序列与客户端无关。

两种搜索都受配置、时限和候选数量限制。未找到胜局不能判定盘面无解。多回合搜索已正常完成但没有找到胜局时，不会再自动运行另一种搜索。

[技能解析](../src/Bd2Vacuum.Battle/Parsing/BattleScenario.Skills.cs)和[状态解析](../src/Bd2Vacuum.Battle/Parsing/BattleScenario.Modifiers.cs)按效果类型、子类、施加对象和条件组合生成技能。[条件伤害解析](../src/Bd2Vacuum.Battle/Parsing/BattleScenario.Hits.cs)将替换伤害和条件即死分别建模，[逐段结算](../src/Bd2Vacuum.Battle/Simulation/SkillTurn.Hits.cs)在每次命中时根据目标状态选择分支。[回合结算](../src/Bd2Vacuum.Battle/Simulation/SkillTurn.cs)按命中、受击存活、回合结束及状态到期处理效果。[伤害](../src/Bd2Vacuum.Battle/Simulation/SkillTurn.Damage.cs)、[持续效果](../src/Bd2Vacuum.Battle/Simulation/SkillTurn.Effects.cs)和[召唤](../src/Bd2Vacuum.Battle/Simulation/SkillTurn.Summons.cs)分别结算。沉默会取消技能预约，改用普攻。双方普通角色的直接伤害型 `SelfDestruction` 先对范围内各目标结算伤害，再将施放者生命归零并保留阵亡格。双方全灭不计胜利。敌方可在同一技能中攻击和强化全队。无法解释的关联效果会阻止该技能参与求解。

我方爆发逐档累计消耗、段数、冷却和倍率，范围采用首个有效改动。前置和后置效果按优先级加入技能，倍率引用的效果序号仍从原技能读取。施法者和队伍的强化在首段命中前生效，目标效果按各自在直伤前后的位置结算。受击状态支持爆发延长持续回合及提高附加倍率，持续伤害增幅可按爆发配置增加每次叠加的层数。受击者存活时，每段命中可触发自身即时治疗、缩短当前服装的冷却或按施放时的倍率叠加增伤。准备快照只有父效果且无法区分多档附加倍率时，续算会提示无法还原该效果。

我方强化可按每个受益角色的攻魔类型、属性或已有状态组选择替换效果。施加类型 4 选取行动顺序中的下一名存活队员，末位回到队首，只剩施法者时选自己。增伤、护盾和全服装冷却缩短按该目标结算。场地强化按场地表计算。与场地属性效果倍率、持续回合相同且无附加条件的自身 `BuffParent` 子类 5 只刷新显示。

我方 `DotDamage` 子类 40 取整队预扣技能费用后的剩余 SP。首个消耗余量的技能一次扣完，出手期间新获得的 SP 不计入该倍率。持续型自身 `SkillPointBuff` 子类 0 在每个单方回合结束、状态到期前回复 SP。

场地表的 `TeamType` 相对于施法方，1 为己方，2 为对方。新场地替换双方原有场地效果。类型 5 的场地来源独立于普通状态。`BuffParent` 子类 5 只刷新表现，若条件替换为其他效果，则结算替换后的配置。

来源类型 2、6 的在场效果随快照保存 `external` 配置，仍须核对效果号、来源、倍率与计数。永久盾保留余额，免驱散按配置匹配驱散类型。`CoolTimeChange` 子类 2 按角色汇总当前缩减值，与该服装的 `cooldownReductions` 历史记录取较大值。再次施放时按当时有效值记录。即时冷却重置同时清除技能记录和对应缩减值。

双方自身的即时 `SkillPointBuff` 每次行动结算一次 SP。我方直伤技能附带的自身子类 0 负值会扣除己方 SP。目标效果的子类 0 只取 `BuffValue`，不会按 `MagicValue` 扣除 SP。子类 1 按每段命中的存活目标分别给施法方增加 `BuffValue`、给目标方扣除 `MagicValue`。与即死组合时先结算 SP，再处理即死。受击回复 SP 读取 `WoundedAddBuff` 指向的自身即时效果，目标受击存活后结算。

可破坏物占格，可跨回合保留，不预约技能，不计入胜负。退场时按配置范围结算伤害、即时治疗、沉默或禁止闪避。伤害可引发其他物件退场。沉默取消尚未执行的技能，并退还预扣 SP。整场推演的击退先结算命中，存活的普通目标移到障碍前。碰撞伤害按被推者最大 HP 与配置倍率计算，作用于被撞者。独立的首回合预测和几何覆盖分析仍排除碰撞。

敌方 `MainTargetType = 1` 按 `MainTargetValue` 指定的零起始格号选敌，忽略集火、嘲讽和避开主目标。指定格为空时仍从该格计算范围。缺少格号或超出当前棋盘时停止整场推演。范围 28 选取偶数格。

`DeathZone` 作用于格子。按配置区分主目标直伤和其他格的死亡区域，保留空格。准备快照的 `deathCells` 记录我方禁用格号和剩余回合，永久区域用 -1 表示。布阵和召唤排除禁用格。眩晕跳过整个行动，沉默只限制技能。`InstantDeath` 子类 1 先清除可驱散的增益，再结算即死。即死不产生伤害事件。

闪避按每段、每个目标分别判定。成功时跳过本段伤害、连锁和受击效果。`Dodge` 子类 0 每次成功后按配置降低概率，子类 1 消耗次数。禁止闪避状态和自爆跳过闪避判定。集火优先于嘲讽。常规选敌先跳过带有 `BuffParent` 子类 6 的单位，全部存活者都带此状态时照常选取。范围伤害仍可命中该单位。无直伤的敌方集火和沉默按选定范围施加，不增加连锁。

即时 `DotDamage` 可按施法者或目标的最大 HP、当前 HP、物攻或魔攻取值。真实伤害不暴击，纯粹伤害穿过护盾。双方可按主副目标、状态组、属性、攻魔类型、普通减益数量、连锁倍数或连锁上下限切换伤害。原伤害与条件伤害分别读取命中人数对倍率的修正。条件替换可切换为真实或纯粹伤害。部分敌方技能满足条件后改为即死。`EnhancedDamage` 子类 3 和 4 按命中前的连锁数判断是否达到下限或未超过上限。

即时 `DotDamage` 子类 30 按施法者的普通增益条目数加算倍率，70 按目标的普通减益条目数加算。子类 80 和 90 分别按目标和施法者在指定普通状态组中的总层数乘算，未叠层的状态各计一层。子类 51 将施法者当前护盾总值乘以配置倍率，截断后加到防御结算前的伤害。每段重新判断条件，替换后的直伤仍命中当前对象。主目标前置驱散在本段伤害前执行，后置驱散会影响下一段的状态计数。

我方 `BuffTurnChange` 只延长按回合计时的普通状态。子类 1 延长自身增益，子类 2 和 3 在单段技能中分别延长目标身上由自己施加的减益和所有来源的减益。增加持续时间时保留已经过的回合。自身 `BuffParent` 子类 5 可按普通增益数量下限触发属性强化或增益延长。

`ChainBuff` 增加每击产生的连锁数，`ChainBonusBuff` 增加每层连锁的伤害倍率。两者的子类 0 来自攻击者，子类 1 来自受击者。连锁条件按计入本击增量后的数值判断，本击伤害按命中前的层数计算。目标标记按效果表顺序在直伤前或直伤后生效。`BuffGroupCheckAddBuff` 子类 0 在攻击后统计携带指定普通状态组的存活单位。`MagicValue` 为 0、1、2 时分别统计双方、己方、对方。每个单位只计一次，施法者的连锁伤害加成或增伤按配置叠层并受层数上限约束。

`ChainAddBuff` 每段取各目标连锁增量的最大值，依此次数给施法者追加属性强化，后续段使用新面板。自身指定效果达到要求层数时可触发连锁增伤。`ChainKeeperBuff` 在切换行动方时保留连锁，最多保留当前有效上限之和，效果消失后恢复常规清零。

易伤可以施加给自身、己方全队或攻击目标。子类 0 对两类攻击都生效，子类 1 和 2 分别限定物理和魔法攻击。子类 3 至 7 依次限定攻击者的火、水、风、暗、光属性，8 限定召唤物，9 匹配伤害效果组。易伤可按目标状态组、减益数量或本段连锁切换。副目标替换为空效果的集火只施加给主目标。敌方 `BuffParent` 子类 5 支持按状态组或主目标判定的部分追加效果。主目标用沉默替换易伤时，其他命中目标仍获得易伤。自身状态组可触发复活、增伤或缩短自身各服装冷却。条件不死要求指定效果达到配置层数。未支持的替换条件或关联状态会限制整场推演。

`BuffParent` 子类 7 和 8 分别免疫物理和魔法攻击的伤害，子类 10 在受到致命伤害时保留 1 点生命。即死单独结算。双方自身的 `BloodBlessing` 子类 0 在首段攻击前，按当前生命与生命计算上限中的较低值扣血一次，跳过护盾并强化配置指定的属性。恢复准备盘面时只重算属性。

双方 `StatBuff` 可根据目标服装的攻击类型选择物攻或魔攻削减。属性 14 同时修正双防，物防取 `BuffValue`，魔防取 `MagicValue`。`Barrier` 子类 0 减免两类伤害，1 和 2 分别限制物理和魔法。按配置对自身、全队或施法者周围生效，多个减伤倍率相乘。计数方式 1 在目标受击后消耗次数。

`Pressure` 子类 0、属性 0 按正向属性加成之和计算压制，保留基础属性和负向修正。多个压制倍率相加，正向加成最多降至零。前置压制从首段生效，后置压制在首段结算后生效。驱散、到期和恢复准备盘面时重算属性。

我方 `Aura` 子类 0 支持施法者周围的属性、护盾和减伤光环，敌方支持范围 12、21 的减伤光环和条件施加的目标属性光环。属性 11 分别按 `BuffValue` 和 `MagicValue` 增加属性伤害和暴击率。光环保留施放时的爆发档位。同一子效果号在同一目标上只取一次。换位、击退、到期、驱散和施法者阵亡时重算覆盖及面板。续算需要能从快照辨别子效果倍率。全队治疗不受光环半径影响。光环护盾使用计数类型 3 的 `EnergyGuard` 子类 1。入场时按来源面板与 `BuffValue` 计算护盾上限。仍在覆盖范围内时保留余额和吸收顺序，耗尽也保留实例。每个单方回合末按当前来源面板与 `MagicValue` 恢复，最高为原上限。离开范围后移除，再次进入时重新生成。

`EnhancedDamage` 子类 0 直接增伤，6 要求目标带有指定状态组，11 和 12 分别要求目标命中前的生命比例不低于、不高于 `MagicValue`。自身增伤参与本次攻击，受击触发的增伤从触发后生效。普通伤害和纯粹伤害把攻击者增伤与目标易伤相加，真实伤害只计算攻击者增伤。真实和纯粹伤害在属性修正后计算增伤，跳过减伤屏障。

我方 `Summon` 支持继承施法者面板、按格号升序寻找空格的单体召唤效果。同次行动可依次召唤不同角色并给施法者附加减伤。阵亡格和已入场的召唤物占格。召唤物从下一我方回合起参与布阵、排序和技能选择，可独立自爆或按以自身为中心的斜角范围叠加属性强化。技能冷却结束后可再次召唤，按实际空格入场。每个实例独立记录编号、状态、冷却和出手顺序，退场后格子可再用，编号不复用。自爆和召唤物阵亡只移除该实例。施法者阵亡时移除其召唤物，返还尚未行动的召唤物已预约的技能 SP。胜负与是否减员按普通队员计算。逐轮搜索分别保留常规路线和重召路线，避免仅因召唤物增加总 HP 淘汰保留 SP 的路线。

我方 `Transformation` 子类 0 的 `BuffValue` 是外观编号。持续期间再施放原技能时免 SP、忽略原技能冷却，沿用首次施放记录和变身剩余回合。沉默仍阻止施法。变身结束后按原服装的使用回合和冷却判断可用性。伴随的持续伤害、暴击伤害强化及护盾独立结算。

我方纯持续伤害的全体技能逐段判断闪避、受击和连锁，回合末结算持续伤害。普攻支持单体和全体。属性光环在主效果列表中重复引用同一被动子效果时，按范围只生成一份。

敌方 `Summon` 支持按格号升序选空格、取召唤物自身面板的配置。按配置顺序处理多个召唤效果，每个最多生成 `MagicValue` 个单位，阵亡格和可破坏物占格。按本场编队倍率计算基础生命、物攻和魔攻，保留两位小数后取整。每个单位有独立的局部编号、技能预约和冷却。客户端 1218 生成敌方召唤物时清空预约服装列表，只登记当前服装。下一轮从队尾按剩余 SP 预约。召唤物阵亡或自爆后移出队列，空格可重新使用。胜负检查排除可破坏物和召唤物。无法取得召唤物面板、技能使用率或编队倍率时，整场推演会报告缺失数据。

`EnergyGuard` 子类 0 逐击抵扣，耗尽时移除。子类 1 保留护盾上限，按配置恢复。复活按最大 HP 恢复并处理配置的追加状态。即时和持续治疗按配置选择施法者或目标的属性，回复量不超过目标缺失的 HP。

直接驱散按组号或增减益类型判定。按类型移除时跳过排除组，无限、被动及来源类型 5 的状态保留。我方范围 21 的 `BuffGroupCancel` 子类 6 只吸收可清除的普通减益。每清除一条，范围内的存活队员各获得一次配置指定的增伤，受叠层上限限制。属性效果按在场状态重算，包含攻击、防御、暴击率、暴击伤害、属性伤害和抗性。

我方自身 `Immune` 子类 1 按 `BuffImmuneGroupTable` 查询治疗限制。当前支持单条指定组的 `Heal` 规则，生效时清除同组普通治疗，持续期间拦截同组新增治疗。无限和被动效果除外。缺失免疫组或不支持的规则会阻止整场推演。

我方 `HitCountReactiveBuff` 子类 0 标记目标后，后续直接命中按标记施加者的面板计算普通伤害，再乘标记倍率，合并扣血。追加值不独立增加连锁或触发受击，持续伤害、碰撞和反击不触发追加。

`WoundedAddBuff` 子类 0 支持按自身或攻击者属性反击，目标可为攻击者或其全队。受击还可按配置对自身、己方全队或攻击者施加附加状态，包括护盾。子类 10 按本段护盾吸收前的伤害值乘以倍率，再按反击者的攻击类型和攻击者的防御结算。反击不增加连锁，也不再次触发受击效果。

本回合搜索只接受直接击杀。随机暴击按未触发估算，按累计额外伤害检查提前击杀使后续技能换目标的风险。满暴击率按面板暴伤估算。首轮受限搜索不启用召唤。不能解析的我方服装技能单独禁用并在看板提示。候选胜局须重新推演通过才能执行。实际战斗存在模型未覆盖的效果和随机分支。

排查时先看 `solver.Notices`。整场解析遇到未支持的效果时，提示中的“角色”后的局部编号对应快照的 `board.blue.units[].id` 或 `board.red.units[].id`。按编号查到角色和服装，再核对 `rules.effects` 下的 `ClassType`、`SubType`、`BuffApplyType` 和关联效果。解析器会在第一个不支持的组合处停止，提示不能用来统计所有缺失机制。跨回合缺少死亡区域或固定格号时，需重新采集准备快照。

离线复现独立求解问题时，把 `snapshot-field` 的准备快照按[样本收录规则](../tests/Bd2Vacuum.Tests/Cases/README.md#收录与更新)整理后交给 [FieldTests](../tests/Bd2Vacuum.Tests/FieldTests.cs)。准备快照保留预扣前 SP 和初始站位。它不包含客户端结算事件，不能用来验证实际伤害。

### 角色章节与批量评测

[批量评测](../tools/Bd2Vacuum.Replay/Benchmark.cs)接受单份准备快照、独立战斗配置或只含这两类 JSON 的目录。目录会递归读取。快照缺少 `turn` 时按第 1 回合计算。每场限时 30 秒，只搜索整场方案，不运行锁定站位或顺序时的本回合搜索。

```powershell
dotnet run --project tools/Bd2Vacuum.Replay -c Release -- bench tests/Bd2Vacuum.Tests/Cases
```

[角色章节配置](../tools/Bd2Vacuum.Replay/CharacterPack.cs)需要用 `export-all-tables` [导出含任务、队伍和成长数据的战斗表](#扫描战斗表)，另选一份普通野外战斗首回合快照提供通用规则和双方起始 SP。以下命令分别生成第三章和第四章配置，输出目录须为空或尚未创建。

```powershell
$tables = 'artifacts/agent/battle/tables-1218-all.json'
$reference = 'tests/Bd2Vacuum.Tests/Cases/Field/Dodge.json'
foreach ($pack in 1003, 1004) {
    dotnet run --project tools/Bd2Vacuum.Replay -c Release -- cards $tables $reference $pack "artifacts/agent/cards/$pack"
}
dotnet run --project tools/Bd2Vacuum.Replay -c Release -- bench artifacts/agent/cards
dotnet run --project tools/Bd2Vacuum.Replay -c Release -- bench-openings artifacts/agent/cards
```

`cards` 读取 `PackChar` 章节中 `ConditionType = 3` 且 `MagicValue` 只指定一个编队的任务。按 `CharGroupId` 取队员和等级，核对 `UsePackTemporary`，以默认服装、零级技能和满血开局。敌方站位、行动顺序、倍率和系统效果取自编队表。需要剧情服装、禁用角色或无法确定服装顺序的任务会报告原因。概率预约以编队号为随机种子。生成的配置只用于离线评测，起始 SP 和敌方预约需另用实机快照核对。

`bench-openings` 只接受角色章节首回合配置。默认每场用种子 0 抽取 12 次敌方预约，按技能顺序、使用概率、冷却、控制状态和共享 SP 确定开局。相同预约只求解一次，每种开局输出一行，`seed` 为种子，`actions` 为按敌方出手顺序排列的服装编号（0 表示普攻），`weight` 为出现次数。各开局分别求解，均用相同的 512 组独立于求解的随机序列复测固定行动。每场按权重统计有解和全胜比例，未找到胜局记零胜，异常或超时另列。报告时同时列出抽样总数和去重后的开局数。抽样不保证覆盖全部组合，频数不代表实机重试成功率。在目录后追加正整数次数和整数种子（如 `bench-openings artifacts/agent/cards 64 42`）可扩大或更换样本。固定输入对照仍用 `bench`。

`bench` 每场输出一行 JSON。失败时检查 `error` 或空的 `rounds`。任一场失败或目录为空时退出码为 1。

| 字段 | 含义 |
|---|---|
| `ms`、`FirstWinMs` | 求解总耗时和首次找到候选胜局的耗时，单位为毫秒 |
| `Expansions` | 推演的我方行动组合次数，包含搜索内部复测 |
| `allocated` | 求解期间当前线程累计分配的字节数，不含盘面解析和外部复测，不能用作峰值内存 |
| `rounds` | 方案需要的我方回合数 |
| `wins`、`samples` | 固定方案用独立的 512 组随机序列重放的胜局数与总次数，只描述模型内的结果 |

#### 分项核对

[核对工具](../tools/Bd2Vacuum.Replay/BattleAudit.cs)读取战斗表和样本目录。命令末尾可追加一份或多份[完整战斗记录](#战斗采样)，每份使用不同文件名。报告写到样本目录之外。以下示例不传实机记录。

```powershell
$dir = 'artifacts/agent/battle'
dotnet run --project tools/Bd2Vacuum.Replay -c Release -- audit "$dir/tables-1218-all.json" tests/Bd2Vacuum.Tests/Cases > "$dir/audit.json"
if ($LASTEXITCODE -ne 0) { throw '请检查报告中的 cases 和 live.traces' }
$report = Get-Content -Raw -Encoding utf8 "$dir/audit.json" | ConvertFrom-Json
$report.parsing.bySide
$report.parsing.generated
$report.settlement
$report.restoration
$report.live
```

| 字段 | 计数范围 |
|---|---|
| `parsing` | `parsed / eligible` 按阵营、服装、技能等级和爆发档位统计整场静态解析。排除未归类、无技能效果和引用不完整的组合。`groups` 按类型、子类、计数方式和能否叠层列出持续或光环配置 |
| `parsing.generated` | `passed / cases` 按效果号独立施放和还原，再比较下一单方回合的结算。光环子效果随父效果检查，`verifiedIds` 含子效果。`unreferenced` 统计未被技能引用的独立用例。`errors` 按效果号列出失败原因 |
| `settlement` | `verifiedVictories / samples` 统计能找到方案且逐击重放获胜的样本。未找到胜局也会计入分母，原因见 `cases` |
| `restoration` | `restored / snapshots` 仅统计输入中已带效果的准备快照。`matched / checkpoints` 统计模拟胜局途中带效果的我方准备回合。按客户端字段重新读取效果，用同一组随机序列核对行动、伤害、角色面板、效果、SP、预约、技能记录和胜负 |
| `live` | `verified / supplied` 统计通过整场逐击核对的客户端记录。后续每个我方回合用当轮 `before` 的预扣前 SP 和 `ready` 的独立盘面续算，对照连续推演。`matched / checkpoints` 单列这些回合。未提供记录时两项分母均为零 |

候选配置按 `BuffTurn > 0` 或光环计数类型 3 筛选。`groups[].untested` 列出未参与角色状态还原的效果号。击退的回合字段表示距离，显示特效、即死和死亡区域也不作为角色持续状态还原。独立用例直接施加选定的效果，不验证原技能的触发条件、站位、施法顺序或来源可用性。没有技能引用的普通配置只做隔离检查。

各项分母独立。静态解析通过不能推定结算正确，模拟检查点不计入实机核对。出现独立用例失败、样本失败、续算差异、记录核对失败或样本目录为空时，命令返回非零状态。静态未解析项见[扫描战斗表](#扫描战斗表)。

### 教材配置与求解

[第 11 组样本索引](../tests/Bd2Vacuum.Tests/Cases/README.md#战术教材)列出每关的配置和回归点。下面两组命令的输入不同。已有教材配置时无需启动游戏，可直接运行以下命令。

```powershell
$case = 'tests/Bd2Vacuum.Tests/Cases/Tactics/11/1.json'
dotnet run --project tools/Bd2Vacuum.Replay -c Release -- coverage $case
dotnet run --project tools/Bd2Vacuum.Replay -c Release -- solve $case
```

导出配置或对照实机时，先按[战斗采样](#战斗采样)读取 `$sample`，确认是目标关卡的完整记录。以下命令读取格式 2 的 JSONL，要求 V2 我方先手。回放工具按 `gameMvid` 核对游戏程序集。

```powershell
dotnet run --project tools/Bd2Vacuum.Replay -c Release -- export $sample.FullName
dotnet run --project tools/Bd2Vacuum.Replay -c Release -- verify-battle $sample.FullName
```

| 命令 | 范围 |
| --- | --- |
| `export` | 从首回合的 `before` 读取预扣前 SP，从 `ready` 读取配置。要求无初始效果。输出去除我方行动选择的 JSON，局部编号与原始记录可能不同 |
| `coverage` | 对每个带直接伤害的技能搜索击退顺序和列分配，按覆盖敌人数优先、击退次数少优先排序。输出中 `#配置内编号@客户端格号` 最后一人为施法者，之前的角色使用击退。只算几何覆盖，排除碰撞，保留基础 SP 缺口，不计死亡、召唤、动态范围和后续行动 |
| `solve` | 按下表的行动范围搜索，从开局用逐击模式重放选中的方案，确认胜利且没有多余回合才输出，不保证最优。标准输出为方案 JSON，含复测的我方行动组合推演次数和我方行动回合数写入标准错误 |
| `verify-battle` | 从首回合输入连续推演到我方胜利。后续回合只读取我方布阵与行动指令作为输入。逐步核对出手、选敌、伤害、HP、连锁、格号、效果、双方 SP、回合末技能记录、效果层数、护盾余额和上限、闪避次数、按命中人数计算的强化、存活角色攻防、属性伤害、属性抗性与胜负。必须有从第一回合到胜利的完整采样 |

第 11 组九关均可用仓库里的配置运行 `coverage` 和 `solve`。整场核对另需从首回合到胜利的原始记录。整场推演需要敌方服装预约顺序。换回合重置连锁，保留血量、状态和每套服装的技能记录。每次我方行动前只为存活角色布阵，按敌方各自的服装顺序预约冷却已结束且 SP 足够的首个技能。求解器只按战斗配置选择搜索策略，组号和关卡号用于标识方案。

我方普攻配置完整时，队列搜索最多推演六个我方回合。[队列搜索](../src/Bd2Vacuum.Battle/Search/RoundSearch.cs)在敌方有即死技能、条件即死或死亡区域，或我方为三人以内非召唤队时枚举普攻、击退和可支付的各级技能组合。其余队伍只尝试部分技能组合，快速分支使用基础档技能。每轮常规路线保留至多 6 个候选，有爆发配置时上限为 24。重复召唤的路线单独保留，使用相同的上限。单只自爆召唤物走队列搜索，重试时优先避开已提交的首轮。历史动作按角色、召唤物战斗编号、格号、服装、爆发和出手顺序核对。短程搜索和缩短召唤路线时也使用同一筛选条件。第 1、2、4、9 关的离线配置缺少普攻范围，使用击退与技能的短程搜索，最多三个单方回合。

普攻完整的三人以内非召唤队在首回合全员存活、无初始效果、敌方均预约技能且不涉及伤害、即死、状态攻击或召唤，我方 SP 不足以全员施法时，首次求解会限量尝试先击退积攒 SP、下轮再施法。未找到胜局时继续常规搜索。

整场求解时，四人及以上的非召唤队遇到没有即死技能的敌方，会先轮换首轮先手并枚举各列站位，保留首轮击退组合。后续回合先固定出手顺序，尝试技能与普攻。未找到胜局时从本次准备盘面按常规范围继续搜索，两次搜索共用同一时限。求解结果须通过胜局重放，不保证回合数最少。

| 关卡 | 搜索范围和结算规则 |
| --- | --- |
| 1 | 全员击退开局，合并敌方剩余 HP 和格号相同的开局。敌方施加自身或全队强化。支持嘲讽、场地效果和条件伤害 |
| 2、4 | 双人队先击退，末位使用可附加复活或缩短自身冷却的无爆发技能。枚举我方两人的不同格号组合，按敌方技能范围计算反击。要求我方两人存活且技能冷却结束。第三回合按爆发等级总和从低到高搜索可支付的组合 |
| 2 | 减伤按直击次数消耗，持续伤害按来源叠层并在回合末结算。爆发可增加段数、直接或条件伤害倍率及持续伤害倍率 |
| 3 | 枚举不能再追加直接伤害技能的可支付组合，其他角色在普攻和击退间选择。无技能可用时全员普攻。每种列分配采用一种前后排排法。敌方行动后只保留我方全员存活的方案，按敌方总剩余 HP 少、我方总剩余 HP 多优先保留至多六种敌方盘面。支持普攻、连锁增量、逐击增减 SP、魔防削减与过期、真实伤害和备用服装和光环护盾 |
| 4 | 致命伤先扣至 0，复活时保留连锁并附加减伤，再施加本次攻击的易伤。支持敌方改变我方技能冷却和命中人数影响物攻 |
| 5 | 按列布阵并跳过阵亡格，同列队员可替换最前排。换位后从准备盘面重新结算。仅在我方行动只依赖列号、没有在场持续效果且原队员均留场时复用我方结算，敌方仍按新站位行动。允许延后召唤和冷却后重召。即死不产生伤害事件，普通角色阵亡后占格，仍可被范围技能扫到并记连锁。召唤物即死后退场。敌方备用服装先为目标方恢复 SP 再结算即死。搜索区分存活阵容、我方 SP 和敌方存活与站位，按敌方剩余 HP 减我方剩余 HP 从小到大保留候选，至少一名非召唤角色须存活 |
| 6 | 按格号升序在首个空位召唤，召唤物继承施法者面板，可普攻、击退或自爆。自爆先造成伤害，再削减魔防并退场。搜索只考虑自爆与其他直接伤害技能同回合使用。前两轮枚举前后排，要求敌方行动后全员存活。按我方 SP 和敌方存活、站位合并候选，常规路线和重召路线各优先保留敌方剩余 HP 低、我方剩余 HP 高的六种盘面。若无碰撞胜局需要重复召唤，另查允许碰撞时能否提前获胜 |
| 7、8 | 嘲讽与护盾角色单独站最后一排。按列和出手顺序枚举普攻、击退及可支付的各级技能，保留反击后全员存活的至多 24 种盘面。集火优先于嘲讽。护盾按施法者魔攻计算，逐击抵扣，耗尽后移除。回合末持续伤害触发复活时清空旧状态，新嘲讽从下一回合开始计时 |
| 7 | 技能消耗修正从下一回合生效。同一角色的修正总量按战斗常量限制，修正后的基础消耗最低为零，再加爆发费用。耗费增伤按本次预扣额计算。敌方存活和格号相同的候选按是否用过护盾分组，组内优先保留更多 SP |
| 8 | 按我方 SP 和敌方存活、格号合并候选。支持爆发增加段数、易伤倍率、条件伤害倍率和自身属性伤害。重新施加同一来源的易伤会刷新持续时间和效果顺序 |
| 9 | 三人全员击退开局，枚举不重叠的站位和出手顺序，要求敌方行动后全员存活。第三回合先击退两次，末位施法须覆盖全部敌人。技能预扣 SP，击退后才恢复 SP。支持按命中人数增加伤害倍率、按目标身上的指定效果组计数并提升持续伤害 |

整场核对以逻辑盘面为准。胜利时表现层可能提前结束，第 2 关最后一批我方持续扣血可留在未播放事件中。用 `--battle-trace` 区分已播放和剩余伤害。缺少配置、机制未实现或限定搜索范围内找不到胜局时，均不能据此判断关卡无解。

**实机执行会点击客户端并推进战斗，未通关关卡也会记录进度。** 使用开发采样包，在教材列表先发 `status` 核对组号、关卡和空闲状态。将 `solve` 成功输出的 JSON 保存为 `artifacts/agent/battle/plan.json`，核对 `group`、`stage` 和 `turns` 后再按[战斗采样](#战斗采样)发送 `play`。每名角色的 `character` 是角色表号，`cell` 为从 0 开始的客户端格号，`costume` 为 -1 表示击退，0 表示普攻，正数表示使用指定服装技能。`burst` 为 0 至 3 的爆发等级，省略时为 0，普攻和击退只允许 0。召唤物从入场后的下一次布阵开始填写，使用 `pet: true` 匹配场上唯一的召唤物。`stop` 可停止后续操作，已经提交的行动继续结算。执行结束后检查最新样本并清理临时方案和采样。

## 构建发行包

1. 核对[业务项目](../src/Bd2Vacuum/Bd2Vacuum.csproj)的 `GameVersion` 和[混淆名称表](probe-symbols.md)中的客户端、游戏 MVID。客户端变化时先按[适配流程](probe-adaptation.md)验证。
2. 将业务项目的 `Version` 设为高于已发布正式版的三段数字版本，同步名称表中的业务版本。按[发版指南](release.md#最低加载器版本)独立核对业务项目的 `MinimumLoaderVersion`，非必要不提升。
3. 用 `git status --short` 检查待发布源码，确认目标提交包含[稳定壳项目](../src/Bd2Vacuum.Loader/)、[业务项目](../src/Bd2Vacuum/)和[更新测试](../tests/Bd2Vacuum.Tests/UpdateTests.cs)。从该提交构建正式包。以下命令强制运行测试，只生成本地文件。

```powershell
dotnet run --project tools/Bd2Vacuum.Build -- --release
```

正式包默认位于 `artifacts/publish/{业务版本}-win-x64/release/`，可用 `--output-directory` 指定。使用 `--agent` 时见 [Agent 构建与中间产物](#agent-构建与中间产物)。

### 发布到 GitHub

在 [Bd2Vacuum Releases](https://github.com/etnAtker/Bd2Vacuum/releases) 创建发行版。以业务版本 `0.9.1` 为例，按下表填写。

| 项目 | 填写要求 |
|---|---|
| 标签和目标提交 | 使用小写 `v` 加三段业务版本号，如 `v0.9.1`，指向构建所用的提交。去掉 `v` 后须与清单的 `version` 完全相同 |
| 标题 | 与标签一致，如 `v0.9.1`。标题不参与版本判断 |
| 发布说明 | 按[标题和正文](release.md#标题和正文)用短列表概括用户可见的变化。升级条件变化时补充必要提示 |
| 发布状态 | 附件齐全后发布为正式版。更新程序跳过草稿和预发布版，按数字版本排序，不依赖 Latest 标记 |

从同一次正式构建中选择以下三个附件，保持文件名和大小写。无需另传 `current.zip`、单独的 DLL、调试符号或 BepInEx 压缩包。

| 附件 | 内容 |
|---|---|
| `Bd2Vacuum-{业务版本}.zip` | 含 `BepInEx/config/BepInEx.cfg` 的 BepInEx 压缩包、稳定壳与许可证、`BepInEx/Bd2Vacuum/current.zip` |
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

离线测试可独立编译任务代码，完整构建的测试直接引用刚生成的插件 DLL。两种方式均从测试程序集读取[战斗回归样本](../tests/Bd2Vacuum.Tests/Cases/README.md)。可选的 `--measure` 使用固定规模的合成输入测量路线搜索和材料预估。游戏内的实际帧耗、中文显示、覆盖层下点击、失焦和输入释放需要在匹配客户端由用户验证。

## 模块职责

- [稳定壳](../src/Bd2Vacuum.Loader/Loader.cs) 是唯一的 BepInEx 插件入口，通过[接口](../src/Bd2Vacuum.Loader/Contract.cs)在主线程分发更新与绘制。它只按程序集名定位游戏 MVID，不引用游戏业务类型。
- [模块切换](../src/Bd2Vacuum.Loader/RuntimeSwitcher.cs)按[业务包与备份](#业务包与备份)流程交接。它等待旧模块释放输入、撤销补丁和结束后台计算，再跨帧加载新副本。停用后保留控制器和清理任务，重新启用时仍须等待清理完成。
- [Plugin.cs](../src/Bd2Vacuum/Plugin.cs) 管理业务模块的启动校验、热键、调度、配置和日志。任务执行时通常每 100 毫秒决策一次，钓鱼每 40 毫秒一次。模拟输入按游戏帧推进。
- [Tasks](../src/Bd2Vacuum/Tasks/) 包含会话、业务值和纯数据规划。[TaskRunner](../src/Bd2Vacuum/Tasks/TaskRunner.cs) 保证同一时刻最多有一个未完成动作，按后续帧确认。地图搜索和装备预估在后台读取已提取的 C# 数据，按条件复用结果，过期任务取消。
- [战斗核心](../src/Bd2Vacuum.Battle/)负责配置解析、选敌、行动结算和方案搜索。[回放工具](../tools/Bd2Vacuum.Replay/)与业务模块共用配置解析逻辑。野外任务使用准备快照，教材任务按内嵌攻略执行。
- [Game](../src/Bd2Vacuum/Game/) 在 Unity 主线程访问游戏对象、定位控件和执行通用模拟输入。游戏版本变化遵循[适配 SOP](probe-adaptation.md)。
- [失焦静音](../src/Bd2Vacuum/Game/FocusAudio.cs)记录 Unity 的 `AudioListener.volume` 并将其设为零。FMOD 主总线就绪后，若尚未静音，插件将其静音。恢复焦点、关闭选项或停用插件时，恢复 Unity 原音量，只解除插件设置的总线静音。
- [UI](../src/Bd2Vacuum/UI/) 负责 IMGUI 界面。[表格](../src/Bd2Vacuum/UI/Tables.cs)中的表头与各行共用列坐标。战术教材和[战斗求解看板](../src/Bd2Vacuum/UI/BattleSolver.cs)用 `TurnRow` 展示出手顺序、站位和行动。传入的站位已经由 `GameReader.GuideCell` 转为画面格号。左栏按 `TaskOrder` 排列，用 `TaskKind` 标识选中的任务。开始、排序和测试操作提交到 Update。设置控件只在值发生变化时请求保存，Update 在处理任务操作前写入配置，失焦和停用时提交尚未完成的数字编辑。面板内真实点击和拖动通过游戏输入适配器隔离，虚拟指针仍交给游戏 UI。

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
