using MVSharp.Bases;

namespace MVSharp.Core.Nwjs;

/// <summary>共享运行时可选参数(路径 B)。</summary>
public sealed record MVSharedRuntimeOptions
{
    /// <summary>覆盖共享根目录(测试或自定义安装位置);null 时按平台取默认根(设计稿 §4)。</summary>
    public string? RootOverride { get; init; }

    /// <summary>人工投递的正文包路径(.zip/.tar.gz,T19 离线渠道);非空时跳过网络下载。</summary>
    public string? PackagePath { get; init; }

    /// <summary>是否强制 SHA256 校验(T3 用户开关)。</summary>
    public bool VerifySha256 { get; init; }

    /// <summary>已存在同版本时是否删除重装;false 时幂等跳过(TODO 二节:已存在时不静默覆盖)。</summary>
    public bool Force { get; init; }
}

/// <summary>一条已安装的共享运行时记录。</summary>
public sealed record SharedRuntimeInfo(
    NwjsPlatform Platform,
    SemanticVersion Version,
    string Directory,
    string? ExecutablePath,
    long SizeBytes,
    DateTimeOffset InstalledAt);

/// <summary>
/// 路径 B:用户级共享 nw.js 运行时(设计稿 §4,已确认 2026-12-22)。
/// 目录布局 <c>&lt;共享根&gt;/&lt;platform&gt;/&lt;version&gt;/</c>,可执行路径由布局推导;
/// 源工程开发阶段用它启动,工具**只生成可复制的启动命令,绝不改 MV 编辑器 F5 配置**。
/// 安装采取同卷原子发布:共享根内 <c>.staging-&lt;guid&gt;</c> 解压 → 整目录 Move 进位(同文件系统内 rename 原子);
/// 任一步失败只清 staging,正式目录不受影响。多个版本共存,升级即再装一份新版。
/// </summary>
public sealed class SharedNwjsRuntimeManager
{
    private readonly INwjsReleaseSource _releaseSource;
    private readonly NwjsDownloader _downloader;

    /// <summary>构造管理器。</summary>
    /// <param name="releaseSource">版本信息来源(索引/镜像,兼作 SHA256 数据源)。</param>
    /// <param name="http">可注入的 HttpClient(便于测试与代理配置);null 时使用默认实例。</param>
    public SharedNwjsRuntimeManager(INwjsReleaseSource releaseSource, HttpClient? http = null)
    {
        _releaseSource = releaseSource;
        _downloader = new NwjsDownloader(http);
    }

