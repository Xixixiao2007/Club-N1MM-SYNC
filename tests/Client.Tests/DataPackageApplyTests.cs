using System.Net;
using System.Text;
using ClubN1MM.Client.Api;
using ClubN1MM.Client.Data;
using ClubN1MM.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// C12 —— 客户端消费数据包（cty / MASTER.SCP 落地）的逐 AC 判定
/// （票：<c>tickets/C12-client-data-package.md</c>）。
///
/// <para>对端是<b>真</b> <see cref="LoopbackHttpServer"/>（真 TCP + 真 HTTP/1.1 报文 + 真 <see cref="ApiClient"/>）。
/// 只有 UserDir 定位 / 文件系统 / 时钟是注入的假件 —— 于是"拒绝时一个字节都没动"是可证的。</para>
///
/// <para>落点不是猜的：<c>UserDir\SupportFiles\</c>，证据见 <c>.scratch/evidence/C12-data-landing.md</c>
/// （本机磁盘上的拼写是 <c>master.scp</c> 小写，服务端清单里是 <c>MASTER.SCP</c>）。</para>
///
/// <para>⚠ 铁律：不读真注册表、不碰真实 N1MM 目录、不打外网。</para>
/// </summary>
[TestClass]
public sealed class DataPackageApplyTests
{
    /// <summary>固定时钟：备份名与秒边界、时区无关。</summary>
    private static readonly DateTime FixedNow = new(2026, 12, 1, 12, 0, 0);

    /// <summary>固定时钟对应的备份名后缀（<c>.bak-yyyyMMddHHmmss</c>）。</summary>
    private const string Stamp = "20261201120000";

    /// <summary>
    /// 下载中途文件的后缀：<see cref="ApiClient"/> 先写 <c>&lt;目标&gt;.&lt;guid&gt;.part</c>、校验通过才改名
    /// （`ApiClient.cs:174` / `:319`）。它与落点同目录，所以"不留半个文件"的断言必须看得见它（D4）。
    /// </summary>
    private const string PartialFileSuffix = ".part";

    // 全部是**构造出来的假字节**，绝不取自真实数据文件。
    private const string OldMasterScp = "OLD-MASTER-SCP\r\n";
    private const string OldCty = "OLD-CTY\r\n";
    private const string NewMasterScp = "NEW-MASTER-SCP\r\n# Release 2020.03.02.00\r\n";
    private const string NewCty = "NEW-CTY: 1A\r\n1S\r\n";

    // ---------------------------------------------------------------- AC1

    [TestMethod]
    public async Task AC1_get_data_package_files_returns_manifest_with_sha256()
    {
        using var root = new ConfigTempRoot();
        var packageId = Guid.NewGuid();
        var members = TwoMembers();

        using var server = PackageServer(packageId, masterScpBody: NewMasterScp, ctyBody: NewCty);
        using var api = new ApiClient(server.BaseAddress, "token-c12");

        var files = await api.GetDataPackageFilesAsync(packageId);

        Assert.AreEqual(2, files.Count, "清单应有两个成员");
        Assert.AreEqual("MASTER.SCP", files[0].Filename, "清单顺序应与服务端一致（C1：filename 序 MASTER.SCP → wl_cty.dat）");
        Assert.AreEqual(members[0].Sha256, files[0].Sha256);
        Assert.AreEqual("wl_cty.dat", files[1].Filename);
        Assert.AreEqual(members[1].Sha256, files[1].Sha256);

        Assert.AreEqual(1, server.Requests.Count);
        Assert.AreEqual($"/api/packages/{packageId:D}/files", server.Requests[0].Target);
        Assert.AreEqual("Bearer token-c12", server.Requests[0].Header("Authorization"), "拉清单必须带设备令牌（D11）");
    }

