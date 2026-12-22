using MVSharp.Bases;

namespace MVSharp.Test;

/// <summary>
/// SemanticVersion 的单元测试:覆盖 nw.js 版本号解析与比较的常见形态。
/// </summary>
public class SemanticVersionTests
{
    [Theory]
    [InlineData("0.91", 0, 91, 0)]           // nw.js LTS 常见两段写法
    [InlineData("0.91.0", 0, 91, 0)]         // 完整三段写法
    [InlineData("v0.92.3", 0, 92, 3)]        // 带 v 前缀
    [InlineData(" 0.100.1 ", 0, 100, 1)]     // 前后空白
    [InlineData("0.92.0-hotfix", 0, 92, 0)]  // 带非数字后缀
    public void TryParse_合法输入_解析成功(string text, int major, int minor, int patch)
    {
        Assert.True(SemanticVersion.TryParse(text, out var version));
        Assert.Equal(new SemanticVersion(major, minor, patch), version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1")]        // 缺少次版本号
    [InlineData("0.-1.2")]   // 负数段
    public void TryParse_非法输入_返回失败(string? text)
    {
        Assert.False(SemanticVersion.TryParse(text, out var version));
        Assert.Null(version);
    }

    [Fact]
    public void Compare_按主次修订顺序比较()
    {
        Assert.True(new SemanticVersion(0, 92, 0) > new SemanticVersion(0, 91, 9));
        Assert.True(new SemanticVersion(1, 0, 0) > new SemanticVersion(0, 999, 99));
        Assert.Equal(0, new SemanticVersion(0, 91, 0).CompareTo(new SemanticVersion(0, 91, 0)));
    }
}
