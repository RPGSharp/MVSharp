#!/usr/bin/env pwsh
#requires -Version 7.0

<#
.SYNOPSIS
    查看 RPG Maker MV 项目当前 nw.js 版本,并列出可升级的官方版本。

.DESCRIPTION
    对应 rpgmakermlinux-cicpoffs 的 --printrpgmakerlibversions / 版本选择能力。
    用法示例:
        pwsh cli/Get-MVNwjsVersion.ps1 -ProjectPath ~/games/MyGame
        pwsh cli/Get-MVNwjsVersion.ps1 -ListAvailable

.PARAMETER ProjectPath
    MV 项目目录。提供时输出该项目识别结果与当前随包运行时版本。

.PARAMETER ListAvailable
    输出 nw.js 官方索引中的 stable / latest / 历史 lts 版本。
#>

[CmdletBinding()]
param(
    [string]$ProjectPath,
    [switch]$ListAvailable
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'MVNwjs.Common.ps1')

if (-not $ProjectPath -and -not $ListAvailable) {
    Write-Error '请至少指定 -ProjectPath 或 -ListAvailable 之一。'
    exit 1
}

if ($ProjectPath) {
    if (-not (Test-MVProject -Path $ProjectPath)) {
        Write-Error "目录不是一个 RPG Maker MV 项目:$ProjectPath"
        exit 1
    }

    Write-Host "项目目录:$ProjectPath"
    # TODO: 输出随包运行时版本与打包状态(依赖 Core 侧 Detect 的实现,逻辑保持一致)。
    Write-Host '当前随包 nw.js 版本检测尚未实现(见 todos/TODO.md)。'
}

if ($ListAvailable) {
    $index = Get-MVNwjsReleaseIndex
    $platform = Get-MVNwjsPlatform
    Write-Host ''
    Write-Host "当前平台:$platform"
    # 官方索引含三条线(字段语义需人工确认,见 todos/TODO.md T10):
    #   stable  当前稳定版;latest 最新发版;legacy_lts 旧的 0.14.x LTS 线
    Write-Host "nw.js stable      : $($index.stable)"
    Write-Host "nw.js latest      : $($index.latest)"
    Write-Host "nw.js legacy LTS  : $($index.lts)(历史 0.14.x 线,含义待确认)"
    if ($index.versions) {
        Write-Host "完整版本数:$($index.versions.Count)(含各版本 win/linux/osx 架构文件矩阵)"
        Write-Host 'TODO: 按 -Channel/-Platform 过滤展示可选版本列表。'
    }
}
