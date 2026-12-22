# MVSharp

为 **RPG Maker MV** 项目升级 **nw.js** 运行时的工具集:PowerShell 7 命令行 + Avalonia 可视化编辑器双入口。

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

## 仓库结构

```
MVSharp/
├── MVSharp.slnx          # .NET 解决方案(Bases/Core/Editor/Test 四层)
├── src/                  # Avalonia 可视化编辑器及其支撑库
├── cli/                  # PowerShell 7 升级脚本
├── docs/                 # mdbook 中文文档
└── todos/                # 设计稿与待办(本地,不入库)
```

## 快速开始

```bash
# 构建与测试(.NET 10 SDK)
dotnet build MVSharp.slnx
dotnet test MVSharp.slnx

# 运行编辑器(Avalonia)
dotnet run --project src/MVSharp.Editor

# 命令行(PowerShell 7)
pwsh cli/Get-MVNwjsVersion.ps1 -ListAvailable
pwsh cli/Update-MVNwjs.ps1 -ProjectPath /path/to/game -Version 0.91.0 -DryRun

# 本地预览文档
mdbook serve docs
```

## 当前状态

仓库处于**骨架阶段**:结构与流程已就绪,核心升级逻辑以显式"尚未实现"标注。未定稿的设计问题集中在 `todos/TODO.md`,遵循"不清楚处询问人工、不自行猜测"的约定。详见 [docs/src/intro.md](docs/src/intro.md)。
