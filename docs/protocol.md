# 通信与任务配置

[返回 README](../README.md) · [使用指南](usage.md) · [开发与构建](development.md)

本文描述桌面端与游戏内探针的通信约定、观测字段、输入确认和统一配置。数据类型以 [Protocol.cs](../src/Shared/Protocol.cs) 为准。

## 通信结构

游戏内探针提供本机命名管道 `bd2vacuum-{游戏进程 ID}`，允许一个客户端连接，双向传输 UTF-8 JSONL。桌面端订阅所需状态、推进任务会话并发送模拟输入命令。探针在 Unity 主线程读取状态和执行输入。

每条消息包含 `version` 和 `type`。当前协议版本为 **2**，不兼容版本会拒绝连接。命令的 `id` 与对应 `result.id` 关联。

| `type` | 方向 | 内容 |
|---|---|---|
| `hello` | 探针 → 桌面端 | 探针版本、游戏程序集 MVID、进程 ID、Input System 版本 |
| `watch` | 桌面端 → 探针 | 订阅的数据组 `topics` 和控件标识 `targets` |
| `snapshot` | 探针 → 桌面端 | 当前完整观测 `state`，约每 100 毫秒发送一次 |
| `command` | 桌面端 → 探针 | `begin`、`click`、`drag`、`key`、`release` |
| `result` | 探针 → 桌面端 | 输入执行结果、错误、中断标志和观测序号下界 |
| `heartbeat` | 桌面端 → 探针 | 约每 500 毫秒续租 |
| `input` | 探针 → 桌面端 | 输入来源、类型、帧、坐标、命中路径及关联命令 ID |
| `error` | 探针 → 桌面端 | 读取或协议错误 |

## 观测与订阅

公共信息包括 `sequence`、`utcTicks`、`frame`、`focused`、`loading`、`blocked`、渲染尺寸、输入模块、虚拟设备绑定和当前可见 UI 类型。观测与输入记录共享递增序号；新快照整体替换旧快照。

业务数据按 `watch.topics` 选择读取：

| 数据组 | 内容 |
|---|---|
| `quest` | 当前章节、难度、任务、任务类型和明确完成状态 |
| `quicklyQuest` | 可见探索页面的选中任务、难度、剧情推进状态及目标文本 |
| `battle` | 战斗是否存在、是否已开始、自动战斗开关、结束结果及结算界面状态 |
| `equipmentCollection` | 当前开放的通用装备收藏条目、装备 ID、分组、稀有度、品质和点亮状态 |
| `equipmentCrafting` | 制造配方及产物、材料库存、催化剂、装备栏容量，以及制造页面的选中角色、配方和数量 |

未就绪或未打开的业务对象返回 `null` 或省略。任务的订阅在整个任务期间固定，切换任务时重新订阅。多个任务可复用同一数据组；接入其他数据组时需同时实现探针读取与共享模型。

### 装备收藏与制造

装备观测在章节及账号数据就绪、加载结束后提供。`equipmentCollection.entries` 取收藏表中当前开放的通用装备条目。每个品质分别通过 `collectionId` 查询收藏记录；`quality` 的 `0`、`1`、`2`、`3` 对应普通、高级、顶级、传说，`grade` 的 `1`、`2`、`3`、`4` 对应 N、R、SR、UR。

`equipmentCrafting.recipes` 将制造表、随机箱和奖励组展开为实际产物 `equipmentIds`。装备和材料名称通过游戏的 `NameTextTable` 读取，配方标题通过 `LocalTextTable` 读取；`catalystName` 表示游戏当前语言的天赋药名称。材料的 `owned` 表示背包数量。选中制造角色后，配方提供对应的 `catalystCost`，角色尚未确定时该值为空。`listedRecipeIds` 表示当前制造列表展示的配方，`selectedRecipeId`、`quantity` 和 `maxQuantity` 分别表示制造详情页的配方、数量和数量上限。

### 主线进度与页面状态

`quest.difficulty` 优先取当前主线任务的难度，`quest.complete` 读取同一章节、同一难度的明确完成记录；尚无该难度记录时为 `false`。没有当前主线任务时，使用该章节已有的最高难度记录。`quicklyQuest.difficulty` 独立表示页面选中的难度，执行前须与当前主线任务及难度一致。

`loading` 表示场景或界面加载，`blocked` 表示等待指示层或输入遮罩；它们与探索页面的 `quicklyQuest.busy` 剧情推进状态分别记录。存在加载或遮挡时，编排器不发送点击，也不以控件暂时消失确认业务已完成。

