# 命令行工具(PowerShell 7)

`cli/` 目录存放基于 PowerShell 7 的脚本,要求 `pwsh` 版本 ≥ 7.0(脚本内含 `#requires -Version 7.0`)。

## 脚本一览

| 脚本 | 职责 | 对应核心能力 |
| --- | --- | --- |
| `MVNwjs.Common.ps1` | 公共函数库(被 dot-source 引用):平台判定、MV 项目识别、版本索引获取、备份/回滚 | `MVSharp.Core` |
| `Get-MVNwjsVersion.ps1` | 查看项目当前版本 / 列出官方可用版本 | 版本查询 |
| `Update-MVNwjs.ps1` | 对打包状态项目执行**项目内替换**升级 | 策略 A |
| `Install-MVSharedNwjs.ps1` | 安装/更新用户级**共享运行时** | 策略 B |

## 使用示例

```powershell
# 查看官方 LTS / Latest 版本
pwsh cli/Get-MVNwjsVersion.ps1 -ListAvailable

# 将打包游戏升级到指定版本(先干跑看计划)
pwsh cli/Update-MVNwjs.ps1 -ProjectPath ~/games/MyGame -Version 0.91.0 -Channel Stable -DryRun

# 为开发工程安装共享运行时
pwsh cli/Install-MVSharedNwjs.ps1 -Version 0.91.0
```

## 当前状态(骨架)

已实现:参数解析与帮助、平台判定、MV 项目粗判(`data/system.json` 标志)、官方索引版本查询(stable/latest/lts 三线,语义映射待确认)。

未实现(以 `throw '尚未实现'` 显式失败,不静默):运行时文件清单替换、备份/回滚、下载与校验、共享目录管理。实现进度与待人工确认项统一记录在 `todos/TODO.md`。

## 脚本编写约定

- 中文注释齐全,`SYNOPSIS/DESCRIPTION` 注释块必填;
- 修改用户文件的动作必须先备份;
- 输出面向人类阅读:关键步骤 `Write-Host`,错误 `Write-Error` + 非零退出码;
- 逻辑尽量薄,复杂规则与 .NET 核心库保持一致(见[总体架构](./architecture.md))。
