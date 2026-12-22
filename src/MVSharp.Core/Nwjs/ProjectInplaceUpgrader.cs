namespace MVSharp.Core.Nwjs;

/// <summary>升级可选参数(路径 A)。</summary>
public sealed record MVPUpgradeOptions
{
    /// <summary>干跑:只输出替换计划,不写任何文件(README 示例 `-DryRun`)。</summary>
    public bool DryRun { get; init; }

    /// <summary>是否强制 SHA256 校验(T3 用户开关);开启而索引无校验值时报错。</summary>
    public bool VerifySha256 { get; init; }

    /// <summary>人工投递的正文包路径(.zip/.tar.gz,T19 离线渠道);非空时跳过网络下载。</summary>
    public string? PackagePath { get; init; }

    /// <summary>备份目录;null 时使用项目根内 <c>mvsharp-backup-&lt;时间戳&gt;</c>。</summary>
    public string? BackupDirectory { get; init; }

    /// <summary>T13 差异规则表(人工口述产物);null 时使用 <see cref="CompatInjector.PendingRules"/>——§1 策略已定稿、§2/§4 内容待口述,相应步骤明确跳过不静默。</summary>
    public CompatRules? CompatRules { get; init; }
}

/// <summary>
/// 升级策略:对"打包状态"的游戏目录做项目内替换(路径 A,已确认 T4/T5/T13/T14)。
/// 流程:严格检查 → 取包(官方/镜像/人工投递)+ 可选 SHA256 → 解压到临时目录 → 备份(移动到项目内时间戳目录)
/// → 按新版本清单**保守覆盖**(v1 不清理清单外残留 T5;Windows 主程序改回原名 T4;
/// macOS 替换 Versions/ 整树并同步 Info.plist 版本键 T14,Resources/app.nw 游戏数据绝不触碰)
/// → 任一步失败自动回滚(新增删除、备份归位)。游戏数据与根 package.json 不受触碰。
/// 兼容注入(T13)机制已就绪(注入/备份/回滚,见 <see cref="CompatInjector"/>);差异规则内容(§2/§4)以人工口述为准,
/// 未定稿时升级仅明确提示"未注入",不触碰 package.json 与 index.html。
/// </summary>
public sealed class ProjectInplaceUpgrader
{
    private readonly INwjsReleaseSource _releaseSource;
    private readonly NwjsDownloader _downloader;

    /// <summary>构造升级器。</summary>
    /// <param name="releaseSource">版本信息来源(索引/镜像,兼作 SHA256 数据源)。</param>
    /// <param name="http">可注入的 HttpClient(便于测试与代理配置);null 时使用默认实例。</param>
    public ProjectInplaceUpgrader(INwjsReleaseSource releaseSource, HttpClient? http = null)
    {
        _releaseSource = releaseSource;
        _downloader = new NwjsDownloader(http);
    }

    /// <summary>
    /// 将已打包的 MV 游戏目录中的 nw.js 运行时升级到指定版本。
    /// </summary>
    /// <param name="project">已识别的 MV 项目(必须处于打包状态且平台可判定)。</param>
    /// <param name="target">目标发行版;null 时按平台取 stable、架构跟随当前环境(T1/T6)。</param>
    /// <param name="options">升级参数;null 使用默认(在线下载、不校验、项目内备份)。</param>
    /// <param name="progress">人类可读进度报告(可为 null)。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>升级结果摘要(原版本、新版本、备份路径)。</returns>
    public async Task<UpgradeResult> UpgradeAsync(
        MVProject project,
        NwjsRelease? target = null,
        MVPUpgradeOptions? options = null,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new MVPUpgradeOptions();
        if (project.Kind != MVProjectKind.Packaged || project.Platform is null)
        {
            throw new InvalidOperationException($"升级对象必须是可判定平台的打包目录,当前:{project.Kind}/{project.Platform?.ToString() ?? "-"}({project.RootPath})");
        }

        var platform = project.Platform.Value;
        var release = target ?? await ResolveStableAsync(platform, cancellationToken).ConfigureAwait(false);
        var backupRoot = Path.GetFullPath(options.BackupDirectory
            ?? Path.Combine(project.RootPath, "mvsharp-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")));

