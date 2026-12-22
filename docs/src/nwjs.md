# nw.js 升级机制

> 本章为已确认的设计口径(2026-12-22 人工评审,设计稿定稿后内容已全量迁入本文)。
> 实测基线:官方编辑器 1.1 时代管线对同一源工程的 Windows/Linux/macOS/Mobile/Browser 五份打包产物(随包 nw.js 0.29 代)。

## 背景

RPG Maker MV 的"运行时"是 [nw.js](https://github.com/nwjs/nw.js)(Chromium + Node.js 的桌面打包框架)。一个 MV 游戏要运行,需要三部分:

1. **游戏数据**:`data/`、`js/`、`audio/`、`fonts/`、`icon/` 等;
2. **入口配置**:`package.json`(nw.js 的 manifest,声明 `main` 入口、窗口参数等);
3. **运行时二进制**:nw.js 发行包解压后的文件(Windows 下为 `nw.exe` + 一批 `*.dll` + `locales/`、`swiftshader/` 等;Linux 为 `nw` 可执行 + `lib/*.so`;macOS 为 `.app` bundle)。

升级 nw.js = 只替换第 3 部分(必要时调整第 2 部分并注入兼容垫片),绝不触碰第 1 部分。

## 项目识别与双路径

- **源工程识别的唯一依据是 `Game.rpgproject`**(内容为单行 `RPGMV <编辑器版本>`);存在即按 RPG Maker MV 处理,处理失败直接报错,不做猜测性降级;该标志同时天然排除 RPG Maker MZ;
- 打包产物中不含 `Game.rpgproject`,已打包目录按运行时布局特征识别(见下表)。

| 路径 | 输入 | 行为 |
| --- | --- | --- |
| **路径 P:打包/部署** | 源工程目录 | MVSharp 自行生成平台打包目录(等价于编辑器导出):复制数据→`www/`、改写根 `package.json`、放入选定 nw.js 运行时;失败报错并清理半成品 |
| **路径 A:项目内升级** | 已打包目录 | 备份 → 替换运行时 → 按需兼容注入 → 失败回滚 |

### 打包目录识别标志(路径 A)

| 平台 | 判定标志(大小写敏感) |
| --- | --- |
| Windows | 根 `package.json`(main: www/index.html)+ `www/data/System.json` + `nw.dll` 等运行时文件 |
| Linux | 同上 package.json 特征 + `www/data/System.json` + `nw` 可执行或 `lib/libnw.so` |
| macOS | 任一 `*.app` 且 `Contents/Resources/app.nw/data/System.json` 存在 |
| Mobile/Browser | 仅 `www/` 无运行时:识别并**拒绝**,提示超范围 |

MZ 防误判:路径 P 由 `Game.rpgproject` 内容前缀天然排除 MZ(`.mvp` 为 JSON 工程文件,无此标志);路径 A 中 MZ 打包布局差异(data/ 在根、含 js/libs/pixi.js 等)由上表进一步排除。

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
- Windows 的 `Game.exe` 是改名后的 `nw.exe`,升级时新 `nw.exe` 重建后**改回原文件名**;
- macOS 的 `Versions/<chromium 版本>/` 目录名编码运行时版本,替换涉及目录重命名与 `Info.plist` 同步;`app.nw` 为游戏数据不得触碰;
- Mobile/Browser 导出识别后**拒绝升级**并提示超范围。

## 路径 A:项目内升级(打包状态)

```
识别项目 → 备份运行时文件 → 下载目标版本 zip → 校验 → 解压 → 覆盖运行时文件 → 兼容处理 → 冒烟校验 → (失败)回滚备份
```

### 兼容性处理(已确认方案)

跨大版本(如 0.29 → 0.123)升级后,若新旧 nw.js 配置差异过大:

1. 按目标版本**复写 `package.json`**(原文件备份);
2. 将差异部分做成兼容性垫片脚本,生成到项目内 **`compat/mvsharp.js`**,并在 `www/index.html`(macOS 为 `app.nw/index.html`)注入 `<script>` 引用(原 index.html 备份);
3. 以上动作**自动执行、全程可回滚**(恢复备份 + 移除 compat 目录)。

差异规则表来源:官方 changelog 抽取 + 人工整理。

## 当前版本探测(正式手段)

- **Windows**:首选 `nw.dll` 的 PE 版本资源(FileVersionInfo,仅 Windows 主机可靠);非 Windows 主机或读取失败时回退二进制扫描;
- **Linux**:扫描 `lib/libnw.so`;
- 二进制扫描判定(两种形态,命中即返回,未命中报"未知版本"不猜测):
  1. 独立 NUL 分隔版本串 `0.x.y`,其后 12 字节窗口内出现标记 `nw` 或 `%webkit_ver`(实测 0.29 为 `0.29.0\0nw.` / `0.29.0\0%nwver`;0.96 起为 `0.96.0\0%webkit_ver`);
  2. 内嵌 JS 字面串 `process.versions['nw'] = '<ver>';`(nw.js 各版均编译进此串;0.122 起独立串窗口不再带标记,靠此形态命中);
- **macOS**:bundle 内只有 Chromium 版本(`Versions/<chromium>` 目录名与 Info.plist),需经官方索引 `components.chromium` 反查 nw.js 版本;
- 升级后以同一手段读回版本,作为"已升级"证据。

## 路径 B:共享运行时(开发阶段)

适用:源工程在开发阶段不随包运行时,用用户级共享 nw.js 启动调试。

- 目录布局:`<共享根>/<platform>/<version>/`,版本共存;
- 共享根(已确认):Windows `%LOCALAPPDATA%\MVSharp\nwjs`;Linux `~/.local/share/MVSharp/nwjs`;macOS `~/Library/Application Support/MVSharp/nwjs`;
- 与 MV 编辑器 F5 的联动**仅生成启动命令**,不修改编辑器配置。

## 版本渠道(已确认)

nw.js 官方 `versions.json` 含三条版本线:

| 字段 | 含义 | 本工具用法(已确认) |
| --- | --- | --- |
| stable | 当前稳定版 | **默认升级目标**(先检测当前操作系统环境,拉取对应平台的 stable 版本) |
| latest | 最新发版(Chromium/Node 基线最高) | 用户可显式切换 |
| lts | 历史 0.14.x 线(当前 v0.14.7) | 仅作展示,不作默认 |

用户始终可显式指定版本号切换;索引同时给出每个版本的 `files`(win/linux/osx × x64/ia32/arm64)与 `flavors`(normal/sdk)。

## 安全边界与结构检查(已确认)

- **严格结构检查**:任何路径执行前校验目录结构,**通过即视为 MV 游戏,不通过直接报错**(输出缺失/不匹配的具体路径清单);不支持非 MV 发行游戏与第三方自定义布局的猜测性兼容;
- **SHA256 校验**:可选,由用户决定是否强制(CLI/UI 提供开关);
- **索引获取顺序**:新鲜缓存 → 官方源 → 自定义镜像(`--mirror`,T19)→ 内置 npmmirror(实测仅同步至 v0.96.0,降级索引)→ 均失败则报错等待人工处理,不静默使用过期数据;
- **镜像覆盖限制(T19)**:nw.js 的 GitHub Releases 经实测**没有二进制安装包**(仅源码),不能作下载兜底;新版本下载失败时的人工渠道为:① 自定义镜像 URL;② 人工投递 `.zip`/`.tar.gz` 正文包后离线安装;③ 按环境从 GitHub 源码自行编译(最后途径,工具不代做);
- 任何对游戏目录的写操作前必须存在完整备份,失败自动回滚(含兼容注入的撤销);
- 旧版运行时残留文件:v1 保守覆盖,不做差集清理;
- macOS:`Versions/<chromium>` 目录重命名与 `Info.plist` 版本键同步属于 v1 实现范围;
- 默认不做"静默清理旧备份",备份目录交还用户处置。

## 附录:各平台运行时文件清单(实测 0.29.0 基线)

- **Windows 根目录**:`Game.exe`、`nw.dll`、`node.dll`、`nw_elf.dll`、`d3dcompiler_47.dll`、`libEGL.dll`、`libGLESv2.dll`、`ffmpeg.dll`、`icudtl.dat`、`natives_blob.bin`、`snapshot_blob.bin`、`nw_100_percent.pak`、`nw_200_percent.pak`、`resources.pak`、`locales/`、`swiftshader/`、`credits.html`;
- **Linux 根目录**:`nw`、`lib/`(libnw.so/libnode.so/libffmpeg.so)、`icudtl.dat`、`natives_blob.bin`、`snapshot_blob.bin`、`nw_100_percent.pak`、`nw_200_percent.pak`、`resources.pak`、`locales/`、`swiftshader/`、`icon/`、`Game.desktop`、`credits.html`;
- **macOS bundle**:`Contents/MacOS/nwjs`、`Contents/Versions/<ver>/`(`nwjs Framework.framework`、`nwjs Helper.app`、`libffmpeg.dylib`、Helpers/Libraries/Resources/XPCServices)、`Contents/Resources/`(`app.nw` 为游戏数据**不得删改**,另含 `io.nwjs.nwjs.manifest`、`app.icns`、`document.icns`、`scripting.sdef`)、`Contents/Info.plist`、`Contents/PkgInfo`。

补充事实:Windows 入口 `Game.exe` 即改名的 `nw.exe`(内含 "nwjs" 字串,0.29 已是 exe+dll 分离);`Game.rpgproject` 仅存在于源工程,内容为单行 `RPGMV <编辑器版本>`;`www/` 内另存的源版 `package.json` 与根目录改写版并存(改写版 `name` 平台而异:Windows 空串,Linux `KADOKAWA/RPGMV`,Linux 另含 `chromium-args: --disable-setuid-sandbox`)。
