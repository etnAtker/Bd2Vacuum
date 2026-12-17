# 探针混淆名称与字段含义

[游戏版本适配 SOP](probe-adaptation.md) · [观测协议](protocol.md) · [开发指南](development.md)

适用客户端为 **1217**，探针 **0.5.2**，`Assembly-CSharp.dll` 的 MVID 为 `0a9e6471-5c6c-4d02-a085-17b591f519cc`。本文覆盖探针源码直接使用的 **184 个不同混淆名称**，其中 27 个字段名通过反射读取，2 个嵌套类型名用于识别移动确认回调。

## 查阅与维护

- 从异常或源码复制完整名称，在本文精确搜索。先看声明类型，再看探针读取方法。同名成员按声明类型分行，基类成员按实际声明位置登记。表中列出有代表性的读取入口。
- “反射字段”由 `GameReader.Field` 沿继承链查找。“反射静态字段”由 `OverwhelmPending` 读取。“回调类型”按 `Action.Target.GetType().Name` 匹配。其余成员由编译器绑定。
- 类型行标出外层类型或全局命名空间。混淆的数据类型可通过表中标注的返回值、集合元素或访问路径定位。中文含义描述探针使用的条件，不能据此推断游戏内所有用途。
- 首次使用、替换或移除混淆名称时，同步维护对应行。客户端更新时复核所属类型、赋值分支、取值单位及枚举含义，核对版本和 MVID。历史映射可从 Git 查阅。

