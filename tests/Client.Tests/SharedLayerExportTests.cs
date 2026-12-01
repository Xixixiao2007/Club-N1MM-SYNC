using System.Text;
using ClubN1MM.Client.Config;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// C13 —— 共享层导出的逐 AC 判定（票：<c>tickets/C13-shared-layer-export.md</c>）。
///
/// <para>本票的病：管理员导出的共享层要**分发给全体成员**，而本机 ini 里的
/// <c>[Other] Score Reporting Password</c> 与全部个人键都可能被一起传出去。
/// 所以这里的断言不是"删了几个键"，而是"**传出去的那份**天然不含个人项与凭据"。</para>
///
/// <para>⚠ 铁律：本文件所有值都是**构造出来的假值**，绝不粘贴真实 ini 内容、绝不用真密码、
/// 绝不读真注册表（定位器注入固定目录）。</para>
/// </summary>
[TestClass]
public sealed class SharedLayerExportTests
{
    // ---------------------------------------------------------------- fixtures

    /// <summary>凭据值：AC3 要求它**一个字节都不许**出现在输出里（连失败信息都不打印它）。</summary>
    private const string CredentialValue = "SEKRET-123";

    /// <summary>凭据键名：AC3 要求它同样不许出现在输出字节里。</summary>
    private const string CredentialKey = "Score Reporting Password";

    /// <summary>个人项的呼号值（刻意与本机 Windows 用户名不同，理由见 <see cref="LocalIni"/>）。</summary>
    private const string PersonalOperatorValue = "FAKE-OP-9";

    /// <summary>个人项里一段机器路径值的特征片段（AC3 用）。</summary>
    private const string PersonalRecentContestFragment = "a.s3db";

    private static string Join(params string[] lines) => string.Join("\r\n", lines) + "\r\n";

    /// <summary>
    /// 本机 ini（构造样本，CRLF）。覆盖四类落点：
    /// 个人项（呼号/串口/界面/机器足迹）、凭据、以及必须原样留下的共享项。
    ///
    /// <para>呼号刻意用 <see cref="PersonalOperatorValue"/> 而不是本机 Windows 用户名：
    /// AC3 要断言"消息里没有键值"，而消息里**合法**带着输出文件的绝对路径
    /// （<c>C:\Users\&lt;用户名&gt;\AppData\Local\Temp\…</c>）—— 两者撞了会让断言变成噪音。
    /// 这一条是写用例时实测踩到的（第一版用了本机用户名，红在"路径里必然含它"）。</para>
    /// </summary>
    private static string LocalIni() => Join(
        "; C13 synthetic local ini (every value here is fake)",
        "[EntryWindow]",
        "Operator=" + PersonalOperatorValue,
        "LastFocused=123",
        "",
        "[Configurer]",
        "Contest Type = DX-CLUB",
        "RecentContest 1=C:\\Users\\someone\\Documents\\N1MM Logger+\\a.s3db",
        "",
        "[ApplicationColors]",
        "CQColor=111",
        "[Port1]",
        "ComPortNum1=3",
        "[Other]",
        CredentialKey + "=" + CredentialValue,
        "LastVersionExecuted=1.0.11469.0",
        "API String=WaveOut");

    /// <summary>
    /// 期望的共享层：**手写**（不按算法重算 —— 重算只证明代码等于自己）。
    /// 被删的行：<c>Operator</c>（个人）<c>RecentContest 1</c>（个人）
    /// <c>[ApplicationColors]</c>+<c>CQColor</c>、<c>[Port1]</c>+<c>ComPortNum1</c>、
    /// <c>[Other]</c>+三个键（凭据与机器足迹/音频）。
    /// 空行是**未被剥离的内容**，按 AC4 原样保留 —— 于是段头删掉后剩下连续空行，这是两条 AC 的合成后果。
    /// </summary>
    private static string ExpectedSharedIni() => Join(
        "; C13 synthetic local ini (every value here is fake)",
        "[EntryWindow]",
        "LastFocused=123",
        "",
        "[Configurer]",
        "Contest Type = DX-CLUB",
        "");

    // ---------------------------------------------------------------- AC1

