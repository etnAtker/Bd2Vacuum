# 棕色吸尘器协作规约

- 面向用户的沟通与文档使用中文。项目为 Bd2Vacuum / 棕色吸尘器，目录统一为 Bd2Vacuum，可执行文件为 Bd2Vacuum.exe。
- 在进行任何动作之前，先读 README.md，遵守有关文档和规约。行为改变要同步修正文档。
- 修改前理解调用关系并检查工作区。先给计划，获得授权后实施；会话中已有授权持续有效。
- 维护的程序代码使用 C#，遵循 .editorconfig。桌面应用保持 Windows x64、NativeAOT 与编译绑定兼容，游戏插件使用 netstandard2.1。
- 桌面端负责流程决策；游戏插件负责观测和通用模拟输入。不引入图像识别或 Win32 输入 Hook，不直接调用游戏业务方法执行动作。
- 仅采集当前任务订阅的数据组。业务进度和页面选中状态分别读取，执行点击前重新确认目标与画面尺寸。
- 暂停、停止、关闭、断连及心跳超时释放输入并恢复设置。默认不移动系统鼠标、不抢占真实前台窗口。
- 优先复用已有代码，保持实现精简，不增加不必要的框架和静默降级。必要依赖或真实接口缺失时明确报告。
- 游戏内验证需要用户操作时，停下来通知用户；不使用 computer-use。
- 固定依赖与发行产物放入忽略的 artifacts。Agent 的一次性计划、诊断工程、自检截图、采样日志与验证报告放在仓库外的系统临时目录；测试生成的临时材料在验证结束后移出或清除，不写入公开文档。
- 离线测试：dotnet run --project tests/Bd2Vacuum.Tests -c Release。
- 完整构建：dotnet run --project tools/Bd2Vacuum.Build -- --test；游戏目录由被忽略的 Directory.Build.local.props 提供，也可用 --game-directory 临时覆盖。
- 修改探针代码后必须同步提升探针版本号，保持 Bd2Vacuum.GameProbe.csproj 的程序集版本、BepInEx 插件版本与 hello.PluginVersion 一致。重新构建发行包并核对包内探针 DLL 的版本，确保旧版探针能被识别为待更新。
- 只报告实际完成的验证。提交须获得用户要求，遵循 Conventional Commits，描述用中文。不覆盖用户改动。
