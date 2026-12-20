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
| `snapshot` | 探针 → 桌面端 | 当前完整观测 `state`，常规采样间隔约 100 毫秒，接管输入且有钓鱼观测时约 40 毫秒 |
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
| `mapResource` | 已开放章节、周奖励汇总、本章各地图资源、天赋可用性和剩余次数、移动与弹窗状态 |
| `fishing` | 钓场、鱼篓、抛竿、咬钩和收线判定、渔获与等级结算 |

未就绪或未打开的业务对象返回 `null` 或省略。任务的订阅在整个任务期间固定，切换任务时重新订阅。多个任务可复用同一数据组；接入其他数据组时需同时实现探针读取与共享模型。

### 装备收藏与制造

装备观测在章节及账号数据就绪、加载结束后提供。`equipmentCollection.entries` 取收藏表中当前开放的通用装备条目。每个品质分别通过 `collectionId` 查询收藏记录；`quality` 的 `0`、`1`、`2`、`3` 对应普通、高级、顶级、传说，`grade` 的 `1`、`2`、`3`、`4` 对应 N、R、SR、UR。

`equipmentCrafting.recipes` 将制造表、随机箱和奖励组展开为实际产物 `equipmentIds`。装备和材料名称通过游戏的 `NameTextTable` 读取，配方标题通过 `LocalTextTable` 读取；`catalystName` 表示游戏当前语言的天赋药名称。材料的 `owned` 表示背包数量。选中制造角色后，配方提供对应的 `catalystCost`，角色尚未确定时该值为空。`listedRecipeIds` 表示当前制造列表展示的配方，`selectedRecipeId`、`quantity` 和 `maxQuantity` 分别表示制造详情页的配方、数量和数量上限。

### 地图资源与页面状态

地图任务订阅 `mapResource` 和 `battle`，同时请求 `map.controls` 和 `reward.close`。下表字段位于 `state.mapResource`。场景切换时，先等待当前 `mapId` 对应的地图行、章节列表和天赋数据就绪。

| 字段 | 含义 |
|---|---|
| `packId`、`mapId`、`fieldVisible`、`busy` | 角色所在章节与地图、场景界面是否可见、技能或结算是否进行中 |
| `summaryReady`、`packs` | 周汇总是否已加载，以及章节内部 ID `packId`、卡片编号 `displayNumber`、名称 `name`、分类 `tab`、资源余量 `boxes` 和怪物余量 `monsters`。未取得的数量为空或省略，怪物汇总未单列奖励怪 |
| `maps` | 本章地图编号、名称、狩猎图标记 `isHuntingGround`、固定传送阵激活状态 `hasWaypoint`，普通和隐藏资源余量 `normal`、`hidden`，奖励怪及可制伏怪物估计数 `summon`、`overwhelm`。怪物数据未确认时为 -1 |
| `routesReady` | 本章出口表能否完整解析。为真时按连接关系规划，为假时报告出口表缺失，字段缺省时通过预览页寻路 |
| `maps[].gates` | 每个出口含编号 `id`、当前条件下的目的地 `to` 和可选的出口坐标 `position`。本图额外提供已知的落点 `arrival`、原生寻路标记 `autoMove` 和可用的路径 `path`。坐标使用世界坐标 `x`、`z` |
| `maps[].moveSpeed`、`maps[].waypointPosition`、`maps[].waypointPath` | 移动速度、已激活阵点的位置和当前场景中通往该阵点的路径。阵点和出口路径均包含长度 `length` 与指向下一拐点的 `deltaX`、`deltaZ`。无法计算完整路径时留空 |
| `directionKeys` | 接管期间游戏的移动动作是否绑定虚拟键盘的 W、A、S、D |
| `activeBoxes`、`activeSummon`、`activeOverwhelm` | 当前场景已经显形的资源和实际激活目标数 |
| `skills`、`catalyst`、`researchActive` | 角色天赋列表、天赋药库存和探查效果。天赋行包含 `characterId`、`groupId`、`kind`、`name`、`available`、`level`、`exp`、`needExp`、`cost`、`used` 和 `limit` |
| `skillsOpen`、`listedCharacters`、`skillsHorizontal` | 自用天赋菜单、角色顺序及滚动方向 |
| `packTab`、`listedPacks`、`packsHorizontal` | 当前章节分类、章节列表及滚动方向。分类 -1 表示未打开，1 为每周奖励 |
| `travelPageId`、`travelMapIds`、`navigating` | 当前预览地图、可翻页地图及寻路状态。预览页变化不能确认角色已到达 |
| `portalMode`、`waypointMode` | 区分人物开阵窗口与固定传送阵窗口。任务只操作固定传送阵，普通地图两者均为假 |
| `waypointCurrency`、`waypointCost`、`portalAffordable` | 固定传送阵的币种、单价及支付条件。仅允许免费或余额足够的金币费用 |
| `waypointUses` | 按当前金币余额可支付的传送次数。免费时为 2147483647，不能支付时为 0 |