    [TestMethod]
    public void AC1_export_reports_kept_and_stripped_counts()
    {
        using var root = new ConfigTempRoot();
        var source = WriteSource(root, LocalIni());
        var target = root.Combine("shared.ini");

        var result = Exporter().Export(source, target);

        Assert.AreEqual(SharedLayerExportStatus.Exported, result.Status, result.Message);
        Assert.AreEqual(SharedLayerExportReason.Exported, result.Reason, result.Message);
        Assert.AreEqual(2, result.KeptKeys, "保留：LastFocused、Contest Type —— " + result.Message);
        Assert.AreEqual(7, result.StrippedKeys, "剥离：Operator/RecentContest 1/CQColor/ComPortNum1/凭据/LastVersionExecuted/API String —— " + result.Message);
        CollectionAssert.AreEqual(
            new[] { "ApplicationColors", "Port1", "Other" },
            result.RemovedSections.ToArray(),
            "键全被剥离的三个段头应被记下（AC5）");
        Assert.IsTrue(result.IsExported);
        Assert.IsTrue(File.Exists(target));
    }

    [TestMethod]
    public void AC1_refuses_when_source_ini_is_missing()
    {
        using var root = new ConfigTempRoot();
        var source = root.Combine("does-not-exist.ini");
        var target = root.Combine("shared.ini");

        var result = Exporter().Export(source, target);

        Assert.AreEqual(SharedLayerExportStatus.RefusedNotReadable, result.Status, result.Message);
        Assert.AreEqual(SharedLayerExportReason.SourceMissing, result.Reason, result.Message);
        Assert.IsFalse(File.Exists(target), "拒绝时不该产出任何文件");
        Assert.AreEqual(0, result.KeptKeys);
        Assert.AreEqual(0, result.StrippedKeys);
    }

    [TestMethod]
    public void AC1_refuses_when_source_is_not_utf8()
    {
        using var root = new ConfigTempRoot();
        var source = root.Combine("gbk.ini");
        // 0xFF 在 UTF-8 里永远非法：读的时候必须响亮失败，而不是替换成 U+FFFD 再写出去
        File.WriteAllBytes(source, [(byte)'[', (byte)'A', (byte)']', (byte)'\r', (byte)'\n', 0xFF, 0xFE]);
        var target = root.Combine("shared.ini");

        var result = Exporter().Export(source, target);

        Assert.AreEqual(SharedLayerExportStatus.RefusedNotReadable, result.Status, result.Message);
        Assert.AreEqual(SharedLayerExportReason.SourceUnreadable, result.Reason, result.Message);
        Assert.IsFalse(File.Exists(target), "读不成就不该产出任何文件");
    }

    [TestMethod]
    public void AC1_returns_failed_write_when_output_directory_is_missing()
    {
        using var root = new ConfigTempRoot();
        var source = WriteSource(root, LocalIni());
        var target = Path.Combine(root.Combine("no-such-directory"), "shared.ini");

        var result = Exporter().Export(source, target);

        Assert.AreEqual(SharedLayerExportStatus.FailedWrite, result.Status, result.Message);
        Assert.AreEqual(SharedLayerExportReason.WriteFailed, result.Reason, result.Message);
        Assert.IsFalse(File.Exists(target));
    }

    [TestMethod]
    public void AC1_write_failure_cleans_up_temporary_file()
    {
        using var root = new ConfigTempRoot();
        var source = WriteSource(root, LocalIni());
        var target = root.Combine("shared.ini");
        var fileSystem = new TrackingConfigFileSystem { FailOnReplace = true };

        var result = new SharedLayerExporter(fileSystem).Export(source, target);

        Assert.AreEqual(SharedLayerExportStatus.FailedWrite, result.Status, result.Message);
        Assert.IsFalse(File.Exists(target), "失败路径不得留下半份输出");
        Assert.AreEqual(
            0,
            Directory.GetFiles(root.Root, "*" + SharedLayerExporter.TemporaryFileSuffix).Length,
            "失败路径必须清掉临时文件");
    }

    [TestMethod]
    public void AC1_key_value_lines_before_any_section_are_kept_and_counted()
    {
        // 段头之前出现 `=` 的行：IniDocument 会判成 KeyValue 但 Section 为 null（问不了白名单）。
        // 它既不能被剥离，也**必须计入 KeptKeys** —— 否则 KEPT+STRIPPED 与源键数对不上，
        // 证据里那句"计数自洽"就成了假的（审查 NOTE-3）。
        using var root = new ConfigTempRoot();
        var sourceText = Join("StrayKey=1", "[EntryWindow]", "LastFocused=123");
        var source = WriteSource(root, sourceText);
        var target = root.Combine("shared.ini");

        var result = Exporter().Export(source, target);

        Assert.AreEqual(SharedLayerExportStatus.Exported, result.Status, result.Message);
        Assert.AreEqual(2, result.KeptKeys, "StrayKey 与 LastFocused 都算保留：" + result.Message);
        Assert.AreEqual(0, result.StrippedKeys, result.Message);
        Assert.AreEqual(sourceText, File.ReadAllText(target), "无段可问 → 原样保留");
    }

