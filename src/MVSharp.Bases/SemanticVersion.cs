namespace MVSharp.Bases;

/// <summary>
/// 简化的语义化版本号( major.minor.patch ),用于比较 nw.js 等组件的版本。
/// 支持形如 "0.91"、"0.91.0"、"v0.92.3" 的字符串解析。
/// </summary>
/// <param name="Major">主版本号。</param>
/// <param name="Minor">次版本号。</param>
/// <param name="Patch">修订版本号,缺省时为 0。</param>
public readonly record struct SemanticVersion(int Major, int Minor, int Patch) : IComparable<SemanticVersion>
{
    /// <summary>
    /// 从字符串解析版本号。
    /// </summary>
    /// <param name="text">版本号文本,允许带有前缀 "v" 或 "V"。</param>
    /// <param name="version">解析成功时输出版本号;失败时为 null。</param>
    /// <returns>解析是否成功。</returns>
    public static bool TryParse(string? text, out SemanticVersion? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        // 去掉常见的 "v" 前缀并修剪空白
        var trimmed = text.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        var parts = trimmed.Split('.', 3);
        if (parts.Length is < 2 or > 3
            || !int.TryParse(parts[0], out var major) || major < 0
            || !int.TryParse(parts[1], out var minor) || minor < 0)
        {
            return false;
        }

        var patch = 0;
        if (parts.Length == 3)
        {
            // 第三段可能带非数字后缀(如 "0-hotfix"),只取前导数字部分
            var digits = new string(parts[2].TakeWhile(char.IsDigit).ToArray());
            if (digits.Length == 0 || !int.TryParse(digits, out patch) || patch < 0)
            {
                return false;
            }
        }

        version = new SemanticVersion(major, minor, patch);
        return true;
    }

    /// <inheritdoc />
    public int CompareTo(SemanticVersion other)
    {
        var result = Major.CompareTo(other.Major);
        if (result != 0)
        {
            return result;
        }

        result = Minor.CompareTo(other.Minor);
        return result != 0 ? result : Patch.CompareTo(other.Patch);
    }

    /// <summary>按 major.minor.patch 格式输出字符串。</summary>
    public override string ToString() => $"{Major}.{Minor}.{Patch}";

    /// <summary>比较两个版本号的大小。</summary>
    public static bool operator <(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) < 0;

    /// <summary>比较两个版本号的大小。</summary>
    public static bool operator >(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) > 0;

    /// <summary>比较两个版本号的大小。</summary>
    public static bool operator <=(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) <= 0;

    /// <summary>比较两个版本号的大小。</summary>
    public static bool operator >=(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) >= 0;
}