`packs` 用于决定有哪些章节可排入本轮，`listedPacks` 用于定位游戏当前分类中的条目。两者都使用内部 ID。`displayNumber` 只用于显示。周汇总未知时允许进章核对，余量为零时跳过相应目标。

`skills[].kind` 中，3 表示制伏，4 表示吸取，6 表示探查，20 表示召集。统计每日次数时，先按技能类型筛选，再按 `groupId` 分组。每组剩余次数取组内最大 `limit` 减去最大 `used`，最低为零。只在吸取总上限大于零、各组剩余均为零时判定吸取耗尽。

`skills[].level` 表示天赋等阶。制伏、吸取和召集的 `exp` 为本阶已积累的经验，可超过本阶升阶所需的 `needExp`。当 `exp < needExp` 时，本阶经验未满。临时角色、满阶天赋和探查的这两个经验字段均为 0。

### 钓鱼阶段与判定条

钓鱼任务只订阅 `fishing` 和下表对应的钓鱼控件。阶段取自钓鱼管理器。等待咬钩和鱼已咬钩共用一个按钮，按钮可见不能确认已咬钩。钓鱼窗口与结算弹窗均未显示时，`state.fishing` 为空。

| 字段 | 含义 |
|---|---|
| `areaId`、`busy` | 当前钓场地图组 ID、切换场景期间的输入限制 |
| `phase` | `None` 待机、`Casting` 蓄力或等待抛出、`WaitingForBite` 等待、`BiteDetected` 咬钩、`Fighting` 收线、`Pause` 收线间隔、`Caught` 钓获、`Auto` 游戏内挂机 |
| `count`、`capacity` | 当前鱼篓中的鱼数与容量，来自游戏库存和账号数据 |
| `sale` | 待机时提供鱼篓出售状态。缺失时不允许开启自动卖鱼 |
| `sale.locked`、`sale.inventoryOpen`、`sale.shopOpen`、`sale.sellTab` | 锁定鱼数量、背包可见、钓场商店可见、商店当前为出售页且未处于批量锁定模式 |
| `sale.batch`、`sale.allSelected`、`sale.selected`、`sale.confirmOpen` | 一键出售模式、游戏的全选标志、已勾选数量、出售确认窗口可见 |
| `canCast`、`charge` | 抛竿蓄力器已启用且没有正在蓄力、当前蓄力比例 0–1。直接抛竿要求待机并可点击，满篓先卖时检查钓场商店入口 |
| `supportsCastKey` | 钓场待机时指示探针支持空格抛竿且当前钓场具备长按输入组件。启动自动钓鱼要求该能力 |
| `supportsWeakAim` | 待机时为真表示探针支持收杆暴击区单独指定上下限和目标。自定义范围要求此项为真，默认范围无需此能力 |
| `hookProgress` | 咬钩计时已走过的比例，取值 0–1。仅在 `BiteDetected` 且计时条可见时提供 |
| `requestPending` | 待机时游戏仍有请求在队列中，或无法确认队列为空。禁止抛竿。仅查询队列是否非空，不采集请求内容 |
| `barWidth`、`needle`、`needleSpeed` | 判定条宽度、当前指针横坐标和移动速度。位置采用以判定条中心为零点的界面局部坐标，速度单位为局部长度每秒 |
| `normalCenter`、`normalWidth`、`weakCenter`、`weakWidth` | 普通区和弱点区的中心横坐标与宽度 |
| `normalLocked`、`shrinkSpeed` | 普通区锁定状态和未锁定时每秒缩减的宽度 |
| `zone` | 当前输入对应的判定。包括 `weak` 弱点、`normal` 普通、`outside` 区外、`blocked` 锁定、`freeze` 冰冻、`teeth` 咬击、`recovery` 恢复、`trap` 陷阱、`shell` 贝壳、`hold` 长按区 |
| `distance`、`seconds`、`catchName` | 收线界面显示的剩余距离和秒数、渔获弹窗中的名称文本，仅用于展示 |
| `levelUp` | 渔获结算数据中的等级提升标志。为真时等待后续升级弹窗，期间即使阶段为待机也不再次抛竿或结束 |
| `staminaError` | 钓鱼耐力错误窗口可见，独立于确认按钮的显示和可点击状态。只传匹配结果 |