    /// <summary>默认共享根(设计稿 §4):Windows %LOCALAPPDATA%\MVSharp\nwjs;Linux ~/.local/share/MVSharp/nwjs;macOS ~/Library/Application Support/MVSharp/nwjs。</summary>
    public static string DefaultSharedRoot(NwjsPlatform platform)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return platform switch
        {
            NwjsPlatform.Windows => Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MVSharp", "nwjs"),
            NwjsPlatform.Linux => Path.Combine(home, ".local", "share", "MVSharp", "nwjs"),
            NwjsPlatform.MacOS => Path.Combine(home, "Library", "Application Support", "MVSharp", "nwjs"),
            _ => throw new ArgumentOutOfRangeException(nameof(platform)),
        };
    }

    /// <summary>
    /// 安装一个发行版到共享根;已存在且未指定 Force 时幂等跳过(不重复下载)。
    /// </summary>
    /// <param name="platform">目标平台。</param>
    /// <param name="target">要安装的发行版;null 时按平台取 stable、架构跟随当前环境(T1/T6)。</param>
    /// <param name="options">安装参数。</param>
    /// <param name="progress">人类可读进度报告(可为 null)。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>安装后的版本目录路径。</returns>
    public async Task<string> InstallAsync(
        NwjsPlatform platform,
        NwjsRelease? target = null,
        MVSharedRuntimeOptions? options = null,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new MVSharedRuntimeOptions();
        var root = Path.GetFullPath(options.RootOverride ?? DefaultSharedRoot(platform));
        var release = target ?? await ResolveStableAsync(platform, cancellationToken).ConfigureAwait(false);
        var versionDir = Path.Combine(root, NwjsIndexReleaseSource.PlatformToken(platform), release.Version.ToString());

        if (Directory.Exists(versionDir))
        {
            if (!options.Force)
            {
                progress?.Report($"共享运行时已存在,跳过安装:{versionDir}");
                return versionDir;
            }

            progress?.Report($"-Force 指定,删除既有版本目录后重装:{versionDir}");
            Directory.Delete(versionDir, recursive: true);
        }

        Directory.CreateDirectory(root);
        // staging 必须与目标同卷,Move 才是原子 rename;跨卷临时目录会让"原子发布"退化为复制
        var staging = Path.Combine(root, ".staging-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(staging);
            var fileName = Path.GetFileName(new Uri(release.DownloadUrl).AbsolutePath);
            var archive = await _downloader.DownloadRuntimeAsync(
                release, _releaseSource, Path.Combine(staging, fileName),
                options.VerifySha256, options.PackagePath, progress, cancellationToken).ConfigureAwait(false);

            var extractDir = Path.Combine(staging, "extract");
            Directory.CreateDirectory(extractDir);
            progress?.Report($"正在解压 {fileName}…");
            MVArchive.Extract(archive, extractDir);
            var runtimeRoot = MVProjectPacker.FindRuntimeRoot(extractDir);

            // 布局 <platform>/<version>/ = 运行时根内容平铺(可执行路径推导见 ExecutableRelativeTo)
            var contentDir = Path.Combine(staging, "v");
            MVProjectPacker.CopyDirectory(runtimeRoot, contentDir);
            FixupExecutable(contentDir, platform, progress);

            Directory.CreateDirectory(Path.GetDirectoryName(versionDir)!);
            Directory.Move(contentDir, versionDir); // 同卷原子发布
            progress?.Report($"共享运行时安装完成:nw.js {release.VersionTag} → {versionDir}");
            return versionDir;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            try { Directory.Delete(staging, recursive: true); } catch (IOException) { /* 清理失败不掩盖原始错误 */ }
            throw new InvalidOperationException($"共享运行时安装失败(正式目录未受影响):{e.Message}", e);
        }
        finally
        {
            // 成功时 staging 只剩空壳(contentDir 已 Move 走);失败分支已在 catch 内删除
            try { if (Directory.Exists(staging)) { Directory.Delete(staging, recursive: true); } } catch (IOException) { }
        }
    }

    /// <summary>列举共享根下已安装的运行时(全部平台目录,版本从新到旧)。</summary>
    public static List<SharedRuntimeInfo> ListInstalled(string? rootOverride = null)
    {
        var infos = new List<SharedRuntimeInfo>();
        foreach (var platform in new[] { NwjsPlatform.Windows, NwjsPlatform.Linux, NwjsPlatform.MacOS })
        {
            var platformDir = Path.Combine(rootOverride ?? DefaultSharedRoot(platform), NwjsIndexReleaseSource.PlatformToken(platform));
            if (!Directory.Exists(platformDir))
            {
                continue;
            }

            foreach (var versionEntry in Directory.EnumerateDirectories(platformDir))
            {
                var name = Path.GetFileName(versionEntry);
                // 目录名必须与规范版本串完全一致(x.y.z),拒绝 "0.29.0-missing"、staging 残留等
                if (name is null || !SemanticVersion.TryParse(name, out var parsed) || parsed is null || parsed.Value.ToString() != name)
                {
                    continue;
                }

                var version = parsed.Value;
                infos.Add(new SharedRuntimeInfo(
                    platform, version, versionEntry,
                    DeriveExecutable(versionEntry, platform),
                    DirectorySize(versionEntry),
                    Directory.GetCreationTime(versionEntry)));
            }
        }

        // SemanticVersion 自带 IComparable:直接降序(T12 约定)
        return infos
            .OrderByDescending(i => i.Version)
            .ThenBy(i => i.Platform.ToString(), StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>版本目录内的可执行相对路径(设计稿 §4:布局推导)。</summary>
    public static string ExecutableRelativeTo(NwjsPlatform platform) => platform switch
    {
        NwjsPlatform.Windows => "nw.exe",
        NwjsPlatform.Linux => "nw",
        NwjsPlatform.MacOS => Path.Combine("nwjs.app", "Contents", "MacOS", "nwjs"),
        _ => throw new ArgumentOutOfRangeException(nameof(platform)),
    };

    /// <summary>生成用共享运行时启动源工程的命令(仅生成文本,不写任何配置;路径 B 人工确认口径)。</summary>
    public static string LaunchCommand(string versionDir, NwjsPlatform platform, string projectPath)
    {
        var exe = Path.GetFullPath(Path.Combine(versionDir, ExecutableRelativeTo(platform)));
        var proj = Path.GetFullPath(projectPath);
        if (!File.Exists(exe))
        {
            throw new InvalidOperationException($"共享运行时可执行文件不存在:{exe}(版本目录不完整,请用 runtime install --force 重装)");
        }

        // Windows 命令习惯双引号;类 Unix 用单引号避免 $ 等符号展开
        return platform == NwjsPlatform.Windows
            ? $"\"{exe}\" \"{proj}\""
            : $"'{exe}' '{proj}'";
    }

    /// <summary>未显式指定版本时取平台 stable、架构跟随当前环境(T1/T6),与打包/升级口径一致。</summary>
    private async Task<NwjsRelease> ResolveStableAsync(NwjsPlatform platform, CancellationToken ct)
    {
        var releases = await _releaseSource.GetReleasesAsync(platform, NwjsChannel.Stable, cancellationToken: ct).ConfigureAwait(false);
        return releases.Count > 0
            ? releases[0]
            : throw new InvalidOperationException($"索引中没有 {platform} 平台的 stable 版本,请显式指定目标版本。");
    }

    /// <summary>安装收尾:Linux/macOS 在类 Unix 主机上补可执行位(zip 不带权限位,实测包内 MacOS 启动器需 +x)。</summary>
    private static void FixupExecutable(string contentDir, NwjsPlatform platform, IProgress<string>? progress)
    {
        if (OperatingSystem.IsWindows() || platform == NwjsPlatform.Windows)
        {
            return;
        }

        var exe = Path.Combine(contentDir, ExecutableRelativeTo(platform));
        if (File.Exists(exe))
        {
            File.SetUnixFileMode(exe,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        else
        {
            progress?.Report($"提示:正文包内未找到可执行文件 {ExecutableRelativeTo(platform)}(包体异常?),产物需人工核对。");
        }
    }

    private static string? DeriveExecutable(string versionDir, NwjsPlatform platform)
    {
        var exe = Path.Combine(versionDir, ExecutableRelativeTo(platform));
        return File.Exists(exe) ? exe : null;
    }

    private static long DirectorySize(string dir)
    {
        long total = 0;
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            try { total += new FileInfo(file).Length; } catch (IOException) { } // 枚举竞态不致命
        }

        return total;
    }

}
