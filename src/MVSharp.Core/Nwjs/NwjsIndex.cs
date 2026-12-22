using System.Text.Json;
using System.Text.Json.Serialization;

namespace MVSharp.Core.Nwjs;

/// <summary>
/// versions.json(或镜像目录列表)解析后的内存索引模型。
/// 亦作为缓存文件的序列化载体(NwjsIndexReleaseSource 负责 新鲜期 判定)。
/// </summary>
public sealed record NwjsIndex
{
    /// <summary>latest 指针版本(镜像降级索引为 null)。</summary>
    [JsonPropertyName("latest")]
    public string? Latest { get; init; }

    /// <summary>stable 指针版本(镜像降级索引为 null)。</summary>
    [JsonPropertyName("stable")]
    public string? Stable { get; init; }

    /// <summary>lts 字段(历史 0.14.x 线,T10:仅展示)。</summary>
    [JsonPropertyName("lts")]
    public string? Lts { get; init; }

    /// <summary>全部版本条目。</summary>
    [JsonPropertyName("versions")]
    public IReadOnlyList<NwjsIndexEntry> Versions { get; init; } = [];

    /// <summary>缓存/解析统一的序列化配置(驼峰容忍、忽略空值)。</summary>
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>解析官方 versions.json(实测结构:latest/stable/lts + versions[].{version,date,files,flavors,components})。</summary>
    public static NwjsIndex? ParseOfficial(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("versions", out var versions))
        {
            return null;
        }

        var entries = new List<NwjsIndexEntry>();
        foreach (var v in versions.EnumerateArray())
        {
            var tag = v.TryGetProperty("version", out var tagProp) ? tagProp.GetString() : null;
            if (string.IsNullOrEmpty(tag))
            {
                continue;
            }

            List<string>? files = null;
            if (v.TryGetProperty("files", out var f) && f.ValueKind == JsonValueKind.Array)
            {
                files = [.. f.EnumerateArray().Select(x => x.GetString()).OfType<string>()];
            }

            string? chromium = null;
            string? node = null;
            if (v.TryGetProperty("components", out var c) && c.ValueKind == JsonValueKind.Object)
            {
                chromium = c.TryGetProperty("chromium", out var ch) ? ch.GetString() : null;
                node = c.TryGetProperty("node", out var nd) ? nd.GetString() : null;
            }

            entries.Add(new NwjsIndexEntry
            {
                Version = tag,
                Date = v.TryGetProperty("date", out var d) ? d.GetString() : null,
                Files = files,
                Chromium = chromium,
                Node = node,
            });
        }

        return entries.Count == 0 ? null : new NwjsIndex
        {
            Latest = GetStr(root, "latest"),
            Stable = GetStr(root, "stable"),
            Lts = GetStr(root, "lts"),
            Versions = entries,
        };
    }

    /// <summary>
    /// 解析 npmmirror 目录列表(结构:[{name:"v0.96.0/",type:"dir",...}])。
    /// 降级索引:无 files/components;stable/latest 指针以"最新可解析版本"近似,仅保证可用性,渠道语义以官方为准。
    /// </summary>
    public static NwjsIndex? ParseMirrorListing(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var entries = new List<NwjsIndexEntry>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var name = item.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (name is null || !name.StartsWith('v') || !name.EndsWith('/'))
            {
                continue;
            }

            entries.Add(new NwjsIndexEntry { Version = name[..^1] }); // 去尾斜杠
        }

        if (entries.Count == 0)
        {
            return null;
        }

        // 以可解析的最大三段版本近似 stable/latest(T2:降级数据仅作可用性兜底)
        string? newest = null;
        Bases.SemanticVersion? newestV = null;
        foreach (var e in entries)
        {
            if (Bases.SemanticVersion.TryParse(e.Version, out var v) && v is not null
                && (newestV is null || v > newestV))
            {
                newestV = v;
                newest = e.Version;
            }
        }

        return new NwjsIndex { Latest = newest, Stable = newest, Lts = null, Versions = entries };
    }

    private static string? GetStr(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
}

/// <summary>索引中的单个版本条目。</summary>
public sealed record NwjsIndexEntry
{
    /// <summary>原始版本标记(带 v 前缀),如 "v0.123.0"。</summary>
    [JsonPropertyName("version")]
    public required string Version { get; init; }

    /// <summary>发布日期原文,如 "2026-12-20"。</summary>
    [JsonPropertyName("date")]
    public string? Date { get; init; }

    /// <summary>可用的 平台-架构 组合(如 win-x64);镜像降级索引为 null。</summary>
    [JsonPropertyName("files")]
    public IReadOnlyList<string>? Files { get; init; }

    /// <summary>components.chromium。</summary>
    [JsonPropertyName("chromium")]
    public string? Chromium { get; init; }

    /// <summary>components.node。</summary>
    [JsonPropertyName("node")]
    public string? Node { get; init; }
}
