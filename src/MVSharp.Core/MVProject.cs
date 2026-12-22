using System.Text.Json;
using MVSharp.Core.Nwjs;

namespace MVSharp.Core;

/// <summary>
/// 表示磁盘上的一个 RPG Maker MV 项目,两种形态之一:
/// 源工程(可打包,路径 P)或已打包目录(可现场升级,路径 A)。
/// </summary>
public enum MVProjectKind
{
    /// <summary>源工程:含 <c>Game.rpgproject</c>,无随包运行时。适用路径 P(打包)与路径 B(共享运行时)。</summary>
    Source,

    /// <summary>已打包目录:含随包 nw.js 运行时。适用路径 A(项目内升级)。</summary>
    Packaged,

    /// <summary>Mobile/Browser 数据导出:仅 www/ 无运行时。识别但拒绝升级(T11)。</summary>
    DataOnlyExport,
}

/// <summary>
/// 表示磁盘上的一个 RPG Maker MV 项目目录。
/// 识别规则(2026-12-22 已确认,设计稿 §1/§8,实测基线见设计稿 §0):
///   - 源工程唯一依据:根目录 <c>Game.rpgproject</c>,内容为单行 "RPGMV &lt;编辑器版本&gt;"(前缀非 RPGMV 直接拒绝,不猜测);
///   - 已打包目录无 Game.rpgproject,按运行时布局特征识别,且 **大小写敏感**(Linux 文件系统区分大小写,规则统一按区分处理);
///   - 仅 www/ 无运行时 → Mobile/Browser 数据导出,识别但不在升级范围内。
/// </summary>
public sealed class MVProject
{
    /// <summary>项目根目录的绝对路径。</summary>
    public required string RootPath { get; init; }

    /// <summary>项目形态(源工程 / 已打包 / 纯数据导出)。</summary>
    public required MVProjectKind Kind { get; init; }

    /// <summary>目标平台(打包目录识别时确定;源工程与纯数据导出为 null,打包时指定)。</summary>
    public NwjsPlatform? Platform { get; init; }

    /// <summary>当前随包 nw.js 运行时版本;无法识别或需要网络索引反查(macOS)时为 null,见 <see cref="NwjsRuntimeVersionProbe"/>。</summary>
    public Bases.SemanticVersion? CurrentNwjsVersion { get; init; }

    /// <summary>源工程 Game.rpgproject 首行中的编辑器版本(如 "1.6.3");其他形态为 null。</summary>
    public string? EditorVersion { get; init; }

    /// <summary>macOS 打包目录内的 Game.app 路径;其他形态为 null。</summary>
    public string? MacAppBundlePath { get; init; }

    /// <summary>
    /// 检测指定目录属于哪种 MV 项目形态(严格结构检查,设计稿 §8)。
    /// </summary>
    /// <param name="directory">待检测目录的绝对路径。</param>
    /// <returns>识别成功时返回项目信息;不属于任何受支持形态时返回 null。调用方(Packer/Upgrader)在拒绝时应列出缺失/不匹配路径。</returns>
    public static MVProject? Detect(string directory)
    {
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            return null;
        }

        var root = Path.GetFullPath(directory);

        // 1. 路径 P 输入:源工程。Game.rpgproject 为唯一依据(已确认 T9/§1)。
        if (ExactFileExists(root, "Game.rpgproject"))
        {
            return DetectSource(root);
        }

        // 2. macOS 打包:任一 *.app 且 Contents/Resources/app.nw/data/System.json 存在(§1 表)。
        var macApp = FindMacAppBundle(root);
        if (macApp is not null)
        {
            return new MVProject
            {
                RootPath = root,
                Kind = MVProjectKind.Packaged,
                Platform = NwjsPlatform.MacOS,
                MacAppBundlePath = macApp,
                // 版本需经索引 components.chromium 反查,交由 NwjsRuntimeVersionProbe 异步解析(T12)。
                CurrentNwjsVersion = null,
            };
        }

        // 3. Windows / Linux 打包:根 package.json(main: "www/index.html") + www/data/System.json + 运行时标志文件。
        var hasWwwData = ExactFileExists(root, "www", "data", "System.json");
        var rootMainIsWww = RootPackageJsonMainIsWww(root);

        if (rootMainIsWww && hasWwwData)
        {
            if (ExactFileExists(root, "nw.dll"))
            {
                return new MVProject
                {
                    RootPath = root,
                    Kind = MVProjectKind.Packaged,
                    Platform = NwjsPlatform.Windows,
                    CurrentNwjsVersion = NwjsRuntimeVersionProbe.ProbeWindows(root),
                };
            }

            if (ExactFileExists(root, "lib", "libnw.so") || ExactFileExists(root, "nw"))
            {
                return new MVProject
                {
                    RootPath = root,
                    Kind = MVProjectKind.Packaged,
                    Platform = NwjsPlatform.Linux,
                    CurrentNwjsVersion = NwjsRuntimeVersionProbe.ProbeLinux(root),
                };
            }
        }

