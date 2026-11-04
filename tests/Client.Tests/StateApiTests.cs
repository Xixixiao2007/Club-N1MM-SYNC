using System.Text.Json;
using ClubN1MM.Client.Api;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// AC5：能拉 <c>GET /api/state</c> 并**正确反序列化**为 <see cref="CompositionState"/>。
///
/// 这里走真 TCP + 真 HTTP/1.1 报文 + 真 <see cref="HttpClient"/>（对端是 <see cref="LoopbackHttpServer"/>）。
/// 返回体是手写的字面 fixture —— 手写才有意义：字段名写错就该红。
/// fixture 本身再由 <c>Fixture_matches_shared_contract_serialization</c> 反向校验：
/// 用 <c>ClubJson.Options</c> 把同一个 <see cref="CompositionState"/> 序列化出来，
/// 与 fixture 逐属性比对，确保 fixture 没偏离 <c>src/Shared/Contracts.cs</c> 的契约。
/// </summary>
[TestClass]
public sealed class StateApiTests
{
    // sha256 用 64 位十六进制（4 段 × 16 字符），与真实服务端一致
    private const string ProgramSha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string DataSha = "1111111111111111111111111111111111111111111111111111111111111111";
    private const string ConfigSha1 = "2222222222222222222222222222222222222222222222222222222222222222";
    private const string ConfigSha2 = "3333333333333333333333333333333333333333333333333333333333333333";

    // 数据包成员的 sha256（C1：files[] 的每一项都带自己的 sha256）
    private const string DataFileSha1 = "4444444444444444444444444444444444444444444444444444444444444444";
    private const string DataFileSha2 = "5555555555555555555555555555555555555555555555555555555555555555";

    private const string ProgramId = "aaaaaaaa-1111-2222-3333-444444444444";
    private const string DataId = "bbbbbbbb-1111-2222-3333-444444444444";
    private const string ConfigId1 = "cccccccc-1111-2222-3333-444444444444";
    private const string ConfigId2 = "dddddddd-1111-2222-3333-444444444444";

    /// <summary>手写的 /api/state 返回体（形状按 src/Shared/Contracts.cs + ClubJson 的 snake_case）。</summary>
    private static readonly string FullStateFixture =
        $$"""
          {
            "program": {
              "package_id": "{{ProgramId}}",
              "version": "1.0.11469",
              "sha256": "{{ProgramSha}}",
              "size": 14000256
            },
            "data": {
              "package_id": "{{DataId}}",
              "version": "2026.11.02",
              "sha256": "{{DataSha}}",
              "size": 4321,
              "files": [
                { "filename": "wl_cty.dat", "sha256": "{{DataFileSha1}}" },
                { "filename": "MASTER.SCP", "sha256": "{{DataFileSha2}}" }
              ]
            },
            "configs": [
              {
                "package_id": "{{ConfigId1}}",
                "version": "v3",
                "name": "club-shared-v3.ini",
                "sha256": "{{ConfigSha1}}"
              },
              {
                "package_id": "{{ConfigId2}}",
                "version": "v2",
                "name": "club-shared-v2.ini",
                "sha256": "{{ConfigSha2}}"
              }
            ],
            "freeze": { "active": true, "until_utc": "2026-11-03T12:00:00+00:00" },
            "uploads_enabled": true,
            "server_time_utc": "2026-11-02T08:30:00+00:00"
          }
          """;

    /// <summary>三份包都还没钉的空状态（T2 的 /state 就可能这样回）。</summary>
    private const string EmptyStateFixture =
        """
        {
          "program": null,
          "data": null,
          "configs": [],
          "freeze": null,
          "uploads_enabled": false,
          "server_time_utc": "2026-11-02T09:00:00+00:00"
        }
        """;

    private static CompositionState ExpectedFullState() => new(
        Program: new PackageRef(Guid.Parse(ProgramId), "1.0.11469", ProgramSha, 14000256),
        Data: new DataPackageRef(
            Guid.Parse(DataId),
            "2026.11.02",
            DataSha,
            4321,
            new[]
            {
                new PackageFileInfo("wl_cty.dat", DataFileSha1),
                new PackageFileInfo("MASTER.SCP", DataFileSha2),
            }),
        Configs: new[]
        {
            new ConfigOption(Guid.Parse(ConfigId1), "v3", "club-shared-v3.ini", ConfigSha1),
            new ConfigOption(Guid.Parse(ConfigId2), "v2", "club-shared-v2.ini", ConfigSha2),
        },
        Freeze: new FreezeStatus(true, DateTimeOffset.Parse("2026-11-03T12:00:00+00:00")),
        UploadsEnabled: true,
        ServerTimeUtc: DateTimeOffset.Parse("2026-11-02T08:30:00+00:00"));

