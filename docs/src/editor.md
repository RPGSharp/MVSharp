# 可视化编辑器(Avalonia)

编辑器位于 `src/MVSharp.Editor`,基于 Avalonia 12.x + Fluent 主题,目标框架 net10.0,桌面入口 `Program.Main` 使用经典桌面生命周期启动。

## 界面骨架

主窗口(`MainWindow.axaml`)当前布局:

```
┌─────────────────────────────────────────────────┐
│ 项目目录: [____________] [浏览…] [识别项目]     │
│ 识别结果: 打包状态 / 当前 nw.js 版本             │
│ ┌─────────────────┐  ┌───────────────────────┐  │
│ │ 可用 nw.js 版本 │  │ 升级方式               │  │
│ │ (列表)          │  │ [项目内升级(打包)]    │  │
│ │                 │  │ [安装共享运行时(开发)] │  │
│ └─────────────────┘  └───────────────────────┘  │
│ 状态栏: 进度 / 结果 / 错误提示                   │
└─────────────────────────────────────────────────┘
```

参考 rpgmakermlinux-cicpoffs 的 GUI 信息结构(版本选择 + 升级动作 + 当前版本展示),但视觉与交互为原创,UI 定稿见 `todos/design/editor-ui.md`(待创建)。

## 与核心的关系

- 所有按钮事件只调用 `MVSharp.Core` 的公开类型(`MVProject`、`INwjsReleaseSource`、`ProjectInplaceUpgrader`、`SharedNwjsRuntimeManager`);
- 当前事件处理为占位提示,待 Core 实现后接入进度上报(计划通过 `IProgress<T>`,细节待定稿);
- 未来移动端形态同样基于 Avalonia,要求视图层不含桌面专属假设(文件对话框需走 StorageProvider API)。

## 构建与运行

```bash
dotnet build MVSharp.slnx
dotnet run --project src/MVSharp.Editor
```

Linux 下需要 X11/Wayland 会话;单元测试:`dotnet test MVSharp.slnx`。
