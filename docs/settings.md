# 配置参考

[项目首页](../README.md) · [使用指南](usage.md) · [游戏状态与输入](game-state.md) · [开发与构建](development.md)

## 保存与执行

配置文件位于 `%LOCALAPPDATA%/Bd2Vacuum/settings.json`。插件启动时读取配置，文件或字段缺失时采用默认值。建议优先使用界面编辑。手工编辑前退出游戏，保留其他已配置的键。

| 操作 | 生效时机 |
|---|---|
| 拖动左栏任务或地图章节 | 松手后自动保存顺序，当前选择保持不变 |
| 输入数字 | 点击数字后可直接输入、全选或粘贴。按 Enter、Tab 或失去焦点时提交，按 Esc 放弃本次编辑 |
| 点击数字输入框旁的加减按钮 | 每次调整后自动保存。Shift 使用十倍步长，Ctrl 微调一个单位 |
| 修改窗口不透明度、快捷键、日志开关或便利性功能 | 自动保存并立即生效 |
| 修改任务与执行参数 | 自动保存，空闲时刷新看板。执行或暂停中保留本轮启动参数，下次开始任务时生效 |
| 拖动主窗口或状态条 | 松手后分别保存位置，重启游戏时恢复 |
| 点击标题栏加减按钮 | 每次调整 10 个百分点，主窗口和状态条共用缩放比例，自动保存 |
| 隐藏状态条 | 仅在本次游戏期间有效 |
| [热重载业务包](usage.md#兼容与更新) | 等待数字编辑和快捷键录入结束，重新读取已保存的配置 |

## 配置字段

以下使用 [AppSettings](../src/Bd2Vacuum/Tasks/AppSettings.cs) 的 JSON 键名。带点的路径表示嵌套对象。配置变化时统一校验并静默保存。输入无效或写入失败时，控制台下方显示原因，界面恢复原值。

[通用配置](#通用配置) · [地图资源](#地图资源) · [自动钓鱼](#自动钓鱼) · [战术教材](#战术教材) · [主线探索](#主线探索) · [装备补缺](#装备补缺)

### 通用配置

| 字段 | 含义 | 默认值与范围 |
|---|---|---|
| `taskOrder` | 左栏任务顺序，启动游戏时选中首项 | 默认依次为 `MapResource`、`Fishing`、`Tactics`、`MainStory`、`EquipmentCollection`，各出现一次 |
| `windowOpacity` | 主窗口和状态条的不透明度，单位为百分比 | 100，范围 30–100，直接输入后确认生效，点击加减按钮立即生效 |
| `windowZoom` | 主窗口和状态条的缩放百分比 | 100，范围 70–200。画面较小时自动缩小以容纳主窗口 |
| `panelPosition`、`barPosition` | 主窗口和状态条左上角相对画面左上角的坐标，按缩放前的单位记录 | 主窗口默认居中，状态条默认 `{"x":18,"y":18}`。`x`、`y` 均为非负有限数 |
| `toggleKey`、`pauseKey`、`stopKey` | 面板、暂停或继续、立即停止的单键绑定，使用 Unity `KeyCode` 名称 | `F8`、`F9`、`F10`，三项不能重复，Esc 用于取消录入 |
| `autoCheckUpdates` | 启动或切入正式版时自动检查兼容更新。开发版仅手动检查。下载均由用户确认 | `true`，下次进入正式版时读取已保存的值 |
| `writeLog` | 任务日志落盘开关 | `false`，保存后立即生效 |
| `execution.stableFrames` | 连续满足条件的不同观测次数 | 2，正整数 |
| `execution.confirmationTimeoutMs` | 普通动作的业务确认超时 | 10000 毫秒，正整数 |
| `execution.holdMs` | 鼠标或按键的通用按住时间。地图方向键按[出口距离和移动速度](development.md#移动执行与确认)计算 | 150 毫秒，范围 30–2000 |
| `muteOnFocusLoss` | 游戏失焦时静音。恢复焦点、关闭此项或停用插件时恢复原有声音状态 | `false`，保存后立即生效 |
| `rightClickBack` | 游戏窗口有焦点时，在画面内按下右键模拟一次 Esc。操作插件界面、编辑数字或录入快捷键时不触发 | `false`，保存后立即生效 |
| `counselingHint` | 谈心答案提示。显示当前谈心选项的对错标记，保留剧情回放的原生提示 | `true`，缺失时开启，保存后立即生效 |

快捷键支持单个字母、数字、功能键、方向键等。纯修饰键和鼠标按键不参与录入。键名以[快捷键解析逻辑](../src/Bd2Vacuum/UI/Shortcuts.cs)为准，数字行的 1 对应 `Alpha1`，小键盘的 1 对应 `Keypad1`。

已有完整的 `taskOrder` 时沿用保存的顺序。仅缺少 `Tactics` 时，将它插入第三位，其余任务保持相对顺序。

### 地图资源

| 字段 | 含义 | 默认值与范围 |
|---|---|---|
| `mapResource.packOrder` | 拖动排序后保存的章节内部 ID，从前到后执行，未列入的章节按 ID 升序追加 | 空数组，元素为不重复的正整数 |
| `mapResource.disabledPacks` | 排除的章节内部 ID | 空数组，元素为不重复的正整数 |
| `mapResource.continueOverwhelmAfterAbsorb` | 吸取次数耗尽后是否继续跨章制伏。无论开关状态如何，都会完成本章可执行的制伏和已确认的召集 | `false` |

任务按已开放的章节生成本轮顺序。保存的是章节内部 ID，显示的章号可以在不同类型下重复。未列入 `packOrder` 的可用章节按 ID 追加，未列入 `disabledPacks` 的章节默认参与。详见[章节列表与优先级](usage.md#章节列表与优先级)。

### 自动钓鱼

**自动出售会处理任务开始前已有的未锁定鱼。** 若要保留，请在开始执行前锁定或关闭自动出售。

| 字段 | 含义 | 默认值与范围 |
|---|---|---|
| `fishing.autoSell` | 开始钓鱼时和每竿结算后检查鱼篓，达到阈值时出售全部可售鱼 | `true` |
| `fishing.sellAtPercent` | 鱼篓占用率达到此百分比时检查出售 | 90，整数 1–100 |
| `fishing.maxCasts` | 本轮抛竿上限，脱钩也计数 | 0 表示不限，非负整数 |
| `fishing.chargeMinPercent`、`fishing.chargeMaxPercent` | 抛竿目标在整条蓄力条上的百分比 | 70 和 90 |
| `fishing.weakMinPercent`、`fishing.weakMaxPercent` | 收线目标在黄色弱点区内的百分比 | 35 和 75 |

两组范围各用 0–100 的整数，下限须小于上限。以下片段表示关闭自动出售、最多抛 5 竿。手工编辑时将对应键写到已有的 `fishing` 对象中。

```json
{
  "fishing": {
    "autoSell": false,
    "maxCasts": 5
  }
}
```

### 战术教材

| 字段 | 含义 | 默认值与范围 |
|---|---|---|
| `tacticsUseOnlyCostume` | “服装名不符时使用唯一技能” | 顶层布尔值，默认 `true`。设为 `false` 时严格匹配服装名。下次开始任务时生效 |

开启后，若角色仅有一套技能服装且名称与攻略不符，插件会在技能可用时使用该服装，沿用攻略的爆发等级，并在“运行日志”显示攻略指定的服装名和实际服装名。多套服装中仅有一套冷却完毕时仍按名称匹配。此项不影响普攻、击退和召唤物。

[挑战范围](usage.md#战术教材)由本组攻略和游戏通关记录决定。个人配置不保存关号或进度。

### 主线探索

配置保存在 `mainStory`，以下时间单位均为秒，取正整数。

| 字段 | 阶段 | 默认值 |
|---|---|---|
| `locateTimeoutSeconds` | 定位 | 30 |
| `explorationTimeoutSeconds` | 探索 | 60 |
| `storyTimeoutSeconds` | 自动剧情 | 180 |
| `battleEntryTimeoutSeconds` | 战前准备 | 60 |
| `battleTimeoutSeconds` | 战斗 | 600 |
| `settlementTimeoutSeconds` | 结算 | 30 |
| `returnTimeoutSeconds` | 返回 | 30 |
| `rewardTimeoutSeconds` | 领奖 | 30 |

### 装备补缺

配置保存在 `equipmentCollection`，按稀有度和品质独立选择目标，16 项中至少选择一项。某稀有度的四项均为 `false` 时，该稀有度不纳入任务。

| 字段 | 含义 | 默认值与范围 |
|---|---|---|
| `estimatePercentile` | 件数、批次及材料预估的分位数 | 90，整数 1–99 |
| `allowedExtraCraftPercent` | 相对逐件制造的允许期望增耗百分比 | 5，范围 0–100，界面支持一位小数 |
| `includeNNormal`、`includeNAdvanced`、`includeNSuperior`、`includeNLegendary` | N 的普通、高级、顶级、传说目标 | 均为 `true` |
| `includeRNormal`、`includeRAdvanced`、`includeRSuperior`、`includeRLegendary` | R 的普通、高级、顶级、传说目标 | 均为 `true` |
| `includeSrNormal`、`includeSrAdvanced`、`includeSrSuperior`、`includeSrLegendary` | SR 的普通、高级、顶级、传说目标 | 前三项为 `true`，传说为 `false` |
| `includeUrNormal`、`includeUrAdvanced`、`includeUrSuperior`、`includeUrLegendary` | UR 的普通、高级、顶级、传说目标 | 普通、高级为 `true`，顶级、传说为 `false` |
| `order` | 稀有度顺序 | 默认 `0` 低稀有度优先，`1` 高稀有度优先 |
| `maxCrafts` | 本次制造件数上限 | 0 表示不限，正整数按实际产出件数累计 |
| `resultTimeoutSeconds` | 制造结果等待超时 | 30 秒，正整数 |

品质勾选决定补缺目标。预估采用完整的品质概率，制造仍可能产出未勾选的品质。消耗、批量与停止条件见[装备补缺](usage.md#装备补缺)。