    [TestMethod]
    public async Task AC1_download_package_file_streams_bytes_and_verifies_sha256()
    {
        using var root = new ConfigTempRoot();
        var packageId = Guid.NewGuid();
        var masterSha = Sha(NewMasterScp);
        var destination = root.Combine("master.scp");

        using var server = PackageServer(packageId, masterScpBody: NewMasterScp, ctyBody: NewCty);
        using var api = new ApiClient(server.BaseAddress, "token-c12");

        await api.DownloadPackageFileAsync(packageId, masterSha, destination);

        CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(NewMasterScp), File.ReadAllBytes(destination),
            "落盘字节必须与服务器正文一致");
        Assert.AreEqual($"/api/packages/{packageId:D}/files/{masterSha}", server.Requests[0].Target,
            "成员字节走 /files/{sha256}，不是 /download");
        Assert.AreEqual("Bearer token-c12", server.Requests[0].Header("Authorization"));
        Assert.AreEqual(0, Directory.GetFiles(root.Root, "*.part").Length, "成功路径不得残留临时文件");
    }

    [TestMethod]
    public async Task AC1_download_package_file_rejects_checksum_mismatch_before_touching_destination()
    {
        using var root = new ConfigTempRoot();
        var packageId = Guid.NewGuid();
        // 模拟"服务端声明 sha X、却送达 Y 字节"：URL 按声明的 sha 提供，正文是另一份内容
        var declaredSha = Sha(NewMasterScp + "; tampered\r\n");
        var destination = root.Combine("master.scp");

        using var server = PackageServer(packageId, masterScpBody: NewMasterScp, ctyBody: NewCty, tamperMasterScpSha: true);
        using var api = new ApiClient(server.BaseAddress, "token-c12");

        await Assert.ThrowsExceptionAsync<DataPackageChecksumException>(
            () => api.DownloadPackageFileAsync(packageId, declaredSha, destination));

        Assert.IsFalse(File.Exists(destination), "校验不过的字节绝不许出现在目标路径上");
        Assert.AreEqual(0, Directory.GetFiles(root.Root, "*.part").Length, "临时文件必须被清理");
    }

    // ---------------------------------------------------------------- AC3 / AC4（C20 / D6 取消）

    [TestMethod]
    public async Task AC3_download_wraps_body_stage_cancellation_into_api_exception()
    {
        // D6 的一半（契约）：取消是**正常失败**，不是崩溃 —— 但只有"调用方令牌取消"才该原样上抛。
        // 非调用方原因的取消（HttpClient.Timeout 到点、连接中断）在**收完响应头之后**被发现时，
        // 旧实现只包了"发请求/收响应头"那一段，正文阶段的取消裸奔穿出 → 违反
        // "永不抛应用失败式异常"，上层也没法把它当一次正常失败来清理。
        using var root = new ConfigTempRoot();
        var packageId = Guid.NewGuid();
        var destination = root.Combine("master.scp");
        var members = TwoMembers();
        var sha = members[0].Sha256;

        using var api = new ApiClient(
            new Uri("http://127.0.0.1:1/"), "token-c12",
            new HttpClient(new BodyCancelHandler(packageId, ManifestJson(members), members[0].Sha256, NewMasterScp, cancelOnSha: sha)));

        var ex = await Assert.ThrowsExceptionAsync<ApiException>(
            () => api.DownloadPackageFileAsync(packageId, sha, destination));

        Assert.IsTrue(ex.InnerException is OperationCanceledException,
            $"原始取消必须留在 InnerException 里（不吞证据），实得 {ex.InnerException?.GetType().Name ?? "<null>"}");
        Assert.IsFalse(File.Exists(destination), "取消不是「落盘成功」");
        Assert.AreEqual(0, Directory.GetFiles(root.Root, "*.part").Length, "取消路径同样不许留中途文件");
    }

    [TestMethod]
    public async Task AC3_caller_cancellation_still_propagates_unchanged()
    {
        // 反向守卫：D6 的包装**不许**把调用方主动取消（关窗/退出）也包成 ApiException ——
        // 那会把"用户关掉了程序"变成一条"下载失败"告警（C11 起就以原样上抛为准）。
        using var root = new ConfigTempRoot();
        var packageId = Guid.NewGuid();
        var destination = root.Combine("master.scp");
        var members = TwoMembers();
        var sha = members[0].Sha256;

        using var cts = new CancellationTokenSource();

        using var api = new ApiClient(
            new Uri("http://127.0.0.1:1/"), "token-c12",
            new HttpClient(new BodyCancelHandler(
                packageId, ManifestJson(members), members[0].Sha256, NewMasterScp,
                cancelOnSha: sha,
                // 取消发生在**正文读到一半**，不是调用前：这样抛出的取消必然来自正文相位，
                // 于是这条用例证的是正文相位那条 `when (cancellationToken.IsCancellationRequested)`
                // （调用前就取消的话，异常可能来自收响应头相位，就分不清是哪一条 filter 生效了）。
                beforeBodyThrow: cts.Cancel)));

        Assert.IsFalse(cts.IsCancellationRequested, "前置现场：调用前令牌必须**未**取消");

        Exception? caught = null;
        try
        {
            await api.DownloadPackageFileAsync(packageId, sha, destination, cts.Token);
        }
        catch (Exception ex)
        {
            caught = ex;
        }

        Assert.IsTrue(cts.IsCancellationRequested, "前置现场：正文阶段真的触发过一次取消（否则这条用例测的是别的路）");
        Assert.IsNotNull(caught, "调用方令牌已取消：必须抛出取消，不许当成功");
        Assert.IsTrue(caught is OperationCanceledException,
            $"调用方取消必须原样上抛，实得 {caught.GetType().Name}（D6 的包装把它吞了）");
    }

    [TestMethod]
    public async Task AC4_service_reports_failed_download_when_body_cancel_is_not_the_callers()
    {
        // D6 的另一半（症状）：非调用方取消发生在**第 2 个成员**的正文阶段。
        // 第 1 个成员已经下好、在 SupportFiles 里留了一个 *.staged。旧实现让 TaskCanceledException
        // 直接穿出 ApplyAsync（服务层只在"我们的令牌已取消"时捕获）→ CleanupStaged 根本不执行
        // → 目录里永远躺着一个 *.staged，而调用方看到的是一个未捕获异常。
        using var root = new ConfigTempRoot();
        var layout = DataLayout.Create(root, withExistingFiles: true);
        var packageId = Guid.NewGuid();
        var members = TwoMembers();
        var beforeMaster = File.ReadAllBytes(layout.MasterScpPath);
        var beforeCty = File.ReadAllBytes(layout.CtyPath);

        using var api = new ApiClient(
            new Uri("http://127.0.0.1:1/"), "token-c12",
            new HttpClient(new BodyCancelHandler(
                packageId, ManifestJson(members), members[0].Sha256, NewMasterScp, cancelOnSha: members[1].Sha256)));

        var service = BuildService(api, layout.UserDirectory);

        // 契约：**不许抛**。取消是正常失败，服务层必须看见它并把结局说清楚。
        var outcome = await service.ApplyAsync(Package(packageId));

        Assert.AreEqual(DataPackageApplyStatus.FailedDownload, outcome.Status, outcome.Message);
        Assert.AreEqual(0, JunkFiles(layout.SupportFiles).Length,
            "非调用方取消也必须走 CleanupStaged：目录里不许留 *.staged / *.part（"
            + string.Join("、", JunkFiles(layout.SupportFiles)) + "）");
        CollectionAssert.AreEqual(beforeMaster, File.ReadAllBytes(layout.MasterScpPath), "落点文件一字未动");
        CollectionAssert.AreEqual(beforeCty, File.ReadAllBytes(layout.CtyPath), "落点文件一字未动");
        Assert.AreEqual(0, BackupFiles(layout.SupportFiles).Length, "还没走到替换阶段，不该有备份");
        Assert.AreEqual(0, outcome.Files.Count, "一个文件都没落地");
    }

    // ---------------------------------------------------------------- AC1（C17 / D23）

    [TestMethod]
    public void AC1_refused_empty_package_is_not_applied_and_stays_distinct_from_applied()
    {
        // D23：空包**不是**"已应用"。IsApplied 的语义是"本机已与该包一致"，而空包时磁盘一个字节都没写
        // —— 照样返回 true 会让 UI / `--check` 显示"已是最新"。这一条把两个结局分开钉住。
        var applied = new DataPackageApplyOutcome(
            DataPackageApplyStatus.Applied, "数据包已落地", Guid.NewGuid(), "v2020.03", @"C:\N1MM", [], TimeSpan.Zero);
        var empty = new DataPackageApplyOutcome(
            DataPackageApplyStatus.RefusedEmptyPackage, "成员清单为空", Guid.NewGuid(), "v2020.03", @"C:\N1MM", [], TimeSpan.Zero);

        Assert.AreNotEqual(applied.Status, empty.Status, "空包必须有自己的一格，不许复用 Applied（D23）");
        Assert.IsTrue(applied.IsApplied, "Applied 仍然是『本机与该包一致』");
        Assert.IsFalse(empty.IsApplied, "空包没有写入任何字节，不能算『已应用』（D23 的唯一理由）");
    }

    // ---------------------------------------------------------------- AC2

    [TestMethod]
    public async Task AC2_apply_lands_both_whitelisted_files_and_reports_applied()
    {
        using var root = new ConfigTempRoot();
        var layout = DataLayout.Create(root, withExistingFiles: true);
        var packageId = Guid.NewGuid();

        using var server = PackageServer(packageId, masterScpBody: NewMasterScp, ctyBody: NewCty);
        using var api = new ApiClient(server.BaseAddress, "token-c12");
        var service = BuildService(api, layout.UserDirectory);

        var outcome = await service.ApplyAsync(Package(packageId));

        Assert.AreEqual(DataPackageApplyStatus.Applied, outcome.Status, outcome.Message);
        Assert.IsTrue(outcome.IsApplied);
        Assert.AreEqual(2, outcome.Files.Count);
        StringAssert.Contains(outcome.Message, "master.scp", outcome.Message);

        Assert.AreEqual(NewMasterScp, File.ReadAllText(layout.MasterScpPath), "MASTER.SCP 必须被换成新字节");
        Assert.AreEqual(NewCty, File.ReadAllText(layout.CtyPath), "wl_cty.dat 必须被换成新字节");
        Assert.AreEqual(0, JunkFiles(layout.SupportFiles).Length, "成功路径不得残留暂存文件");
    }

    [TestMethod]
    public async Task AC2_apply_refuses_when_user_dir_is_not_installed()
    {
        using var root = new ConfigTempRoot();
        var missingUserDir = root.Combine("no-n1mm-here"); // 刻意不创建
        var packageId = Guid.NewGuid();

        using var server = PackageServer(packageId, masterScpBody: NewMasterScp, ctyBody: NewCty);
        using var api = new ApiClient(server.BaseAddress, "token-c12");

        // RejectMutations：服务层只要敢动一次磁盘，测试就会炸（不是"返回失败"，是抛出）
        var files = new TrackingDataFileSystem { RejectMutations = true };
        var service = new DataPackageApplyService(api, ConfigLocators.For(missingUserDir), files, () => FixedNow);

        var outcome = await service.ApplyAsync(Package(packageId));

        Assert.AreEqual(DataPackageApplyStatus.RefusedNotInstalled, outcome.Status, outcome.Message);
        Assert.AreEqual(0, server.Requests.Count, "没装 N1MM 就不该发任何 HTTP（连清单都不拉）");
        Assert.AreEqual(0, files.Mutations.Count, "拒绝时不得有任何建目录/替换/删除");
        Assert.IsFalse(Directory.Exists(missingUserDir), "拒绝时不得创建用户目录");
    }

    [TestMethod]
    public async Task AC2_apply_maps_manifest_failure_to_failed_download()
    {
        using var root = new ConfigTempRoot();
        var layout = DataLayout.Create(root, withExistingFiles: true);
        var packageId = Guid.NewGuid();

        // /files 500：清单都拉不到，落点文件必须一个字节都不动
        using var server = new LoopbackHttpServer(_ => CannedResponse.Status(500, "{\"error\":\"清单不可用\"}"));
        using var api = new ApiClient(server.BaseAddress, "token-c12");
        var service = BuildService(api, layout.UserDirectory);

        var outcome = await service.ApplyAsync(Package(packageId));

        Assert.AreEqual(DataPackageApplyStatus.FailedDownload, outcome.Status, outcome.Message);
        Assert.AreEqual(OldMasterScp, File.ReadAllText(layout.MasterScpPath), "落点文件不得被改动");
        Assert.AreEqual(OldCty, File.ReadAllText(layout.CtyPath), "落点文件不得被改动");
        Assert.AreEqual(0, JunkFiles(layout.SupportFiles).Length, "失败路径不得留下半个文件");
        Assert.AreEqual(0, BackupFiles(layout.SupportFiles).Length, "失败路径不该产生备份");
    }

    [TestMethod]
    public void AC2_junk_files_helper_covers_staged_and_part_suffixes()
    {
        // D4：落地过程可能留下**两**种半成品 —— 服务层自己建的暂存位 `*.staged`，以及 ApiClient 下载中途建的
        // `*.part`（ApiClient.cs:174/319，与落点同目录）。"不留半个文件"的断言只认前者时，
        // 若 ApiClient 那道兜底被改掉，三条用例会**全绿**而目录里多了个 `.part`。
        // 这条用例直接钉住助手本身：它是 D4 唯一的机械抓手（生产代码里没有第二个消费者）。
        using var root = new ConfigTempRoot();
        var supportFiles = root.Combine("supportfiles-junk-probe");
        Directory.CreateDirectory(supportFiles);
        const string Guidish = "0123456789abcdef0123456789abcdef";
        File.WriteAllText(Path.Combine(supportFiles, "master.scp." + Guidish + ".staged"), "staged-leftover");
        File.WriteAllText(Path.Combine(supportFiles, "wl_cty.dat." + Guidish + ".part"), "partial-leftover");
        File.WriteAllText(Path.Combine(supportFiles, "master.scp"), "landed"); // 落点本身不是垃圾

        var names = JunkFiles(supportFiles).Select(Path.GetFileName).ToArray();

        Assert.AreEqual(2, names.Length, "暂存位与下载中途位都必须算垃圾文件：" + string.Join("、", names));
        CollectionAssert.Contains(names, "master.scp." + Guidish + ".staged");
        CollectionAssert.Contains(names, "wl_cty.dat." + Guidish + ".part");
        CollectionAssert.DoesNotContain(names, "master.scp", "真正的落点文件绝不能被当成垃圾文件");
    }

    // ---------------------------------------------------------------- AC3

    [TestMethod]
    public async Task AC3_unknown_filename_is_refused_without_touching_disk()
    {
        using var root = new ConfigTempRoot();
        var layout = DataLayout.Create(root, withExistingFiles: true);
        var packageId = Guid.NewGuid();

        // 上传通道可以塞任意文件名进来：不在白名单 = 整包拒绝，一个成员都不许下
        using var server = PackageServer(
            packageId,
            masterScpBody: NewMasterScp,
            ctyBody: NewCty,
            extraFilename: "evil.dll",
            extraBody: "MZ-not-really");
        using var api = new ApiClient(server.BaseAddress, "token-c12");
        var service = BuildService(api, layout.UserDirectory);

        var outcome = await service.ApplyAsync(Package(packageId));

        Assert.AreEqual(DataPackageApplyStatus.RefusedUnknownFile, outcome.Status, outcome.Message);
        StringAssert.Contains(outcome.Message, "未知数据文件", outcome.Message);
        StringAssert.Contains(outcome.Message, "evil.dll", outcome.Message);
        Assert.AreEqual(1, server.Requests.Count, "只许拉清单；未知文件名必须在下载任何成员之前就被挡住");
        Assert.AreEqual(OldMasterScp, File.ReadAllText(layout.MasterScpPath), "落点文件不得被改动");
        Assert.IsFalse(File.Exists(Path.Combine(layout.UserDirectory, "evil.dll")), "白名单外的文件绝不许落进用户目录");
        Assert.IsFalse(File.Exists(Path.Combine(layout.SupportFiles, "evil.dll")), "白名单外的文件绝不许落进 SupportFiles");
    }

    [TestMethod]
    public void AC3_landing_map_is_data_not_guessing()
    {
        // 落点表就是事实（证据：.scratch/evidence/C12-data-landing.md）
        Assert.AreEqual("SupportFiles", N1mmDataFileLanding.SupportFilesFolder);
        Assert.AreEqual(2, N1mmDataFileLanding.All.Count, "白名单只有这两个文件");

        Assert.IsTrue(N1mmDataFileLanding.TryResolve("MASTER.SCP", out var scp));
        Assert.AreEqual("master.scp", scp.LandingFilename, "本机磁盘上的拼写是小写 master.scp（第零步取证）");
        Assert.AreEqual("SupportFiles", scp.LandingFolder);

        Assert.IsTrue(N1mmDataFileLanding.TryResolve("wl_cty.dat", out var cty));
        Assert.AreEqual("wl_cty.dat", cty.LandingFilename);
        Assert.AreEqual("SupportFiles", cty.LandingFolder);

        var userDir = Path.Combine(Path.GetTempPath(), "c12-map-only");
        StringAssert.EndsWith(N1mmDataFileLanding.PathFor(userDir, scp),
            Path.Combine("SupportFiles", "master.scp"), "落点必须是 <UserDir>\\SupportFiles\\master.scp");
        StringAssert.EndsWith(N1mmDataFileLanding.PathFor(userDir, cty),
            Path.Combine("SupportFiles", "wl_cty.dat"));

        // 白名单之外一律拒绝（含大小写不改变结论这一点）
        Assert.IsFalse(N1mmDataFileLanding.TryResolve("evil.dll", out _));
        Assert.IsFalse(N1mmDataFileLanding.TryResolve("master.scp.bak-20261201120000", out _));
        Assert.IsFalse(N1mmDataFileLanding.TryResolve("", out _));
        Assert.IsFalse(N1mmDataFileLanding.TryResolve(null, out _));

        // 不变量：表里所有条目同属一个目录（服务层据此只建一次目录，也据此取 plan[0] 的目录）
        Assert.IsTrue(N1mmDataFileLanding.All.All(f => f.LandingFolder == N1mmDataFileLanding.SupportFilesFolder),
            "所有白名单条目都必须落在 SupportFiles 下；要改这条先改服务层的目录创建逻辑");
    }

    [TestMethod]
    public async Task AC2_apply_with_an_empty_manifest_touches_nothing()
    {
        using var root = new ConfigTempRoot();
        var layout = DataLayout.Create(root, withExistingFiles: true);
        var packageId = Guid.NewGuid();

        // kind=data 却没有成员行 = 服务端登记不一致（C1 的残留风险 2）。
        // 决定：什么都不做，也不假装"已落地"——消息里明说清单为空。
        using var server = new LoopbackHttpServer(request => request.Target == $"/api/packages/{packageId:D}/files"
            ? CannedResponse.Ok("[]")
            : CannedResponse.Status(404, "{\"error\":\"not found\"}"));
        using var api = new ApiClient(server.BaseAddress, "token-c12");

        var files = new TrackingDataFileSystem { RejectMutations = true };
        var service = new DataPackageApplyService(api, ConfigLocators.For(layout.UserDirectory), files, () => FixedNow);

        var outcome = await service.ApplyAsync(Package(packageId));

        Assert.AreEqual(DataPackageApplyStatus.RefusedEmptyPackage, outcome.Status, outcome.Message);
        StringAssert.Contains(outcome.Message, "清单为空", outcome.Message);
        Assert.IsFalse(outcome.IsApplied, "空清单什么都没碰，所以它不是『已应用』（C17 / D23）");
        Assert.AreEqual(0, outcome.Files.Count);
        Assert.AreEqual(0, files.Mutations.Count, "空清单不该建目录、不该动任何文件");
        Assert.AreEqual(1, server.Requests.Count, "只拉清单，不许下载任何成员");
        Assert.AreEqual(OldMasterScp, File.ReadAllText(layout.MasterScpPath), "落点文件不得被改动");
    }

    [TestMethod]
    public async Task AC2_refused_empty_package_creates_no_target_directory()
    {
        // AC2 的"不建目标目录"要有**目录本来不存在**的现场才判得出来：上面那条用例的布局里
        // SupportFiles 是预先建好的，它证明不了"这次没有新建"。所以这里只建 UserDir、不建 SupportFiles。
        using var root = new ConfigTempRoot();
        var userDirectory = root.Combine("userdir-no-supportfiles");
        Directory.CreateDirectory(userDirectory); // 有 UserDir（= 已装），但 SupportFiles 不存在
        var supportFiles = Path.Combine(userDirectory, N1mmDataFileLanding.SupportFilesFolder);
        var packageId = Guid.NewGuid();

        using var server = new LoopbackHttpServer(request => request.Target == $"/api/packages/{packageId:D}/files"
            ? CannedResponse.Ok("[]")
            : CannedResponse.Status(404, "{\"error\":\"not found\"}"));
        using var api = new ApiClient(server.BaseAddress, "token-c12");

        var files = new TrackingDataFileSystem { RejectMutations = true };
        var service = new DataPackageApplyService(api, ConfigLocators.For(userDirectory), files, () => FixedNow);

        var outcome = await service.ApplyAsync(Package(packageId));

        Assert.AreEqual(DataPackageApplyStatus.RefusedEmptyPackage, outcome.Status, outcome.Message);
        Assert.IsFalse(outcome.IsApplied, "空包不是『已应用』（D23）");
        Assert.IsFalse(Directory.Exists(supportFiles), "零成员时不得创建落点目录");
        Assert.AreEqual(0, files.Mutations.Count, "零成员时不得有任何建目录/替换/删除");
        Assert.AreEqual(1, server.Requests.Count, "只拉清单；零成员时一个成员都不许下载");
        Assert.AreEqual(0, outcome.Files.Count);
        StringAssert.Contains(outcome.Message, "清单为空", outcome.Message);
    }

    [TestMethod]
    public async Task AC3_whitelist_accepts_server_casing_variants()
    {
        // N1MM 自己的文档两种大小写都写（WL_CTY.DAT / Master.scp）；Windows 也不敏感。
        Assert.IsTrue(N1mmDataFileLanding.TryResolve("master.scp", out _), "小写形态必须认");
        Assert.IsTrue(N1mmDataFileLanding.TryResolve("WL_CTY.DAT", out _), "全大写形态必须认");
        Assert.IsTrue(N1mmDataFileLanding.TryResolve(" Master.Scp ", out _), "两侧空白不该改变结论");

        // 端到端：服务端发小写 master.scp，落盘后磁盘上仍只有既有拼写的那一个文件（不改用户文件名）
        using var root = new ConfigTempRoot();
        var layout = DataLayout.Create(root, withExistingFiles: true);
        var packageId = Guid.NewGuid();

        using var server = PackageServer(packageId, masterScpBody: NewMasterScp, ctyBody: NewCty);
        using var api = new ApiClient(server.BaseAddress, "token-c12");
        var service = BuildService(api, layout.UserDirectory);

        var outcome = await service.ApplyAsync(Package(packageId));

        Assert.AreEqual(DataPackageApplyStatus.Applied, outcome.Status, outcome.Message);
        var names = Directory.GetFiles(layout.SupportFiles).Select(Path.GetFileName).ToArray();
        CollectionAssert.Contains(names, "master.scp", "磁盘既有拼写必须保留");
        CollectionAssert.DoesNotContain(names, "MASTER.SCP", "不得把 master.scp 改名成 MASTER.SCP");
    }

    [TestMethod]
    public async Task AC3_duplicate_member_with_same_target_and_sha_lands_once()
    {
        // D5：白名单按 OrdinalIgnoreCase 接受 `MASTER.SCP`，所以清单里再来一条 `master.scp` 也合法 ——
        // 两条解析到**同一个**落点。不去重时两条都落：同一秒、同一个 backupPath → File.Copy 撞名 →
        // FailedWrite 的**确定性假失败**，而文件其实已被第一条更新。
        // 口径（已拍）：sha 相同 = 同一份字节 → 保留清单里第一条，只落一次且 Applied。
        using var root = new ConfigTempRoot();
        var layout = DataLayout.Create(root, withExistingFiles: true);
        var packageId = Guid.NewGuid();

        using var server = PackageServer(
            packageId, masterScpBody: NewMasterScp, ctyBody: NewCty, duplicateMasterScpWithOtherCasing: true);
        using var api = new ApiClient(server.BaseAddress, "token-c12");
        var service = BuildService(api, layout.UserDirectory);

        var outcome = await service.ApplyAsync(Package(packageId));

        Assert.AreEqual(DataPackageApplyStatus.Applied, outcome.Status, outcome.Message);
        Assert.AreEqual(2, outcome.Files.Count, "同一落点只许落一次：结果里应是 master.scp + wl_cty.dat 两条");
        Assert.AreEqual("MASTER.SCP", outcome.Files[0].ServerFilename, "保序：留下清单里**第一条**出现的成员");
        StringAssert.EndsWith(outcome.Files[0].LandingPath, "master.scp", "重复成员的落点仍是同一个文件");
        Assert.AreEqual(NewMasterScp, File.ReadAllText(layout.MasterScpPath));
        Assert.AreEqual(NewCty, File.ReadAllText(layout.CtyPath));
        StringAssert.Contains(outcome.Message, "跳过 1 条重复成员",
            "被去重跳过的条数必须出现在消息里，否则运维看到\"清单 3 条、结果 2 个文件\"时没有线索：" + outcome.Message);
        Assert.AreEqual(1, Directory.GetFiles(layout.SupportFiles, "master.scp" + DataPackageApplyService.BackupInfix + "*").Length,
            "重复成员不许再备一份（同一秒的同名备份正是假失败的来源）");
        Assert.AreEqual(0, JunkFiles(layout.SupportFiles).Length, "成功路径不得残留暂存/临时文件");
        Assert.AreEqual(3, server.Requests.Count,
            "清单 1 次 + 两个**不同**成员各 1 次；被去重掉的那条不许再下载");
    }

    [TestMethod]
    public async Task AC3_duplicate_member_with_same_target_and_conflicting_sha_refuses_the_whole_package()
    {
        // D5 的另一半：同一落点两条、声明了**不同**的 sha256 = 清单自相矛盾（不知道该以哪份字节为准）。
        // 口径（已拍）：整包拒绝 `FailedDownload`，且**不写盘** —— 去重排在落点目录创建之前，
        // 所以连目录都不建、一个成员都不下载、既有文件一字未动。
        using var root = new ConfigTempRoot();
        var layout = DataLayout.Create(root, withExistingFiles: true);
        var packageId = Guid.NewGuid();
        var beforeNames = Directory.GetFiles(layout.SupportFiles).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        using var server = PackageServer(
            packageId, masterScpBody: NewMasterScp, ctyBody: NewCty,
            duplicateMasterScpWithOtherCasing: true, duplicateMasterScpConflictsOnSha: true);
        using var api = new ApiClient(server.BaseAddress, "token-c12");
        // RejectMutations：服务层只要敢动一次磁盘（建目录 / 替换 / 删除），测试就**炸**（不是返回失败）。
        // 于是"拒绝点排在落点目录创建之前"从注释变成机器证据 —— 否则把去重块挪到 ④ 之后，这条用例照样绿。
        var files = new TrackingDataFileSystem { RejectMutations = true };
        var service = BuildService(api, layout.UserDirectory, files);

        var outcome = await service.ApplyAsync(Package(packageId));

        Assert.AreEqual(DataPackageApplyStatus.FailedDownload, outcome.Status, outcome.Message);
        Assert.AreEqual(0, files.Mutations.Count, "整包拒绝必须一次磁盘变更都没有：" + string.Join("、", files.Mutations));
        StringAssert.Contains(outcome.Message, "MASTER.SCP", outcome.Message);
        StringAssert.Contains(outcome.Message, "master.scp", outcome.Message);
        Assert.AreEqual(0, outcome.Files.Count);
        Assert.AreEqual(1, server.Requests.Count, "只许拉清单；冲突必须在下载任何成员之前被挡住");
        Assert.AreEqual(OldMasterScp, File.ReadAllText(layout.MasterScpPath), "整包拒绝时落点文件必须逐字节不变");
        Assert.AreEqual(OldCty, File.ReadAllText(layout.CtyPath), "另一个落点也不得被改动");
        Assert.AreEqual(0, BackupFiles(layout.SupportFiles).Length, "拒绝时不得产生任何备份");
        CollectionAssert.AreEqual(beforeNames, Directory.GetFiles(layout.SupportFiles).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray(),
            "拒绝时目录里不许凭空多出任何文件（落点 / 备份 / 垃圾都不行）");
    }

    [TestMethod]
    public async Task AC3_duplicate_member_conflict_creates_no_target_directory()
    {
        // 与上一条互补：那条的 SupportFiles 是**预先建好**的，它证明不了"这次没有新建"。
        // 这里只建 UserDir、不建 SupportFiles —— 落点目录本来不存在，`!Directory.Exists` 才是判据
        // （同 `AC2_refused_empty_package_creates_no_target_directory` 的先例：同一句注释要有对应的现场）。
        using var root = new ConfigTempRoot();
        var userDirectory = root.Combine("userdir-no-supportfiles");
        Directory.CreateDirectory(userDirectory); // 有 UserDir（= 已装），但 SupportFiles 不存在
        var supportFiles = Path.Combine(userDirectory, N1mmDataFileLanding.SupportFilesFolder);
        var packageId = Guid.NewGuid();

        using var server = PackageServer(
            packageId, masterScpBody: NewMasterScp, ctyBody: NewCty,
            duplicateMasterScpWithOtherCasing: true, duplicateMasterScpConflictsOnSha: true);
        using var api = new ApiClient(server.BaseAddress, "token-c12");
        var files = new TrackingDataFileSystem { RejectMutations = true };
        var service = BuildService(api, userDirectory, files);

        var outcome = await service.ApplyAsync(Package(packageId));

        Assert.AreEqual(DataPackageApplyStatus.FailedDownload, outcome.Status, outcome.Message);
        Assert.IsFalse(Directory.Exists(supportFiles), "清单自相矛盾时不得创建落点目录");
        Assert.AreEqual(0, files.Mutations.Count, "拒绝时不得有任何建目录/替换/删除");
        Assert.AreEqual(1, server.Requests.Count, "只拉清单；冲突必须挡在下载任何成员之前");
        Assert.AreEqual(0, outcome.Files.Count);
    }

    // ---------------------------------------------------------------- AC4

    [TestMethod]
    public async Task AC4_checksum_mismatch_leaves_target_file_byte_identical()
    {
        using var root = new ConfigTempRoot();
        var layout = DataLayout.Create(root, withExistingFiles: true);
        var packageId = Guid.NewGuid();
        var before = File.ReadAllBytes(layout.MasterScpPath);

        // 清单声明的 sha 与实际送达的字节不一致
        using var server = PackageServer(packageId, masterScpBody: NewMasterScp, ctyBody: NewCty, tamperMasterScpSha: true);
        using var api = new ApiClient(server.BaseAddress, "token-c12");
        var service = BuildService(api, layout.UserDirectory);

        var outcome = await service.ApplyAsync(Package(packageId));

        Assert.AreEqual(DataPackageApplyStatus.FailedChecksum, outcome.Status, outcome.Message);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(layout.MasterScpPath), "校验失败时落点文件必须逐字节不变");
        Assert.AreEqual(OldCty, File.ReadAllText(layout.CtyPath), "另一个落点也不得被改动（两阶段：先全下再全替）");
        Assert.AreEqual(0, JunkFiles(layout.SupportFiles).Length, "校验失败必须丢弃暂存文件");
        Assert.AreEqual(0, BackupFiles(layout.SupportFiles).Length, "校验失败不该产生备份");
    }

    [TestMethod]
    public async Task AC4_second_member_checksum_failure_leaves_the_first_byte_identical()
    {
        using var root = new ConfigTempRoot();
        var layout = DataLayout.Create(root, withExistingFiles: true);
        var packageId = Guid.NewGuid();

        // 篡改**第二个**成员（清单序：MASTER.SCP 在前、wl_cty.dat 在后）。
        // 这条用例是"两阶段"的证伪器：若实现改成"边下边替"，第一个成员此刻已被替换，
        // 下面的 master.scp 断言就会红。只篡改第一个成员的用例抓不到这件事（那时还什么都没替换）。
        using var server = PackageServer(packageId, masterScpBody: NewMasterScp, ctyBody: NewCty, tamperCtySha: true);
        using var api = new ApiClient(server.BaseAddress, "token-c12");
        var service = BuildService(api, layout.UserDirectory);

        var outcome = await service.ApplyAsync(Package(packageId));

        Assert.AreEqual(DataPackageApplyStatus.FailedChecksum, outcome.Status, outcome.Message);
        Assert.AreEqual(OldMasterScp, File.ReadAllText(layout.MasterScpPath),
            "两阶段：第二个成员校验失败时，第一个成员必须还没被替换");
        Assert.AreEqual(OldCty, File.ReadAllText(layout.CtyPath), "落点文件必须逐字节不变");
        Assert.AreEqual(0, JunkFiles(layout.SupportFiles).Length, "两份暂存文件都必须被清掉");
        Assert.AreEqual(0, BackupFiles(layout.SupportFiles).Length, "校验失败不该产生任何备份");
    }

    // ---------------------------------------------------------------- AC5

    [TestMethod]
    public async Task AC5_replace_backs_up_the_old_file_with_a_timestamped_name()
    {
        using var root = new ConfigTempRoot();
        var layout = DataLayout.Create(root, withExistingFiles: true);
        var packageId = Guid.NewGuid();

        using var server = PackageServer(packageId, masterScpBody: NewMasterScp, ctyBody: NewCty);
        using var api = new ApiClient(server.BaseAddress, "token-c12");
        var service = BuildService(api, layout.UserDirectory);

        var outcome = await service.ApplyAsync(Package(packageId));

        Assert.AreEqual(DataPackageApplyStatus.Applied, outcome.Status, outcome.Message);

        var expectedBackup = layout.MasterScpPath + DataPackageApplyService.BackupInfix + Stamp;
        Assert.IsTrue(File.Exists(expectedBackup), "备份名必须是 <文件名>.bak-yyyyMMddHHmmss：" + expectedBackup);
        Assert.AreEqual(OldMasterScp, File.ReadAllText(expectedBackup), "备份必须是替换前的完整内容");
        Assert.AreEqual(OldCty, File.ReadAllText(layout.CtyPath + DataPackageApplyService.BackupInfix + Stamp),
            "两份文件都要备份");

        // 逐文件结果里带上备份路径（调用方据此告诉用户"旧文件在哪"）
        Assert.IsTrue(outcome.Files.All(f => f.BackupPath is not null && File.Exists(f.BackupPath)),
            "每个成功替换的文件都应报告它的备份路径");
    }

    [TestMethod]
    public async Task AC5_backup_name_collision_fails_loudly_and_keeps_the_existing_backup()
    {
        using var root = new ConfigTempRoot();
        var layout = DataLayout.Create(root, withExistingFiles: true);
        var packageId = Guid.NewGuid();

        // 同一秒内已经有一份备份占着名字：绝不覆盖它（AC5「重名响亮失败」）
        var occupied = layout.MasterScpPath + DataPackageApplyService.BackupInfix + Stamp;
        const string ExistingBackupBytes = "EXISTING-BACKUP-MUST-SURVIVE\r\n";
        File.WriteAllText(occupied, ExistingBackupBytes);
        var beforeLanding = File.ReadAllBytes(layout.MasterScpPath);

        using var server = PackageServer(packageId, masterScpBody: NewMasterScp, ctyBody: NewCty);
        using var api = new ApiClient(server.BaseAddress, "token-c12");
        var service = BuildService(api, layout.UserDirectory);

        var outcome = await service.ApplyAsync(Package(packageId));

        Assert.AreEqual(DataPackageApplyStatus.FailedWrite, outcome.Status, outcome.Message);
        Assert.AreEqual(ExistingBackupBytes, File.ReadAllText(occupied), "既有备份必须原样保留，绝不被覆盖");
        CollectionAssert.AreEqual(beforeLanding, File.ReadAllBytes(layout.MasterScpPath), "替换失败时落点文件不得被改动");
        StringAssert.Contains(outcome.Message, "备份", outcome.Message);
        Assert.AreEqual(0, JunkFiles(layout.SupportFiles).Length, "失败路径不得残留暂存文件");
    }

    // ---------------------------------------------------------------- AC1（D2 首次落地）

    [TestMethod]
    public async Task AC1_first_landing_has_no_backup()
    {
        // D2：**新机器 / 用户删过数据文件** —— 落点文件根本不存在，这条分支此前没有任何用例走过。
        // 若有人把"旧文件存在才备份"改成"总是算备份路径"，`File.Copy` 会对不存在的来源抛
        // FileNotFoundException（CopyFileW 的 ERROR_FILE_NOT_FOUND）→ 每次首次落地都 FailedWrite，
        // 而**其余 294 条用例全绿**：这是安全网上的洞，不是"将来再说"的风格问题。
        using var root = new ConfigTempRoot();
        var layout = DataLayout.Create(root, withExistingFiles: false);
        var packageId = Guid.NewGuid();

        using var server = PackageServer(packageId, masterScpBody: NewMasterScp, ctyBody: NewCty);
        using var api = new ApiClient(server.BaseAddress, "token-c12");
        var service = BuildService(api, layout.UserDirectory);

        Assert.IsFalse(File.Exists(layout.MasterScpPath), "前置现场：落点文件必须本来不存在（否则这条用例测的是别的路）");

        var outcome = await service.ApplyAsync(Package(packageId));

        Assert.AreEqual(DataPackageApplyStatus.Applied, outcome.Status, outcome.Message);
        Assert.AreEqual(2, outcome.Files.Count);
        Assert.AreEqual(NewMasterScp, File.ReadAllText(layout.MasterScpPath), "首次落地必须写进新字节");
        Assert.AreEqual(NewCty, File.ReadAllText(layout.CtyPath));
        Assert.IsTrue(outcome.Files.All(f => f.BackupPath is null),
            "没有旧内容可备 → 每条结果都必须报 BackupPath == null（不是\"备份文件恰好不存在\"）："
            + string.Join("、", outcome.Files.Select(f => f.BackupPath ?? "<null>")));
        Assert.AreEqual(0, BackupFiles(layout.SupportFiles).Length, "首次落地不得凭空造出 *.bak-*");
        Assert.AreEqual(0, JunkFiles(layout.SupportFiles).Length, "成功路径不得残留暂存/临时文件");
    }

    // ---------------------------------------------------------------- AC6

    [TestMethod]
    public async Task AC6_write_failure_leaves_no_partial_file_and_no_backup()
    {
        using var root = new ConfigTempRoot();
        var layout = DataLayout.Create(root, withExistingFiles: true);
        var packageId = Guid.NewGuid();
        var before = File.ReadAllBytes(layout.MasterScpPath);

        using var server = PackageServer(packageId, masterScpBody: NewMasterScp, ctyBody: NewCty);
        using var api = new ApiClient(server.BaseAddress, "token-c12");

        // 替换步骤注入 IO 异常（磁盘满/被占用/权限）
        var files = new TrackingDataFileSystem { FailOnReplace = true };
        var service = new DataPackageApplyService(api, ConfigLocators.For(layout.UserDirectory), files, () => FixedNow);

        var outcome = await service.ApplyAsync(Package(packageId));

        Assert.AreEqual(DataPackageApplyStatus.FailedWrite, outcome.Status, outcome.Message);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(layout.MasterScpPath), "写失败时落点文件必须不变");
        Assert.AreEqual(0, JunkFiles(layout.SupportFiles).Length, "写失败必须清掉两份暂存文件");
        Assert.AreEqual(0, BackupFiles(layout.SupportFiles).Length, "替换没成功就不该留备份垃圾");
        Assert.IsTrue(files.Mutations.Any(m => m.StartsWith("replace:", StringComparison.Ordinal)),
            "替换确实被调用过（否则这条用例证明不了任何事）");
    }

    // ---------------------------------------------------------------- AC7

    [TestMethod]
    public void AC7_outcome_vocabulary_is_pinned()
    {
        // AC7 = AC1–AC6 各有具名用例覆盖（见本文件上方逐节）；这一条把**结局词汇**钉成契约：
        // 改名/删值会红，因为 UI 与 --check 会按这些值分支（与 ConfigApplyStatus 同纪律）。
        //
        // C17 / D23：加了 RefusedEmptyPackage（"空包不是已应用"）。这是一次**产品契约变更**，
        // 不是机械修改 —— 所以这条用例同步更新，且只增加这一个值（既有六个一字未动）。
        var expected = new[]
        {
            "Applied",
            "RefusedNotInstalled",
            "RefusedUnknownFile",
            "RefusedEmptyPackage",
            "FailedDownload",
            "FailedChecksum",
            "FailedWrite",
        };

        CollectionAssert.AreEquivalent(expected, Enum.GetNames<DataPackageApplyStatus>(),
            "AC2 的五个 + AC3 的拒绝（RefusedUnknownFile）+ C17/D23 的空包拒绝（RefusedEmptyPackage）就是全部结局");
    }

    // ---------------------------------------------------------------- helpers

    private static DataPackageApplyService BuildService(ApiClient api, string userDirectory, IDataFileSystem? files = null)
        => new(api, ConfigLocators.For(userDirectory), files ?? PhysicalDataFileSystem.Instance, () => FixedNow);

    private static DataPackageRef Package(Guid packageId)
        => new(packageId, "v2020.03", "<unit-digest-not-used-by-the-service>", Size: 0, Files: TwoMembers());

    private static PackageFileInfo[] TwoMembers()
        => [new PackageFileInfo("MASTER.SCP", Sha(NewMasterScp)), new PackageFileInfo("wl_cty.dat", Sha(NewCty))];

    private static string Sha(string text) => TestPackages.Sha256(Encoding.UTF8.GetBytes(text));

    /// <summary>
    /// "垃圾文件" = 落地过程可能留在落点目录里的半成品，**两种**都算：
    /// 服务层自己建的暂存位（<c>*.staged</c>）与 <see cref="ApiClient"/> 下载中途建的中途位（<c>*.part</c>，D4）。
    /// </summary>
    private static string[] JunkFiles(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return
        [
            .. Directory.GetFiles(directory, "*" + DataPackageApplyService.StagedFileSuffix),
            .. Directory.GetFiles(directory, "*" + PartialFileSuffix),
        ];
    }

    private static string[] BackupFiles(string directory)
        => Directory.Exists(directory)
            ? Directory.GetFiles(directory, "*" + DataPackageApplyService.BackupInfix + "*")
            : [];

    /// <summary>
    /// 回环服务器：<c>/files</c> 给清单，<c>/files/{sha256}</c> 给成员字节。
    ///
    /// <para>为什么用 <c>CannedResponse.Ok(text)</c> 发字节：这个共用回环服务器只发字符串体，
    /// 而 <c>InstallerPackageCacheTests</c> / <c>ConfigApplyTests</c> 早已用它发二进制（ASCII 往返）；
    /// 下载端只看字节不看 Content-Type。照既有先例，比为一票改共用测试件更小。</para>
    /// </summary>
    private static LoopbackHttpServer PackageServer(
        Guid packageId,
        string masterScpBody,
        string ctyBody,
        string? extraFilename = null,
        string? extraBody = null,
        bool tamperMasterScpSha = false,
        bool tamperCtySha = false,
        bool duplicateMasterScpWithOtherCasing = false,
        bool duplicateMasterScpConflictsOnSha = false)
    {
        var members = new List<(string Filename, string Sha, string Body)>
        {
            ("MASTER.SCP", Sha(tamperMasterScpSha ? masterScpBody + "; tampered\r\n" : masterScpBody), masterScpBody),
            ("wl_cty.dat", Sha(tamperCtySha ? ctyBody + "; tampered\r\n" : ctyBody), ctyBody),
        };

        if (extraFilename is not null)
        {
            members.Add((extraFilename, Sha(extraBody ?? string.Empty), extraBody ?? string.Empty));
        }

        if (duplicateMasterScpWithOtherCasing)
        {
            // D5：白名单大小写不敏感 → 再登记一条仅大小写不同的 `master.scp`，落点是同一个文件。
            // 冲突模式让它的 sha 也不同（= 清单自相矛盾的那一半）。
            var duplicateBody = duplicateMasterScpConflictsOnSha ? masterScpBody + "; conflicting\r\n" : masterScpBody;
            members.Add(("master.scp", Sha(duplicateBody), duplicateBody));
        }

        var manifest = "[" + string.Join(",", members.Select(m =>
            $$"""{ "filename": "{{m.Filename}}", "sha256": "{{m.Sha}}" }""")) + "]";

        return new LoopbackHttpServer(request =>
        {
            if (request.Target == $"/api/packages/{packageId:D}/files")
            {
                return CannedResponse.Ok(manifest);
            }

            foreach (var member in members)
            {
                if (request.Target == $"/api/packages/{packageId:D}/files/{member.Sha}")
                {
                    return CannedResponse.Ok(member.Body);
                }
            }

            return CannedResponse.Status(404, "{\"error\":\"not found\"}");
        });
    }

    /// <summary>把成员清单编成 <c>/files</c> 的 JSON（C1 的结构化形状：filename + sha256）。</summary>
    private static string ManifestJson(IEnumerable<PackageFileInfo> members)
        => "[" + string.Join(",", members.Select(m =>
            $$"""{ "filename": "{{m.Filename}}", "sha256": "{{m.Sha256}}" }""")) + "]";
}

