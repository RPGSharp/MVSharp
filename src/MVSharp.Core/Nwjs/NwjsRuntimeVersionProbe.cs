using System.Diagnostics;
using System.Text.RegularExpressions;
using MVSharp.Bases;

namespace MVSharp.Core.Nwjs;

/// <summary>
/// 随包 nw.js 运行时的当前版本探测(T12 正式手段,实测依据见设计稿 §0):
///   - Windows:优先 PE 版本资源(FileVersionInfo,仅 Windows 主机可靠);回退扫描 nw.dll 中
///     由 NUL 分隔、上下文紧邻 "%ver"/"nw" 标记的版本串(实测 0.29 包:nw.dll 含 "%ver.0.29.0.%nwver");
///   - Linux:扫描 lib/libnw.so 中同类版本串(实测含 "0.29.0\x00nw.Screen...";0.96 起为 "0.96.0\x00%webkit_ver",T12 已确认接受;
///     0.122 起独立串窗口无标记,改由内嵌片段 process.versions['nw'] = '&lt;ver&gt;'; 命中,T12 人工确认 2026-12-22);
///   - macOS:bundle 内只有 Chromium 版本(Versions/&lt;chromium&gt; 目录名与 Info.plist),
///     需经官方索引 components.chromium 反查 nw.js 版本,由 <see cref="ResolveMacOSVersionAsync"/> 完成。
/// 启发式未命中时返回 null(报"未知版本"),不做无依据猜测。
/// </summary>
public static class NwjsRuntimeVersionProbe
{
    /// <summary>版本串模式:0.&lt;minor&gt;.&lt;patch&gt;,两侧以 NUL 分隔(独立 C 字符串)。</summary>
    private static readonly Regex VersionToken = new(@"\x00(0\.\d{1,3}\.\d{1,2})\x00", RegexOptions.Compiled);

    /// <summary>读取块大小 1 MiB,块间保留 64 字节重叠避免模式跨块漏检。</summary>
    private const int ChunkSize = 1 << 20;
    private const int Overlap = 64;

    /// <summary>探测 Windows 打包目录(nw.dll)的随包版本。</summary>
    public static SemanticVersion? ProbeWindows(string root)
    {
        var dll = Path.Combine(root, "nw.dll");
        if (!File.Exists(dll))
        {
            return null;
        }

        // Windows 主机上 PE 版本资源是首选正式手段;其他主机上 .NET 读不出 PE 版本,继续走二进制扫描。
        try
        {
            var info = FileVersionInfo.GetVersionInfo(dll);
            if (SemanticVersion.TryParse(info.FileVersion, out var fromResource) && fromResource is not null)
            {
                return fromResource;
            }
        }
        catch
        {
            // 文件损坏等情况交给扫描兜底
        }

        return ProbeBinary(dll);
    }

    /// <summary>探测 Linux 打包目录(lib/libnw.so)的随包版本。</summary>
    public static SemanticVersion? ProbeLinux(string root)
    {
        var so = Path.Combine(root, "lib", "libnw.so");
        return File.Exists(so) ? ProbeBinary(so) : null;
    }

    /// <summary>
    /// 解析 macOS 打包目录的随包版本:读取 Versions/&lt;chromium&gt; 目录名,
    /// 在发行索引的 components.chromium 中反查对应 nw.js 版本。
    /// </summary>
    /// <param name="appBundlePath">Game.app 路径(<see cref="MVProject.MacAppBundlePath"/>)。</param>
    /// <param name="releases">已按目标平台获取的发行版列表(含 ChromiumVersion)。</param>
    public static SemanticVersion? ResolveMacOSVersion(string appBundlePath, IReadOnlyList<NwjsRelease> releases)
    {
        var chromium = FindMacChromiumVersion(appBundlePath);
        if (chromium is null)
        {
            return null;
        }

        // 精确匹配完整 Chromium 版本;仅主版本相同不足以唯一定位,不猜测。
        return releases.FirstOrDefault(r => string.Equals(r.ChromiumVersion, chromium, StringComparison.Ordinal))?.Version;
    }

