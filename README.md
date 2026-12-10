# 棕色吸尘器 · Bd2Vacuum

通过内置任务，自动执行棕色尘埃2的游戏操作。

[使用指南](docs/usage.md) · [开发与构建](docs/development.md) · [通信与任务配置](docs/protocol.md)

棕色吸尘器是面向棕色尘埃2的自动化执行引擎，提供 Windows x64 桌面界面。任务使用 C# 实现，游戏内探针提供状态与控件信息，桌面端负责执行和流程决策。

## 执行引擎

- **内置任务执行**由 C# 任务根据游戏观测决定下一步操作，统一执行器管理输入、确认、暂停与停止。
- **任务面板与设置**由每个任务提供专属看板和可选配置页，配置统一保存。主线任务通过业务阶段图显示进度。
- **核对状态与操作**可在 Debug 中查看实时状态、历史报文和点击回执，单独测试当前可见控件的点击。

任务执行期间接管游戏输入，暂停、停止或断连后释放。

## 目前预置的 routine

内置任务包括[自动主线探索](src/Bd2Vacuum.Core/MainStoryRoutine.cs)和[珍藏集装备补缺](src/Bd2Vacuum.Core/EquipmentCollectionRoutine.cs)。

自动主线探索通过游戏的“快速探索”和内置自动战斗，推进**困难 / 超难剧情**。它处理自动剧情、可选战前剧情、战斗入口、自动战斗开启、奖励领取和结算返回，仅推进启动时的章节和难度。章节或难度变化、战败或状态确认超时会停止。

珍藏集装备补缺读取各装备的四种品质收藏记录，按选定范围和顺序自适应批量制造，默认允许相对逐件制造增加最多 5% 的期望消耗。看板分别显示剩余制造件数与次数的期望及分位数，以绿色 ✓ 和红色 × 表示品质状态，高亮当前处理的装备，提供预计增耗和制造轮数降幅、可折叠的材料消耗预估及当前库存。预估分位数、允许期望增耗、制造范围、顺序、件数上限和结果等待超时可在任务设置中配置。

其他游戏流程通过新增 C# 任务接入，所需状态或控件尚未接入时，还需扩展探针。扩展方式见[开发指南](docs/development.md#扩展-routine)。

## 快速开始

先按[开发指南](docs/development.md#构建发行包)生成完整发行目录，然后：

1. 退出游戏，打开发行目录中的 `Bd2Vacuum.exe`，在左栏选择游戏安装目录。
2. 点击“安装 BepInEx”（按需），再点击“安装 / 更新探针”。已有 BepInEx 时，加载器安装会提示已存在并跳过。
3. 重新启动游戏，在应用中刷新进程并连接。
4. 选择目标章节的困难或超难难度，进入快速探索或战斗界面，选择“自动主线探索”并点击“开始执行”。

安装步骤、更新方式和连接问题见[使用指南](docs/usage.md)。发行目录中的原生 DLL 和探针包需要一并保留。

## 兼容范围

- 目标为棕色尘埃2的 Windows x64、Unity Mono 客户端。
- 探针以 **BepInEx 5.4.23.6 + HarmonyX 2.9.0** 为构建基线；其他加载器版本的兼容性尚未验证，安装器不会覆盖已有加载器。
- 探针校验游戏 `Assembly-CSharp.dll` 的 MVID。游戏更新导致模块标识变化后，需要重新构建并安装探针。
- 桌面发行版使用 NativeAOT，无需另装 .NET SDK、MSVC 或独立 .NET 运行时。

## 参与开发

复制 [Directory.Build.local.props.example](Directory.Build.local.props.example) 为 `Directory.Build.local.props`，填写自己的游戏目录。本地配置不提交 Git，IDE 和命令行共用配置。

准备编译引用：

```powershell
dotnet run --project tools/Bd2Vacuum.Build -- --prepare-dependencies
```

完整环境要求、Rider 配置、构建和测试入口见[开发指南](docs/development.md)。

项目、目录和命名空间统一使用 `Bd2Vacuum`，可执行文件为 `Bd2Vacuum.exe`。

## 许可证

本项目采用 [MIT 许可证](LICENSE)。第三方组件保留各自许可证，详情见[第三方声明](THIRD_PARTY_NOTICES.md)和 [licenses](licenses/)。