    // ---------------------------------------------------------------- AC2

    [TestMethod]
    public void AC2_every_whitelist_rule_strips_its_own_witness_key()
    {
        // "单一事实来源"的**结构性**证据（审查 NOTE-2）：为白名单**每一条规则**构造一个必然命中它的
        // witness（把模式里的 `*` 换成一个字符），全部塞进同一份 ini → 导出后必须一个不剩。
        // 白名单明天加一条规则，这条用例自动覆盖它；而"手抄一份期望名单"的做法不会。
        var witnesses = new HashSet<(string Section, string Key)>();
        var bySection = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var sectionOrder = new List<string>();

        foreach (var rule in N1mmIniWhitelist.Rules)
        {
            var section = rule.SectionPattern.Replace("*", "Z", StringComparison.Ordinal);
            var key = rule.KeyPattern.Replace("*", "Z", StringComparison.Ordinal);
            if (!witnesses.Add((section, key)))
            {
                continue;
            }

            if (!bySection.TryGetValue(section, out var keys))
            {
                keys = [];
                bySection[section] = keys;
                sectionOrder.Add(section);
            }

            keys.Add(key);
        }

        var lines = new List<string>();
        foreach (var section in sectionOrder)
        {
            lines.Add("[" + section + "]");
            lines.AddRange(bySection[section].Select(key => key + "=1"));
            lines.Add(string.Empty);
        }

        using var root = new ConfigTempRoot();
        var source = WriteSource(root, Join(lines.ToArray()));
        var target = root.Combine("shared.ini");

        var result = Exporter().Export(source, target);

        Assert.AreEqual(SharedLayerExportStatus.Exported, result.Status, result.Message);
        Assert.AreEqual(0, result.KeptKeys, "每条规则都被自己的 witness 命中，不该有键留下：" + result.Message);
        Assert.AreEqual(witnesses.Count, result.StrippedKeys, "剥离数应等于 witness 数：" + result.Message);

        var text = File.ReadAllText(target);
        Assert.IsFalse(text.Contains('[', StringComparison.Ordinal), "所有段都空了 → 段头全删（AC5）");
        foreach (var (section, key) in witnesses)
        {
            Assert.IsFalse(
                text.Contains(key, StringComparison.OrdinalIgnoreCase),
                $"规则 witness [{section}] {key} 没被剥离：白名单与导出判据脱钩了");
        }
    }

    [TestMethod]
    public void AC2_every_key_present_iff_not_personal_nor_credential()
    {
        using var root = new ConfigTempRoot();
        var source = WriteSource(root, LocalIni());
        var target = root.Combine("shared.ini");

        var result = Exporter().Export(source, target);
        Assert.AreEqual(SharedLayerExportStatus.Exported, result.Status, result.Message);

        var sourceKeys = KeysOf(File.ReadAllText(source));
        var sharedKeys = KeysOf(File.ReadAllText(target));

        foreach (var (section, key) in sourceKeys)
        {
            // 判据就写在票面 AC2 上：个人项 **或** 凭据 → 一律不写入
            var mustBeStripped = N1mmIniWhitelist.IsPersonal(section, key)
                                 || N1mmIniWhitelist.IsCredential(section, key);
            var isPresent = sharedKeys.Contains((section, key));

            Assert.AreEqual(!mustBeStripped, isPresent,
                $"键 [{section}] {key} 的去留与白名单判据不符（mustBeStripped={mustBeStripped}）");
        }

        Assert.AreEqual(0, sharedKeys.Count(k => !sourceKeys.Contains(k)), "输出里不许出现源没有的键");
    }

