# 棕色吸尘器协作规约

- 面向用户的沟通与文档使用中文。项目为 Bd2Vacuum / 棕色吸尘器，目录统一为 Bd2Vacuum，插件文件为 Bd2Vacuum.dll。
- 在进行任何动作之前，先读 [README.md](README.md)，遵守有关文档和规约。编写或维护文档时遵循[文档维护规约](docs/documentation.md)，行为改变时按内容归属同步修正文档并完成交付检查。
- 日志、文档和 Git 提交说明应直接描述现状，写清当前行为、适用条件和结果。不叙述改动过程，不以新旧版本对比或变更清单代替现状说明。
- 修改前理解调用关系并检查工作区。先给计划，获得授权后实施；会话中已有授权持续有效。
- 维护的程序代码使用 C#，遵循 .editorconfig。游戏插件保持 Windows x64、Unity Mono 和 netstandard2.1 兼容。
- 插件内的任务状态机按需读取游戏数据，使用通用模拟输入执行动作。Unity 对象只在主线程访问，路线搜索和材料预估使用独立数据在后台运行。不引入图像识别或 Win32 输入 Hook，不直接调用游戏业务方法执行动作。
- 只读取当前任务和面板需要的数据。业务进度和页面选中状态分别读取，执行点击前重新确认目标与画面尺寸。
- 暂停、停止、异常、超时和停用时释放输入并恢复设置。真实输入默认透传，操作 IMGUI 控制台时避免穿透，模拟动作仅短暂保护相关输入。默认不移动系统鼠标、不抢占真实前台窗口。
- 优先复用已有代码，保持实现精简，不增加不必要的框架和静默降级。必要依赖或真实接口缺失时明确报告。
- 游戏内验证需要用户操作时，停下来通知用户；不使用 computer-use。
- 固定依赖与发行产物放入忽略的 artifacts。Agent 的一次性计划、诊断工程、自检截图、采样日志、验证报告与工具链临时文件统一放入 artifacts/agent/，不得放入系统 %TEMP% 或公开文档。执行工具链前，将当前进程的 TEMP、TMP 设置为仓库内 artifacts/agent/tmp 的绝对路径；测试临时材料也使用 artifacts/agent/，验证后清理。
- 离线测试：dotnet run --project tests/Bd2Vacuum.Tests -c Release。
- Agent 完整构建：dotnet run --project tools/Bd2Vacuum.Build -- --agent --test，统一输出到 artifacts/builds/{插件版本}/，不得另建 publish-* 等目录。普通构建默认输出到 artifacts/publish/{插件版本}-{target}/，当前 target 为 win-x64。版本从项目配置读取。游戏目录由被忽略的 Directory.Build.local.props 提供，也可用 --game-directory 临时覆盖。
- 只报告实际完成的验证。提交须获得用户要求，遵循 Conventional Commits，描述用中文。不覆盖用户改动。

## 版本维护

- 游戏客户端更新、游戏程序集 MVID 不匹配或插件需要适配新版本时，先读[游戏版本适配 SOP](docs/probe-adaptation.md)，按其中的步骤核对游戏接口、反射字段和发行包。
- 插件首次使用任何混淆字段、属性、方法或类型时，必须在同一次改动中同步维护[插件混淆名称与字段含义](docs/probe-symbols.md)，登记原名、声明类型或定位入口、种类、含义和读取方法。反射字段与回调类型名也在此范围内。同名异义按声明类型分行，替换或停止使用时同步更新或移除对应条目。
- 版本由 src/Bd2Vacuum/Bd2Vacuum.csproj 中的 Version 统一维护。修改插件代码时提升版本，程序集、BepInEx 声明与控制台读取同一版本。
- 构建工具从目标游戏程序集提取 MVID，作为插件启动校验依据。核对发行 DLL 的程序集版本、BepInEx 声明和实际内嵌 MVID。游戏 MVID 与插件版本分别维护。
