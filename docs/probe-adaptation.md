# 游戏版本适配 SOP

[协作规约](../AGENTS.md) · [开发与构建](development.md) · [兼容与更新](usage.md#兼容与更新)

适用于 Windows x64、Unity Mono 客户端更新后，检查并适配 Bd2Vacuum 游戏探针。交付物是与目标游戏程序集匹配的完整发行包。安装和游戏内验证按用户授权单独进行。

## 1. 确认目标客户端和适配范围

1. 先读 [README](../README.md)，用 `git status --short --branch` 检查工作区，保留已有改动。确认用户指定的反编译目录、与当前探针对应的基线源码和目标游戏目录。
2. 从 `Directory.Build.local.props` 的 `GameDirectory` 定位 `BrownDust II_Data/Managed/Assembly-CSharp.dll`。临时指定游戏目录时，检查和构建都使用同一目录。反编译工程的引用路径可辅助定位，目录日期不能证明版本一致。
3. 读取目标 DLL 的模块标识（MVID），分别对照发行包的 `probe/game-mvid.txt` 和游戏目录下 `BepInEx/config/io.github.bd2vacuum.gameprobe.cfg` 中的 `ExpectedModuleVersionId`。缺少旧包或安装记录时，注明该项未比较。若已有匹配的发行包且仅安装版本过旧，按[安装指南](usage.md#首次安装)处理。
4. 对照目标 DLL 元数据确认新版源码中的代表性类型和成员。若源码与 DLL 不对应、必要引用缺失或关键接口含义无法确定，报告具体差异并等待确认。列出拟修改文件、核心改动和影响范围，获得授权后实施。

以下命令在仓库根目录的同一 PowerShell 7 会话中执行。先设置临时目录，再调用工具链。临时指定客户端时，将下方读取 `GameDirectory` 的命令和紧随其后的退出码检查替换为对 `$game` 的绝对路径赋值。跨系统修改时按协作规约只做静态检查。

```powershell
$env:TEMP = $env:TMP = Join-Path (Get-Location) 'artifacts/agent/tmp'
New-Item -ItemType Directory -Force -Path $env:TEMP | Out-Null
$probeProject = 'src/Bd2Vacuum.GameProbe/Bd2Vacuum.GameProbe.csproj'
$game = dotnet msbuild $probeProject -nologo -getProperty:GameDirectory
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($game)) { throw '请检查 GameDirectory' }
$assembly = Join-Path $game 'BrownDust II_Data/Managed/Assembly-CSharp.dll'
$pe = [System.Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($assembly))
try {
    $metadata = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
    $gameMvid = $metadata.GetGuid($metadata.GetModuleDefinition().Mvid).ToString('D')
    $gameMvid
} finally {
    $pe.Dispose()
}
```

## 2. 按调用关系定位游戏成员

先查[探针混淆名称与字段含义](probe-symbols.md)，确认基线 MVID、声明类型和读取位置。从 [GameReader.Capture](../src/Bd2Vacuum.GameProbe/GameReader.cs) 的订阅分支和 `Resolve` 的控件入口向下追踪，记录各处读取的业务含义。用下面的检索定位当前常见的混淆字符和按名称访问的入口，其他命名形式也要结合调用点检查。

```powershell
rg -n '[ὠ-Ὧ]+|\bField\(|GetField\(|GetType\(\)\.Name|AccessTools\.|\bChild\(' src/Bd2Vacuum.GameProbe
```

1. **先找稳定入口。** 从两版同名类、未混淆的方法、表名或控件字段入手。例如从 `PackManager.GetCurrentPackQuest` 找主线枚举，从 `QuicklyQuestUI.GetQuestDtoByIndex` 找页面选中索引和任务 DTO。分别确认业务进度与页面选择。
2. **按结构生成候选。** 在用于比较的文本中将混淆标识符替换成占位符，保留原文。对齐相同语句块，再按原文中标识符出现的位置提取候选。已确认的返回类型、嵌套类型和别名可作为下一批文件的入口。
3. **逐处消除歧义。** 同一旧名称可能对应多个新名称。按声明类型、基类、静态或实例、参数、返回类型、赋值来源和使用分支核实。尤其要区分局部变量与同名成员、同类型的多个布尔值和队列。出现次数仅用于排序，存在歧义时按调用点替换。
4. **复查逻辑差异。** 单独检查未对齐的分支、枚举值、计时单位和控件绑定。确认访问器是否会创建记录、触发回调或消耗随机数，保持观测只读。仅修改已确认的引用，检查旧名称残留和 `git diff`。
5. **同步维护字段文档。** 首次使用的混淆字段、属性、方法和类型逐项登记，包含反射字符串和回调类型名。替换或移除引用时同步修订对应行，保留其他声明类型下仍在使用的同名成员。核对源码中的名称与表格首列，逐项检查同名成员的归属，更新适用客户端、探针版本与 MVID。

临时映射、诊断工程和核验结果放在 `artifacts/agent/` 的独立子目录，验证后清理。映射可按“探针调用点、声明类型、旧成员、新成员、判定依据”记录。

## 3. 核对编译器无法覆盖的访问

用目标客户端的 Managed DLL 元数据逐项核对字符串引用。可使用[构建依赖](development.md#首次配置与-ide)中的 Mono.Cecil 离线读取。字段必须属于实际接收者或其基类，同时检查访问方式和字段类型，包括集合元素类型。

| 探针文件 | 核验重点 |
|---|---|
| `GameReader.cs`、`GameReader.Equipment.cs` | 快速探索忙碌状态、战斗结算、制造角色、配方与数量控件。制造列表和详情分别沿继承链查找角色字段 |
| `GameReader.MapResource.cs`、`GameReader.MapTalents.cs` | 章节分类、奖励缓存、服务器时间、角色库存索引。对照 [MapResourcePlanner](../src/Bd2Vacuum.Core/MapResourcePlanner.cs) 检查制伏、吸取、探查、召集的枚举数值 |
| `GameReader.MapObjects.cs`、`GameReader.MapRoutes.cs` | 怪物基类上的可制伏条件、待提交和等待结果两个非公开静态队列、出口条件与随机落点标记。静态队列由 `OverwhelmPending` 单独读取 |
| `GameReader.MapTravel.cs` | 分别从 `FieldMinimapObjectIcon` 和 `MiniMapAutoMoveItem` 追踪移动确认回调。核对 `Action.Target` 的两个嵌套类型名及捕获的 `fieldObjectType`、`fieldObjectId`，只读目标，不执行回调 |
| `GameReader.Scroll.cs`、`UnityInput.cs` | 列表条目、滚动容器、实际拖动接收者。对照 `UnityEngine.UI.dll` 检查 `StandaloneInputModule` 中按名称定位的方法及签名 |

字符串字段拼错可能在订阅对应任务后才抛出异常。回调类型名失配则可能直接缺少移动确认目标。场景节点名称、遮挡和点击命中需在游戏内验证。

## 4. 维护版本并构建验包

按[版本维护规约](../AGENTS.md#版本维护)提升 [探针项目](../src/Bd2Vacuum.GameProbe/Bd2Vacuum.GameProbe.csproj) 的 `Version` 和 [ProbePlugin.cs](../src/Bd2Vacuum.GameProbe/ProbePlugin.cs) 的 `PluginVersion`。检查 BepInEx 声明和 `hello.PluginVersion` 共用该常量。仅适配探针时保留主程序版本，通信不兼容时才提升协议版本。行为变化同步更新相关文档。

在 Windows 原生环境执行 [Agent 完整构建](development.md#agent-构建与中间产物)。命令包含离线测试。以下检查读取发行包中的实际 DLL 和游戏 MVID。

```powershell
dotnet run --project tools/Bd2Vacuum.Build -- --agent --test --game-directory "$game"
if ($LASTEXITCODE -ne 0) { throw '构建或测试失败，请检查输出' }
$mainVersion = dotnet msbuild src/Bd2Vacuum.Gui/Bd2Vacuum.Gui.csproj -nologo -getProperty:Version
$probeVersion = dotnet msbuild $probeProject -nologo -getProperty:Version
$release = Join-Path 'artifacts/builds' "$mainVersion-$probeVersion"
$plugin = 'BepInEx/plugins/Bd2Vacuum/Bd2Vacuum.GameProbe.dll'
$dll = (Resolve-Path -LiteralPath "$release/probe/files/$plugin" -ErrorAction Stop).Path
$version = [Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString(3)
$mvid = (Get-Content -Raw -LiteralPath "$release/probe/game-mvid.txt" -ErrorAction Stop).Trim()
if ($version -ne $probeVersion -or $mvid -ne $gameMvid) { throw '探针版本或游戏 MVID 不匹配' }
Get-Item -LiteralPath "$release/Bd2Vacuum.exe" -ErrorAction Stop
```

再核对包内 DLL 的 `BepInPlugin` 特性和 `hello` 赋值。若本机已装旧版，按[安装器](../src/Bd2Vacuum.Core/ProbeInstallation.cs)的三段版本格式读取 `$game/$plugin`，确认随包版本高于旧版。保留安装和启动时的 MVID 校验，不手改配置绕过检查。

## 5. 区分交付与游戏内验证

仅要求构建时，报告发行目录、主程序与探针版本、目标 MVID、测试结果、静态核验范围和未验证项。构建不会安装探针。未连接游戏时，明确注明未实测。

需要实测时，通知用户操作，不使用 computer-use。退出游戏后通过“安装 / 更新探针”安装，重启游戏并连接。按[版本来源](usage.md#桌面端与探针)分别核对随包、磁盘安装和 Debug 中的进程加载版本，确认 `hello.GameMvid` 与目标一致。按影响范围验证以下场景。

- **主线**核对当前进度、页面选择、剧情、自动战斗、结算和领奖。
- **装备**核对收藏缺口、列表拖动、角色、配方、数量和材料。实际制造会消耗资源。
- **地图**核对章节、天赋次数、场景目标、制伏结算、出口与重叠列表的确认目标。施放天赋和付费传送需考虑资源消耗。
- **输入**核对按下前的目标与画面尺寸，以及暂停、停止、关闭、断连和心跳超时后的输入释放与设置恢复。
