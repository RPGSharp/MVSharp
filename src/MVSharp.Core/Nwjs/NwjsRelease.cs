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
/// 一个可下载的 nw.js 官方发行版条目(针对某一平台+架构组合)。
/// 数据来源与 URL 拼接规则已实测确认(设计稿 §2,T16):
///   - 索引:https://nwjs.io/versions.json(385 版,files 列出平台-架构组合);
///   - 正文包命名:nwjs-v&lt;ver&gt;-&lt;pf&gt;-&lt;arch&gt;,Linux 为 .tar.gz,Windows/macOS 为 .zip(dl.nwjs.io 实测);
///   - 校验值:同版本目录 SHASUMS256.txt(T3:校验为可选开关,值可缺省)。
/// </summary>
public sealed record NwjsRelease
{
    /// <summary>发行版本号(索引中形如 "v0.123.0",此处为解析后的三段版本)。</summary>
    public required Bases.SemanticVersion Version { get; init; }

    /// <summary>索引中的原始版本标记(带 "v" 前缀,用于 URL 拼接),如 "v0.123.0"。</summary>
    public required string VersionTag { get; init; }

    /// <summary>目标平台。</summary>
    public required NwjsPlatform Platform { get; init; }

    /// <summary>指令集架构标记(索引 files 字段形态):x64 / arm64 / ia32(仅 Windows)。</summary>
    public required string Arch { get; init; }

    /// <summary>zip/tar.gz 正文包官方下载地址(dl.nwjs.io)。</summary>
    public required string DownloadUrl { get; init; }

    /// <summary>
    /// 国内镜像(npmmirror)下载地址。注意:实测 npmmirror nwjs 目录仅同步至 v0.96.0,
    /// 更新版本镜像缺失,回退链仍为 官方→镜像→报错待人工(T16,覆盖范围待人工确认)。
    /// </summary>
    public required string MirrorDownloadUrl { get; init; }

    /// <summary>正文包 SHA256(懒获取:索引不含,需另拉 SHASUMS256.txt;缺省 null)。</summary>
    public string? Sha256 { get; init; }

    /// <summary>发布日期(索引 date 字段原文,如 "2026-12-20"),用于展示。</summary>
    public string? Date { get; init; }

    /// <summary>随该版本捆绑的 Chromium 版本(components.chromium),macOS 版本反查依据(T12)。</summary>
    public string? ChromiumVersion { get; init; }

    /// <summary>随该版本捆绑的 Node.js 版本(components.node),仅展示。</summary>
    public string? NodeVersion { get; init; }

    /// <summary>是否为索引 stable 指针所指版本(默认升级目标,T6/T10)。</summary>
    public bool IsStable { get; init; }

    /// <summary>是否为索引 latest 指针所指版本。</summary>
    public bool IsLatest { get; init; }

    /// <summary>是否为索引 lts 字段所指的历史 0.14.x 线版本(仅展示不作默认,T10)。</summary>
    public bool IsLts { get; init; }
}

/// <summary>
/// nw.js 发布渠道过滤条件。实测官方 versions.json 含三条线:
/// stable(当前稳定)、latest(最新发版)、lts(历史 0.14.x 线,仅展示,T10 已确认)。
/// </summary>
public enum NwjsChannel
{
    /// <summary>Stable 稳定渠道:返回 stable 指针所指版本(默认目标)。</summary>
    Stable,

    /// <summary>Latest 最新渠道:返回 latest 指针所指版本。</summary>
    Latest,
}
