using System.Net;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Server.Tests;

/// <summary>AC3：不带令牌访问 <c>GET /api/state</c> 必须是 401。</summary>
[TestClass]
public sealed class StateAuthTests
{
    [TestMethod]
    public async Task State_without_token_returns_401()
    {
        await using var harness = await ServerHarness.StartAsync();

        var response = await harness.GetAsync("/api/state", token: null);

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task State_with_unknown_token_returns_401()
    {
        await using var harness = await ServerHarness.StartAsync();

        var response = await harness.GetAsync("/api/state", token: "not-a-real-token");

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task State_with_valid_token_returns_200()
    {
        await using var harness = await ServerHarness.StartAsync();
        var admin = await harness.EnrollAdminAsync();

        var response = await harness.GetAsync("/api/state", admin.Token);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
    }
}