/// <summary>一套临时"用户目录 + SupportFiles"布局（全部落在 <see cref="ConfigTempRoot"/> 下）。</summary>
internal sealed class DataLayout
{
    private DataLayout(string userDirectory)
    {
        UserDirectory = userDirectory;
    }

    public string UserDirectory { get; }

    public string SupportFiles => Path.Combine(UserDirectory, N1mmDataFileLanding.SupportFilesFolder);

    public string MasterScpPath => Path.Combine(SupportFiles, "master.scp");

    public string CtyPath => Path.Combine(SupportFiles, "wl_cty.dat");

    /// <summary>造出与本机真机同形状的目录：<c>SupportFiles\master.scp</c> + <c>wl_cty.dat</c>。</summary>
    public static DataLayout Create(ConfigTempRoot root, bool withExistingFiles)
    {
        var userDirectory = root.Combine("userdir");
        var layout = new DataLayout(userDirectory);
        Directory.CreateDirectory(layout.SupportFiles);

        if (withExistingFiles)
        {
            // 用**构造出来的假字节**，不粘贴真实数据文件内容
            File.WriteAllText(layout.MasterScpPath, "OLD-MASTER-SCP\r\n", new UTF8Encoding(false));
            File.WriteAllText(layout.CtyPath, "OLD-CTY\r\n", new UTF8Encoding(false));
        }

        return layout;
    }
}

