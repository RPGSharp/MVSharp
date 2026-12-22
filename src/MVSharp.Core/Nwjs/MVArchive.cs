using System.IO.Compression;
using SharpCompress.Archives;
using SharpCompress.Archives.Tar;
using SharpCompress.Common;
using SharpCompress.Common.Tar;

namespace MVSharp.Core.Nwjs;

/// <summary>
/// nw.js 正文包解压器(统一使用 SharpCompress,T19 后续确认)。
/// 实测官方发行形态:Windows/macOS 为 .zip,Linux 为 .tar.gz;
/// 两者顶层均只有一个 "nwjs-v&lt;ver&gt;-&lt;pf&gt;-&lt;arch&gt;" 目录,zip 内 macOS 含 .app 包(可能带符号链接)。
/// </summary>
public static class MVArchive
{
    /// <summary>
    /// 按扩展名分派解压 zip 或 tar.gz 到目标目录(目录需已存在)。
    /// 条目名经路径安全校验,拒绝 ".." 逃逸;符号链接尽力保留,失败降级跳过并继续。
    /// </summary>
    /// <param name="archivePath">正文包路径(.zip / .tar.gz / .tgz)。</param>
    /// <param name="destinationDirectory">解压目标目录。</param>
    public static void Extract(string archivePath, string destinationDirectory)
    {
        if (archivePath.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)
            || archivePath.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
        {
            ExtractTarGz(archivePath, destinationDirectory);
        }
        else if (archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            ExtractZip(archivePath, destinationDirectory);
        }
        else
        {
            throw new InvalidOperationException($"不支持的 nw.js 正文包格式(仅 zip/tar.gz):{archivePath}");
        }
    }

    private static void ExtractZip(string archivePath, string dest)
    {
        using var archive = SharpCompress.Archives.Zip.ZipArchive.OpenArchive(archivePath);
        foreach (var entry in archive.Entries)
        {
            ExtractEntry(entry, dest);
        }
    }

    private static void ExtractTarGz(string archivePath, string dest)
    {
        // SharpCompress 的 TarArchive 要求可寻址流,而 GZipStream 不可寻址:先解去 gzip 层到临时 tar
        var tempTar = Path.Combine(Path.GetTempPath(), "mvsharp-tar-" + Guid.NewGuid().ToString("N") + ".tar");
        try
        {
            using (var file = File.OpenRead(archivePath))
            using (var gzip = new GZipStream(file, CompressionMode.Decompress))
            using (var tar = File.Create(tempTar))
            {
                gzip.CopyTo(tar);
            }

            using var archive = TarArchive.OpenArchive(tempTar);
            foreach (var entry in archive.Entries)
            {
                ExtractEntry(entry, dest);
            }
        }
        finally
        {
            try { File.Delete(tempTar); } catch (IOException) { }
        }
    }

    /// <summary>解压单个条目:目录建目录,符号链接建链接,其余写文件并补回 tar 记录的 Unix 权限位。</summary>
    private static void ExtractEntry(IArchiveEntry entry, string dest)
    {
        var key = entry.Key?.Replace('\\', '/').Trim('/');
        if (string.IsNullOrEmpty(key))
        {
            return; // 无名的异常条目直接跳过
        }

        var target = Path.GetFullPath(Path.Combine(dest, key));
        var destRoot = Path.GetFullPath(dest) + Path.DirectorySeparatorChar;
        if (!target.StartsWith(destRoot, StringComparison.Ordinal))
        {
            // 防御恶意/损坏包的路径逃逸(../ 或绝对路径)
            throw new InvalidOperationException($"正文包条目路径越出解压目录:{key}");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);

        if (entry.IsDirectory)
        {
            Directory.CreateDirectory(target);
            return;
        }

        if (entry.LinkTarget is not null)
        {
            // macOS .app 内部 frameworks 依赖符号链接;非 macOS 主机或权限不足时尽力而为
            try
            {
                File.CreateSymbolicLink(target, entry.LinkTarget);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // 链接创建失败:跳过该条目,不影响其余文件
            }

            return;
        }

        entry.WriteToFile(target, new ExtractionOptions { Overwrite = true });

        if (!OperatingSystem.IsWindows() && entry is TarEntry tar && tar.Mode != 0)
        {
            // SharpCompress 不自动落权限位,Linux 运行时的 nw 可执行等依赖 tar 头中的 mode
            File.SetUnixFileMode(target, (UnixFileMode)(int)(tar.Mode & 0x1FF));
        }
    }
}
