using System.Net;
using System.Text;
using ClubN1MM.Client.Api;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// C21 —— 配置包下载**不再自己回查一次 <c>/api/state</c>**（票：<c>tickets/C21-single-state-read.md</c>）。
///
/// <para>本票的诱惑恰恰是"为了少一次往返把校验放宽"：把期望 sha256 换成调用方随手给的字符串、
/// 或者在拿不到当前状态时"跳过校验直接落盘"，都能让计数用例绿得漂漂亮亮。所以这里不测计数
/// （那是 <c>UpdateCycleWiringTests</c> 的 AC1/AC4），只测**校验源与 fail-closed**：</para>
///
/// <list type="number">
///   <item><b>校验源</b>必须是调用方递下来的那个快照 option 的声明值 —— 若实现偷偷回查 state，期望值会变成
///         服务器**当前**的 sha，本类第一条用例立刻红；</item>
///   <item><b>fail-closed</b>：声明值形状非法 → 零 HTTP；服务器已没有这个包 → 404、目标路径一个字节都没有。</item>
/// </list>
///
/// <para>对端是<b>真</b> <see cref="LoopbackHttpServer"/>（真 TCP + 真 HTTP/1.1 + 真 <see cref="ApiClient"/>），
/// 与 C11/C14 同一套纪律：不 mock HTTP、不打外网、不碰真实 N1MM 目录。</para>
/// </summary>
[TestClass]
public sealed class SingleStateReadTests
{
    // ---------------------------------------------------------------- AC2

    /// <summary>
    /// AC2 的**反作弊钉子**：期望 sha256 只能来自传入的快照，不能来自一次新的状态读取。
    ///
    /// <para>构造：服务器的 <c>/api/state</c> 声明的是正文 A 的 sha、<c>/download</c> 也真的送 A；
    /// 而调用方递下来的 option 声明的是正文 B 的 sha（模拟"这个快照比服务器当前状态旧"）。
    /// 于是：按快照校验 → 期望 B / 实得 A → 必须 <see cref="ConfigPackageChecksumException"/>；
    /// <b>偷偷回查 state</b> → 期望变成 A → 校验通过、文件落盘 → 本用例红。</para>
    /// </summary>
    [TestMethod]
    public async Task AC2_the_expected_sha256_comes_from_the_given_snapshot_not_a_fresh_state_read()
    {
        using var root = new ConfigTempRoot();
        var destination = root.Combine("club-shared.ini");

        var packageId = Guid.NewGuid();
        var servedText = ConfigIniText.Shared();
        var servedSha = Sha(servedText);

        // 调用方手里那个快照声明的 sha：另一份字节的 sha（不等于服务器此刻声明的 servedSha）
        var snapshotSha = Sha("SNAPSHOT-ONLY\r\n");
        Assert.AreNotEqual(servedSha, snapshotSha, "前提：两份 sha 必须不同，否则本用例证明不了任何事");

        using var server = new LoopbackHttpServer(request => request.Target == "/api/state"
            ? CannedResponse.Ok(StateJson(packageId, servedSha))
            : request.Target == $"/api/packages/{packageId:D}/download"
                ? CannedResponse.Ok(servedText)
                : CannedResponse.Status(404, "{\"error\":\"not found\"}"));
        using var api = new ApiClient(server.BaseAddress, "token-c21");

        var ex = await Assert.ThrowsExceptionAsync<ConfigPackageChecksumException>(
            () => api.DownloadConfigPackageAsync(Option(packageId, snapshotSha), destination));

        Assert.AreEqual(
            snapshotSha,
            ex.ExpectedSha256,
            "期望值必须来自传入的快照 option；若实现偷偷回查 /api/state，这里会变成服务器当前的 servedSha：" + servedSha);
        Assert.AreEqual(servedSha, ex.ActualSha256, "实测值来自真正送达的字节");

        Assert.IsFalse(File.Exists(destination), "校验不过的文件绝不许出现在目标路径上");
        Assert.AreEqual(0, Directory.GetFiles(root.Root, "*.part").Length, "临时文件必须被清理");

        Assert.AreEqual(
            0,
            server.Requests.Count(request => request.Target == "/api/state"),
            "C21：下载层不许再发 /api/state（实得请求：" +
            string.Join(", ", server.Requests.Select(request => request.Target)) + "）");
        Assert.AreEqual(1, server.Requests.Count, "一次下载 = 一次 /download 往返");
    }