/// <summary>
/// 包真文件系统的装饰器：记录每次变更、或直接拒绝、或在替换步骤抛 <see cref="IOException"/>。
///
/// <para><see cref="RejectMutations"/> 抛 <see cref="InvalidOperationException"/>（不是 IO 异常）——
/// 服务层不吞它，于是"拒绝时偷偷建了目录"会**炸在测试里**，而不是被当成正常失败路径。</para>
/// </summary>
internal sealed class TrackingDataFileSystem : IDataFileSystem
{
    private readonly IDataFileSystem _inner;

    public TrackingDataFileSystem(IDataFileSystem? inner = null)
        => _inner = inner ?? PhysicalDataFileSystem.Instance;

    /// <summary>任何变更都直接抛（用来证明"一次都没动磁盘"）。</summary>
    public bool RejectMutations { get; init; }

    /// <summary>替换/备份时抛 IO 异常（AC6 失败注入）。</summary>
    public bool FailOnReplace { get; init; }

    /// <summary>所有"变更"调用的轨迹（读不记）。</summary>
    public List<string> Mutations { get; } = [];

    public bool FileExists(string path) => _inner.FileExists(path);

    public string? ResolveExistingPath(string directory, string fileName)
        => _inner.ResolveExistingPath(directory, fileName);