### 主线进度与页面状态

`quest.difficulty` 优先取当前主线任务的难度，`quest.complete` 读取同一章节、同一难度的明确完成记录；尚无该难度记录时为 `false`。没有当前主线任务时，使用该章节已有的最高难度记录。`quicklyQuest.difficulty` 独立表示页面选中的难度，执行前须与当前主线任务及难度一致。

`loading` 表示场景或界面加载，`blocked` 表示等待指示层或输入遮罩；它们与探索页面的 `quicklyQuest.busy` 剧情推进状态分别记录。存在加载或遮挡时，编排器不发送点击，也不以控件暂时消失确认业务已完成。

### 控件标识与坐标

`state.ui` 只包含已订阅且当前已激活的控件。控件存在不代表可点击，`clickable` 还取决于加载、遮挡、控件状态和实际射线命中。列表区域和制造配方使用 `draggable` 表示能否从这里开始拖动。该字段缺省时，桌面端按 `clickable` 判断能否拖动。仅用于拖动的区域即使 `clickable=true` 也禁止普通点击。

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
| `fishing.cast`、`fishing.hook` | 空格蓄力抛竿的界面校验目标、咬钩后点击的提竿按钮 |
| `fishing.fight` | 收线按键的界面校验目标 |
| `fishing.sale.open`、`fishing.sale.batch`、`fishing.sale.all` | 钓场商店入口、一键出售、全选。探针在钓鱼待机时附带当前页面的出售控件 |
| `fishing.sale.review`、`fishing.sale.confirm`、`fishing.sale.close` | 打开卖出确认窗口、按 `sellCount` 核对数量并确认、关闭商店。背包和商店购买页不操作 |
| `fishing.result`、`fishing.level` | 渔获和钓鱼升级弹窗各自的关闭背景 |
| `fishing.stamina` | 钓场待机时，`ErrorMessagePopupUI(Clone)` 正文以 `, error:150402` 结尾的确认按钮。对应 `FishingBiteEnd`（504）的错误 2 |
| `map.controls` | 与 `mapResource` 一起订阅，按当前页面展开以下地图控件 |
| `map.packs`、`map.packs.close`、`map.tab:<分类>`、`map.pack:<章节>`、`map.dock:<章节>:<剩余数>` | 打开与关闭章节列表、选择分类和章节、领取章节插入奖励 |
| `map.skills`、`map.skills.close`、`map.skill:<角色>` | 打开与关闭自用天赋列表、选择对应角色的天赋 |
| `map.skills.list`、`map.packs.list`、`map.packs.tabs`、`map.slot:<角色>` | 前三项为拖动区域，最后一项只用于定位其他角色 |
| `map.open`、`map.close`、`map.prev`、`map.next` | 地图窗口及翻页 |
| `map.hunt.exit:<本图>` | 角色位于狩猎图时，场景小地图上的“离开”按钮。点击前复核实际地图编号和狩猎图标记 |
| `map.waypoint.open:<本图>`、`map.waypoint:<目标地图>` | 与本图已激活的固定传送阵交互、点击目标落点直接传送 |
| `map.move:<地图>`、`map.move.pick:<地图>`、`map.move.confirm:<地图>`、`map.move.cancel` | 普通寻路入口、重叠图标选项、确认或取消 |
| `map.nav.stop:<地图>` | 当前地图与场景物件导航目标所在地图一致时，取消进行中的寻路 |
| `map.gate:<起点>:<出口>:<落点>` | 当前地图的指定出口。重叠选项与确认按钮分别使用 `map.gate.pick` 和 `map.gate.confirm` 前缀，同样核对三个编号 |
| `map.gate.stop:<出口>:<当前地图>` | 取消仍以该出口为目标的原生寻路 |

