# 插件混淆名称与字段含义

[游戏版本适配 SOP](probe-adaptation.md) · [游戏状态与输入](game-state.md) · [开发指南](development.md)

适用客户端为 **1231**，业务模块 **0.9.7**，`Assembly-CSharp.dll` 的 MVID 为 `7126a73f-f6ff-47c9-a090-db0492d5d5a3`。本文覆盖插件源码直接使用的 **410 个不同混淆名称**，其中 33 个字段名通过反射读取，2 个嵌套类型名用于识别移动确认回调，24 个方法名用于定位鼠标轮询、收线按键、战斗调序、谈心选项刷新和采样版的 V2 行动结算。

## 查阅与维护

- 从异常或源码复制完整名称，在本文精确搜索。先看声明类型，再看插件读取方法。同名成员按声明类型分行，基类成员按实际声明位置登记。表中列出有代表性的读取入口。
- “反射字段”由 `GameReader.Field` 沿继承链查找。“反射静态字段”由 `OverwhelmPending` 读取。“反射方法”由 `UnityInput.BindPointerReaders`、`UnityInput.BindFishingSpace`、`UnityInput.PrepareTactics`、`CounselingHint.Bind` 和 `BattleProbe.Start` 定位补丁目标。“回调类型”按 `Action.Target.GetType().Name` 匹配。其余成员由编译器绑定。
- 类型行标出外层类型或全局命名空间。混淆的数据类型可通过表中标注的返回值、集合元素或访问路径定位。中文含义描述插件使用的条件，不能据此推断游戏内所有用途。
- 首次使用、替换或移除混淆名称时，同步维护对应行。客户端更新时复核所属类型、赋值分支、取值单位及枚举含义，核对版本和 MVID。

