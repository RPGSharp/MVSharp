namespace MVSharp.Core.Nwjs;

/// <summary>
/// 共享运行时管理:面向"开发阶段"的 MV 编辑工程。
/// 将 nw.js 安装到用户目录下的公共位置,工程不随包运行时,启动/调试时引用共享运行时。
/// 安装位置、版本共存策略、与 RPG Maker MV 编辑器 F5 启动的集成方式待定,见 todos/design/nwjs-upgrade-design.md。
/// </summary>
public sealed class SharedNwjsRuntimeManager
{
    /// <summary>
    /// 获取本机已安装的共享 nw.js 运行时列表(按版本排序)。
    /// </summary>
    public Task<IReadOnlyList<SharedRuntimeInfo>> GetInstalledAsync(CancellationToken cancellationToken = default)
    {
        // TODO: 扫描共享运行时安装目录,解析各版本信息。
        throw new NotImplementedException("共享运行时管理尚未实现,见 todos/design/nwjs-upgrade-design.md");
    }

    /// <summary>
    /// 安装或更新一个指定版本的共享运行时。
    /// </summary>
    /// <param name="release">目标发行版本。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public Task InstallAsync(NwjsRelease release, CancellationToken cancellationToken = default)
    {
        // TODO: 下载 zip → 解压到共享目录 → 原子性发布(临时目录 + 重命名),失败清理。
        throw new NotImplementedException("共享运行时安装尚未实现,见 todos/design/nwjs-upgrade-design.md");
    }
}

/// <summary>
/// 本机已安装的共享运行时信息。
/// </summary>
/// <param name="Version">运行时版本。</param>
/// <param name="Channel">所属发布渠道。</param>
/// <param name="InstallPath">安装目录绝对路径。</param>
/// <param name="ExecutablePath">运行时可执行文件绝对路径(nw.exe / nw / nwjs.app)。</param>
public sealed record SharedRuntimeInfo(
    Bases.SemanticVersion Version,
    NwjsChannel Channel,
    string InstallPath,
    string ExecutablePath);