    [TestMethod]
    public void Fixture_matches_shared_contract_serialization()
    {
        // 反向校验：fixture 的形状必须等于 ClubJson 序列化同一个对象的结果，
        // 否则下面几条"反序列化正确"就是在验证一个假契约。
        var serialized = JsonSerializer.Serialize(ExpectedFullState(), ClubJson.Options);

        using var expected = JsonDocument.Parse(serialized);
        using var fixture = JsonDocument.Parse(FullStateFixture);

        AssertSameShape(expected.RootElement, fixture.RootElement, "$");
    }

    [TestMethod]
    public async Task AC5_get_state_deserializes_every_field_of_a_full_composition_state()
    {
        using var server = new LoopbackHttpServer(_ => CannedResponse.Ok(FullStateFixture));
        using var api = new ApiClient(server.BaseAddress, deviceToken: "tok_test");

        var state = await api.GetStateAsync();

        Assert.IsNotNull(state.Program);
        Assert.AreEqual(Guid.Parse(ProgramId), state.Program!.PackageId);
        Assert.AreEqual("1.0.11469", state.Program.Version);
        Assert.AreEqual(ProgramSha, state.Program.Sha256);
        Assert.AreEqual(14000256L, state.Program.Size);

        Assert.IsNotNull(state.Data);
        Assert.AreEqual(Guid.Parse(DataId), state.Data!.PackageId);
        Assert.AreEqual("2026.11.02", state.Data.Version);
        CollectionAssert.AreEqual(
            new[] { new PackageFileInfo("wl_cty.dat", DataFileSha1), new PackageFileInfo("MASTER.SCP", DataFileSha2) },
            state.Data.Files.ToArray(),
            "files[] 必须反序列化成清单，不能丢");

        Assert.AreEqual(2, state.Configs.Count, "configs 是**列表**（D6 客户端可切换），不是单个指针");
        Assert.AreEqual("v3", state.Configs[0].Version);
        Assert.AreEqual("club-shared-v3.ini", state.Configs[0].Name);
        Assert.AreEqual("v2", state.Configs[1].Version);

        Assert.IsNotNull(state.Freeze);
        Assert.IsTrue(state.Freeze!.Active);
        Assert.AreEqual(DateTimeOffset.Parse("2026-11-03T12:00:00+00:00"), state.Freeze.UntilUtc);

        Assert.IsTrue(state.UploadsEnabled);
        Assert.AreEqual(DateTimeOffset.Parse("2026-11-02T08:30:00+00:00"), state.ServerTimeUtc);
        // 注：不整体比较 record —— Configs 是 IReadOnlyList，record 的默认相等是"同一个列表实例"，
        // 跨反序列化必然不等。逐字段断言（上面）才是这条 AC 的证据。
    }

    [TestMethod]
    public async Task AC5_get_state_tolerates_null_program_freeze_and_empty_configs()
    {
        using var server = new LoopbackHttpServer(_ => CannedResponse.Ok(EmptyStateFixture));
        using var api = new ApiClient(server.BaseAddress, deviceToken: "tok_test");

        var state = await api.GetStateAsync();

        Assert.IsNull(state.Program, "program 为 null 是合法状态（还没钉推荐版）");
        Assert.IsNull(state.Data);
        Assert.AreEqual(0, state.Configs.Count);
        Assert.IsNull(state.Freeze);
        Assert.IsFalse(state.UploadsEnabled);
    }

    [TestMethod]
    public async Task AC5_get_state_uses_the_shared_snake_case_json_contract()
    {
        // 换一种命名风格就必须"对不上"：证明客户端真的在用 ClubJson（唯一出处），
        // 而不是碰巧按属性名对上了。
        const string camelCaseBody =
            """
            {
              "program": { "packageId": "aaaaaaaa-1111-2222-3333-444444444444",
                           "version": "1.0.11469", "sha256": "x", "size": 1 },
              "data": null,
              "configs": [],
              "freeze": null,
              "uploadsEnabled": true,
              "serverTimeUtc": "2026-11-02T08:30:00+00:00"
            }
            """;

        using var server = new LoopbackHttpServer(_ => CannedResponse.Ok(camelCaseBody));
        using var api = new ApiClient(server.BaseAddress, deviceToken: "tok_test");

        var state = await api.GetStateAsync();

        // "program" 本身是蛇形，所以对象能建出来；但里面的 camelCase 的 packageId 认不出来
        // → PackageId 落成 Guid.Empty。若某天有人打开 PropertyNameCaseInsensitive，
        // 这里就会变成真 Guid，这条测试会红。
        Assert.IsNotNull(state.Program, "\"program\" 本身与属性名一致，应当能建出对象");
        Assert.AreEqual(Guid.Empty, state.Program!.PackageId, "camelCase 的 packageId 不应被识别");
        Assert.AreEqual("1.0.11469", state.Program.Version, "蛇形的 version 仍应被识别");

        // 顶层 camelCase 字段名一律认不出来 → 落成默认值，不得猜
        Assert.IsFalse(state.UploadsEnabled, "camelCase 的 uploadsEnabled 不应被识别");
        Assert.AreEqual(default, state.ServerTimeUtc, "camelCase 的 serverTimeUtc 不应被识别");
    }

