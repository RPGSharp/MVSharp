using MVSharp.Core;
using MVSharp.Core.Nwjs;

namespace MVSharp.Editor.Services;

/// <summary>
/// 左栏项目卡片视图模型(设计稿 §3.1:名称/路径/形态徽标/当前版本/平台/状态,可多选批量执行)。
/// 持有内核识别结果 <see cref="MVProject"/>;界面刷新走 <see cref="ReDetect"/>,状态文字供批量操作回写。
/// </summary>
public sealed class ProjectCardItem : UiItem
{
    private string _kindBadge = "";
    private string _versionText = "";
    private string _platformText = "";
    private string _statusText = "就绪";
    private bool _isSelected;
    private bool _isFailed;

    /// <summary>项目根目录绝对路径(卡片标题外的次行展示,亦是重新识别的锚点)。</summary>
    public string RootPath { get; }

    /// <summary>显示名(默认取目录名)。</summary>
    public string Name { get; }

    /// <summary>最近一次内核识别结果;目录被删除/移走时为 null。</summary>
    public MVProject? Project { get; private set; }

    /// <summary>本会话内该项目的最近一次升级备份目录(路径 A 产物,"回滚上次操作"首选目标)。</summary>
    public string? LastBackupPath { get; set; }

    /// <summary>批量操作勾选态(T17 已确认:多选批量升级为 v1 需求)。</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    /// <summary>形态徽标文字:源工程 / 打包目录 / 纯数据导出 / 未识别。</summary>
    public string KindBadge
    {
        get => _kindBadge;
        private set => Set(ref _kindBadge, value);
    }

    /// <summary>当前 nw.js 版本描述(macOS 需索引反查,初始为"待反查")。</summary>
    public string VersionText
    {
        get => _versionText;
        private set => Set(ref _versionText, value);
    }

    /// <summary>平台标记(win/osx/linux);源工程与纯数据导出为"待打包指定"。</summary>
    public string PlatformText
    {
        get => _platformText;
        private set => Set(ref _platformText, value);
    }

    /// <summary>状态行(就绪/进行中/成功摘要/失败原因;失败标红见 <see cref="IsFailed"/>)。</summary>
    public string StatusText
    {
        get => _statusText;
        set
        {
            Set(ref _statusText, value);
            Raise(nameof(IsFailed));
        }
    }

    /// <summary>状态是否为失败(界面按此着色)。</summary>
    public bool IsFailed => _isFailed;

    /// <summary>记录失败状态并标红;成功/进行中文字用 <see cref="StatusText"/> 直接赋值。</summary>
    public void Fail(string message)
    {
        _isFailed = true;
        StatusText = message;
    }

    /// <summary>清除失败标色并写入新状态。</summary>
    public void SetStatus(string message)
    {
        _isFailed = false;
        StatusText = message;
    }

    private ProjectCardItem(MVProject? project, string rootPath)
    {
        RootPath = rootPath;
        Name = Path.GetFileName(rootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrEmpty(Name))
        {
            Name = rootPath;
        }

        Project = project;
        ReDetect();
    }

    /// <summary>按当前磁盘状态重新识别并刷新徽标/版本/平台文字。目录消失时保留卡片并标记状态。</summary>
    public void ReDetect()
    {
        Project = MVProject.Detect(RootPath);
        if (Project is null)
        {
            KindBadge = "未识别";
            VersionText = "-";
            PlatformText = "-";
            Fail("目录不存在或已不再是 MV 项目");
            return;
        }

        KindBadge = Project.Kind switch
        {
            MVProjectKind.Source => "源工程",
            MVProjectKind.Packaged => "打包目录",
            MVProjectKind.DataOnlyExport => "纯数据导出",
            _ => "?",
        };
        PlatformText = Project.Platform is { } p ? NwjsPlatformToken(p) : "待打包指定";
        VersionText = Project.Kind switch
        {
            MVProjectKind.Packaged => Project.CurrentNwjsVersion is { } v
                ? $"nw.js {v}"
                : Project.Platform == NwjsPlatform.MacOS ? "nw.js 待索引反查" : "nw.js 未探测到",
            MVProjectKind.Source => Project.EditorVersion is { } e ? $"编辑器 {e}(无随包运行时)" : "无随包运行时",
            _ => "不适用(T11)",
        };

        if (!IsFailed)
        {
            SetStatus("就绪");
        }
    }

    /// <summary>macOS 打包项目的版本需经索引 chromium 反查(T12);索引就绪后由主窗口调用刷新。</summary>
    public void ResolveMacVersion(IReadOnlyList<NwjsRelease> osxReleases)
    {
        if (Project is { Kind: MVProjectKind.Packaged, Platform: NwjsPlatform.MacOS, CurrentNwjsVersion: null } && Project.MacAppBundlePath is { } bundle)
        {
            var version = NwjsRuntimeVersionProbe.ResolveMacOSVersion(bundle, osxReleases);
            if (version is not null)
            {
                Project = new MVProject
                {
                    RootPath = Project.RootPath,
                    Kind = Project.Kind,
                    Platform = Project.Platform,
                    MacAppBundlePath = Project.MacAppBundlePath,
                    CurrentNwjsVersion = version,
                };
                VersionText = $"nw.js {version}";
            }
            else
            {
                VersionText = "nw.js 反查失败(chromium 不在索引)";
            }
        }
    }

    /// <summary>平台在包名/目录中的标记(win/osx/linux),与内核索引口径一致。</summary>
    public static string NwjsPlatformToken(NwjsPlatform platform) => platform switch
    {
        NwjsPlatform.Windows => "win",
        NwjsPlatform.MacOS => "osx",
        NwjsPlatform.Linux => "linux",
        _ => "?",
    };

    /// <summary>识别并创建卡片(识别失败也建卡,展示"未识别"徽标并在日志给出指引)。</summary>
    public static ProjectCardItem For(string rootPath) => new(MVProject.Detect(rootPath), rootPath);
}

/// <summary>
/// 右栏"目标版本"下拉条目:发行版 + 中文展示文本(lts 标注仅展示,T10)。
/// </summary>
public sealed class ReleaseOption
{
    /// <summary>对应的内核发行版条目。</summary>
    public required NwjsRelease Release { get; init; }

    /// <summary>下拉展示文本。</summary>
    public required string Label { get; init; }

    /// <summary>是否可作为升级/打包目标(lts 历史线仅展示,T10 已确认)。</summary>
    public bool Selectable => !Release.IsLts;
}
