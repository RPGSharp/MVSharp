using System.Text.Json;
using MVSharp.Core;
using MVSharp.Core.Nwjs;

namespace MVSharp.Cli;

/// <summary>
/// headless 控制台入口(供 cli/*.ps1 薄入口调用,已确认 T8)。
/// 本文件只做 参数解析 → 调用 MVSharp.Core → 输出,不含任何业务逻辑。
/// 命令:
///   detect   --path &lt;dir&gt; [--json]                        识别项目形态/平台/当前 nw.js 版本
///   versions [--platform win|osx|linux] [--channel stable|latest] [--arch x64|arm64|ia32]
///            [--mirror &lt;基址&gt;] [--all] [--json]              列出官方可用版本(stable 默认高亮;T19 支持自定义镜像)
///   pack     --source &lt;dir&gt; --out &lt;dir&gt; [--platform win|osx|linux] [--version &lt;v&gt;]
///            [--arch x64|arm64|ia32] [--name &lt;游戏名&gt;] [--package &lt;正文包路径&gt;]
///            [--mirror &lt;基址&gt;] [--sha256] [--json]      源工程 → 平台打包目录(路径 P)
///   upgrade  --path &lt;dir&gt; [--version &lt;v&gt;] [--arch x64|arm64|ia32] [--package &lt;正文包路径&gt;]
///            [--mirror &lt;基址&gt;] [--sha256] [--dry-run] [--backup &lt;目录&gt;] [--json]   打包目录项目内升级(路径 A)
///   runtime  install [--version &lt;v&gt;] [--platform win|osx|linux] [--arch x64|arm64|ia32]
///            [--package &lt;正文包&gt;] [--mirror &lt;基址&gt;] [--sha256] [--root &lt;目录&gt;] [--force] [--json]
///            安装共享 nw.js 运行时到用户级共享根(路径 B;<sharedRoot>/<platform>/<version>/)
///   runtime  list [--json]                                      列举已装共享运行时(版本从新到旧)
///   runtime  command --path &lt;源工程目录&gt; [--version &lt;v&gt;] [--platform ...] [--root &lt;目录&gt;] [--json]
///            生成用共享运行时启动源工程的命令文本(只生成,不改任何编辑器配置)
///   退出码 7=共享运行时安装/定位失败(正式目录不受影响)
/// 输出约定:人类可读中文;--json 时输出机器可读结果(便于 PowerShell 解析)。
/// 退出码:0 成功;1 参数错误;2 未能识别项目;3 版本索引不可用(待人工,T2);5 打包失败(半成品已清理);6 升级失败(已自动回滚);7 共享运行时安装失败。
/// 发布形态(T15):dotnet 全局工具,命令名 mvsharp。
/// </summary>
internal static class Program
{
    /// <summary>同步进度报告器(Progress&lt;T&gt; 经同步上下文异步投递,控制台进程退出会丢末条消息)。</summary>
    private sealed class SyncProgressPrinter : IProgress<string>
    {
        public static readonly SyncProgressPrinter Instance = new();

        public void Report(string message) => Console.WriteLine(message);
    }


    private static readonly JsonSerializerOptions JsonOut = new() { WriteIndented = true };

    /// <summary>子命令级 --help/-h:打印总用法后返回,不触碰网络与文件系统。</summary>
    private static bool WantsHelp(string[] args) => args.Contains("--help") || args.Contains("-h");

