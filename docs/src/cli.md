# 命令行工具(PowerShell 7)

`cli/` 目录存放基于 PowerShell 7 的脚本,要求 `pwsh` 版本 ≥ 7.0(脚本内含 `#requires -Version 7.0`)。环境缺失时可先运行仓库维护脚本 `pwsh scripts/install.ps1` 一键检测并安装 Git 与 .NET 10 SDK。

## 脚本一览

| 脚本 | 职责 | 对应核心能力 |
| --- | --- | --- |
| `MVNwjs.Common.ps1` | 公共函数库(被 dot-source 引用):内核宿主解析(`mvsharp` 全局工具优先,回退 `dotnet run`)、参数透传与退出码回传、按渠道解析目标版本 | `MVSharp.Cli` |
| `Get-MVNwjsVersion.ps1` | 查看项目当前版本 / 列出官方可用版本 | 版本查询 |
| `Pack-MVProject.ps1` | 源工程 → 平台打包目录(唯一依据 `Game.rpgproject`,失败报错) | 路径 P |
| `Update-MVNwjs.ps1` | 对打包状态项目执行**项目内替换**升级 | 路径 A |
| `Install-MVSharedNwjs.ps1` | 安装/更新用户级**共享运行时** | 路径 B |

## 与 .NET 内核的关系(已确认)

脚本定位为**薄入口**:环境检测、参数收集、进度展示,实际逻辑经 headless 宿主 `MVSharp.Cli` 调用 `MVSharp.Core`(见[总体架构](./architecture.md))。发布形态已确认(T15),并已实测(2026-12-22):

```powershell
dotnet pack src/MVSharp.Cli -c Release          # 产物在 nupkg/
dotnet tool install -g MVSharp.Cli --add-source nupkg/   # 安装后可直接用 mvsharp 命令
```

> 注意(2026-12-22 实测):本地重复 pack 同一版本号时,`dotnet tool update` 会命中 NuGet 全局缓存装到旧包;更新开发版需先 `dotnet tool uninstall -g MVSharp.Cli` 并删除 `~/.nuget/packages/mvsharp.cli`(Windows 为 `%USERPROFILE%\.nuget\packages\mvsharp.cli`)再 install,或直接升版本号。

所有子命令支持 `--help`/`-h`(打印总用法,零网络零写入);`mvsharp` 顶层无参同样输出用法。

薄入口脚本优先调用 `mvsharp` 全局工具,未安装时自动回退 `dotnet run --project src/MVSharp.Cli`(开发期过渡形态);识别/索引/备份/回滚逻辑一律在 Core,PowerShell 侧不重复实现。用户需具备 .NET 10 运行时。

## 使用示例

```powershell
# 查看官方 LTS / Latest 版本
pwsh cli/Get-MVNwjsVersion.ps1 -ListAvailable

# 直接调用内核:指定架构 + 自定义镜像源(T19)
dotnet run --project src/MVSharp.Cli -- versions --platform linux --arch x64 --mirror https://mirror.example.com/nwjs

# 将打包游戏升级到指定版本(先干跑看计划)
pwsh cli/Update-MVNwjs.ps1 -ProjectPath ~/games/MyGame -Version 0.91.0 -Channel Stable -DryRun

# 为开发工程安装共享运行时
pwsh cli/Install-MVSharedNwjs.ps1 -Version 0.91.0
```

## 当前状态(实现中)

已实现:参数解析与帮助、平台判定、MV 项目识别(源工程/打包目录/纯数据导出三形态,大小写敏感)、随包版本探测(Windows/Linux 二进制扫描:独立版本串紧邻 `nw`/`%webkit_ver` 标记,或内嵌片段 `process.versions['nw'] = '<ver>';`(T12 人工确认 2026-12-22,覆盖 0.122+ 形态);macOS 经索引 chromium 版本反查)、官方索引版本查询(stable 默认标记,lts 仅展示,`--mirror` 自定义镜像源 T19)、SHA256 数据获取(SHASUMS256.txt)、**源工程打包 `pack`**(路径 P:官方/镜像/人工投递 `--package` 取包,SharpCompress 解 zip/tar.gz,`--sha256` 可选校验,`--name` 定游戏名;退出码 5=打包失败且半成品已清理)。

**打包目录项目内升级 `upgrade`** 已实现(路径 A:临时目录取包解压→游戏目录文件**先移动备份再覆盖**,失败自动回滚;T4 Windows 主程序保名、T5 保守覆盖不清理残留、T14 macOS Versions 整树+Info.plist 版本键就地同步;`--dry-run` 只出计划零写入、`--package` 离线投递(T19 人工投递渠道,单测验证零网络)、`--backup` 自定义备份目录;退出码 6=升级失败已自动回滚)。

**共享运行时 `runtime`(路径 B)已实现**:`runtime install`(`--version/--platform/--arch/--package/--mirror/--sha256/--root/--force`,同卷 staging 原子发布,已存在幂等跳过)、`runtime list`(版本降序)、`runtime command --path <源工程>`(仅生成可复制的启动命令,**不改 MV 编辑器 F5 配置**);共享根默认 Windows `%LOCALAPPDATA%\MVSharp\nwjs`、Linux `~/.local/share/MVSharp/nwjs`、macOS `~/Library/Application Support/MVSharp/nwjs`,布局 `<platform>/<version>/`;`--package` 离线投递同样经单测验证零网络;退出码 7=安装/定位失败(正式目录不受影响)。

未实现(显式失败,不静默):兼容注入(T13)的**差异规则内容**——机制骨架(`CompatInjector`:注入形态/备份/回滚/幂等/升级挂接)已实现并有单测覆盖,规则表 §2/§4 人工口述整理中,定稿前升级明确提示"未注入"、不触碰 package.json 与 index.html。实现进度与待人工确认项记录在仓库维护清单(本地 `todos/TODO.md`,不入库)。

## 脚本编写约定

- 中文注释齐全,`SYNOPSIS/DESCRIPTION` 注释块必填;
- 修改用户文件的动作必须先备份;
- 输出面向人类阅读:关键步骤 `Write-Host`,错误 `Write-Error` + 非零退出码;
- 逻辑尽量薄,复杂规则与 .NET 核心库保持一致(见[总体架构](./architecture.md))。
