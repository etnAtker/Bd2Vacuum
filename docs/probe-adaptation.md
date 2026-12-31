# 游戏版本适配 SOP

[协作规约](../AGENTS.md) · [开发与构建](development.md) · [兼容与更新](usage.md#兼容与更新)

## 1. 确认客户端和适配范围

先读 README 和工作区规约，检查工作区，确认目标游戏目录和反编译资料对应的客户端。通过本地项目配置或显式传入的目录定位 `BrownDust II_Data/Managed/Assembly-CSharp.dll`。读取其 MVID 并对照[混淆名称表](probe-symbols.md)、发行与安装目录中 `BepInEx/Bd2Vacuum/current.zip` 内的 `manifest.json`。稳定壳和业务模块均核对游戏实际加载的 MVID。

```powershell
$env:TEMP = $env:TMP = Join-Path (Get-Location) 'artifacts/agent/tmp'
New-Item -ItemType Directory -Force -Path $env:TEMP | Out-Null
$game = dotnet msbuild src/Bd2Vacuum/Bd2Vacuum.csproj -nologo -getProperty:GameDirectory
$assembly = Join-Path $game 'BrownDust II_Data/Managed/Assembly-CSharp.dll'
$pe = [System.Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($assembly))
try {
    $metadata = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
    $metadata.GetGuid($metadata.GetModuleDefinition().Mvid).ToString('D')
} finally { $pe.Dispose() }
```

核对目标程序集与反编译源码的代表性成员。如无法确定接口语义，报告具体差异并确认方向。修改前提交计划并取得授权。

## 2. 按调用关系定位游戏成员

先查[插件混淆名称与字段含义](probe-symbols.md)，确认基线 MVID、声明类型和读取位置。从 [GameReader.Read](../src/Bd2Vacuum/Game/GameReader.cs) 的任务分支和 `Resolve` 的控件入口向下追踪，记录各处读取的业务含义。用下面的检索定位当前常见的混淆字符和按名称访问的入口，其他命名形式也要结合调用点检查。

```powershell
Select-String -Path 'src/Bd2Vacuum/Game/*.cs' -Pattern '[ὠ-Ὧ]+|\bField\(|GetField\(|GetType\(\)\.Name|AccessTools\.|\bChild\('
```

1. **先找稳定入口。** 从稳定的类名、未混淆的方法、表名或控件字段入手。例如从 `PackManager.GetCurrentPackQuest` 找主线枚举，从 `QuicklyQuestUI.GetQuestDtoByIndex` 找页面选中索引和任务 DTO。分别确认业务进度与页面选择。
2. **按结构生成候选。** 在用于比较的文本中将混淆标识符替换成占位符，保留原文。对齐相同语句块，再按原文中标识符出现的位置提取候选。已确认的返回类型、嵌套类型和别名可作为下一批文件的入口。
3. **逐处消除歧义。** 同名成员可能具有不同语义。按声明类型、基类、静态或实例、参数、返回类型、赋值来源和使用分支核实。尤其要区分局部变量与同名成员、同类型的多个布尔值和队列。出现次数仅用于排序，存在歧义时按调用点替换。
4. **复查逻辑差异。** 单独检查未对齐的分支、枚举值、计时单位和控件绑定。确认访问器是否会创建记录、触发回调或消耗随机数，保持观测只读。仅修改已确认的引用，检查各调用点和 `git diff`。
5. **同步维护字段文档。** 首次使用的混淆字段、属性、方法和类型逐项登记，包含反射字符串和回调类型名。替换或移除引用时同步修订对应行，保留其他声明类型下仍在使用的同名成员。核对源码中的名称与表格首列，逐项检查同名成员的归属，更新适用客户端、业务版本与游戏程序集 MVID。

临时映射、诊断工程和核验结果放在 `artifacts/agent/` 的独立子目录，验证后清理。映射可按“插件调用点、声明类型、目标成员、判定依据”记录。

## 3. 核对编译器无法覆盖的访问

用目标客户端的 Managed DLL 元数据逐项核对字符串引用。可使用[构建依赖](development.md#配置本机游戏目录)中的 Mono.Cecil 离线读取。字段必须属于实际接收者或其基类，同时检查访问方式和字段类型，包括集合元素类型。

| 插件文件 | 核验重点 |
|---|---|
| [CounselingHint.cs](../src/Bd2Vacuum/Game/CounselingHint.cs) | 核对 `VisualNovelSelectChoiceItem.StateUI` 的[刷新方法](probe-symbols.md#谈心答案提示)、`_root` 和 `_friendshipCounselingCorrect`。确认谈心选项打乱后保留原始索引，回放使用该索引与 `CorrectSelectDialogIndex` 比较 |
| [CollectibleHighlight.cs](../src/Bd2Vacuum/Game/CollectibleHighlight.cs) | 对照 `MapUI.GetOnceRewardInfos` 核对[调查点类别、奖励字段和已调查记录](probe-symbols.md#一次性调查点高亮)。确认 `ActiveHighlightedResearchObject(bool)` 只播放描边动画，核对靠近、离开和探查结束时的状态及 `OutLineOFF` 动画名 |
| `GameReader.cs`、`GameReader.Equipment.cs` | 快速探索忙碌状态、战斗结算、制造角色、配方与数量控件。制造列表和详情分别沿继承链查找角色字段 |
| `GameReader.MapResource.cs`、`GameReader.MapTalents.cs` | 章节分类、奖励缓存、服务器时间、角色库存索引。对照 [MapResourcePlanner](../src/Bd2Vacuum/Tasks/MapResourcePlanner.cs) 检查制伏、吸取、探查、召集的枚举数值 |
| `GameReader.MapObjects.cs`、`GameReader.MapRoutes.cs` | 怪物基类上的可制伏条件、待提交和等待结果两个非公开静态队列、出口条件与随机落点标记。静态队列由 `OverwhelmPending` 单独读取 |
| `GameReader.MapTravel.cs` | 分别从 `FieldMinimapObjectIcon` 和 `MiniMapAutoMoveItem` 追踪移动确认回调。核对 `Action.Target` 的两个嵌套类型名及捕获的 `fieldObjectType`、`fieldObjectId`，只读目标，不执行回调 |
| [GameReader.Tactics.cs](../src/Bd2Vacuum/Game/GameReader.Tactics.cs) | 核对关卡绑定、通关记录、存活队列、角色完整行动列表、预约服装号和爆发等级。区分可见技能卡和角色持有的技能服装 |
| [UnityInput.Tactics.cs](../src/Bd2Vacuum/Game/UnityInput.Tactics.cs) | 检查 `BattleGridTouchManager.Update` 依次读取按下、按住、抬起和鼠标坐标各一次，`BattleUISequenceChange` 的[调序方法](probe-symbols.md#战术教材)读取鼠标坐标一次。核对三项自动偏好键和读取时机 |
| `GameReader.Scroll.cs`、`UnityInput.cs` | 列表条目、滚动容器、实际拖动接收者。对照 `UnityEngine.UI.dll` 检查 `StandaloneInputModule` 中按名称定位的方法及签名 |
| `GameReader.Fishing.cs`、`GameReader.FishingSale.cs`、`UnityInput.Fishing.cs` | 核对长按组件、提竿计时条、碰撞区、结算提示和商店选中数量。确认抛竿与收线读键点和调用次数符合[钓鱼输入约束](development.md#钓鱼与条件输入) |

字符串字段拼错可能在切换到对应任务后才抛出异常。回调类型名失配则可能直接缺少移动确认目标。场景节点名称、遮挡和点击命中需在游戏内验证。

## 4. 维护版本并构建验包

在[业务项目](../src/Bd2Vacuum/Bd2Vacuum.csproj)中核对 `GameVersion`，更新字段文档和行为说明。开发适配保持 `Version`，使用下列命令执行[完整构建](development.md#agent-构建与中间产物)。准备发行时按[构建发行包](development.md#构建发行包)设置业务版本，同步[名称表](probe-symbols.md)并在命令末尾追加 `--release`。

```powershell
dotnet run --project tools/Bd2Vacuum.Build -- --agent --test --game-directory "$game"
```

构建工具检查稳定壳版本、BepInEx 声明、业务程序集版本与内嵌的游戏 MVID。清单的 `gameMvid` 要与第 1 步读取的游戏程序集 MVID 一致，`buildId` 标识业务程序集。磁盘版本看 `current.zip` 内的 `manifest.json`，实际加载版本看控制台标题及 BepInEx 日志。正式构建再按[发布流程](development.md#发布到-github)核对三个附件。

## 5. 游戏内验证

按授权[部署开发包](development.md#本地开发)。首次安装或稳定壳变更时退出游戏。用户启动游戏，核对加载版本和调试工具中的 MVID。真实操作由用户完成，记录哪些行为已实测，区分离线测试与实机结果。

- 主线核对任务进度、选中章节、剧情、自动战斗、结算和领奖。
- 谈心核对初次选项标记、切换开关、手动选择后的好感度结算和回放标记，普通剧情选项不显示提示。
- 在有收藏品和纯道具奖励的地图核对[一次性调查点高亮](game-state.md#一次性调查点高亮)。关闭开关时，普通点靠近后仍有描边，特殊点仍可通过探查发现。领取后离开交互范围并结束探查，再次进入地图，已领取的点应无插件描边。
- 装备核对列表拖动、角色、配方、批量和材料。制造会实际消耗资源。
- 地图核对天赋预算、制伏结算、路线、固定阵与移动确认目标。
- 钓鱼核对长按、提竿和收线、弹窗与停止时的松键。测试前确认自动卖鱼设置。
- 战术教材会连续挑战本期未通关关卡。先确认授权范围，再核对组号与攻略出处、换位与调序、技能预约、爆发、通关记录和[自动设置恢复](game-state.md#战术教材)。
- 输入核对控制台真实点击不穿透、虚拟点击可命中面板下方控件，以及失焦、暂停、停止、异常和退出后的释放与设置恢复。
