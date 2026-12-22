#!/usr/bin/env pwsh
#requires -Version 7.0

<#
.SYNOPSIS
    MVSharp 命令行公共函数库(供 cli 目录下各脚本 dot-source 引用)。

.DESCRIPTION
    已确认(T8/T15):PowerShell 脚本一律为**薄入口**,所有业务逻辑在 MVSharp.Core,
    经 MVSharp.Cli(headless,发布为 dotnet 全局工具 `mvsharp`)透出。
    本库只做两件事:
      - Invoke-MVSharp     :解析宿主(mvsharp 全局工具优先,仓库内 dotnet run 过渡)并透传参数/输出/退出码;
      - Invoke-MVSharpJson :同上,追加 --json 并解析为对象(供脚本侧编排,如按渠道解析版本号)。
    识别/备份/回滚等逻辑不在 PowerShell 侧重复实现,避免与 Core 口径漂移。
#>

Set-StrictMode -Version Latest

function Get-MVNwjsPlatform {
    <#
    .SYNOPSIS
        返回当前操作系统对应的 nw.js 平台标识(win / osx / linux),仅用于填 CLI 参数,非项目识别。
    #>
    [OutputType([string])]
    param()

    if ($IsWindows) { return 'win' }
    if ($IsMacOS)   { return 'osx' }
    if ($IsLinux)   { return 'linux' }
    throw '无法识别的操作系统平台'
}

function Resolve-MVSharpHost {
    <#
    .SYNOPSIS
        定位内核宿主:全局工具 mvsharp 优先;未安装时回退仓库源码 dotnet run(T15 过渡形态)。
    .OUTPUT
        @{ Command = <exe>; Prefix = <dotnet run 前置参数数组或空> }
    #>
    [OutputType([hashtable])]
    param()

    $tool = Get-Command mvsharp -ErrorAction SilentlyContinue
    if ($tool) {
        return @{ Command = $tool.Source; Prefix = @() }
    }

    $proj = Join-Path $PSScriptRoot '..' 'src' 'MVSharp.Cli' |
        ForEach-Object { (Resolve-Path -LiteralPath $_ -ErrorAction SilentlyContinue).Path }
    if (-not $proj) {
        throw "未找到 mvsharp 全局工具,且当前仓库缺少 src/MVSharp.Cli;请先 dotnet tool install -g MVSharp.Cli(见 docs/src/cli.md)"
    }

    return @{ Command = 'dotnet'; Prefix = @('run', '--project', $proj, '--') }
}

function Invoke-MVSharp {
    <#
    .SYNOPSIS
        调用 MVSharp.Cli 子命令,输出直通控制台,返回内核退出码。
    .PARAMETER CliArgs
        子命令及其参数数组,如 @('upgrade', '--path', $dir)。
    #>
    [OutputType([int])]
    param(
        [Parameter(Mandatory)][string[]]$CliArgs
    )

    $host_ = Resolve-MVSharpHost
    # 输出直通宿主(不进函数管道),函数值只回传内核退出码
    & $host_.Command @($host_.Prefix + $CliArgs) 2>&1 | Out-Host
    return $LASTEXITCODE
}

function Invoke-MVSharpJson {
    <#
    .SYNOPSIS
        以 --json 调用 MVSharp.Cli 并解析输出为对象(失败返回 $null;人类可读输出被本函数截获,不再直通)。
    .PARAMETER CliArgs
        子命令及其参数数组(无需自带 --json)。
    #>
    [OutputType([psobject])]
    param(
        [Parameter(Mandatory)][string[]]$CliArgs
    )

    $host_ = Resolve-MVSharpHost
    $lines = & $host_.Command @($host_.Prefix + $CliArgs + @('--json'))
    if ($LASTEXITCODE -ne 0) {
        Write-Error "mvsharp $($CliArgs[0]) 执行失败(退出码 $LASTEXITCODE)"
        return $null
    }

    return ($lines -join [Environment]::NewLine | ConvertFrom-Json)
}

function Resolve-MVSharpVersion {
    <#
    .SYNOPSIS
        未显式指定 -Version 时,按渠道经内核索引取目标版本(数据口径全部来自 Core,脚本不自行拉索引)。
    .PARAMETER Channel
        Stable / Latest(对应 CLI --channel;stable 为默认,T6/T10)。
    #>
    [OutputType([string])]
    param(
        [ValidateSet('Stable', 'Latest')][string]$Channel = 'Stable'
    )

    $releases = @((Invoke-MVSharpJson @('versions', '--platform', (Get-MVNwjsPlatform), '--channel', $Channel.ToLowerInvariant())))
    if ($releases.Count -eq 0) { throw "索引中没有 $Channel 渠道的可用版本,请显式指定 -Version" }

    # 渠道内的缺省目标:优先带对应标记的条目(T6:stable 默认),无标记时退回列表首条(从新到旧)
    $flag = $Channel.ToLowerInvariant()
    $pick = $releases | Where-Object { $_.$flag } | Select-Object -First 1
    if (-not $pick) { $pick = $releases[0] }
    return $pick.version
}
