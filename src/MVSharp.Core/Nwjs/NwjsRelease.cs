namespace MVSharp.Core.Nwjs;

/// <summary>
/// 目标平台。nw.js 官方为 Windows / macOS / Linux 提供预编译包,
/// 移动端(基于 Avalonia 的后续规划)方案尚未定型,见 todos/。
/// </summary>
public enum NwjsPlatform
{
    /// <summary>Windows。</summary>
    Windows,

    /// <summary>macOS。</summary>
    MacOS,

    /// <summary>Linux。</summary>
    Linux,
}

/// <summary>
/// 一个可下载的 nw.js 官方发行版条目。
/// </summary>
public sealed record NwjsRelease
{
    /// <summary>发行版本号,例如 0.91。可能带有 LTS / Latest 渠道标记。</summary>
    public required Bases.SemanticVersion Version { get; init; }

    /// <summary>所属发布渠道:Stable(LTS)或 Latest(Newest)。</summary>
    public required NwjsChannel Channel { get; init; }

    /// <summary>对应平台的 zip 包下载地址(nwjs 官方 CDN)。</summary>
    public required string DownloadUrl { get; init; }

    /// <summary>zip 包 SHA256 校验值,来源与强制程度待定,见 todos/design/nwjs-upgrade-design.md。</summary>
    public string? Sha256 { get; init; }
}

/// <summary>
/// nw.js 发布渠道。实测官方 versions.json 含三条线:
/// stable(当前稳定)、latest(最新发版)、lts(历史 0.14.x 线,语义待人工确认,见 todos/TODO.md T10)。
/// </summary>
public enum NwjsChannel
{
    /// <summary>Stable 稳定渠道,兼容性优先。RPG Maker MV 默认运行时为低版本 nw.js,升级首选线待定稿。</summary>
    Stable,

    /// <summary>Latest 最新渠道,Chromium / Node 版本较新。</summary>
    Latest,
}
