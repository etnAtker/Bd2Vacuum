# 开发与构建

[返回 README](../README.md) · [使用指南](usage.md) · [通信与任务配置](protocol.md)

本项目的开发目标是通过规则自动执行棕色尘埃2的游戏操作。当前仅预置“自动主线探索”一个 routine，通过快速探索和内置自动战斗推进困难 / 超难剧情；引擎的扩展方向与这个预置任务的覆盖范围分别说明。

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

发行包包含桌面应用、原生渲染库、`routines/`、`probe/`、MIT 许可证及第三方声明。探针包记录构建时游戏主程序集的 MVID，安装和启动时校验该值。构建只读取游戏程序集，不安装探针或操作游戏。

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

测试覆盖状态转移、观测确认、点击中断重试、输入释放、命名管道及安装器的文件写入范围，不连接真实游戏。

可对包含点击按住期间出现遮罩的会话日志进行离线回放：

```powershell
dotnet run --project tests/Bd2Vacuum.Tests -c Release -- --trace "<会话 JSONL>"
```

发行程序支持独立 GUI 自检，输出目录可以放在系统临时目录：

```powershell
.\artifacts\publish\Bd2Vacuum.exe --self-test "$env:TEMP/Bd2Vacuum-gui-check"
```

自检使用隔离命名管道与任务副本，检查页面、编辑、状态图和交互配色，不连接真实游戏或发送游戏点击。

涉及输入或任务逻辑的修改，还应在用户授权下验证真实游戏中的剧情、直接开战、战前剧情、自动战斗、结算和奖励流程。后台及遮挡场景、暂停、停止和异常断连的输入释放也需要实际验证；离线测试不能替代这些行为检查。

## 模块职责

| 路径 | 职责 |
|---|---|
| [src/Bd2Vacuum.Gui](../src/Bd2Vacuum.Gui/) | Avalonia 界面、版本展示、编辑器和报文观测 |
| [src/Bd2Vacuum.Core](../src/Bd2Vacuum.Core/) | 协议客户端、YAML 解析、状态机、输入生命周期和安装器 |
| [src/Bd2Vacuum.GameProbe](../src/Bd2Vacuum.GameProbe/) | Unity 主线程上的状态读取、控件定位、通用模拟输入和管道服务 |
| [src/Shared](../src/Shared/) | 桌面端与探针共享的协议模型 |
| [routines](../routines/) | 随发行包提供的任务 |
| [tests/Bd2Vacuum.Tests](../tests/Bd2Vacuum.Tests/) | 独立状态机、协议与安装测试 |
| [tools/Bd2Vacuum.Build](../tools/Bd2Vacuum.Build/) | 固定依赖准备、编译、NativeAOT 发布和打包 |

桌面端使用 System.Text.Json 源生成和显式 YAML 节点映射保持 NativeAOT 兼容。探针使用游戏自带 Newtonsoft.Json，不把桌面端的 .NET 运行时注入游戏。

## 扩展 routine

新增游戏流程时，通过 `.routine.yaml` 文件定义订阅、条件、动作、状态转移和确认规则，先复用已有数据组和控件标识。当前随包预置文件只有 [auto-main-story.routine.yaml](../routines/auto-main-story.routine.yaml)。

所需状态或控件尚未接入时，同时扩展共享模型、探针读取与对应测试。当前执行器还包含主线章节、难度及战败的范围约束；扩展到其他业务时需要一并评估这些约束。流程决策留在桌面端，探针提供观测与通用输入，协议细节见[通信与任务配置](protocol.md)。

源码、任务、配置模板、文档和许可证进入版本控制。本地配置、IDE 状态、依赖缓存、构建输出、运行日志和自检图片不提交。
