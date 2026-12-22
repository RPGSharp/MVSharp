using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MVSharp.Bases;

namespace MVSharp.Core.Nwjs;

/// <summary>
/// T13 §1 跳变策略(已口述 2026-12-22):
/// 0.29→0.73 一律注入;0.29→0.96 跨链等同"一律注入",不叠加按键处理;
/// 0.73→0.96 按键逐条处理;其余组合待口述。
/// </summary>
public enum CompatInjectPolicy
{
    /// <summary>不注入(同线小版本升级等;具体豁免条件见规则表 §6,待口述)。</summary>
    None,

    /// <summary>一律注入:低于 0.73 线 → 0.73+(含跨链到 0.96+,§1 已确认)。</summary>
    Blanket,

    /// <summary>按键逐条处理:0.73 线及以上 → 0.96+(§1 已口述;§2 键级删/改/加差异待口述,机制上同样走注入流程)。</summary>
    PerKeyRules,

    /// <summary>策略未口述:执行注入时报错待人工,绝不猜测。</summary>
    Undictated,
}

/// <summary>
/// T13 差异规则表(人工口述的唯一数据来源,见 todos/design/compat-injection-rules.md)。
/// <see cref="RulesReady"/>=false 表示条目仍在口述整理:机制只走已定稿部分(注入/备份/回滚),
/// 复写与垫片内容一律不落地、明确提示,绝不猜测生成。
/// </summary>
public sealed record CompatRules
{
    /// <summary>规则条目是否已口述定稿。</summary>
    public required bool RulesReady { get; init; }

    /// <summary>按跳变版本判定注入策略(§1 已口述部分可先行实现)。</summary>
    public required Func<SemanticVersion, SemanticVersion, CompatInjectPolicy> Policy { get; init; }

    /// <summary>package.json 按键改写规则(§2,待口述);null=未定稿,复写步骤跳过并明确提示。</summary>
    public IReadOnlyList<string>? PackageKeyRules { get; init; }

    /// <summary>compat/mvsharp.js 垫片正文(§4,待口述);null=未定稿,落占位说明文件保持注入自洽。</summary>
    public string? ShimContent { get; init; }
}

/// <summary>一次兼容注入的结果摘要(备份状态记录在备份目录 manifest.json 中,供回滚)。</summary>
public sealed record CompatInjectResult
{
    /// <summary>index.html 是否本次新注入了引用标签(已存在则幂等跳过)。</summary>
    public required bool TagInjected { get; init; }

    /// <summary>compat/mvsharp.js 是否写出。</summary>
    public required bool ShimWritten { get; init; }

    /// <summary>package.json 是否按 §2 规则改写(规则未定稿时为 false 并提示)。</summary>
    public required bool PackageRewritten { get; init; }

    /// <summary>备份目录(compat 子目录;随升级备份根一同归位即可回滚)。</summary>
    public required string BackupDir { get; init; }
}

/// <summary>
/// 兼容性注入器(T13,设计稿 §3.1 已确认机制):自动注入、全程可回滚——
/// ① 复写 package.json 前备份原文件;② 在数据目录 index.html 的 <c>&lt;/body&gt;</c> 前注入
/// <c>&lt;script type="text/javascript" src="compat/mvsharp.js"&gt;&lt;/script&gt;</c>,原文件备份;
/// ③ 生成 compat/mvsharp.js 差异垫片(原 compat/ 目录若存在先整体备份);
/// ④ 回滚 = 按 manifest.json 恢复两处备份并移除本次新建的 compat/。
/// 数据目录:Windows/Linux 为 www/,macOS 为 &lt;Name&gt;.app/Contents/Resources/app.nw/。
/// 差异规则内容(§2 键改写、§4 垫片行为)以人工口述为准,未定稿时相应步骤明确跳过、不静默。
/// </summary>
public static class CompatInjector
{
    /// <summary>注入的脚本引用标签(§3.1 定稿形态)。</summary>
    public const string ScriptTag = "<script type=\"text/javascript\" src=\"compat/mvsharp.js\"></script>";

