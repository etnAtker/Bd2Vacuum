#Requires -Version 7.0
[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$SessionDirectory = (Join-Path $env:LOCALAPPDATA 'Bd2Vacuum\sessions')
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $SessionDirectory -PathType Container)) {
    Write-Output '没有通信日志目录。'
    return
}
$root = (Resolve-Path -LiteralPath $SessionDirectory).ProviderPath.TrimEnd('\', '/')
$prefix = $root + [IO.Path]::DirectorySeparatorChar
$logs = @(foreach ($directory in Get-ChildItem -LiteralPath $root -Directory) {
    if ($directory.Name -notmatch '^\d{8}-\d{6}-\d{3}$' -or
        ($directory.Attributes -band [IO.FileAttributes]::ReparsePoint)) { continue }
    $path = Join-Path $directory.FullName 'traffic.jsonl'
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
    $file = Get-Item -LiteralPath $path
    if (-not $file.FullName.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "日志路径超出指定目录：$($file.FullName)"
    }
    if (-not ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) { $file }
})
$total = ($logs | Measure-Object Length -Sum).Sum
Write-Output ('找到 {0} 个通信日志，共 {1:N2} MiB。' -f $logs.Count, ($total / 1MB))
$removed = 0
foreach ($file in $logs) {
    if ($PSCmdlet.ShouldProcess($file.FullName, '删除通信日志及空会话目录')) {
        Remove-Item -LiteralPath $file.FullName
        if (-not (Get-ChildItem -LiteralPath $file.DirectoryName -Force | Select-Object -First 1)) {
            Remove-Item -LiteralPath $file.DirectoryName
        }
        $removed++
    }
}
Write-Output ('已清理 {0} 个通信日志。' -f $removed)
