# 开发与构建

[返回 README](../README.md) · [使用指南](usage.md) · [通信与任务配置](protocol.md)

本项目通过 C# 内置任务自动执行棕色尘埃2的游戏操作。内置“自动主线探索”和“珍藏集装备补缺”，分别负责困难 / 超难剧情推进和通用装备四品质收藏制造。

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

[构建工具](../tools/Bd2Vacuum.Build/Program.cs)依次准备 BepInEx、编译探针、运行离线测试、发布 Windows x64 NativeAOT 应用，并组装探针包与许可证。默认输出为 `artifacts/publish`。省略 `--test` 可以只构建打包。

| 参数 | 用途 |
|---|---|
| `--prepare-dependencies` | 只准备固定版本 BepInEx 编译引用 |
| `--game-directory "<游戏安装目录>"` | 本次构建临时覆盖本地配置，不修改配置文件 |
| `--output-directory "<发行目录>"` | 指定发行目录，便于当前版本运行时另行打包 |
| `--test` | 在发布前运行离线测试 |

直接使用 `dotnet build` 或 `dotnet msbuild` 时，`-p:GameDirectory` 同样优先于本地配置。

发行包包含桌面应用、原生渲染库、`probe/`、MIT 许可证及第三方声明。探针包记录构建时游戏主程序集的 MVID，安装和启动时校验该值。构建只读取游戏程序集，不安装探针或操作游戏。

BepInEx 包固定为 5.4.23.6 Windows x64，首次下载后校验 SHA-256。依赖版本与许可证见[第三方声明](../THIRD_PARTY_NOTICES.md)。

## 编译与测试

使用本地配置编译整个解决方案：

```powershell
dotnet build Bd2Vacuum.slnx -c Release
```

单独运行离线测试：

```powershell
dotnet run --project tests/Bd2Vacuum.Tests -c Release
```

测试覆盖状态转移、观测确认、点击中断重试、输入释放、命名管道、装备四品质收藏缺口与配方匹配、批量制造确认、次数和材料预估，以及安装器的文件写入范围。测试使用离线观测。

可对包含点击按住期间出现遮罩的会话日志进行离线回放：

```powershell
dotnet run --project tests/Bd2Vacuum.Tests -c Release -- --trace "<会话 JSONL>"
```

发行程序支持独立 GUI 自检，输出目录可以放在系统临时目录：

```powershell
.\artifacts\publish\Bd2Vacuum.exe --self-test "$env:TEMP/Bd2Vacuum-gui-check"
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

桌面端使用 System.Text.Json 源生成、显式任务注册和编译绑定保持 NativeAOT 兼容。探针使用游戏自带 Newtonsoft.Json，不把桌面端的 .NET 运行时注入游戏。

## 扩展 routine

新增游戏流程时，实现 `IRoutine`，声明名称、观测订阅和启动校验，通过 `CreateSession` 创建独立的 `IRoutineSession`。任务用 C# 读取强类型观测、计算业务决策并保存运行状态。可以复用 `RoutineMachine` 的状态转移、稳定观测、动作确认和中断重试。

在 GUI 中显式注册 `RoutineItem`，提供任务工厂、专属面板模型及可选的配置对象，通过编译的 `DataTemplate` 关联任务视图。任务面板自行决定布局，流程图由需要它的任务维护展示阶段和连线。

配置页由任务实现。参数统一纳入 `AppSettings`，通过主界面的保存入口校验并写入 `settings.json`，新类型会由已有 JSON 源生成上下文收集。以 `ExecutionSettings` 保存通用执行参数，专用参数使用任务自己的强类型对象。每次执行复制参数，启动后的配置修改在下一次执行时生效。

`CommonSettingsView` 通过编译绑定展示通用执行参数和应用级通信日志开关。`AppSettings.WriteTrafficLog` 默认关闭，保存后由 `MainViewModel` 立即创建或关闭日志文件，不受任务运行状态和构建配置影响。`TrafficHistory` 在锁内维护最近 300 条、原始文本最多 16 MiB 的内存窗口，历史列表只在窗口变化且未暂停显示时同步，避免另设待处理报文队列。`tools/Clear-CommunicationLogs.ps1` 供用户预览和清理历史会话日志。

主线进度、章节难度范围和战败判断属于 `MainStoryRoutine`。统一执行器负责输入生命周期、观测中断和暂停时钟，任务会话负责自身业务约束。所需数据组或控件尚未接入时，同时扩展共享模型和探针读取。流程决策留在桌面端，协议细节见[通信与任务配置](protocol.md)。

`EquipmentCollectionRoutine` 根据真实收藏记录与配方产物选择目标，使用普通数量按钮和制造按钮执行批量制造。装备库存增量达到本批数量且游戏制造结束后才确认，未确认时不重复发送制造；次数上限按实际增加的装备件数累计。`EquipmentCollectionSettings` 保存制造范围、稀有度顺序、件数上限、结果等待超时、预估分位数和允许期望增耗。

`EquipmentCollectionPlanner` 计算选定范围的品质缺口与资源可用性。`EquipmentBatchPolicy` 根据允许增耗预计算 16 个缺口状态的批量，单批最多 10 件。对每个候选批量 b，使用容斥求得的集齐时间 T 计算 E[min(T,b)]，选择满足 b ≤ (1 + 允许增耗比例) × E[min(T,b)] 的最大整数。状态仅会保持或转向缺口子集，据此递推装备件数、批次数的期望与各自的分布；两种分布分别以本批件数和一次提交为步长。累计期望装备增耗受同一比例约束。执行时按实际资源、容量和运行额度进一步缩小批量。

`EquipmentCostEstimator` 使用同一批量策略，以 32768 份固定种子分层样本分别估算多个配方累计件数、累计制造次数与各材料总消耗的指定分位数，期望值使用策略的状态递推结果。材料按类型与 ID 汇总，同一份件数样本累计各项消耗。看板分别显示剩余制造件数与次数的期望和分位数，并根据收藏缺口更新增耗比例和制造轮数降幅，库存独立刷新。品质状态、当前配方高亮和材料折叠由任务视图维护。

源码、任务、配置模板、文档和许可证进入版本控制。本地配置、IDE 状态、依赖缓存、构建输出、运行日志和自检图片不提交。