    private static readonly Regex TagPresent = new("src=[\"']?compat/mvsharp\\.js", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private const string ManifestName = "manifest.json";

    private sealed record InjectManifest(
        bool PackageBackedUp,
        bool IndexBackedUp,
        bool CompatDirExisted,
        string FromVersion,
        string ToVersion);

    /// <summary>§1 已口述的跳变策略判定(规则表其余条目就绪前 <see cref="CompatInjectPolicy.PerKeyRules"/> 与未覆盖组合仍待口述)。</summary>
    public static CompatInjectPolicy PolicyFromJump(SemanticVersion from, SemanticVersion to)
    {
        var line073 = new SemanticVersion(0, 73, 0);
        var belowFrom = from.CompareTo(line073) < 0;
        var aboveTo = to.CompareTo(line073) >= 0;
        if (belowFrom && aboveTo)
        {
            return CompatInjectPolicy.Blanket; // 0.29→0.73 与 0.29→0.96 跨链:一律注入,不叠加按键(§1)
        }

        if (from.CompareTo(line073) >= 0 && to.CompareTo(new SemanticVersion(0, 96, 0)) >= 0)
        {
            return CompatInjectPolicy.PerKeyRules; // 0.73→0.96:按键逐条,§2 待口述
        }

        return CompatInjectPolicy.Undictated; // 同线小版本等其余组合:待口述
    }

    /// <summary>升级链默认规则源:§1 策略已定稿,§2/§4 内容待口述(RulesReady=false)。</summary>
    public static CompatRules PendingRules { get; } = new()
    {
        RulesReady = false,
        Policy = PolicyFromJump,
    };

    /// <summary>
    /// 对打包目录执行兼容注入(升级替换完成后调用)。
    /// 规则未就绪(RulesReady=false)时:任何游戏文件都不触碰,仅明确提示;
    /// 策略未口述(Undictated)且规则已就绪时:报错待人工,绝不猜测。
    /// </summary>
    public static CompatInjectResult? ApplyCompat(MVProject project, MVPUpgradeOptions options,
        SemanticVersion from, SemanticVersion to, string backupRoot, IProgress<string>? progress = null)
    {
        var rules = options.CompatRules ?? PendingRules;
        var policy = rules.Policy(from, to);
        if (policy == CompatInjectPolicy.None)
        {
            return null;
        }

        if (!rules.RulesReady)
        {
            progress?.Report($"提示:本次跳变按 §1 策略应执行兼容注入({policy}),但差异规则表 §2/§4 条目仍在人工口述整理," +
                             "未触碰 package.json 与 index.html;规则表定稿后重跑升级或单独注入即可。");
            return null;
        }

        if (policy == CompatInjectPolicy.Undictated)
        {
            throw new InvalidOperationException($"跳变 {from} → {to} 的兼容注入策略待人工口述(规则表 §1),不猜测执行。");
        }

        var dataDir = DataDirOf(project);
        var indexPath = Path.Combine(dataDir, "index.html");
        if (!File.Exists(indexPath))
        {
            throw new InvalidOperationException($"兼容注入目标 index.html 不存在:{indexPath}");
        }

        var compatDir = Path.Combine(dataDir, "compat");
        var shimPath = Path.Combine(compatDir, "mvsharp.js");
        var compatBackupDir = Path.Combine(backupRoot, "compat");
        Directory.CreateDirectory(compatBackupDir);

        // ③ 垫片:原 compat/ 目录若存在,先整体移动备份再重建(回滚时原样归位)
        var compatExisted = Directory.Exists(compatDir);
        if (compatExisted)
        {
            Directory.Move(compatDir, Path.Combine(compatBackupDir, "compat"));
        }

        Directory.CreateDirectory(compatDir);
        File.WriteAllText(shimPath, rules.ShimContent ??
            "// MVSharp 兼容垫片:compat 行为规则(§4)待人工口述,本文件为占位说明,可安全移除(连同 index.html 中的引用标签)。\n");
        progress?.Report("已生成 compat/mvsharp.js" + (rules.ShimContent is null ? "(§4 垫片规则待口述,当前为占位说明)" : ""));

        // ② index.html 注入(§3.1 定稿:</body> 前;判重=标签已存在则幂等跳过)
        var html = File.ReadAllText(indexPath);
        var tagInjected = false;
        if (TagPresent.IsMatch(html))
        {
            progress?.Report("index.html 已存在 compat 引用,跳过注入(幂等)。");
        }
        else
        {
            File.Copy(indexPath, Path.Combine(compatBackupDir, "index.html"), overwrite: true);
            var close = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            var updated = close < 0
                ? html + Environment.NewLine + ScriptTag + Environment.NewLine
                : html.Insert(close, ScriptTag + "\n");
            File.WriteAllText(indexPath, updated);
            tagInjected = true;
            progress?.Report("已在 index.html 的 </body> 前注入 compat/mvsharp.js 引用(原文件已备份)。");
        }

        // ① package.json 复写(§2 键规则;根目录为准,设计稿 §3.2)
        var packageRewritten = false;
        var packagePath = Path.Combine(project.RootPath, "package.json");
        if (rules.PackageKeyRules is null)
        {
            progress?.Report("package.json 复写键规则(§2)待口述,本步跳过(未触碰原文件)。");
        }
        else if (File.Exists(packagePath))
        {
            File.Copy(packagePath, Path.Combine(compatBackupDir, "package.json"), overwrite: true);
            ApplyPackageRules(packagePath, rules.PackageKeyRules);
            packageRewritten = true;
            progress?.Report("已按 §2 规则复写根 package.json(原文件已备份)。");
        }

        File.WriteAllText(Path.Combine(compatBackupDir, ManifestName),
            JsonSerializer.Serialize(new InjectManifest(packageRewritten, tagInjected, compatExisted, from.ToString(), to.ToString())));
        progress?.Report("兼容注入完成;回滚 = 恢复备份归位并移除本次 compat/(RestoreFromBackup 自动处理)。");
        return new CompatInjectResult
        {
            TagInjected = tagInjected,
            ShimWritten = true,
            PackageRewritten = packageRewritten,
            BackupDir = compatBackupDir,
        };
    }

    /// <summary>是否已对本工具注入的 compat 引用可回滚(备份清单存在即认账)。</summary>
    public static bool IsApplied(MVProject project, string backupDir) =>
        File.Exists(Path.Combine(backupDir, "compat", ManifestName));

    /// <summary>
    /// 回滚兼容注入(§3.1 第 4 条):按 manifest.json 恢复 index.html/package.json 备份,
    /// 本次新建的 compat/ 移除、注入前已存在的 compat/ 整目录归位。返回恢复的相对项清单。
    /// </summary>
    public static IReadOnlyList<string> RestoreFromBackup(MVProject project, string backupDir)
    {
        var manifestPath = Path.Combine(backupDir, ManifestName);
        if (!File.Exists(manifestPath))
        {
            throw new InvalidOperationException($"备份目录中无兼容注入清单({ManifestName}),无法回滚:{backupDir}");
        }

        var manifest = JsonSerializer.Deserialize<InjectManifest>(File.ReadAllText(manifestPath))
            ?? throw new InvalidOperationException($"兼容注入备份清单损坏:{manifestPath}");

        var dataDir = DataDirOf(project);
        var restored = new List<string>();

        if (manifest.PackageBackedUp)
        {
            var src = Path.Combine(backupDir, "package.json");
            if (File.Exists(src))
            {
                File.Copy(src, Path.Combine(project.RootPath, "package.json"), overwrite: true);
                restored.Add("package.json");
            }
        }

        if (manifest.IndexBackedUp)
        {
            var src = Path.Combine(backupDir, "index.html");
            if (File.Exists(src))
            {
                File.Copy(src, Path.Combine(dataDir, "index.html"), overwrite: true);
                restored.Add("index.html");
            }
        }

        var compatDir = Path.Combine(dataDir, "compat");
        var compatStored = Path.Combine(backupDir, "compat");
        if (Directory.Exists(compatDir))
        {
            Directory.Delete(compatDir, recursive: true); // 本次注入产物(含占位垫片)一律移除
            restored.Add("compat/(移除)");
        }

        if (manifest.CompatDirExisted && Directory.Exists(compatStored))
        {
            Directory.Move(compatStored, compatDir); // 注入前已存在的 compat 整目录原样归位
            restored.Add("compat/(归位原目录)");
        }

        return restored;
    }

    /// <summary>数据目录:macOS 为 app 包内 Resources/app.nw,其余为 www(设计稿 §0 布局)。</summary>
    private static string DataDirOf(MVProject project) =>
        project.Platform == NwjsPlatform.MacOS && project.MacAppBundlePath is not null
            ? Path.Combine(project.MacAppBundlePath, "Contents", "Resources", "app.nw")
            : Path.Combine(project.RootPath, "www");

    /// <summary>§2 键改写的执行入口;规则条目本身以人工口述为准,定稿前不会走到这里(ApplyCompat 已拦截)。</summary>
    private static void ApplyPackageRules(string packagePath, IReadOnlyList<string> keyRules)
    {
        // 待口述:逐键删/改/加的具体语义由规则表 §2 提供,此处仅保留执行点,不预设任何键。
        _ = packagePath;
        _ = keyRules;
        throw new InvalidOperationException("package.json 键改写(§2)的执行细节待人工口述规则语义后实现,不猜测执行。");
    }
}
