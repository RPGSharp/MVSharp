using System.Text.Json;

namespace MVSharp.Editor.Services;

/// <summary>
/// 编辑器用户设置(设计稿 §3.2 高级页:自定义版本索引镜像、架构、备份目录位置)。
/// 持久化在用户目录的 MVSharp 数据根下(editor-settings.json),与共享运行时/索引缓存同根,方便人工查找与清理。
/// </summary>
public sealed class EditorSettings
{
    /// <summary>自定义镜像基址(T19);空 = 使用内置 npmmirror。索引获取顺序仍为 官方→镜像→报错待人工。</summary>
    public string MirrorBase { get; set; } = "";

    /// <summary>指令集架构 x64/arm64/ia32;空 = 跟随当前系统(T1)。</summary>
    public string Arch { get; set; } = "";

    /// <summary>备份目录根(路径 A 升级时的 mvsharp-backup-* 放这里);空 = 默认项目根内。</summary>
    public string BackupRoot { get; set; } = "";

    /// <summary>用户级 MVSharp 数据根(与 SharedNwjsRuntimeManager.DefaultSharedRoot 同级,去掉运行时子目录段)。</summary>
    public static string DataDirectory
    {
        get
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return OperatingSystem.IsWindows()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MVSharp")
                : OperatingSystem.IsMacOS()
                    ? Path.Combine(home, "Library", "Application Support", "MVSharp")
                    : Path.Combine(home, ".local", "share", "MVSharp");
        }
    }

    private static string FilePath => Path.Combine(DataDirectory, "editor-settings.json");

    /// <summary>读取设置;文件缺失或损坏时返回默认值(不阻塞启动)。</summary>
    public static EditorSettings Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<EditorSettings>(File.ReadAllText(FilePath)) ?? new EditorSettings()
                : new EditorSettings();
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            return new EditorSettings();
        }
    }

    /// <summary>保存设置(尽力而为;失败由调用方记日志,不影响界面)。</summary>
    public void Save()
    {
        Directory.CreateDirectory(DataDirectory);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