    /// <summary>
    /// AC2 的 fail-closed 之一：声明值形状非法（不是 64 位十六进制）→ 拒绝，**一个请求都不发**。
    /// 形状会拼进日志与校验，非法值不允许被"顺手接受"（那正是放宽校验的第一步）。
    /// </summary>
    [TestMethod]
    public async Task AC2_a_malformed_sha256_is_rejected_before_any_http()
    {
        using var root = new ConfigTempRoot();
        var destination = root.Combine("club-shared.ini");
        var packageId = Guid.NewGuid();

        using var server = new LoopbackHttpServer(_ =>
            CannedResponse.Status(500, "{\"error\":\"形状非法的 sha 不该走到这里\"}"));
        using var api = new ApiClient(server.BaseAddress, "token-c21");

        var ex = await Assert.ThrowsExceptionAsync<ApiException>(
            () => api.DownloadConfigPackageAsync(Option(packageId, "../../escape"), destination));

        StringAssert.Contains(ex.Message, "64 位十六进制", ex.Message);
        Assert.AreEqual(0, server.Requests.Count, "形状校验必须先于任何 HTTP");
        Assert.IsFalse(File.Exists(destination), "拒绝时不许落盘");
        Assert.AreEqual(0, Directory.GetFiles(root.Root, "*.part").Length, "拒绝时不许留临时文件");
    }

    /// <summary>
    /// AC2 的 fail-closed 之二：服务器已经**没有**这个包（<c>/download</c> 404）→ 抛 <see cref="ApiException"/>，
    /// 目标路径一个字节都不出现。
    ///
    /// <para>这条专门守"C21 把 configs[] 的存在性检查上移给调用方"之后留下的洞：直接调下载层的人
    /// 可能根本不知道服务器还发不发这个包 —— 但那仍然不是"无校验落盘"的理由，HTTP 层必须照样响亮失败。</para>
    /// </summary>
    [TestMethod]
    public async Task AC2_a_package_the_server_no_longer_has_fails_closed_without_writing_a_file()
    {
        using var root = new ConfigTempRoot();
        var destination = root.Combine("club-shared.ini");
        var packageId = Guid.NewGuid();
        var declaredSha = Sha(ConfigIniText.Shared());

        using var server = new LoopbackHttpServer(_ =>
            CannedResponse.Status(404, "{\"error\":\"配置包已下架\"}"));
        using var api = new ApiClient(server.BaseAddress, "token-c21");

        var ex = await Assert.ThrowsExceptionAsync<ApiException>(
            () => api.DownloadConfigPackageAsync(Option(packageId, declaredSha), destination));

        Assert.AreEqual(HttpStatusCode.NotFound, ex.StatusCode, ex.Message);
        Assert.IsFalse(File.Exists(destination), "404 时不许落盘");
        Assert.AreEqual(0, Directory.GetFiles(root.Root, "*.part").Length, "404 时不许留临时文件");
        Assert.AreEqual(0, server.Requests.Count(request => request.Target == "/api/state"), "仍不许隐式读一次状态");
    }

    // ---------------------------------------------------------------- helpers

    private static ConfigOption Option(Guid packageId, string sha256)
        => new(packageId, "v3", "club-shared-v3.ini", sha256);

    private static string Sha(string text) => TestPackages.Sha256(Encoding.UTF8.GetBytes(text));

    /// <summary>与 <c>src/Shared/Contracts.cs</c> + <c>ClubJson</c> 的 snake_case 形状一致的最小状态。</summary>
    private static string StateJson(Guid packageId, string sha256)
        => $$"""
             {
               "program": null,
               "data": null,
               "configs": [
                 {
                   "package_id": "{{packageId:D}}",
                   "version": "v3",
                   "name": "club-shared-v3.ini",
                   "sha256": "{{sha256}}"
                 }
               ],
               "freeze": null,
               "uploads_enabled": true,
               "server_time_utc": "2026-12-01T12:00:00+00:00"
             }
             """;
}
