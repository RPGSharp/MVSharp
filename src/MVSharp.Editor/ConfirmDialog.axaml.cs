using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace MVSharp.Editor;

/// <summary>
/// 危险动作确认对话框(设计稿 §3.4 已确认:破坏性操作执行前展示摘要,人工确认后才动手)。
/// 回滚等会移动项目文件的动作执行前使用;ShowDialogAsync&lt;bool&gt; 返回人工选择。
/// </summary>
public partial class ConfirmDialog : Window
{
    /// <summary>XAML 需要的无参构造。</summary>
    public ConfirmDialog()
    {
        InitializeComponent();
    }

    /// <summary>构造确认对话框。</summary>
    /// <param name="title">标题(如"回滚上次操作")。</param>
    /// <param name="summary">一句话说明将发生什么。</param>
    /// <param name="detail">多行摘要(目标项目与将归位的备份条目清单)。</param>
    public ConfirmDialog(string title, string summary, string detail) : this()
    {
        Title = title;
        if (this.FindControl<TextBlock>("SummaryText") is { } s)
        {
            s.Text = summary;
        }

        if (this.FindControl<TextBox>("DetailBox") is { } d)
        {
            d.Text = detail;
        }
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void OnOkClick(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