坐标采用 Unity 渲染区域的物理像素，以左上角为原点。`click` 命令同时携带控件标识与观测尺寸；探针执行前重新定位目标、核对尺寸和命中，再模拟移动、按下和抬起。窗口尺寸或布局变化后不沿用旧坐标。

`craft.recipes`、`map.controls` 只用于订阅。因列表裁剪而不可点击的控件仍可保留位置供桌面端定位。`drag` 携带目标和观测尺寸，每次仅使用 `dragX` 或 `dragY` 一个轴，正值分别向右、向下，绝对值至少 40 个物理像素且不超过对应画面尺寸的三分之一。拖动距离还需足以越过游戏的拖动阈值并产生位移。

列表的 `x`、`y` 始终表示视口中心。探针依次尝试中心和附近可见条目的中心，核对顶层命中、实际拖动接收者、所属滚动容器和终点边界。配方从指定条目起拖。移动到起点后再次校验，按下后先越过拖动阈值，再移动至终点、短暂停留并抬起。地图任务用后续观测确认目标可操作、列表项相对视口沿预期方向移动或出现目标方向的新条目。

落点按控件语义选择，例如 `reward.close` 使用关闭提示所在区域，并核对点击接收者，避免奖励滚动列表拦截。提示尚未显示时保留目标的可见状态，但标记为不可点击。

## 输入生命周期

1. `begin` 创建并启用虚拟鼠标与键盘，保存原输入设置，取得游戏输入控制。
2. `click`、`drag` 或 `key` 执行通用模拟输入，探针不直接调用按钮业务回调或战斗方法。
3. `release` 释放设备输入，恢复原有输入适配器、后台设置和物理设备。

当前游戏 UI 使用 `StandaloneInputModule`，通过 `BaseInput.inputOverride` 读取 Input System 虚拟设备。接管期间允许后台输入，并在 Input System 事件层隔离其他鼠标和键盘的状态事件。Harmony 处理已绑定适配器的失焦判断、鼠标分发观测以及抛竿和收线的空格按键读取。未接管时读取原生输入，插件卸载时解除补丁。

抛竿使用 `kind=key`、`target=fishing.cast` 和 `key=Space`。`releaseAt` 为桌面端在配置范围内抽取的全条蓄力比例，取值 0～1。按下前复核尺寸、钓点和控件，最长按住 2000 毫秒。当前钓场的长按组件读取空格松开状态时，若蓄力已达到目标或已开始回落，探针在该次读取中报告松键。

抛竿按键不携带收线条件。中断或断连时释放虚拟设备，已读到按下的长按组件在下次读键时收到一次松开。抛竿是否入水由后续观测确认。

