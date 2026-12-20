# 棕色吸尘器 · Bd2Vacuum

在《棕色尘埃 2》游戏内收取地图资源、自动钓鱼、推进主线或补齐装备收藏。默认按 **F8** 打开控制台，选择一项任务，核对看板上的资源和条件后开始执行。收起面板后，状态条会显示任务进度。

**适用环境**　Windows x64 · Unity Mono 客户端 · BepInEx 5

[使用指南](docs/usage.md) · [配置参考](docs/settings.md) · [开发与构建](docs/development.md)

## 快速开始

准备与游戏客户端匹配的发行包。只有源码时，先按[构建说明](docs/development.md#构建发行包)生成发行目录。插件启动时会核对游戏程序集的 MVID，版本不匹配时停用。

1. 退出游戏，打开游戏根目录（默认路径为安装盘下的 `Neowiz\Browndust2\BrownDust2_10000002`）。若没有安装过 BepInEx，则将发行包内的 `BepInEx_win_x64_5.4.23.6.zip` 解压到这里。
2. 将发行包中的 `BepInEx\plugins\Bd2Vacuum` 整个文件夹复制到游戏根目录下的 `BepInEx\plugins\` 中。若 `plugins` 目录不存在，先创建它。

   安装完成后，核对以下关键文件和目录。确认 `winhttp.dll` 与 `BrownDust II.exe` 在同一层，且 `plugins` 下只有一份 `Bd2Vacuum.dll`。

   ```text
   BrownDust2_10000002\
   ├── BrownDust II.exe
   ├── BrownDust II_Data\
   ├── winhttp.dll
   ├── doorstop_config.ini
   └── BepInEx\
       ├── core\
       │   └── BepInEx.dll
       └── plugins\
           └── Bd2Vacuum\
               ├── Bd2Vacuum.dll
               ├── game-mvid.txt
               ├── LICENSE
               ├── THIRD_PARTY_NOTICES.md
               └── licenses\
   ```

3. 启动游戏，按 **F8**。在左栏选择任务，在“任务设置”中确认参数并保存。

## 选择任务

| 任务 | 从哪里开始 | 看板与执行结果 |
|---|---|---|
| [地图资源](docs/usage.md#地图资源) | 在可自由移动的地图结束寻路，勾选章节并拖动排序 | 查看天赋次数与各图余量。按优先级收取，消耗天赋药 |
| [自动钓鱼](docs/usage.md#自动钓鱼) | 站在钓点面向水域，结束游戏内挂机 | 统计抛竿、钓获、卖出和鱼篓占用。可限制竿数 |
| [主线探索](docs/usage.md#主线探索) | 选择目标章节的困难或超难难度，打开快速探索 | 跟踪剧情、战斗、结算和领奖。范围限于启动时的章节和难度 |
| [装备补缺](docs/usage.md#装备补缺) | 打开装备制造，清除配方筛选并选择制造角色 | 按品质查看缺口和材料预估。制造会消耗材料、天赋药和装备栏空间 |

## 控制台

| 默认按键 | 操作                                         |
|---|----------------------------------------------|
| **F8** | 展开或收起面板。也可点击状态条右侧的“控制台” |
| **F9** | 当前动作结束后暂停，再按一次继续             |
| **F10** | 立即停止并释放模拟输入                       |

快捷键在游戏窗口有焦点时生效，可在“通用配置”中修改。

遇到面板打不开、任务停下或版本不匹配时，查看[排查步骤](docs/usage.md#常见问题)。配置和日志位于 [`%LOCALAPPDATA%/Bd2Vacuum/`](docs/usage.md#配置与日志)。

## 许可证

项目采用 [MIT 许可证](LICENSE)。随包组件见[第三方声明](THIRD_PARTY_NOTICES.md)和[许可证目录](licenses/)。