    /// <summary>读取 macOS bundle 的 Versions/ 下 Chromium 版本目录名(升级时用于重命名,T14)。</summary>
    public static string? FindMacChromiumVersion(string appBundlePath)
    {
        var versionsDir = Path.Combine(appBundlePath, "Contents", "Versions");
        if (!Directory.Exists(versionsDir))
        {
            return null;
        }

        foreach (var entry in Directory.GetDirectories(versionsDir))
        {
            var name = Path.GetFileName(entry);
            if (Regex.IsMatch(name, @"^\d+\.\d+\.\d+\.\d+$"))
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>
    /// 在二进制文件中扫描"紧邻 nw 标记"的版本串。
    /// 判定条件:版本串后 12 字节内出现标记之一(实测 "0.29.0\x00nw." / "0.29.0\x00%nwver" /
    /// 0.96 起 "0.96.0\x00%webkit_ver",T12 人工确认接受 %webkit_ver 紧邻形态),
    /// 用以区分组件内部的其他 0.x.y 串(如 "0.0.0.0"、prompt 版本号)。
    /// 分块读取,块间保留 <see cref="Overlap"/> 字节防止模式跨块漏检。
    /// </summary>
    private static readonly string[] NwMarkers = ["nw", "%webkit_ver"];

    /// <summary>
    /// 内嵌 JS 版本片段模式(T12 人工确认 2026-12-22):nw.js 各版 libnw.so/nw.dll 均编译进
    /// <c>process.versions['nw'] = '&lt;ver&gt;';</c> 字面串(实测 0.29.0 与 0.122.0 皆含;
    /// 0.122 起独立版本串后 12 字节窗口不再出现 nw 标记,仅靠 NwMarkers 会漏检)。
    /// 模式自带 'nw' 上下文,无需窗口判定;总长 &lt; <see cref="Overlap"/> 的倍数,跨块由重叠区兜底。
    /// </summary>
    private static readonly Regex SnippetVersionToken =
        new(@"process\.versions\['nw'\] = '(0\.\d{1,3}\.\d{1,2})';", RegexOptions.Compiled);

    private static SemanticVersion? ProbeBinary(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        var buffer = new byte[ChunkSize + Overlap];
        var length = 0; // 缓冲区当前有效字节数

        while (true)
        {
            var read = stream.Read(buffer.AsSpan(length, ChunkSize));
            if (read <= 0)
            {
                break;
            }

            length += read;
            var atEof = read < ChunkSize;

            // ASCII 解码保证字节下标与字符下标一一对应,可直接用于窗口定位
            var text = System.Text.Encoding.ASCII.GetString(buffer, 0, length);

            // 内嵌 JS 片段自带最强上下文,优先判定
            var snippet = SnippetVersionToken.Match(text);
            if (snippet.Success && SemanticVersion.TryParse(snippet.Groups[1].Value, out var sv))
            {
                return sv;
            }

            foreach (Match m in VersionToken.Matches(text))
            {
                var tokenEnd = m.Index + m.Length;

                // 后文窗口不足且未到文件尾:该匹配留待下一块(含重叠区)重新判定
                if (tokenEnd + 12 > length && !atEof)
                {
                    continue;
                }

                var window = new ReadOnlySpan<byte>(buffer, 0, length).Slice(tokenEnd, Math.Min(12, length - tokenEnd));
                if (ContainsAnyMarker(window))
                {
                    return SemanticVersion.TryParse(m.Groups[1].Value, out var v) ? v : null;
                }
            }

            if (atEof)
            {
                break;
            }

            var keep = Math.Min(Overlap, length);
            Array.Copy(buffer, length - keep, buffer, 0, keep);
            length = keep;
        }

        return null;
    }

    /// <summary>窗口内是否出现任一 nw 版本标记(ref 局部变量不能进 lambda,故独立成方法)。</summary>
    private static bool ContainsAnyMarker(ReadOnlySpan<byte> window)
    {
        foreach (var marker in NwMarkers)
        {
            if (ContainsAscii(window, marker))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>在字节窗口内查找 ASCII 子串(不区分两侧是否为 NUL)。</summary>
    private static bool ContainsAscii(ReadOnlySpan<byte> window, string ascii)
    {
        return window.IndexOf(System.Text.Encoding.ASCII.GetBytes(ascii)) >= 0;
    }
}