进入 `BiteDetected` 时随机选定 25%～50% 的已过进度，达到目标后发出 50 毫秒提竿点击。同一次咬钩的重试保留原目标。探针在观测、按下和抬起前都要求咬钩计时条可见、已走过至少 25% 且未结束。渔获、升级和耐力未耗尽提示各按住 100 毫秒。三种弹窗均在观测、按下和抬起前确认游戏允许关闭。耐力提示还要核对窗口与错误号。

收线使用 `kind=key`、`target=fishing.fight` 和 `key=Space`。`pressOn` 是本次允许的判定区数组。`aimRatio` 从区域左缘向右量取，桌面端在 0.35～0.75 内随机选取。未携带此字段的按键使用 0.55。冰冻按实时状态逐次处理，不要求位置。

自定义暴击区时，命令另带 `weakAim`，包含 `min`、`max` 和桌面端随机选取的 `target`，满足 `0 ≤ min ≤ target ≤ max ≤ 1` 且 `min < max`。仅在黄色暴击区 `weak` 使用这组参数，普通区、咬击和恢复标记均使用 `aimRatio`。默认范围省略 `weakAim`，黄色暴击区也使用 `aimRatio`。超时重试保留原目标。

虚拟键按住期间，游戏每次读取空格键时都核对画面尺寸、收线控件、当前区域和指针中心。本帧位置必须在当前区域的允许范围内。指针沿运动方向达到目标，或按本帧位移估计下一帧将越过允许范围时，报告一次按下，随后松键。跳过整个区间时不补按。

瞄准弱点期间，`holdMs` 按预计抵达时间加 150 毫秒计算，通常为 650～2000 毫秒。普通区正在收缩时，预留最后 150 毫秒重新判断可用区域。允许普通区时等待上限为 650 毫秒，解冻为 150 毫秒。达到上限或目标失效仍未触发按键时返回中断，桌面端按最新观测重新判断。实际按键以 `fishing-press` 记录为准，钓获由结算和库存确认。

`virtualMouseBound` 表示 UI 适配器已绑定，`virtualKeyboardBound` 表示有已启用的 Input Action 绑定虚拟键盘，不能据此判断所有按键都可用。

场景移动使用 `kind=key`，`target` 为 `map.step:<章节>:<起点>:<出口>:<落点>`。其中起点和落点均为地图 ID。`key` 取 `W`、`A`、`S`、`D`、`WD`、`WA`、`SA` 或 `SD`。桌面端根据到下一拐点的距离和移动速度计算 `holdMs`，限制在 60–500 毫秒。速度未知时沿用通用按住时间，上限仍为 500 毫秒。

探针在接收命令和按键前两次核对章节、地图、出口、画面尺寸及方向。切图或失去场景操作条件时提前松键。桌面端在后续观测中核对 `mapId` 和场景就绪状态，按键回执本身不能确认过门。

暂停、停止、关闭和断连都会释放输入。心跳超时约两秒后，探针在主线程回收控制；游戏主线程暂停时，回收在恢复后执行。

### 回执、确认与重试

输入回执包含：

| 字段 | 含义 |
|---|---|
| `success` | 输入过程是否成功完成 |
| `interrupted` | 点击或拖动的目标不可操作、事件分发受阻，或按键前出口和移动方向与命令不符 |
| `afterSequence` | 执行后的观测序号下界 |
| `error` | 失败原因 |

回执成功不等于游戏业务成功。桌面端等待序号大于执行下界的新观测，满足任务的确认条件后才提交转移。连续满足帧数按不同观测计算，不重复使用同一快照。

明确中断时 `success=false`、`interrupted=true`。`RoutineMachine` 先检查业务是否已经推进；尚未推进时，等待原动作条件和可点击状态恢复，再进行有限重试，总共最多三次，原确认截止时间不延长。装备制造会话在输入中断或结果确认超时时停止，由新的运行实例重新读取实际进度。

## 输入记录与日志