    [TestMethod]
    public async Task AC5_get_state_sends_bearer_token_to_the_right_path()
    {
        using var server = new LoopbackHttpServer(_ => CannedResponse.Ok(EmptyStateFixture));
        using var api = new ApiClient(server.BaseAddress, deviceToken: "tok_abc123XYZ");

        await api.GetStateAsync();

        var request = server.Requests.Single();
        Assert.AreEqual("GET", request.Method);
        Assert.AreEqual("/api/state", request.Target);
        Assert.AreEqual("Bearer tok_abc123XYZ", request.Header("Authorization"), "D11：令牌随请求静默发出");
    }

    [TestMethod]
    public async Task AC5_base_url_with_a_path_prefix_still_hits_api_state()
    {
        // 部署者可能把服务挂在某个路径下（D5：地址/端口由部署者定）→ 客户端要接在 base 路径之后，
        // 而不是把 base 路径丢掉拼成根下的 /api/state。
        using var server = new LoopbackHttpServer(_ => CannedResponse.Ok(EmptyStateFixture));
        using var api = new ApiClient(new Uri(server.BaseAddress, "club"), deviceToken: "tok_test");

        await api.GetStateAsync();

        Assert.AreEqual("/club/api/state", server.Requests.Single().Target);
    }

    [TestMethod]
    public async Task AC5_401_from_server_surfaces_as_api_exception_with_status_code()
    {
        using var server = new LoopbackHttpServer(_ =>
            CannedResponse.Status(401, """{"error":"未认证"}"""));
        using var api = new ApiClient(server.BaseAddress, deviceToken: "tok_revoked");

        var ex = await Assert.ThrowsExceptionAsync<ApiException>(() => api.GetStateAsync());

        Assert.AreEqual(401, (int)ex.StatusCode);
        StringAssert.Contains(ex.Message, "401");
        StringAssert.Contains(ex.ResponseBody, "未认证", "服务端错误正文要带上，便于排障");
    }

    [TestMethod]
    public async Task AC5_malformed_json_is_a_loud_failure_not_a_silent_empty_state()
    {
        using var server = new LoopbackHttpServer(_ => CannedResponse.Ok("<html>not json</html>"));
        using var api = new ApiClient(server.BaseAddress, deviceToken: "tok_test");

        await Assert.ThrowsExceptionAsync<ApiException>(() => api.GetStateAsync());
    }

    [TestMethod]
    public void GetState_without_a_token_fails_fast_instead_of_sending_an_anonymous_request()
    {
        using var api = new ApiClient(new Uri("http://127.0.0.1:9"), deviceToken: null);

        Assert.ThrowsException<InvalidOperationException>(() => api.GetStateAsync().GetAwaiter().GetResult());
    }

    [TestMethod]
    public void Api_client_rejects_relative_or_empty_base_address()
    {
        Assert.ThrowsException<ArgumentException>(() => new ApiClient(new Uri("/api", UriKind.Relative)));
        Assert.ThrowsException<ArgumentException>(() => ApiClient.ParseBaseAddress("   "));
        Assert.ThrowsException<ArgumentException>(() => ApiClient.ParseBaseAddress("ftp://club.example"));
    }

    [TestMethod]
    public void ParseBaseAddress_accepts_http_and_https()
    {
        Assert.AreEqual(new Uri("http://club.example:8080"), ApiClient.ParseBaseAddress("http://club.example:8080"));
        Assert.AreEqual(new Uri("https://club.example"), ApiClient.ParseBaseAddress(" https://club.example/ "));
    }

    // ---------- 结构比对助手（比对 JSON 形状 + 字面值） ----------

    private static void AssertSameShape(JsonElement expected, JsonElement actual, string path)
    {
        Assert.AreEqual(expected.ValueKind, actual.ValueKind, $"{path}: JSON 类型不同");

        switch (expected.ValueKind)
        {
            case JsonValueKind.Object:
            {
                var expectedNames = expected.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
                var actualNames = actual.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
                CollectionAssert.AreEqual(expectedNames, actualNames, $"{path}: 属性名集合不同（fixture 偏离契约）");

                foreach (var property in expected.EnumerateObject())
                {
                    AssertSameShape(property.Value, actual.GetProperty(property.Name), $"{path}.{property.Name}");
                }

                break;
            }

            case JsonValueKind.Array:
            {
                var expectedItems = expected.EnumerateArray().ToArray();
                var actualItems = actual.EnumerateArray().ToArray();
                Assert.AreEqual(expectedItems.Length, actualItems.Length, $"{path}: 数组长度不同");
                for (var i = 0; i < expectedItems.Length; i++)
                {
                    AssertSameShape(expectedItems[i], actualItems[i], $"{path}[{i}]");
                }

                break;
            }

            case JsonValueKind.Null:
                break;

            default:
                Assert.AreEqual(expected.GetRawText(), actual.GetRawText(), $"{path}: 字面值不同");
                break;
        }
    }
}