        var temp = Path.Combine(Path.GetTempPath(), "mvsharp-upgrade-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            var fileName = Path.GetFileName(new Uri(release.DownloadUrl).AbsolutePath);

            // 取包与解压全部在临时目录:游戏目录在任何失败点上保持原样
            var archive = await _downloader.DownloadRuntimeAsync(
                release, _releaseSource, Path.Combine(temp, fileName),
                options.VerifySha256, options.PackagePath, progress, cancellationToken).ConfigureAwait(false);

            var extractDir = Path.Combine(temp, "extract");
            Directory.CreateDirectory(extractDir);
            progress?.Report($"正在解压 {fileName}…");
            MVArchive.Extract(archive, extractDir);
            var runtimeRoot = MVProjectPacker.FindRuntimeRoot(extractDir);

            var manifest = BuildManifest(runtimeRoot, platform);
            if (manifest.Count == 0)
            {
                throw new InvalidOperationException($"正文包未找到任何运行时文件:{runtimeRoot}");
            }

            var plan = BuildPlan(project, platform, manifest, backupRoot);
            progress?.Report($"替换计划:{plan.Replaced.Count} 项覆盖(先备份)、{plan.Added.Count} 项新增(保守覆盖,不清理清单外残留 T5)");
            foreach (var line in plan.DryRunReport)
            {
                progress?.Report("  " + line);
            }

            if (options.DryRun)
            {
                progress?.Report("干跑结束,未做任何修改。");
                return new UpgradeResult(project.CurrentNwjsVersion, release.Version, backupRoot);
            }

            // 备份先于任何游戏目录写操作(已确认:写前必有完整备份);moved 只记录真正移动成功的项,回滚不误动备份目录里的既有文件
            Directory.CreateDirectory(backupRoot);
            var moved = new List<(string Source, string Snapshot)>();
            try
            {
                foreach (var (source, snapshot) in plan.Backup)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(snapshot)!);
                    if (Directory.Exists(source))
                    {
                        Directory.Move(source, snapshot);
                    }
                    else
                    {
                        File.Move(source, snapshot);
                    }

                    moved.Add((source, snapshot));
                }