    /// <summary>
    /// 程序入口。
    /// </summary>
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 0;
        }

        try
        {
            return args[0] switch
            {
                "detect" => await DetectAsync(args[1..]).ConfigureAwait(false),
                "versions" => await VersionsAsync(args[1..]).ConfigureAwait(false),
                "pack" => await PackAsync(args[1..]).ConfigureAwait(false),
                "upgrade" => await UpgradeAsync(args[1..]).ConfigureAwait(false),
                "runtime" => await RuntimeAsync(args[1..]).ConfigureAwait(false),
                "--help" or "-h" or "help" => PrintUsage(),
                _ => Unknown(args[0]),
            };
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"错误:{e.Message}");
            return e is NwjsIndexUnavailableException ? 3 : 1;
        }
    }

    // ─────────────────────────── detect ───────────────────────────

    private static async Task<int> DetectAsync(string[] args)
    {
        if (WantsHelp(args)) { return PrintUsage(); }

        var path = GetOption(args, "--path") ?? throw new ArgumentException("缺少 --path <目录>");
        var json = HasFlag(args, "--json");

        var project = MVProject.Detect(Path.GetFullPath(path));

        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                path,
                kind = project?.Kind.ToString()?.ToLowerInvariant(),
                platform = project?.Platform.ToString()?.ToLowerInvariant(),
                currentNwjsVersion = project?.CurrentNwjsVersion?.ToString(),
                editorVersion = project?.EditorVersion,
                macAppBundle = project?.MacAppBundlePath,
            }, JsonOut));
            return project is null ? 2 : 0;
        }

        if (project is null)
        {
            Console.WriteLine($"未能识别为 RPG Maker MV 项目:{path}");
            Console.WriteLine("要求:源工程需根目录含 Game.rpgproject(内容前缀 RPGMV);");
            Console.WriteLine("      打包目录需具备 www/data/System.json 与随包运行时标志文件(大小写敏感)。");
            return 2;
        }

        Console.WriteLine($"路径      : {project.RootPath}");
        Console.WriteLine($"形态      : {project.Kind}");
        Console.WriteLine($"平台      : {project.Platform?.ToString().ToLowerInvariant() ?? "-"}");
        Console.WriteLine($"当前版本  : {project.CurrentNwjsVersion?.ToString() switch
        {
            not null => project.CurrentNwjsVersion.ToString(),
            null when project.Platform == NwjsPlatform.MacOS => "未知(需 versions 索引按 chromium 反查)",
            null when project.Kind == MVProjectKind.Packaged => "未探测到(运行时文件可能损坏)",
            _ => "不适用(无随包运行时)",
        }}");
        if (project.EditorVersion is not null)
        {
            Console.WriteLine($"编辑器版本: {project.EditorVersion}");
        }

        if (project.Kind == MVProjectKind.DataOnlyExport)
        {
            Console.WriteLine("提示      : Mobile/Browser 导出仅含数据、无 nw.js 运行时,不在升级范围内(T11)。");
        }

        return 0;
    }

    // ─────────────────────────── versions ───────────────────────────

    private static async Task<int> VersionsAsync(string[] args)
    {
        if (WantsHelp(args)) { return PrintUsage(); }

        var platform = ParsePlatform(GetOption(args, "--platform"));
        var channel = GetOption(args, "--channel") switch
        {
            null => (NwjsChannel?)null,
            "stable" => NwjsChannel.Stable,
            "latest" => NwjsChannel.Latest,
            var other => throw new ArgumentException($"未知渠道:{other}(支持 stable|latest)"),
        };
        var arch = GetOption(args, "--arch");
        var json = HasFlag(args, "--json");
        var showAll = HasFlag(args, "--all");

        var source = new NwjsIndexReleaseSource(mirrorBase: GetOption(args, "--mirror"));
        var releases = await source.GetReleasesAsync(platform, channel, arch).ConfigureAwait(false);

        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(releases.Select(r => new
            {
                version = r.Version.ToString(),
                tag = r.VersionTag,
                platform = r.Platform.ToString().ToLowerInvariant(),
                arch = r.Arch,
                url = r.DownloadUrl,
                mirrorUrl = r.MirrorDownloadUrl,
                chromium = r.ChromiumVersion,
                node = r.NodeVersion,
                date = r.Date,
                stable = r.IsStable,
                latest = r.IsLatest,
                lts = r.IsLts,
            }), JsonOut));
            return 0;
        }

        var shown = showAll ? releases : releases.Take(20).ToList();
        Console.WriteLine($"nw.js 发行版({platform.ToString().ToLowerInvariant()}/{shown.Count}/{releases.Count},从新到旧):");
        foreach (var r in shown)
        {
            var marks = new List<string>();
            if (r.IsStable) { marks.Add("stable★默认"); }
            if (r.IsLatest) { marks.Add("latest"); }
            if (r.IsLts) { marks.Add("lts(历史线,仅展示)"); }
            Console.WriteLine($"  {r.Version,-10} {r.Date ?? "",-12} chromium {r.ChromiumVersion ?? "?",-16} {(marks.Count > 0 ? string.Join(",", marks) : "")}");
        }

        if (!showAll && releases.Count > shown.Count)
        {
            Console.WriteLine($"  … 其余 {releases.Count - shown.Count} 条省略(--all 查看全部,--json 机器可读)");
        }

        return 0;
    }

    // ─────────────────────────── pack ───────────────────────────

    private static async Task<int> PackAsync(string[] args)
    {
        if (WantsHelp(args)) { return PrintUsage(); }

        var sourcePath = GetOption(args, "--source") ?? throw new ArgumentException("缺少 --source <源工程目录>");
        var outDir = GetOption(args, "--out") ?? throw new ArgumentException("缺少 --out <输出目录>");
        var platform = ParsePlatform(GetOption(args, "--platform"));
        var version = GetOption(args, "--version");
        var arch = GetOption(args, "--arch");
        var name = GetOption(args, "--name") ?? "Game";
        var package = GetOption(args, "--package");
        var json = HasFlag(args, "--json");

        var project = MVProject.Detect(Path.GetFullPath(sourcePath));
        if (project is null)
        {
            Console.Error.WriteLine($"未能识别为 MV 项目:{sourcePath}(打包要求源工程,根含 Game.rpgproject)");
            return 2;
        }

        if (project.Kind != MVProjectKind.Source)
        {
            Console.Error.WriteLine($"打包输入必须是源工程,当前识别为 {project.Kind}:{project.RootPath}");
            return 2;
        }

        var index = new NwjsIndexReleaseSource(mirrorBase: GetOption(args, "--mirror"));

        // 显式 --version 时从索引精确定位(接受 0.123.0 或 v0.123.0 写法);缺省由打包器取 stable(T6)
        NwjsRelease? release = null;
        if (version is not null)
        {
            var tag = version.StartsWith("v", StringComparison.Ordinal) ? version : "v" + version;
            var releases = await index.GetReleasesAsync(platform, arch: arch).ConfigureAwait(false);
            release = releases.FirstOrDefault(r => r.VersionTag == tag)
                ?? throw new ArgumentException($"索引中未找到 {platform.ToString().ToLowerInvariant()}/{tag}(用 versions 命令查看可用版本)");
        }

        var packer = new MVProjectPacker(index);
        try
        {
            var result = await packer.PackAsync(
                project, platform, outDir, release,
                new MVPackOptions
                {
                    Name = name,
                    PackagePath = package,
                    VerifySha256 = HasFlag(args, "--sha256"),
                },
                SyncProgressPrinter.Instance).ConfigureAwait(false);

            if (json)
            {
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    output = result.OutputDirectory,
                    name = result.GameName,
                    platform = result.Platform.ToString().ToLowerInvariant(),
                    arch = result.Arch,
                    nwjs = result.NwjsVersionTag,
                }, JsonOut));
            }

            return 0;
        }
        catch (NwjsIndexUnavailableException)
        {
            throw; // 索引待人工(T2):维持退出码 3 约定
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // 打包器已包装"半成品清理"语境,此处只透出信息;索引类异常走 Main 的码 3
            Console.Error.WriteLine(e.Message);
            return e is InvalidOperationException ? 5 : 1;
        }
    }

    // ─────────────────────────── upgrade ───────────────────────────

    private static async Task<int> UpgradeAsync(string[] args)
    {
        if (WantsHelp(args)) { return PrintUsage(); }

        var path = GetOption(args, "--path") ?? throw new ArgumentException("缺少 --path <打包游戏目录>");
        var version = GetOption(args, "--version");
        var arch = GetOption(args, "--arch");
        var package = GetOption(args, "--package");
        var backup = GetOption(args, "--backup");
        var json = HasFlag(args, "--json");

        var project = MVProject.Detect(Path.GetFullPath(path));
        if (project is null)
        {
            Console.Error.WriteLine($"未能识别为 MV 打包目录:{path}");
            return 2;
        }

        if (project.Kind != MVProjectKind.Packaged)
        {
            Console.Error.WriteLine($"升级对象必须是打包状态目录,当前识别为 {project.Kind}:{project.RootPath}(源工程请用 pack,纯数据导出不在范围 T11)");
            return 2;
        }

        var index = new NwjsIndexReleaseSource(mirrorBase: GetOption(args, "--mirror"));
        var platform = project.Platform!.Value;

        NwjsRelease? release = null;
        if (version is not null)
        {
            var tag = version.StartsWith("v", StringComparison.Ordinal) ? version : "v" + version;
            var releases = await index.GetReleasesAsync(platform, arch: arch).ConfigureAwait(false);
            release = releases.FirstOrDefault(r => r.VersionTag == tag)
                ?? throw new ArgumentException($"索引中未找到 {platform.ToString().ToLowerInvariant()}/{tag}(用 versions 命令查看可用版本)");
        }

        var upgrader = new ProjectInplaceUpgrader(index);
        try
        {
            var result = await upgrader.UpgradeAsync(
                project, release,
                new MVPUpgradeOptions
                {
                    DryRun = HasFlag(args, "--dry-run"),
                    VerifySha256 = HasFlag(args, "--sha256"),
                    PackagePath = package,
                    BackupDirectory = backup,
                },
                SyncProgressPrinter.Instance).ConfigureAwait(false);

            if (json)
            {
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    from = result.FromVersion?.ToString(),
                    to = result.ToVersion.ToString(),
                    backup = result.BackupPath,
                    dryRun = HasFlag(args, "--dry-run"),
                }, JsonOut));
            }

            return 0;
        }
        catch (NwjsIndexUnavailableException)
        {
            throw; // 索引待人工(T2):维持退出码 3 约定
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // 升级器已保证失败时自动回滚(游戏目录恢复原样),此处透出信息
            Console.Error.WriteLine(e.Message);
            return e is InvalidOperationException or AggregateException ? 6 : 1;
        }
    }

    // ─────────────────────────── runtime ───────────────────────────

    private static async Task<int> RuntimeAsync(string[] args)
    {
        if (WantsHelp(args)) { return PrintUsage(); }

        var sub = args.Length > 0 ? args[0] : throw new ArgumentException("runtime 需要子命令 install|list|command");
        var rest = args[1..];
        var json = HasFlag(rest, "--json");
        var root = GetOption(rest, "--root");

        switch (sub)
        {
            case "install":
            {
                var platform = ParsePlatform(GetOption(rest, "--platform"));
                var index = new NwjsIndexReleaseSource(mirrorBase: GetOption(rest, "--mirror"));
                var manager = new SharedNwjsRuntimeManager(index);

                NwjsRelease? release = null;
                var version = GetOption(rest, "--version");
                if (version is not null)
                {
                    var tag = version.StartsWith("v", StringComparison.Ordinal) ? version : "v" + version;
                    var releases = await index.GetReleasesAsync(platform, arch: GetOption(rest, "--arch")).ConfigureAwait(false);
                    release = releases.FirstOrDefault(r => r.VersionTag == tag)
                        ?? throw new ArgumentException($"索引中未找到 {platform.ToString().ToLowerInvariant()}/{tag}(用 versions 命令查看可用版本)");
                }

                try
                {
                    var dir = await manager.InstallAsync(platform, release,
                        new MVSharedRuntimeOptions
                        {
                            RootOverride = root,
                            PackagePath = GetOption(rest, "--package"),
                            VerifySha256 = HasFlag(rest, "--sha256"),
                            Force = HasFlag(rest, "--force"),
                        },
                        SyncProgressPrinter.Instance).ConfigureAwait(false);

                    if (json)
                    {
                        Console.WriteLine(JsonSerializer.Serialize(new { directory = dir, platform = platform.ToString().ToLowerInvariant() }, JsonOut));
                    }

                    return 0;
                }
                catch (NwjsIndexUnavailableException)
                {
                    throw; // 索引待人工(T2):维持退出码 3 约定
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // 安装器保证失败只留 staging 清理,正式目录不受影响
                    Console.Error.WriteLine(e.Message);
                    return e is InvalidOperationException ? 7 : 1;
                }
            }

            case "list":
            {
                var infos = SharedNwjsRuntimeManager.ListInstalled(root);
                if (json)
                {
                    Console.WriteLine(JsonSerializer.Serialize(infos.Select(i => new
                    {
                        platform = i.Platform.ToString().ToLowerInvariant(),
                        version = i.Version.ToString(),
                        directory = i.Directory,
                        executable = i.ExecutablePath,
                        sizeBytes = i.SizeBytes,
                        installedAt = i.InstalledAt.ToString("yyyy-MM-dd HH:mm:ss"),
                    }), JsonOut));
                    return 0;
                }

                if (infos.Count == 0)
                {
                    Console.WriteLine("共享根下没有已安装的运行时(runtime install 安装)。");
                    return 0;
                }

                Console.WriteLine("已安装的共享 nw.js 运行时(从新到旧):");
                foreach (var i in infos)
                {
                    var exe = i.ExecutablePath is null ? "可执行缺失!" : "ok";
                    Console.WriteLine($"  {i.Platform.ToString().ToLowerInvariant(),-6} {i.Version,-10} {i.SizeBytes / 1024 / 1024,5} MB  {exe}  {i.Directory}");
                }

                return 0;
            }

            case "command":
            {
                var projectPath = GetOption(rest, "--path") ?? throw new ArgumentException("runtime command 缺少 --path <源工程目录>");
                var platform = ParsePlatform(GetOption(rest, "--platform"));
                var candidate = ResolveInstalledVersion(platform, root, GetOption(rest, "--version"));
                if (candidate is null)
                {
                    Console.Error.WriteLine($"该平台没有可用的共享运行时,请先运行:mvsharp runtime install --platform {platform.ToString().ToLowerInvariant()}");
                    return 7;
                }

                var command = SharedNwjsRuntimeManager.LaunchCommand(candidate.Directory, candidate.Platform, projectPath);
                if (json)
                {
                    Console.WriteLine(JsonSerializer.Serialize(new { command, version = candidate.Version.ToString(), runtime = candidate.Directory }, JsonOut));
                }
                else
                {
                    Console.WriteLine(command);
                    Console.WriteLine("说明:命令仅供复制到终端或脚本使用;本工具不会写入或修改 MV 编辑器的 F5 配置(路径 B 已确认)。");
                }

                return 0;
            }

            default:
                return Unknown($"runtime {sub}");
        }
    }

    /// <summary>command 用版本定位:显式 --version 精确匹配,缺省取该平台最高已装版本(纯本地,不触网)。</summary>
    private static SharedRuntimeInfo? ResolveInstalledVersion(NwjsPlatform platform, string? root, string? version)
    {
        var infos = SharedNwjsRuntimeManager.ListInstalled(root)
            .Where(i => i.Platform == platform && i.ExecutablePath is not null)
            .ToList();
        if (version is null)
        {
            return infos.FirstOrDefault(); // 列表已按版本降序
        }

        var normalized = version.TrimStart('v');
        return infos.FirstOrDefault(i => i.Version.ToString() == normalized)
            ?? throw new ArgumentException($"共享运行时中没有 {platform.ToString().ToLowerInvariant()}/{normalized}(runtime list 查看已装版本)");
    }

    // ─────────────────────────── 参数工具 ───────────────────────────

    private static NwjsPlatform ParsePlatform(string? token) => token switch
    {
        null => CurrentPlatform(),
        "win" => NwjsPlatform.Windows,
        "osx" or "mac" => NwjsPlatform.MacOS,
        "linux" => NwjsPlatform.Linux,
        _ => throw new ArgumentException($"未知平台:{token}(支持 win|osx|linux)"),
    };

    /// <summary>未显式指定平台时跟随当前操作系统(T1)。</summary>
    private static NwjsPlatform CurrentPlatform()
    {
        if (OperatingSystem.IsWindows()) { return NwjsPlatform.Windows; }
        if (OperatingSystem.IsMacOS()) { return NwjsPlatform.MacOS; }
        return NwjsPlatform.Linux;
    }

    private static string? GetOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == name) { return args[i + 1]; }
        }

        return null;
    }

    private static bool HasFlag(string[] args, string name) => args.Contains(name, StringComparer.Ordinal);

    private static int PrintUsage()
    {
        Console.WriteLine("用法: mvsharp <命令> [参数]");
        Console.WriteLine("  detect   --path <dir> [--json]");
        Console.WriteLine("  versions [--platform win|osx|linux] [--channel stable|latest] [--arch x64|arm64|ia32] [--mirror <基址>] [--all] [--json]");
        Console.WriteLine("  pack     --source <dir> --out <dir> [--platform win|osx|linux] [--version <v>] [--arch x64|arm64|ia32] [--name <游戏名>] [--package <正文包>] [--mirror <基址>] [--sha256] [--json]");
        Console.WriteLine("  upgrade  --path <dir> [--version <v>] [--arch x64|arm64|ia32] [--package <正文包>] [--mirror <基址>] [--sha256] [--dry-run] [--backup <目录>] [--json]");
        Console.WriteLine("  runtime  install [--version <v>] [--platform win|osx|linux] [--arch x64|arm64|ia32] [--package <正文包>] [--mirror <基址>] [--sha256] [--root <目录>] [--force] [--json]");
        Console.WriteLine("  runtime  list [--root <目录>] [--json]");
        Console.WriteLine("  runtime  command --path <源工程目录> [--version <v>] [--platform ...] [--root <目录>] [--json]");
        return 0;
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"未知命令:{command}");
        PrintUsage();
        return 1;
    }
}
