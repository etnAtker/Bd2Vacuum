# 游戏状态与输入

[开发与构建](development.md) · [配置参考](settings.md) · [混淆名称表](probe-symbols.md)

[GameReader.Read](../src/Bd2Vacuum/Game/GameReader.cs) 在 Unity 主线程创建一次决策使用的 [GameFrame](../src/Bd2Vacuum/Tasks/GameFrame.cs)。只读取选中任务需要的数据。首次查找控件时定位并在同一帧复用，执行前重新确认。路线测量在规划或执行移动时进行。

[装备](#装备收藏与制造) · [地图](#地图资源与页面状态) · [钓鱼](#钓鱼阶段与判定条) · [主线](#主线进度与页面状态) · [教材](#战术教材与战斗队列) · [控件](#控件标识与坐标) · [动作确认](#动作确认)

## 装备收藏与制造

装备观测在章节及账号数据就绪、加载结束后提供。`EquipmentCollection.Entries` 取收藏表中当前开放的通用装备条目。每个品质用收藏表的行 ID 查询点亮状态，`Quality` 的 `0`、`1`、`2`、`3` 对应普通、高级、顶级、传说，`Grade` 的 `1`、`2`、`3`、`4` 对应 N、R、SR、UR。

`EquipmentCrafting.Recipes` 将制造表、随机箱和奖励组展开为实际产物 `EquipmentIds`。装备和材料名称通过游戏的 `NameTextTable` 读取，配方标题通过 `LocalTextTable` 读取。材料的 `Owned` 表示背包数量。选中制造角色后，配方提供对应的 `CatalystCost`，角色尚未确定时该值为空。`ListedRecipeIds` 表示当前制造列表展示的配方，`SelectedRecipeId`、`Quantity` 和 `MaxQuantity` 分别表示制造详情页的配方、数量和数量上限。

## 地图资源与页面状态

地图任务读取地图状态和战斗状态。下表字段位于 `MapResource`。场景切换时，先等待当前 `MapId` 对应的地图行、章节列表和天赋数据就绪。

| 字段 | 含义 |
|---|---|
| `PackId`、`MapId`、`FieldVisible`、`Busy` | 角色所在章节与地图、场景界面是否可见、技能或结算是否进行中 |
| `SummaryReady`、`Packs` | 周汇总是否已加载，以及章节内部 ID `PackId`、卡片编号 `DisplayNumber`、名称 `Name`、分类 `Tab`、资源余量 `Boxes` 和怪物余量 `Monsters`。未取得的数量为 `null`，怪物汇总未单列奖励怪 |
| `Maps` | 本章地图编号、名称、狩猎图标记 `IsHuntingGround`、固定传送阵激活状态 `HasWaypoint`，普通和隐藏资源余量 `normal`、`Hidden`，奖励怪及可制伏怪物估计数 `Summon`、`Overwhelm`。怪物数据未确认时为 -1 |
| `RoutesReady` | 本章出口表能否完整解析。需要跨图时按出口与固定阵规划，出口表缺失时停止并报告原因 |
| `Maps[].Gates` | 每个出口含编号 `Id`、当前条件下的目的地 `To` 和可选的出口坐标 `Position`。本图额外提供已知的落点 `Arrival`、原生寻路标记 `AutoMove` 和可用的路径 `Path`。坐标使用世界坐标 `X`、`Z` |
| `Maps[].MoveSpeed`、`Maps[].WaypointPosition`、`Maps[].WaypointPath` | 移动速度、已激活阵点的位置和当前场景中通往该阵点的路径。阵点和出口路径均包含长度 `Length` 与指向下一拐点的 `DeltaX`、`DeltaZ`。无法计算完整路径时留空 |
| `DirectionKeys` | 接管期间游戏的移动动作是否绑定虚拟键盘的 W、A、S、D |
| `ActiveBoxes`、`ActiveSummon`、`ActiveOverwhelm` | 当前场景已经显形的资源和实际激活目标数 |
| `Skills`、`Catalyst`、`ResearchActive` | 角色天赋列表、天赋药库存和探查效果。天赋行包含 `CharacterId`、`GroupId`、`Kind`、`Available`、`Level`、`Exp`、`NeedExp`、`Cost`、`Used` 和 `Limit` |
| `SkillsOpen`、`ListedCharacters`、`SkillsHorizontal` | 自用天赋菜单、角色顺序及滚动方向 |
| `PackTab`、`ListedPacks`、`PacksHorizontal` | 当前章节分类、章节列表及滚动方向。分类 -1 表示未打开，1 为每周奖励 |
| `TravelPageId`、`TravelMapIds`、`Navigating` | 当前预览地图、可翻页地图及寻路状态。预览页变化不能确认角色已到达 |
| `PortalMode`、`WaypointMode` | 区分人物开阵窗口与固定传送阵窗口。任务只操作固定传送阵，普通地图两者均为假 |
| `WaypointCost`、`PortalAffordable` | 固定传送阵的单价及支付条件。仅允许免费或余额足够的金币费用 |
| `WaypointUses` | 按当前金币余额可支付的传送次数。免费时为 2147483647，不能支付时为 0 |

`Packs` 用于决定有哪些章节可排入本轮，`ListedPacks` 用于定位游戏当前分类中的条目。两者都使用内部 ID。章节标签根据 `Tab` 显示大师、主线、角色或活动。前三类使用游戏的正数章号 `DisplayNumber`，列表位置表示收取优先级。周汇总未知时允许进章核对，余量为零时跳过相应目标。

`Skills[].Kind` 中，3 表示制伏，4 表示吸取，6 表示探查，20 表示召集。统计每日次数时，先按技能类型筛选，再按 `GroupId` 分组。每组剩余次数取组内最大 `Limit` 减去最大 `Used`，最低为零。只在吸取总上限大于零、各组剩余均为零时判定吸取耗尽。

`Skills[].Level` 表示天赋等阶。制伏、吸取和召集的 `Exp` 为本阶已积累的经验，可超过本阶升阶所需的 `NeedExp`。当 `Exp < NeedExp` 时，本阶经验未满。临时角色、满阶天赋和探查的这两个经验字段均为 0。

## 钓鱼阶段与判定条

钓鱼任务读取 `Fishing` 和下表对应的钓鱼控件。阶段取自钓鱼管理器。等待咬钩和鱼已咬钩共用一个按钮，按钮可见不能确认已咬钩。钓场、结算、背包、商店和卖出确认窗口都不可见时，`Fishing` 为空。

| 字段 | 含义 |
|---|---|
| `AreaId`、`Busy` | 当前钓场地图组 ID、切换场景期间的输入限制 |
| `Phase` | `None` 待机、`Casting` 蓄力或等待抛出、`WaitingForBite` 等待、`BiteDetected` 咬钩、`Fighting` 收线、`Pause` 收线间隔、`Caught` 钓获、`Auto` 游戏内挂机 |
| `Count`、`Capacity` | 当前鱼篓中的鱼数与容量，来自游戏库存和账号数据 |
| `Sale` | 待机时提供鱼篓出售状态。缺失时不允许开启自动卖鱼 |
| `Sale.Locked`、`Sale.InventoryOpen`、`Sale.ShopOpen`、`Sale.SellTab` | 锁定鱼数量、背包可见、钓场商店可见、商店当前为出售页且未处于批量锁定模式 |
| `Sale.Batch`、`Sale.AllSelected`、`Sale.Selected`、`Sale.ConfirmOpen` | 一键出售模式、游戏的全选标志、已勾选数量、出售确认窗口可见 |
| `CanCast` | 抛竿蓄力器已启用且未在蓄力。实际蓄力比例由 `ReadCharge` 在游戏读取空格键时取得。直接抛竿要求待机并可点击，满篓先卖时检查钓场商店入口 |
| `SupportsCastKey` | 钓场待机时指示插件支持空格抛竿且当前钓场具备长按输入组件。启动自动钓鱼要求该能力 |
| `HookProgress` | 咬钩计时已走过的比例，取值 0–1。仅在 `BiteDetected` 且计时条可见时提供 |
| `RequestPending` | 待机时游戏仍有请求在队列中，或无法确认队列为空。禁止抛竿。仅查询队列是否非空，不采集请求内容 |
| `Needle`、`NeedleSpeed` | 当前指针横坐标和移动速度。位置采用以判定条中心为零点的界面局部坐标，速度单位为局部长度每秒 |
| `NormalWidth`、`WeakCenter`、`WeakWidth` | 普通区宽度、弱点区中心横坐标和宽度 |
| `NormalLocked`、`ShrinkSpeed` | 普通区锁定状态和未锁定时每秒缩减的宽度 |
| `Zone` | 当前输入对应的判定。包括 `weak` 弱点、`normal` 普通、`outside` 区外、`blocked` 锁定、`freeze` 冰冻、`teeth` 咬击、`recovery` 恢复、`trap` 陷阱、`shell` 贝壳、`hold` 长按区 |
| `Distance`、`Seconds`、`CatchName` | 收线界面显示的剩余距离和秒数、渔获弹窗中的名称文本，仅用于展示 |
| `LevelUp` | 渔获结算数据中的等级提升标志。为真时等待后续升级弹窗，期间即使阶段为待机也不再次抛竿或结束 |
| `StaminaError` | 钓鱼耐力错误窗口可见，独立于确认按钮的显示和可点击状态。只记录匹配结果 |

## 主线进度与页面状态

`Quest.Difficulty` 优先取当前主线任务的难度，`Quest.Complete` 读取同一章节、同一难度的明确完成记录，尚无该难度记录时为 `false`。没有当前主线任务时，使用该章节已有的最高难度记录。`QuicklyQuest.Difficulty` 独立表示页面选中的难度，执行前须与当前主线任务及难度一致。

`Loading` 表示场景或界面加载，`Blocked` 表示等待指示层或输入遮罩，它们与探索页面的 `QuicklyQuest.Busy` 剧情推进状态分别记录。存在加载或遮挡时，任务执行器不发送点击，也不以控件暂时消失确认业务已完成。

## 战术教材与战斗队列

[教材读取](../src/Bd2Vacuum/Game/GameReader.Tactics.cs)分别读取当前界面和本期通关记录。[规划器](../src/Bd2Vacuum/Tasks/TacticsPlanner.cs)只在我方准备阶段且战斗界面允许操作时使用队列。

| 状态 | 读取与换算 |
|---|---|
| 期数与关号 | 关卡列表从条目绑定读取组号，详情和战斗从关卡表读取组号与关号。按组号查找[内嵌攻略](development.md#维护战术教材攻略)，按通关记录跳过已完成的关卡 |
| 回合与队列 | 我方奇数回合对应攻略下标 `turn / 2`，取整数。记录 SP、当前选中角色和出手顺序。跳过攻略中的 `dead`，按简中名称匹配存活角色，按召唤物标记匹配单个召唤物 |
| 站位 | 游戏从前往后每列三格，攻略从上往下每行四格。两者从 0 开始，游戏格号 `i` 对应攻略格号 `i % 3 * 4 + 3 - i / 3`，除法取整数。看板与动作提示显示攻略格号加 1 |
| 预约动作 | 优先读取击退标记。内部动作值为 −1（击退）、0（普攻）或正数（技能服装 ID）。爆发等级取自已预约的技能 |

开启[唯一服装匹配](settings.md#战术教材)后，读取非召唤角色的完整行动列表，筛选 `BCA_SKILL` 并按有效服装 ID 去重。只在结果唯一且名称与攻略不符时改用该 ID。冷却、打断、沉默或界面裁剪不改变服装数量。

## 控件标识与坐标

`GameFrame.Ui` 只包含已定位且当前已激活的控件。控件存在不代表可点击，`Clickable` 还取决于加载、遮挡、控件状态和实际射线命中。列表区域和制造配方使用 `Draggable` 表示能否从这里开始拖动。只有确认可用的拖动接收者后才允许拖动。仅用于拖动的区域即使 `Clickable=true` 也禁止普通点击。

| 标识 | 对应操作 |
|---|---|
| `field.quicklyQuest` | 从场景打开快速探索 |
| `quicklyQuest.auto` | 开启自动剧情 |
| `quicklyQuest.battle` | 从快速探索进入战斗 |
| `story.skip` | 跳过当前剧情 |
| `story.skipConfirm` | 确认跳过 |
| `reward.close` | 关闭奖励界面 |
| `battle.auto` | 切换游戏自动战斗 |
| `battle.winExit` | 胜利结算后退出 |
| `tactics.stage:<关号>`、`tactics.enter`、`tactics.exit` | 列表选关、详情开始、胜利结算点击区域 |
| `tactics.auto`、`tactics.skill`、`tactics.burst` | 自动战斗、自动技能、自动爆发开关 |
| `tactics.cell:<格号>`、`tactics.order`、`tactics.slot:<角色 ID>` | 按从 0 开始的攻略格号点选或换位。调序时按角色 ID 定位拖动起点和目标位置的角色 |
| `tactics.repel:<角色 ID>:`、`tactics.damage:<角色 ID>:` | 当前角色的击退、普攻卡。服装名为空，保留末尾分隔符 |
| `tactics.skills:<角色 ID>:<服装名>` | 按当前角色和服装名定位技能卡，召唤物的服装名为空 |
| `tactics.skillId:<角色 ID>:<服装 ID>` | 攻略服装名不符时，按唯一的实际服装号定位技能卡 |
| `tactics.plus:<角色 ID>`、`tactics.minus:<角色 ID>`、`tactics.start` | 已选技能爆发加一级、减一级、提交回合 |
| `craft.recipe:<配方 ID>` | 选择对应制造配方 |
| `craft.list` | 制造配方滚动列表 |
| `craft.back` | 从制造详情返回配方列表 |
| `craft.minimum` | 将制造数量减至单件 |
| `craft.plus` | 制造数量增加一件 |
| `craft.minus` | 制造数量减少一件 |
| `craft.ten` | 点击数量 +10，当前为一件时设为十件，并受游戏最大数量限制 |
| `craft.make` | 普通制造按钮 |
| `craft.result.close` | 关闭单件制造结果 |
| `fishing.cast`、`fishing.hook` | 空格蓄力抛竿的界面校验目标、咬钩后点击的提竿按钮 |
| `fishing.fight` | 收线按键的界面校验目标 |
| `fishing.sale.open`、`fishing.sale.batch`、`fishing.sale.all` | 钓场商店入口、一键出售、全选。进入出售流程时读取对应控件 |
| `fishing.sale.review`、`fishing.sale.confirm`、`fishing.sale.close` | 打开卖出确认窗口、按 `SellCount` 核对数量并确认、关闭商店。背包和商店购买页不操作 |
| `fishing.result`、`fishing.level` | 渔获和钓鱼升级弹窗各自的关闭背景 |
| `fishing.stamina` | 钓场待机时，`ErrorMessagePopupUI(Clone)` 正文以 `, error:150402` 结尾的确认按钮。对应 `FishingBiteEnd`（504）的错误 2 |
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

坐标采用 Unity 渲染区域的物理像素，以左上角为原点。`click` 命令同时携带控件标识与观测尺寸，插件执行前重新定位目标、核对尺寸和命中，再模拟移动、按下和抬起。窗口尺寸或布局变化后不沿用旧坐标。

因列表裁剪而不可点击的控件仍可保留位置供任务定位。`drag` 携带目标和观测尺寸，每次仅使用 `DragX` 或 `DragY` 一个轴，正值分别向右、向下，绝对值至少 40 个物理像素且不超过对应画面尺寸的三分之一。拖动距离还需足以越过游戏的拖动阈值并产生位移。

列表的 `X`、`Y` 始终表示视口中心。插件依次尝试中心和附近可见条目的中心，核对顶层命中、实际拖动接收者、所属滚动容器和终点边界。配方从指定条目起拖。移动到起点后再次校验，按下后先越过拖动阈值，再移动至终点、短暂停留并抬起。地图任务用后续观测确认目标可操作、列表项相对视口沿预期方向移动或出现目标方向的新条目。

落点按控件语义选择，例如 `reward.close` 使用关闭提示所在区域，并核对点击接收者，避免奖励滚动列表拦截。提示尚未显示时保留目标的可见状态，但标记为不可点击。

## 谈心答案提示

[CounselingHint](../src/Bd2Vacuum/Game/CounselingHint.cs) 在 `VisualNovelSelectChoiceItem.StateUI` 刷新后读取当前启用的选项。谈心会打乱选项顺序，判定时用选项保留的[原始索引](probe-symbols.md#谈心答案提示)与 `FriendshipDefaultTable.CorrectSelectDialogIndex` 比较。插件只显示游戏在正常谈心中隐藏的 `_friendshipCounselingCorrect`，回放时由游戏显示。关闭提示或卸载业务模块时收起插件显示的标记。

玩家点击后，游戏将显示位置映射回原始索引并提交选择。插件不修改选项顺序、回放状态或点击回调。

## 输入生命周期

[数字输入框](../src/Bd2Vacuum/UI/NumberInput.cs)通过 IMGUI 编辑文本。编辑期间插件快捷键暂停响应，游戏输入适配器屏蔽新按下的真实按键，保留原先按住的键和抬起事件。输入确认后按[配置范围](settings.md#配置字段)校验并保存，取消编辑保留原值。

开启“右键返回”后，插件在游戏窗口有焦点时读取真实鼠标右键的按下事件。鼠标位于插件界面内、拖动插件控件、编辑数字、录入快捷键或已按住 Esc 时跳过。其余情况下，虚拟键盘在同一帧内按下并松开 Esc，由游戏通过 Unity Input System 的默认 `Back` 绑定处理返回。插件保留任务正在按住的键，空闲时仅临时启用虚拟键盘。

执行器在开始时启用虚拟设备并记录后台设置。面板绘制和点击使用 Unity IMGUI。游戏 UI 通过 `StandaloneInputModule.inputOverride` 读取鼠标位置、按键和滚轮，模拟动作以外的真实输入遵循焦点和面板区域。移动键按路程和速度决定按住时间，钓鱼按蓄力和判定区条件输入。

点击、拖动和按键完成后记录当前帧，等待后续帧确认业务结果。同一帧不重复计入稳定次数。拖动中断后重新定位，制造、出售和付费传送等消耗操作须先核对结果。暂停等待本次输入结束，停止、超时和异常立即清理模拟输入。插件停用时移除适配器和补丁。

## 动作确认

### 地图资源

| 操作 | 确认条件 | 等待时间 |
|---|---|---|
| 切章或领取插入奖励 | 进入目标章节并返回场景，或出现下一条插入奖励 | 每次最长 90 秒 |
| 离开狩猎图 | 同章内实际地图编号改变，新地图数据和场景就绪 | 最长 90 秒 |
| 固定阵传送 | 角色到达目标地图，场景可见，地图窗口关闭且寻路停止 | 最长 90 秒 |
| 寻路列表项 | 同一页的原选项仍可点击，无确认弹窗且未开始寻路，退出地图后重试一次 | 5 秒后检查是否重开 |
| 场景短按 | 每段后读取地图编号和出口路径，按最新拐点调整方向 | 5 秒仍未接近出口则改试相邻地图的普通寻路 |
| 普通寻路 | 检查目的地和寻路状态。抵达目标地图时可先取消剩余寻路，误入狩猎图时转入离开流程 | 每步最长 180 秒 |
| 探查 | 同一地图的 `ResearchActive` 生效 | 最长 30 秒 |
| 制伏、吸取、召集 | 同一地图的同组 `Used` 增加，结算完成，且对应的 `ActiveOverwhelm`、`Normal + Hidden` 或 `ActiveSummon` 减少 | 每次最长 30 秒 |

消耗操作发出后，结果未确认时不重发。地图任务的拖动中断后，按新观测重新定位。已经进入战斗时停止任务。

### 自动钓鱼

抛竿后观察到等待咬钩、咬钩、收线或收线间隔才计一竿。单独出现 `Caught` 不确认新竿。库存先增加时等待渔获或升级窗口，按鱼篓相对上次核对时的增量计数。先处理渔获、升级或耐力提示，再于待机阶段检查鱼篓和上限。抛竿状态不明时等待确认，超时停止。

任务进入钓场商店出售页，依次点击“一键出售”和“全选”。游戏决定可售范围。全选生效且已选数量为正、未超过未锁定数量时打开确认窗口。确认命令携带 `SellCount`，插件在按下和抬起前复核全选状态、数量与弹窗。提交后不重发，库存减少量须等于提交数量。返回钓场后按剩余库存继续累计渔获，直到库存再次增长才允许下一次出售。

任务通过 `VisibleUi`、`StaminaError` 以及对应控件判断弹窗是否仍在。Unity 分发点击后，同一弹窗持续可操作 800 毫秒才开始复查稳定帧数，第二次点击后等待 1600 毫秒。提竿后若咬钩阶段和计时条持续可操作 200 毫秒，可再次提竿。每个阶段最多尝试 3 次，遮挡、暂停或按钮不可用会清空重试计时，重试不延长首次点击的确认期限。

未钓获时，请求结束后抛竿按钮须连续可用 1 秒，再按稳定观测次数确认重抛。达到上限时只要求按钮显示。遮挡、切场、暂停或待处理请求会清空计时。待机且无请求时若按钮持续 2 秒未显示，停止并提示重新进入钓场。

抛竿、关闭结算和结束判断采用通用连续稳定观测次数。提竿和收线使用最新观测。等待咬钩最长 60 秒，单次连续收线最长 120 秒，等待钓获弹窗最长 30 秒。其他阶段使用通用确认超时。脱离原钓场或出现游戏内挂机时停止。

### 战术教材

**自动设置**　点击 `tactics.enter` 前、接续我方准备回合或从暂停继续时，[ManualBattle](../src/Bd2Vacuum/Game/UnityInput.Tactics.cs) 将 `PlayerPrefs` 中的 `is_auto_battle`、`is_auto_skill_battle`、`is_auto_burst_battle` 临时置零。首次记录各键是否存在和原值，连续过关时沿用这份记录。战斗中按顺序点击仍开启的项，逐项确认关闭。

暂停、停止、完成或出错时，`RestoreTactics` 在释放输入时还原原值，删除原先不存在的键，调用 `PlayerPrefs.Save()` 并清除记录。恢复的是游戏偏好，当前战斗按钮的显示取决于客户端刷新时机。

**指针与命中**　`battleDrag` 按目标标识定位起点和终点，按下前复核画面、关卡、回合、队列、SP、开关和命中。战场格以战斗相机投影碰撞体中心，校验 UI 遮挡及首个命中的战场格。战场按键和调序坐标由虚拟指针提供。战场读到按下后中断时，下一次轮询补一次屏外抬起。

**动作确认**　[教材会话](../src/Bd2Vacuum/Tasks/TacticsRoutine.cs)按编号选择首个未通关关卡。每一步使用后续观测确认结果，再规划下一步。

| 操作 | 继续条件 |
|---|---|
| 选关与进战 | 详情绑定目标关号。进入战斗后详情关闭，关号一致且回合数大于 0 |
| 换位与调序 | 角色到达目标格，再逐个核对出手位置上的角色 ID，完成后退出调序 |
| 选择动作 | 先处理普攻、击退和需要降低的爆发。技能卡须排除冷却、打断和沉默。按唯一服装 ID 选择时还要检查禁用状态，并用该 ID 确认预约 |
| 调整爆发 | 每次增减一级，确认预约服装 ID 未变且等级符合本次调整 |
| 提交回合 | 站位、顺序、动作和爆发均符合攻略才提交。等待下一我方准备回合或胜利结算，输入中断后也先等结果 |
| 退出结算 | 回到关卡列表、详情已关闭且通关记录包含该关，再选择下一关 |

进战、提交回合和退出结算的确认上限为 120 秒，其余步骤使用 [`execution.confirmationTimeoutMs`](settings.md#通用配置)。

### 装备补缺与主线探索

装备会话的任务状态使用 `recipe:<配方 ID>` 标识当前处理项，由装备看板自行映射至对应装备行。制造确认使用专用结果超时，等待 `EquipmentCount` 增量达到本批数量且 `Busy=false`，累计实际增加的装备件数。数量调整等待对应配方的 `Quantity` 达到目标值，导航动作使用通用确认参数。

主线任务处理快速探索、自动剧情、可选战前剧情、战斗、结算、返回与奖励，并根据自身的章节、难度和战败观测限制运行范围。看板根据任务状态标出所在阶段。
