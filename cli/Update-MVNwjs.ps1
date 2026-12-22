#!/usr/bin/env pwsh
#requires -Version 7.0

<#
.SYNOPSIS
    将"打包状态"的 RPG Maker MV 游戏目录内的 nw.js 运行时升级到指定版本(项目内替换策略)。

.DESCRIPTION
    对应 rpgmakermlinux-cicpoffs 的 --updatenwjs / --nwjsversion 能力。
    流程:识别项目 → 备份现有运行时 → 下载目标版本 zip → 解压 → 仅替换运行时相关文件 → 校验;
    任一步失败自动回滚备份。游戏数据(data/www 等)不受影响。
    用法示例:
        pwsh cli/Update-MVNwjs.ps1 -ProjectPath ~/games/MyGame                      # 升级到推荐版本(策略待定)
        pwsh cli/Update-MVNwjs.ps1 -ProjectPath ~/games/MyGame -Version 0.91.0 -Channel Stable
        pwsh cli/Update-MVNwjs.ps1 -ProjectPath ~/games/MyGame -DryRun              # 只演示将做什么

.PARAMETER ProjectPath
    已打包的 MV 游戏目录(含随包 nw.js 运行时)。

.PARAMETER Version
    目标 nw.js 版本号,如 0.91.0。缺省时按 -Channel 取官方索引最新值。

.PARAMETER Channel
    发布渠道:Stable(LTS)或 Latest。缺省 Stable。

.PARAMETER DryRun
    只输出计划(备份位置、将替换的文件清单),不修改任何文件。
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ProjectPath,
    [string]$Version,
    [ValidateSet('Stable', 'Latest')][string]$Channel = 'Stable',
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'MVNwjs.Common.ps1')

# ── 1. 前置检查 ────────────────────────────────────────────────
if (-not (Test-MVProject -Path $ProjectPath)) {
    Write-Error "目录不是一个 RPG Maker MV 项目:$ProjectPath"
    exit 1
}

$platform = Get-MVNwjsPlatform
Write-Host "目标平台:$platform,渠道:$Channel"

# ── 2. 解析目标版本 ────────────────────────────────────────────
if (-not $Version) {
    $index = Get-MVNwjsReleaseIndex
    # 注:官方索引的 lts 字段为 0.14.x 历史线;"默认推荐版本取哪条线"待人工确认(T6/T10)
    $Version = if ($Channel -eq 'Stable') { $index.stable } else { $index.latest }
    Write-Host "未指定版本,采用官方索引 $Channel 版本:$Version"
}

# ── 3. 执行升级(骨架,核心步骤待实现)────────────────────────
if ($DryRun) {
    Write-Host '[DryRun] 计划:备份现有运行时 → 下载 nw.js'
    Write-Host '[DryRun] 运行时文件清单与替换规则尚未实现,见 todos/design/nwjs-upgrade-design.md。'
    exit 0
}

# TODO: 实现顺序与 MVSharp.Core.ProjectInplaceUpgrader 保持一致:
#   1. New-MVRuntimeBackup 备份将被覆盖的运行时文件;
#   2. 下载 zip 到临时目录(带进度与 SHA256 校验,校验强度待设计定稿);
#   3. 解压并按平台清单替换(Windows 注意 Game.exe 包装与文件占用);
#   4. package.json 兼容性检查与必要迁移(策略待定,询问人工);
#   5. 失败时 Restore-MVRuntimeBackup 回滚并保留备份目录。
throw '项目内升级尚未实现,见 todos/design/nwjs-upgrade-design.md'