    public void EnsureDirectory(string path)
    {
        Mutations.Add("ensure:" + path);
        RejectIfRequested("ensure", path);
        _inner.EnsureDirectory(path);
    }

    public void Replace(string sourcePath, string destinationPath, string? backupPath)
    {
        Mutations.Add("replace:" + sourcePath + " -> " + destinationPath
                      + (backupPath is null ? string.Empty : " (backup " + backupPath + ")"));
        RejectIfRequested("replace", destinationPath);
        if (FailOnReplace)
        {
            throw new IOException("模拟：替换失败");
        }

        _inner.Replace(sourcePath, destinationPath, backupPath);
    }

    public void Delete(string path)
    {
        Mutations.Add("delete:" + path);
        RejectIfRequested("delete", path);
        _inner.Delete(path);
    }

    private void RejectIfRequested(string operation, string path)
    {
        if (RejectMutations)
        {
            throw new InvalidOperationException($"测试拒绝任何文件变更（{operation} {path}）");
        }
    }
}

/// <summary>
/// 注入用的 HTTP handler：清单与"好"成员正常回字节，指定的那个成员**正文读到一半抛取消**（C20 / D6）。
///
/// <para>为什么用 handler 而不是 <see cref="LoopbackHttpServer"/>：那个回环服务器只能整份发完正文，
/// 没法在"收完响应头之后、正文还没读完"这个精确相位上中断 —— 而 D6 说的正是这个相位。
/// handler 让"非调用方原因的取消"变成确定性输入，不靠时序、不靠睡眠。</para>
/// </summary>
internal sealed class BodyCancelHandler : HttpMessageHandler
{
    private readonly Guid _packageId;
    private readonly string _manifest;
    private readonly string _okSha;
    private readonly string _okBody;
    private readonly string _cancelOnSha;
    private readonly Action? _beforeBodyThrow;

