#!/usr/bin/env pwsh
#requires -Version 7.0

<#
.SYNOPSIS
    将"打包状态"的 RPG Maker MV 游戏目录内的 nw.js 运行时升级到指定版本(路径 A,项目内替换)。

.DESCRIPTION
    薄入口(T8/T15):全部流程在 MVSharp.Core(ProjectInplaceUpgrader),本脚本只做参数映射与透传。
    内核流程:识别 → 临时目录取包(官方→镜像→-Package 人工投递,SHA256 可选)→ **先移动备份再覆盖**
    (Windows 主程序保名 T4;保守覆盖不清残留 T5;macOS Versions 整树 + Info.plist 版本键 T14)
    → 任一步失败自动回滚(退出码 6,游戏目录恢复原样)。游戏数据与根 package.json 不受触碰。
    用法示例:
        pwsh cli/Update-MVNwjs.ps1 -ProjectPath ~/games/MyGame                      # 升级到 stable 默认版本
        pwsh cli/Update-MVNwjs.ps1 -ProjectPath ~/games/MyGame -Version 0.96.0
        pwsh cli/Update-MVNwjs.ps1 -ProjectPath ~/games/MyGame -DryRun              # 只输出替换计划,零写入

.PARAMETER ProjectPath
    已打包的 MV 游戏目录(识别口径与退出码约定见 docs/src/cli.md)。

.PARAMETER Version
    目标 nw.js 版本号(如 0.96.0);缺省按 -Channel 从内核索引解析(T6:默认 stable)。

.PARAMETER Channel
    未指定 -Version 时的渠道:Stable / Latest。

.PARAMETER DryRun
    干跑:输出计划(备份位置、覆盖/新增清单),不修改任何文件。

.PARAMETER BackupDirectory
    备份目录;缺省为项目根内 mvsharp-backup-<时间戳>。

.PARAMETER Package
    人工投递的正文包路径(.zip/.tar.gz,T19 离线渠道)。

.PARAMETER Mirror
    自定义索引/下载镜像基址(T19)。

.PARAMETER Sha256
    强制 SHA256 校验(T3)。
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ProjectPath,
    [string]$Version,
    [ValidateSet('Stable', 'Latest')][string]$Channel = 'Stable',
    [switch]$DryRun,
    [string]$BackupDirectory,
    [string]$Package,
    [string]$Mirror,
    [switch]$Sha256
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'MVNwjs.Common.ps1')

if (-not $Version) {
    $Version = Resolve-MVSharpVersion -Channel $Channel
    Write-Host "未指定 -Version,按 $Channel 渠道解析为:$Version"
}

$cliArgs = @('upgrade', '--path', $ProjectPath, '--version', $Version)
if ($DryRun)            { $cliArgs += '--dry-run' }
if ($BackupDirectory)   { $cliArgs += @('--backup', $BackupDirectory) }
if ($Package)           { $cliArgs += @('--package', $Package) }
if ($Mirror)            { $cliArgs += @('--mirror', $Mirror) }
if ($Sha256)            { $cliArgs += '--sha256' }

# 内核保证:退出码 0=升级完成(备份路径已打印);6=失败且已自动回滚;其余见 docs/src/cli.md
exit (Invoke-MVSharp -CliArgs $cliArgs)
