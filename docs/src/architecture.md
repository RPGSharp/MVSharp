# 总体架构

## 仓库结构

```
MVSharp/
├── MVSharp.slnx              # .NET 解决方案(参考 RPGSharp 的 slnx 格式)
├── Directory.Build.props     # 仓库级公共编译属性(net10.0 等)
├── src/                      # .NET 部分(可视化编辑器及其支撑库)
│   ├── MVSharp.Bases/        # 基础工具:版本解析等,无业务依赖
│   ├── MVSharp.Core/         # 核心逻辑:MV 项目识别、nw.js 发行源、两种升级策略
│   ├── MVSharp.Editor/       # Avalonia 桌面编辑器,仅 UI 与交互
│   └── MVSharp.Test/         # xUnit 单元测试
├── cli/                      # PowerShell 7 脚本(命令行入口)
├── docs/                     # mdbook 文档(本目录)
└── todos/                    # 设计稿与待办(本地,不入库,见 .gitignore)
```

## 分层与数据流

```
┌────────────────────┐   ┌────────────────────┐
│ MVSharp.Editor     │   │ cli/*.ps1          │
│ (Avalonia UI)      │   │ (PowerShell 7)     │
└─────────┬──────────┘   └─────────┬──────────┘
          │      共享同一套规则      │
          ▼                        ▼
┌────────────────────────────────────────────┐
│ MVSharp.Core                               │
│  MVProject(识别)/ INwjsReleaseSource(版本)│
│  ProjectInplaceUpgrader / SharedRuntime    │
└─────────────────┬──────────────────────────┘
                  ▼
          MVSharp.Bases(SemanticVersion 等)
```

设计原则:

1. **单一事实来源**:平台差异、运行时文件清单、备份规则只写在 MVSharp.Core;PowerShell 脚本保持"薄入口",复杂判定优先落在 .NET,脚本可通过 `dotnet` 调用核心库(集成方式待定稿,见 `todos/`);
2. **UI 无业务**:编辑器项目只做绑定与交互,便于未来移动端(Avalonia)复用;
3. **可回滚优先**:一切修改用户文件的流程必须"先备份、后替换、失败回滚"。

## 技术选型

| 组件 | 选型 | 理由 |
| --- | --- | --- |
| 运行时 | .NET 10 LTS | 当前受支持 LTS;本地 SDK 10.0.115 可直接构建 |
| UI | Avalonia 12.x(Fluent 主题) | 跨桌面,规划移动端复用 |
| 测试 | xUnit | 与 RPGSharp 生态一致 |
| 脚本 | PowerShell 7 | 跨平台、与 .NET 同生态互操作方便 |
| 文档 | mdbook | 用户已定,中文内容 |
