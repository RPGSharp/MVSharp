namespace MVSharp.Core.Nwjs;

/// <summary>
/// nw.js 发行版信息来源:负责查询可用版本列表并解析出对应平台的下载地址。
/// 数据源为 nwjs 官方发布(nwjs.io / GitHub nwjs/nw.js releases 与官网 version 索引)。
/// </summary>
public interface INwjsReleaseSource
{
    /// <summary>
    /// 异步获取指定平台、指定渠道下可用的发行版列表,按版本从新到旧排序。
    /// </summary>
    /// <param name="platform">目标平台。</param>
    /// <param name="channel">发布渠道;传 null 时返回两个渠道的合并结果。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<IReadOnlyList<NwjsRelease>> GetReleasesAsync(
        NwjsPlatform platform,
        NwjsChannel? channel = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 基于 nwjs 官方版本索引文件的默认实现(骨架,尚未实现)。
/// </summary>
public sealed class NwjsIndexReleaseSource : INwjsReleaseSource
{
    /// <inheritdoc />
    public Task<IReadOnlyList<NwjsRelease>> GetReleasesAsync(
        NwjsPlatform platform,
        NwjsChannel? channel = null,
        CancellationToken cancellationToken = default)
    {
        // TODO: 实现版本索引拉取:
        //   1. 请求 https://nwjs.io/versions.json(LTS/Latest 版本)及按版本的包索引 JSON;
        //   2. 拼接对应平台(win/osx/linux)与架构(x64 等)的 zip 下载地址;
        //   3. 缓存索引结果,失败时给出可诊断的错误信息。
        // 待确认事项(见 todos/):支持的架构范围、镜像源、离线模式行为。
        throw new NotImplementedException("nw.js 版本索引拉取尚未实现,见 todos/design/nwjs-upgrade-design.md");
    }
}