### 控件标识与坐标

`state.ui` 只包含已订阅且当前可见的控件。控件存在不代表可点击，`clickable` 还取决于加载、遮挡、控件状态和实际射线命中。

| 标识 | 对应操作 |
|---|---|
| `field.quicklyQuest` | 从场景打开快速探索 |
| `quicklyQuest.auto` | 开启自动剧情 |
| `quicklyQuest.battle` | 从快速探索进入战斗 |
| `quicklyQuest.back` | 返回场景 |
| `story.skip` | 跳过当前剧情 |
| `story.skipConfirm` | 确认跳过 |
| `reward.close` | 关闭奖励界面 |
| `battle.auto` | 切换游戏自动战斗 |
| `battle.winExit` | 胜利结算后退出 |
| `craft.recipes` | 订阅组，展开为当前列表中的 `craft.recipe:<配方 ID>` 控件 |
| `craft.recipe:<配方 ID>` | 选择对应制造配方 |
| `craft.list` | 制造配方滚动列表 |
| `craft.back` | 从制造详情返回配方列表 |
| `craft.minimum` | 将制造数量减至单件 |
| `craft.plus` | 制造数量增加一件 |
| `craft.minus` | 制造数量减少一件 |
| `craft.ten` | 点击数量 +10；当前为一件时设为十件，并受游戏最大数量限制 |
| `craft.make` | 普通制造按钮 |
| `craft.result.close` | 关闭单件制造结果 |

坐标采用 Unity 渲染区域的物理像素，以左上角为原点。`click` 命令同时携带控件标识与观测尺寸；探针执行前重新定位目标、核对尺寸和命中，再模拟移动、按下和抬起。窗口尺寸或布局变化后不沿用旧坐标。

`craft.recipes` 只用于订阅。其配方控件可因列表裁剪而不可点击，此时保留位置供桌面端定位。`drag` 携带目标、观测尺寸与 `dragY`，从当前可操作控件中心模拟按下、移动和抬起。`dragY` 为屏幕物理像素，正值向下、负值向上，绝对值至少 40 且不超过画面高度的三分之一。执行前核对目标的拖动接收者，移动结束后保留短暂停留再抬起。任务使用后续配方位置变化确认拖动。

落点按控件语义选择，例如 `reward.close` 使用关闭提示所在区域，并核对点击接收者，避免奖励滚动列表拦截。提示尚未显示时保留目标的可见状态，但标记为不可点击。

## 输入生命周期

1. `begin` 创建并启用虚拟鼠标与键盘，保存原输入设置，取得游戏输入控制。
2. `click`、`drag` 或 `key` 执行通用模拟输入，探针不直接调用按钮业务回调或战斗方法。
3. `release` 释放设备输入，恢复原有输入适配器、后台设置和物理设备。

当前游戏 UI 使用 `StandaloneInputModule`，通过 `BaseInput.inputOverride` 读取 Input System 虚拟设备。接管期间允许后台输入，并在 Input System 事件层隔离其他鼠标和键盘的状态事件。Harmony 只调整已绑定本插件适配器的模块的失焦判断；未接管时保持原行为，插件卸载时解除补丁。

`virtualMouseBound` 表示 UI 适配器已绑定，`virtualKeyboardBound` 表示有已启用的 Input Action 绑定虚拟键盘，不能据此判断所有按键都可用。

暂停、停止、关闭和断连都会释放输入。心跳超时约两秒后，探针在主线程回收控制；游戏主线程暂停时，回收在恢复后执行。

### 回执、确认与重试

输入回执包含：

| 字段 | 含义 |
|---|---|
| `success` | 输入过程是否成功完成 |
| `interrupted` | 本次点击被目标变化或遮罩打断 |
| `afterSequence` | 执行后的观测序号下界 |
| `error` | 失败原因 |

回执成功不等于游戏业务成功。桌面端等待序号大于执行下界的新观测，满足任务的确认条件后才提交转移。连续满足帧数按不同观测计算，不重复使用同一快照。

明确中断时 `success=false`、`interrupted=true`。`RoutineMachine` 先检查业务是否已经推进；尚未推进时，等待原动作条件和可点击状态恢复，再进行有限重试，总共最多三次，原确认截止时间不延长。装备制造会话在输入中断或结果确认超时时停止，由新的运行实例重新读取实际进度。

## 输入记录与日志

`input.source` 为 `physical` 或 `automation`。记录包含鼠标按下、抬起、实际分发的 `ui-click` 及 `click-interrupted` 等事件；键盘仅记录 Escape、Enter、Space、Tab，文本框获得焦点时不记录按键。

