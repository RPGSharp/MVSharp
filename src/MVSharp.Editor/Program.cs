using Avalonia;

namespace MVSharp.Editor;

/// <summary>
/// 编辑器桌面入口。
/// </summary>
internal static class Program
{
    /// <summary>命令行传入的项目目录(可选):启动后自动识别并入左栏卡片,便于 <c>MVSharp.Editor &lt;项目目录&gt;…</c> 直达。</summary>
    public static string[] StartupPaths { get; private set; } = [];

    /// <summary>
    /// 应用程序入口。不在主线程做初始化,遵循 Avalonia 启动约定。
    /// </summary>
    [STAThread]
    public static void Main(string[] args)
    {
        StartupPaths = args;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>
    /// 构建 Avalonia 应用配置。该方法同时被设计器预览使用,请勿在其中加载平台相关副作用。
    /// </summary>
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
