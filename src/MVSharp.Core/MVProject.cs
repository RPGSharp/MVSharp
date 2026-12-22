namespace MVSharp.Core;

/// <summary>
/// 表示磁盘上的一个 RPG Maker MV 项目(游戏)目录。
/// 通过标志文件识别:<c>data/system.json</c>、<c>www/</c>、随包 nw.js 运行时文件等。
/// </summary>
public sealed class MVProject
{
    /// <summary>项目根目录的绝对路径。</summary>
    public required string RootPath { get; init; }

    /// <summary>项目是否为"打包状态"(目录内自带 nw.js 运行时,可直接游玩)。</summary>
    /// <remarks>
    /// 打包状态下升级采用"项目内替换"策略;开发工程(仅含 data/www 等编辑工程)采用"共享运行时"策略。
    /// 判定细则见仓库 <c>todos/design/nwjs-upgrade-design.md</c>。
    /// </remarks>
    public required bool IsPackaged { get; init; }

    /// <summary>当前随包 nw.js 运行时版本;无法识别时为 null。</summary>
    public Bases.SemanticVersion? CurrentNwjsVersion { get; init; }

    /// <summary>
    /// 检测指定目录是否为一个 RPG Maker MV 项目。
    /// </summary>
    /// <param name="directory">待检测目录的绝对路径。</param>
    /// <returns>识别成功时返回项目信息,否则返回 null。</returns>
    public static MVProject? Detect(string directory)
    {
        // TODO: 实现 MV 工程识别,实测基线(各平台打包布局与标志文件):
        //   源工程:   根 package.json(main: index.html)+ 根 data/system.json,无运行时文件;
        //   Windows:  根 package.json(main: www/index.html)+ www/data/system.json + nw.dll 等运行时;
        //   Linux:    同 Windows,另有 nw 可执行与 lib/libnw.so;
        //   macOS:    *.app 内 Contents/Resources/app.nw/data/system.json + Contents/Versions/<chromium>/;
        //   Mobile/Browser: 仅 www/ 无运行时,识别但拒绝升级(超范围,见 T11)。
        // 完整清单与设计:仓库根目录 todos/design/nwjs-upgrade-design.md §0/§1
        throw new NotImplementedException("MV 工程识别尚未实现,见 todos/design/nwjs-upgrade-design.md");
    }
}
