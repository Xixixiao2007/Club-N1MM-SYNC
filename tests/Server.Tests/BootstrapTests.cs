using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Server.Tests;

/// <summary>AC1：首次启动在控制台打印管理员邀请码（否则无从引导第一个管理员）。</summary>
[TestClass]
public sealed class BootstrapTests
{
    [TestMethod]
    public async Task First_start_prints_admin_invite_code()
    {
        await using var harness = await ServerHarness.StartAsync();

        var console = harness.ConsoleText;
        StringAssert.Contains(console, "管理员邀请码", "AC1：控制台缺少管理员邀请码提示");

        var code = harness.AdminInviteCode;
        Assert.IsTrue(code.Length >= 16, $"管理员邀请码过短，疑似生成异常：{code}");
    }
}
