# 开发与贡献约定

## 语言与注释

- **文档一律中文**(本 mdbook、README、todos 设计稿);
- **代码注释一律中文**:公共类型与成员写 XML 文档注释(`///`),复杂流程写行内块注释说明"为什么";
- CLI 脚本写 PowerShell 注释帮助块(`.SYNOPSIS` / `.DESCRIPTION` / `.PARAMETER`)。

## 代码结构

- .NET 目录/分层参考姊妹项目 RPGSharp:`Bases → Core → Editor/Test` 单向依赖,禁止反向引用;
- 命名:类型 `PascalCase`,私有字段 `_camelCase`,与 .NET 惯例一致;
- 未实现的部分**显式抛错**(`NotImplementedException` / `throw '尚未实现…'`)并注明对应设计文档路径,禁止静默半成品。

## 决策流程

- 设计未定稿的问题一律先记录到 `todos/TODO.md`,**询问人工确认后再实现**,不得自行猜测扩大范围;
- 每个 TODO 项应包含:背景、候选方案、影响面、结论栏(留空待人工填写)。

## 构建与验证

- 提交前:`dotnet build MVSharp.slnx` 与 `dotnet test MVSharp.slnx` 通过;
- PowerShell 脚本改动:用 `pwsh -NoProfile -Command "Invoke-ScriptAnalyzer ..."`(如启用 PSScriptAnalyzer)或至少人工通读,保证 `#requires -Version 7.0` 有效;
- 文档改动:`mdbook serve docs` 本地预览确认链接与目录(`docs/src/SUMMARY.md`)同步更新。

## 版本与提交

- 语义化版本(SemVer);提交信息中文,说明动机而不仅是内容;
- `todos/` 目录不入库(见 `.gitignore`),其结论定稿后应迁移进 `docs/`。
