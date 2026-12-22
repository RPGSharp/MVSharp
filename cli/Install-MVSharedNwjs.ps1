#!/usr/bin/env pwsh
#requires -Version 7.0

<#
.SYNOPSIS
    为"开发阶段"的 MV 编辑工程安装/更新用户级共享 nw.js 运行时(路径 B)。

.DESCRIPTION
    薄入口(T8/T15):共享运行时的安装根目录、原子发布与清理策略在 MVSharp.Core
    (SharedNwjsRuntimeManager,**尚未实现**,todos/TODO.md 二节)。内核就绪前本脚本经
    `mvsharp runtime` 透出显式"尚未实现"(退出码 4),绝不静默假装成功。
    与 Update-MVNwjs.ps1(路径 A,项目内替换)互补:共享运行时多个工程复用,只更新一份;
    已确认(T 系列):仅生成启动命令,不改 MV 编辑器 F5 配置。
    用法示例:
        pwsh cli/Install-MVSharedNwjs.ps1                        # stable 默认版本(待内核)
        pwsh cli/Install-MVSharedNwjs.ps1 -Version 0.96.0
        pwsh cli/Install-MVSharedNwjs.ps1 -ListInstalled
#>

[CmdletBinding()]
param(
    [string]$Version,
    [ValidateSet('Stable', 'Latest')][string]$Channel = 'Stable',
    [switch]$ListInstalled
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'MVNwjs.Common.ps1')

if ($ListInstalled) {
    exit (Invoke-MVSharp -CliArgs @('runtime', 'list'))
}

if (-not $Version) {
    $Version = Resolve-MVSharpVersion -Channel $Channel
    Write-Host "未指定 -Version,按 $Channel 渠道解析为:$Version"
}

Write-Host "将在 $(Get-MVNwjsPlatform) 安装共享 nw.js 运行时 v$Version($Channel)"
exit (Invoke-MVSharp -CliArgs @('runtime', 'install', '--version', $Version))