    public BodyCancelHandler(
        Guid packageId,
        string manifest,
        string okSha,
        string okBody,
        string cancelOnSha,
        Action? beforeBodyThrow = null)
    {
        _packageId = packageId;
        _manifest = manifest;
        _okSha = okSha;
        _okBody = okBody;
        _cancelOnSha = cancelOnSha;
        _beforeBodyThrow = beforeBodyThrow;
    }

    /// <summary>请求轨迹（目标路径），便于断言"下到第几个成员就停了"。</summary>
    public List<string> Targets { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var target = request.RequestUri!.AbsolutePath;
        Targets.Add(target);

        if (target == $"/api/packages/{_packageId:D}/files")
        {
            return Task.FromResult(Json(_manifest));
        }

        if (target == $"/api/packages/{_packageId:D}/files/{_cancelOnSha}")
        {
            // 响应头照常给出（200），正文流第一次 Read 就抛 —— 于是取消发生在**收完响应头之后**。
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new CancelOnReadStream(_beforeBodyThrow)),
            });
        }

        if (target == $"/api/packages/{_packageId:D}/files/{_okSha}")
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_okBody, Encoding.UTF8),
            });
        }

        return Task.FromResult(Json("{\"error\":\"not found\"}", HttpStatusCode.NotFound));
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}