                foreach (var (srcRel, dst) in plan.Replaced.Concat(plan.Added))
                {
                    var src = Path.Combine(runtimeRoot, srcRel);
                    if (Directory.Exists(src))
                    {
                        MVProjectPacker.CopyDirectory(src, dst);
                    }
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                        File.Copy(src, dst);
                    }
                }

                PostApply(project, platform, release, backupRoot, options, progress);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Rollback(plan, moved, backupRoot);
                throw new InvalidOperationException($"升级失败,已从备份恢复:{e.Message}", e);
            }

            progress?.Report($"升级完成:{project.CurrentNwjsVersion?.ToString() ?? "?"} → {release.VersionTag};备份保留于 {backupRoot}");
            return new UpgradeResult(project.CurrentNwjsVersion, release.Version, backupRoot);
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// 事后回滚(编辑器"回滚上次操作",设计稿 §3 危险动作显性化):把某次升级留下的备份目录内容移回项目原位。
    /// 命名映射是 <see cref="SnapshotRel"/> 的逆向:Windows/Linux 备份顶层条目名即项目根相对路径
    /// (含 T4 保名的主程序);macOS 的 Contents/&lt;条目&gt; 逐子项归位到 bundle/Contents(绝不整目录替换,
    /// 游戏数据 app.nw 从不进备份、也绝不被触碰),顶层 Info.plist(就地改写前的复制备份)归位到 bundle/Contents/Info.plist。
    /// 与失败自动回滚同一语义:移动而非复制,完成后备份目录清空;
    /// 升级新增而备份中不存在的运行时文件按 T5 保守原则保留(摘要中提示人工清理)。
    /// </summary>
    /// <param name="project">已识别的打包项目(平台可判定)。</param>
    /// <param name="backupRoot">某次 <see cref="UpgradeResult.BackupPath"/> 指向的备份目录。</param>
    /// <param name="progress">人类可读进度报告(可为 null)。</param>
    /// <returns>归位的备份条目相对路径清单(操作摘要用)。</returns>
    public static List<string> RestoreFromBackup(MVProject project, string backupRoot, IProgress<string>? progress = null)
    {
        if (project.Kind != MVProjectKind.Packaged || project.Platform is null)
        {
            throw new InvalidOperationException($"回滚对象必须是打包目录,当前:{project.Kind}/{project.Platform?.ToString() ?? "-"}({project.RootPath})");
        }

        if (!Directory.Exists(backupRoot))
        {
            throw new InvalidOperationException($"备份目录不存在:{backupRoot}");
        }

        var platform = project.Platform.Value;
        var restored = new List<string>();

        // T13 兼容注入的备份子目录(复制语义)先单独回滚,不参与运行时条目的移动归位
        if (File.Exists(Path.Combine(backupRoot, "compat", "manifest.json")))
        {
            foreach (var compatItem in CompatInjector.RestoreFromBackup(project, Path.Combine(backupRoot, "compat")))
            {
                restored.Add("compat:" + compatItem);
            }

            progress?.Report("兼容注入(T13)已回滚:index.html/package.json 备份归位,compat/ 产物移除。");
        }

        // macOS 备份内的 Contents 是壳目录,拆到子项再映射;其中 Resources 同样是壳
        // (备份内只放逐子项快照,整目录归位会连游戏数据 app.nw 一起带走),需再拆一层;
        // 其余平台顶层条目即映射单元(单元都是升级时整项移动的产物,可整项归位)
        var entries = new List<(string Source, string Rel)>();
        foreach (var top in Directory.EnumerateFileSystemEntries(backupRoot))
        {
            var name = Path.GetFileName(top)!;
            if (platform != NwjsPlatform.MacOS || !name.Equals("Contents", StringComparison.Ordinal) || !Directory.Exists(top))
            {
                entries.Add((top, name));
                continue;
            }

            foreach (var child in Directory.EnumerateFileSystemEntries(top))
            {
                var childName = Path.GetFileName(child)!;
                if (childName.Equals("Resources", StringComparison.Ordinal) && Directory.Exists(child))
                {
                    foreach (var grand in Directory.EnumerateFileSystemEntries(child))
                    {
                        entries.Add((grand, $"Contents/Resources/{Path.GetFileName(grand)}"));
                    }
                }
                else
                {
                    entries.Add((child, "Contents/" + childName));
                }
            }
        }

        foreach (var (source, rel) in entries)
        {
            var dst = BackupDestination(project, platform, rel);
            if (dst is null)
            {
                progress?.Report($"跳过未识别的备份条目:{rel}(保持原样,请人工核对)。");
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            if (Directory.Exists(dst))
            {
                Directory.Delete(dst, recursive: true);
            }
            else if (File.Exists(dst))
            {
                File.Delete(dst);
            }

            if (Directory.Exists(source))
            {
                Directory.Move(source, dst);
            }
            else
            {
                File.Move(source, dst);
            }

            restored.Add(rel);
        }

        progress?.Report(restored.Count switch
        {
            0 => $"备份目录内没有可归位条目:{backupRoot}",
            _ => $"回滚完成:{restored.Count} 项已归位;备份目录已清空 {backupRoot};升级期间新增的运行时文件按保守原则保留(T5),如需彻底还原请人工清理。",
        });
        return restored;
    }

    /// <summary>备份条目相对路径 → 项目内归位目标;无法映射(含防御性排除 app.nw)返回 null。</summary>
    private static string? BackupDestination(MVProject project, NwjsPlatform platform, string rel)
    {
        var relLocal = rel.Replace('/', Path.DirectorySeparatorChar);
        if (platform != NwjsPlatform.MacOS)
        {
            return Path.Combine(project.RootPath, relLocal);
        }

        var bundle = project.MacAppBundlePath ?? project.RootPath;
        if (rel.Equals("Info.plist", StringComparison.Ordinal))
        {
            return Path.Combine(bundle, "Contents", "Info.plist");
        }

        // 只接受 Contents 壳下的子项;app.nw 属游戏数据,即使异常出现在备份中也绝不归位
        return rel.StartsWith("Contents/", StringComparison.Ordinal) && !rel.Contains("app.nw", StringComparison.Ordinal)
            ? Path.Combine(bundle, relLocal)
            : null;
    }

    /// <summary>未显式指定版本时取平台 stable、架构跟随当前环境(T1/T6)。</summary>
    private async Task<NwjsRelease> ResolveStableAsync(NwjsPlatform platform, CancellationToken ct)
    {
        var releases = await _releaseSource.GetReleasesAsync(platform, NwjsChannel.Stable, cancellationToken: ct).ConfigureAwait(false);
        return releases.Count > 0
            ? releases[0]
            : throw new InvalidOperationException($"索引中没有 {platform} 平台的 stable 版本,请显式指定目标版本。");
    }

    /// <summary>
    /// 新版本运行时清单,每项为 (正文包内相对运行时根的路径, 游戏侧替换键):
    /// Windows/Linux 为运行时根顶层全部条目(根 package.json 防呆排除),替换键即条目名;
    /// macOS 为 nwjs.app/Contents 顶层条目(排除 Info.plist——版本键就地同步而非整份复写),
    /// Resources 拆到子项级并排除 app.nw(游戏数据,绝不触碰),替换键取 Contents 相对路径。
    /// </summary>
    private static List<(string SrcRel, string Key)> BuildManifest(string runtimeRoot, NwjsPlatform platform)
    {
        if (platform != NwjsPlatform.MacOS)
        {
            return Directory.EnumerateFileSystemEntries(runtimeRoot)
                .Select(e => Path.GetFileName(e)!)
                .Where(n => !n.Equals("package.json", StringComparison.Ordinal))
                .Select(n => (SrcRel: n, Key: n))
                .ToList();
        }

        var bundle = Directory.EnumerateDirectories(runtimeRoot, "*.app").FirstOrDefault()
            ?? throw new InvalidOperationException($"正文包中未找到 .app 运行时包:{runtimeRoot}");
        var contents = Path.Combine(bundle, "Contents");
        var bundlePrefix = Path.GetRelativePath(runtimeRoot, bundle).Replace(Path.DirectorySeparatorChar, '/') + "/Contents/";

        var manifest = new List<(string SrcRel, string Key)>();
        foreach (var entry in Directory.EnumerateFileSystemEntries(contents))
        {
            var name = Path.GetFileName(entry);
            if (name.Equals("Info.plist", StringComparison.Ordinal)) { continue; }

            if (name.Equals("Resources", StringComparison.Ordinal))
            {
                // 逐项(深度2):保住 app.nw;T14 的 Versions 整树替换不受影响
                foreach (var child in Directory.EnumerateFileSystemEntries(entry))
                {
                    var childName = Path.GetFileName(child);
                    if (!childName.Equals("app.nw", StringComparison.Ordinal))
                    {
                        manifest.Add((SrcRel: bundlePrefix + "Resources/" + childName, Key: "Resources/" + childName));
                    }
                }
            }
            else
            {
                manifest.Add((SrcRel: bundlePrefix + name, Key: name));
            }
        }

        return manifest;
    }

    internal sealed record UpgradePlan(
        List<(string Source, string Snapshot)> Backup,
        List<(string SrcRel, string Dst)> Replaced,
        List<(string SrcRel, string Dst)> Added,
        List<string> DryRunReport,
        string? GameExeName);

    /// <summary>把清单映射到游戏目录现状:已存在→移动备份+覆盖;不存在→新增;Windows 主程序名保留(T4);macOS 另备份 Info.plist(T14)。</summary>
    private static UpgradePlan BuildPlan(MVProject project, NwjsPlatform platform, List<(string SrcRel, string Key)> manifest, string backupRoot)
    {
        string? gameExe = null;
        if (platform == NwjsPlatform.Windows)
        {
            var exes = Directory.EnumerateFiles(project.RootPath, "*.exe")
                .Select(f => Path.GetFileName(f)!)
                .Where(n => !n.Equals("nw.exe", StringComparison.Ordinal))
                .ToList();
            gameExe = exes.Count switch
            {
                0 => null,
                1 => exes[0],
                _ => throw new InvalidOperationException($"游戏根目录存在多个 .exe({string.Join(", ", exes)}),无法确定主程序名;请人工整理后重试。"),
            };
        }

        var plan = new UpgradePlan([], [], [], [], gameExe);
        foreach (var (srcRel, rel) in manifest)
        {
            var dst = DestinationOf(project, platform, rel, gameExe);
            // 备份内命名与游戏侧文件名一致(Windows nw.exe→主程序名,T4),便于人工对照恢复
            var snapshot = Path.Combine(backupRoot, SnapshotRel(platform, rel, gameExe));

            if (Directory.Exists(dst))
            {
                plan.Backup.Add((dst, snapshot));
                plan.Replaced.Add((srcRel, dst));
                plan.DryRunReport.Add($"覆盖目录(先备份): {rel}");
            }
            else if (File.Exists(dst))
            {
                plan.Backup.Add((dst, snapshot));
                plan.Replaced.Add((srcRel, dst));
                plan.DryRunReport.Add($"覆盖文件(先备份): {rel}");
            }
            else
            {
                plan.Added.Add((srcRel, dst));
                plan.DryRunReport.Add($"新增: {rel}");
            }
        }

        // macOS Info.plist:不整份替换(保住游戏名键),仅就地同步版本键(T14);
        // 版本键写入发生在 PostApply,其"先备份"紧邻写入执行(移动会把原文件从游戏目录带走,不适用)。
        if (platform == NwjsPlatform.MacOS && project.MacAppBundlePath is not null)
        {
            var plist = Path.Combine(project.MacAppBundlePath, "Contents", "Info.plist");
            if (File.Exists(plist))
            {
                plan.DryRunReport.Add("改写(先备份): Contents/Info.plist 版本键(T14)");
            }
        }

        return plan;
    }

    /// <summary>备份目录内的相对命名:mac 加 Contents 前缀;Windows 主程序按其实际文件名(T4);其余即替换键。</summary>
    private static string SnapshotRel(NwjsPlatform platform, string key, string? gameExe)
        => platform switch
        {
            NwjsPlatform.MacOS => Path.Combine("Contents", key.Replace('/', Path.DirectorySeparatorChar)),
            NwjsPlatform.Windows when key.Equals("nw.exe", StringComparison.Ordinal) && gameExe is not null => gameExe,
            _ => key.Replace('/', Path.DirectorySeparatorChar),
        };

    /// <summary>替换目标位置(Windows nw.exe → 原主程序名,T4;macOS 进 &lt;Name&gt;.app/Contents;其余平铺游戏根)。</summary>
    private static string DestinationOf(MVProject project, NwjsPlatform platform, string rel, string? gameExe)
    {
        var relLocal = rel.Replace('/', Path.DirectorySeparatorChar);
        if (platform == NwjsPlatform.MacOS)
        {
            return Path.Combine(project.MacAppBundlePath ?? project.RootPath, "Contents", relLocal);
        }

        if (platform == NwjsPlatform.Windows && rel.Equals("nw.exe", StringComparison.Ordinal) && gameExe is not null)
        {
            return Path.Combine(project.RootPath, gameExe);
        }

        return Path.Combine(project.RootPath, relLocal);
    }

    /// <summary>替换完成后的平台收尾:Linux 补 nw 可执行位;macOS Info.plist 版本键同步(写前先复制备份,T14);兼容注入(T13,规则内容待口述时明确跳过)。</summary>
    private static void PostApply(MVProject project, NwjsPlatform platform, NwjsRelease release, string backupRoot, MVPUpgradeOptions options, IProgress<string>? progress)
    {
        if (platform == NwjsPlatform.Linux && !OperatingSystem.IsWindows())
        {
            var nw = Path.Combine(project.RootPath, "nw");
            if (File.Exists(nw))
            {
                File.SetUnixFileMode(nw,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }
        }

        if (platform == NwjsPlatform.MacOS)
        {
            SyncMacPlist(project, release, backupRoot);
        }

        // T13:机制已就绪(注入/备份/回滚),差异规则内容(§2 键改写、§4 垫片)以人工口述为准;
        // 规则表未定稿时 ApplyCompat 明确提示且不触碰游戏文件,绝不静默半实现。
        if (project.CurrentNwjsVersion is { } from)
        {
            CompatInjector.ApplyCompat(project, options, from, release.Version, backupRoot, progress);
        }
        else
        {
            progress?.Report("提示:升级前版本未探测到,T13 跳变策略无法判定,本次未执行兼容注入。");
        }
    }

    /// <summary>把 Info.plist 的 CFBundleShortVersionString/CFBundleVersion 同步到新 chromium(实测键形态 T14);写前先复制备份,游戏名键不动。</summary>
    private static void SyncMacPlist(MVProject project, NwjsRelease release, string backupRoot)
    {
        if (project.MacAppBundlePath is null || release.ChromiumVersion is null)
        {
            return; // 镜像降级索引无 components 信息:跳过键同步(下载后实测报错渠道仍在)
        }

        var plistPath = Path.Combine(project.MacAppBundlePath, "Contents", "Info.plist");
        if (!File.Exists(plistPath))
        {
            return;
        }

        var chromium = release.ChromiumVersion;
        var parts = chromium.Split('.');
        // 实测:CFBundleVersion 为 chromium 版本后两段(65.0.3325.146 → 3325.146)
        var bundleVersion = parts.Length >= 4 ? string.Join(".", parts[^2..]) : chromium;

        var plist = File.ReadAllText(plistPath);
        plist = MVProjectPacker.SetPlistString(plist, "CFBundleShortVersionString", chromium);
        plist = MVProjectPacker.SetPlistString(plist, "CFBundleVersion", bundleVersion);

        File.Copy(plistPath, Path.Combine(backupRoot, "Info.plist"), overwrite: true); // 就地改写前的原样备份
        File.WriteAllText(plistPath, plist);
    }

    /// <summary>失败回滚:本次新增(无备份对应物)删除,已移动成功的备份原位放回(未移动的既有文件不误动);回滚再失败时明示人工路径。</summary>
    private static void Rollback(UpgradePlan plan, List<(string Source, string Snapshot)> moved, string backupRoot)
    {
        var failures = new List<string>();

        foreach (var (_, dst) in plan.Added)
        {
            try
            {
                if (File.Exists(dst)) { File.Delete(dst); }
                else if (Directory.Exists(dst)) { Directory.Delete(dst, recursive: true); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failures.Add($"删除新增 {dst}:{e.Message}");
            }
        }

        foreach (var (source, snapshot) in moved)
        {
            try
            {
                if (!File.Exists(snapshot) && !Directory.Exists(snapshot)) { continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(source)!);
                if (Directory.Exists(snapshot))
                {
                    if (Directory.Exists(source)) { Directory.Delete(source, recursive: true); }
                    Directory.Move(snapshot, source);
                }
                else
                {
                    if (Directory.Exists(source)) { Directory.Delete(source, recursive: true); }
                    if (File.Exists(source)) { File.Delete(source); }
                    File.Move(snapshot, source);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failures.Add($"恢复 {source}:{e.Message}");
            }
        }

        if (failures.Count > 0)
        {
            throw new AggregateException(
                $"自动回滚不完整,请人工从备份目录恢复 {backupRoot}:" + string.Join("; ", failures),
                failures.Select(f => new IOException(f)));
        }
    }
}

/// <summary>
/// 升级结果摘要。
/// </summary>
/// <param name="FromVersion">升级前版本,识别失败时为 null。</param>
/// <param name="ToVersion">升级后版本。</param>
/// <param name="BackupPath">备份目录的绝对路径,便于人工回滚。</param>
public sealed record UpgradeResult(
    Bases.SemanticVersion? FromVersion,
    Bases.SemanticVersion ToVersion,
    string BackupPath);
