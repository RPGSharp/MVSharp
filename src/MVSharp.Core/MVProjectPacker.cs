using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MVSharp.Core.Nwjs;

namespace MVSharp.Core;

/// <summary>打包可选参数(路径 P)。</summary>
public sealed record MVPackOptions
{
    /// <summary>游戏名:决定 Windows 主程序名(&lt;Name&gt;.exe)、macOS 包名(&lt;Name&gt;.app)与 Linux 桌面项 Name;默认 "Game"。</summary>
    public string Name { get; init; } = "Game";

    /// <summary>人工投递的正文包路径(.zip/.tar.gz,T19 离线渠道);非空时跳过网络下载。</summary>
    public string? PackagePath { get; init; }

    /// <summary>是否强制 SHA256 校验(T3 用户开关);开启而索引无校验值时报错。</summary>
    public bool VerifySha256 { get; init; }
}

/// <summary>打包结果摘要(供 CLI/编辑器展示)。</summary>
public sealed record MVPackResult(string OutputDirectory, string GameName, NwjsPlatform Platform, string Arch, string NwjsVersionTag);

/// <summary>
/// 路径 P:源工程打包器(已确认 2026-12-22)。
/// 由 MVSharp 等价复刻 MV 编辑器的导出:源工程目录 + 选定 nw.js 运行时 → 平台打包目录(布局见设计稿 §0):
/// Windows/Linux 运行时平铺根目录、数据进 www/、根 package.json 改写;macOS 组装 &lt;Name&gt;.app、数据进 Contents/Resources/app.nw(保留源布局)。
/// 复制规则(人工确认):源工程顶层除 Game.rpgproject 与 save 外全部复制进数据目录,空目录不跳过。
/// 失败必须直接报错并清理半成品,不做猜测性降级。
/// </summary>
public sealed class MVProjectPacker
{
    private readonly INwjsReleaseSource _releaseSource;
    private readonly NwjsDownloader _downloader;

    /// <summary>构造打包器。</summary>
    /// <param name="releaseSource">nw.js 版本信息来源(索引/镜像,兼作 SHA256 数据源)。</param>
    /// <param name="http">可注入的 HttpClient(便于测试与代理配置);null 时使用默认实例。</param>
    public MVProjectPacker(INwjsReleaseSource releaseSource, HttpClient? http = null)
    {
        _releaseSource = releaseSource;
        _downloader = new NwjsDownloader(http);
    }

    /// <summary>
    /// 将源工程打包到输出目录(Windows/Linux/macOS 布局)。
    /// </summary>
    /// <param name="source">源工程(Kind 必须为 <see cref="MVProjectKind.Source"/>,否则抛错)。</param>
    /// <param name="platform">目标平台。</param>
    /// <param name="outputDirectory">打包输出目录(不存在则创建;已存在且非空时报错)。</param>
    /// <param name="target">要放入的 nw.js 发行版;null 时按目标平台取 stable 默认(T6)。</param>
    /// <param name="options">打包参数;null 使用默认(名称 Game、在线下载、不校验)。</param>
    /// <param name="progress">人类可读进度报告(可为 null)。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task<MVPackResult> PackAsync(
        MVProject source,
        NwjsPlatform platform,
        string outputDirectory,
        NwjsRelease? target = null,
        MVPackOptions? options = null,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new MVPackOptions();
        if (source.Kind != MVProjectKind.Source)
        {
            throw new InvalidOperationException($"打包输入必须是源工程(根含 Game.rpgproject),当前为 {source.Kind}:{source.RootPath}");
        }

        if (string.IsNullOrWhiteSpace(options.Name) || options.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException($"游戏名不合法:{options.Name}");
        }

        var problems = new List<string>();
        if (!MVProject.ValidateSourceProject(source.RootPath, problems))
        {
            throw new InvalidOperationException("源工程结构校验失败(严格检查,不做猜测性降级):\n  - " + string.Join("\n  - ", problems));
        }

        var output = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
        {
            throw new InvalidOperationException($"输出目录已存在且非空,拒绝写入:{output}");
        }

        var release = target ?? await ResolveStableAsync(platform, cancellationToken).ConfigureAwait(false);
        var createdNow = !Directory.Exists(output);
        Directory.CreateDirectory(output);

