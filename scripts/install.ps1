#!/usr/bin/env pwsh
#requires -Version 7.0

<#
.SYNOPSIS
    MVSharp 开发/运行环境一键安装脚本。

.DESCRIPTION
    安装并验证 MVSharp 所必需的环境组件:
      - Git                    (获取仓库)
      - .NET 10 SDK            (构建 Core/Cli/Editor,含运行时)
      - PowerShell 7           (本脚本运行前提,缺失时仅给出安装指引)
    可选:
      - mdbook                 (-IncludeDocTooling,文档本地预览)

    按操作系统分发安装器:
      Windows: winget(缺省回退 choco)
      macOS  : Homebrew(缺失时给出官方安装指引,不自动安装)
      Linux  : git 走发行版包管理器(apt/dnf/pacman/zypper),
               .NET 走官方 dotnet-install.sh(装到用户目录,无需 root)

    用法示例:
        pwsh scripts/install.ps1                    # 检测并安装缺失组件
        pwsh scripts/install.ps1 -CheckOnly         # 只检测不改动
        pwsh scripts/install.ps1 -IncludeDocTooling # 附带安装 mdbook

.PARAMETER CheckOnly
    仅检测当前环境并输出结论,不做任何安装。

.PARAMETER IncludeDocTooling
    额外安装文档预览工具 mdbook(仅贡献者需要)。

.PARAMETER Force
    已安装的组件也重新走一遍安装流程(用于修复损坏安装)。
#>

[CmdletBinding()]
param(
    [switch]$CheckOnly,
    [switch]$IncludeDocTooling,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# 期望的 .NET SDK 主版本(与 Directory.Build.props 的 net10.0 对应)
$script:RequiredDotnetMajor = 10

function Test-CommandExists {
    <#
    .SYNOPSIS
        检测命令在 PATH 中是否可用。
    #>
    [OutputType([bool])]
    param([Parameter(Mandatory)][string]$Name)

    return [bool](Get-Command $Name -ErrorAction SilentlyContinue)
}

function Get-DotnetSdkMajors {
    <#
    .SYNOPSIS
        返回本机已安装的 .NET SDK 主版本列表(无 SDK 时为空)。
    #>
    [OutputType([int[]])]
    param()

    if (-not (Test-CommandExists 'dotnet')) { return @() }
    $lines = dotnet --list-sdks 2>$null | ForEach-Object { ($_ -split '\.')[0] }
    return @($lines | ForEach-Object { [int]$_ } | Sort-Object -Unique)
}

function Install-OnWindows {
    <#
    .SYNOPSIS
        Windows:优先 winget,回退 choco。
    #>
    param([string[]]$Components)

    if (Test-CommandExists 'winget') {
        foreach ($c in $Components) {
            switch ($c) {
                'git'    { winget install --id Git.Git -e --accept-source-agreements --accept-package-agreements }
                'dotnet' { winget install --id Microsoft.DotNet.SDK.10 -e --accept-source-agreements --accept-package-agreements }
                default  { throw "未知组件:$c" }
            }
        }
        return
    }
    if (Test-CommandExists 'choco') {
        foreach ($c in $Components) {
            switch ($c) {
                'git'    { choco install git -y }
                'dotnet' { choco install dotnet-10-sdk -y }
                default  { throw "未知组件:$c" }
            }
        }
        return
    }
    throw 'Windows 下未找到 winget 或 choco,请手动安装 Git 与 .NET 10 SDK(https://git-scm.com / https://dotnet.microsoft.com/download)'
}

function Install-OnMacOs {
    <#
    .SYNOPSIS
        macOS:使用 Homebrew;brew 缺失时仅提示,不自动安装(涉及交互式授权)。
    #>
    param([string[]]$Components)

    if (-not (Test-CommandExists 'brew')) {
        throw '缺少 Homebrew。请先执行:/bin/bash -c "$(curl -fsSL https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh)" 再重跑本脚本'
    }
    foreach ($c in $Components) {
        switch ($c) {
            'git'    { brew list git --error-iff-empty 2>$null; if ($LASTEXITCODE) { brew install git } }
            'dotnet' { brew install --cask dotnet-sdk }
            default  { throw "未知组件:$c" }
        }
    }
}

function Get-LinuxPackageManager {
    <#
    .SYNOPSIS
        探测发行版包管理器(apt/dnf/pacman/zypper)。
    #>
    [OutputType([string])]
    param()

    foreach ($pm in 'apt-get', 'dnf', 'pacman', 'zypper') {
        if (Test-CommandExists $pm) { return $pm }
    }
    throw '未识别的 Linux 发行版包管理器(支持 apt/dnf/pacman/zypper),请手动安装'
}

function Install-OnLinux {
    <#
    .SYNOPSIS
        Linux:git 走发行版包管理器(需 sudo);.NET 走官方 dotnet-install.sh 装到用户目录,免 root。
    #>
    param([string[]]$Components)

    $sudo = if (Test-CommandExists 'sudo') { 'sudo' } else { '' }

    foreach ($c in $Components) {
        switch ($c) {
            'git' {
                $pm = Get-LinuxPackageManager
                switch ($pm) {
                    'apt-get' { Invoke-Expression "$sudo apt-get update -y"; Invoke-Expression "$sudo apt-get install -y git" }
                    'dnf'     { Invoke-Expression "$sudo dnf install -y git" }
                    'pacman'  { Invoke-Expression "$sudo pacman -S --noconfirm git" }
                    'zypper'  { Invoke-Expression "$sudo zypper install -y git" }
                }
            }
            'dotnet' {
                # 官方脚本安装 LTS 通道到 ~/.dotnet,避免发行版包源差异
                $installer = Join-Path ([IO.Path]::GetTempPath()) 'dotnet-install.sh'
                Invoke-WebRequest -Uri 'https://dot.net/v1/dotnet-install.sh' -OutFile $installer -UseBasicParsing
                & bash $installer --channel "10.0" --install-dir "$HOME/.dotnet"
                if ($LASTEXITCODE -ne 0) { throw 'dotnet-install.sh 执行失败' }
                Write-Host '请将以下两行加入 shell 配置后重开终端:' -ForegroundColor Yellow
                Write-Host '  export DOTNET_ROOT="$HOME/.dotnet"'
                Write-Host '  export PATH="$DOTNET_ROOT:$PATH"'
            }
            default { throw "未知组件:$c" }
        }
    }
}

function Install-Mdbook {
    <#
    .SYNOPSIS
        可选文档工具 mdbook:优先 cargo,其次 Linux 预编译二进制下载,其余平台给出手动指引。
    #>
    if (Test-CommandExists 'mdbook') { Write-Host 'mdbook 已存在,跳过'; return }

    if (Test-CommandExists 'cargo') {
        cargo install mdbook
        return
    }
    if ($IsLinux) {
        # 从 GitHub releases 下载预编译二进制(架构探测:x86_64/aarch64)
        $arch = ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture).ToString().ToLower()
        $rustArch = switch ($arch) { 'x64' { 'x86_64-unknown-linux-gnu' } 'arm64' { 'aarch64-unknown-linux-gnu' } default { $null } }
        if (-not $rustArch) { throw "不支持的 Linux 架构:$arch,请手动安装 mdbook" }
        $destDir = Join-Path $HOME '.local/bin'
        New-Item -ItemType Directory -Force -Path $destDir | Out-Null
        $tmp = Join-Path ([IO.Path]::GetTempPath()) 'mdbook.tar.gz'
        # 取最新 release 版本号
        $release = (Invoke-RestMethod 'https://api.github.com/repos/rust-lang/mdBook/releases/latest').tag_name
        Invoke-WebRequest "https://github.com/rust-lang/mdBook/releases/download/$release/mdbook-$release-$rustArch.tar.gz" -OutFile $tmp -UseBasicParsing
        tar -xzf $tmp -C $destDir mdbook
        Write-Host "mdbook 已安装到 $destDir/mdbook(若命令未生效请确认 $destDir 在 PATH 中)"
        return
    }
    throw '当前平台无法自动安装 mdbook,请参考 https://rust-lang.github.io/mdBook/introduction/installation.html 手动安装'
}