    [TestMethod]
    public void AC2_strip_decision_follows_whitelist_by_construction()
    {
        // 没有第二份黑名单的**结构性**证据：同一批键在"白名单查得个人"时被剥离，
        // 逐键对拍（而不是比对一张手抄名单）。白名单将来扩一条，这里自动跟随。
        using var root = new ConfigTempRoot();
        var text = Join(
            "[Winkey]",
            "Winkey UsePot=1",
            "[Multi User]",
            "MultiOp Mode=Single",
            "[RTC]",
            "UTC Offset=8");
        var source = WriteSource(root, text);
        var target = root.Combine("shared.ini");

        var result = Exporter().Export(source, target);

        Assert.AreEqual(SharedLayerExportStatus.Exported, result.Status, result.Message);
        var sharedKeys = KeysOf(File.ReadAllText(target));

        // 前提核对（不手抄名单，直接问白名单）：Winkey 整段归个人层；
        // MultiOp Mode / UTC Offset **不归** —— C8 的反例清单早就钉住了这两条不许被误吞。
        Assert.IsTrue(N1mmIniWhitelist.IsPersonal("Winkey", "Winkey UsePot"), "前提：Winkey 整段归个人层");
        Assert.IsFalse(N1mmIniWhitelist.IsPersonal("Multi User", "MultiOp Mode"), "前提：MultiOp Mode 仍归共享层");
        Assert.IsFalse(N1mmIniWhitelist.IsPersonal("RTC", "UTC Offset"), "前提：UTC Offset 仍归共享层");

        Assert.AreEqual(2, result.KeptKeys, result.Message);
        Assert.AreEqual(1, result.StrippedKeys, result.Message);
        Assert.AreEqual(2, sharedKeys.Count, "留下的键数应与 KeptKeys 一致");
        Assert.IsTrue(sharedKeys.Contains(("Multi User", "MultiOp Mode")), "白名单没圈中的键必须留在共享层");
        Assert.IsTrue(sharedKeys.Contains(("RTC", "UTC Offset")), "白名单没圈中的键必须留在共享层");
        Assert.IsFalse(File.ReadAllText(target).Contains("[Winkey]", StringComparison.Ordinal), "AC5：空段头也要删");
    }

    // ---------------------------------------------------------------- AC3

    [TestMethod]
    public void AC3_credential_key_name_and_value_absent_from_written_bytes()
    {
        using var root = new ConfigTempRoot();
        var source = WriteSource(root, LocalIni());
        var target = root.Combine("shared.ini");

        var result = Exporter().Export(source, target);
        Assert.AreEqual(SharedLayerExportStatus.Exported, result.Status, result.Message);

        var bytes = File.ReadAllBytes(target);
        Assert.IsFalse(Contains(bytes, Encoding.UTF8.GetBytes(CredentialValue)),
            "输出字节里不得出现凭据值（值本身不打印）");
        Assert.IsFalse(Contains(bytes, Encoding.UTF8.GetBytes(CredentialKey)),
            "输出字节里连凭据键名都不许出现");
        Assert.IsFalse(Contains(bytes, Encoding.UTF8.GetBytes("LastVersionExecuted")),
            "机器足迹键也不许出现");
    }

    [TestMethod]
    public void AC3_message_never_contains_key_values()
    {
        using var root = new ConfigTempRoot();
        var source = WriteSource(root, LocalIni());
        var target = root.Combine("shared.ini");
        var logged = new List<string>();

        var result = new SharedLayerExporter(PhysicalConfigFileSystem.Instance, logged.Add)
            .Export(source, target);

        Assert.AreEqual(SharedLayerExportStatus.Exported, result.Status, result.Message);
        var haystack = result.Message + "|" + result.Describe() + "|" + string.Join("|", logged);
        Assert.IsFalse(haystack.Contains(CredentialValue, StringComparison.Ordinal),
            "结论/日志里不得出现凭据值（值本身不打印）");
        Assert.IsFalse(haystack.Contains(PersonalOperatorValue, StringComparison.Ordinal),
            "也不得出现个人项的键值（呼号）");
        Assert.IsFalse(haystack.Contains(PersonalRecentContestFragment, StringComparison.Ordinal),
            "也不得出现个人项里的机器路径");
    }

    // ---------------------------------------------------------------- AC4

