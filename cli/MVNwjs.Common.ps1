#!/usr/bin/env pwsh
#requires -Version 7.0

<#
.SYNOPSIS
    MVSharp 命令行公共函数库(供 cli 目录下各脚本 dot-source 引用)。

.DESCRIPTION
    存放与 MVSharp.Core 对应的 PowerShell 侧公共逻辑:
      - MV 项目识别
      - 当前随包 nw.js 版本检测
      - nw.js 官方版本索引获取
      - 运行时备份/回滚辅助
    命名约定:动词-名词,与 PowerShell 标准动词保持一致。
#>

Set-StrictMode -Version Latest

# 共享运行时的默认安装根目录(用户级,设计定稿前可调整,见 todos/design/nwjs-upgrade-design.md)
$script:SharedRuntimeRoot = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'MVSharp/nwjs'

function Get-MVNwjsPlatform {
    <#
    .SYNOPSIS
        返回当前操作系统对应的 nw.js 平台标识(win / osx / linux)。
    #>
    [OutputType([string])]
    param()

    if ($IsWindows) { return 'win' }
    if ($IsMacOS)   { return 'osx' }
    if ($IsLinux)   { return 'linux' }
    throw "无法识别的操作系统平台"
}

function Test-MVProject {
    <#
    .SYNOPSIS
        检测给定目录是否为 RPG Maker MV 项目(依据标志文件粗判,精细判定待实现)。
    #>
    [OutputType([bool])]
    param(
        [Parameter(Mandatory)][string]$Path
    )

    # MV 项目的最小特征:www/data/system.json 或 data/system.json(打包态在根目录)
    $candidates = @(
        (Join-Path $Path 'data/system.json'),
        (Join-Path $Path 'www/data/system.json')
    )
    return [bool]($candidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf })
}

function Get-MVNwjsReleaseIndex {
    <#
    .SYNOPSIS
        从 nwjs 官方 versions 索引获取 LTS / Latest 版本号。
    .DESCRIPTION
        数据源:https://nwjs.io/versions.json。
        TODO: 支持镜像源回退与本地缓存(待确认,见 todos/);失败时给出明确诊断信息。
    #>
    [OutputType([pscustomobject])]
    param(
        [string]$IndexUri = 'https://nwjs.io/versions.json'
    )

    try {
        return Invoke-RestMethod -Uri $IndexUri -TimeoutSec 30
    }
    catch {
        throw "获取 nw.js 版本索引失败:$($_.Exception.Message)(请检查网络或稍后重试)"
    }
}

function New-MVRuntimeBackup {
    <#
    .SYNOPSIS
        为待替换的运行时文件创建带时间戳的备份目录。
    #>
    [OutputType([string])]
    param(
        [Parameter(Mandatory)][string]$ProjectPath,
        [Parameter(Mandatory)][string[]]$RuntimeFiles
    )

    # TODO: 完整实现:仅备份将被覆盖的运行时文件,保留目录结构,返回备份根目录。
    throw 'New-MVRuntimeBackup 尚未实现,见 todos/design/nwjs-upgrade-design.md'
}

function Restore-MVRuntimeBackup {
    <#
    .SYNOPSIS
        从备份目录回滚运行时文件。
    #>
    param(
        [Parameter(Mandatory)][string]$ProjectPath,
        [Parameter(Mandatory)][string]$BackupPath
    )

    # TODO: 与 New-MVRuntimeBackup 配对实现。
    throw 'Restore-MVRuntimeBackup 尚未实现,见 todos/design/nwjs-upgrade-design.md'
}