/// <summary>
/// 第一次 <c>Read</c> 就抛 <see cref="TaskCanceledException"/> 的流。
///
/// <para>它代表 "HttpClient.Timeout 到点 / 连接中断" 这类**不是调用方令牌引起**的取消 ——
/// <see cref="TaskCanceledException"/> 就是 <c>HttpClient</c> 在这种情况下抛出的类型
/// （<c>OperationCanceledException</c> 的子类）。</para>
/// </summary>
internal sealed class CancelOnReadStream : Stream
{
    private readonly Action? _beforeThrow;

    /// <param name="beforeThrow">
    /// 抛之前先做什么。传 <c>cts.Cancel</c> 就能造出"**读正文时**才取消"的现场 ——
    /// 与"调用前令牌就已取消"不同，它证明的是**正文相位**的调用方取消 filter（C20 / D6）。
    /// </param>
    public CancelOnReadStream(Action? beforeThrow = null) => _beforeThrow = beforeThrow;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => throw Cancelled();

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => Task.FromException<int>(Cancelled());

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        => ValueTask.FromException<int>(Cancelled());

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private TaskCanceledException Cancelled()
    {
        _beforeThrow?.Invoke();
        return new TaskCanceledException("模拟：正文读到一半被取消（不是调用方令牌引起的，D6）");
    }
}
