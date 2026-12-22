namespace MVSharp.Core.Nwjs;

/// <summary>
/// 升级策略:对"打包状态"的游戏目录做项目内替换。
/// 流程:备份现有运行时 → 下载目标版本 zip → 解压 → 只替换运行时相关文件(不动游戏数据)→ 校验 → 失败回滚。
/// 运行时文件清单与保留清单是设计关键点,详见 todos/design/nwjs-upgrade-design.md。
/// </summary>
public sealed class ProjectInplaceUpgrader
{
    private readonly INwjsReleaseSource _releaseSource;

    /// <summary>构造升级器。</summary>
    /// <param name="releaseSource">版本信息来源。</param>
    public ProjectInplaceUpgrader(INwjsReleaseSource releaseSource)
    {
        _releaseSource = releaseSource;
    }

    /// <summary>
    /// 将已打包的 MV 游戏目录中的 nw.js 运行时升级到指定版本。
    /// </summary>
    /// <param name="project">已识别的 MV 项目(必须处于打包状态)。</param>
    /// <param name="target">目标发行版本;传 null 时由实现方选择推荐版本(策略待定,见 todos/)。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>升级结果摘要(原版本、新版本、备份路径)。</returns>
    public Task<UpgradeResult> UpgradeAsync(
        MVProject project,
        NwjsRelease? target = null,
        CancellationToken cancellationToken = default)
    {
        // TODO: 实现要点:
        //   1. 备份:将现有运行时文件移动到项目内备份目录(命名含时间戳);
        //   2. 下载:通过 INwjsReleaseSource 解析下载地址,校验哈希(若可得);
        //   3. 替换:按平台运行时清单覆盖文件;Windows 需处理 Game.exe 改名包装问题;
        //   4. 回滚:任一步失败时恢复备份;
        //   5. package.json 的 nwinit/window 配置兼容性检查(MV 默认配置在 nw.js 新版本下的行为差异)。
        throw new NotImplementedException("项目内替换升级尚未实现,见 todos/design/nwjs-upgrade-design.md");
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
