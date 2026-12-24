# 棕色吸尘器协作规约

- 面向用户的沟通与文档使用中文。项目为 Bd2Vacuum / 棕色吸尘器。`BepInEx/plugins/Bd2Vacuum/Bd2Vacuum.dll` 是唯一插件入口。`Bd2Vacuum.Runtime.dll` 随业务包放在 `BepInEx/Bd2Vacuum/current.zip` 内。
- 在进行任何动作之前，先读 [README.md](README.md)，遵守有关文档和规约。编写或维护文档时遵循[文档维护规约](docs/documentation.md)，行为改变时按内容归属同步修正文档并完成交付检查。
- 日志、文档和 Git 提交说明应直接描述现状，写清当前行为、适用条件和结果。不叙述改动过程，不以新旧版本对比或变更清单代替现状说明。
- 界面文案只保留用户判断状态、选择操作或了解风险所需的信息。禁止复述需求、重复控件已表达的含义或添加无助于操作的说明。详细规则放入使用指南或配置参考。
- 修改前理解调用关系并检查工作区。先给计划，获得授权后实施；会话中已有授权持续有效。
- 维护的程序代码使用 C#，遵循 .editorconfig。游戏插件保持 Windows x64、Unity Mono 和 netstandard2.1 兼容。
- 插件内的任务状态机按需读取游戏数据，使用通用模拟输入执行动作。Unity 对象只在主线程访问，路线搜索和材料预估使用独立数据在后台运行。不引入图像识别或 Win32 输入 Hook，不直接调用游戏业务方法执行动作。
- 只读取当前任务和面板需要的数据。业务进度和页面选中状态分别读取，执行点击前重新确认目标与画面尺寸。
- 暂停、停止、异常、超时和停用时释放输入并恢复设置。真实输入默认透传，操作 IMGUI 控制台时避免穿透，模拟动作仅短暂保护相关输入。默认不移动系统鼠标、不抢占真实前台窗口。
- 优先复用已有代码，保持实现精简，不增加不必要的框架和静默降级。必要依赖或真实接口缺失时明确报告。
- 禁止添加任何未经用户显式许可的安全相关机制。
- 游戏内验证需要用户操作时，停下来通知用户；不使用 computer-use。
- 固定依赖与发行产物放入忽略的 artifacts。Agent 的一次性计划、诊断工程、自检截图、采样日志、验证报告与工具链临时文件统一放入 artifacts/agent/，不得放入系统 %TEMP% 或公开文档。执行工具链前，将当前进程的 TEMP、TMP 设置为仓库内 artifacts/agent/tmp 的绝对路径；测试临时材料也使用 artifacts/agent/，验证后清理。
- 离线测试：dotnet run --project tests/Bd2Vacuum.Tests -c Release。
- Agent 完整构建使用 `dotnet run --project tools/Bd2Vacuum.Build -- --agent --test`，正式验包追加 `--release`。输出到 `artifacts/builds/{业务版本}/{dev|release}/`。普通构建输出到 `artifacts/publish/{业务版本}-win-x64/{dev|release}/`。
- [本地部署](docs/development.md#本地开发)追加 `--dev --deploy` 或 `--release --deploy`，会写入游戏目录。默认读取被忽略的 `Directory.Build.local.props` 中的 `GameDirectory`，可用 `--game-directory` 临时覆盖。游戏运行时只投递 `pending.zip`。区分投递成功与游戏内加载成功，后者核对控制台或本次启动日志。
- 只报告实际完成的验证。提交须获得用户要求，遵循 Conventional Commits，描述用中文。不覆盖用户改动。

## 版本维护

- 游戏客户端更新、游戏程序集 MVID 不匹配或插件需要适配新版本时，先读[游戏版本适配 SOP](docs/probe-adaptation.md)，按其中的步骤核对游戏接口、反射字段和发行包。
- 插件首次使用任何混淆字段、属性、方法或类型时，必须在同一次改动中同步维护[插件混淆名称与字段含义](docs/probe-symbols.md)，登记原名、声明类型或定位入口、种类、含义和读取方法。反射字段与回调类型名也在此范围内。同名异义按声明类型分行，替换或停止使用时同步更新或移除对应条目。
- [业务模块](src/Bd2Vacuum/Bd2Vacuum.csproj)的 `Version` 只在准备正式发布时提升，同步[混淆名称表](docs/probe-symbols.md)的业务版本。日常修改、测试和部署保持版本号。业务程序集 MVID 标识构建，`GameVersion` 为客户端显示号，游戏兼容性依据是目标 `Assembly-CSharp.dll` 的 MVID。
- [稳定壳](src/Bd2Vacuum.Loader/Bd2Vacuum.Loader.csproj)独立维护 `Version`，不引用游戏业务程序集。BepInEx 显示稳定壳版本，控制台显示实际加载的业务版本。开发版和正式版共用稳定壳。本地部署复用满足 `minimumLoaderVersion` 的有效稳定壳，首次安装或更换稳定壳须退出游戏。
- 业务项目的 `MinimumLoaderVersion` 决定清单的 `minimumLoaderVersion`，非必要不提升。分发稳定壳改动时独立提升稳定壳版本。仅在业务模块依赖新接口或必要行为、原最低版本无法满足时提高最低要求，记录原因并验证兼容性。
- 业务更新须在任务、测试和输入均已结束后交接，旧模块清理失败时禁止启动另一代。本地部署允许开发版和正式版双向热切换，跨通道时版本和 DLL 内容均可相同。同通道热重载要求开发包 DLL 内容不同、正式包版本更高。在线更新只提供正式包，开发版可手动切入同版本或更高版本，正式版只接受更高版本。
- 发布前按[发版指南](docs/release.md)核对最低加载器版本、目标提交、版本标签和同次构建的三个附件。不得提交密钥。未经用户要求不创建标签、不发布。
