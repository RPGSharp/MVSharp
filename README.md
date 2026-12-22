# MVSharp

为 **RPG Maker MV** 项目升级 **nw.js** 运行时的工具集:PowerShell 7 命令行 + Avalonia(**Semi Design** 主题)可视化编辑器双入口。

- 参考项目:[rpgmakermlinux-cicpoffs](https://github.com/bakustarver/rpgmakermlinux-cicpoffs)(借鉴代码思路、功能与 UI,非完整实现,仅支持 RPG Maker MV)
- 运行时目标:[nw.js](https://github.com/nwjs/nw.js) 官方发行包
- 许可证:[MIT](LICENSE)

## 功能定位(规划)

| 能力 | 入口 |
| --- | --- |
| 识别 MV 项目、查看随包 nw.js 版本 | CLI / 编辑器 |
| 列出官方可用版本(LTS / Latest) | CLI / 编辑器 |
| 打包状态游戏:**项目内替换**升级(备份 + 回滚) | CLI / 编辑器 |
| 开发阶段:**共享运行时**安装与版本共存 | CLI / 编辑器 |

支持平台:Windows / macOS / Linux(编辑器后续规划移动端,同基于 Avalonia)。

## 环境要求

| 组件 | 要求 | 用途 |
| --- | --- | --- |
| **PowerShell 7** | **必须安装**(`pwsh` ≥ 7.0) | 命令行入口与安装脚本的运行前提(`cli/`、`scripts/` 下脚本均声明 `#requires -Version 7.0`) |
| Git | 必须 | 获取仓库 |
| .NET 10 SDK | 必须 | 构建 Core/Cli/Editor,运行 headless 宿主 |
| mdbook | 可选 | 本地预览 `docs/` 文档 |

> Windows 若未安装 PowerShell 7,可先执行 `winget install --id Microsoft.PowerShell`(或在 Microsoft Store 安装“PowerShell”)。

### 一键安装环境

```bash
pwsh scripts/install.ps1            # 检测并安装缺失的 Git / .NET 10 SDK
pwsh scripts/install.ps1 -CheckOnly # 只检测不改动
```

脚本按操作系统分发安装器:Windows 用 winget(回退 choco),macOS 用 Homebrew,Linux 下 git 走发行版包管理器、.NET 走官方 `dotnet-install.sh`(装到用户目录,无需 root)。加 `-IncludeDocTooling` 可附带安装 mdbook。

## 仓库结构

```
MVSharp/
├── MVSharp.slnx          # .NET 解决方案(Bases/Core/Cli/Editor/Test)
├── src/                  # Avalonia 可视化编辑器及其支撑库(含 headless 宿主 Cli)
├── cli/                  # PowerShell 7 升级脚本(薄入口,调用 mvsharp 全局工具)
├── scripts/              # 环境安装等仓库维护脚本
├── docs/                 # mdbook 中文文档
└── todos/                # 设计稿与待办(本地,不入库)
```

## 快速开始

```bash
# 0. 一键安装必要环境(需已具备 PowerShell 7,见上文)
pwsh scripts/install.ps1

# 构建与测试(.NET 10 SDK)
dotnet build MVSharp.slnx
dotnet test MVSharp.slnx

# 运行编辑器(Avalonia;可直传项目目录启动即入卡)
dotnet run --project src/MVSharp.Editor
dotnet run --project src/MVSharp.Editor -- /path/to/game

# 命令行(PowerShell 7)
pwsh cli/Get-MVNwjsVersion.ps1 -ListAvailable
pwsh cli/Update-MVNwjs.ps1 -ProjectPath /path/to/game -Version 0.91.0 -DryRun

# 可选:安装 headless 内核为全局工具(脚本会自动优先使用它)
dotnet pack src/MVSharp.Cli -c Release
dotnet tool install -g MVSharp.Cli --add-source nupkg/
mvsharp detect --path /path/to/game

# 本地预览文档
mdbook serve docs
```

## 当前状态

仓库处于**实现阶段**:项目识别(`mvsharp detect`)、版本索引查询(`mvsharp versions`,stable 默认,支持 `--mirror` 自定义镜像)、源工程打包(`mvsharp pack`,路径 P,支持 `--package` 离线正文包与 `--sha256` 校验)、打包目录项目内升级(`mvsharp upgrade`,路径 A:先备份后替换、失败自动回滚、支持 `--dry-run`)与共享运行时(`mvsharp runtime install|list|command`,路径 B)均已可用并通过联网实测;Avalonia 编辑器已接线完成(单窗口双栏、多选批量、日志持久化、回滚确认),全部按钮链路经真机 XTEST 点击点验(2026-12-22);CI(Linux/Windows 构建测试 + mdbook 渲染检查)与图标资源已就绪。兼容注入(T13 差异规则表)按人工口述整理中。设计问题 T1–T20 已全部人工确认闭合,剩余工作见 `todos/TODO.md`,遵循"不清楚处询问人工、不自行猜测"的约定。详见 [docs/src/intro.md](docs/src/intro.md)。