    [TestMethod]
    public void AC4_kept_content_is_byte_identical_to_source()
    {
        using var root = new ConfigTempRoot();
        var sourceText = LocalIni();
        var source = WriteSource(root, sourceText);
        var target = root.Combine("shared.ini");

        var result = Exporter().Export(source, target);
        Assert.AreEqual(SharedLayerExportStatus.Exported, result.Status, result.Message);

        var expected = ExpectedSharedIni();
        var actual = File.ReadAllText(target);

        // 先按文本比（失败信息可读），再按字节比（"逐字节不变"这句 AC 的原话）
        Assert.AreEqual(expected, actual, "保留内容的段序/键序/注释/空行/`=` 两侧空格必须原样");
        CollectionAssert.AreEqual(
            Encoding.UTF8.GetBytes(expected),
            File.ReadAllBytes(target),
            "AC4 要求的是**字节**不变，不只是文本相等");
    }

    [TestMethod]
    public void AC4_preserves_crlf_line_endings()
    {
        using var root = new ConfigTempRoot();
        var source = WriteSource(root, LocalIni());
        var target = root.Combine("shared.ini");

        Exporter().Export(source, target);

        var text = File.ReadAllText(target);
        StringAssert.Contains(text, "LastFocused=123\r\n", "CRLF 必须原样沿用");
        Assert.IsFalse(text.Replace("\r\n", string.Empty, StringComparison.Ordinal).Contains('\n'),
            "不得混入 LF");
    }

    [TestMethod]
    public void AC4_preserves_keyless_section_and_comments_verbatim()
    {
        using var root = new ConfigTempRoot();
        var sourceText = Join(
            "; keep me (comment)",
            "[EntryWindow]",
            "LastFocused=123",
            "[StaleSection]",
            "; no keys here, only this comment");
        var source = WriteSource(root, sourceText);
        var target = root.Combine("shared.ini");

        var result = Exporter().Export(source, target);

        Assert.AreEqual(SharedLayerExportStatus.Exported, result.Status, result.Message);
        Assert.AreEqual(sourceText, File.ReadAllText(target), "一条都不该被删：这里没有个人项、也没有凭据");
        Assert.AreEqual(1, result.KeptKeys, result.Message);
        Assert.AreEqual(0, result.StrippedKeys, result.Message);
    }

    // ---------------------------------------------------------------- AC5

    [TestMethod]
    public void AC5_removes_section_header_when_all_its_keys_are_stripped()
    {
        using var root = new ConfigTempRoot();
        var source = WriteSource(root, LocalIni());
        var target = root.Combine("shared.ini");

        var result = Exporter().Export(source, target);
        Assert.AreEqual(SharedLayerExportStatus.Exported, result.Status, result.Message);

        var text = File.ReadAllText(target);
        Assert.IsFalse(text.Contains("[ApplicationColors]", StringComparison.Ordinal), "AC5：不留空段");
        Assert.IsFalse(text.Contains("[Port1]", StringComparison.Ordinal), "AC5：不留空段");
        Assert.IsFalse(text.Contains("[Other]", StringComparison.Ordinal), "AC5：不留空段");
        Assert.IsTrue(text.Contains("[EntryWindow]", StringComparison.Ordinal), "有键留下的段头必须留");
    }

    [TestMethod]
    public void AC5_keeps_section_header_when_at_least_one_key_survives()
    {
        using var root = new ConfigTempRoot();
        var source = WriteSource(root, LocalIni());
        var target = root.Combine("shared.ini");

        Exporter().Export(source, target);

        var text = File.ReadAllText(target);
        Assert.IsTrue(text.Contains("[Configurer]", StringComparison.Ordinal),
            "Configurer 还剩 Contest Type，段头不许删");
        StringAssert.Contains(text, "Contest Type = DX-CLUB", "`=` 两侧空格原样保留");
    }

    [TestMethod]
    public void AC5_keeps_keyless_section_verbatim()
    {
        // 字面读法：AC5 说的是"段内**键**全被剥离时"。一个键都没有的段不属于该条 ——
        // 删掉它就是删了**从未被剥离**的内容，与 AC4 冲突。所以段头原样保留。
        using var root = new ConfigTempRoot();
        var sourceText = Join(
            "[StaleSection]",
            "; nobody uses this section any more");
        var source = WriteSource(root, sourceText);
        var target = root.Combine("shared.ini");

        var result = Exporter().Export(source, target);

        Assert.AreEqual(SharedLayerExportStatus.Exported, result.Status, result.Message);
        Assert.AreEqual(sourceText, File.ReadAllText(target));
        Assert.AreEqual(0, result.RemovedSections.Count);
        Assert.AreEqual(0, result.KeptKeys);
        Assert.AreEqual(0, result.StrippedKeys);
    }

