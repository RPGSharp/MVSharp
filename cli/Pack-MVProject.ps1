#!/usr/bin/env pwsh
#requires -Version 7.0

<#
.SYNOPSIS
    将 MV 源工程打包(部署)为指定平台的游戏目录(路径 P)。

.DESCRIPTION
    薄入口(T8/T15):全部流程在 MVSharp.Core(MVProjectPacker),本脚本只做参数映射与透传。
    内核保证:源工程严格校验(Game.rpgproject 唯一依据)、布局对标编辑器导出(实测 §0)、
    任一步失败报错并清理半成品(退出码 5)。复制规则按 T20:除 Game.rpgproject 与 save/ 外全部复制,
    空目录不跳过。
    用法示例:
        pwsh cli/Pack-MVProject.ps1 -SourcePath ../demo/mmre1 -Platform linux
        pwsh cli/Pack-MVProject.ps1 -SourcePath ../demo/mmre1 -Platform win -Version 0.123.0 -OutDir ../out -Name MyGame

.PARAMETER SourcePath
    MV 源工程目录(含 Game.rpgproject)。

.PARAMETER Platform
    目标平台:win / osx / linux。

.PARAMETER Version
    要放入的 nw.js 版本(如 0.123.0);缺省由内核取该平台 stable(T6),脚本不自行拉索引。

.PARAMETER OutDir
    输出目录;缺省为 <SourcePath 同级>/<工程名>-<platform>(仅路径拼接便利,校验在内核)。

.PARAMETER Name
    游戏名:决定 Windows 主程序名与 macOS 包名(T4),缺省 Game。

.PARAMETER Package
    人工投递的正文包路径(.zip/.tar.gz,T19 离线渠道)。

.PARAMETER Mirror
    自定义索引/下载镜像基址(T19)。

.PARAMETER Sha256
    强制 SHA256 校验(T3)。
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SourcePath,
    [Parameter(Mandatory)][ValidateSet('win', 'osx', 'linux')][string]$Platform,
    [string]$Version,
    [string]$OutDir,
    [string]$Name,
    [string]$Package,
    [string]$Mirror,
    [switch]$Sha256
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'MVNwjs.Common.ps1')

if (-not $OutDir) {
    $leaf = [IO.Path]::GetFileName($SourcePath.TrimEnd('/', '\'))
    $OutDir = Join-Path ([IO.Path]::GetDirectoryName($SourcePath)) "$leaf-$Platform"
}

$cliArgs = @('pack', '--source', $SourcePath, '--out', $OutDir, '--platform', $Platform)
if ($Version) { $cliArgs += @('--version', $Version) }
if ($Name)    { $cliArgs += @('--name', $Name) }
if ($Package) { $cliArgs += @('--package', $Package) }
if ($Mirror)  { $cliArgs += @('--mirror', $Mirror) }
if ($Sha256)  { $cliArgs += '--sha256' }

# 内核输出直通:进度、布局说明与"打包失败(半成品已清理)"提示;退出码 5=失败已清理
exit (Invoke-MVSharp -CliArgs $cliArgs)
