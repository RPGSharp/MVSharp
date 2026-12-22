using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace MVSharp.Editor;

/// <summary>
/// 编辑器主窗口。
/// 当前为界面骨架:控件布局与事件挂接已就绪,具体逻辑依赖 MVSharp.Core 中尚未实现的部分。
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>默认构造函数(XAML 加载所需)。</summary>
    public MainWindow()
    {
        InitializeComponent();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>“浏览…”按钮:选择项目目录(目录选择器接入待实现)。</summary>
    private void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        // TODO: 使用 Avalonia StorageProvider 打开目录选择器,回填 ProjectPathBox。
        SetStatus("目录选择尚未实现。");
    }

    /// <summary>“识别项目”按钮:调用 MVSharp.Core.MVProject.Detect。</summary>
    private void OnDetectClick(object? sender, RoutedEventArgs e)
    {
        // TODO: 调用 MVProject.Detect 并展示打包状态与当前 nw.js 版本。
        SetStatus("项目识别尚未实现(MVSharp.Core.MVProject.Detect 待完成)。");
    }

    /// <summary>“项目内升级”按钮:调用 ProjectInplaceUpgrader。</summary>
    private void OnUpgradeInplaceClick(object? sender, RoutedEventArgs e)
    {
        // TODO: 调用 ProjectInplaceUpgrader.UpgradeAsync,展示进度与结果。
        SetStatus("项目内升级尚未实现(MVSharp.Core.ProjectInplaceUpgrader 待完成)。");
    }

    /// <summary>“安装共享运行时”按钮:调用 SharedNwjsRuntimeManager。</summary>
    private void OnInstallSharedClick(object? sender, RoutedEventArgs e)
    {
        // TODO: 调用 SharedNwjsRuntimeManager.InstallAsync。
        SetStatus("共享运行时安装尚未实现(MVSharp.Core.SharedNwjsRuntimeManager 待完成)。");
    }

    private void SetStatus(string message)
    {
        if (this.FindControl<TextBlock>("StatusText") is { } status)
        {
            status.Text = message;
        }
    }
}
