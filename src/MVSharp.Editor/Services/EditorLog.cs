using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using Avalonia.Threading;

namespace MVSharp.Editor.Services;

/// <summary>
/// 界面视图模型基类:Avalonia 12 移除了内置 ReactiveObject,这里提供最小手写属性通知,
/// 供日志与项目卡片在后台任务中安全回写界面绑定属性。
/// </summary>
public abstract class UiItem : INotifyPropertyChanged
{
    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>字段赋值并在变化时发通知。</summary>
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    /// <summary>手工发属性通知(派生属性变化时用)。</summary>
    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// 执行日志(设计稿 §3.3 已确认:日志是一等公民,持久化写用户目录文件,可复制导出)。
/// 文件:<c>&lt;MVSharp 数据根&gt;/logs/editor-&lt;日期&gt;.log</c>,追加写,后台线程可直接调用;
/// 界面文本仅保留最近 <see cref="UiLineCap"/> 行,更新自动切回 UI 线程。
/// </summary>
public sealed class EditorLog : UiItem
{
    /// <summary>界面内保留的最大行数(完整历史以文件为准)。</summary>
    private const int UiLineCap = 2000;

    private readonly object _gate = new();
    private readonly List<string> _allLines = new();
    private string _text = "";

    /// <summary>本会话日志文件的绝对路径(启动时写入第一行,便于人工定位)。</summary>
    public string FilePath { get; }

    /// <summary>创建日志器并确保日志目录存在;目录不可写时界面日志仍可用。</summary>
    public EditorLog()
    {
        FilePath = Path.Combine(EditorSettings.DataDirectory, "logs", $"editor-{DateTime.Now:yyyyMMdd}.log");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        }
        catch (IOException)
        {
            /* 只读介质等场景:持久化尽力而为 */
        }
    }

    /// <summary>界面显示的日志文本(最近若干行)。</summary>
    public string Text => _text;

    /// <summary>记录一行日志:自动加时间戳,写文件并刷新界面(线程安全)。</summary>
    public void Line(string message)
    {
        var stamped = $"[{DateTime.Now:HH:mm:ss}] {message}";
        lock (_gate)
        {
            _allLines.Add(stamped);
        }

        try
        {
            File.AppendAllText(FilePath, stamped + Environment.NewLine, Encoding.UTF8);
        }
        catch (IOException)
        {
            /* 持久化失败不影响界面显示 */
        }

        Dispatcher.UIThread.Post(() =>
        {
            string snapshot;
            lock (_gate)
            {
                snapshot = string.Join(Environment.NewLine, _allLines.Count > UiLineCap ? _allLines[^UiLineCap..] : _allLines);
            }

            _text = snapshot;
            Raise(nameof(Text));
        });
    }

    /// <summary>完整会话日志文本(复制导出用)。</summary>
    public string AllText
    {
        get
        {
            lock (_gate)
            {
                return string.Join(Environment.NewLine, _allLines);
            }
        }
    }
}
