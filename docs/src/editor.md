# 可视化编辑器(Avalonia)

编辑器位于 `src/MVSharp.Editor`,基于 Avalonia 12.x + **Semi.Avalonia** 主题(即 [Semi Design](https://semi.design/zh-CN) 的 Avalonia 实现,2026-12-22 确认),目标框架 net10.0,桌面入口 `Program.Main` 使用经典桌面生命周期启动。

主题接入方式(`App.axaml`):

```xml
<Application.Styles>
    <semi:SemiTheme xmlns:semi="https://irihi.tech/semi" Locale="zh-CN" />
</Application.Styles>
```

浅色/深色跟随 `RequestedThemeVariant`;Semi 提供全套控件主题与设计令牌,按钮等控件可用 `Classes="Primary"` 等样式类,控件文案语言为 zh-CN。

## 界面布局(已接线,2026-12-22)

`MainWindow.axaml` 为单窗口三段式双栏(UI 信息架构 2026-12-22 评审定稿,内容已并入本章):

- **工具栏**:`打开项目`(StorageProvider 多选目录)/ `刷新`(重新识别 + 重拉索引)/ `⚙ 设置` 弹层;
- **左栏**:项目卡片列表(可多选批量;名称/形态徽标/路径/平台/当前 nw.js 版本/状态行,识别失败也入卡并在日志列出结构要求)+ 执行日志区(可复制);
- **右栏**:平台/渠道/目标版本下拉(stable★默认,lts 仅展示不可选)、☑SHA256、四个动作按钮——打包(P)、项目内升级(A,支持多选批量)、安装共享运行时(B,装后为勾选的源工程生成可复制启动命令)、回滚上次操作(确认对话框列出归位条目摘要后才执行);跨 0.73 大版本线时显示兼容注入提示黄卡(T13 注入机制已就绪、差异规则表 §2/§4 口述完成前只提示不注入);
- **状态栏**:进度条 + 当前任务摘要,右下角显示日志文件路径。

代码组织:`Services/EditorSettings.cs`(高级设置持久化)、`Services/EditorLog.cs`(日志一等公民:写用户目录文件 + 界面环形缓冲)、`Services/ProjectCardItem.cs`(卡片视图模型,含 macOS 版本索引反查刷新)、`ConfirmDialog.axaml`(危险动作确认)。Avalonia 12 适配:内置 `ReactiveObject` 已移除,改用自写 `UiItem` INPC 基类;`DisplayMemberPath` 已移除,下拉用 `ItemTemplate`;目录选择器选项类型为 `FolderPickerOpenOptions`。

命令行直传项目目录可启动即入卡:`MVSharp.Editor <目录1> <目录2>…`。

## 按钮链路点验(2026-12-22,XTEST 真机点击)

卡片多选勾选、SHA256 开关、版本下拉打开与选项选中、兼容注入黄卡随选择/刷新显隐、**路径 B 安装**(下载→SHA256 校验→解压发布→已装列举→为勾选源工程生成启动命令与"不改配置"说明)、**路径 A 升级**(下载→替换计划→备份→覆盖→完成,卡片 ReDetect)、**回滚**(独立确认窗口列出归位条目摘要→执行→备份目录清空→版本读回)、复制日志、刷新(索引重载+选择保持)全部通过。

遗留人工点验两项:⚙ 设置弹层与「打包」的原生目录选择对话框。2026-12-22 二轮自动化排查结论:本会话 XWayland(mutter)下 **XTEST 键盘事件完全不进应用**(Tab/Enter/Space 均无焦点变化,`_NET_ACTIVE_WINDOW` 激活后依旧)、**XTEST 合成 MotionNotify 被忽略**(仅 `warp_pointer` 能移动指针),且**按钮按下/释放存在"位置滞后一拍"现象**(同一次点击的 Press 与 Release 被投递到不同控件,表现为弹层被 light-dismiss、复选框被误翻转);普通按钮/复选框/已映射的下拉弹层点击仍可靠,但依赖"按下即弹出并驻留"的 Flyout 与原生目录对话框无法用合成事件触发。**属测试环境限制,非应用缺陷**,请真人在桌面会话各点一次确认。

## 与核心的关系

- 所有按钮事件只调用 `MVSharp.Core` 的公开类型(`MVProject`、`INwjsReleaseSource`、`MVProjectPacker`、`ProjectInplaceUpgrader`、`SharedNwjsRuntimeManager`),界面不含业务逻辑;
- 耗时内核调用一律 `Task.Run`,`IProgress<string>` 回调经 UI 上下文投递回日志与卡片;
- 事后回滚走 `ProjectInplaceUpgrader.RestoreFromBackup`(备份目录移动归位,新增项按 T5 保留);
- 未来移动端形态同样基于 Avalonia,文件对话框全部走 StorageProvider API,窄屏折叠为标签页为后续项。

## UI 信息架构(已确认,2026-12-22 评审)

最终布局为**单窗口三段式双栏**(非向导分步):

```
┌───────────────────────────────────────────────────────────┐
│ 工具栏: [打开项目] [刷新]              设置(⚙ 弹层)      │
├───────────────────────────────────────────────────────────┤
│ 左栏(项目区)                     │ 右栏(操作区)          │
│  ┌────────────────────────────┐  │  升级目标版本:          │
│  │ 项目卡片 ×N(可多选)       │  │  [stable v0.123.0 ▾]    │
│  │  · 名称/路径/形态徽标       │  │  渠道: stable|latest|lts│
│  │  · 当前 nw.js 版本          │  │  ☑ 强制 SHA256 校验    │
│  │  · 平台(win/osx/linux)     │  │  ─────────────────      │
│  │  · 状态(就绪/已改/失败)    │  │  [打包(路径 P)]        │
│  └────────────────────────────┘  │  [项目内升级(路径 A)]   │
│                                   │  [安装共享运行时(路径 B)]│
│  日志区(执行记录,可复制)        │  [回滚上次操作]         │
├───────────────────────────────────┤                        │
│ 状态栏: 当前任务进度条 + 摘要      │  兼容注入提示卡         │
└───────────────────────────────────────────────────────────┘
```

已确认要点:

1. **多选批量升级为 v1 需求**:项目卡片可多选,批量执行打包/升级;
2. **高级页**:提供自定义版本索引 URL、架构选择、备份目录位置设置;
3. **日志持久化**:执行日志写文件到用户目录(可复制导出),不只保留会话内;
4. **危险动作显性化**:复写 package.json、注入 index.html 前展示 diff 摘要,执行后右栏常驻“回滚上次操作”(列出时间戳快照);
5. **错误即指引**:严格结构检查失败时直接列出缺失/不匹配路径清单;
6. **移动端预留**:两栏布局窄屏折叠为标签页;所有文件访问走 StorageProvider,无桌面专属假设。

界面参考 rpgmakermlinux-cicpoffs 的信息结构(版本选择 + 升级动作 + 当前版本展示),但视觉与交互为原创。

## 构建与运行

```bash
dotnet build MVSharp.slnx
dotnet run --project src/MVSharp.Editor
```

Linux 下需要 X11/Wayland 会话;单元测试:`dotnet test MVSharp.slnx`。
