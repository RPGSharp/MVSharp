# 总体架构

## 仓库结构

```
MVSharp/
├── MVSharp.slnx              # .NET 解决方案(参考 RPGSharp 的 slnx 格式)
├── Directory.Build.props     # 仓库级公共编译属性(net10.0 等)
├── src/                      # .NET 部分(可视化编辑器及其支撑库)
│   ├── MVSharp.Bases/        # 基础工具:版本解析等,无业务依赖
│   ├── MVSharp.Core/         # 核心逻辑:MV 项目识别、nw.js 发行源、打包与升级策略
│   ├── MVSharp.Editor/       # Avalonia 桌面编辑器,仅 UI 与交互
│   ├── MVSharp.Cli/          # headless 控制台宿主(dotnet 全局工具 `mvsharp`)
│   └── MVSharp.Test/         # xUnit 单元测试
├── cli/                      # PowerShell 7 脚本(命令行入口)
├── scripts/                  # 环境一键安装等仓库维护脚本(install.ps1)
├── docs/                     # mdbook 文档(本目录)
└── todos/                    # 设计稿与待办(本地,不入库,见 .gitignore)
```

## 分层与数据流

```
┌────────────────────┐   ┌────────────────────────┐
│ MVSharp.Editor     │   │ cli/*.ps1(薄入口)     │
│ (Avalonia UI)      │   │   └→ MVSharp.Cli 宿主  │
└─────────┬──────────┘   └───────────┬────────────┘
          │      共用同一 C# 内核      │
          ▼                          ▼
┌────────────────────────────────────────────┐
│ MVSharp.Core                               │
│  MVProject(识别)/ INwjsReleaseSource(版本)│
│  MVProjectPacker(打包)/ 项目内升级         │
│  CompatInjector(垫片)/ 共享运行时          │
└─────────────────┬──────────────────────────┘
                  ▼
          MVSharp.Bases(SemanticVersion 等)
```

设计原则(2026-12-22 已确认):

1. **单一 C# 内核**(T8 结论):PowerShell 脚本与 Avalonia 编辑器共用 MVSharp.Core,脚本通过 headless 宿主 `MVSharp.Cli` 调用;发布形态已定稿(T15):**dotnet 全局工具**(`PackAsTool` + `ToolCommandName=mvsharp`,用户需 .NET 10 运行时);平台差异、运行时文件清单、备份规则只在 Core 维护;
2. **UI 无业务**:编辑器项目只做绑定与交互,便于未来移动端(Avalonia)复用;
3. **可回滚优先**:一切修改用户文件的流程必须"先备份、后替换、失败回滚",兼容注入(package.json 复写 + `compat/mvsharp.js`)同样纳入回滚范围。

## 技术选型

| 组件 | 选型 | 理由 |
| --- | --- | --- |
| 运行时 | .NET 10 LTS | 当前受支持 LTS;本地 SDK 10.0.115 可直接构建 |
| UI | Avalonia 12.x + Semi.Avalonia(Semi Design 主题) | 跨桌面,规划移动端复用 |
| 测试 | xUnit | 与 RPGSharp 生态一致 |
| 脚本 | PowerShell 7 | 跨平台、与 .NET 同生态互操作方便 |
| 文档 | mdbook | 用户已定,中文内容 |