`input.source` 为 `physical` 或 `automation`。记录包含鼠标按下、抬起、`ui-click` 和 `click-interrupted`。`drag` 记录虚拟鼠标到达终点，`ui-drag` 和 `drag-interrupted` 记录抬起时 Unity 是否将拖动分发给预期接收者。键盘仅记录 Escape、Enter、Space、Tab，文本框获得焦点时不记录按键。抛竿的 `fishing-release` 记录游戏读取到空格松开的帧，`charge` 为该帧的实际蓄力比例，可按 `commandId` 与 `releaseAt` 对照。收线的 `fishing-press` 记录游戏读取到空格按下的帧，`target` 为判定区，`zoneRatio` 为该帧的实际区内位置，解冻时省略。通过 `commandId` 对照指令，自定义暴击区命中时看 `weakAim.target`，其他有位置要求的命中看 `aimRatio`。

排查地图移动时，在 `command` 报文中查看 `command.target`。出口寻路使用 `map.gate:`，普通物件寻路使用 `map.move:`，固定阵落点使用 `map.waypoint:`，方向键短按使用 `map.step:`。短按方向和时长见 `command.key`、`command.holdMs`。WASD 不单独生成键盘输入记录。

探针只保留待发送的最新快照，避免慢客户端积累旧状态。桌面端在内存中保留最近 300 条报文，原始 JSON 文本按 UTF-16 字符数计最多 16 MiB，超限淘汰最旧记录。暂停历史页显示时，后台窗口仍继续更新。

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
| `execution.holdMs` | 鼠标或按键的通用按住时间。地图方向键按[场景移动规则](#输入生命周期)计算 | 150 毫秒，范围 30–2000 |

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

配置缺少品质字段时采用上述默认值，其他有效参数保留。`includeN`、`includeR`、`includeSr`、`includeUr` 不参与读写。品质筛选只影响目标缺口，预估与执行使用完整的随机品质概率，不将概率重新归一化。

### 收取地图资源

| 字段 | 含义 | 默认值与范围 |
|---|---|---|
| `mapResource.packOrder` | 拖动排序后保存的章节内部 ID，从前到后执行，未列入的章节按 ID 升序追加 | 空数组，元素为不重复的正整数 |
| `mapResource.disabledPacks` | 排除的章节内部 ID | 空数组，元素为不重复的正整数 |
| `mapResource.continueOverwhelmAfterAbsorb` | 吸取次数耗尽后是否继续跨章制伏。无论开关状态如何，都会完成本章可执行的制伏和已确认的召集 | `false`，字段缺省时关闭 |

任务启动时按已开放章节生成本轮顺序，运行中读取最新进度和次数，不保存次日计划。只有制伏和吸取触发切章。本章其他地图的 `summon > 0` 且召集可用时可单独触发跨图，数值为 0 或 -1 时不会为召集前往。施放时要求当前场景 `activeSummon > 0`。

| 操作 | 确认条件 | 等待时间 |
|---|---|---|
| 切章或领取插入奖励 | 进入目标章节并返回场景，或出现下一条插入奖励 | 每次最长 90 秒 |
| 离开狩猎图 | 同章内实际地图编号改变，新地图数据和场景就绪 | 最长 90 秒 |
| 固定阵传送 | 角色到达目标地图，场景可见，地图窗口关闭且寻路停止 | 最长 90 秒 |
| 寻路列表项 | 同一页的原选项仍可点击，无确认弹窗且未开始寻路，退出地图后重试一次 | 5 秒后检查是否重开 |
| 场景短按 | 每段后读取地图编号和出口路径，按最新拐点调整方向 | 5 秒仍未接近出口则改试相邻地图的普通寻路 |
| 普通寻路 | 检查目的地和寻路状态。抵达目标地图时可先取消剩余寻路，误入狩猎图时转入离开流程 | 每步最长 180 秒 |
| 探查 | 同一地图的 `researchActive` 生效 | 最长 30 秒 |
| 制伏、吸取、召集 | 同一地图的同组 `used` 增加，结算完成，且对应的 `activeOverwhelm`、`normal + hidden` 或 `activeSummon` 减少 | 每次最长 30 秒 |

消耗操作发出后，结果未确认时不重发。地图任务的拖动中断后，按新观测重新定位。已经进入战斗时停止任务。

### 自动钓鱼

`fishing.maxCasts` 为本轮竿数上限，取非负整数，默认 0 表示不限。抛竿后观察到等待咬钩、咬钩、收线或收线间隔才计一竿，脱钩不退回次数。单独出现 `Caught` 不确认新竿。库存先增加时等待渔获或升级窗口，按鱼篓相对上次核对时的增量计数。先处理渔获、升级或耐力提示，再于待机阶段检查鱼篓和上限。抛竿状态不明时等待确认，超时停止。

`fishing.autoSell` 默认开启，`fishing.sellAtPercent` 默认为 90，取 1～100 的整数。开始任务及每竿结算后，若鱼篓数量 × 100 ≥ 容量 × 阈值且存在未锁定鱼，在下一竿或任务完成前处理出售。全部锁定的鱼篓不触发出售。只处理本次任务由钓场打开的商店，不接管已打开的窗口。

桌面端进入钓场商店出售页，依次点击“一键出售”和“全选”。游戏决定可售范围。全选生效且已选数量为正、未超过未锁定数量时打开确认窗口。确认命令携带 `sellCount`，探针在按下和抬起前复核全选状态、数量与弹窗。提交后不重发，库存减少量须等于提交数量。返回钓场后按剩余库存继续累计渔获，直到库存再次增长才允许下一次出售。

`fishing.chargeMinPercent` 和 `fishing.chargeMaxPercent` 为整条蓄力条的目标百分数下限和上限，默认分别为 70 和 90。两项均为 0～100 的整数，下限须小于上限。正态分布以区间中点为均值、区间宽度的四分之一为标准差，超出上下限重新抽取。同一竿重试沿用原目标。

`fishing.weakMinPercent` 和 `fishing.weakMaxPercent` 为收杆暴击区位置的百分数下限和上限，默认分别为 35 和 75。两项均为 0～100 的整数，下限须小于上限。该范围独立于抛竿蓄力范围。

桌面端通过 `visibleUi`、`staminaError` 以及对应控件判断弹窗是否仍在。收到点击成功回执后，同一弹窗持续可操作 800 毫秒才开始复查稳定帧数，第二次点击后等待 1600 毫秒。提竿后若咬钩阶段和计时条持续可操作 200 毫秒，可再次提竿。每个阶段最多尝试 3 次，遮挡、暂停或按钮不可用会清空重试计时，重试不延长首次点击的确认期限。

未钓获时，请求结束后抛竿按钮须连续可用 1 秒，再按稳定观测次数确认重抛。达到上限时只要求按钮显示。遮挡、切场、暂停或待处理请求会清空计时。待机且无请求时若按钮持续 2 秒未显示，停止并提示重新进入钓场。

抛竿、关闭结算和结束判断采用通用连续稳定观测次数。提竿和收线使用最新观测。等待咬钩最长 60 秒，单次连续收线最长 120 秒，等待钓获弹窗最长 30 秒。其他阶段使用通用确认超时。脱离原钓场或出现游戏内挂机时停止。

### 保存与执行

任务启动时固定本次使用的配置。空闲时保存会立即刷新装备、地图和钓鱼看板，执行中的看板在任务结束后使用已保存设置。应用级日志开关在保存时立即启停文件记录。

装备会话的任务状态使用 `recipe:<配方 ID>` 标识当前处理项，由装备看板自行映射至对应装备行。制造确认使用专用结果超时，等待 `equipmentCount` 增量达到本批数量且 `busy=false`，累计实际增加的装备件数。数量调整等待对应配方的 `quantity` 达到目标值，导航动作使用通用确认参数。

主线任务处理快速探索、自动剧情、可选战前剧情、战斗、结算、返回与奖励，并根据自身的章节、难度和战败观测限制运行范围。任务面板中的流程图由主线界面维护业务阶段映射。

任务接口与注册方式见[开发指南](development.md#扩展任务)。