        var temp = Path.Combine(Path.GetTempPath(), "mvsharp-pack-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            var fileName = Path.GetFileName(new Uri(release.DownloadUrl).AbsolutePath);
            var archive = await _downloader.DownloadRuntimeAsync(
                release, _releaseSource, Path.Combine(temp, fileName),
                options.VerifySha256, options.PackagePath, progress, cancellationToken).ConfigureAwait(false);

            var extractDir = Path.Combine(temp, "extract");
            Directory.CreateDirectory(extractDir);
            progress?.Report($"正在解压 {fileName}…");
            MVArchive.Extract(archive, extractDir);
            var runtimeRoot = FindRuntimeRoot(extractDir);

            progress?.Report($"正在生成 {PlatformToken(platform)} 布局 → {output}");
            switch (platform)
            {
                case NwjsPlatform.Windows:
                case NwjsPlatform.Linux:
                    PackDesktopLayout(source.RootPath, runtimeRoot, output, platform, options.Name);
                    break;
                case NwjsPlatform.MacOS:
                    PackMacLayout(source.RootPath, runtimeRoot, output, options.Name);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(platform));
            }

            progress?.Report($"打包完成:nw.js {release.VersionTag} → {output}");
            return new MVPackResult(output, options.Name, platform, release.Arch, release.VersionTag);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // 清理半成品(已确认:任一步失败 → 报错并删除输出);保留原始异常上下文
            try
            {
                if (createdNow)
                {
                    Directory.Delete(output, recursive: true);
                }
                else if (Directory.Exists(output))
                {
                    foreach (var entry in Directory.EnumerateFileSystemEntries(output))
                    {
                        if (File.Exists(entry)) { File.Delete(entry); } else { Directory.Delete(entry, recursive: true); }
                    }
                }
            }
            catch (IOException) { /* 清理失败不掩盖原始错误 */ }

            throw new InvalidOperationException($"打包失败(半成品已清理):{e.Message}", e);
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>未显式指定版本时取目标平台 stable(T6 默认)。</summary>
    private async Task<NwjsRelease> ResolveStableAsync(NwjsPlatform platform, CancellationToken ct)
    {
        var releases = await _releaseSource.GetReleasesAsync(platform, NwjsChannel.Stable, cancellationToken: ct).ConfigureAwait(false);
        return releases.Count > 0
            ? releases[0]
            : throw new InvalidOperationException($"索引中没有 {platform} 平台的 stable 版本,请用 --version 显式指定。");
    }

    // ─────────────────────────── Windows / Linux ───────────────────────────

