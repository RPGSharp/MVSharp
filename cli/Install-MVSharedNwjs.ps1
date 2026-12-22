#!/usr/bin/env pwsh
#requires -Version 7.0

<#
.SYNOPSIS
    为"开发阶段"的 MV 编辑工程安装/更新用户级共享 nw.js 运行时。

.DESCRIPTION
    与 Update-MVNwjs.ps1(项目内替换,面向打包状态)互补:
    共享运行时安装到用户目录,多个工程复用,升级只更新一份。
    安装根目录、版本共存与清理策略未定稿,见 todos/design/nwjs-upgrade-design.md。
    用法示例:
        pwsh cli/Install-MVSharedNwjs.ps1                        # 安装 Stable 最新版
        pwsh cli/Install-MVSharedNwjs.ps1 -Version 0.91.0 -Channel Stable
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
    # TODO: 扫描共享运行时安装根目录并列出已装版本(与 Core 侧 SharedNwjsRuntimeManager 行为一致)。
    Write-Host '共享运行时列表尚未实现,见 todos/TODO.md。'
    exit 0
}

if (-not $Version) {
    $index = Get-MVNwjsReleaseIndex
    # 注:lts 字段为 0.14.x 历史线,默认渠道映射待人工确认(T6/T10)
    $Version = if ($Channel -eq 'Stable') { $index.stable } else { $index.latest }
}

$platform = Get-MVNwjsPlatform
Write-Host "将在 $platform 安装共享 nw.js 运行时 v$Version($Channel)"

# TODO: 实现:下载 zip → 解压到临时目录 → 原子移动到 <共享根>/<版本>/;已存在时询问覆盖或跳过。
throw '共享运行时安装尚未实现,见 todos/design/nwjs-upgrade-design.md'
