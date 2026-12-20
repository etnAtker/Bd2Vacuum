# 发版指南

[开发环境](development.md#开发环境) · [附件规格](development.md#发布到-github) · [游戏版本适配](probe-adaptation.md) · [GitHub Releases](https://github.com/etnAtker/Bd2Vacuum/releases)

一次发版使用同一个源码提交、一个版本标签和同一次正式构建的三个附件。**推送标签后源码公开可见。Release 保存为草稿时，在线更新仍会跳过该版本。** 由维护者审阅草稿并正式发布。

在仓库根目录用同一个 PowerShell 7 会话执行以下命令。以 `main` 分支、业务版本 `0.8.1` 为例，发版时将 `$version` 换成目标版本。

## 1. 核对基线

```powershell
$ErrorActionPreference = 'Stop'
$env:TEMP = $env:TMP = Join-Path (Get-Location) 'artifacts/agent/tmp'
New-Item -ItemType Directory -Force -Path $env:TEMP | Out-Null
$version = '0.8.1'
$tag = "v$version"
git status --short --branch
git remote get-url origin
git ls-remote origin refs/heads/main "refs/tags/$tag"
git tag --list $tag
```

- 确认目标仓库是 `etnAtker/Bd2Vacuum`，本地分支已包含远端 `main` 的提交。排除无关修改。
- 在 [Releases](https://github.com/etnAtker/Bd2Vacuum/releases) 核对已发布版本和已有草稿。业务版本使用更高的三段数字。若目标标签或草稿已存在，先按[中断后继续](#中断后继续)核对。
- 按[适配流程](probe-adaptation.md#1-确认客户端和适配范围)核对客户端显示号和 `Assembly-CSharp.dll` 的 MVID。遇到不匹配时先完成适配。

## 2. 确定发版提交

| 核对位置 | 要求 |
|---|---|
| [业务项目](../src/Bd2Vacuum/Bd2Vacuum.csproj) | `Version` 等于目标业务版本，`GameVersion` 等于客户端显示号，`MinimumLoaderVersion` 对应业务包最低要求 |
| [混淆名称表](probe-symbols.md) | 业务版本、客户端和游戏 MVID 与构建目标一致 |
| [稳定壳项目](../src/Bd2Vacuum.Loader/Bd2Vacuum.Loader.csproj) | `Version` 对应完整包附带的加载器，须达到业务包的最低要求 |
| [文档维护规约](documentation.md) | 核对使用指南、配置参考、开发文档示例及安装条件。固定测试样例按测试含义保留 |

### 最低加载器版本

**非必要不提升 `minimumLoaderVersion`。** 这个值决定哪些已安装的加载器能接收业务包。提高它会让低于门槛的用户失去本版在线更新资格，必须退出游戏并安装完整包。

1. 在业务项目中独立维护三段数字版本 `MinimumLoaderVersion`。与上一正式版的 `manifest.json` 对照，默认沿用已验证的最低要求。有差异时核对原因。分发加载器改动时单独更新稳定壳项目的 `Version`。
2. 对照[加载器接口](../src/Bd2Vacuum.Loader/Contract.cs)和实际调用，核对原最低版本能否读取清单、加载业务模块、完成初始化和交接。加载器自身新增的可选功能只标注该功能所需版本。例如，开发版与正式版双向热重载需要加载器 `1.0.1`，这一点本身不足以提高业务包的最低版本。
3. 只有业务包依赖旧加载器缺少的接口或必要行为，或已复现旧加载器无法正常加载、运行或交接时，才提高到满足要求的最低版本。记录不兼容原因和验证结果，核对原最低版本与拟定最低版本的表现。
4. [构建工具](../tools/Bd2Vacuum.Build/Program.cs)将业务项目的 `MinimumLoaderVersion` 写入开发包和正式包清单。属性缺失、格式错误或随包加载器低于要求时，修正项目配置并重新构建。不要手改包内外清单。

### 提交版本信息

先提交功能和测试，再提交版本信息。下例只暂存三个发版文件，提交前逐项核对差异。

```powershell
git add -- src/Bd2Vacuum/Bd2Vacuum.csproj docs/probe-symbols.md docs/development.md
git diff --cached --check
git diff --cached
```

```powershell
git commit -m "chore: 发布棕色吸尘器 $version"
if ($LASTEXITCODE) { throw '发版提交失败' }
$target = git rev-parse HEAD
if ($LASTEXITCODE -or (git status --porcelain)) { throw '核对发版提交和工作区' }
git log -1 --oneline
```

## 3. 构建并核对附件

```powershell
dotnet run --project tests/Bd2Vacuum.Tests -c Release
if ($LASTEXITCODE) { throw '离线测试失败' }
dotnet run --project tools/Bd2Vacuum.Build -- --agent --test --release
if ($LASTEXITCODE) { throw '正式构建或验包失败' }
$dir = Join-Path (Get-Location) "artifacts/builds/$version/release"
$files = @("Bd2Vacuum-$version.zip", 'Bd2Vacuum.Runtime.zip', 'manifest.json')
```

构建工具检查游戏、稳定壳和业务程序集，并对本次构建运行测试。以上命令仅生成本地文件。以下命令核对包内外文件，并打印待上传附件的大小和 SHA-256。

```powershell
function Get-ReleaseEntryHash($zip, $name) {
    $entry = $zip.GetEntry($name)
    if (!$entry) { throw "压缩包缺少 $name" }
    $stream = $entry.Open()
    try { (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
    finally { $stream.Dispose() }
}

$m = Get-Content -Raw -Encoding UTF8 "$dir/manifest.json" | ConvertFrom-Json
$minimum = dotnet msbuild src/Bd2Vacuum/Bd2Vacuum.csproj -nologo -getProperty:MinimumLoaderVersion
if ($LASTEXITCODE -or !$minimum -or $m.minimumLoaderVersion -cne $minimum) {
    throw '清单最低加载器版本与业务项目不符'
}
$full = [IO.Compression.ZipFile]::OpenRead("$dir/$($files[0])")
$runtime = [IO.Compression.ZipFile]::OpenRead("$dir/$($files[1])")
try {
    $dll = 'Bd2Vacuum.Runtime.dll'
    $loader = 'BepInEx/plugins/Bd2Vacuum/Bd2Vacuum.dll'
    $loaderVersion = [Reflection.AssemblyName]::GetAssemblyName("$dir/$loader").Version
    if ($m.channel -cne 'release' -or $m.version -cne $version -or
        $loaderVersion -lt [version]$m.minimumLoaderVersion -or
        (Get-ReleaseEntryHash $full $loader) -ne (Get-FileHash "$dir/$loader").Hash -or
        (Get-ReleaseEntryHash $full 'BepInEx/Bd2Vacuum/current.zip') -ne (Get-FileHash "$dir/$($files[1])").Hash -or
        (Get-ReleaseEntryHash $runtime 'manifest.json') -ne (Get-FileHash "$dir/manifest.json").Hash -or
        (Get-ReleaseEntryHash $runtime $dll) -ne $m.sha256 -or
        $runtime.GetEntry($dll).Length -ne $m.size) { throw '附件与清单不一致' }
} finally {
    $runtime.Dispose()
    $full.Dispose()
}
$m | Format-List
foreach ($file in $files) {
    $item = Get-Item -LiteralPath "$dir/$file"
    "$file  $($item.Length)  $((Get-FileHash $item.FullName).Hash)"
}
```

对照[字段来源](development.md#版本与兼容性)复核 `gameVersion`、`gameMvid` 和 `buildId`。将 `minimumLoaderVersion` 与上版清单和本次[最低版本判断](#最低加载器版本)逐一比对。若出现计划外的提升，在推送标签前查明原因。清单中的 `sha256` 对应业务 DLL。GitHub 附件摘要对应各自上传的文件。

## 4. 推送提交和标签

确认远端目标标签仍为空，工作区干净，`HEAD` 仍是构建所用的 `$target`。以下命令同时推送分支和轻量标签。

```powershell
if ((git branch --show-current) -ne 'main' -or (git rev-parse HEAD) -ne $target -or
    (git status --porcelain)) { throw '请重新核对分支、构建提交和工作区' }
git tag $tag $target
if ($LASTEXITCODE) { throw '创建标签失败' }
git push --atomic origin refs/heads/main:refs/heads/main "refs/tags/${tag}:refs/tags/$tag"
if ($LASTEXITCODE) { throw '推送失败，请核对远端引用' }
git ls-remote origin refs/heads/main "refs/tags/$tag"
```

核对输出中两条引用的提交哈希都等于 `$target`。后续独立提交可以继续推进 `main`，版本标签固定在发版提交。

## 5. 在 GitHub 保存草稿

### 标题和正文

标题直接使用标签，如 `v0.8.1`。正文用中文短列表，每行一个用户能感知的变化，同类功能合并。省略项目名、开场白、分节标题、常规安装步骤、附件清单和测试记录。

以 `v0.8.1` 为例，正文写成以下四条。

```markdown
- 添加便利性功能：失焦时静音、右键返回
- 配置支持静默实时保存
- 数字型配置支持直接输入
- 更新加载器，支持开发版、正式版双向热重载
```

若兼容条件影响用户升级，在列表后用一句话写清受影响的版本和必要操作。以目标标签对应的实际附件为准。例如，`v0.8.1` 的清单要求加载器 `1.0.1`，使用 `1.0.0` 的用户需退出游戏后安装该版完整包。

最低加载器版本确需提高时，说明原因、最低版本和完整包升级要求。仅增加可选加载器功能时，说明使用该功能所需的版本，避免将其写成所有用户的升级要求。

### 上传和复核

1. 在 [Releases](https://github.com/etnAtker/Bd2Vacuum/releases) 新建发行版，选择已推送的标签，按上述格式填写标题和正文。
2. 从 `$dir` 只上传 `$files` 列出的三个附件，保留名称和大小写。选择 **Save draft**。
3. 回读草稿，核对标题、正文、目标提交及附件。确认三个附件的 `state` 均为 `uploaded`，`size` 和 `digest` 与本地结果一致。确认 `draft=true`、`published_at` 为空，再将草稿链接交给维护者。

使用 GitHub API 时，创建 Release 的 `tag_name` 填 `$tag`，`target_commitish` 填 `$target`，`draft` 设为 `true`，`prerelease` 设为 `false`。按返回的 `upload_url` 上传附件，用发行版 ID 回读草稿。登录凭据由本机凭据管理器提供，避免写入脚本、文档和日志。

## 6. 维护者正式发布

审阅文案和三个附件，确认未勾选预发布，再点击 **Publish release**。发布后核对公开版本页、下载链接及[在线更新判定](development.md#在线更新判定)。用兼容的旧正式版检查更新，核对可用版本。若最低加载器版本提升，另核对旧加载器的完整包提示。游戏内加载结果以控制台和本次启动日志为准。

## 中断后继续

- **已有标签**　核对本地和远端标签与构建提交。若一致，沿用标签。若不一致，暂停并由维护者决定版本，避免强推或移动已公开的标签。
- **已有草稿**　按标签和发行版 ID 找回草稿，核对已上传附件的摘要，只补传缺失文件。保留维护者已改写的文案。
- **附件缺失或摘要不一致**　从原标签提交重新构建并整体验包。需要替换已有附件时先确认，三个附件应来自同一次构建。
- **已经正式发布**　核对已发布内容。源码修正使用新的业务版本和标签。
