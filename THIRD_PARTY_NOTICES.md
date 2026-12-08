# 第三方组件与许可证

本项目源码采用 [MIT 许可证](LICENSE)。以下组件保留各自许可证，主项目许可证不改变其授权条件。

## 桌面应用

| 组件 | 固定版本 | 许可与来源 |
|---|---|---|
| Avalonia | 12.2.1 | [MIT](licenses/Avalonia-LICENSE.txt) · [源码](https://github.com/AvaloniaUI/Avalonia) |
| YamlDotNet | 18.1.1 | [MIT](licenses/YamlDotNet-LICENSE.txt) · [源码](https://github.com/aaubry/YamlDotNet) |
| MSAGL（Msagl 包） | 1.2.1 | [MIT](licenses/MSAGL-LICENSE.txt) · [源码](https://github.com/microsoft/automatic-graph-layout) |
| SkiaSharp 原生依赖 | 3.119.4 | 包内许可证及第三方声明随发行包提供 |
| HarfBuzzSharp 原生依赖 | 8.3.1.3 | 包内许可证及第三方声明随发行包提供 |
| Avalonia ANGLE Windows Natives | 2.1.27548.20260419 | 包内许可证及第三方声明随发行包提供 |
| .NET NativeAOT 运行时 | 10.0.15 | 运行时许可证及第三方声明随发行包提供 · [源码](https://github.com/dotnet/runtime) |

构建工具从固定版本 NuGet 包中收集原生依赖和运行时的许可证及第三方声明，放入发行目录的 `licenses/`。Avalonia 包含 FluentTheme、Win32、Skia 和 HarfBuzz 集成；MSAGL 仅用于状态图布局，绘制由 Avalonia 完成。

## 游戏插件加载器

加载器使用 [BepInEx 5.4.23.6 Windows x64 官方发行包](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6)，构建工具校验的 SHA-256 为：

```text
6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755
```

| 组件 | 版本 | 许可与来源 |
|---|---|---|
| BepInEx | 5.4.23.6 | [MIT](licenses/BepInEx-LICENSE.txt) · [源码](https://github.com/BepInEx/BepInEx) |
| HarmonyX | 2.9.0 | [MIT](licenses/HarmonyX-LICENSE.txt) · [源码](https://github.com/BepInEx/HarmonyX) |
| MonoMod.RuntimeDetour、MonoMod.Utils | 22.1.29.1 | [MIT](licenses/MonoMod-LICENSE.txt) · [源码](https://github.com/MonoMod/MonoMod) |
| Mono.Cecil | 0.10.4 | [MIT](licenses/Mono.Cecil-LICENSE.txt) · [源码](https://github.com/jbevain/cecil) |
| UnityDoorstop | 4.6.0 | [LGPL-2.1](licenses/UnityDoorstop-LICENSE.txt) · [源码](https://github.com/NeighTools/UnityDoorstop/tree/v4.6.0) |

加载器二进制未经修改。UnityDoorstop 以可独立替换的 `winhttp.dll` 分发，不静态链接到项目代码；对应版本源码可从[源码归档](https://github.com/NeighTools/UnityDoorstop/archive/refs/tags/v4.6.0.tar.gz)获取。

探针使用加载器附带的 HarmonyX 调整接管期间 Unity UI 输入模块的失焦判断并观测点击分发。许可文件随发行包提供，也随本探针文件安装到其自身目录。

## 游戏提供的程序集

游戏、Unity、Unity Input System、TextMeshPro、Google.Protobuf 和 Newtonsoft.Json 程序集由用户本机游戏安装提供，只作为编译引用与游戏内运行依赖。发行包不包含这些 DLL 或反编译实现，其权利归各自权利人所有。
