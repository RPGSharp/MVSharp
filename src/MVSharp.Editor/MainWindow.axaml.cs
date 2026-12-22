using System.Collections.ObjectModel;
using System.Text;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using MVSharp.Bases;
using MVSharp.Core;
using MVSharp.Core.Nwjs;
using MVSharp.Editor.Services;

namespace MVSharp.Editor;

/// <summary>
/// 编辑器主窗口(设计稿 §4 已确认:单窗口三段式双栏)。
/// 本项目只做 界面编排 → 调用 MVSharp.Core 公开类型(MVProject/INwjsReleaseSource/MVProjectPacker/
/// ProjectInplaceUpgrader/SharedNwjsRuntimeManager),不含业务逻辑;
/// 所有文件访问走 StorageProvider(T17:移动端预留,无桌面专属假设);
/// 耗时内核调用一律 Task.Run,IProgress 回写日志与卡片状态。
/// </summary>
public partial class MainWindow : Window
{
    private readonly EditorSettings _settings = EditorSettings.Load();
    private readonly EditorLog _log = new();
    private readonly ObservableCollection<ProjectCardItem> _projects = new();
    private readonly ObservableCollection<ReleaseOption> _releases = new();
    private bool _busy;

    private ItemsControl _projectList = null!;
    private TextBox _logBox = null!;
    private ComboBox _platformCombo = null!;
    private ComboBox _channelCombo = null!;
    private ComboBox _versionCombo = null!;
    private CheckBox _sha256Check = null!;
    private Border _compatCard = null!;
    private ProgressBar _taskProgress = null!;
    private TextBlock _statusText = null!;
    private TextBlock _projectCountText = null!;
    private TextBox _mirrorBox = null!;
    private ComboBox _archBox = null!;
    private TextBox _backupRootBox = null!;