        // 4. Mobile/Browser 数据导出:仅 www/ 数据、无随包运行时(识别后拒绝升级,T11)。
        if (hasWwwData && ExactFileExists(root, "www", "package.json"))
        {
            return new MVProject
            {
                RootPath = root,
                Kind = MVProjectKind.DataOnlyExport,
            };
        }

        return null;
    }

    /// <summary>
    /// 校验目录是否为可执行路径 P(打包)的源工程;不合格时返回缺失/不匹配项说明(§8:错误即指引)。
    /// </summary>
    /// <param name="directory">源工程目录。</param>
    /// <param name="problems">校验失败时收集的问题清单(中文)。</param>
    /// <returns>是否为合格的源工程。</returns>
    public static bool ValidateSourceProject(string directory, ICollection<string> problems)
    {
        // 除 Game.rpgproject 外,再抽查 MV 标配文件(§8),尽早暴露"目录选错"类问题。
        var project = Detect(directory);
        if (project is null || project.Kind != MVProjectKind.Source)
        {
            problems.Add($"未找到源工程标志 {Path.Combine(directory!, "Game.rpgproject")}(内容需以 \"RPGMV\" 开头)");
            return false;
        }

        foreach (var required in new[] { new[] { "data", "System.json" }, new[] { "index.html" }, new[] { "js", "rpg_objects.js" } })
        {
            if (!ExactFileExists(project.RootPath, required))
            {
                problems.Add($"缺失 MV 标配文件:{Path.Combine(project.RootPath, Path.Combine(required))}");
            }
        }

        return problems.Count == 0;
    }

    /// <summary>解析 Game.rpgproject 并按 RPGMV 前缀判定源工程;MZ 等其他引擎前缀直接拒绝。</summary>
    private static MVProject? DetectSource(string root)
    {
        var firstLine = File.ReadLines(Path.Combine(root, "Game.rpgproject")).FirstOrDefault()?.Trim() ?? string.Empty;

        // MZ 的工程文件是 .mvp/.mzproject,不会走到这里;若 rpgproject 内容前缀不是 RPGMV,按"非 MV"拒绝,不猜测(已确认 T9)。
        if (!firstLine.StartsWith("RPGMV", StringComparison.Ordinal))
        {
            return null;
        }

        var editorVersion = firstLine.Length > "RPGMV".Length ? firstLine["RPGMV".Length..].Trim() : null;

        return new MVProject
        {
            RootPath = root,
            Kind = MVProjectKind.Source,
            EditorVersion = string.IsNullOrEmpty(editorVersion) ? null : editorVersion,
        };
    }

    /// <summary>查找根目录下的 macOS 打包 bundle(*.app 且含 app.nw/data/System.json)。</summary>
    private static string? FindMacAppBundle(string root)
    {
        foreach (var entry in Directory.GetFileSystemEntries(root))
        {
            var name = Path.GetFileName(entry);
            if (!name.EndsWith(".app", StringComparison.Ordinal) || !Directory.Exists(entry))
            {
                continue;
            }

            if (ExactFileExists(entry, "Contents", "Resources", "app.nw", "data", "System.json"))
            {
                return entry;
            }
        }

        return null;
    }

    /// <summary>读取根 package.json,判断 main 是否为 "www/index.html"(§0 打包布局特征,大小写敏感)。</summary>
    private static bool RootPackageJsonMainIsWww(string root)
    {
        if (!ExactFileExists(root, "package.json"))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "package.json")));
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("main", out var main)
                && main.ValueKind == JsonValueKind.String
                && main.GetString() == "www/index.html";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// 大小写敏感的相对路径存在性检查(逐段匹配目录项名称)。
    /// 统一规则:即使在 Windows/macOS 等默认不区分大小写的文件系统上,也按 Linux 的严格口径校验,
    /// 保证同一项目在任何主机上识别结论一致(§8 严格结构检查)。
    /// </summary>
    internal static bool ExactFileExists(string root, params string[] segments)
    {
        var current = root;
        for (var i = 0; i < segments.Length; i++)
        {
            if (!Directory.Exists(current))
            {
                return false;
            }

            var isLast = i == segments.Length - 1;
            var matched = false;
            foreach (var entry in Directory.GetFileSystemEntries(current))
            {
                if (string.Equals(Path.GetFileName(entry), segments[i], StringComparison.Ordinal))
                {
                    current = entry;
                    matched = true;
                    break;
                }
            }

            if (!matched)
            {
                return false;
            }

            // 非末段必须是目录,末段必须是文件
            if (isLast ? !File.Exists(current) : !Directory.Exists(current))
            {
                return false;
            }
        }

        return true;
    }
}
