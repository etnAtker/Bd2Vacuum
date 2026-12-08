# 通信与任务配置

[返回 README](../README.md) · [使用指南](usage.md) · [开发与构建](development.md)

## 通信结构

游戏内探针提供本机命名管道 `bd2vacuum-{游戏进程 ID}`，允许一个客户端连接，双向传输 UTF-8 JSONL。桌面端订阅所需状态、运行任务状态机并发送模拟输入命令；探针在 Unity 主线程读取状态和执行输入。

每条消息包含 `version` 和 `type`。当前协议版本为 **2**，不兼容版本会拒绝连接。命令的 `id` 与对应 `result.id` 关联。

| `type` | 方向 | 内容 |
|---|---|---|
| `hello` | 探针 → 桌面端 | 探针版本、游戏程序集 MVID、进程 ID、Input System 版本 |
| `watch` | 桌面端 → 探针 | 订阅的数据组 `topics` 和控件标识 `targets` |
| `snapshot` | 探针 → 桌面端 | 当前完整观测 `state`，约每 100 毫秒发送一次 |
| `command` | 桌面端 → 探针 | `begin`、`click`、`key`、`release` |
| `result` | 探针 → 桌面端 | 输入执行结果、错误、中断标志和观测序号下界 |
| `heartbeat` | 桌面端 → 探针 | 约每 500 毫秒续租 |
| `input` | 探针 → 桌面端 | 输入来源、类型、帧、坐标、命中路径及关联命令 ID |
| `error` | 探针 → 桌面端 | 读取或协议错误 |

协议类型以 [Protocol.cs](../src/Shared/Protocol.cs) 为准。

## 观测与订阅

公共信息包括 `sequence`、`utcTicks`、`frame`、`focused`、`loading`、`blocked`、渲染尺寸、输入模块、虚拟设备绑定和当前可见 UI 类型。观测与输入记录共享递增序号；新快照整体替换旧快照。

业务数据按 `watch.topics` 选择读取：

| 数据组 | 内容 |
|---|---|
| `quest` | 当前章节、难度、任务、任务类型和明确完成状态 |
| `quicklyQuest` | 可见探索页面的选中任务、难度、剧情推进状态及目标文本 |
| `battle` | 战斗是否存在、是否已开始、自动战斗开关、结束结果及结算界面状态 |

未就绪或未打开的业务对象返回 `null` 或省略。任务的订阅在整个任务期间固定；新增任务可以复用同一数据组。新增数据组需要同时实现探针读取与共享模型。

`quest.difficulty` 优先取当前主线任务的难度，`quest.complete` 只读取同一章节、同一难度的明确完成记录；尚无该难度记录时为 `false`。新难度的首个任务未完成时，不会沿用上一难度的完成状态。没有当前主线任务时，才使用该章节已有的最高难度记录。`quicklyQuest.difficulty` 独立表示页面选中的难度，切换页签不会改写主线进度；执行前仍须与当前主线任务及难度一致。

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

坐标采用 Unity 渲染区域的物理像素，以左上角为原点。`click` 命令同时携带控件标识与观测尺寸；探针执行前重新定位目标、核对尺寸和命中，再模拟移动、按下和抬起。窗口尺寸或布局变化后不沿用旧坐标。

落点按控件语义选择，例如 `reward.close` 使用关闭提示所在区域，并核对点击接收者，避免奖励滚动列表拦截。提示尚未显示时保留目标的可见状态，但标记为不可点击。

## 输入生命周期

1. `begin` 创建并启用虚拟鼠标与键盘，保存原输入设置，取得游戏输入控制。
2. `click` 或 `key` 执行通用模拟输入，探针不直接调用按钮业务回调或战斗方法。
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

回执成功不等于游戏业务成功。桌面端等待序号大于执行下界的新观测，满足任务的 `confirm` 条件后才提交转移。连续满足帧数按不同观测计算，不重复使用同一快照。

明确中断时 `success=false`、`interrupted=true`。编排器先检查业务是否已经推进；尚未推进时，等待原动作条件和可点击状态恢复，再进行有限重试，总共最多三次，原确认截止时间不延长。普通确认超时直接停止。

## 输入记录与日志

`input.source` 为 `physical` 或 `automation`。记录包含鼠标按下、抬起、实际分发的 `ui-click` 及 `click-interrupted` 等事件；键盘仅记录 Escape、Enter、Space、Tab，文本框获得焦点时不记录按键。

探针只保留待发送的最新快照，避免慢客户端积累旧状态。桌面端历史列表保留最近 300 条报文，完整收发写入 `%LOCALAPPDATA%/Bd2Vacuum/sessions/`。日志的每一行包含 `utc`、`direction` 和原始 `packet`。

## 任务 YAML

任务规则（routine）放在发行目录的 `routines/` 下，文件名以 `.routine.yaml` 结尾。目前仅预置 [auto-main-story.routine.yaml](../routines/auto-main-story.routine.yaml)，通过快速探索和游戏内置自动战斗推进困难 / 超难剧情。

顶层字段为 `name`、`start`、`stableFrames`、`observe`、`states`。节点包含 `name`、`timeoutMs`、`transitions`；终止节点使用 `finish: true`。转移包含 `to`、`when`，以及可选的 `click`、`confirm`、`timeoutMs`。按配置顺序选择首个满足条件的转移。

| 条件 | 含义 |
|---|---|
| `field` + `eq` | 比较标量，字段缺失或为 `null` 时不匹配 |
| `field` + `same` | 比较两个字段，例如页面选中任务与实际任务 |
| `visible` | 已订阅目标当前可点击 |
| `present` | 已订阅目标在可见集合中，不要求可点击 |
| `absent` | 目标不在可见集合中，加载或遮挡期间不匹配 |
| `all`、`any` | 全部条件满足或任一条件满足 |

`stableFrames` 默认为 2。节点等待超时默认为 1,800,000 毫秒，动作确认超时默认为 10,000 毫秒，均可在配置中指定。

下面的教学示例展示单次开启自动战斗后结束的写法，不随发行包预置。当前执行器需要主线进度来限定章节和难度，因此订阅同时包含 `quest`：

```yaml
name: 开启游戏自动战斗
start: enable-auto
stableFrames: 2
observe:
  topics: [quest, battle]
  targets: [battle.auto]
states:
  enable-auto:
    name: 开启自动战斗
    timeoutMs: 30000
    transitions:
      - to: done
        when: { field: battle.auto, eq: true }
      - to: done
        when:
          all:
            - { field: battle.playing, eq: true }
            - { field: battle.auto, eq: false }
            - { field: battle.ended, eq: false }
            - { visible: battle.auto }
        click: battle.auto
        confirm: { field: battle.auto, eq: true }
  done:
    name: 已开启
    finish: true
```

预置的“自动主线探索”routine 会持续处理困难 / 超难的快速探索、剧情、战斗、结算、返回与奖励。战前剧情可选；在准备阶段和战斗中均可开启自动战斗。当前执行器在章节或难度变化、战败、观测中断、节点或动作确认超时时停止。