    /// <summary>默认构造函数(XAML 加载所需)。</summary>
    public MainWindow()
    {
        InitializeComponent();

        _projectList = this.FindControl<ItemsControl>("ProjectList")!;
        _logBox = this.FindControl<TextBox>("LogBox")!;
        _platformCombo = this.FindControl<ComboBox>("PlatformCombo")!;
        _channelCombo = this.FindControl<ComboBox>("ChannelCombo")!;
        _versionCombo = this.FindControl<ComboBox>("VersionCombo")!;
        _sha256Check = this.FindControl<CheckBox>("Sha256Check")!;
        _compatCard = this.FindControl<Border>("CompatCard")!;
        _taskProgress = this.FindControl<ProgressBar>("TaskProgress")!;
        _statusText = this.FindControl<TextBlock>("StatusText")!;
        _projectCountText = this.FindControl<TextBlock>("ProjectCountText")!;
        _mirrorBox = this.FindControl<TextBox>("MirrorBox")!;
        _archBox = this.FindControl<ComboBox>("ArchBox")!;
        _backupRootBox = this.FindControl<TextBox>("BackupRootBox")!;

        _projectList.ItemsSource = _projects;
        _versionCombo.ItemsSource = _releases;

        // 平台默认跟随当前操作系统(T1):赋值触发 SelectionChanged → 预热索引,不再另显式调用
        _platformCombo.SelectedIndex = OperatingSystem.IsWindows() ? 0 : OperatingSystem.IsMacOS() ? 1 : 2;

        _log.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditorLog.Text))
            {
                _logBox.Text = _log.Text;
                _logBox.CaretIndex = _logBox.Text?.Length ?? 0;
            }
        };

        _versionCombo.SelectionChanged += (_, _) => UpdateCompatHint();

        if (this.FindControl<Button>("SettingsButton")?.Flyout is FlyoutBase flyout)
        {
            flyout.Opened += (_, _) => SyncSettingsFields();
        }

        this.FindControl<TextBlock>("LogPathText")!.Text = "日志: " + _log.FilePath;
        _log.Line($"MVSharp 编辑器启动;设置: {EditorSettings.DataDirectory}/editor-settings.json");
        _log.Line("提示:所有操作只作用于左栏勾选的项目卡片;升级/打包失败的内核自动回滚,事后回滚走「回滚上次操作」。");
        // 索引预热:上方 SelectedIndex 赋值触发 OnPlatformChanged → RefreshReleasesAsync,此处不再重复拉取

        // 命令行直传项目目录:MVSharp.Editor <目录1> <目录2>…(与界面「打开项目」同一识别口径)
        foreach (var path in Program.StartupPaths)
        {
            AddProject(path);
        }
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    // ─────────────────────────── 打开 / 刷新 ───────────────────────────

    private async void OnOpenProjectClick(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "选择 RPG Maker MV 项目目录(源工程或打包目录,可多选)",
            AllowMultiple = true,
        });

        if (folders.Count == 0)
        {
            return;
        }

        foreach (var folder in folders)
        {
            AddProject(folder.TryGetLocalPath());
        }
    }

    private async void OnRefreshClick(object? sender, RoutedEventArgs e)
    {
        foreach (var card in _projects)
        {
            card.ReDetect();
        }

        // macOS 版本反查需要索引,刷新时顺带重做(T12)
        if (_platformCombo.SelectedIndex == 1)
        {
            foreach (var card in _projects)
            {
                card.ResolveMacVersion(_releases.Select(o => o.Release).ToList());
            }
        }

        UpdateCount();
        UpdateCompatHint();
        await RefreshReleasesAsync();
    }

    /// <summary>识别目录并入卡;识别失败也建卡,日志按 §8"错误即指引"列出结构要求。</summary>
    private void AddProject(string? localPath)
    {
        if (string.IsNullOrEmpty(localPath))
        {
            _log.Line("无法取得所选目录的本地路径(移动端远端存储需先落盘,StorageProvider 预留口径)。");
            return;
        }

        var full = Path.GetFullPath(localPath);
        if (_projects.Any(p => string.Equals(p.RootPath, full, StringComparison.Ordinal)))
        {
            _log.Line($"已在项目列表中,跳过:{full}");
            return;
        }

        var card = ProjectCardItem.For(full);
        card.PropertyChanged += (_, ev) =>
        {
            if (ev.PropertyName == nameof(ProjectCardItem.IsSelected))
            {
                UpdateCompatHint();
            }
        };
        _projects.Add(card);
        UpdateCount();

        if (card.Project is null)
        {
            _log.Line($"未能识别为 MV 项目:{full}");
            _log.Line("  要求(大小写敏感):源工程根含 Game.rpgproject(首行前缀 RPGMV);" +
                      "打包目录需根 package.json(main=www/index.html)+ www/data/System.json + 随包运行时标志文件;仅 www/ 为纯数据导出(T11)。");
            return;
        }

        _log.Line($"已识别:{card.Name} [{card.KindBadge}] {card.PlatformText} {card.VersionText}");
        if (card.Project.Kind == MVProjectKind.DataOnlyExport)
        {
            _log.Line($"  Mobile/Browser 数据导出仅含 www/ 数据、无运行时,不在打包/升级范围(T11):{full}");
        }
    }

    // ─────────────────────────── 版本索引 ───────────────────────────

    /// <summary>按当前平台/架构/镜像设置重建目标版本下拉;默认选中 stable(T6),lts 仅展示不可选(T10)。</summary>
    private async Task RefreshReleasesAsync()
    {
        var platform = SelectedPlatform();
        var arch = EmptyToNull(_settings.Arch);
        try
        {
            var list = await Task.Run(() => NewIndex().GetReleasesAsync(platform, null, arch));
            var previous = (_versionCombo.SelectedItem as ReleaseOption)?.Release.Version.ToString();

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _releases.Clear();
                foreach (var r in list)
                {
                    var marks = new List<string>();
                    if (r.IsStable) { marks.Add("stable★默认"); }
                    if (r.IsLatest) { marks.Add("latest"); }
                    if (r.IsLts) { marks.Add("lts·仅展示"); }
                    _releases.Add(new ReleaseOption
                    {
                        Release = r,
                        Label = $"{r.VersionTag}  {r.Date ?? "",-10}  chromium {r.ChromiumVersion ?? "?"}  {string.Join(",", marks)}",
                    });
                }

                // 优先保持原选中版本,其次 stable,再次列表首条(从新到旧)
                var pick = _releases.FirstOrDefault(o => o.Release.Version.ToString() == previous)
                    ?? _releases.FirstOrDefault(o => o.Release.IsStable)
                    ?? _releases.FirstOrDefault();
                _versionCombo.SelectedItem = pick;
                _projectCountText.Text = $"{_projects.Count} 个项目";
                UpdateCompatHint();
            });

            _log.Line($"索引就绪:{platform}/{arch ?? "跟随系统"} 共 {list.Count} 个版本(lts 仅作展示)。");

            // 平台恰为 osx 时顺带反查 macOS 卡片版本(T12)
            if (platform == NwjsPlatform.MacOS)
            {
                var snapshot = list;
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    foreach (var card in _projects)
                    {
                        card.ResolveMacVersion(snapshot);
                    }
                });
            }
        }
        catch (NwjsIndexUnavailableException ex)
        {
            _log.Line("索引不可用(T2,待人工):" + ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Line($"索引刷新失败:{ex.Message}");
        }
    }

    private void OnPlatformChanged(object? sender, SelectionChangedEventArgs e) => _ = RefreshReleasesAsync();

    private void OnChannelChanged(object? sender, SelectionChangedEventArgs e) => ApplyChannelSelection();

    /// <summary>渠道切换:把版本下拉定位到对应指针条目(stable/latest 默认目标,T6/T10)。初始化期 XAML 预选会先触发,控件未就绪时直接跳过。</summary>
    private void ApplyChannelSelection()
    {
        if (_versionCombo is null)
        {
            return;
        }
        var wantLatest = _channelCombo.SelectedIndex == 1;
        var pick = _releases.FirstOrDefault(o => wantLatest ? o.Release.IsLatest : o.Release.IsStable);
        if (pick is not null)
        {
            _versionCombo.SelectedItem = pick;
        }
    }

    /// <summary>取当前选中的目标发行版;拒绝 lts(T10 仅展示);未选择/无索引返回 null(内核取 stable)。</summary>
    private NwjsRelease? TargetReleaseOrNull(out bool blocked)
    {
        blocked = false;
        var option = _versionCombo.SelectedItem as ReleaseOption;
        if (option is null)
        {
            return null; // 交给内核缺省 stable(T6),行为与 CLI 一致
        }

        if (option.Release.IsLts)
        {
            _log.Line("拒绝执行:lts(0.14.x 历史线)仅作展示,不能作为打包/升级/安装目标(T10)。");
            blocked = true;
            return null;
        }

        return option.Release;
    }

    // ─────────────────────────── 路径 P:打包 ───────────────────────────

    private async void OnPackClick(object? sender, RoutedEventArgs e)
    {
        var cards = _projects.Where(p => p.IsSelected && p.Project?.Kind == MVProjectKind.Source).ToList();
        if (cards.Count == 0)
        {
            _log.Line("打包(路径 P)请在左栏勾选**源工程**卡片(根含 Game.rpgproject)。");
            return;
        }

        var parent = await PickFolderAsync("选择打包输出的父目录(每个项目生成 <项目名>-<平台> 子目录)");
        if (parent is null)
        {
            return;
        }

        var platform = SelectedPlatform();
        var release = TargetReleaseOrNull(out var blocked);
        if (blocked)
        {
            return;
        }

        var verify = _sha256Check.IsChecked == true;
        await RunOpAsync($"打包 ×{cards.Count}", async progress =>
        {
            var packer = new MVProjectPacker(NewIndex());
            var done = new List<string>();
            for (var i = 0; i < cards.Count; i++)
            {
                var card = cards[i];
                Ui(() => card.SetStatus($"打包中 {i + 1}/{cards.Count}…"));
                var outDir = Path.Combine(parent, $"{card.Name}-{ProjectCardItem.NwjsPlatformToken(platform)}");
                try
                {
                    var result = await packer.PackAsync(card.Project!, platform, outDir, release,
                        new MVPackOptions { Name = card.Name, VerifySha256 = verify }, progress);
                    done.Add(result.OutputDirectory);
                    Ui(() => card.SetStatus($"已打包 → {Path.GetFileName(result.OutputDirectory)}"));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Ui(() => card.Fail("打包失败(半成品已由内核清理)"));
                    progress.Report($"{card.Name}: {ex.Message}");
                }
            }

            Ui(() =>
            {
                foreach (var dir in done)
                {
                    AddProjectIfAbsent(dir);
                }
            });
        });
    }

    private void AddProjectIfAbsent(string dir)
    {
        if (!_projects.Any(p => string.Equals(p.RootPath, dir, StringComparison.Ordinal)))
        {
            AddProject(dir);
        }
    }

    // ─────────────────────────── 路径 A:项目内升级(多选批量) ───────────────────────────

    private async void OnUpgradeClick(object? sender, RoutedEventArgs e)
    {
        var cards = _projects.Where(p => p.IsSelected && p.Project?.Kind == MVProjectKind.Packaged && p.Project.Platform is not null).ToList();
        if (cards.Count == 0)
        {
            _log.Line("升级(路径 A)请在左栏勾选**打包目录**卡片;源工程请先「打包」,纯数据导出不在范围(T11)。");
            return;
        }

        var release = TargetReleaseOrNull(out var blocked);
        if (blocked)
        {
            return;
        }

        var verify = _sha256Check.IsChecked == true;
        var backupOverride = EmptyToNull(_settings.BackupRoot);
        await RunOpAsync($"项目内升级 ×{cards.Count}", async progress =>
        {
            var upgrader = new ProjectInplaceUpgrader(NewIndex());
            for (var i = 0; i < cards.Count; i++)
            {
                var card = cards[i];
                Ui(() => card.SetStatus($"升级中 {i + 1}/{cards.Count}…"));

                // 备份目录覆盖设置在高级页;默认由内核放在项目根 mvsharp-backup-<时间戳>
                var options = new MVPUpgradeOptions
                {
                    VerifySha256 = verify,
                    BackupDirectory = backupOverride is null
                        ? null
                        : Path.Combine(backupOverride, $"{card.Name}-mvsharp-backup-{DateTime.Now:yyyyMMdd-HHmmss}"),
                };

                try
                {
                    var result = await upgrader.UpgradeAsync(card.Project!, release, options, progress);
                    card.LastBackupPath = result.BackupPath;
                    Ui(() =>
                    {
                        card.SetStatus($"已升级 {result.FromVersion?.ToString() ?? "?"} → {result.ToVersion}");
                        card.ReDetect();
                    });
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Ui(() => card.Fail("升级失败(内核已自动回滚)"));
                    progress.Report($"{card.Name}: {ex.Message}");
                }
            }

            Ui(UpdateCompatHint);
        });
    }

    // ─────────────────────────── 路径 B:共享运行时 ───────────────────────────

    private async void OnRuntimeInstallClick(object? sender, RoutedEventArgs e)
    {
        var platform = SelectedPlatform();
        var release = TargetReleaseOrNull(out var blocked);
        if (blocked)
        {
            return;
        }

        var verify = _sha256Check.IsChecked == true;
        var sourceCards = _projects.Where(p => p.IsSelected && p.Project?.Kind == MVProjectKind.Source).ToList();
        await RunOpAsync("安装共享运行时", async progress =>
        {
            var manager = new SharedNwjsRuntimeManager(NewIndex());
            var dir = await manager.InstallAsync(platform, release,
                new MVSharedRuntimeOptions { VerifySha256 = verify }, progress);

            var infos = SharedNwjsRuntimeManager.ListInstalled().Where(i => i.Platform == platform).ToList();
            progress.Report($"共享根 {ProjectCardItem.NwjsPlatformToken(platform)} 已装版本(新→旧):");
            foreach (var i in infos)
            {
                progress.Report($"  {i.Version,-10} {i.SizeBytes / 1024 / 1024,5} MB  {(i.ExecutablePath is null ? "可执行缺失!" : "ok")}  {i.Directory}");
            }

            // 已确认口径:只生成启动命令文本供人工复制,绝不写 MV 编辑器 F5 配置
            foreach (var card in sourceCards)
            {
                try
                {
                    progress.Report($"启动命令[{card.Name}]:{SharedNwjsRuntimeManager.LaunchCommand(dir, platform, card.RootPath)}");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    progress.Report($"启动命令[{card.Name}]:{ex.Message}");
                }
            }

            progress.Report("说明:命令仅供复制到终端/脚本;本工具不修改编辑器任何配置。");
        });
    }

    // ─────────────────────────── 事后回滚 ───────────────────────────

    private async void OnRollbackClick(object? sender, RoutedEventArgs e)
    {
        var plan = new List<(ProjectCardItem Card, string Backup)>();
        foreach (var card in _projects.Where(p => p.IsSelected && p.Project?.Kind == MVProjectKind.Packaged))
        {
            var backup = ResolveBackupDir(card);
            if (backup is null)
            {
                _log.Line($"{card.Name}: 未找到备份目录(项目内 mvsharp-backup-* 或本会话升级记录),跳过。");
                continue;
            }

            plan.Add((card, backup));
        }

        if (plan.Count == 0)
        {
            _log.Line("回滚需要勾选**打包目录**卡片,且该项目存在升级备份。");
            return;
        }

        var detail = new StringBuilder();
        foreach (var (card, backup) in plan)
        {
            var entries = Directory.EnumerateFileSystemEntries(backup).Select(Path.GetFileName).Take(12).ToList();
            detail.AppendLine($"项目:{card.RootPath}");
            detail.AppendLine($"备份:{backup}");
            detail.AppendLine($"  归位条目:{string.Join(", ", entries)}{(entries.Count >= 12 ? " …" : "")}");
            detail.AppendLine();
        }

        detail.AppendLine("注意:备份内容将被**移动**回项目并覆盖同名当前运行时文件;");
        detail.AppendLine("升级期间新增、备份中不存在的文件按保守原则保留(T5);游戏数据与根 package.json 不动。");

        var dialog = new ConfirmDialog("回滚上次操作", $"将对 {plan.Count} 个项目执行备份归位,请核对下方摘要后确认。", detail.ToString());
        if (!await dialog.ShowDialog<bool>(this))
        {
            _log.Line("回滚已取消,未做任何修改。");
            return;
        }

        await RunOpAsync($"回滚 ×{plan.Count}", (progress) =>
        {
            foreach (var (card, backup) in plan)
            {
                Ui(() => card.SetStatus("回滚中…"));
                try
                {
                    var restored = ProjectInplaceUpgrader.RestoreFromBackup(card.Project!, backup, progress);
                    card.LastBackupPath = null;
                    Ui(() =>
                    {
                        card.SetStatus($"已回滚 {restored.Count} 项");
                        card.ReDetect();
                    });
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Ui(() => card.Fail("回滚失败"));
                    progress.Report($"{card.Name}: {ex.Message}");
                }
            }

            return Task.CompletedTask;
        });
    }

    /// <summary>备份定位:本会话升级记录优先,其次项目根最新的 mvsharp-backup-*(CLI 升级也能回滚)。</summary>
    private static string? ResolveBackupDir(ProjectCardItem card)
    {
        if (card.LastBackupPath is { } last && Directory.Exists(last))
        {
            return last;
        }

        try
        {
            return Directory.EnumerateDirectories(card.RootPath, "mvsharp-backup-*")
                .OrderByDescending(d => Path.GetFileName(d), StringComparer.Ordinal)
                .FirstOrDefault();
        }
        catch (IOException)
        {
            return null;
        }
    }

    // ─────────────────────────── 兼容注入提示卡 ───────────────────────────

    /// <summary>§3.5:T13 规则表就绪前只提示不注入;选中卡片跨越 0.73 大版本线时展示黄卡。</summary>
    private void UpdateCompatHint()
    {
        var target = (_versionCombo.SelectedItem as ReleaseOption)?.Release;
        var line = new SemanticVersion(0, 73, 0);
        var visible = target is not null && _projects.Any(p => p.IsSelected
            && p.Project?.Kind == MVProjectKind.Packaged
            && p.Project.CurrentNwjsVersion is { } v
            && v.CompareTo(line) < 0
            && target.Version.CompareTo(line) >= 0);
        _compatCard.IsVisible = visible;
    }

    // ─────────────────────────── 设置 / 日志 / 工具 ───────────────────────────

    private void SyncSettingsFields()
    {
        _mirrorBox.Text = _settings.MirrorBase;
        _backupRootBox.Text = _settings.BackupRoot;
        _archBox.SelectedIndex = _settings.Arch switch { "arm64" => 2, "ia32" => 3, "x64" => 1, _ => 0 };
    }

    private async void OnPickBackupRootClick(object? sender, RoutedEventArgs e)
    {
        var dir = await PickFolderAsync("选择备份目录根");
        if (dir is not null)
        {
            _backupRootBox.Text = dir;
        }
    }

    private async void OnSaveSettingsClick(object? sender, RoutedEventArgs e)
    {
        _settings.MirrorBase = _mirrorBox.Text?.Trim() ?? "";
        _settings.Arch = _archBox.SelectedIndex switch { 1 => "x64", 2 => "arm64", 3 => "ia32", _ => "" };
        _settings.BackupRoot = _backupRootBox.Text?.Trim() ?? "";
        try
        {
            _settings.Save();
            _log.Line("高级设置已保存(镜像/架构即刻生效,备份目录用于后续升级)。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Line($"设置保存失败(本次会话内仍生效):{ex.Message}");
        }

        this.FindControl<Button>("SettingsButton")?.Flyout?.Hide();
        await RefreshReleasesAsync();
    }

    private async void OnCopyLogClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(_log.AllText);
            _log.Line("已复制完整会话日志(文件版见右下角路径)。");
        }
    }

    /// <summary>统一执行外壳:忙碌互斥、进度直通日志、异常记日志并复位状态栏。</summary>
    private async Task RunOpAsync(string name, Func<IProgress<string>, Task> body)
    {
        if (_busy)
        {
            _log.Line("已有任务在执行,请稍候。");
            return;
        }

        _busy = true;
        _taskProgress.IsVisible = true;
        _statusText.Text = name + "…";
        var progress = new Progress<string>(_log.Line); // UI 线程构造:回调自动回投 UI 上下文
        try
        {
            await Task.Run(() => body(progress));
            _statusText.Text = name + " 完成";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Line($"错误:{ex.Message}");
            _statusText.Text = name + " 失败";
        }
        finally
        {
            _busy = false;
            _taskProgress.IsVisible = false;
        }
    }

    private async Task<string?> PickFolderAsync(string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    private NwjsPlatform SelectedPlatform() => (_platformCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() switch
    {
        "win" => NwjsPlatform.Windows,
        "osx" => NwjsPlatform.MacOS,
        "linux" => NwjsPlatform.Linux,
        _ => OperatingSystem.IsWindows() ? NwjsPlatform.Windows : OperatingSystem.IsMacOS() ? NwjsPlatform.MacOS : NwjsPlatform.Linux,
    };

    /// <summary>每次操作现建索引源:镜像基址可被高级设置即时替换(T19);索引缓存走用户目录默认路径。</summary>
    private NwjsIndexReleaseSource NewIndex() => new(mirrorBase: EmptyToNull(_settings.MirrorBase));

    private static string? EmptyToNull(string s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static void Ui(Action action) => Dispatcher.UIThread.Post(action);

    private void UpdateCount()
    {
        _projectCountText.Text = $"{_projects.Count} 个项目";
        if (this.FindControl<TextBlock>("EmptyProjectsHint") is { } hint)
        {
            hint.IsVisible = _projects.Count == 0;
        }
    }
}
