# MVSharp

MVSharp 是一个为 **RPG Maker MV** 项目升级 **nw.js** 运行时的工具集,以 [rpgmakermlinux-cicpoffs](https://github.com/bakustarver/rpgmakermlinux-cicpoffs) 为参考(代码、功能与 UI 思路,非完整实现),并针对 nw.js 官方发行([nwjs/nw.js](https://github.com/nwjs/nw.js))做了适配。

项目提供两种使用方式:

1. **命令行**:PowerShell 7 脚本(`cli/`),适合批量处理与自动化;
2. **可视化编辑器**:基于 .NET + Avalonia 的桌面应用(`src/MVSharp.Editor`),与 PowerShell 逻辑共享同一核心库。

> 本项目采用 [MIT 许可证](https://opensource.org/licenses/MIT)。

## 为什么需要它

RPG Maker MV 出厂携带的 nw.js 版本较旧,升级到新版 nw.js 可以获得更高的 Chromium / Node.js 基线(性能、安全性、插件兼容性)。手动升级需要正确处理运行时文件替换、备份回滚与 `package.json` 兼容性,本工具将这一过程标准化。

## 文档导航

- [需求与范围](./requirements.md):明确支持边界与平台矩阵;
- [总体架构](./architecture.md):仓库分层与数据流;
- [nw.js 升级机制](./nwjs.md):两种升级策略的原理;
- [命令行工具](./cli.md) / [可视化编辑器](./editor.md):使用与开发说明。

> 状态提示:当前仓库处于**实现阶段**。项目识别、版本索引、打包(路径 P)、项目内升级(路径 A)、共享运行时(路径 B)、编辑器接线与按钮链路点验均已可用;兼容注入(T13)差异规则表整理中,就绪前工具只提示不注入。