探针只保留待发送的最新快照，避免慢客户端积累旧状态。桌面端在内存中保留最近 300 条报文，原始 JSON 文本按 UTF-16 字符数计最多 16 MiB，超限淘汰最旧记录；暂停历史页显示时，后台窗口仍继续更新。

`writeTrafficLog` 是统一配置中的应用级开关，默认 `false`，由“任务设置 → 通用配置”编辑。保存后立即生效；关闭时不创建或写入会话日志。开启期间的收发记录写入 `%LOCALAPPDATA%/Bd2Vacuum/sessions/<时间戳>/traffic.jsonl`，每行包含 `utc`、`direction` 和原始 `packet`。连接时按已保存设置决定是否创建文件；已连接时开启会创建新的记录文件，关闭、断连和关闭应用时释放文件。

## 配置字段

配置由“任务设置”编辑，统一保存到 `%LOCALAPPDATA%/Bd2Vacuum/settings.json`。未提供的字段使用默认值，保存时校验参数范围。

### 应用与通用执行配置

| 字段 | 含义 | 默认值与范围 |
|---|---|---|
| `gameDirectory` | 游戏安装目录 | 空字符串 |
| `writeTrafficLog` | 通信日志落盘开关 | `false`，保存后立即生效 |
| `execution.stableFrames` | 连续满足条件的不同观测次数 | 2，正整数 |
| `execution.confirmationTimeoutMs` | 普通动作的业务确认超时 | 10000 毫秒，正整数 |
| `execution.holdMs` | 鼠标或按键的模拟按住时间 | 150 毫秒，范围 30–2000 |

### 自动主线探索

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

### 珍藏集装备补缺

配置保存在 `equipmentCollection`，按稀有度和品质独立选择目标，16 项中至少选择一项。某稀有度的四项均为 `false` 时，该稀有度不纳入任务。

| 字段 | 含义 | 默认值与范围 |
|---|---|---|
| `estimatePercentile` | 件数、次数及材料预估的分位数 | 90，整数 1–99 |
| `allowedExtraCraftPercent` | 相对逐件制造的允许期望增耗百分比 | 5，范围 0–100，允许小数 |
| `includeNNormal`、`includeNAdvanced`、`includeNSuperior`、`includeNLegendary` | N 的普通、高级、顶级、传说目标 | 均为 `true` |
| `includeRNormal`、`includeRAdvanced`、`includeRSuperior`、`includeRLegendary` | R 的普通、高级、顶级、传说目标 | 均为 `true` |
| `includeSrNormal`、`includeSrAdvanced`、`includeSrSuperior`、`includeSrLegendary` | SR 的普通、高级、顶级、传说目标 | 前三项为 `true`，传说为 `false` |
| `includeUrNormal`、`includeUrAdvanced`、`includeUrSuperior`、`includeUrLegendary` | UR 的普通、高级、顶级、传说目标 | 普通、高级为 `true`，顶级、传说为 `false` |
| `order` | 稀有度顺序 | `0`：低稀有度优先；`1`：高稀有度优先 |
| `maxCrafts` | 本次制造件数上限 | 0：不限；正整数按实际产出件数累计 |
| `resultTimeoutSeconds` | 制造结果等待超时 | 30 秒，正整数 |

旧字段 `includeN`、`includeR`、`includeSr`、`includeUr` 不再读取或保存。没有新品质字段的配置使用上述默认值，其余参数保留。品质筛选仅改变目标缺口，预估与执行继续使用完整的随机品质概率，不将概率重新归一化。

### 保存与执行

任务启动时复制本次使用的配置，运行中的任务保持该副本。空闲时保存装备设置会立即刷新看板，执行中的看板在任务结束后使用已保存设置。应用级日志开关在保存时立即启停文件记录。

装备会话的任务状态使用 `recipe:<配方 ID>` 标识当前处理项，由装备看板自行映射至对应装备行。制造确认使用专用结果超时，等待 `equipmentCount` 增量达到本批数量且 `busy=false`，累计实际增加的装备件数。数量调整等待对应配方的 `quantity` 达到目标值，导航动作使用通用确认参数。

主线任务处理快速探索、自动剧情、可选战前剧情、战斗、结算、返回与奖励，并根据自身的章节、难度和战败观测限制运行范围。任务面板中的流程图由主线界面维护业务阶段映射。

任务接口与注册方式见[开发指南](development.md#扩展任务)。