[主线与战斗](#主线与战斗) · [装备制造与收藏](#装备制造与收藏) · [章节与奖励汇总](#章节与奖励汇总) · [地图布置与场景对象](#地图布置与场景对象) · [怪物与制伏结算](#怪物与制伏结算) · [出口与移动路径](#出口与移动路径) · [自用天赋与技能次数](#自用天赋与技能次数) · [地图预览与固定传送阵](#地图预览与固定传送阵) · [寻路目标与确认回调](#寻路目标与确认回调) · [列表与拖动](#列表与拖动)

## 主线与战斗

[GameReader.cs](../src/Bd2Vacuum.GameProbe/GameReader.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 探针方法 |
|---|---|---|---|---|
| `ὭὢὬὦὥὦὥὤὤὧὫ` | 全局 | 枚举 | 任务类别。传入 `Main` 读取当前主线 | `ReadQuest` |
| `ὧὡὨὣὮὪὧὧὩὪὫ` | `PackManager` | 属性 `int` | 当前章节 ID，用于查任务进度和校验角色实际所在章节 | `ReadQuest` |
| `ὡὨὠὤὮὨὦὢὩὫὫ` | 全局 | 类 | 章节任务进度查询，提供难度记录和任务条件判定 | `ReadQuest` |
| `ὣὬὦὥὤὨὩὩὭὧὠ` | `ὡὨὠὤὮὨὦὢὩὫὫ` | 方法 | 取指定章节 `QuestLevel` 最大的进度记录。没有当前主线时用于回退 | `ReadQuest` |
| `ὮὦὧὮὫὤὢὮὡὯὪ` | `ὡὨὠὤὮὨὦὢὩὫὫ` | 方法 | 按章节 ID 和当前任务的 `QuestLevel` 查进度，读取 `IsLevelComplete` | `ReadQuest` |
| `ὠὢὩὮὮὮὭὥὤὫὭ` | 全局 | 类 | 任务定义查询 | `ReadQuest` |
| `ὥὮὨὪὨὮὫὬὥὯὥ` | `ὠὢὩὮὮὮὭὥὤὫὭ` | 方法 | 按任务 ID 查任务定义，定位当前任务的条件类型 | `ReadQuest` |
| `ὫὫὯὬὠὫὣὪὣὮὯ` | 任务定义 DTO | 字段 `int` | 任务条件类型编号，转为 `Define_QuestConditionType` 得到 `Kind` | `ReadQuest` |
| `ὠὪὬὬὡὬὭὩὢὠὥ` | `QuicklyQuestUI` | 反射字段 `bool` | 快速探索自动推进协程正在处理任务与奖励。为真时屏蔽快速探索操作 | `ReadQuicklyQuest` |
| `ὭὩὬὯὪὬὮὪὪὢὤ` | `QuicklyQuestUI` | 属性 `int` | 快速探索界面当前索引，传给 `GetQuestDtoByIndex` | `ReadQuicklyQuest` |
| `ὢὩὠὡὭὢὠὤὣὭὯ` | GetQuestDtoByIndex 返回值 | 字段 `int` | 快速探索选中任务的 ID，写入 `SelectedQuestId` | `ReadQuicklyQuest` |
| `ὯὡὤὦὯὥὬὤὯὥὭ` | `QuicklyQuestUI` | 属性 `Define_Difficulty` | 快速探索页面显示的难度，独立于主线业务进度 | `ReadQuicklyQuest` |
| `ὦὣὨὬὯὭὭὦὧὢὡ` | `BattlePlayManager` | 静态属性 `BattlePlayManager` | 当前战斗管理器实例 | `ReadBattle` |
| `ὣὬὥὪὠὥὤὣὤὬὤ` | `BattlePlayManager` | 属性 `bool` | 战斗流程处于活动状态。为真时才继续读取自动战斗、结束状态和结果 | `ReadBattle` |

## 装备制造与收藏

[GameReader.Equipment.cs](../src/Bd2Vacuum.GameProbe/GameReader.Equipment.cs) · [控件可用性检查](../src/Bd2Vacuum.GameProbe/GameReader.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 探针方法 |
|---|---|---|---|---|
| `ὭὫὤὧὢὨὧὣὢὩὭ` | 全局 | 类 | 装备制造列表的配方数据类型。用它筛出绑定配方的槽位，并读取详情选中的配方 | `RecipeSlots` |
| `ὡὩὦὤὭὩὠὢὢὣὣ` | `CraftLoopScrollItem` | 属性 | 制造槽位当前绑定的数据。先判断为装备配方类型，再读取配方 ID | `RecipeSlots` |
| `ὤὮὫὬὬὪὪὮὪὤὨ` | `ὭὫὤὧὢὨὧὣὢὩὭ` | 字段 `int` | 配方表 ID。用于匹配列表、详情和 `craft.recipe:` 控件，不能用产物装备 ID 替代 | `ResolveCraft` |
| `ὢὭὫὧὯὨὩὬὣὧὠ` | `EquipmentMakingUI` | 反射字段 `bool` | 详情页制造处理中。为真时计入 `Busy` 并禁止点击制造 | `ReadEquipmentCrafting` |
| `ὡὫὢὬὪὮὥὬὣὡὩ` | `CraftSelectUI` | 反射字段 `CharDBInfo` | 制造列表页选中的角色，沿 `EquipmentMakingSelectUI` 的基类读取 | `ReadEquipmentCrafting` |
| `ὡὫὢὬὪὮὥὬὣὡὩ` | `EquipmentMakingUI` | 反射字段 `CharDBInfo` | 制造详情页当前角色。详情可见时优先使用，读取角色 ID 和天赋等级 | `ReadEquipmentCrafting` |
| `ὨὫὮὤὯὫὬὩὭὪὥ` | `EquipmentMakingUI` | 反射字段 | 详情页选中的配方对象，用于取得 `SelectedRecipeId` | `ReadEquipmentCrafting` |
| `ὠὫὪὥὧὧὦὦὪὠὨ` | 全局 | 类 | 制造流程状态的访问入口 | `ReadEquipmentCrafting` |
| `ὪὦὦὥὮὤὪὠὫὯὫ` | `ὠὫὪὥὧὧὦὦὪὠὨ` | 静态属性 | 共享制造状态对象 | `ReadEquipmentCrafting` |
| `ὠὥὯὩὬὠὫὦὡὪὢ` | 共享制造状态 | 字段 `bool` | 制造请求处理标志。为真或制造详情页忙碌时，探针报告 `Busy` | `ReadEquipmentCrafting` |
| `ὬὥὥὫὢὣὮὢὡὨὭ` | 全局 | 类 | 玩家数据访问入口，地图代码使用别名 `PlayerData` | `AccountDataReady` |
| `ὮὬὩὠὩὥὫὢὤὡὠ` | `ὬὥὥὫὢὣὮὢὡὨὭ` | 静态属性 `UserDBInfo` | 当前账号的 `UserDBInfo`。判定数据就绪，并读取天赋药、装备容量和金币 | `AccountDataReady` |
| `ὤὪὭὮὢὩὩὢὤὢὪ` | 全局 | 枚举 | 数据表所属库，包括 `DB_COMMON`、`DB_PACK` 和 `DB_FILED_OBJECT_SCENE` | `ReadEquipmentCollection` |
| `ὭὩὪὮὧὢὡὫὯὩὬ` | 全局 | 类 | 游戏管理器访问入口 | `ReadEquipmentCollection` |
| `ὠὧὣὢὣὠὮὮὦὯὬ` | `ὭὩὪὮὧὢὡὫὯὩὬ` | 静态属性 `CensorshipManager` | 可见性管理器。调用 `IsCensorship` 排除暂不可见的收藏条目 | `ReadEquipmentCollection` |
| `ὦὠὢὥὥὣὪὫὡὡὮ` | 全局 | 类 | 本地化文本查询 | `ReadEquipmentCollection` |
| `ὬὯὯὥὠὬὠὠὢὠὬ` | `ὦὠὢὥὥὣὪὫὡὡὮ` | 方法 | 用名称文本 ID 解析装备、材料、角色、章节及地图的名称 | `ReadEquipmentCollection` |
| `ὪὩὠὢὫὧὠὮὬὢὢ` | 全局 | 类 | 珍藏集记录查询 | `ReadEquipmentCollection` |
| `ὣὢὭὬὬὣὤὤὨὨὦ` | `ὪὩὠὢὫὧὠὮὬὢὢ` | 方法 | 按珍藏集分类和条目 ID 判断是否已有收藏记录 | `ReadEquipmentCollection` |
| `ὫὨὪὢὬὡὧὭὪὬὢ` | 全局 | 枚举 | 珍藏集分类。装备条目取 `Equipment` | `ReadEquipmentCollection` |
| `ὪὧὥὭὪὪὠὥὡὯὪ` | 全局 | 枚举 | 物品及货币类别，区分装备产物、资源材料、天赋药和金币。移动代码使用别名 `Currency` | `ReadEquipmentCrafting` |
| `ὫὡὩὤὭὠὦὯὦὤὠ` | 全局 | 类 | 角色表查询和章节内的角色限制判定 | `ReadEquipmentCrafting` |
| `ὩὠὩὢὫὠὡὠὥὨὦ` | `ὫὡὩὤὭὠὦὯὦὤὠ` | 方法 | 用角色 ID 查 `CharTable`，取得天赋 ID、角色名及临时角色限制 | `ReadEquipmentCrafting` |
| `ὧὣὭὧὥὪὣὬὡὪὧ` | 全局 | 类 | 天赋与技能表查询，地图代码使用别名 `TalentData` | `ReadEquipmentCrafting` |
| `ὮὨὨὧὯὭὢὬὭὯὫ` | `ὧὣὭὧὥὪὣὬὡὪὧ` | 方法 | 按天赋 ID 查 `TalentTable`，取得技能组、类别和禁用章节 | `ReadEquipmentCrafting` |
| `ὤὪὬὬὤὯὮὤὦὣὠ` | `ὬὥὥὫὢὣὮὢὡὨὭ` | 方法 | 按物品类型、物品 ID 和库存来源汇总持有量 | `ReadEquipmentCrafting` |
| `ὫὭὤὭὤὥὡὭὫὯὨ` | 全局 | 枚举 | 库存来源。制造材料使用 `Inven` | `ReadEquipmentCrafting` |
| `ὥὣὢὫὠὫὭὬὩὥὭ` | `ὦὠὢὥὥὣὪὫὡὡὮ` | 方法 | 按 `ItemNameLocalTextId` 读取公共本地化文本，用作配方名称 | `ReadEquipmentCrafting` |
| `ὡὪὥὧὪὯὤὣὪὢὮ` | `ὧὣὭὧὥὪὣὬὡὪὧ` | 方法 | 按技能组和等级查 `TalentSkillTable`。制作用配方要求等级，地图用角色当前等级 | `ReadEquipmentCrafting` |
| `ὥὢὢὥὪὫὪὤὪὥὨ` | 全局 | 类 | 物品显示名查询 | `ReadEquipmentCrafting` |
| `ὨὪὢὪὯὩὮὪὤὪὫ` | `ὥὢὢὥὪὫὪὤὪὥὨ` | 方法 | 按物品类型和 ID 解析名字。传 `Catalyst` 和 0 读取天赋药名称，忽略输出文本 ID | `ReadEquipmentCrafting` |
| `ὬὬὣὥὡὭὦὩὠὤὨ` | 全局 | 类 | 装备库存数据入口 | `ReadEquipmentCrafting` |
| `ὫὩὣὣὤὪὪὥὯὭὨ` | `ὬὬὣὥὡὭὦὩὠὤὨ` | 静态属性 `EquipDBInfo[]` | 已持有装备数组，长度为 `EquipmentCount`，用于确认制造增量 | `ReadEquipmentCrafting` |

## 章节与奖励汇总

[GameReader.MapResource.cs](../src/Bd2Vacuum.GameProbe/GameReader.MapResource.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 探针方法 |
|---|---|---|---|---|
| `ὦὣὨὬὯὭὭὦὧὢὡ` | `GameFieldManager` | 静态属性 `GameFieldManager` | 当前场景管理器实例 | `ReadMapResource` |
| `ὦὫὦὤὫὦὪὥὮὤὭ` | `PackManager` | 属性 `PackTable` | 当前章节的 `PackTable`，用于核对章节、天赋限制和传送价格 | `ReadMapResource` |
| `ὧὢὠὡὩὯὥὤὣὭὭ` | `ὬὥὥὫὢὣὮὢὡὨὭ` | 方法 | 按章节 ID 查玩家的 `PackDBInfo`，排除没有记录的章节 | `ReadMapResource` |
| `ὭὭὬὣὠὡὯὢὭὠὬ` | `GameFieldManager` | 属性 `PlayerController` | 当前玩家控制器，提供移动、导航和动画状态 | `ReadMapResource` |
| `ὯὢὯὤὨὣὢὬὪὦὭ` | 全局 | 类 | 章节周奖励汇总缓存入口 | `ReadMapResource` |
| `ὮὬὮὨὯὭὧὫὢὠὧ` | `ὯὢὯὤὨὣὢὬὪὦὭ` | 静态属性 `bool` | 汇总缓存就绪标志。未就绪时不据此判断章节资源耗尽 | `ReadMapResource` |
| `ὧὡὬὦὥὯὢὬὧὮὠ` | 全局 | 类 | 章节配置表入口 | `ReadMapResource` |
| `ὫὭὦὮὣὨὤὩὬὢὩ` | `ὧὡὬὦὥὯὢὬὧὮὠ` | 静态属性 `List<PackTable>` | 章节表行集合，按开放状态、分类、隐藏标记和活动日程筛选 | `ReadMapResource` |
| `ὩὬὦὬὧὬὪὣὤὭὪ` | `PackListUI` | 枚举 | 章节分类标签，包括主线、大师、角色、活动和最近 | `ReadMapResource` |
| `ὫὯὥὧὡὢὠὯὤὢὤ` | 全局 | 类 | 活动日程查询 | `ReadMapResource` |
| `ὬὮὮὨὪὫὠὩὮὩὦ` | `ὫὯὥὧὡὢὠὯὤὢὤ` | 方法 | 按 `EventPack` 和章节 ID 读取活动截止时间，按整秒判定有效期 | `ReadMapResource` |
| `ὦὨὦὬὣὦὣὠὥὩὣ` | `ὯὢὯὤὨὣὢὬὪὦὭ` | 方法 | 按章节 ID 尝试取出周奖励汇总，成功时通过输出参数返回 | `ReadMapResource` |
| `ὬὬὬὧὠὩὢὦὢὬὨ` | 章节奖励汇总 | 字段 | 章节汇总中的奖励物统计 | `ReadMapResource` |
| `ὠὭὨὮὪὥὤὩὫὣὨ` | 奖励物统计 | 字段 `int` | 奖励物统计的剩余数，写入 `Boxes` | `ReadMapResource` |
| `ὮὥὣὦὢὨὯὬὤὫὫ` | 章节奖励汇总 | 字段 | 章节汇总中的怪物统计 | `ReadMapResource` |
| `ὭὧὢὪὨὭὪὬὦὥὯ` | 怪物统计 | 字段 `int` | 怪物统计中的剩余数，写入 `Monsters`。召集目标需另查场景怪物 | `ReadMapResource` |
| `ὪὭὮὮὯὪὩὤὩὥὩ` | `PackListUI` | 反射字段 | 章节列表当前选中的分类，按 `PackListUI` 的标签枚举解释 | `ReadMapResource` |
| `ὧὨὡὡὥὣὬὯὥὠὮ` | `PackInfoUI` | 反射字段 `PackTable` | 章节详情页绑定的章节表行，用于确定领取目标 | `MapControls` |
| `ὤὤὨὯὮὠὥὣὡὥὠ` | `PackInfoUI` | 反射字段 `List<ItemDBInfo>` | 详情页绑定的奖励物品列表，非空时以条目数构造 `map.dock` 目标 | `MapControls` |
| `ὧὧὫὨὭὥὭὠὢὫὨ` | `PackListLoopScrollItem` | 属性 `PackTable` | 章节卡片当前绑定的章节表行，取 ID 构造 `map.pack` 目标 | `MapControls` |

## 地图布置与场景对象

[GameReader.MapObjects.cs](../src/Bd2Vacuum.GameProbe/GameReader.MapObjects.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 探针方法 |
|---|---|---|---|---|
| `ὨὨὫὢὨὯὠὥὯὯὢ` | `FieldRewardObjectController` | 枚举 | 奖励物类别，别名 `BoxType`。只统计普通箱和隐藏箱 | `LoadMapObjects` |
| `ὧὨὥὫὧὫὨὫὠὠὦ` | 全局 | 类 | 场景动态记录，别名 `FieldData`。提供怪物刷新、奖励已取集合与制伏队列 | `AvailableMonsters` |
| `ὤὧὭὥὫὬὫὡὧὧὮ` | 全局 | 枚举 | 场景对象类别，别名 `FieldObjectType`。区分出口、固定阵、怪物和 NPC | `LoadMapObjects` |
| `ὥὢὠὠὥὨὩὢὤὦὮ` | 全局 | 类 | 固定传送阵表查询 | `LoadMapObjects` |
| `ὢὠὯὧὯὯὡὢὩὦὣ` | `ὥὢὠὠὥὨὩὢὤὦὮ` | 方法 | 判断章节库中是否存在非空的 `FieldWaypointTable` | `LoadMapObjects` |
| `ὣὡὧὠὩὠὭὦὫὦὠ` | 全局 | 类 | 狩猎场地图查询 | `LoadMapObjects` |
| `ὧὭὥὥὬὧὦὡὭὡὠ` | `ὣὡὧὠὩὠὭὦὫὦὠ` | 方法 | 按地图 ID 判断是否为狩猎图，影响收取目标、通行和离开按钮 | `LoadMapObjects` |
| `ὦὢὮὮὦὪὩὪὢὠὨ` | 全局 | 类 | 场景布置查询 | `LoadMapObjects` |
| `ὦὣὩὣὥὣὬὯὭὣὣ` | `ὦὢὮὮὦὪὩὪὢὠὨ` | 方法 | 按章节 ID 和场景路径取场景对象列表，用于估算尚未进入的地图 | `LoadMapObjects` |
| `ὭὬὧὭὢὣὤὮὮὧὪ` | 场景布置项 | 字段 | 布置对象的类别，用于筛选出口和固定阵 | `LoadMapObjects` |
| `ὤὨὣὣὫὭὯὢὭὨὯ` | 场景布置项 | 字段 `int` | 场景布置对应的对象表 ID，与对象类别共同标识坐标 | `LoadMapObjects` |
| `ὢὬὡὦὫὠὫὠὨὤὯ` | 场景布置项 | 属性 `Vector3` | 场景布置坐标，取 X、Z 分量计算平面距离 | `LoadMapObjects` |
| `ὢὦὫὦὧὨὤὦὢὤὬ` | 奖励组汇总项 | 字段 `int` | 奖励组的箱子类别，按 `BoxType` 解释 | `LoadMapObjects` |
| `ὣὯὭὪὫὫὮὮὨὩὪ` | 奖励组汇总项 | 字段 `int` | 奖励组 ID，关联玩家的已取记录 | `LoadMapObjects` |
| `ὦὬὥὥὪὥὦὭὪὧὪ` | 奖励组汇总项 | 字段 `int` | 该组奖励总数，扣除已取数得到剩余数量 | `LoadMapObjects` |
| `ὪὢὯὦὦὤὯὢὦὤὫ` | `GameFieldManager` | 属性 `bool` | 场景加载完成标志。切图时清除，为假时停止读取场景目标和方向键移动 | `ReadMapObjects` |
| `ὬὩὤὦὧὬὥὤὨὭὦ` | `GameFieldManager` | 属性 `MapTable` | 角色实际所在地图的 `MapTable`，用于核对章节和地图 ID，独立于预览页 | `ReadMapObjects` |
| `ὤὮὫὧὨὢὭὡὣὨὤ` | `GameFieldManager` | 属性 `List<FieldRewardObjectController>` | 当前场景的奖励物控制器列表，统计激活的普通箱与隐藏箱 | `ReadMapObjects` |
| `ὢὡὧὤὫὪὪὧὥὬὦ` | `GameFieldManager` | 属性 `List<FieldMonsterController>` | 当前场景的怪物控制器列表，用于统计可召集和可制伏目标 | `ReadMapObjects` |
| `ὪὦὪὤὮὫὦὭὮὠὦ` | `ὧὨὥὫὧὫὨὫὠὠὦ` | 方法 | 按章节和组 ID 判断是否已有奖励领取记录，避免查询时创建集合 | `ReadMapObjects` |
| `ὢὫὡὠὦὢὩὤὯὫὦ` | `ὧὨὥὫὧὫὨὫὠὠὦ` | 方法 | 取该组已领取对象集合，读取 `Count`，只在记录存在时调用 | `ReadMapObjects` |
| `ὪὣὭὥὩὭὫὥὩὪὧ` | `FieldRewardObjectController` | 属性 | 奖励物控制器绑定的奖励对象数据，属性与返回类型同名 | `ReadMapObjects` |
| `ὯὮὠὥὠὦὢὯὮὫὠ` | `ὪὣὭὥὩὭὫὥὩὪὧ` | 字段 `int` | 奖励对象类别，按 `BoxType` 判断普通箱或隐藏箱 | `ReadMapObjects` |

## 怪物与制伏结算

[GameReader.MapObjects.cs](../src/Bd2Vacuum.GameProbe/GameReader.MapObjects.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 探针方法 |
|---|---|---|---|---|
| `ὦὢὮὨὧὡὦὡὩὫὦ` | `ὧὨὥὫὧὫὨὫὠὠὦ` | 方法 | 按怪物 ID 查 `MonsterDBInfo`，读取激活标志和刷新时间 | `AvailableMonsters` |
| `ὢὩὬὣὦὫὢὠὮὯὭ` | `ὧὨὥὫὧὫὨὫὠὠὦ` | 方法 | 取怪物下次刷新时间（毫秒）。记录缺失时，只有刷新时间晚于当前时间才可排除该怪物 | `AvailableMonsters` |
| `ὡὫὥὥὥὬὪὦὮὭὯ` | `FieldMonsterController` | 属性 `int` | 场景怪物 ID，关联怪物动态记录和刷新时间 | `ReadMapObjects` |
| `ὪὨὤὨὡὫὮὫὡὣὤ` | `FieldMonsterController` | 属性 | 怪物控制器绑定的怪物定义 | `ReadMapObjects` |
| `ὯὮὠὥὠὦὢὯὮὫὠ` | 怪物定义 | 字段 `int` | 怪物类别，按 `Define_MonsterType` 区分奖励怪、冲撞怪和追逐怪 | `ReadMapObjects` |
| `ὦὮὨὩὠὥὯὨὨὯὧ` | `FieldMonsterController` | 属性 `bool` | 活动刷怪流程接管并移除场景怪物时置真。探针排除带此标志的召集目标 | `ReadMapObjects` |
| `ὩὭὪὩὦὩὮὬὧὭὪ` | 怪物定义 | 字段 `int` | 怪物刷新配置 ID（`RegenId`），大于零才纳入制伏候选 | `ReadMapObjects` |
| `ὩὨὯὠὯὦὮὡὫὮὥ` | `FieldMonsterController` | 属性 `bool` | 遭遇或移除处理时置真。探针在该标志为真时排除制伏目标 | `ReadMapObjects` |
| `ὠὤὦὠὢὣὯὦὭὮὬ` | `FieldObjectBase` | 反射字段 `bool` | 场景对象就绪条件之一。初始化时清零，在触发后续初始化回调前置真 | `ReadMapObjects` |
| `ὭὪὤὣὠὬὥὠὢὨὨ` | `FieldObjectBase` | 反射字段 `bool` | 场景对象就绪条件之二。初始化回调中置真，两个条件同时为真才统计可制伏目标 | `ReadMapObjects` |
| `ὡὫὠὭὨὢὯὡὥὦὭ` | 全局 | 结构体 | 制伏队列的元素类型。探针只检查队列是否为空 | `OverwhelmPending` |
| `ὯὮὮὠὠὢὣὡὢὥὭ` | `ὧὨὥὫὧὫὨὫὠὠὦ` | 反射静态字段 `Queue<T>` | 制伏待提交队列。请求开始时逐项出队并转入等待结果队列 | `ReadMapObjects` |
| `ὭὣὢὥὤὬὮὩὢὯὦ` | `ὧὨὥὫὧὫὨὫὠὠὦ` | 反射静态字段 `Queue<T>` | 制伏等待结果队列。提交后保留至结算处理，任一队列非空时均报告忙碌 | `ReadMapObjects` |

## 出口与移动路径

[GameReader.MapRoutes.cs](../src/Bd2Vacuum.GameProbe/GameReader.MapRoutes.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 探针方法 |
|---|---|---|---|---|
| `ὣὩὧὡὣὭὣὡὨὭὢ` | `ὡὨὠὤὮὨὦὢὩὫὫ` | 方法 | 按当前章节和任务进度判断指定任务条件是否达成，用于出口显示、目的地切换和阵点启用 | `GateDestination` |
| `ὦὨὯὢὨὯὣὫὯὨὪ` | 全局 | 类 | 地图配置表查询 | `GateDestination` |
| `ὭὭὯὠὦὭὯὦὯὮὯ` | `ὦὨὯὢὨὯὣὫὯὨὪ` | 方法 | 按地图 ID 取 `MapTable`，校验目的地图的 `MapType` | `GateDestination` |
| `ὡὦὭὠὩὦὠὪὧὩὭ` | `ὬὥὥὫὢὣὮὢὡὨὭ` | 方法 | 玩家收集记录字典，按出口要求的 `EnableCollectionId` 检查解锁条件 | `GateDestination` |
| `ὤὨὣὣὫὭὯὢὭὨὯ` | `FieldObjectBase` | 属性 `int` | 场景实例的对象表 ID，用于核对出口或固定阵与表项是否一致 | `ActiveGate` |
| `ὡὦὣὫὯὦὪὮὣὡὢ` | `GameFieldManager` | 属性 `List<GateSpotData>` | 当前场景的出口实例列表 | `ActiveGate` |
| `ὤὬὬὭὪὠὨὦὠὪὤ` | `GateSpotData` | 属性 `Collider` | 出口碰撞体。必须存在且启用，场景对象也须激活 | `ActiveGate` |
| `ὪὦὤὭὢὯὣὭὫὬὬ` | `GateSpotData` | 属性 | 出口绑定的配置数据，确认目的地前要求存在 | `ActiveGate` |
| `ὢὯὤὥὡὮὬὬὩὨὣ` | `GateSpotData` | 属性 `int` | 按当前任务进度解析的出口目的地图 ID，须与规划结果一致 | `ActiveGate` |
| `ὦὦὫὪὮὬὭὥὢὡὭ` | `PlayerController` | 属性 `PlayerMoveController` | 玩家移动控制器，提供速度和导航代理 | `ReadRoutes` |
| `ὯὥὮὢὥὯὢὨὭὪὧ` | `MoveController` | 属性 `double` | 移动控制器的速度值，大于零时作为当前地图的移动速度 | `ReadRoutes` |
| `ὣὧὬὨὡὡὩὨὪὠὥ` | `ὬὥὥὫὢὣὮὢὡὨὭ` | 方法 | 判断固定阵 ID 是否已在玩家的解锁集合内 | `ReadRoutes` |
| `ὫὥὯὬὪὣὪὭὮὥὮ` | `FieldObjectBase` | 属性 `Vector3` | 场景对象的世界坐标，用于测量到出口或固定阵的路径 | `ReadRoutes` |
| `ὪὫὯὮὣὢὬὢὬὦὫ` | `GateSpotData` | 属性 `GateSpotData.Data` | 按任务进度选择出口落点数据。仅在非随机出生时读取 `movePlayerPosition` | `ReadRoutes` |
| `ὦὠὦὨὩὬὡὬὢὯὯ` | 全局 | 类 | 地图图标配置查询 | `ReadRoutes` |
| `ὫὮὣὯὬὣὠὢὤὫὣ` | `ὦὠὦὨὩὬὡὬὢὯὯ` | 方法 | 按对象 ID 与类别检查是否存在图标配置 | `ReadRoutes` |
| `ὠὪὮὧὨὮὨὦὫὫὡ` | `ὦὠὦὨὩὬὡὬὢὯὯ` | 方法 | 按对象 ID 与类别读取 `MapUiObjectTable`，校验自动移动资格及内部 NPC | `ReadRoutes` |
| `ὭὢὮὡὬὢὨὧὥὢὦ` | `MoveController` | 属性 `NavMeshAgent` | 移动控制器的 `NavMeshAgent`，用于读取可通行区域和身高 | `MeasureWalk` |
| `ὨὡὨὩὪὩὦὯὣὩὣ` | 全局 | 类 | 游戏界面栈访问入口 | `StepReady` |
| `ὡὣὩὫὮὢὥὦὩὥὣ` | `ὨὡὨὩὪὩὦὯὣὩὣ` | 静态属性 `UIBase` | 当前界面。仅在 `GameFieldDefaultUI` 时允许执行方向键短按 | `StepReady` |
| `ὦὨὤὧὦὯὪὮὪὮὯ` | `QuestNavigationManager` | 属性 `bool` | 是否处于寻路中，决定停止按钮是否可用，并阻止短按与寻路同时执行 | `StepReady` |

## 自用天赋与技能次数

[GameReader.MapTalents.cs](../src/Bd2Vacuum.GameProbe/GameReader.MapTalents.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 探针方法 |
|---|---|---|---|---|
| `ὨὢὠὣὢὫὨὣὦὫὫ` | `gamfs.Thread.TimerManager` | 反射字段 `DateTime` | 最近一次同步的服务器时间，叠加 `LastServerUpdateTime()` 取得当前毫秒时间 | `MapServerMilliseconds` |
| `ὡὧὬὮὤὥὣὨὭὫὨ` | `QuickMenuUI` | 属性 `bool` | 菜单属于 `Self` 模式，自用天赋入口要求为真 | `IsSelfTalentMenu` |
| `ὢὩὭὥὢὫὠὬὡὥὣ` | `QuickMenuUI` | 属性 `bool` | 快捷栏设置模式，由 `SetQuickSlotSetting` 写入。为真时不提供施放入口 | `IsSelfTalentMenu` |
| `ὦὢὭὮὢὪὤὯὠὧὡ` | `QuickMenuUI` | 属性 `NPCController` | 当前交互 NPC。自用菜单要求为空 | `IsSelfTalentMenu` |
| `ὮὨὪὩὡὧὮὩὤὧὧ` | `QuickMenuUI` | 属性 `FieldResearchObjectController` | 当前交互的调查对象。自用菜单要求为空 | `IsSelfTalentMenu` |
| `ὦὣὨὬὯὭὭὦὧὢὡ` | `TalentSkillManager` | 静态属性 `TalentSkillManager` | 当前天赋技能管理器实例 | `ReadTalents` |
| `ὢὣὨὫὤὪὩὦὧὮὦ` | 全局 | 枚举 | 天赋类别，别名 `TalentKind`。数值传给桌面端，需与 `MapResourcePlanner` 一致 | `ReadTalents` |
| `ὬὬὤὠὫὬὦὤὪὡὯ` | 全局 | 类 | 技能使用记录，别名 `TalentUsage` | `ReadTalents` |
| `ὬὤὨὡὡὫὠὣὧὤὠ` | `ὬὥὥὫὢὣὮὢὡὨὭ` | 方法 | 按角色库存索引查 `Proto.Net.CharDBInfo` 的只读字典，从角色记录读取 ID、天赋等阶 `TalentLevel` 和累计经验 `TalentExp` | `ReadTalents` |
| `ὡὩὪὪὫὭὪὫὯὧὡ` | `ὧὣὭὧὥὪὣὬὡὪὧ` | 静态方法 | 按 `CharTable.TalentId` 查 `List<TalentGrowthTable>`。从累计经验中扣除 `Id` 小于当前等阶的各行 `NeedExp`，以当前等阶行的 `NeedExp` 作为本阶升阶所需经验 | `ReadTalentExperience` |
| `ὣὮὨὨὣὥὢὪὡὯὧ` | `QuickMenuUI` | 属性 `bool` | 菜单协程正在等待镜头移动或布置交互菜单，期间暂停操作 | `ReadTalents` |
| `ὭὤὡὧὡὩὦὨὧὣὪ` | `QuickMenuUI` | 属性 `bool` | 技能流程锁定菜单的标志。`SpellControl` 分支置真，菜单重置时清除 | `ReadTalents` |
| `ὪὬὣὥὢὣὡὤὥὧὠ` | TalentSkills 元素 | 字段 `long` | 天赋列表项绑定的角色库存索引，用来查角色记录 | `ReadTalents` |
| `ὬὢὦὬὩὣὪὥὣὬὯ` | `FieldCharacterController` | 属性 `CharacterAnimationController` | 角色动画控制器，提供天赋动画状态 | `ReadTalents` |
| `ὬὠὯὧὭὤὥὥὬὬὪ` | `TalentSkillManager` | 属性 `bool` | 场景天赋正在使用，`ResetUsingFieldTalentSkill` 可清除此标志 | `ReadTalents` |
| `ὫὫὩὮὬὨὦὫὮὬὠ` | `ὬὬὤὠὫὬὦὤὪὡὯ` | 静态属性 `bool` | 技能使用请求处理中，防止在请求尚未结束时再次施放 | `ReadTalents` |
| `ὮὫὫὤὥὪὪὠὮὪὮ` | `CharacterAnimationController` | 属性 `bool` | 当前动画状态是否匹配 `TalentSkill` | `ReadTalents` |
| `ὢὮὦὩὭὬὤὦὡὫὬ` | `ὬὬὤὠὫὬὦὤὪὡὯ` | 方法 | 按技能组取得效果结束时间（毫秒），无记录返回 0，用于探查可用性 | `ReadTalents` |
| `ὭὣὪὥὢὥὣὪὪὪὯ` | `ὫὡὩὤὭὠὦὯὦὤὠ` | 方法 | 角色是否受当前章节限制或位于禁用名单。为真时不能使用天赋 | `ReadTalents` |
| `ὠὦὤὫὫὨὩὥὭὬὡ` | 全局 | 类 | 当前活动场景类别查询 | `ReadTalents` |
| `ὣὪὪὦὡὠὮὡὯὩὨ` | `ὠὦὤὫὫὨὩὥὭὬὡ` | 方法 | 判断是否处于 `EventHub` 或 `MiniEventHub`，这些场景需要校验技能允许列表 | `ReadTalents` |
| `ὯὦὥὭὠὣὠὩὯὭὧ` | 全局 | 类 | 场景任务规则配置入口 | `ReadTalents` |
| `ὭὯὬὫὬὥὤὮὠὡὮ` | `ὯὦὥὭὠὣὠὩὯὭὧ` | 静态属性 `IList<int>` | `FieldQuestUsableTalentSkill` 允许的天赋类别编号列表 | `ReadTalents` |
| `ὯὫὮὣὮὩὧὮὥὫὬ` | `ὬὬὤὠὫὬὦὤὪὡὯ` | 方法 | 按技能组取 `UseCount`，无记录返回 0，用于计算受限天赋的剩余次数 | `ReadTalents` |
| `ὩὦὢὨὣὠὪὣὬὥὪ` | `QuickMenuTalentSkillLoopScrollItem` | 属性 `long` | 已渲染天赋槽位的角色库存索引，须与当前列表索引指向的记录一致 | `TalentControls` |
| `ὥὤὫὡὡὮὫὮὥὬὯ` | `QuickMenuTalentSkillLoopScrollItem` | 属性 | 槽位绑定的天赋类别，区分可施放入口和只用于定位的槽位 | `TalentControls` |

## 地图预览与固定传送阵

[GameReader.MapTravel.cs](../src/Bd2Vacuum.GameProbe/GameReader.MapTravel.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 探针方法 |
|---|---|---|---|---|
| `ὭὬὭὨὧὠὠὯὣὠὣ` | `WayPointUI` | 属性 `long` | `SetWayPointTalentSkillData` 写入的天赋参数。大于零时为临时传送门模式，禁止按固定阵操作 | `ReadTravel` |
| `ὩὫὩὣὩὨὨὧὥὯὧ` | `WayPointUI` | 反射字段 `List<int>` | 传送阵界面禁用的地图 ID 列表，翻页和选择落点时都要排除 | `ReadTravel` |
| `ὬὦὦὩὣὤὢὥὫὡὣ` | `FieldObjectBase` | 属性 `int` | 场景对象的任务条件 ID。固定阵要求无条件或已满足任务条件 | `UsableStation` |
| `ὯὮὣὥὧὠὭὡὦὯὤ` | `GameFieldDefaultUI` | 属性 `InteractionButtonInfo` | 场景主界面的交互按钮绑定信息 | `TravelControls` |
| `ὧὬὥὧὭὥὣὭὤὦὧ` | `gamfs.GameFieldDefaultUI.InteractionButtonInfo` | 反射字段 `UnityEngine.Object` | 交互按钮当前绑定的 Unity 对象，必须是本图可用的固定阵控制器 | `TravelControls` |
| `ὢὡὠὣὣὫὤὬὢὥὤ` | `FieldMiniMap` | 方法 | 向前查找可预览地图的 ID，无可用页返回 0 | `TravelControls` |
| `ὫὭὦὠὨὪὢὣὧὦὧ` | `FieldMiniMap` | 方法 | 向后查找可预览地图的 ID，无可用页返回 0 | `TravelControls` |
| `ὡὩὠὠὦὥὩὯὧὤὬ` | `WayPointUI` | 反射字段 `WayPointController` | 固定阵窗口绑定的来源阵点控制器，须与当前场景实例匹配 | `TravelControls` |
| `ὡὢὪὦὬὡὪὢὢὣὡ` | `WayPointUI` | 反射字段 `int` | 来源阵点 ID，须与来源控制器的对象表 ID 一致 | `TravelControls` |
| `ὩὧὨὧὩὦὭὡὠὮὢ` | `FieldMinimapInteractableWayPointIcon` | 反射字段 `int` | 可交互阵点图标对应的阵点 ID，反查所在地图并核对预览页 | `TravelControls` |
| `ὥὯὡὤὨὥὨὤὯὡὭ` | `ὥὢὠὠὥὨὩὢὤὦὮ` | 方法 | 按固定阵 ID 取阵点配置 | `WaypointMap` |
| `ὭὠὫὡὫὬὦὭὨὣὦ` | 阵点配置 | 字段 `int` | 阵点所在地图 ID，来自 `FieldWaypointTable.MapId` | `WaypointMap` |

## 寻路目标与确认回调

[GameReader.MapTravel.cs](../src/Bd2Vacuum.GameProbe/GameReader.MapTravel.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 探针方法 |
|---|---|---|---|---|
| `ὢὪὧὤὬὤὣὨὧὪὭ` | `QuestNavigationManager` | 反射字段 `bool` | 导航模式。`StartQuestNav` 置真，`StartFieldObjectNav` 置假。仅后者按场景对象定位停止按钮 | `TravelControls` |
| `ὫὮὡὢὦὠὥὠὤὠὫ` | `QuestNavigationManager` | 反射字段 | 场景对象寻路的目标类别 | `TravelControls` |
| `ὨὦὧὪὪὥὭὢὮὢὭ` | `QuestNavigationManager` | 反射字段 `int` | 场景对象寻路的目标 ID，与目标类别共同标识停止操作的对象 | `TravelControls` |
| `ὨὮὥὥὣὪὪὭὢὣὫ` | `MapUIAutoMoveList` | 反射字段 `List<MiniMapAutoMoveItem>` | 重叠图标展开后的移动条目列表 | `TravelControls` |
| `ὠὣὯὤὯὮὩὢὡὣὡ` | `MiniMapAutoMoveItem` | 反射字段 `bool` | 自动移动的特殊模式参数，参与 NPC 自动传送判断。为真时跳过该条目 | `TravelControls` |
| `ὮὢὡὮὯὧὯὭὩὨὭ` | `MiniMapAutoMoveItem` | 反射字段 `bool` | 自定义回调条目标志，由 `SetCustomItem` 置真。为真时跳过该条目 | `TravelControls` |
| `ὧὤὦὩὦὨὢὠὤὢὧ` | `MiniMapAutoMoveItem` | 反射字段 | 移动条目绑定的场景对象类别 | `TravelControls` |
| `ὤὤὬὭὮὡὯὭὠὤὡ` | `MiniMapAutoMoveItem` | 反射字段 `int` | 移动条目绑定的场景对象 ID | `TravelControls` |
| `ὧὡὣὦὬὤὠὩὪὦὭ` | `FieldMinimapObjectIcon` | 属性 `NonFieldObjectBase` | 图标绑定的非场景对象，非空时排除该图标 | `TravelControls` |
| `ὬὢὨὢὯὮὮὠὫὧὫ` | `FieldMinimapObjectIcon` | 属性 `FieldMinimapObjectIcon.AutoMoveIcon` | 图标的自动移动数据，从 `Dependency` 核对目标并定位点击根节点 | `TravelControls` |
| `ὥὤὨὣὨὠὬὭὭὣὧ` | `GameFieldManager` | 属性 `List<NonFieldObjectBase>` | 当前场景的非场景对象列表，检查是否存在与出口关联的对象 | `GateKey` |
| `ὧὣὡὪὠὮὪὨὫὪὨ` | `NonFieldObjectBase` | 属性 `int` | 非场景对象用于匹配出口的 ID，命中时不生成该出口的寻路目标 | `GateKey` |
| `ὤὯὭὠὦὫὪὦὢὥὮ` | 全局 | 类 | NPC 配置查询 | `WalkMap` |
| `ὢὠὪὢὩὧὤὥὣὥὯ` | `ὤὯὭὠὦὫὪὦὢὥὮ` | 方法 | 按 NPC ID 取 NPC 定义 | `WalkMap` |
| `ὭὠὧὧὦὡὫὮὪὧὠ` | NPC 定义 | 字段 `int` | NPC 所属章节 ID，排除跨章寻路 | `WalkMap` |
| `ὢὩὫὡὩὠὢὮὦὬὣ` | `ὬὥὥὫὢὣὮὢὡὨὭ` | 方法 | 按任务进度判断 NPC 是否满足可用条件 | `WalkMap` |
| `ὥὠὩὨὩὯὣὮὪὨὮ` | NPC 定义 | 字段 `int` | NPC 所在地图 ID，排除无效地图和狩猎图 | `WalkMap` |
| `ὭὭὦὢὥὠὠὢὥὪὡ` | `AutoMoveConfirmPopupUI` | 枚举 | 移动确认窗口的模式枚举，普通寻路取 `AutoMove` | `MoveDestination` |
| `ὨὦὫὣὦὠὦὠὥὮὠ` | `AutoMoveConfirmPopupUI` | 反射字段 | 当前弹窗模式，仅普通寻路允许解析移动目标 | `MoveDestination` |
| `ὢὦὯὨὮὣὦὫὫὪὪ` | `AutoMoveConfirmPopupUI` | 反射字段 `Action` | 确认回调。仅读取 `Action.Target` 捕获的对象类型和 ID，不执行回调 | `MoveDestination` |
| `ὭὢὯὢὩὥὦὥὠὢὮ` | `FieldMinimapObjectIcon` | 回调类型 | 直接点击地图图标时的确认回调闭包，捕获 `fieldObjectType` 和 `fieldObjectId` | `MoveDestination` |
| `ὭὮὨὫὯὣὩὦὭὩὨ` | `MiniMapAutoMoveItem` | 回调类型 | 点击重叠图标列表项时的确认回调闭包，捕获同一组目标字段 | `MoveDestination` |

## 列表与拖动

[GameReader.Scroll.cs](../src/Bd2Vacuum.GameProbe/GameReader.Scroll.cs) · [章节列表](../src/Bd2Vacuum.GameProbe/GameReader.MapResource.cs) · [天赋列表](../src/Bd2Vacuum.GameProbe/GameReader.MapTalents.cs)

| 混淆名称 | 声明类型或定位入口 | 种类 | 含义与使用条件 | 探针方法 |
|---|---|---|---|---|
| `ὯὡὣὩὧὮὣὭὥὣὨ` | `UnityEngine.UI.LoopScrollRectBase` | 属性 `bool` | 列表是否水平滚动。章节卡片与天赋列表各自读取 | `ReadMapResource` |
| `ὩὤὠὤὤὪὭὢὪὨὪ` | `IndexedToggleTabGroupComponent` | 属性 `IReadOnlyList<IndexedToggleTabComponent>` | 分类页签组件列表，用于逐项定位可见页签 | `MapControls` |
| `ὮὨὮὠὫὦὧὨὢὮὢ` | `IndexedToggleTabComponent` | 属性 `int` | 分类页签索引，构造 `map.tab` 目标 | `MapControls` |
| `ὮὨὮὠὫὦὧὨὢὮὢ` | `LoopScrollItemBase` | 属性 `int` | 天赋槽位在列表中的索引，用于复核复用条目绑定的角色 | `TalentControls` |
| `ὪὯὬὬὩὡὪὭὠὥὤ` | `IndexedToggleTabGroupComponent` | 属性 `BetterScrollRect` | 页签组的滚动容器，定位拖动区域并复核实际接收者 | `DragReceiver` |
| `ὫὠὩὤὭὯὣὧὢὠὡ` | `UnityEngine.UI.LoopScrollRectBase` | 属性 `RectTransform` | 循环滚动列表的视口矩形，计算可见区域中心和拖动范围 | `Viewport` |