[主线与战斗](#主线与战斗) · [战术教材](#战术教材) · [战斗采样](#战斗采样) · [装备制造与收藏](#装备制造与收藏) · [章节与奖励汇总](#章节与奖励汇总) · [地图布置与场景对象](#地图布置与场景对象) · [一次性收集指示器](#一次性收集指示器) · [怪物与制伏结算](#怪物与制伏结算) · [出口与移动路径](#出口与移动路径) · [自用天赋与技能次数](#自用天赋与技能次数) · [地图预览与固定传送阵](#地图预览与固定传送阵) · [寻路目标与确认回调](#寻路目标与确认回调) · [列表与拖动](#列表与拖动) · [自动钓鱼](#自动钓鱼) · [谈心答案提示](#谈心答案提示)

## 主线与战斗

[GameReader.cs](../src/Bd2Vacuum/Game/GameReader.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 插件方法 |
|---|---|---|---|---|
| `ὤὢὨὧὠὮὧὪὥὪὣ` | 全局 | 枚举 | 任务类别。传入 `Main` 读取当前主线 | `ReadQuest` |
| `ὯὠὪὩὥὨὣὫὫὫὩ` | `PackManager` | 属性 `int` | 当前章节 ID，用于查任务进度和校验角色实际所在章节 | `ReadQuest` |
| `ὠὬὣὮὡὩὬὡὭὧὩ` | 全局 | 类 | 章节任务进度查询，提供难度记录和任务条件判定 | `ReadQuest` |
| `ὣὦὣὦὭὬὣὮὤὬὤ` | `ὠὬὣὮὡὩὬὡὭὧὩ` | 方法 | 取指定章节 `QuestLevel` 最大的进度记录。没有当前主线时用于回退 | `ReadQuest` |
| `ὢὯὯὡὫὤὧὭὯὮὪ` | `ὠὬὣὮὡὩὬὡὭὧὩ` | 方法 | 按章节 ID 和当前任务的 `QuestLevel` 查进度，读取 `IsLevelComplete` | `ReadQuest` |
| `ὬὯὥὮὡὢὤὨὮὯὩ` | 全局 | 类 | 任务定义查询 | `ReadQuest` |
| `ὫὠὪὤὩὥὣὭὯὭὦ` | `ὬὯὥὮὡὢὤὨὮὯὩ` | 方法 | 按任务 ID 查任务定义，定位当前任务的条件类型 | `ReadQuest` |
| `ὠὪὬὡὬὧὬὥὪὤὫ` | 任务定义 DTO | 字段 `int` | 任务条件类型编号，转为 `Define_QuestConditionType` 得到 `Kind` | `ReadQuest` |
| `ὮὬὢὡὣὮὭὪὯὫὠ` | `QuicklyQuestUI` | 反射字段 `bool` | 快速探索自动推进协程正在处理任务与奖励。为真时屏蔽快速探索操作 | `ReadQuicklyQuest` |
| `ὩὤὭὡὣὣὣὣὥὫὤ` | `QuicklyQuestUI` | 属性 `int` | 快速探索界面当前索引，传给 `GetQuestDtoByIndex` | `ReadQuicklyQuest` |
| `ὦὬὫὠὩὦὯὠὦὢὫ` | GetQuestDtoByIndex 返回值 | 字段 `int` | 快速探索选中任务的 ID，写入 `SelectedQuestId` | `ReadQuicklyQuest` |
| `ὮὣὪὡὠὮὥὡὪὫὬ` | `QuicklyQuestUI` | 属性 `Define_Difficulty` | 快速探索页面显示的难度，独立于主线业务进度 | `ReadQuicklyQuest` |
| `ὮὢὬὢὡὠὯὠὬὥὧ` | `BattlePlayManager` | 静态属性 `BattlePlayManager` | 当前战斗管理器实例 | `ReadBattle` |
| `ὮὡὭὬὠὤὡὩὦὧὡ` | `BattlePlayManager` | 属性 `bool` | 战斗流程处于活动状态。为真时才继续读取自动战斗、结束状态和结果 | `ReadBattle` |

## 战术教材

[GameReader.Tactics.cs](../src/Bd2Vacuum/Game/GameReader.Tactics.cs) · [UnityInput.Tactics.cs](../src/Bd2Vacuum/Game/UnityInput.Tactics.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 插件方法 |
|---|---|---|---|---|
| `ὬὫὮὤὯὧὫὡὫὫὭ` | 全局 | 静态类 | 教材进度缓存 | `ReadTactics` |
| `ὪὩὠὭὭὮὮὩὧὩὠ` | `ὬὫὮὤὯὧὫὡὫὫὭ` | 静态属性 | 本期通关记录列表，取已通关的关号 | `ReadTactics` |
| `ὨὡὮὧὣὭὡὨὠὭὭ` | `TarosTacticsBingoBattleInfoPopupUI` | 反射字段 | 详情页绑定的关卡表，确认待进入的组号和关号 | `ReadTactics` |
| `ὧὢὮὪὧὨὣὢὨὮὩ` | `TacticsBingoGridItem` | 反射字段 | 关卡列表条目绑定的关卡表，按关号定位按钮 | `ReadTactics` |
| `ὩὥὧὠὫὣὢὡὪὪὯ` | `BattlePlayManager` | 属性 | 战斗绑定的关卡表，读取 `GroupId` 和 `Id` | `ReadTactics`、`ReadSolverBattle` |
| `ὡὤὦὦὪὩὤὤὨὢὯ` | `BattlePlayManager` | 属性 | 战斗处于准备或回合阶段，须另核对我方回合和界面可操作性 | `ReadFormation` |
| `ὭὯὩὬὩὥὤὩὨὡὯ` | 全局 | 枚举 | 传入 `TT_BLUE` 查询我方，传入 `TT_RED` 查询敌方 | `ReadFormation` |
| `ὥὭὮὦὡὥὩὠὢὬὫ` | `BattlePlayManager.GetPlayData(side)` 返回值 | 属性 | 双方当前 SP | `ReadFormation`、`ReadSolverBattle` |
| `ὩὦὧὣὭὧὣὮὩὦὭ` | `BattleUIBase` | 属性 | 回合已经提交或正在执行，为真时不编排行动 | `ReadFormation` |
| `ὢὬὩὢὪὣὡὦὦὫὣ` | `BattleUIBase` | 属性 | 是否已打开出手顺序调整 | `ReadFormation` |
| `ὯὤὩὠὬὥὯὨὠὤὠ` | `BattleUIBase` | 属性 | 定位暂停、自动战斗、自动技能和自动爆发按钮的 `BattleUIHUD` | `ResolveTactics` |
| `_objPauseBtn` | `BattleUIHUD` | 反射字段 | 战斗暂停按钮，读取点击区域 | `ResolveTactics` |
| `_RetryButton` | `BattlePauseUI` | 反射字段 | 暂停页的重新挑战按钮 | `ResolveTactics` |
| `ὤὦὨὮὣὢὯὣὩὡὩ` | `BattlePopupUI` | 反射字段 | 仅在弹窗类型为 `BPT_RETRY` 时定位回退按钮 | `ResolveTactics` |
| `_objRetryPreviousButton` | `BattlePopupUI` | 反射字段 | 上一回合，核对可见和可交互状态 | `ResolveTactics` |
| `_objRetryButton` | `BattlePopupUI` | 反射字段 | 从最初重新挑战 | `ResolveTactics` |
| `Update` | `BattleGridTouchManager` | 方法 | 格子按键与位置轮询，模拟拖动期间传入虚拟指针 | `BindGrid` |
| `ὠὯὡὤὭὯὡὠὦὩὠ` | `BattleGridTouchManager` | 反射方法 | 战斗镜头的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὢὥὯὦὯὩὮὭὢὢὪ` | `BattlePlayManager` | 反射方法 | 战斗等待点击协程的 MoveNext的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `Update` | `BattleUIComponent_CharInfoList` | 反射方法 | 战斗角色信息列表的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὮὯὧὬὯὪὣὧὧὮὦ` | `FieldSelector` | 反射方法 | 地图目标选择的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὦὩὨὫὫὪὪὫὨὯὪ` | `FieldSelector` | 反射方法 | 地图目标选择的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὠὥὨὫὣὢὡὤὡὮὧ` | `FieldSelector` | 反射方法 | 地图目标选择的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὢὠὪὦὭὫὩὫὥὣὨ` | `WorldMapUI` | 反射方法 | 世界地图拖动的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `Update` | `PinchableScrollRect` | 反射方法 | 可缩放列表的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `Update` | `FishingCameraController` | 反射方法 | 钓鱼镜头的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὣὢὭὫὯὭὤὥὠὯὮ` | `FishingCameraController` | 反射方法 | 钓鱼镜头的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὡὫὠὥὤὨὥὥὯὫὮ` | `gamfs.Fishing.Aquarium.AquariumFieldVirtualCameraController` | 反射方法 | 水族箱镜头的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὩὯὤὠὥὮὯὯὪὫὤ` | `AvatarLifeEstateEditUI` | 反射方法 | 庄园编辑的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὨὢὭὬὠὭὭὪὨὮὦ` | `AvatarLifeEstateEditUI` | 反射方法 | 庄园编辑的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὩὯὤὠὥὮὯὯὪὫὤ` | `AvatarLifeHousingEditUI` | 反射方法 | 住房编辑的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὤὣὥὯὩὤὩὢὧὭὦ` | `AvatarLifeHousingEditUI` | 反射方法 | 住房编辑的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὨὢὭὬὠὭὭὪὨὮὦ` | `AvatarLifeHousingEditUI` | 反射方法 | 住房编辑的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `Update` | `AvatarZoomMode` | 反射方法 | 角色缩放的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὠὨὧὡὢὯὢὬὤὠὦ` | `CafeteriaManager` | 反射方法 | 餐厅视角的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὮὢὫὯὠὦὮὡὩὠὨ` | `CafeteriaManager` | 反射方法 | 餐厅视角的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὩὫὮὢὡὤὫὮὦὦὯ` | `MyRoomRenderCamera` | 反射方法 | 个人房间镜头的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `Update` | `IBDragManager` | 反射方法 | 物件拖动与旋转的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὩὢὡὦὫὠὧὩὫὫὡ` | `IBDragManager` | 反射方法 | 物件拖动与旋转的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὠὯὧὦὥὭὩὭὧὩὣ` | `IBDragManager` | 反射方法 | 物件拖动与旋转的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὣὡὦὬὯὪὮὫὥὧὤ` | `IBDragManager` | 反射方法 | 物件拖动与旋转的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὨὠὡὧὩὣὫὢὫὢὨ` | `IBDeckAreaInputHandler` | 反射方法 | 牌组拖动的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὨὠὡὧὩὣὫὢὫὢὨ` | `IBStorageAreaInputHandler` | 反射方法 | 仓库拖动的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὠὨὧὡὢὯὢὬὤὠὦ` | `MiniGameDefenseManager` | 反射方法 | 防守小游戏镜头的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὭὤὫὢὣὩὡὦὡὡὠ` | `DropZoneTouchRouter` | 反射方法 | 拖放区域的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὬὭὪὯὯὭὡὪὯὪὢ` | `OverheadManageUI` | 反射方法 | 俯视管理界面的鼠标轮询，替换按键或滚轮读取 | `BindPointerReaders` |
| `ὪὪὥὧὭὪὧὫὮὪὪ` | `BattleUIBase` | 属性 | 定位调序按钮的 `BattleUIHide` | `ResolveTactics` |
| `ὧὪὩὩὤὮὧὣὤὧὩ` | `BattleUI_FieldBattle` | 反射字段 | 野外战斗的出手顺序面板，按角色定位条目 | `ResolveTactics` |
| `ὧὪὩὩὤὮὧὣὤὧὩ` | `BattleUI_TarosTactics` | 反射字段 | 出手顺序面板，按角色定位条目 | `ResolveTactics` |
| `ὠὮὦὧὯὤὢὯὠὪὮ` | `BattleUIButton` | 属性 | 按钮在当前层级中可见 | `ResolveTactics` |
| `ὧὥὯὣὫὣὩὫὦὮὠ` | `BattleUIButton` | 属性 | 按钮为开启或可交互状态，调序开关只校验可见性与命中 | `ResolveTactics` |
| `ὦὦὮὢὬὦὤὫὦὩὤ` | `BattleUICharInfoItem` | 属性 | 调序条目绑定的战斗角色 | `ResolveTactics` |
| `ὦὦὮὢὬὦὤὫὦὩὤ` | 全局 | 类 | 我方出手队列中的战斗角色对象 | `ReadFormation` |
| `ὨὮὠὢὧὣὯὫὨὢὭ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 角色 ID，零值条目不参与编排 | `ReadFormation` |
| `ὧὯὣὨὭὢὮὯὡὦὩ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 当前游戏格号，转换为攻略格号 | `ReadFormation` |
| `ὣὧὨὩὨὨὩὯὭὪὣ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 是否为召唤物 | `ReadFormation`、`BattleSnapshot.Character` |
| `ὧὭὩὪὦὯὯὣὡὠὭ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 方法 | 判断角色是否死亡，排除死亡单位 | `ReadFormation` |
| `ὪὮὪὤὨὢὪὡὢὮὭ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 战斗角色的完整行动列表。启用唯一服装兼容时筛选 `BCA_SKILL`，按服装号去重 | `ReadFormation` |
| `ὥὡὨὡὪὠὨὨὬὠὩ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 是否已预约击退，优先于技能服装号判断 | `ReadFormation`、`BattleSnapshot.Reservation` |
| `ὯὪὦὢὨὦὯὠὪὧὮ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 预约技能的服装号，非击退且为零时表示普攻 | `ReadFormation`、`BattleSnapshot.Reservation` |
| `ὬὯὩὪὩὨὥὫὫὤὫ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 方法 | 按预约服装号读取爆发等级 | `ReadFormation` |
| `ὦὭὨὮὢὨὨὨὨὠὫ` | `ὡὡὠὠὤὡὧὭὧὨὮ` | 方法 | 按角色号查名称文本号，采样时查召唤物的默认服装与属性 | `GameReader.CharacterName`、`BattleSnapshot.RulesFor` |
| `ὢὠὥὠὫὩὨὬὤὬὥ` | 全局 | 类 | 服装表查询 | `CostumeName` |
| `ὫὣὪὧὪὦὠὡὨὨὨ` | `ὢὠὥὠὫὩὨὬὤὬὥ` | 方法 | 按服装号查 `CostumeNameTextId` | `CostumeName` |
| `ὢὣὣὠὥὪὨὯὪὡὢ` | `BattleUIComponent_CharActionSelectItem` | 属性 | 动作卡绑定数据 | `ResolveTactics` |
| `ὢὦὩὧὪὤὯὮὫὩὦ` | 动作卡数据结构体 | 字段 | 动作类别，区分普攻、击退和技能 | `ReadFormation`、`ResolveTactics` |
| `ὭὮὠὯὬὩὣὡὡὤὤ` | 动作卡数据结构体 | 字段 | 技能卡的服装号，用于定位技能和爆发按钮 | `ReadFormation`、`ResolveTactics` |
| `ὡὥὦὮὬὧὬὬὣὥὮ` | 全局 | 枚举 | 匹配 `BCA_ATTACK`、`BCA_KNOCKBACK`、`BCA_SKILL` | `ResolveTactics` |
| `ὮὢὬὢὡὠὯὠὬὥὧ` | `GameCameraManager` | 静态属性 | 当前相机管理器实例 | `GridCamera` |
| `ὡὠὧὪὨὡὪὬὨὫὡ` | `GameCameraManager` | 属性 | 主相机，用于战场格投影与射线校验 | `GridCamera` |
| `ὯὫὨὡὥὨὡὪὦὢὫ` | `BattleUISequenceChange` | 反射方法 | 调序拖动时读取鼠标位置的入口 | `UnityInput.PrepareTactics` |

## 战斗采样

[战斗求解](usage.md#战斗求解)通过 `BattleSnapshot` 读取准备界面与战斗常量。[开发采样包](development.md#战斗采样)另用 `BattleProbe` 观察结算。队伍枚举、SP、角色号、格号、预约动作与爆发读取见[战术教材](#战术教材)。`TT_RED` 查询敌方，`TT_BLUE` 查询我方。逻辑盘面从处理器读取，表现盘面从战斗管理器读取。

| 名称 | 声明类型或定位入口 | 种类 | 含义 | 读取方法 |
| --- | --- | --- | --- | --- |
| `ὦὤὭὥὡὬὢὤὨὣὥ` | `全局` | 类 | 战斗格子效果集合 | `BattleSnapshot.DeathCells` |
| `ὦὤὭὥὡὬὢὤὨὣὥ` | `ὠὧὨὡὠὡὢὮὦὧὫ` | 属性 | 当前战斗的格子效果 | `BattleSnapshot.DeathCells` |
| `ὯὥὫὠὡὭὫὧὡὣὯ` | `ὦὤὭὥὡὬὢὤὨὣὥ` | 方法 | 按队伍和格号读取永久标志及最长剩余回合 | `BattleSnapshot.DeathCells` |
| `ὯὦὤὫὡὧὠὬὠὫὠ` | `全局` | 枚举 | 有效属性种类，逐项读取双方战斗面板 | `BattleSnapshot.Character` |
| `ὫὥὤὩὯὪὮὦὫὯὮ` | `全局` | 类 | 活动护盾效果 EnergyGuard，按实例类型读取护盾状态 | `BattleSnapshot.Character` |
| `ὬὠὯὩὩὭὡὫὯὫὩ` | `ὫὥὤὩὯὪὮὦὫὯὮ` | 属性 | 逐击吸收后的剩余护盾量 | `BattleSnapshot.Character` |
| `ὭὮὦὢὡὪὥὫὫὥὢ` | `ὫὥὤὩὯὪὮὦὫὯὮ` | 属性 | 恢复护盾时使用的护盾上限 | `BattleSnapshot.Character` |
| `ὭὡὬὠὤὠὫὬὮὮὪ` | `全局` | 类 | 活动闪避效果 Dodge，按实例类型读取闪避状态 | `BattleSnapshot.Character` |
| `ὤὮὣὢὯὮὣὥὮὨὫ` | `ὭὡὬὠὤὠὫὬὮὮὪ` | 方法 | 调用无参方法读取成功闪避次数，用于计算衰减后的概率 | `BattleSnapshot.Character` |
| `ὡὩὦὦὨὠὬὤὮὥὧ` | `BDNetwork.NetworkManager` | 枚举 | `GetGameDataMode(true)` 返回的游戏数据模式，章节批量读取使用 `ServerGameData` 的本地数据目录 | `GameReader.ExportAllBattleTables` |
| `ὫὠὭὩὡὬὥὧὫὭὮ` | `RawDataManager` | 结构体 | `GetDBName` 返回的数据库选项，按指定章节号加载本地库 | `GameReader.ReadPack` |
| `ὭὩὭὨὧὪὧὨὮὫὥ` | `RawDataManager.ὫὠὭὩὡὬὥὧὫὭὮ` | 字段 | 数据库名，核对当前章节和查询连接 | `GameReader.ExportAllBattleTables`、`GameReader.ReadPack` |
| `ὨὬὬὤὧὫὩὤὯὦὢ` | 全局 | 静态类 | 客户端数据库文件名查询入口 | `GameReader.ReadPack` |
| `ὢὪὠὪὬὦὨὯὨὤὮ` | `ὨὬὬὤὧὫὩὤὯὦὢ` | 静态方法 | 按库名取得本地文件名，检查章节文件是否存在 | `GameReader.ReadPack` |
| `ὥὤὦὢὯὣὫὩὠὮὯ` | 全局 | 类 | `RawDataManager.GetSQLite` 取得的数据库连接 | `GameReader.ReadPack` |
| `ὡὨὩὧὣὠὥὠὯὫὭ` | `ὥὤὦὢὯὣὫὩὠὮὯ` | 属性 | 连接状态，已打开的连接只复用 | `GameReader.ReadPack` |
| `ὠὧὨὡὠὡὢὮὦὧὫ` | `全局` | 类 | 战斗逻辑处理器，定位单次行动和单方回合 | `BattleProbe.Start` |
| `ὠὧὨὡὠὡὢὮὦὧὫ` | `BattlePlayManager` | 属性 | 当前战斗逻辑处理器实例，核对回调归属 | `BattleProbe.Calculated` |
| `ὣὬὡὥὬὭὤὫὡὨὢ` | `ὠὧὨὡὠὡὢὮὦὧὫ` | 方法 | 同步计算一个单方回合，返回后复制事件与逻辑盘面 | `BattleProbe.Start` |
| `ὧὢὫὨὡὨὤὦὨὬὧ` | `ὠὧὨὡὠὡὢὮὦὧὫ` | 反射方法 | 首次进入时记录输入，返回后记录每次行动的结果 | `BattleProbe.Start` |
| `ὭὤὤὣὫὪὪὥὯὩὤ` | `ὠὧὨὡὠὡὢὮὦὧὫ` | 属性 | 战斗模式 | `BattleProbe.Ready` |
| `ὨὦὥὮὣὤὨὢὪὧὯ` | `ὠὧὨὡὠὡὢὮὦὧὫ` | 属性 | 读取当前战斗的编队表 `Proto.Design.pack1.BattleDeckTable`，取编队号及 `DeathTimeStartTurnPvE`，-1 表示关闭。`DamageRate` 和 `HealthRate` 分别提供敌方召唤物攻魔和生命倍率 | `BattleSnapshot.DeathTime`、`BattleSnapshot`、`BattleProbe.Ready` |
| `ὥὤὪὪὭὪὭὮὯὢὣ` | `ὭὩὫὨὤὤὣὣὠὠὩ` | 静态属性 | 战斗常量 `DeathTimeBuffId`，按该编号查效果表，校验类型、持续和计数方式并读取攻防及承伤倍率 | `BattleSnapshot.DeathTime` |
| `ὩὪὠὭὨὧὢὤὯὬὫ` | `ὠὧὨὡὠὡὢὮὦὧὫ` | 方法 | 当前模式的 SP 上限 | `BattleProbe.Ready` |
| `ὥὡὨὬὯὨὡὯὨὧὦ` | `全局` | 静态类 | 战场尺寸入口 | `BattleProbe.Ready` |
| `ὧὪὫὫὠὦὢὫὣὣὭ` | `ὥὡὨὬὯὨὡὯὨὧὦ` | 静态方法 | 单方盘面列数 | `BattleProbe.Ready` |
| `ὦὠὣὩὢὢὤὡὭὤὥ` | `ὥὡὨὬὯὨὡὯὨὧὦ` | 静态方法 | 单方总格数 | `BattleProbe.Ready` |
| `ὭὢὫὨὬὩὨὪὭὢὬ` | `ὭὩὫὨὤὤὣὣὠὠὩ` | 静态属性 | 野外普通战斗和战术教材的 SP 上限 | `BattleSnapshot.Read` |
| `ὭὩὫὨὤὤὣὣὠὠὩ` | `全局` | 静态类 | 战斗常量入口 | `BattleProbe.Ready`、`BattleSnapshot.Read` |
| `ὨὯὨὪὣὮὥὫὥὯὧ` | `ὭὩὫὨὤὤὣὣὠὠὩ` | 静态属性 | 最低伤害 | `BattleProbe.Ready`、`BattleSnapshot.Read` |
| `ὣὮὥὧὦὬὡὪὭὩὯ` | `ὭὩὫὨὤὤὣὣὠὠὩ` | 静态属性 | 每层连锁的增伤系数 | `BattleProbe.Ready`、`BattleSnapshot.Read` |
| `ὥὩὥὢὢὬὧὢὪὠὬ` | `ὭὩὫὨὤὤὣὣὠὠὩ` | 静态属性 | 生命值参与倍率计算的上限 | `BattleProbe.Ready`、`BattleSnapshot.Read` |
| `ὩὬὮὧὨὪὤὦὫὯὫ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 当前服装的普通行动配置 | `BattleSnapshot.RulesFor` |
| `ὡὡὡὨὣὤὧὢὮὥὣ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 角色所属队伍，仅对我方读取爆发配置 | `BattleSnapshot.RulesFor` |
| `ὧὣὥὯὯὭὧὭὣὡὧ` | `ὢὠὥὠὫὩὨὬὤὬὥ` | 静态方法 | 按当前服装号读取各级爆发表，按等级提取 SP 消耗、段数与效果修正 | `BattleSnapshot.RulesFor` |
| `ὦὧὢὫὮὢὪὤὫὡὪ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 敌方角色预约技能时依次尝试的服装号列表 | `BattleSnapshot.RulesFor` |
| `ὭὦὫὬὭὤὤὥὣὫὤ` | `ὢὠὥὠὫὩὨὬὤὬὥ` | 静态方法 | 按服装号取得敌方或召唤物的服装配置 | `BattleSnapshot.RulesFor` |
| `ὣὩὣὥὢὧὡὨὫὣὯ` | `ὮὡὦὯὨὪὮὥὯὪὪ` | 字段 | 服装对应的技能组号 | `BattleSnapshot.RulesFor` |
| `ὩὣὪὡὫὠὢὮὥὦὤ` | `ὢὠὥὠὫὩὨὬὤὬὥ` | 静态只读字段 | 敌方预约技能查询使用的基础等级 | `BattleSnapshot.RulesFor` |
| `ὬὢὪὫὥὢὩὬὩὯὦ` | `ὭὬὥὥὩὫὭὩὫὡὠ` | 静态方法 | 按技能组号和等级查 SkillTable，提取 SP 消耗、冷却和技能使用率 `SkillUseRate` | `BattleSnapshot.RulesFor` |
| `ὠὫὬὫὤὠὭὪὣὤὡ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 角色表，读取属性克制类型 `Element`、可破坏物标记 `Type == 3` 和敌方召唤物标记 `Type == 5` | `BattleSnapshot.RulesFor`、`BattleSnapshot.IsDestructible`、`BattleSnapshot.Character` |
| `ὦὭὢὯὮὧὨὯὮὢὬ` | `ὮὡὦὯὨὪὮὥὯὪὪ` | 字段 | 普通行动的选敌方式 | `BattleSnapshot.RulesFor` |
| `ὮὣὣὮὣὧὦὦὬὭὤ` | `ὮὡὦὯὨὪὮὥὯὪὪ` | 字段 | 普通行动恢复的 SP | `BattleSnapshot.RulesFor` |
| `ὫὡὨὯὨὨὨὭὯὣὯ` | `ὮὡὦὯὨὪὮὥὯὪὪ` | 字段 | 物理或魔法攻击类型 | `BattleSnapshot.RulesFor` |
| `ὧὥὭὦὨὬὣὮὥὥὢ` | `ὮὡὦὯὨὪὮὥὯὪὪ` | 字段 | 普通攻击范围计数 | `BattleSnapshot.RulesFor` |
| `ὭὠὭὧὫὮὭὨὪὬὥ` | `ὮὡὦὯὨὪὮὥὯὪὪ` | 字段 | 普通攻击范围类型，配合范围计数还原普攻击中格 | `BattleSnapshot.RulesFor` |
| `ὦὩὪὥὬὡὨὫὮὦὣ` | `ὮὡὦὯὨὪὮὥὯὪὪ` | 字段 | 击退效果表号 | `BattleSnapshot.RulesFor` |
| `ὭὬὥὥὩὫὭὩὫὡὠ` | `全局` | 静态类 | 技能效果与条件表入口 | `BattleSnapshot.RulesFor` |
| `ὭὫὭὤὣὤὤὢὦὩὢ` | `ὭὬὥὥὩὫὭὩὫὡὠ` | 静态方法 | 按效果号读取 BuffTable，包含受击和连锁触发的外部附加效果 | `BattleSnapshot.RulesFor`、`BattleSnapshot.DeathTime`、`BattleSnapshot.External` |
| `ὮὤὭὫὯὯὬὡὦὩὫ` | `ὮὡὦὯὨὪὮὥὯὪὪ` | 字段 | 服装固有免疫组号，来自 CostumeTable.BuffImmuneGroupID，按当前服装、备用服装及召唤物服装分别读取 | `BattleSnapshot.RulesFor` |
| `ὠὩὦὭὢὢὤὥὮὯὩ` | `ὭὬὥὥὩὫὭὩὫὡὠ` | 静态方法 | 按服装固有免疫组号或 Immune 效果的 BuffValue 读取 BuffImmuneGroupTable，取得免疫的效果类型、子类和状态组 | `BattleSnapshot.Immunity` |
| `ὧὮὤὬὪὤὫὥὭὠὫ` | `ὭὬὥὥὩὫὭὩὫὡὠ` | 静态方法 | 按条件号读取 BuffConditionTable | `BattleSnapshot.RulesFor` |
| `ὫὣὬὤὭὫὣὫὥὥὡ` | `ὭὩὫὨὤὤὣὣὠὠὩ` | 静态属性 | 有效物防和魔防上限 | `BattleProbe.Ready`、`BattleSnapshot.Read` |
| `ὧὥὫὧὡὥὣὨὥὯὢ` | `ὭὩὫὨὤὤὣὣὠὠὩ` | 静态属性 | 同一角色的技能 SP 消耗修正总量下限 | `BattleProbe.Ready`、`BattleSnapshot.Read` |
| `ὬὢὥὬὭὧὨὪὬὭὮ` | `ὭὩὫὨὤὤὣὣὠὠὩ` | 静态属性 | 同一角色的技能 SP 消耗修正总量上限 | `BattleProbe.Ready`、`BattleSnapshot.Read` |
| `ὭὡὯὢὭὯὠὫὬὪὢ` | `全局` | 静态类 | 场地效果表入口 | `BattleSnapshot.RulesFor` |
| `ὢὩὨὮὭὤὩὩὬὨὤ` | `ὭὡὯὢὭὯὠὫὬὪὢ` | 静态方法 | 按场地号读取作用队伍和效果号，关联 BuffTable | `BattleSnapshot.RulesFor` |
| `ὤὤὨὤὩὣὪὬὭὣὡ` | `ὠὧὨὡὠὡὢὮὦὧὫ` | 属性 | 当前行动上下文 | `BattleProbe.ActionDone` |
| `ὦὮὩὢὧὮὤὣὨὦὣ` | `ὤὤὨὤὩὣὪὬὭὣὡ` | 属性 | 本次行动角色 | `BattleProbe.ActionDone` |
| `ὬὢὤὪὣὪὦὠὨὯὮ` | `ὤὤὨὤὩὣὪὬὭὣὡ` | 属性 | 本次行动上下文的目标列表 | `BattleProbe.ActionDone` |
| `ὠὮὭὠὦὤὬὬὮὨὯ` | `ὠὧὨὡὠὡὢὮὦὧὫ` | 属性 | 逻辑回合信息 | `BattleProbe.ActionDone` |
| `ὯὫὠὥὩὢὭὬὢὭὥ` | `ὠὮὭὠὦὤὬὬὮὨὯ` | 属性 | 当前行动序号 | `BattleProbe.ActionDone` |
| `ὠὬὤὫὡὧὦὪὢὡὭ` | `ὠὮὭὠὦὤὬὬὮὨὯ` | 属性 | 逻辑层胜负结果 | `BattleSnapshot.Board` |
| `ὭὧὠὮὢὩὡὮὠὫὣ` | `ὠὧὨὡὠὡὢὮὦὧὫ` | 方法 | 按队伍查询逻辑侧队伍数据及 SP | `BattleSnapshot.Board` |
| `ὭὩὫὦὧὪὭὠὨὩὤ` | `ὠὧὨὡὠὡὢὮὦὧὫ` | 方法 | 按队伍读取逻辑侧出手队列 | `BattleSnapshot.Board` |
| `ὬὯὡὫὨὡὠὧὠὮὭ` | `ὠὧὨὡὠὡὢὮὦὧὫ` | 方法 | 按队伍读取逻辑侧格子列表 | `BattleSnapshot.Board` |
| `ὡὩὡὮὭὢὯὧὣὮὬ` | `ὠὧὨὡὠὡὢὮὦὧὫ` | 字段 | V2 行动事件字典，只枚举已写入条目 | `BattleProbe.Events` |
| `ὭὡὯὦὩὫὡὩὤὥὡ` | `ὠὮὢὫὨὡὭὮὥὨὦ` | 字段 | 行动序号 | `BattleProbe.Events` |
| `ὪὣὪὨὫὥὥὦὥὮὪ` | `ὠὮὢὫὨὡὭὮὥὨὦ` | 字段 | 事件种类 | `BattleProbe.Events` |
| `ὠὯὤὮὨὬὮὢὦὠὧ` | `ὠὮὢὫὨὡὭὮὥὨὦ` | 字段 | 行动者战斗唯一号 | `BattleProbe.Events` |
| `ὠὢὪὬὠὦὡὣὯὯὤ` | `ὠὮὢὫὨὡὭὮὥὨὦ` | 字段 | 目标战斗唯一号 | `BattleProbe.Events` |
| `ὧὣὧὭὪὩὤὥὪὠὡ` | `ὠὮὢὫὨὡὭὮὥὨὦ` | 字段 | 行动者格号 | `BattleProbe.Events` |
| `ὯὦὢὨὣὣὤὡὧὥὩ` | `ὠὮὢὫὨὡὭὮὥὨὦ` | 字段 | 目标格号 | `BattleProbe.Events` |
| `ὥὫὩὦὢὭὧὢὡὧὭ` | `ὠὮὢὫὨὡὭὮὥὨὦ` | 字段 | 关联攻击者战斗唯一号 | `BattleProbe.Events` |
| `ὥὫὡὩὪὦὤὤὨὦὮ` | `ὠὮὢὫὨὡὭὮὥὨὦ` | 字段 | 关联效果 ID | `BattleProbe.Events` |
| `ὣὤὠὠὩὨὦὤὠὣὢ` | `ὠὮὢὫὨὡὭὮὥὨὦ` | 字段 | 重复攻击序号 | `BattleProbe.Events` |
| `ὡὬὠὮὠὤὬὣὮὢὤ` | `ὦὭὪὩὬὢὤὭὢὫὧ` | 字段 | 事件数值，伤害事件为伤害量 | `BattleProbe.Events` |
| `ὣὣὢὪὧὠὬὠὨὣὥ` | `ὦὭὪὩὬὢὤὭὢὫὧ` | 字段 | 暴击标记 | `BattleProbe.Events` |
| `ὥὥὠὤὨὨὩὢὭὫὪ` | `ὦὭὪὩὬὢὤὭὢὫὧ` | 字段 | 治疗事件首个数值 | `BattleProbe.Events` |
| `ὧὧὢὠὭὥὪὣὪὥὤ` | `ὦὭὪὩὬὢὤὭὢὫὧ` | 字段 | 治疗事件第二个数值 | `BattleProbe.Events` |
| `ὧὮὣὪὭὡὦὢὭὮὫ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 方法 | 角色受伤处理，在入口与返回时分别读取 HP | `BattleProbe.Start` |
| `ὣὧὢὮὡὨὦὮὬὥὥ` | `全局` | 结构体 | 角色受伤方法的攻击数据参数 | `BattleProbe.AfterDamage` |
| `ὪὠὯὯὣὧὡὭὢὫὢ` | `ὣὧὢὮὡὨὦὮὬὥὥ` | 字段 | 攻击来源角色 | `BattleProbe.AfterDamage` |
| `ὭὡὨὨὠὤὯὪὮὦὯ` | `ὣὧὢὮὡὨὦὮὬὥὥ` | 字段 | 传入的伤害量 | `BattleProbe.AfterDamage` |
| `ὠὥὦὫὭὯὢὤὨὯὨ` | `ὣὧὢὮὡὨὦὮὬὥὥ` | 字段 | 本次攻击暴击标记 | `BattleProbe.AfterDamage` |
| `ὪὦὮὢὢὯὡὭὤὪὭ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 战斗内唯一号，关联队列、事件和状态，核对同号召唤物的血量与行动 | `BattleSnapshot.Character`、`GameReader.ReadFormation`、`GameReader.TacticsKey` |
| `ὭὮὪὦὩὥὯὡὯὫὭ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 方法 | 当前 HP | `BattleSnapshot.Character` |
| `ὨὣὬὡὥὥὮὮὣὣὨ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 方法 | 当前最大 HP | `BattleSnapshot.Character` |
| `ὧὤὡὦὬὫὨὣὮὫὧ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 角色当前连锁计数 | `BattleSnapshot.Character` |
| `ὩὯὬὨὧὩὠὭὨὭὬ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 当前服装 ID | `BattleSnapshot.Character` |
| `ὩὥὮὫὩὯὩὮὩὫὦ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 当前服装强化等级 | `BattleSnapshot.Character` |
| `ὤὨὥὥὢὨὬὣὪὬὨ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 当前服装的技能表行，读取基础范围、目标、连击、消耗与冷却 | `BattleSnapshot.Character` |
| `ὩὣὭὭὭὨὦὬὧὤὮ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 方法 | 按属性枚举读取有效面板 | `BattleSnapshot.Character` |
| `ὧὥὠὤὣὯὢὢὠὢὪ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 求解输入中的基础面板，保留攻击与魔法力的小数，供效果生效和到期重算 | `BattleSnapshot.Character` |
| `ὠὦὮὠὧὨὣὢὩὢὢ` | `ὧὥὠὤὣὯὢὢὠὢὪ` | 类型 | 战斗角色基础属性 | `BattleSnapshot.Character` |
| `ὡὭὯὫὢὫὮὬὦὮὤ` | `ὠὦὮὠὧὨὣὢὩὢὢ` | 属性 | 基础物理攻击 | `BattleSnapshot.Character` |
| `ὪὦὫὭὬὧὣὢὨὡὮ` | `ὠὦὮὠὧὨὣὢὩὢὢ` | 属性 | 基础魔法攻击 | `BattleSnapshot.Character` |
| `ὪὬὩὠὬὩὢὠὬὭὨ` | `ὠὦὮὠὧὨὣὢὩὢὢ` | 属性 | 基础物理防御 | `BattleSnapshot.Character` |
| `ὭὠὭὨὮὨὬὭὪὦὢ` | `ὠὦὮὠὧὨὣὢὩὢὢ` | 属性 | 基础魔法防御 | `BattleSnapshot.Character` |
| `ὯὮὣὧὪὦὥὭὡὢὮ` | `ὠὦὮὠὧὨὣὢὩὢὢ` | 属性 | 基础暴击率 | `BattleSnapshot.Character` |
| `ὣὠὧὡὥὣὪὨὮὪὡ` | `ὠὦὮὠὧὨὣὢὩὢὢ` | 属性 | 基础暴击伤害 | `BattleSnapshot.Character` |
| `ὯὮὫὣὢὡὮὯὬὥὥ` | `ὠὦὮὠὧὨὣὢὩὢὢ` | 属性 | 基础属性伤害 | `BattleSnapshot.Character` |
| `ὬὩὢὠὮὩὤὯὦὢὯ` | `ὠὦὮὠὧὨὣὢὩὢὢ` | 属性 | 基础属性抗性 | `BattleSnapshot.Character` |
| `ὯὨὭὩὬὧὬὮὬὭὯ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 字段 | 当前技能效果 ID 列表 | `BattleSnapshot.Character` |
| `ὩὢὩὮὢὪὥὥὠὩὭ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 施法者的技能效果列表，含服装潜能，未叠加爆发 | `BattleSnapshot.EffectValues` |
| `ὢὯὯὦὯὧὪὨὢὭὮ` | `ὩὪὭὡὤὡὡὡὧὣὬ` | 属性 | 效果 ID，按列表顺序取首个匹配项 | `BattleSnapshot.EffectValues` |
| `ὥὦὬὤὪὯὬὨὡὭὩ` | `ὩὪὭὡὤὡὡὡὧὣὬ` | 属性 | 潜能生效后的主值 BuffValue | `BattleSnapshot.EffectValues` |
| `ὫὣὭὮὨὭὦὡὬὥὡ` | `ὩὪὭὡὤὡὡὡὧὣὬ` | 属性 | 潜能生效后的副值 MagicValue | `BattleSnapshot.EffectValues` |
| `ὬὤὦὭὢὬὠὠὨὦὥ` | `ὩὪὭὡὤὡὡὡὧὣὬ` | 属性 | 潜能生效后的持续计数上限 | `BattleSnapshot.EffectValues` |
| `ὥὤὨὤὧὮὯὩὦὠὣ` | `ὩὪὭὡὤὡὡὡὧὣὬ` | 属性 | 每次施加的层数 | `BattleSnapshot.EffectValues` |
| `ὨὮὨὫὯὣὡὨὣὥὫ` | `ὩὪὭὡὤὡὡὡὧὣὬ` | 属性 | 叠加层数上限 | `BattleSnapshot.EffectValues` |
| `ὧὪὠὩὥὭὧὩὡὨὠ` | `ὩὪὭὡὤὡὡὡὧὣὬ` | 属性 | 每回合衰减的层数 | `BattleSnapshot.EffectValues` |
| `ὤὪὭὮὦὩὧὢὥὮὣ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 服装号对应的已记录最大冷却缩减 | `BattleSnapshot.Character` |
| `ὥὬὨὩὠὮὩὧὯὯὪ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 按服装号记录的技能使用回合 | `BattleSnapshot.Character` |
| `ὤὯὡὭὤὠὣὪὮὡὮ` | `ὦὦὮὢὬὦὤὫὦὩὤ` | 属性 | 常规效果实例列表 | `BattleSnapshot.Character` |
| `ὧὡὡὠὬὮὥὡὨὧὮ` | `ὮὭὫὦὣὩὮὮὬὥὯ` | 属性 | 效果表行，读取 ID 与类别 | `BattleSnapshot.Character` |
| `ὯὮὨὤὫὫὯὯὯὠὩ` | `ὮὭὫὦὣὩὮὮὬὥὯ` | 属性 | 效果创建角色，按对象引用定位场上角色或单独记录已退场的召唤物 | `BattleSnapshot.Character`、`BattleSnapshot.Board` |
| `ὬὤὦὭὢὬὠὠὨὦὥ` | `ὮὭὫὦὣὩὮὮὬὥὯ` | 属性 | 效果持续计数上限 | `BattleSnapshot.Character` |
| `ὯὣὩὮὫὦὩὯὣὠὮ` | `ὮὭὫὦὣὩὮὮὬὥὯ` | 属性 | 已累计的效果计数 | `BattleSnapshot.Character` |
| `ὡὮὨὫὥὥὠὫὧὣὯ` | `ὮὭὫὦὣὩὮὮὬὥὯ` | 方法 | 未截断的叠加层数 | `BattleSnapshot.Character` |
| `ὪὨὩὠὤὧὡὯὣὨὣ` | `ὮὭὫὦὣὩὮὮὬὥὯ` | 方法 | 倍率是否随层数叠加 | `BattleSnapshot.Character` |
| `ὢὠὩὧὥὥὡὯὫὠὭ` | `ὮὭὫὦὣὩὮὮὬὥὯ` | 方法 | 按上下限截断后的有效层数 | `BattleSnapshot.Character` |
| `ὩὯὬὨὧὩὠὭὨὭὬ` | `ὮὭὫὦὣὩὮὮὬὥὯ` | 属性 | 效果创建时记录的原始服装 ID | `BattleSnapshot.Character` |
| `ὫὮὢὡὨὣὧὢὨὢὤ` | `ὮὭὫὦὣὩὮὮὬὥὯ` | 属性 | 效果创建时的爆发档位 | `BattleSnapshot.Character` |
| `ὩὫὣὩὧὠὣὮὤὨὤ` | `ὮὭὫὦὣὩὮὮὬὥὯ` | 属性 | 施放时命中的目标数，用于按人数强化属性 | `BattleSnapshot.Character` |
| `ὥὦὬὤὪὯὬὨὡὭὩ` | `ὮὭὫὦὣὩὮὮὬὥὯ` | 属性 | 单层效果倍率 | `BattleSnapshot.Character` |
| `ὢὢὥὮὤὩὩὤὬὯὡ` | `ὮὭὫὦὣὩὮὮὬὥὯ` | 属性 | 已计入有效层数的效果倍率 | `BattleSnapshot.Character` |

## 装备制造与收藏

[GameReader.Equipment.cs](../src/Bd2Vacuum/Game/GameReader.Equipment.cs) · [控件可用性检查](../src/Bd2Vacuum/Game/GameReader.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 插件方法 |
|---|---|---|---|---|
| `ὯὮὥὡὩὯὦὯὭὡὤ` | 全局 | 类 | 装备制造列表的配方数据类型。用它筛出绑定配方的槽位，并读取详情选中的配方 | `RecipeSlots` |
| `ὩὠὬὬὭὣὪὣὭὦὪ` | `CraftLoopScrollItem` | 属性 | 制造槽位当前绑定的数据。先判断为装备配方类型，再读取配方 ID | `RecipeSlots` |
| `ὢὯὫὬὡὤὤὦὢὬὥ` | `ὯὮὥὡὩὯὦὯὭὡὤ` | 字段 `int` | 配方表 ID。用于匹配列表、详情和 `craft.recipe:` 控件，不能用产物装备 ID 替代 | `ResolveCraft` |
| `ὨὫὥὭὪὢὢὡὡὪὮ` | `EquipmentMakingUI` | 反射字段 `bool` | 详情页制造处理中。为真时计入 `Busy` 并禁止点击制造 | `ReadEquipmentCrafting` |
| `ὠὫὮὮὦὨὩὮὯὪὪ` | `CraftSelectUI` | 反射字段 `CharDBInfo` | 制造列表页选中的角色，沿 `EquipmentMakingSelectUI` 的基类读取 | `ReadEquipmentCrafting` |
| `ὠὫὮὮὦὨὩὮὯὪὪ` | `EquipmentMakingUI` | 反射字段 `CharDBInfo` | 制造详情页当前角色。详情可见时优先使用，读取角色 ID 和天赋等级 | `ReadEquipmentCrafting` |
| `ὤὤὭὮὢὧὪὥὯὬὯ` | `EquipmentMakingUI` | 反射字段 | 详情页选中的配方对象，用于取得 `SelectedRecipeId` | `ReadEquipmentCrafting` |
| `ὦὤὯὣὩὫὭὯὨὩὧ` | 全局 | 类 | 制造流程状态的访问入口 | `ReadEquipmentCrafting` |
| `ὪὦὠὯὪὬὩὮὫὡὨ` | `ὦὤὯὣὩὫὭὯὨὩὧ` | 静态属性 | 共享制造状态对象 | `ReadEquipmentCrafting` |
| `ὭὮὬὪὮὥὧὫὡὧὨ` | 共享制造状态 | 字段 `bool` | 制造请求处理标志。为真或制造详情页忙碌时，插件报告 `Busy` | `ReadEquipmentCrafting` |
| `ὡὦὥὮὣὦὦὢὥὠὣ` | 全局 | 类 | 玩家数据访问入口，地图代码使用别名 `PlayerData` | `AccountDataReady` |
| `ὮὨὤὩὫὩὨὤὡὥὮ` | `ὡὦὥὮὣὦὦὢὥὠὣ` | 静态属性 `UserDBInfo` | 当前账号的 `UserDBInfo`。判定数据就绪，并读取天赋药、装备容量、金币和鱼篓容量 `FishingFishInvenSlot` | `AccountDataReady`、`ReadFishing` |
| `ὤὪὬὫὤὤὤὧὢὣὭ` | 全局 | 枚举 | 数据表所属库，包括 `DB_COMMON`、`DB_PACK` 和 `DB_FILED_OBJECT_SCENE` | `ReadEquipmentCollection` |
| `ὩὧὮὭὫὧὤὮὯὠὯ` | 全局 | 类 | 游戏管理器访问入口 | `ReadEquipmentCollection` |
| `ὦὭὧὩὡὩὩὮὣὫὭ` | `ὩὧὮὭὫὧὤὮὯὠὯ` | 静态属性 `CensorshipManager` | 可见性管理器。调用 `IsCensorship` 排除暂不可见的收藏条目 | `ReadEquipmentCollection` |
| `ὧὩὯὫὢὡὡὤὭὢὦ` | 全局 | 类 | 本地化文本查询 | `ReadEquipmentCollection` |
| `ὤὩὬὫὠὥὪὮὯὡὦ` | `ὧὩὯὫὢὡὡὤὭὢὦ` | 方法 | 用名称文本 ID 解析装备、材料、章节、地图、角色及服装的名称 | `ReadEquipmentCollection`、`TacticsText` |
| `ὠὩὠὨὬὨὧὡὯὥὨ` | 全局 | 类 | 珍藏集记录查询 | `ReadEquipmentCollection` |
| `ὮὬὮὯὤὢὫὫὭὫὢ` | `ὠὩὠὨὬὨὧὡὯὥὨ` | 方法 | 按珍藏集分类和条目 ID 判断是否已有收藏记录 | `ReadEquipmentCollection` |
| `ὠὬὪὡὫὧὮὮὫὡὨ` | 全局 | 枚举 | 珍藏集分类。装备条目取 `Equipment` | `ReadEquipmentCollection` |
| `ὤὡὯὡὢὦὤὤὤὨὢ` | 全局 | 枚举 | 物品及货币类别，区分装备产物、资源材料和金币。移动代码使用别名 `Currency` | `ReadEquipmentCrafting` |
| `ὡὡὠὠὤὡὧὭὧὨὮ` | 全局 | 类 | 角色表查询和章节内的角色限制判定 | `ReadEquipmentCrafting` |
| `ὮὢὬὩὩὡὭὮὥὢὫ` | `ὡὡὠὠὤὡὧὭὧὨὮ` | 方法 | 用角色 ID 查 `CharTable`，取得天赋 ID 及临时角色限制 | `ReadEquipmentCrafting` |
| `ὮὤὢὡὫὠὪὢὤὣὡ` | 全局 | 类 | 天赋与技能表查询，地图代码使用别名 `TalentData` | `ReadEquipmentCrafting` |
| `ὢὠὩὩὧὫὠὮὠὭὦ` | `ὮὤὢὡὫὠὪὢὤὣὡ` | 方法 | 按天赋 ID 查 `TalentTable`，取得技能组、类别和禁用章节 | `ReadEquipmentCrafting` |
| `ὬὧὮὭὨὩὩὨὪὫὩ` | `ὡὦὥὮὣὦὦὢὥὠὣ` | 方法 | 按物品类型、物品 ID 和库存来源汇总持有量 | `ReadEquipmentCrafting` |
| `ὢὨὡὥὫὡὪὣὮὮὫ` | 全局 | 枚举 | 库存来源。制造材料使用 `Inven` | `ReadEquipmentCrafting` |
| `ὧὮὥὩὧὣὠὣὪὡὣ` | `ὧὩὯὫὢὡὡὤὭὢὦ` | 方法 | 按 `ItemNameLocalTextId` 读取公共本地化文本，用作配方名称 | `ReadEquipmentCrafting` |
| `ὩὣὫὤὮὦὩὬὨὮὧ` | `ὮὤὢὡὫὠὪὢὤὣὡ` | 方法 | 按技能组和等级查 `TalentSkillTable`。制作用配方要求等级，地图用角色当前等级 | `ReadEquipmentCrafting` |
| `ὩὣὭὫὥὧὠὡὧὮὧ` | 全局 | 类 | 装备库存数据入口 | `ReadEquipmentCrafting` |
| `ὭὨὣὡὮὯὧὣὫὧὦ` | `ὩὣὭὫὥὧὠὡὧὮὧ` | 静态属性 `EquipDBInfo[]` | 已持有装备数组，长度为 `EquipmentCount`，用于确认制造增量 | `ReadEquipmentCrafting` |

## 章节与奖励汇总

[GameReader.MapResource.cs](../src/Bd2Vacuum/Game/GameReader.MapResource.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 插件方法 |
|---|---|---|---|---|
| `ὮὢὬὢὡὠὯὠὬὥὧ` | `GameFieldManager` | 静态属性 `GameFieldManager` | 当前场景管理器实例 | `ReadMapResource` |
| `ὮὤὯὡὯὤὥὤὧὯὤ` | `PackManager` | 属性 `PackTable` | 当前章节的 `PackTable`，用于核对章节、天赋限制和传送价格 | `ReadMapResource` |
| `ὮὡὠὫὮὣὢὭὤὪὭ` | `ὡὦὥὮὣὦὦὢὥὠὣ` | 方法 | 按章节 ID 查玩家的 `PackDBInfo`，排除没有记录的章节 | `ReadMapResource` |
| `ὥὥὬὫὪὫὫὭὮὭὤ` | `GameFieldManager` | 属性 `PlayerController` | 当前玩家控制器，提供移动、导航和动画状态 | `ReadMapResource` |
| `ὪὫὭὩὮὢὦὨὬὣὢ` | 全局 | 类 | 章节周奖励汇总缓存入口 | `ReadMapResource` |
| `ὮὥὮὧὢὥὫὬὬὭὢ` | `ὪὫὭὩὮὢὦὨὬὣὢ` | 静态属性 `bool` | 汇总缓存就绪标志。未就绪时不据此判断章节资源耗尽 | `ReadMapResource` |
| `ὥὫὥὧὣὮὭὠὤὢὮ` | 全局 | 类 | 章节配置表入口 | `ReadMapResource` |
| `ὥὩὭὥὫὫὧὭὩὢὮ` | `ὥὫὥὧὣὮὭὠὤὢὮ` | 静态属性 `List<PackTable>` | 章节表行集合，按开放状态、分类、隐藏标记和活动日程筛选 | `ReadMapResource` |
| `ὤὬὣὫὪὭὦὭὬὠὣ` | `PackListUI` | 枚举 | 章节分类标签，包括主线、大师、角色、活动和最近 | `ReadMapResource` |
| `ὥὭὢὮὮὢὧὩὪὠὣ` | 全局 | 类 | 活动日程查询 | `ReadMapResource` |
| `ὯὦὯὡὪὦὩὣὤὯὫ` | `ὥὭὢὮὮὢὧὩὪὠὣ` | 方法 | 按 `EventPack` 和章节 ID 读取活动截止时间，按整秒判定有效期 | `ReadMapResource` |
| `ὡὢὯὡὩὭὬὭὢὯὩ` | `ὪὫὭὩὮὢὦὨὬὣὢ` | 方法 | 按章节 ID 尝试取出周奖励汇总，成功时通过输出参数返回 | `ReadMapResource` |
| `ὮὬὤὥὫὬὡὫὥὦὨ` | 章节奖励汇总 | 字段 | 章节汇总中的奖励物统计 | `ReadMapResource` |
| `ὡὩὤὧὧὯὤὧὪὢὢ` | 奖励物统计 | 字段 `int` | 奖励物统计的剩余数，写入 `Boxes` | `ReadMapResource` |
| `ὡὦὯὣὯὪὯὭὡὨὬ` | 章节奖励汇总 | 字段 | 章节汇总中的怪物统计 | `ReadMapResource` |
| `ὯὭὩὪὦὩὣὦὯὣὯ` | 怪物统计 | 字段 `int` | 怪物统计中的剩余数，写入 `Monsters`。召集目标需另查场景怪物 | `ReadMapResource` |
| `ὠὨὠὪὨὩὯὮὭὪὧ` | `PackListUI` | 反射字段 | 章节列表当前选中的分类，按 `PackListUI` 的标签枚举解释 | `ReadMapResource` |
| `ὧὣὧὠὠὤὭὢὢὦὩ` | `PackInfoUI` | 反射字段 `PackTable` | 章节详情页绑定的章节表行，用于确定领取目标 | `MapControls` |
| `ὠὬὫὦὧὠὠὡὣὭὭ` | `PackInfoUI` | 反射字段 `List<ItemDBInfo>` | 详情页绑定的奖励物品列表，非空时以条目数构造 `map.dock` 目标 | `MapControls` |
| `ὡὩὫὫὭὫὧὩὤὭὭ` | `PackListLoopScrollItem` | 属性 `PackTable` | 章节卡片当前绑定的章节表行，取 ID 构造 `map.pack` 目标 | `MapControls` |

## 地图布置与场景对象

[GameReader.MapObjects.cs](../src/Bd2Vacuum/Game/GameReader.MapObjects.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 插件方法 |
|---|---|---|---|---|
| `ὠὢὦὬὬὭὬὤὯὩὯ` | `FieldRewardObjectController` | 枚举 | 奖励物类别，别名 `BoxType`。地图资源统计普通箱和隐藏箱，收集指示器筛选一次性宝箱 | `LoadMapObjects` |
| `ὮὥὩὪὨὮὠὦὠὥὯ` | 全局 | 类 | 场景动态记录，别名 `FieldData`。提供怪物刷新、奖励已取集合与制伏队列 | `AvailableMonsters` |
| `ὪὢὭὧὭὨὯὪὬὩὧ` | 全局 | 枚举 | 场景对象类别，别名 `FieldObjectType`。区分出口、固定阵、怪物和 NPC | `LoadMapObjects` |
| `ὪὥὢὡὬὥὮὣὯὢὦ` | 全局 | 类 | 固定传送阵表查询 | `LoadMapObjects` |
| `ὧὡὮὡὣὯὠὤὥὭὫ` | `ὪὥὢὡὬὥὮὣὯὢὦ` | 方法 | 判断章节库中是否存在非空的 `FieldWaypointTable` | `LoadMapObjects` |
| `ὥὬὣὤὭὪὭὧὢὧὬ` | 全局 | 类 | 狩猎场地图查询 | `LoadMapObjects` |
| `ὮὠὡὢὧὧὬὭὫὥὠ` | `ὥὬὣὤὭὪὭὧὢὧὬ` | 方法 | 按地图 ID 判断是否为狩猎图，影响收取目标、通行和离开按钮 | `LoadMapObjects` |
| `ὢὪὭὬὤὩὫὤὯὡὪ` | 全局 | 类 | 场景布置查询 | `LoadMapObjects` |
| `ὤὨὠὢὦὬὫὢὬὦὪ` | `ὢὪὭὬὤὩὫὤὯὡὪ` | 方法 | 按章节 ID 和场景路径取场景对象列表，用于估算尚未进入的地图 | `LoadMapObjects` |
| `ὮὬὧὧὯὪὮὮὥὪὨ` | 场景布置项 | 字段 | 布置对象的类别，用于筛选出口和固定阵 | `LoadMapObjects` |
| `ὨὡὦὯὭὩὩὤὯὡὡ` | 场景布置项 | 字段 `int` | 场景布置对应的对象表 ID，与对象类别共同标识坐标 | `LoadMapObjects` |
| `ὭὤὤὮὪὢὣὩὡὢὭ` | 场景布置项 | 属性 `Vector3` | 场景布置坐标，取 X、Z 分量计算平面距离 | `LoadMapObjects` |
| `ὪὤὡὢὤὦὧὮὯὫὬ` | 奖励组汇总项 | 字段 `int` | 奖励组的箱子类别，按 `BoxType` 解释 | `LoadMapObjects` |
| `ὯὪὭὪὤὫὯὯὯὪὤ` | 奖励组汇总项 | 字段 `int` | 奖励组 ID，关联玩家的已取记录 | `LoadMapObjects` |
| `ὤὨὡὨὭὡὥὣὪὡὦ` | 奖励组汇总项 | 字段 `int` | 该组奖励总数，扣除已取数得到剩余数量 | `LoadMapObjects` |
| `ὣὩὩὥὡὣὩὫὭὨὣ` | `GameFieldManager` | 属性 `bool` | 场景加载完成标志。切图时清除，为假时停止读取场景目标和方向键移动 | `ReadMapObjects` |
| `ὧὠὡὣὤὯὤὯὧὨὭ` | `GameFieldManager` | 属性 `MapTable` | 角色实际所在地图的 `MapTable`，用于核对章节和地图 ID，独立于预览页 | `ReadMapObjects` |
| `ὡὪὬὥὣὡὠὤὤὩὫ` | `GameFieldManager` | 属性 `List<FieldRewardObjectController>` | 当前场景的奖励物控制器列表，供地图资源和收集指示器筛选 | `ReadMapObjects` |
| `ὨὢὧὢὠὣὢὧὨὫὢ` | `GameFieldManager` | 属性 `List<FieldMonsterController>` | 当前场景的怪物控制器列表，用于统计可召集和可制伏目标 | `ReadMapObjects` |
| `ὭὭὦὩὠὮὣὫὤὫὯ` | `ὮὥὩὪὨὮὠὦὠὥὯ` | 方法 | 按章节和组 ID 判断是否已有奖励领取记录，避免查询时创建集合 | `ReadMapObjects` |
| `ὣὮὤὫὦὩὣὧὣὠὦ` | `ὮὥὩὪὨὮὠὦὠὥὯ` | 方法 | 取该组已领取对象集合，读取 `Count`，只在记录存在时调用 | `ReadMapObjects` |
| `ὣὨὨὦὦὠὥὭὯὭὥ` | `FieldRewardObjectController` | 属性 | 奖励物控制器绑定的奖励对象数据，属性与返回类型同名 | `ReadMapObjects` |
| `ὡὫὡὣὮὠὣὠὪὩὡ` | `ὣὨὨὦὦὠὥὭὯὭὥ` | 字段 `int` | 奖励对象类别，按 `BoxType` 区分普通箱、隐藏箱和一次性宝箱 | `ReadMapObjects` |

## 一次性收集指示器

[CollectibleHighlight.cs](../src/Bd2Vacuum/Game/CollectibleHighlight.cs) · [目标筛选、描边与位置提示](game-state.md#一次性收集指示器)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 插件方法 |
|---|---|---|---|---|
| `ὯὧὥὮὣὯὥὦὩὨὨ` | `GameFieldManager` | 属性 `List<FieldResearchObjectController>` | 角色所在场景的调查点控制器列表 | `HighlightCurrentMap` |
| `ὥὨὯὮὡὢὩὩὦὬὥ` | 全局 | 类 | 调查点数据，来自章节的 `FieldResearchObjectTable` | `HighlightCurrentMap` |
| `ὥὨὯὮὡὢὩὩὦὬὥ` | `FieldResearchObjectController` | 属性 | 控制器绑定的调查点数据，属性与返回类型同名 | `HighlightCurrentMap` |
| `ὤὣὠὮὦὪὪὨὠὡὫ` | 全局 | 枚举 | 调查点类别，别名 `ResearchType`，分为 `Normal` 和 `Special` | `HighlightCurrentMap` |
| `ὡὫὡὣὮὠὣὠὪὩὡ` | `ὥὨὯὮὡὢὩὩὦὬὥ` | 字段 `ResearchType` | 调查点类别，决定由交互距离还是探查状态控制原生描边 | `NativeHighlight` |
| `ὤὥὭὡὪὢὫὭὠὢὦ` | `ὥὨὯὮὡὢὩὩὦὬὥ` | 字段 `int` | 收藏品编号 `CollectionId`，非零时计入一次性调查点 | `HighlightCurrentMap` |
| `ὬὪὨὢὮὮὬὩὧὤὣ` | `ὥὨὯὮὡὢὩὩὦὬὥ` | 字段 `int` | 奖励类型 `RewardType`，非零时即使没有收藏品也计入 | `HighlightCurrentMap` |
| `ὫὧὭὫὭὭὨὨὪὫὯ` | `ὡὦὥὮὣὦὦὢὥὠὣ` | 方法 | 单参数重载，按对象表 ID 查询当前章节已调查集合 | `HighlightCurrentMap` |
| `ὢὦὮὩὤὮὬὭὠὦὡ` | `FieldObjectBase` | 属性 `bool` | 游戏上次更新的交互范围状态，普通点在范围内时保留原生描边 | `NativeHighlight` |
| `ὢὦὢὬὭὦὭὠὧὨὣ` | `FieldResearchObjectController` | 属性 `bool` | 特殊点是否正被探查天赋发现，已发现时保留原生描边 | `NativeHighlight` |
| `ὥὧὨὢὯὦὣὣὡὨὣ` | 全局 | 枚举 | 奖励重置方式，`ResetByOneTime` 表示一次性领取 | `HighlightCurrentMap` |
| `ὧὣὡὣὫὥὬὦὢὯὮ` | `ὣὨὨὦὦὠὥὭὯὭὥ` | 字段 `ὥὧὨὢὯὦὣὣὡὨὣ` | 一次性宝箱须同时匹配重置方式和 `UniqueBox` | `HighlightCurrentMap` |
| `ὩὤὦὮὧὦὤὭὥὣὩ` | `FieldRewardObjectController` | 属性 `bool` | 游戏按当前章节的奖励记录更新的可领取状态 | `HighlightCurrentMap` |
| `ὩὥὠὧὢὣὢὥὥὣὭ` | `FieldRewardObjectController` | 反射字段 `bool` | 进入开箱结算后置为真，重新激活时清除。结算时撤下箭头和地图标记 | `HighlightCurrentMap` |
| `ὦὭὠὥὨὦὠὤὣὫὯ` | 全局 | 枚举 | 方向箭头类型 `ArrowColor`，调查点使用 `Green` 子节点，宝箱使用 `Blue` | `Arrow` |
| `ὬὬὮὤὩὣὬὬὧὬὥ` | `ὬὮὣὮὧὩὧὯὠὬὪ` | 静态方法 | 在游戏 UI 列表按类型名获取 `GameFieldDefaultUI` 或 `MapUI`，另行确认可见性 | `Refresh` |
| `ὡὧὫὣὮὬὩὢὠὡὫ` | `FieldMinimapObjectIcon` | 属性 `FieldObjectBase` | 原生地图图标当前绑定的场景对象，按实例去重 | `CollectibleMap.Bind` |
| `ὧὥὯὣὫὣὩὫὦὮὠ` | `FieldMinimapObjectIcon` | 属性 `bool` | `SetActive` 设置的图标显示状态，同时检查图标组件是否启用 | `CollectibleMap.Bind` |
| `ὨὯὦὮὤὮὪὭὨὠὩ` | `ὭὭὯὡὯὣὫὤὭὠὦ` | 静态方法 | 将对象世界坐标的 X、Z 按地图比例和偏移投影到地图局部坐标 | `CollectibleMap.Show` |
| `ὧὯὤὫὣὢὠὬὮὡὢ` | 全局 | 枚举 | 交互图标类别，`UniqueBox` 用于查询宝箱的原生图标名 | `CollectibleMap.Show` |
| `ὥὧὮὠὬὯὨὡὦὡὫ` | `UISprite` | 属性 `SpriteAtlas` | 从地图图标模板的图集读取调查点和宝箱精灵 | `CollectibleMap.SpriteFrom` |

## 怪物与制伏结算

[GameReader.MapObjects.cs](../src/Bd2Vacuum/Game/GameReader.MapObjects.cs) · [GameReader.MapGuards.cs](../src/Bd2Vacuum/Game/GameReader.MapGuards.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 插件方法 |
|---|---|---|---|---|
| `ὤὨὩὫὬὮὧὯὫὦὢ` | `ὮὥὩὪὨὮὠὦὠὥὯ` | 方法 | 按怪物 ID 查 `MonsterDBInfo`，读取激活标志和刷新时间 | `AvailableMonsters` |
| `ὡὥὫὮὡὧὠὤὦὣὬ` | `ὮὥὩὪὨὮὠὦὠὥὯ` | 方法 | 取怪物下次刷新时间（毫秒）。记录缺失时，只有刷新时间晚于当前时间才可排除该怪物 | `AvailableMonsters` |
| `ὨὢὮὩὦὥὤὫὦὪὡ` | `FieldMonsterController` | 属性 `int` | 场景怪物 ID，关联怪物动态记录和刷新时间 | `ReadMapObjects` |
| `ὪὫὮὡὥὫὣὤὭὢὬ` | `FieldMonsterController` | 属性 | 怪物控制器绑定的怪物定义 | `ReadMapObjects` |
| `ὡὫὡὣὮὠὣὠὪὩὡ` | 怪物定义 | 字段 `int` | 怪物类别，按 `Define_MonsterType` 区分奖励怪、冲撞怪、追逐怪和驱逐守卫 `MonsterFieldGuard` | `ReadMapObjects`、`ReadGuards` |
| `ὯὭὩὥὯὥὥὠὡὡὪ` | `FieldEncountManager` | 属性 `bool` | 守卫遭遇协程正在强制遣返队伍，移动结束后清零 | `ReadMapResource`、`StepReady` |
| `ὤὡὫὧὫὪὥὯὤὦὮ` | `AIController` | 属性 `MoveController` | 守卫的移动控制器，配合反射字段 `_aiMoveInfo` 中的实时视野和近身范围判断路径 | `ReadGuards` |
| `ὧὩὠὠὣὤὮὨὥὨὨ` | `MoveController` | 属性 `Vector3` | AI 计算视野角和遭遇角时使用的世界方向向量 | `ReadGuards` |
| `ὫὨὧὦὢὮὪὣὠὨὯ` | `FieldMonsterController` | 属性 `bool` | 活动刷怪流程接管并移除场景怪物时置真。插件排除带此标志的召集目标 | `ReadMapObjects` |
| `ὥὡὠὣὨὡὮὨὬὧὮ` | 怪物定义 | 字段 `int` | 怪物刷新配置 ID（`RegenId`），大于零才纳入制伏候选 | `ReadMapObjects` |
| `ὪὢὢὤὫὨὣὫὣὠὫ` | `FieldMonsterController` | 属性 `bool` | 遭遇或移除处理时置真。插件在该标志为真时排除制伏目标 | `ReadMapObjects` |
| `ὮὯὡὩὦὠὪὮὢὮὮ` | `FieldObjectBase` | 反射字段 `bool` | 场景对象就绪条件之一。初始化时清零，在触发后续初始化回调前置真 | `ReadMapObjects` |
| `ὥὪὨὨὮὠὫὡὦὠὨ` | `FieldObjectBase` | 反射字段 `bool` | 场景对象就绪条件之二。初始化回调中置真，两个条件同时为真才统计可制伏目标 | `ReadMapObjects` |
| `ὤὪὩὧὡὨὬὧὢὠὧ` | 全局 | 结构体 | 制伏队列的元素类型。插件只检查队列是否为空 | `OverwhelmPending` |
| `ὥὤὢὢὡὧὦὫὦὫὣ` | `ὮὥὩὪὨὮὠὦὠὥὯ` | 反射静态字段 `Queue<T>` | 制伏待提交队列。请求开始时逐项出队并转入等待结果队列 | `ReadMapObjects` |
| `ὤὠὮὬὬὢὣὭὮὪὡ` | `ὮὥὩὪὨὮὠὦὠὥὯ` | 反射静态字段 `Queue<T>` | 制伏等待结果队列。提交后保留至结算处理，任一队列非空时均报告忙碌 | `ReadMapObjects` |

## 出口与移动路径

[GameReader.MapRoutes.cs](../src/Bd2Vacuum/Game/GameReader.MapRoutes.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 插件方法 |
|---|---|---|---|---|
| `ὣὢὩὤὨὦὫὩὮὠὯ` | `ὠὬὣὮὡὩὬὡὭὧὩ` | 方法 | 按当前章节和任务进度判断指定任务条件是否达成，用于出口显示、目的地切换和阵点启用 | `GateDestination` |
| `ὭὭὯὡὯὣὫὤὭὠὦ` | 全局 | 类 | 地图配置表查询 | `GateDestination` |
| `ὦὫὧὧὤὮὦὯὨὥὮ` | `ὭὭὯὡὯὣὫὤὭὠὦ` | 方法 | 按地图 ID 取 `MapTable`，校验目的地图的 `MapType` | `GateDestination` |
| `ὤὫὯὭὦὣὨὮὤὮὨ` | `ὡὦὥὮὣὦὦὢὥὠὣ` | 方法 | 玩家收集记录字典，按出口要求的 `EnableCollectionId` 检查解锁条件 | `GateDestination` |
| `ὨὡὦὯὭὩὩὤὯὡὡ` | `FieldObjectBase` | 属性 `int` | 场景实例的对象表 ID，用于核对出口或固定阵与表项是否一致 | `ActiveGate` |
| `ὤὧὩὯὩὯὪὥὢὮὣ` | `GameFieldManager` | 属性 `List<GateSpotData>` | 当前场景的出口实例列表 | `ActiveGate` |
| `ὣὣὩὯὤὥὡὦὡὦὦ` | `GateSpotData` | 属性 `Collider` | 出口碰撞体。必须存在且启用，场景对象也须激活 | `ActiveGate` |
| `ὧὬὬὮὪὯὢὢὡὧὦ` | `GateSpotData` | 属性 | 出口绑定的配置数据，确认目的地前要求存在 | `ActiveGate` |
| `ὪὩὦὩὧὭὩὢὢὭὩ` | `GateSpotData` | 属性 `int` | 按当前任务进度解析的出口目的地图 ID，须与规划结果一致 | `ActiveGate` |
| `ὣὯὦὭὫὫὨὤὮὭὯ` | `PlayerController` | 属性 `PlayerMoveController` | 玩家移动控制器，提供速度和导航代理 | `ReadRoutes` |
| `ὤὡὫὮὧὣὥὣὫὨὩ` | `MoveController` | 属性 `double` | 移动控制器的速度值，大于零时作为当前地图的移动速度 | `ReadRoutes` |
| `ὦὨὣὮὣὣὤὩὤὭὠ` | `ὡὦὥὮὣὦὦὢὥὠὣ` | 方法 | 判断固定阵 ID 是否已在玩家的解锁集合内 | `ReadRoutes` |
| `ὪὮὣὮὥὥὦὯὭὦὤ` | `FieldObjectBase` | 属性 `Vector3` | 场景对象的世界坐标，用于测量到出口或固定阵的路径 | `ReadRoutes` |
| `ὦὪὢὮὦὨὩὤὦὬὩ` | `GateSpotData` | 属性 `GateSpotData.Data` | 按任务进度选择出口落点数据。仅在非随机出生时读取 `movePlayerPosition` | `ReadRoutes` |
| `ὠὡὠὭὠὦὫὠὨὭὯ` | 全局 | 类 | 地图图标配置查询 | `ReadRoutes` |
| `ὠὧὫὨὢὨὭὣὢὫὪ` | `ὠὡὠὭὠὦὫὠὨὭὯ` | 方法 | 按对象 ID 与类别检查是否存在图标配置 | `ReadRoutes` |
| `ὤὬὩὨὢὭὮὭὬὭὢ` | `ὠὡὠὭὠὦὫὠὨὭὯ` | 方法 | 按对象 ID 与类别读取 `MapUiObjectTable`，校验自动移动资格及内部 NPC | `ReadRoutes` |
| `ὦὬὦὪὣὦὦὮὡὨὤ` | `MoveController` | 属性 `NavMeshAgent` | 移动控制器的 `NavMeshAgent`，用于读取可通行区域和身高 | `MeasureWalk` |
| `ὬὮὣὮὧὩὧὯὠὬὪ` | 全局 | 类 | 游戏界面栈访问入口 | `StepReady` |
| `ὯὢὣὤὥὮὨὪὯὮὪ` | `ὬὮὣὮὧὩὧὯὠὬὪ` | 静态属性 `UIBase` | 当前界面。仅在 `GameFieldDefaultUI` 时允许执行方向键短按 | `StepReady` |
| `ὤὠὡὬὤὫὧὮὮὨὮ` | `QuestNavigationManager` | 属性 `bool` | 是否处于寻路中，决定停止按钮是否可用，并阻止短按与寻路同时执行 | `StepReady` |

## 自用天赋与技能次数

[GameReader.MapTalents.cs](../src/Bd2Vacuum/Game/GameReader.MapTalents.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 插件方法 |
|---|---|---|---|---|
| `ὫὩὧὣὧὭὮὩὦὨὯ` | `gamfs.Thread.TimerManager` | 反射字段 `DateTime` | 最近一次同步的服务器时间，叠加 `LastServerUpdateTime()` 取得当前毫秒时间 | `MapServerMilliseconds` |
| `ὦὦὨὮὩὪὩὮὪὤὫ` | `QuickMenuUI` | 属性 `bool` | 菜单属于 `Self` 模式，自用天赋入口要求为真 | `IsSelfTalentMenu` |
| `ὥὭὮὯὯὮὪὦὥὥὭ` | `QuickMenuUI` | 属性 `bool` | 快捷栏设置模式，由 `SetQuickSlotSetting` 写入。为真时不提供施放入口 | `IsSelfTalentMenu` |
| `ὯὫὧὡὤὦὢὯὪὮὬ` | `QuickMenuUI` | 属性 `NPCController` | 当前交互 NPC。自用菜单要求为空 | `IsSelfTalentMenu` |
| `ὮὯὨὪὪὮὩὭὮὭὬ` | `QuickMenuUI` | 属性 `FieldResearchObjectController` | 当前交互的调查对象。自用菜单要求为空 | `IsSelfTalentMenu` |
| `ὮὢὬὢὡὠὯὠὬὥὧ` | `TalentSkillManager` | 静态属性 `TalentSkillManager` | 当前天赋技能管理器实例 | `ReadTalents` |
| `ὪὠὤὥὤὫὪὮὨὣὦ` | 全局 | 枚举 | 天赋类别，别名 `TalentKind`。数值传给任务，需与 `MapResourcePlanner` 一致 | `ReadTalents` |
| `ὯὨὡὨὪὢὥὠὪὪὣ` | 全局 | 类 | 技能使用记录，别名 `TalentUsage` | `ReadTalents` |
| `ὯὧὧὩὨὥὣὥὭὬὩ` | `ὡὦὥὮὣὦὦὢὥὠὣ` | 方法 | 按角色库存索引查 `Proto.Net.CharDBInfo` 的只读字典，从角色记录读取 ID、天赋等阶 `TalentLevel` 和累计经验 `TalentExp` | `ReadTalents` |
| `ὠὩὨὠὢὫὨὨὭὣὩ` | `ὮὤὢὡὫὠὪὢὤὣὡ` | 静态方法 | 按 `CharTable.TalentId` 查 `List<TalentGrowthTable>`。从累计经验中扣除 `Id` 小于当前等阶的各行 `NeedExp`，以当前等阶行的 `NeedExp` 作为本阶升阶所需经验 | `ReadTalentExperience` |
| `ὡὯὤὭὠὦὨὨὦὪὧ` | `QuickMenuUI` | 属性 `bool` | 菜单协程正在等待镜头移动或布置交互菜单，期间暂停操作 | `ReadTalents` |
| `ὨὣὯὦὮὠὠὩὭὤὯ` | `QuickMenuUI` | 属性 `bool` | 技能流程锁定菜单的标志。`SpellControl` 分支置真，菜单重置时清除 | `ReadTalents` |
| `ὭὫὤὥὤὮὣὦὯὧὣ` | TalentSkills 元素 | 字段 `long` | 天赋列表项绑定的角色库存索引，用来查角色记录 | `ReadTalents` |
| `ὬὬὥὮὯὫὫὪὢὯὬ` | `FieldCharacterController` | 属性 `CharacterAnimationController` | 角色动画控制器，提供天赋动画状态 | `ReadTalents` |
| `ὣὡὣὡὨὠὯὪὢὬὢ` | `TalentSkillManager` | 属性 `bool` | 场景天赋正在使用，`ResetUsingFieldTalentSkill` 可清除此标志 | `ReadTalents` |
| `ὪὡὪὠὦὠὡὣὮὤὥ` | `ὯὨὡὨὪὢὥὠὪὪὣ` | 静态属性 `bool` | 技能使用请求处理中，防止在请求尚未结束时再次施放 | `ReadTalents` |
| `ὫὬὢὭὡὤὥὩὧὭὠ` | `CharacterAnimationController` | 属性 `bool` | 当前动画状态是否匹配 `TalentSkill` | `ReadTalents` |
| `ὧὪὫὪὣὨὢὪὩὪὡ` | `ὯὨὡὨὪὢὥὠὪὪὣ` | 方法 | 按技能组取得效果结束时间（毫秒），无记录返回 0，用于探查和潜行可用性 | `ReadTalents` |
| `ὢὪὣὭὧὪὪὧὨὮὡ` | `TalentSkillManager.TryGetTalentSkillDurationData` 返回的 `ὦὧὣὨὯὠὥὠὡὫὧ` | 属性 `long` | 潜行截止时间（服务器毫秒），减去 `MapServerMilliseconds` 得剩余时长 | `StealthRemaining` |
| `ὯὣὭὩὩὧὪὩὣὭὪ` | `ὡὡὠὠὤὡὧὭὧὨὮ` | 方法 | 角色是否受当前章节限制或位于禁用名单。为真时不能使用天赋 | `ReadTalents` |
| `ὫὥὦὮὬὠὩὬὮὮὦ` | 全局 | 类 | 当前活动场景类别查询 | `ReadTalents` |
| `ὣὪὪὠὬὪὠὥὪὯὬ` | `ὫὥὦὮὬὠὩὬὮὮὦ` | 方法 | 判断是否处于 `EventHub` 或 `MiniEventHub`，这些场景需要校验技能允许列表 | `ReadTalents` |
| `ὤὭὢὥὯὬὣὦὭὦὬ` | 全局 | 类 | 场景任务规则配置入口 | `ReadTalents` |
| `ὬὧὨὤὣὭὩὢὡὩὬ` | `ὤὭὢὥὯὬὣὦὭὦὬ` | 静态属性 `IList<int>` | `FieldQuestUsableTalentSkill` 允许的天赋类别编号列表 | `ReadTalents` |
| `ὪὫὨὦὣὫὢὯὦὦὯ` | `ὯὨὡὨὪὢὥὠὪὪὣ` | 方法 | 按技能组取 `UseCount`，无记录返回 0，用于计算受限天赋的剩余次数 | `ReadTalents` |
| `ὯὢὪὨὮὥὡὯὤὨὣ` | `QuickMenuTalentSkillLoopScrollItem` | 属性 `long` | 已渲染天赋槽位的角色库存索引，须与当前列表索引指向的记录一致 | `TalentControls` |
| `ὣὣὫὥὨὢὮὪὯὣὭ` | `QuickMenuTalentSkillLoopScrollItem` | 属性 | 槽位绑定的天赋类别，区分可施放入口和只用于定位的槽位 | `TalentControls` |

## 地图预览与固定传送阵

[GameReader.MapTravel.cs](../src/Bd2Vacuum/Game/GameReader.MapTravel.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 插件方法 |
|---|---|---|---|---|
| `ὯὦὢὧὨὬὥὨὫὢὣ` | `WayPointUI` | 属性 `long` | `SetWayPointTalentSkillData` 写入的天赋参数。大于零时为临时传送门模式，禁止按固定阵操作 | `ReadTravel` |
| `ὦὧὢὯὭὢὮὮὭὮὣ` | `WayPointUI` | 反射字段 `List<int>` | 传送阵界面禁用的地图 ID 列表，翻页和选择落点时都要排除 | `ReadTravel` |
| `ὥὮὯὥὧὭὬὬὧὬὩ` | `FieldObjectBase` | 属性 `int` | 场景对象的任务条件 ID。固定阵要求无条件或已满足任务条件 | `UsableStation` |
| `ὡὮὪὯὠὡὦὠὣὧὬ` | `GameFieldDefaultUI` | 属性 `InteractionButtonInfo` | 场景主界面的交互按钮绑定信息 | `TravelControls` |
| `ὥὣὪὪὣὧὫὪὧὦὬ` | `gamfs.GameFieldDefaultUI.InteractionButtonInfo` | 反射字段 `UnityEngine.Object` | 交互按钮当前绑定的 Unity 对象，必须是本图可用的固定阵控制器 | `TravelControls` |
| `ὬὢὢὨὡὫὯὭὢὧὠ` | `FieldMiniMap` | 方法 | 向前查找可预览地图的 ID，无可用页返回 0 | `TravelControls` |
| `ὮὨὥὣὢὪὧὥὥὨὣ` | `FieldMiniMap` | 方法 | 向后查找可预览地图的 ID，无可用页返回 0 | `TravelControls` |
| `ὤὠὯὫὦὡὫὣὤὦὠ` | `WayPointUI` | 反射字段 `WayPointController` | 固定阵窗口绑定的来源阵点控制器，须与当前场景实例匹配 | `TravelControls` |
| `ὢὪὤὮὪὨὫὦὤὧὮ` | `WayPointUI` | 反射字段 `int` | 来源阵点 ID，须与来源控制器的对象表 ID 一致 | `TravelControls` |
| `ὮὣὩὦὥὮὡὢὦὥὯ` | `FieldMinimapInteractableWayPointIcon` | 反射字段 `int` | 可交互阵点图标对应的阵点 ID，反查所在地图并核对预览页 | `TravelControls` |
| `ὯὢὠὦὥὠὡὯὣὠὥ` | `ὪὥὢὡὬὥὮὣὯὢὦ` | 方法 | 按固定阵 ID 取阵点配置 | `WaypointMap` |
| `ὤὦὨὥὪὦὩὥὨὢὪ` | 阵点配置 | 字段 `int` | 阵点所在地图 ID，来自 `FieldWaypointTable.MapId` | `WaypointMap` |

## 寻路目标与确认回调

[GameReader.MapTravel.cs](../src/Bd2Vacuum/Game/GameReader.MapTravel.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 插件方法 |
|---|---|---|---|---|
| `ὠὤὣὠὣὦὫὣὯὣὮ` | `QuestNavigationManager` | 反射字段 `bool` | 导航模式。`StartQuestNav` 置真，`StartFieldObjectNav` 置假。仅后者按场景对象定位停止按钮 | `TravelControls` |
| `ὠὮὢὢὥὤὮὭὪὣὬ` | `QuestNavigationManager` | 反射字段 | 场景对象寻路的目标类别 | `TravelControls` |
| `ὣὦὤὢὧὨὪὣὮὨὪ` | `QuestNavigationManager` | 反射字段 `int` | 场景对象寻路的目标 ID，与目标类别共同标识停止操作的对象 | `TravelControls` |
| `ὨὮὯὦὡὢὧὮὭὨὤ` | `MapUIAutoMoveList` | 反射字段 `List<MiniMapAutoMoveItem>` | 重叠图标展开后的移动条目列表 | `TravelControls` |
| `ὫὨὫὬὪὣὫὫὢὠὯ` | `MiniMapAutoMoveItem` | 反射字段 `bool` | 自动移动的特殊模式参数，参与 NPC 自动传送判断。为真时跳过该条目 | `TravelControls` |
| `ὢὠὣὢὬὥὫὯὧὩὮ` | `MiniMapAutoMoveItem` | 反射字段 `bool` | 自定义回调条目标志，由 `SetCustomItem` 置真。为真时跳过该条目 | `TravelControls` |
| `ὫὤὢὠὧὩὢὧὭὠὠ` | `MiniMapAutoMoveItem` | 反射字段 | 移动条目绑定的场景对象类别 | `TravelControls` |
| `ὣὪὣὢὧὠὠὠὡὬὪ` | `MiniMapAutoMoveItem` | 反射字段 `int` | 移动条目绑定的场景对象 ID | `TravelControls` |
| `ὫὣὬὠὣὩὨὠὮὤὫ` | `FieldMinimapObjectIcon` | 属性 `NonFieldObjectBase` | 图标绑定的非场景对象，非空时排除该图标 | `TravelControls` |
| `ὪὡὫὢὥὠὫὣὤὤὮ` | `FieldMinimapObjectIcon` | 属性 `FieldMinimapObjectIcon.AutoMoveIcon` | 图标的自动移动数据，从 `Dependency` 核对目标并定位点击根节点 | `TravelControls` |
| `ὠὭὪὭὡὪὠὣὫὯὧ` | `GameFieldManager` | 属性 `List<NonFieldObjectBase>` | 当前场景的非场景对象列表，检查是否存在与出口关联的对象 | `GateKey` |
| `ὠὮὫὫὭὥὪὡὮὤὨ` | `NonFieldObjectBase` | 属性 `int` | 非场景对象用于匹配出口的 ID，命中时不生成该出口的寻路目标 | `GateKey` |
| `ὦὩὮὣὦὧὧὭὮὩὤ` | 全局 | 类 | NPC 配置查询 | `WalkMap` |
| `ὭὯὦὤὠὩὬὠὥὬὯ` | `ὦὩὮὣὦὧὧὭὮὩὤ` | 方法 | 按 NPC ID 取 NPC 定义 | `WalkMap` |
| `ὫὬὬὩὨὮὡὡὩὥὩ` | NPC 定义 | 字段 `int` | NPC 所属章节 ID，排除跨章寻路 | `WalkMap` |
| `ὢὫὯὣὬὫὡὣὤὤὫ` | `ὡὦὥὮὣὦὦὢὥὠὣ` | 方法 | 按任务进度判断 NPC 是否满足可用条件 | `WalkMap` |
| `ὫὢὧὭὨὠὠὦὥὬὦ` | NPC 定义 | 字段 `int` | NPC 所在地图 ID，排除无效地图和狩猎图 | `WalkMap` |
| `ὧὪὦὣὡὫὬὯὫὥὨ` | `AutoMoveConfirmPopupUI` | 枚举 | 移动确认窗口的模式枚举，普通寻路取 `AutoMove` | `MoveDestination` |
| `ὣὧὮὧὯὦὦὯὣὯὬ` | `AutoMoveConfirmPopupUI` | 反射字段 | 当前弹窗模式，仅普通寻路允许解析移动目标 | `MoveDestination` |
| `ὤὥὫὠὨὮὧὮὯὢὠ` | `AutoMoveConfirmPopupUI` | 反射字段 `Action` | 确认回调。仅读取 `Action.Target` 捕获的对象类型和 ID，不执行回调 | `MoveDestination` |
| `ὥὢὧὬὡὧὦὥὡὪὯ` | `FieldMinimapObjectIcon` | 回调类型 | 直接点击地图图标时的确认回调闭包，捕获 `fieldObjectType` 和 `fieldObjectId` | `MoveDestination` |
| `ὨὠὣὮὯὥὫὮὦὠὣ` | `MiniMapAutoMoveItem` | 回调类型 | 点击重叠图标列表项时的确认回调闭包，捕获同一组目标字段 | `MoveDestination` |

## 列表与拖动

[GameReader.Scroll.cs](../src/Bd2Vacuum/Game/GameReader.Scroll.cs) · [章节列表](../src/Bd2Vacuum/Game/GameReader.MapResource.cs) · [天赋列表](../src/Bd2Vacuum/Game/GameReader.MapTalents.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 插件方法 |
|---|---|---|---|---|
| `ὦὪὨὤὤὧὡὢὨὤὢ` | `UnityEngine.UI.LoopScrollRectBase` | 属性 `bool` | 列表是否水平滚动。章节卡片与天赋列表各自读取 | `ReadMapResource` |
| `ὫὯὮὨὦὧὦὯὧὦὠ` | `IndexedToggleTabGroupComponent` | 属性 `IReadOnlyList<IndexedToggleTabComponent>` | 分类页签组件列表，用于逐项定位可见页签 | `MapControls` |
| `ὭὢὠὤὤὯὯὧὭὦὮ` | `IndexedToggleTabComponent` | 属性 `int` | 分类页签索引，构造 `map.tab` 目标 | `MapControls` |
| `ὭὢὠὤὤὯὯὧὭὦὮ` | `LoopScrollItemBase` | 属性 `int` | 天赋槽位在列表中的索引，用于复核复用条目绑定的角色 | `TalentControls` |
| `ὥὨὮὨὢὯὤὭὩὯὨ` | `IndexedToggleTabGroupComponent` | 属性 `BetterScrollRect` | 页签组的滚动容器，定位拖动区域并复核实际接收者 | `DragReceiver` |
| `ὫὥὥὨὨὤὠὯὠὮὠ` | `UnityEngine.UI.LoopScrollRectBase` | 属性 `RectTransform` | 循环滚动列表的视口矩形，计算可见区域中心和拖动范围 | `Viewport` |

## 自动钓鱼

[GameReader.Fishing.cs](../src/Bd2Vacuum/Game/GameReader.Fishing.cs) · [UnityInput.Fishing.cs](../src/Bd2Vacuum/Game/UnityInput.Fishing.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 插件方法 |
|---|---|---|---|---|
| `ὣὧὭὯὨὧὭὯὨὯὤ` | 全局 | 静态类 | 钓鱼状态枚举的外层类型 | `ReadFishing` |
| `ὬὯὪὫὮὯὮὧὥὫὥ` | `ὣὧὭὯὨὧὭὯὨὯὤ` | 嵌套结构体 | 钓鱼结算描述，包含本竿前后等级与渔获信息 | `ReadFishing` |
| `ὣὧὣὨὬὢὡὨὭὭὭ` | `AvatarFishingGetPopupUI` | 反射字段 | 当前渔获弹窗关联的钓鱼结算描述 | `ReadFishing` |
| `ὭὦὧὮὨὬὪὨὧὮὫ` | `ὣὧὭὯὨὧὭὯὨὯὤ.ὬὯὪὫὮὯὮὧὥὫὥ` | 属性 `bool` | 结算前后等级是否不同。与渔获弹窗关闭时的升级分支使用同一标志 | `ReadFishing` |
| `ὧὢὣὧὬὯὧὮὮὫὠ` | `ὣὧὭὯὨὧὭὯὨὯὤ` | 嵌套枚举 | 钓鱼阶段，别名 `FishingPhase`。等待与咬钩分别为 `WaitingForBite`、`BiteDetected` | `FishingReady` |
| `ὠὧὮὬὥὤὬὦὢὩὭ` | `gamfs.Fishing.FishingManager` | 属性 `FishingPhase` | 管理器中当前钓鱼阶段，按枚举名写入观测，执行输入时重新读取 | `ReadFishing`、`FishingReady` |
| `ὥὩὪὯὫὠὮὧὦὦὫ` | `gamfs.Fishing.FishingManager` | 属性 `int` | 当前钓场地图组编号 | `ReadFishing` |
| `ὭὡὨὪὡὬὫὬὩὪὩ` | `gamfs.Fishing.FishingManager` | 属性 `bool` | 地图切换时阻止钓鱼界面处理输入的标志 | `ReadFishing`、`FishingReady` |
| `ὩὩὥὤὮὦὩὫὨὠὯ` | `BDNetwork.NetworkManager` | 属性 `bool` | 通过 `Singleton<BDNetwork.NetworkManager>.m_Instance` 查询游戏请求队列是否非空。待机观测及抛竿前检查，不读取请求内容 | `FishingRequestPending` |
| `ὣὤὥὧὮὡὣὯὠὢὤ` | `gamfs.Fishing.FishingManager` | 属性 `FishingSettings` | 钓鱼运行参数，读取 `NormalHitzoneDecreaseSpeed` 得到普通区每秒缩减的宽度 | `ReadFishing` |
| `ὫὮὣὦὮὯὩὬὫὫὡ` | 全局 | 类 | 钓鱼库存访问入口 | `ReadFishing`、`FishingReady`、`ReadFishingSale`、`FishingSaleReady` |
| `ὦὡὢὠὯὤὦὫὦὡὩ` | `ὫὮὣὦὮὯὩὬὫὫὡ` | 静态方法 | 获取完整鱼篓列表。读取数量和 `IsLock`，核对鱼篓占用与未锁定数量 | `ReadFishing`、`FishingReady`、`ReadFishingSale`、`FishingSaleReady` |
| `ὦὦὦὣὣὫὦὩὫὫὫ` | 全局 | 静态类 | 钓鱼功能类型入口，定位商店页签枚举 | `ReadFishingSale` |
| `ὩὠὥὬὥὤὫὬὩὧὦ` | `ὦὦὦὣὣὫὦὩὫὫὫ` | 枚举 | 商店页签类型。以 `ShopTab.Sell` 判断出售页 | `ReadFishingSale` |
| `ὡὤὬὪὮὢὬὣὪὠὡ` | `AvatarFishingShopUI` | 属性 `ShopTab` | 直接读取当前页签，购买页禁止操作 | `ReadFishingSale` |
| `ὨὩὠὥὯὣὦὠὬὤὩ` | `AvatarFishingShopUI` | 属性 `bool` | 批量锁定模式。直接读取，为真时禁止出售 | `ReadFishingSale` |
| `ὨὧὪὪὮὩὤὢὪὯὭ` | `AvatarFishingShopUI` | 属性 `bool` | 直接读取是否已进入一键出售模式 | `ReadFishingSale` |
| `ὭὣὩὩὥὣὫὡὯὩὠ` | `AvatarFishingShopUI` | 属性 `bool` | 游戏核算的全部可售鱼已选中标志。与锁定状态和选中数量共同核对 | `ReadFishingSale` |
| `ὤὡὭὡὫὢὠὯὥὮὬ` | `AvatarFishingShopUI` | 属性，商店条目列表 | 一键出售时读取列表，通过只读查询 `HasSellItem` 统计实际勾选数量 | `ReadFishingSale` |
| `ὨὣὠὨὣὭὯὠὫὤὪ` | `FishingCastingCharger` | 属性 `bool` | 抛竿控件是否已启用，受钓点和朝向限制 | `ReadFishing`、`FishingReady` |
| `ὭὯὪὣὧὡὫὠὭὩὭ` | `FishingCastingCharger` | 属性 `bool` | 是否正在蓄力，为真时读取 `GetNormalizeValue()` 判断松开时机 | `ReadFishing`、`FishingReady`、`ReadCharge` |
| `ὧὯὣὩὫὦὮὮὦὨὠ` | `FishingGameFieldDefaultUI` | 属性 `FishingNeedleMover` | 指针移动组件，按 `GetNeedlePosition().x` 读取当前指针位置 | `ReadFishing` |
| `ὬὦὥὢὯὣὯὤὣὭὮ` | `FishingNeedleMover` | 属性 `float` | 当前指针移动速度，受鱼种倍率与技能影响 | `ReadFishing` |
| `ὡὠὭὠὬὮὩὣὧὮὯ` | `FishingNeedleMover` | 属性 `RectTransform` | 当前指针实际使用的矩形。将其中心变换到目标区域局部坐标，按区域宽度计算落点 | `FishingKeyMatches` |
| `ὡὭὮὢὯὪὯὨὢὨὩ` | `FishingGameFieldDefaultUI` | 属性 `FishingHitzonePicker` | 通过 `Overlaps` 和 `TryPickHitzone` 只读查询指针与技能、普通及弱点区域的重叠 | `FishingZone` |
| `ὡὦὥὢὭὩὣὫὯὢὩ` | `FishingGameFieldDefaultUI` | 反射方法 `void(float)` | 收线时逐帧轮询的输入读取点。仅在条件按键期间接入虚拟空格键 | `BindFishingSpace` |

## 谈心答案提示

[CounselingHint.cs](../src/Bd2Vacuum/Game/CounselingHint.cs) · [选项判定与回放](game-state.md#谈心答案提示)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 插件方法 |
|---|---|---|---|---|
| `ὢὣὫὩὦὣὣὯὩὦὪ` | `VisualNovelSelectChoiceItem.StateUI` | 反射方法 | 按选项数据刷新按钮状态。Harmony 后置补丁通过 `_root.activeSelf` 确认当前状态，通过 `_friendshipCounselingCorrect` 读取标记组件 | `Bind`、`OnChoice` |
| `ὡὯὡὣὭὣὨὪὨὧὪ` | 全局 | 类 | 选项数据，取状态刷新方法的第一个参数 | `Bind`、`OnChoice` |
| `ὭὦὬὬὦὥὢὤὯὫὢ` | `StoryPopupUI` | 枚举 | 剧情类型，`VisualNovelTimelineOfFriendshipCounseling` 表示谈心 | `OnChoice` |
| `ὫὯὡὠὨὯὩὮὯὮὬ` | `ὡὯὡὣὭὣὨὪὨὧὪ` | 属性 | 当前选项所属剧情类型，仅处理谈心 | `OnChoice` |
| `ὦὧὨὡὬὬὢὡὨὤὦ` | `ὡὯὡὣὭὣὨὪὨὧὪ` | 属性 `int` | 选项在 `SelectDialogTable.DialogTextId` 中从 0 开始的原始索引，打乱显示顺序后仍保留 | `OnChoice` |
| `ὠὤὦὪὤὬὬὡὫὦὨ` | 全局 | 静态类 | 好感度默认配置缓存，使用游戏回放读取配置的入口 | `Show` |
| `ὥὢὩὩὬὧὨὠὢὪὨ` | `ὠὤὦὪὤὬὬὡὫὦὨ` | 静态属性 `FriendshipDefaultTable` | 读取 `CorrectSelectDialogIndex` 与选项原始索引比较 | `Show` |
