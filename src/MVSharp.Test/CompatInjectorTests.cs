using MVSharp.Bases;
using MVSharp.Core;
using MVSharp.Core.Nwjs;

namespace MVSharp.Test;

/// <summary>
/// CompatInjector 机制单元测试(T13,设计稿 §3.1):跳变策略(§1 已口述)、规则未定稿零触碰、
/// 注入形态(</body> 前 + 占位垫片 + manifest)、幂等判重、回滚归位、macOS app.nw 路径、
/// 未口述跳变报错待人工,以及升级链路(PostApply)的端到端注入。
/// 规则内容(§2 键改写/§4 垫片行为)待人工口述,本表只测机制、不预设任何键。
/// </summary>
public sealed class CompatInjectorTests : IDisposable
{
    private readonly string _tempRoot;
    private const string WinUrl = "https://dl.nwjs.io/v0.123.0/nwjs-v0.123.0-win-x64.zip";

    public CompatInjectorTests()
    {
        _tempRoot = Directory.CreateTempSubdirectory("mvsharp-compat-").FullName;
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, recursive: true); } catch (IOException) { }
    }

    // ─────────────────────────── §1 跳变策略(已口述) ───────────────────────────

    [Theory]
    [InlineData("0.29.0", "0.73.0", CompatInjectPolicy.Blanket)]   // 0.29→0.73 一律注入
    [InlineData("0.29.0", "0.96.0", CompatInjectPolicy.Blanket)]   // 跨链等同,不叠加按键
    [InlineData("0.29.0", "0.123.0", CompatInjectPolicy.Blanket)]
    [InlineData("0.73.0", "0.96.0", CompatInjectPolicy.PerKeyRules)] // 0.73→0.96 按键逐条
    [InlineData("0.80.0", "0.123.0", CompatInjectPolicy.PerKeyRules)]
    [InlineData("0.96.0", "0.122.0", CompatInjectPolicy.PerKeyRules)] // 0.96→0.122 属 0.73→0.96 族(键级差异待口述)
    [InlineData("0.29.0", "0.50.0", CompatInjectPolicy.Undictated)]  // 未跨线等待口述
    [InlineData("0.73.0", "0.80.0", CompatInjectPolicy.Undictated)]  // 0.73 线内小版本:待口述
    public void 跳变策略_按已口述规则判定(string from, string to, CompatInjectPolicy expected)
    {
        Assert.Equal(expected, CompatInjector.PolicyFromJump(V(from), V(to)));
    }

    // ─────────────────────────── 规则未定稿:零触碰 ───────────────────────────

    [Fact]
    public void Apply_规则未定稿_不触碰任何游戏文件()
    {
        var (project, dataDir) = MakeLinuxGame();
        var before = File.ReadAllText(Path.Combine(dataDir, "index.html"));
        var progress = new List<string>();

        var result = CompatInjector.ApplyCompat(project, new MVPUpgradeOptions(),
            V("0.29.0"), V("0.123.0"), MakeDir("backup"), new ProgressCollector(progress));

        Assert.Null(result); // 未注入
        Assert.Equal(before, File.ReadAllText(Path.Combine(dataDir, "index.html")));
        Assert.False(Directory.Exists(Path.Combine(dataDir, "compat")));
        Assert.Contains(progress, l => l.Contains("未触碰 package.json 与 index.html", StringComparison.Ordinal));
    }

    [Fact]
    public void Apply_未口述跳变且规则已就绪_报错待人工()
    {
        var (project, _) = MakeLinuxGame();
        var options = new MVPUpgradeOptions { CompatRules = ReadyRules() };

        var e = Assert.Throws<InvalidOperationException>(() => CompatInjector.ApplyCompat(
            project, options, V("0.73.0"), V("0.80.0"), MakeDir("backup")));

        Assert.Contains("待人工口述", e.Message, StringComparison.Ordinal);
    }

    // ─────────────────────────── 注入机制(§3.1 已定稿形态) ───────────────────────────

    [Fact]
    public void Apply_一律注入_标签在body前_垫片与清单齐备()
    {
        var (project, dataDir) = MakeLinuxGame();
        var backup = MakeDir("backup");

        var result = CompatInjector.ApplyCompat(project, new MVPUpgradeOptions { CompatRules = ReadyRules() },
            V("0.29.0"), V("0.123.0"), backup);

        Assert.NotNull(result);
        Assert.True(result!.TagInjected);
        var html = File.ReadAllText(Path.Combine(dataDir, "index.html"));
        Assert.True(html.IndexOf(CompatInjector.ScriptTag, StringComparison.Ordinal)
                    < html.IndexOf("</body>", StringComparison.Ordinal)); // </body> 之前
        Assert.Contains("占位说明", File.ReadAllText(Path.Combine(dataDir, "compat", "mvsharp.js")), StringComparison.Ordinal); // §4 待口述
        Assert.False(result.PackageRewritten); // §2 未定稿:复写跳过
        Assert.True(File.Exists(Path.Combine(backup, "compat", "manifest.json")));
        Assert.True(File.Exists(Path.Combine(backup, "compat", "index.html"))); // 原文件已备份
    }

    [Fact]
    public void Apply_重复执行_幂等不重复注入()
    {
        var (project, dataDir) = MakeLinuxGame();
        var options = new MVPUpgradeOptions { CompatRules = ReadyRules() };
        CompatInjector.ApplyCompat(project, options, V("0.29.0"), V("0.123.0"), MakeDir("backup1"));

        var second = CompatInjector.ApplyCompat(project, options, V("0.29.0"), V("0.123.0"), MakeDir("backup2"));

        Assert.NotNull(second);
        Assert.False(second!.TagInjected); // 已存在引用 → 跳过注入
        Assert.Equal(1, CountTag(File.ReadAllText(Path.Combine(dataDir, "index.html"))));
    }

    [Fact]
    public void Restore_回滚_index归位_compat移除()
    {
        var (project, dataDir) = MakeLinuxGame();
        var before = File.ReadAllText(Path.Combine(dataDir, "index.html"));
        var backup = MakeDir("backup");
        CompatInjector.ApplyCompat(project, new MVPUpgradeOptions { CompatRules = ReadyRules() },
            V("0.29.0"), V("0.123.0"), backup);

        var restored = CompatInjector.RestoreFromBackup(project, Path.Combine(backup, "compat"));

        Assert.Contains("index.html", restored, StringComparer.Ordinal);
        Assert.Equal(before, File.ReadAllText(Path.Combine(dataDir, "index.html")));
        Assert.False(Directory.Exists(Path.Combine(dataDir, "compat")));
    }

    [Fact]
    public void Restore_注入前已有compat目录_整目录归位()
    {
        var (project, dataDir) = MakeLinuxGame();
        Directory.CreateDirectory(Path.Combine(dataDir, "compat"));
        File.WriteAllText(Path.Combine(dataDir, "compat", "old-plugin.js"), "OLD"); // 游戏自带 compat
        var backup = MakeDir("backup");

        CompatInjector.ApplyCompat(project, new MVPUpgradeOptions { CompatRules = ReadyRules() },
            V("0.29.0"), V("0.123.0"), backup);
        CompatInjector.RestoreFromBackup(project, Path.Combine(backup, "compat"));

        Assert.Equal("OLD", File.ReadAllText(Path.Combine(dataDir, "compat", "old-plugin.js")));
    }

    [Fact]
    public void Apply_MacOS_注入进app_nw_数据目录映射正确()
    {
        var root = MakeDir("mac-game");
        var contents = Path.Combine(root, "Game.app", "Contents");
        var appNw = Path.Combine(contents, "Resources", "app.nw");
        Directory.CreateDirectory(appNw);
        File.WriteAllText(Path.Combine(appNw, "index.html"), "<html><body><script src=\"js/rpg_objects.js\"></script></body></html>");
        var project = new MVProject
        {
            RootPath = root,
            Kind = MVProjectKind.Packaged,
            Platform = NwjsPlatform.MacOS,
            MacAppBundlePath = Path.Combine(root, "Game.app"),
        };

        CompatInjector.ApplyCompat(project, new MVPUpgradeOptions { CompatRules = ReadyRules() },
            V("0.29.0"), V("0.123.0"), MakeDir("backup"));

        Assert.Contains("compat/mvsharp.js", File.ReadAllText(Path.Combine(appNw, "index.html")), StringComparison.Ordinal);
    }

    // ─────────────────────────── 升级链路端到端(PostApply 挂点) ───────────────────────────

    [Fact]
    public async Task Upgrade_规则就绪_升级完成后自动注入并随回滚归位()
    {
        var (game, dataDir) = MakeLinuxGameDirs();
        var project = MVProject.Detect(game)!;
        var zip = TestArchives.Zip(new()
        {
            ["nwjs-v0.123.0-win-x64/nw.exe"] = "NEW-EXE",
            ["nwjs-v0.123.0-win-x64/nw.dll"] = "NEW-DLL",
        });
        var handler = new FakeHttpHandler().With(WinUrl, zip);
        var http = new HttpClient(handler);
        var index = new NwjsIndexReleaseSource(http, cachePath: Path.Combine(_tempRoot, "idx.json"));
        var upgrader = new ProjectInplaceUpgrader(index, http);
        var release = new NwjsRelease
        {
            Version = V("0.123.0"),
            VersionTag = "v0.123.0",
            Platform = NwjsPlatform.Windows,
            Arch = "x64",
            DownloadUrl = WinUrl,
            MirrorDownloadUrl = WinUrl,
        };

        var result = await upgrader.UpgradeAsync(project, release,
            new MVPUpgradeOptions { CompatRules = ReadyRules() }, cancellationToken: CancellationToken.None);

        Assert.Contains(CompatInjector.ScriptTag, File.ReadAllText(Path.Combine(dataDir, "index.html")), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(result.BackupPath, "compat", "manifest.json")));

        // 事后回滚:compat 子目录单独回滚,注入痕迹全部消失
        ProjectInplaceUpgrader.RestoreFromBackup(project, result.BackupPath);
        Assert.False(Directory.Exists(Path.Combine(dataDir, "compat")));
        Assert.DoesNotContain("compat/mvsharp.js", File.ReadAllText(Path.Combine(dataDir, "index.html")), StringComparison.Ordinal);
    }

    // ─────────────────────────── 工具 ───────────────────────────

    /// <summary>机制测试用"已定稿"规则:仅表明条目就绪,§2/§4 内容仍为 null(测各步独立跳过/占位语义)。</summary>
    private static CompatRules ReadyRules() => new()
    {
        RulesReady = true,
        Policy = CompatInjector.PolicyFromJump,
    };

    private static SemanticVersion V(string s)
    {
        var p = s.Split('.');
        return new SemanticVersion(int.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2]));
    }

    private static int CountTag(string html)
    {
        var count = 0;
        var at = 0;
        while ((at = html.IndexOf("compat/mvsharp.js", at, StringComparison.Ordinal)) >= 0)
        {
            count++;
            at += 5;
        }

        return count;
    }

    private (MVProject Project, string DataDir) MakeLinuxGame()
    {
        var (game, dataDir) = MakeLinuxGameDirs();
        return (MVProject.Detect(game)!, dataDir);
    }

    /// <summary>Linux 打包夹具(带 0.29 版本标记,可被 Detect 探测)。</summary>
    private (string Game, string DataDir) MakeLinuxGameDirs()
    {
        var root = MakeDir("linux-game");
        File.WriteAllText(Path.Combine(root, "package.json"), """{ "name": "KADOKAWA/RPGMV", "main": "www/index.html" }""");
        var data = Path.Combine(root, "www");
        Directory.CreateDirectory(Path.Combine(data, "data"));
        File.WriteAllText(Path.Combine(data, "data", "System.json"), "{}");
        File.WriteAllText(Path.Combine(data, "index.html"), "<html><body><script src=\"js/rpg_objects.js\"></script></body></html>");
        File.WriteAllText(Path.Combine(root, "nw"), "elf");
        Directory.CreateDirectory(Path.Combine(root, "lib"));
        File.WriteAllText(Path.Combine(root, "lib", "libnw.so"), "junk\u0000%ver\u00000.29.0\u0000nwver\u0000junk");
        return (root, data);
    }

    private string MakeDir(string name) => Directory.CreateDirectory(Path.Combine(_tempRoot, name + "-" + Guid.NewGuid().ToString("N")[..6])).FullName;

    private sealed class ProgressCollector(List<string> sink) : IProgress<string>
    {
        public void Report(string value) => sink.Add(value);
    }
}
