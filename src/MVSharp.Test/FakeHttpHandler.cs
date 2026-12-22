using System.IO.Compression;
using System.Net;
using System.Text;
using SharpCompress.Common;
using SharpCompress.Writers.Tar;
using SharpCompress.Writers.Zip;
using SharpZipArchive = SharpCompress.Archives.Zip.ZipArchive;

namespace MVSharp.Test;

/// <summary>URL→响应 的假 Handler(字节/文本/状态码路由;记录请求次数;未预置 URL 直接抛,证明不该发生的请求)。</summary>
internal sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly Dictionary<string, (HttpStatusCode Code, byte[]? Body)> _routes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _calls = new(StringComparer.Ordinal);

    public FakeHttpHandler With(string url, byte[] body) { _routes[url] = (HttpStatusCode.OK, body); return this; }

    public FakeHttpHandler With(string url, string body) => With(url, Encoding.UTF8.GetBytes(body));

    public FakeHttpHandler With(string url, HttpStatusCode code) { _routes[url] = (code, null); return this; }

    public int GetCallCount(string url) => _calls.GetValueOrDefault(url);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.ToString();
        _calls[url] = _calls.GetValueOrDefault(url) + 1;

        if (!_routes.TryGetValue(url, out var route))
        {
            throw new InvalidOperationException($"测试未预置的 URL:{url}");
        }

        if (route.Code != HttpStatusCode.OK)
        {
            return Task.FromResult(new HttpResponseMessage(route.Code));
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(route.Body!) });
    }
}

/// <summary>测试用正文包构造器(与 MvArchive 解压侧对称,内容均为文本条目)。</summary>
internal static class TestArchives
{
    /// <summary>用 SharpCompress 造 zip 包(条目路径→文本内容)。</summary>
    public static byte[] Zip(Dictionary<string, string> entries)
    {
        using var ms = new MemoryStream();
        using (var archive = SharpZipArchive.CreateArchive())
        {
            foreach (var (key, content) in entries)
            {
                // 不用 using:SaveTo 前条目流必须存活(closeStream: true 由其负责关闭)
                var data = new MemoryStream(Encoding.UTF8.GetBytes(content));
                archive.AddEntry(key, data, true);
            }

            archive.SaveTo(ms, new ZipWriterOptions(CompressionType.Deflate));
        }

        return ms.ToArray();
    }

    /// <summary>
    /// 先造 tar 再 gzip,得到 .tar.gz 包字节。
    /// 用 TarWriter 而非 TarArchive.AddEntry:后者写出的条目 size 恒为 0(实测 0.50.12),解压得到空文件。
    /// </summary>
    public static byte[] TarGz(Dictionary<string, string> entries)
    {
        byte[] tarBytes;
        using (var tar = new MemoryStream())
        {
            using (var writer = new TarWriter(tar, new TarWriterOptions(CompressionType.None, true,
                       SharpCompress.Common.Tar.Headers.TarHeaderWriteFormat.USTAR)))
            {
                foreach (var (key, content) in entries)
                {
                    var data = new MemoryStream(Encoding.UTF8.GetBytes(content));
                    writer.Write(key, data, DateTime.UtcNow, data.Length);
                }
            }

            tarBytes = tar.ToArray();
        }

        using var gz = new MemoryStream();
        using (var gzip = new GZipStream(gz, CompressionLevel.Fastest, leaveOpen: true))
        {
            gzip.Write(tarBytes);
        }

        return gz.ToArray();
    }
}