# ════════════════════════════ 主流程 ════════════════════════════

Write-Host '── MVSharp 环境检测 ──'

# 1. PowerShell 7:本脚本运行前提,缺失根本到不了这里,仅提示版本满足情况
Write-Host ("PowerShell  : {0} ✔(脚本要求 ≥7.0)" -f $PSVersionTable.PSVersion)

$need = [System.Collections.Generic.List[string]]::new()

# 2. Git
if ((Test-CommandExists 'git') -and -not $Force) {
    Write-Host "Git         : $(git --version) ✔"
} else {
    Write-Host 'Git         : 缺失 ✘'
    $need.Add('git')
}

# 3. .NET SDK(主版本满足)
$installedMajors = Get-DotnetSdkMajors
if (($installedMajors -contains $script:RequiredDotnetMajor -or ($installedMajors | Where-Object { $_ -gt $script:RequiredDotnetMajor })) -and -not $Force) {
    Write-Host ".NET SDK    : 已安装满足版本(需要 $($script:RequiredDotnetMajor).x)✔"
} else {
    Write-Host ".NET SDK    : 缺少 $($script:RequiredDotnetMajor).x ✘"
    $need.Add('dotnet')
}

if ($CheckOnly) {
    if ($need.Count -eq 0) { Write-Host '检测通过,无需安装。'; exit 0 }
    Write-Host "待安装组件:$($need -join ', ')(去掉 -CheckOnly 执行安装)"; exit 1
}

if ($need.Count -eq 0) {
    Write-Host '所有必需组件已就绪,无需安装。'
} else {
    Write-Host ''
    Write-Host "── 开始安装:$($need -join ', ') ──"
    $needArray = @($need)
    if ($IsWindows) { Install-OnWindows -Components $needArray }
    elseif ($IsMacOS) { Install-OnMacOs -Components $needArray }
    elseif ($IsLinux) { Install-OnLinux -Components $needArray }
    else { throw '无法识别的操作系统' }
}

# 4. 可选文档工具
if ($IncludeDocTooling) {
    Write-Host ''
    Write-Host '── 安装 mdbook(文档预览)──'
    Install-Mdbook
}

Write-Host ''
Write-Host '── 完成,建议重开终端后验证 ──'
Write-Host '  git --version'
Write-Host '  dotnet --list-sdks'
Write-Host '随后即可按 README 快速开始构建与运行。'
