#!/usr/bin/env pwsh
#requires -Version 7.0

<#
.SYNOPSIS
    查看 RPG Maker MV 项目当前 nw.js 版本,并列出可升级的官方版本。

.DESCRIPTION
    薄入口(T8/T15):识别与索引查询全部委托 MVSharp.Cli(detect / versions),
    本脚本只做参数映射;退出码与内核一致(2=未能识别,3=索引待人工)。
    用法示例:
        pwsh cli/Get-MVNwjsVersion.ps1 -ProjectPath ~/games/MyGame
        pwsh cli/Get-MVNwjsVersion.ps1 -ListAvailable
        pwsh cli/Get-MVNwjsVersion.ps1 -ListAvailable -Channel Latest -All -Mirror https://mirror.example.com/nwjs

.PARAMETER ProjectPath
    MV 项目目录;提供时输出识别结果(形态/平台/当前随包版本/编辑器版本)。

.PARAMETER ListAvailable
    输出 nw.js 官方索引版本列表(stable 默认标记;lts 为 0.14.x 历史线仅展示,T10)。

.PARAMETER Channel
    -ListAvailable 的渠道过滤:Stable / Latest(缺省全部)。

.PARAMETER Arch
    架构过滤(x64 / arm64 / ia32),透传内核 --arch。

.PARAMETER Mirror
    自定义索引镜像基址(T19)。

.PARAMETER All
    列出不截断(缺省展示前 20 条)。
#>

[CmdletBinding()]
param(
    [string]$ProjectPath,
    [switch]$ListAvailable,
    [ValidateSet('Stable', 'Latest')][string]$Channel,
    [string]$Arch,
    [string]$Mirror,
    [switch]$All
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'MVNwjs.Common.ps1')

if (-not $ProjectPath -and -not $ListAvailable) {
    Write-Error '请至少指定 -ProjectPath 或 -ListAvailable 之一。'
    exit 1
}

$exitCode = 0

if ($ProjectPath) {
    $exitCode = [Math]::Max($exitCode, (Invoke-MVSharp -CliArgs @('detect', '--path', $ProjectPath)))
}

if ($ListAvailable) {
    $cliArgs = @('versions', '--platform', (Get-MVNwjsPlatform))
    if ($Channel) { $cliArgs += @('--channel', $Channel.ToLowerInvariant()) }
    if ($Arch)    { $cliArgs += @('--arch', $Arch) }
    if ($Mirror)  { $cliArgs += @('--mirror', $Mirror) }
    if ($All)     { $cliArgs += '--all' }
    $exitCode = [Math]::Max($exitCode, (Invoke-MVSharp -CliArgs $cliArgs))
}

exit $exitCode
