# 棕色吸尘器 · Bd2Vacuum

在《棕色尘埃 2》中自动收取地图资源、钓鱼、挑战战术教材、求解野外战斗或教材关卡、推进主线或补齐装备收藏。按 **F8** 打开控制台，在左栏选择任务，在“任务看板”核对条件。战斗求解可先点“仅求解”预览，其他任务点“开始执行”。

**适用环境**　Windows x64 · Unity Mono 客户端 · BepInEx 5

[使用指南](docs/usage.md) · [配置参考](docs/settings.md) · [常见问题](docs/usage.md#常见问题) · [开发与构建](docs/development.md)

## 快速开始

首次安装或更新稳定壳时，从 [Releases](https://github.com/etnAtker/Bd2Vacuum/releases) 下载并解压完整包 `Bd2Vacuum-版本号.zip`。`Bd2Vacuum.Runtime.zip` 和 `manifest.json` 供插件在线更新使用，无需单独下载。从源码运行请看[本地开发](docs/development.md#本地开发)。

1. 退出游戏，打开游戏根目录（默认路径为安装盘下的 `Neowiz\Browndust2\BrownDust2_10000002`）。首次安装 BepInEx 时，将发行包内的 `BepInEx_win_x64_5.4.23.6.zip` 解压到这里。压缩包自带 `BepInEx\config\BepInEx.cfg`。已有 BepInEx 5 时保留现有引导文件和配置。
2. 将发行包内的 `BepInEx` 文件夹合并到游戏根目录。保留 `BepInEx\Bd2Vacuum\current.zip` 的压缩格式。

   安装完成后，核对以下关键文件和目录。确认 `winhttp.dll` 与 `BrownDust II.exe` 在同一层，且 `plugins` 下只有一份 `Bd2Vacuum.dll`。

   ```text
   BrownDust2_10000002\
   ├── BrownDust II.exe
   ├── BrownDust II_Data\
   ├── winhttp.dll
   ├── doorstop_config.ini
   └── BepInEx\
       ├── Bd2Vacuum\
       │   └── current.zip
       ├── config\
       │   └── BepInEx.cfg
       ├── core\
       │   └── BepInEx.dll
       └── plugins\
           └── Bd2Vacuum\
               ├── Bd2Vacuum.dll
               ├── LICENSE
               ├── THIRD_PARTY_NOTICES.md
               └── licenses\
   ```

3. 启动游戏，按 **F8**。核对控制台标题中的业务版本，在左栏选择任务，在“任务设置”中确认参数。配置更改后自动保存。

正式版默认在启动时检查更新，也可在“通用配置”中点击“检查更新”。点击标题栏的“更新至 …”下载，插件空闲时生效。游戏版本不匹配或提示“请安装新版完整包”时，见[兼容与更新](docs/usage.md#兼容与更新)。

## 选择任务

**钓鱼前请先锁定要保留的鱼，或关闭“自动出售”。** 默认鱼篓占用达到 90% 时会卖出所有可售鱼，包括开始任务前已有的鱼。

| 任务 | 从哪里开始 | 看板与执行结果 |
|---|---|---|
| [地图资源](docs/usage.md#地图资源) | 在可自由移动的地图结束寻路，勾选章节并拖动排序 | 查看天赋次数与各图余量。使用天赋消耗天赋药，固定传送阵可能扣除金币 |
| [自动钓鱼](docs/usage.md#自动钓鱼) | 站在钓点面向水域，结束游戏内挂机 | 统计抛竿、钓获、卖出和鱼篓占用。可限制竿数 |
| [战术教材](docs/usage.md#战术教材) | 使用简体中文，打开关卡列表，核对组号与通关进度 | 按编号挑战本期所有未通关关卡，按攻略布阵、使用技能和爆发 |
| [战斗求解](docs/usage.md#战斗求解) | 关闭自动战斗，停在普通野外战斗或战术教材的我方准备界面 | 只处理当前战斗，无需攻略。“求解并执行”默认自动提交整场。勾选“仅执行此回合”则布阵后等待手动提交 |
| [主线探索](docs/usage.md#主线探索) | 选择目标章节的困难或超难难度，打开快速探索 | 默认使用游戏自动战斗。开启“使用战斗求解”后自动提交整场，忽略“仅执行此回合” |
| [装备补缺](docs/usage.md#装备补缺) | 打开装备制造，清除配方筛选并选择制造角色 | 按品质查看缺口和材料预估。制造会消耗材料、天赋药和装备栏空间 |

## 控制台

| 默认按键 | 操作 |
|---|---|
| **F8** | 展开或收起面板。也可点击状态条右侧的“控制台” |
| **F9** | 当前动作结束后暂停，再按一次继续 |
| **F10** | 立即停止并释放模拟输入 |

快捷键在游戏窗口有焦点时生效，可在“通用配置”中修改。页面底部的[便利性功能](docs/usage.md#便利性功能)默认开启“谈心答案提示”和“高亮未收集的一次性调查点”。也可在这里开启“游戏失焦时静音”和“右键返回”。

遇到面板打不开、任务停下或版本不匹配时，查看[排查步骤](docs/usage.md#常见问题)。启动和更新记录见游戏目录的 `BepInEx/LogOutput.log`。[个人配置和任务日志](docs/usage.md#配置与日志)位于 `%LOCALAPPDATA%/Bd2Vacuum/`。

## 许可证

项目采用 [MIT 许可证](LICENSE)。随包组件见[第三方声明](THIRD_PARTY_NOTICES.md)和[许可证目录](licenses/)。