    /// <summary>运行时平铺根目录 + www 数据 + 改写根 package.json(实测 §0:Windows 空 name,Linux KADOKAWA/RPGMV 且带 setuid 参数)。</summary>
    private static void PackDesktopLayout(string sourceRoot, string runtimeRoot, string output, NwjsPlatform platform, string name)
    {
        RequireFile(Path.Combine(runtimeRoot, platform == NwjsPlatform.Windows ? "nw.exe" : "nw"),
            platform == NwjsPlatform.Windows ? "nw.exe" : "nw(可执行)");
        if (platform == NwjsPlatform.Windows)
        {
            RequireFile(Path.Combine(runtimeRoot, "nw.dll"), "nw.dll");
        }

        CopyDirectory(runtimeRoot, output);

        if (platform == NwjsPlatform.Windows)
        {
            File.Move(Path.Combine(output, "nw.exe"), Path.Combine(output, name + ".exe"), overwrite: true);
        }
        else
        {
            var nw = Path.Combine(output, "nw");
            if (!OperatingSystem.IsWindows())
            {
                // 在 Windows 主机上跨平台打 Linux 包时无权限位概念,产物到目标 Linux 上补 chmod 即可
                File.SetUnixFileMode(nw,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }

            // Linux 专属:桌面启动项(实测夹具形态)与根 icon/ 副本(编辑器导出行为)
            File.WriteAllText(Path.Combine(output, name + ".desktop"),
                "[Desktop Entry]\n" +
                $"Name={name}\n" +
                "Exec=sh -c \"$(dirname %k)/nw\"\n" +
                "Terminal=false\n" +
                "Type=Application\n");

            var sourceIconDir = Path.Combine(sourceRoot, "icon");
            if (Directory.Exists(sourceIconDir))
            {
                CopyDirectory(sourceIconDir, Path.Combine(output, "icon"));
            }
        }

        CopyGameData(sourceRoot, Path.Combine(output, "www"));
        WriteRootPackageJson(sourceRoot, Path.Combine(output, "package.json"), platform);
    }

    // ─────────────────────────── macOS ───────────────────────────

    /// <summary>组装 &lt;Name&gt;.app:运行时包改名、数据进 Contents/Resources/app.nw(保留源布局,package.json 原样)。</summary>
    private static void PackMacLayout(string sourceRoot, string runtimeRoot, string output, string name)
    {
        var bundle = Directory.EnumerateDirectories(runtimeRoot, "*.app").FirstOrDefault()
            ?? throw new InvalidOperationException($"正文包中未找到 .app 运行时包:{runtimeRoot}");

        var target = Path.Combine(output, name + ".app");
        CopyDirectory(bundle, target);

        // credits.html 与 bundle 平级(实测夹具形态)
        var credits = Path.Combine(runtimeRoot, "credits.html");
        if (File.Exists(credits))
        {
            File.Copy(credits, Path.Combine(output, "credits.html"), overwrite: true);
        }

        CopyGameData(sourceRoot, Path.Combine(target, "Contents", "Resources", "app.nw"));

        // 可执行名与显示名对齐游戏名(仅文本级替换两个键,其余 plist 保持运行时原样)
        var plistPath = Path.Combine(target, "Contents", "Info.plist");
        if (File.Exists(plistPath))
        {
            var plist = File.ReadAllText(plistPath);
            plist = SetPlistString(plist, "CFBundleName", name);
            plist = SetPlistString(plist, "CFBundleDisplayName", name);
            File.WriteAllText(plistPath, plist);
        }
    }

    internal static string SetPlistString(string plist, string key, string value)
        => Regex.Replace(plist,
            $@"(<key>{Regex.Escape(key)}</key>\s*<string>)[^<]*(</string>)",
            m => m.Groups[1].Value + value + m.Groups[2].Value);

    // ─────────────────────────── 共用 ───────────────────────────

    /// <summary>
    /// 复制游戏数据到目标布局目录。
    /// 复制规则(人工确认 2026-12-22):除根 <c>Game.rpgproject</c> 与根 <c>save/</c> 外全部复制,空目录不跳过;
    /// 源 package.json 随复制进入数据目录(实测:www/ 内保留源版 main: index.html)。
    /// </summary>
    private static void CopyGameData(string sourceRoot, string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        foreach (var entry in Directory.EnumerateFileSystemEntries(sourceRoot))
        {
            var fileName = Path.GetFileName(entry);
            if (fileName.Equals("Game.rpgproject", StringComparison.Ordinal)) { continue; }
            if (fileName.Equals("save", StringComparison.Ordinal) && Directory.Exists(entry)) { continue; }

            var target = Path.Combine(dataDir, fileName);
            if (Directory.Exists(entry))
            {
                CopyDirectory(entry, target);
            }
            else
            {
                File.Copy(entry, target, overwrite: true);
            }
        }
    }

    /// <summary>
    /// 由源 package.json 生成根 package.json(实测 §0 规则):
    /// main → www/index.html;name → Windows 空串 / Linux "KADOKAWA/RPGMV";
    /// Linux 注入 chromium-args "--disable-setuid-sandbox";window.icon 加 www/ 前缀;其余键原样保留。
    /// </summary>
    private static void WriteRootPackageJson(string sourceRoot, string targetPath, NwjsPlatform platform)
    {
        var sourcePackage = Path.Combine(sourceRoot, "package.json");
        if (!File.Exists(sourcePackage))
        {
            throw new InvalidOperationException($"源工程缺少 package.json:{sourcePackage}");
        }

        var sourceJson = JsonNode.Parse(File.ReadAllText(sourcePackage))
            ?? throw new InvalidOperationException("源工程 package.json 解析失败(内容为空或非法 JSON)");
        var root = sourceJson.AsObject();

        root["name"] = platform == NwjsPlatform.Windows ? "" : "KADOKAWA/RPGMV";
        root["main"] = "www/index.html";

        if (platform == NwjsPlatform.Linux && !root.ContainsKey("chromium-args"))
        {
            root["chromium-args"] = "--disable-setuid-sandbox";
        }

        if (root["window"] is JsonObject window && window["icon"] is JsonNode icon)
        {
            var iconPath = icon.GetValue<string>();
            if (!iconPath.StartsWith("www/", StringComparison.Ordinal))
            {
                window["icon"] = "www/" + iconPath;
            }
        }

        File.WriteAllText(targetPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>解压结果顶层的 nwjs-v&lt;ver&gt;-&lt;pf&gt;-&lt;arch&gt; 目录(实测所有发行包均有);找不到则退回解压根(平铺包)。</summary>
    internal static string FindRuntimeRoot(string extractDir)
    {
        var nested = Directory.EnumerateDirectories(extractDir, "nwjs-*").FirstOrDefault();
        return nested ?? extractDir;
    }

    private static void RequireFile(string path, string describe)
    {
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"正文包缺少必需的 {describe}:{path}(包体不完整或格式异常)");
        }
    }

    /// <summary>平台在包名/索引 files 中的标记(win|osx|linux),复用索引源实现。</summary>
    private static string PlatformToken(NwjsPlatform platform) => NwjsIndexReleaseSource.PlatformToken(platform);

    /// <summary>递归复制目录(目标不存在则创建;已存在的文件覆盖)。</summary>
    internal static void CopyDirectory(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);

        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var dir in Directory.EnumerateDirectories(sourceDir))
        {
            CopyDirectory(dir, Path.Combine(targetDir, Path.GetFileName(dir)));
        }
    }
}
