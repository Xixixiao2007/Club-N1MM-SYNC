using ClubN1MM.Client.Versioning;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// AC4：版本比较必须按**四段数字**逐段比，不是字符串比较。
/// 关键判据 <c>1.0.10715 &gt; 1.0.9999</c>；字符串比较会给出相反答案。
/// </summary>
[TestClass]
public sealed class N1mmVersionTests
{
    [TestMethod]
    public void AC4_10715_is_greater_than_9999()
    {
        var newer = N1mmVersion.Parse("1.0.10715");
        var older = N1mmVersion.Parse("1.0.9999");

        Assert.IsTrue(newer.CompareTo(older) > 0, $"1.0.10715 应大于 1.0.9999，实得 {newer.CompareTo(older)}");
        Assert.IsTrue(older.CompareTo(newer) < 0, "反向比较应为负");
        Assert.IsTrue(newer > older, "运算符也应成立");
    }

    /// <summary>
    /// 这条是"反作弊"测试：证明 AC4 的样例确实能区分字符串比较与数字比较。
    /// 若哪天有人把实现换成 string.Compare，上面那条会红，这条会说明原因。
    /// </summary>
    [TestMethod]
    public void AC4_string_comparison_would_give_the_WRONG_answer()
    {
        Assert.IsTrue(
            string.CompareOrdinal("1.0.10715", "1.0.9999") < 0,
            "字符串比较下 1.0.10715 < 1.0.9999（这就是必须按数字比的理由）");

        Assert.IsTrue(N1mmVersion.Parse("1.0.10715").CompareTo(N1mmVersion.Parse("1.0.9999")) > 0);
    }

    [TestMethod]
    public void Equal_versions_compare_equal_with_missing_segment_padded()
    {
        Assert.AreEqual(0, N1mmVersion.Parse("1.0.10715").CompareTo(N1mmVersion.Parse("1.0.10715.0")));
        Assert.AreEqual(0, N1mmVersion.Parse("1.0.10715.0").CompareTo(N1mmVersion.Parse("1.0.10715")));
    }

    [TestMethod]
    public void Fourth_segment_is_compared_numerically()
    {
        // 第四段也必须是数字比较：字符串下 "10" < "2"
        Assert.IsTrue(N1mmVersion.Parse("1.0.10715.10") > N1mmVersion.Parse("1.0.10715.2"));
        Assert.IsTrue(N1mmVersion.Parse("1.0.10715.2") < N1mmVersion.Parse("1.0.10715.10"));
    }

    [TestMethod]
    public void TryParse_pads_missing_segments_with_zero()
    {
        Assert.IsTrue(N1mmVersion.TryParse("1.2", out var two));
        Assert.AreEqual(new N1mmVersion(1, 2, 0, 0), two);

        Assert.IsTrue(N1mmVersion.TryParse("1.0.10715", out var three));
        Assert.AreEqual(new N1mmVersion(1, 0, 10715, 0), three);
    }

    [TestMethod]
    public void TryParse_trims_whitespace_and_accepts_comma_separators()
    {
        // PE 版本资源在真实世界里两种分隔符都见过，FileVersion 回退路径必须两种都吃
        Assert.IsTrue(N1mmVersion.TryParse(" 1.0.10715 ", out var spaced));
        Assert.AreEqual(new N1mmVersion(1, 0, 10715, 0), spaced);

        Assert.IsTrue(N1mmVersion.TryParse("1, 0, 10715, 0", out var commas));
        Assert.AreEqual(new N1mmVersion(1, 0, 10715, 0), commas);
    }

    [TestMethod]
    public void TryParse_rejects_garbage_without_guessing()
    {
        foreach (var bad in new[] { "", "   ", "abc", "1.0.x", "1..2", "1.2.3.4.5", "-1.0", null })
        {
            Assert.IsFalse(N1mmVersion.TryParse(bad, out _), $"不应解析成功：{bad ?? "<null>"}");
        }
    }

    [TestMethod]
    public void Parse_throws_on_garbage()
    {
        Assert.ThrowsException<FormatException>(() => N1mmVersion.Parse("not-a-version"));
    }

    [TestMethod]
    public void Sorting_orders_versions_numerically()
    {
        var sorted = new[] { "1.0.9999", "1.0.11469", "1.0.10715" }
            .Select(N1mmVersion.Parse)
            .OrderBy(v => v)
            .ToArray();

        CollectionAssert.AreEqual(
            new[] { N1mmVersion.Parse("1.0.9999"), N1mmVersion.Parse("1.0.10715"), N1mmVersion.Parse("1.0.11469") },
            sorted);
    }

    [TestMethod]
    public void ToString_roundtrips_four_segments()
    {
        Assert.AreEqual("1.0.10715.0", new N1mmVersion(1, 0, 10715, 0).ToString());
        Assert.AreEqual(new N1mmVersion(1, 0, 11469, 7), N1mmVersion.Parse("1.0.11469.7"));
    }
}
