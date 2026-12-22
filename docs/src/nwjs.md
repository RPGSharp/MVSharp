# nw.js 升级机制

## 背景

RPG Maker MV 的"运行时"是 [nw.js](https://github.com/nwjs/nw.js)(Chromium + Node.js 的桌面打包框架)。一个 MV 游戏要运行,需要三部分:

1. **游戏数据**:`data/`、`www/`、`js/`、`audio/`、`fonts/`、`icons/` 等;
2. **入口配置**:`package.json`(nw.js 的 manifest,声明 `main` 入口、窗口参数、`nwinit` 等);
3. **运行时二进制**:nw.js 发行包解压后的文件(Windows 下为 `nw.exe` + 一批 `*.dll` + `locales/`、`swiftshader/` 等;Linux 为 `nw` 可执行;macOS 为 `nwjs.app`)。

升级 nw.js = 只替换第 3 部分(必要时调整第 2 部分),绝不触碰第 1 部分。

## 各平台打包布局(实测基线)

对同一 MV 源工程用官方编辑器导出四平台产物(随包 nw.js 为 0.29 代)的结构规律:

| 平台 | 运行时 | 游戏数据 | 根 package.json |
| --- | --- | --- | --- |
| Windows | 游戏根目录平铺(`Game.exe` 即改名 nw.exe + `nw.dll`/`node.dll`/pak/`locales/` 等) | `www/` | 存在,`main: "www/index.html"` |
| Linux | 游戏根目录(`nw` 可执行 + `lib/*.so` + pak/`locales/` 等) | `www/` | 存在,`main: "www/index.html"` |
| macOS | `Game.app/Contents/` 内(`MacOS/nwjs` + `Versions/<chromium>/`) | `Contents/Resources/app.nw/`(保留源工程 `data/` 布局) | 位于 `app.nw/` 内,`main: "index.html"` |
| Mobile | **无随包运行时**(仅数据导出) | `www/` | `www/package.json` |

要点:

- Windows/Linux 的 `www/` 内另存一份源版 `package.json`,升级以**根目录**那份为准;
- macOS 的 `Versions/<chromium 版本>/` 目录名编码运行时版本,替换涉及目录重命名与 `Info.plist` 同步;
- Mobile 导出不含 nw.js 运行时,不属于项目内替换的适用范围。

逐文件清单与替换规则细节见设计稿(定稿前位于本地 `todos/design/nwjs-upgrade-design.md`)。

## 两种策略

### 策略 A:项目内替换(打包状态)

适用:目录内自带运行时的成品游戏(玩家分发形态)。

```
识别项目 → 备份运行时文件 → 下载目标版本 zip → 校验 → 解压 → 覆盖运行时文件 → 冒烟校验 → (失败)回滚备份
```

关键点:
- **替换清单按平台维护**:哪些文件属于运行时、哪些必须保留(如 Windows 下厂商改名的 `Game.exe`),清单定稿于 `todos/design/nwjs-upgrade-design.md`;
- MV 默认携带的 nw.js 属于较老的 LTS 分支,跨大版本升级时 `package.json` 中部分窗口参数语义有变化,工具需给出差异提示而非静默改写(策略待人工确认)。

### 策略 B:共享运行时(开发阶段)

适用:编辑器工程(仅有游戏数据,用外部 nw.js 启动调试)。

```
nw.js 安装到用户级目录(按版本共存) → 工程记录/选择使用的运行时版本 → 升级 = 更新共享目录
```

关键点:
- 安装根目录与目录布局未定稿(当前脚本骨架使用 `%LOCALAPPDATA%/MVSharp/nwjs`,Linux/macOS 对应位置待确认);
- 与 RPG Maker MV 编辑器自带 F5 启动的联动方式属于后续规划。

## 版本渠道

nw.js 官方 `versions.json` 实测含三条版本线(语义映射待人工确认,见 `todos/TODO.md` T10):

| 字段 | 含义 | 备注 |
| --- | --- | --- |
| stable | 当前稳定版 | 升级默认候选 |
| latest | 最新发版(Chromium/Node 基线最高) | 供高级用户选择 |
| lts | 历史 0.14.x 线 | 与 RPG Maker MV 出厂运行时时代接近 |

索引同时给出每个版本的 `files`(win/linux/osx × x64/ia32/arm64)与 `flavors`(normal/sdk),可直接用于生成可下载版本列表。

## 安全边界

- 下载后必须能通过完整性校验(是否强制 SHA256 待定稿);
- 任何对游戏目录的写操作前必须存在完整备份;
- 默认不做"静默清理旧备份",备份目录交还用户处置。