    // ---------------------------------------------------------------- AC6

    [TestMethod]
    public void AC6_refuses_when_output_exists_and_leaves_it_untouched()
    {
        using var root = new ConfigTempRoot();
        var source = WriteSource(root, LocalIni());
        var target = root.Combine("shared.ini");
        var originalBytes = Encoding.UTF8.GetBytes("; ORIGINAL SHARED LAYER\r\n[Keep]\r\nA=1\r\n");
        File.WriteAllBytes(target, originalBytes);

        var result = Exporter().Export(source, target);

        Assert.AreEqual(SharedLayerExportStatus.RefusedOutputExists, result.Status, result.Message);
        Assert.AreEqual(SharedLayerExportReason.OutputAlreadyExists, result.Reason, result.Message);
        CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(target), "既有输出文件必须一个字节都不变");
        Assert.AreEqual(2, result.KeptKeys, "拒绝落盘时仍如实报告算出来的计数");
        Assert.AreEqual(7, result.StrippedKeys);
    }

    [TestMethod]
    public void AC6_refuses_before_writing_anything()
    {
        using var root = new ConfigTempRoot();
        var source = WriteSource(root, LocalIni());
        var target = root.Combine("shared.ini");
        File.WriteAllText(target, "; ORIGINAL\r\n");
        // RejectMutations 抛的是 InvalidOperationException（不是 IO 异常）：服务层不会吞它，
        // 于是"拒绝时偷偷动了磁盘"会炸在测试里，而不是被当成正常失败路径。
        var fileSystem = new TrackingConfigFileSystem { RejectMutations = true };

        var result = new SharedLayerExporter(fileSystem).Export(source, target);

        Assert.AreEqual(SharedLayerExportStatus.RefusedOutputExists, result.Status, result.Message);
        Assert.AreEqual(0, fileSystem.Mutations.Count, "拒绝路径上不许有任何写/替换/删除");
    }

    [TestMethod]
    public void AC6_refusal_never_deletes_existing_files()
    {
        using var root = new ConfigTempRoot();
        var source = WriteSource(root, LocalIni());
        var target = root.Combine("shared.ini");
        var bystander = root.Combine("bystander.ini");
        File.WriteAllText(target, "; ORIGINAL\r\n");
        File.WriteAllText(bystander, "; BYSTANDER\r\n");

        Exporter().Export(source, target);

        Assert.IsTrue(File.Exists(target), "既有输出文件不许被删");
        Assert.IsTrue(File.Exists(bystander), "旁边的文件更不许被碰");
        Assert.AreEqual("; BYSTANDER\r\n", File.ReadAllText(bystander));
    }

    // ---------------------------------------------------------------- AC7

    [TestMethod]
    public void AC7_cli_exports_and_exits_zero_with_kept_stripped_line()
    {
        using var root = new ConfigTempRoot();
        var layout = new LocalLayout(root, LocalIni());
        var target = root.Combine("shared.ini");
        var output = new StringWriter();

        var exitCode = SharedLayerExportRunner.Run(
            ["--export-shared", target],
            ConfigLocators.For(layout.UserDirectory),
            PhysicalConfigFileSystem.Instance,
            output);

        Assert.AreEqual(0, exitCode, output.ToString());
        var text = output.ToString();
        StringAssert.Contains(text, "KEPT=2 STRIPPED=7", "AC7 钉住的输出行");
        StringAssert.Contains(text, "status: Exported");
        Assert.AreEqual(ExpectedSharedIni(), File.ReadAllText(target));
    }

    [TestMethod]
    public void AC7_cli_exits_one_on_refusal()
    {
        using var root = new ConfigTempRoot();
        var layout = new LocalLayout(root, LocalIni());
        var target = root.Combine("shared.ini");
        File.WriteAllText(target, "; ORIGINAL\r\n");
        var output = new StringWriter();

        var exitCode = SharedLayerExportRunner.Run(
            ["--export-shared", target],
            ConfigLocators.For(layout.UserDirectory),
            PhysicalConfigFileSystem.Instance,
            output);

        Assert.AreEqual(1, exitCode, output.ToString());
        StringAssert.Contains(output.ToString(), "status: RefusedOutputExists");
        Assert.AreEqual("; ORIGINAL\r\n", File.ReadAllText(target));
    }

    [TestMethod]
    public void AC7_cli_exits_one_when_local_ini_is_missing()
    {
        using var root = new ConfigTempRoot();
        var userDirectory = root.Combine("empty-userdir");
        Directory.CreateDirectory(userDirectory);
        var output = new StringWriter();

        var exitCode = SharedLayerExportRunner.Run(
            ["--export-shared", root.Combine("shared.ini")],
            ConfigLocators.For(userDirectory),
            PhysicalConfigFileSystem.Instance,
            output);

        Assert.AreEqual(1, exitCode, output.ToString());
        StringAssert.Contains(output.ToString(), "status: RefusedNotReadable");
    }

    [TestMethod]
    public void AC7_cli_exits_two_when_output_path_is_missing()
    {
        using var root = new ConfigTempRoot();
        var layout = new LocalLayout(root, LocalIni());
        var output = new StringWriter();

        var exitCode = SharedLayerExportRunner.Run(
            ["--export-shared"],
            ConfigLocators.For(layout.UserDirectory),
            PhysicalConfigFileSystem.Instance,
            output);

        Assert.AreEqual(2, exitCode, output.ToString());
        StringAssert.Contains(output.ToString(), "status: ArgumentError");
        Assert.IsFalse(File.Exists(root.Combine("shared.ini")));
    }

    [TestMethod]
    public void AC7_flag_match_is_exact()
    {
        Assert.IsTrue(SharedLayerExportRunner.IsRequested(["--export-shared", "a.ini"]));
        Assert.IsFalse(SharedLayerExportRunner.IsRequested(["--export-shared-x", "a.ini"]),
            "开关只做精确匹配：--export-shared-x 不许被当成 --export-shared");
        Assert.IsFalse(SharedLayerExportRunner.IsRequested(["--check"]));
        Assert.IsFalse(SharedLayerExportRunner.IsRequested(null));
    }

    [TestMethod]
    public void AC7_cli_reads_the_unspaced_ini_name_when_it_is_the_only_one_present()
    {
        // AGENTS.md 记的硬事实：真机文件名带空格（`N1MM Logger.ini`），票面字面名是 `N1MMLogger.ini`
        // —— 两者都要能处理。这条补上兜底分支的覆盖缺口（审查 NOTE-1）。
        using var root = new ConfigTempRoot();
        var userDirectory = root.Combine("userdir-unspaced");
        Directory.CreateDirectory(userDirectory);
        File.WriteAllText(
            Path.Combine(userDirectory, ConfigSynthesisService.DefaultIniFileName),
            LocalIni(),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var target = root.Combine("shared.ini");
        var output = new StringWriter();

        var exitCode = SharedLayerExportRunner.Run(
            ["--export-shared", target],
            ConfigLocators.For(userDirectory),
            PhysicalConfigFileSystem.Instance,
            output);

        Assert.AreEqual(0, exitCode, output.ToString());
        StringAssert.Contains(output.ToString(), "KEPT=2 STRIPPED=7");
        Assert.AreEqual(ExpectedSharedIni(), File.ReadAllText(target));
    }

    // ---------------------------------------------------------------- helpers

    private static SharedLayerExporter Exporter() => new(PhysicalConfigFileSystem.Instance);

    private static string WriteSource(ConfigTempRoot root, string text)
    {
        var path = root.Combine("N1MM Logger.ini");
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    private static List<(string Section, string Key)> KeysOf(string text)
    {
        var document = IniDocument.Parse(text);
        return document.Lines
            .Where(line => line.Kind == IniLineKind.KeyValue && line.Section is not null && line.Key is not null)
            .Select(line => (line.Section!, line.Key!))
            .ToList();
    }

    private static bool Contains(byte[] haystack, byte[] needle) => haystack.AsSpan().IndexOf(needle) >= 0;

    /// <summary>一个只含本机 ini 的用户目录（名字用真机那个带空洞的分隔名）。</summary>
    private sealed class LocalLayout
    {
        public LocalLayout(ConfigTempRoot root, string iniText)
        {
            UserDirectory = root.Combine("userdir");
            Directory.CreateDirectory(UserDirectory);
            File.WriteAllText(
                Path.Combine(UserDirectory, ConfigSynthesisService.SpacedIniFileName),
                iniText,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        public string UserDirectory { get; }
    }
}
