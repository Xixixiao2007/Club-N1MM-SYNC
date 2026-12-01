using System.Text;
using ClubN1MM.Client.Config;
using ClubN1MM.Client.Installer;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// T5 — 配置合成（共享层 + 个人层 → 生效 ini）的逐 AC 判定。
///
/// <para>票面 AC 原文未改；实现口径见票尾「实施口径与理由」与 `.scratch/plans/T5.md` §10（Lead 已裁定）。
/// 用例名以 <c>AC1_</c>…<c>AC6_</c> / <c>Guard_</c> 开头 —— 本机禁用 `dotnet test --filter`，
/// 所以"按 AC 找用例"靠命名约定。</para>
///
/// <para>铁律：fixture 全是构造字符串；**不读真注册表、不碰真实 N1MM ini、不启停 N1MM 进程**。</para>
/// </summary>
[TestClass]
public sealed class ConfigSynthesisTests
{
    /// <summary>注入时钟：备份时间戳逐字断言用，且与运行机时区无关。</summary>
    private static readonly DateTime FixedNow = new(2026, 11, 3, 12, 0, 0);

    private const string FixedStamp = "20261103120000";

    // ---------------------------------------------------------------- AC1

    [TestMethod]
    public void AC1_whitelist_keys_take_local_values()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);

        var outcome = Synthesize(layout);

        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);
        var text = File.ReadAllText(layout.LocalIniPath);

        // 操作员（共享层给了不同值，不得覆盖）
        StringAssert.Contains(text, "Operator=" + ConfigIniText.PersonalOperator, text);
        Assert.IsFalse(text.Contains("Operator=" + ConfigIniText.SharedOperator, StringComparison.Ordinal),
            "共享层的操作员覆盖了本机值：" + text);

        // 串口 + 电台
        StringAssert.Contains(text, "ComPortNum1=3", text);
        StringAssert.Contains(text, "PortSpeed1=9600", text);
        StringAssert.Contains(text, "RadioName1=Kenwood TS-590", text);

        // 界面偏好 + 窗口几何 + 机器足迹
        StringAssert.Contains(text, "CQColor=111", text);
        StringAssert.Contains(text, "Left=10", text);
        StringAssert.Contains(text, "IsOpen=True", text);
        StringAssert.Contains(text, "LastVersionExecuted=1.0.11469.0", text);

        // 机器相关（绝对路径必须留本机的）
        StringAssert.Contains(text, "RecentContest 1=" + ConfigIniText.PersonalRecentContest, text);
    }

    [TestMethod]
    public void AC1_whitelist_key_missing_locally_keeps_shared_entry()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);

        var outcome = Synthesize(layout);

        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);
        var text = File.ReadAllText(layout.LocalIniPath);

        // 本机没有 [Winkey]，共享层的 Winkey 键属白名单 → 退化情形：保留共享层那条
        StringAssert.Contains(text, "[Winkey]", text);
        StringAssert.Contains(text, "Winkey UsePot=1", text);
        StringAssert.Contains(text, "Winkey2RTTYPort=2", text);
        CollectionAssert.Contains(outcome.AddedSections.ToArray(), "Winkey");
    }

    // ---------------------------------------------------------------- AC2

    [TestMethod]
    public void AC2_non_whitelist_keys_take_shared_values()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);

        var outcome = Synthesize(layout);

        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);
        var text = File.ReadAllText(layout.LocalIniPath);

        StringAssert.Contains(text, "Contest Type=CN-CLUB", text);
        StringAssert.Contains(text, "Contest NR=42", text);
        StringAssert.Contains(text, "DXLog Name=CNCLUB", text);
        StringAssert.Contains(text, "CW Speed 1=28", text);
        StringAssert.Contains(text, "MultiOp Mode=Single", text);
        StringAssert.Contains(text, "UTC Offset=8", text);

        Assert.IsFalse(text.Contains("Contest Type=DX-SHARED-BASELINE", StringComparison.Ordinal),
            "非白名单键没有取共享层值：" + text);
        Assert.IsFalse(text.Contains("Contest NR=00", StringComparison.Ordinal),
            "非白名单键没有取共享层值：" + text);
    }

    [TestMethod]
    public void AC2_local_only_non_whitelist_keys_are_dropped()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);

        var outcome = Synthesize(layout);

        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);
        var text = File.ReadAllText(layout.LocalIniPath);

        Assert.IsFalse(text.Contains("LocalOnlyThing", StringComparison.Ordinal),
            "本机独有的非白名单键没被丢弃（隔离失效）：" + text);
        Assert.AreEqual(1, outcome.KeysDropped, "丢弃计数不对");
    }

    [TestMethod]
    public void AC2_non_whitelist_key_set_equals_shared_key_set()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);

        var outcome = Synthesize(layout);
        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);

        var fromShared = NonPersonalKeySet(ConfigIniText.Shared());
        var inResult = NonPersonalKeySet(File.ReadAllText(layout.LocalIniPath));

        CollectionAssert.AreEquivalent(fromShared.ToArray(), inResult.ToArray(),
            "结果里的非白名单键集合应等于共享层键集合（除此之外一律不许有）");
    }

    [TestMethod]
    public void AC2_shared_only_sections_are_appended_in_shared_order()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);

        var outcome = Synthesize(layout);
        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);

        CollectionAssert.AreEqual(new[] { "Winkey", "Multi User", "RTC" }, outcome.AddedSections.ToArray(),
            "新增段必须按共享层顺序追加");

        var text = File.ReadAllText(layout.LocalIniPath);
        Assert.IsTrue(text.IndexOf("[Winkey]", StringComparison.Ordinal) < text.IndexOf("[Multi User]", StringComparison.Ordinal), text);
        Assert.IsTrue(text.IndexOf("[Multi User]", StringComparison.Ordinal) < text.IndexOf("[RTC]", StringComparison.Ordinal), text);
    }

    // ---------------------------------------------------------------- AC3

    [TestMethod]
    public void AC3_backup_name_is_existing_file_name_plus_bak_timestamp()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root); // 真机文件名：N1MM Logger.ini（带空格）

        var outcome = Synthesize(layout);

        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);
        Assert.AreEqual(layout.LocalIniPath + ".bak-" + FixedStamp, outcome.BackupPath,
            "备份名必须由**实际命中的本机文件名**推导");
        Assert.IsTrue(File.Exists(outcome.BackupPath), "备份文件没落盘");
        Assert.AreEqual(layout.LocalText, File.ReadAllText(outcome.BackupPath!), "备份内容必须等于合成前的原文件");
    }

    [TestMethod]
    public void AC3_backup_name_uses_ticket_literal_when_file_is_unspaced()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root, ConfigSynthesisService.DefaultIniFileName); // 票面字面名

        var outcome = Synthesize(layout);

        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);
        Assert.AreEqual(layout.LocalIniPath + ".bak-" + FixedStamp, outcome.BackupPath);
        Assert.AreEqual("N1MMLogger.ini.bak-" + FixedStamp, Path.GetFileName(outcome.BackupPath!),
            "无空格文件名时备份名应正好是票面字面形式");
    }

    [TestMethod]
    public void AC3_backup_name_collision_gets_suffix()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);

        // 同一秒的已有备份（固定时钟下第二次合成必然撞名）
        var firstBackup = layout.LocalIniPath + ".bak-" + FixedStamp;
        File.WriteAllText(firstBackup, "OLD-BACKUP");

        var outcome = Synthesize(layout);

        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);
        Assert.AreEqual(firstBackup + "-2", outcome.BackupPath, "备份名冲突时必须顺延，不得覆盖旧备份");
        Assert.AreEqual("OLD-BACKUP", File.ReadAllText(firstBackup), "旧备份被覆盖了");
        Assert.AreEqual(layout.LocalText, File.ReadAllText(outcome.BackupPath!));
    }

    // ---------------------------------------------------------------- AC4

    [TestMethod]
    public void AC4_running_n1mm_refuses_and_touches_nothing()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);

        var checker = new FakeProcessChecker { Running = "N1MMLogger.net" };
        var files = new TrackingConfigFileSystem { RejectMutations = true };

        var outcome = Synthesize(layout, checker: checker, files: files);

        Assert.AreEqual(ConfigSynthesisStatus.Refused, outcome.Status, outcome.Message);
        Assert.AreEqual(ConfigSynthesisReason.N1mmRunning, outcome.Reason);
        StringAssert.Contains(outcome.Message, "关闭", "提示必须要求关闭 N1MM");
        Assert.IsNull(outcome.BackupPath, "拒绝时不该产生备份");

        Assert.AreEqual(0, files.Mutations.Count,
            "拒绝合成时一次文件变更都不许发生：" + string.Join(" | ", files.Mutations));
        Assert.AreEqual(layout.LocalText, File.ReadAllText(layout.LocalIniPath), "原文件被改动了");
        Assert.AreEqual(0, ConfigFileInspection.BackupFiles(layout.UserDirectory).Length, "多出了备份文件");
        Assert.AreEqual(0, ConfigFileInspection.TempFiles(layout.UserDirectory).Length, "多出了临时文件");
    }

    // ---------------------------------------------------------------- AC5

    [TestMethod]
    public void AC5_write_is_atomic_backup_created_and_no_temp_left()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);

        var outcome = Synthesize(layout);

        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);

        // 目标文件已是合成结果，备份里是合成前原文
        Assert.AreEqual(layout.LocalText, File.ReadAllText(outcome.BackupPath!), "备份必须等于合成前原文件");
        var written = File.ReadAllText(layout.LocalIniPath);
        StringAssert.Contains(written, "Contest Type=CN-CLUB", written);

        Assert.AreEqual(0, ConfigFileInspection.TempFiles(layout.UserDirectory).Length, "临时文件没被清理");
    }

    [TestMethod]
    public void AC5_failure_while_writing_temp_leaves_original_intact()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);

        var files = new TrackingConfigFileSystem { FailOnWrite = true };
        var outcome = Synthesize(layout, files: files);

        Assert.AreEqual(ConfigSynthesisStatus.Failed, outcome.Status, outcome.Message);
        Assert.AreEqual(ConfigSynthesisReason.WriteFailed, outcome.Reason);
        Assert.AreEqual(layout.LocalText, File.ReadAllText(layout.LocalIniPath), "写失败时原文件必须完好");
        Assert.IsNull(outcome.BackupPath, "写都没成功，不该有备份");
        Assert.AreEqual(0, ConfigFileInspection.TempFiles(layout.UserDirectory).Length, "临时文件没被清理");
        Assert.AreEqual(0, ConfigFileInspection.BackupFiles(layout.UserDirectory).Length, "失败后不该留下备份");
    }

    [TestMethod]
    public void AC5_failure_while_replacing_leaves_original_intact_and_cleans_temp()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);

        var files = new TrackingConfigFileSystem { FailOnReplace = true };
        var outcome = Synthesize(layout, files: files);

        Assert.AreEqual(ConfigSynthesisStatus.Failed, outcome.Status, outcome.Message);
        Assert.AreEqual(ConfigSynthesisReason.WriteFailed, outcome.Reason);
        Assert.AreEqual(layout.LocalText, File.ReadAllText(layout.LocalIniPath), "替换失败时原文件必须完好");
        Assert.IsNull(outcome.BackupPath, "替换没成功，不该声称有备份");
        Assert.AreEqual(0, ConfigFileInspection.TempFiles(layout.UserDirectory).Length,
            "替换失败后临时文件没被清理：" + string.Join(",", ConfigFileInspection.TempFiles(layout.UserDirectory)));
        Assert.AreEqual(0, ConfigFileInspection.BackupFiles(layout.UserDirectory).Length, "替换失败后不该留下备份");
    }

    /// <summary>
    /// 真文件系统 + 真临时目录的端到端 Replace（**不注入任何假实现**）。
    ///
    /// <para>它把一条本机环境事实变成**可复跑的机器事实**：本机 <c>File.Replace</c>（Win32 <c>ReplaceFile</c>）
    /// 被拒（见 `.scratch/plans/T5.md` §11），所以实现改用"copy→backup + File.Move(overwrite:true)"；
    /// 这条用例证明该替代路径在本机**真的**能备份 + 原子换上 + 消耗掉临时文件。
    /// 若它红了，说明 Move 原语在本机也不可用 —— 那时必须停手上报，不能绕过。</para>
    /// </summary>
    [TestMethod]
    public void AC5_real_file_system_end_to_end_replaces_and_backs_up()
    {
        using var root = new ConfigTempRoot();
        var directory = root.Combine("fs");
        Directory.CreateDirectory(directory);

        var fileSystem = PhysicalConfigFileSystem.Instance;
        var target = Path.Combine(directory, "N1MM Logger.ini");
        var temporary = target + ConfigSynthesisService.TemporaryFileSuffix;
        var backup = target + ".bak-" + FixedStamp;

        fileSystem.WriteAllText(target, "OLD-CONTENT");
        fileSystem.WriteAllText(temporary, "NEW-CONTENT");

        fileSystem.Replace(temporary, target, backup);

        Assert.IsTrue(fileSystem.FileExists(backup), "备份没落盘");
        Assert.AreEqual("OLD-CONTENT", fileSystem.ReadAllText(backup), "备份内容必须等于替换前的原文件");
        Assert.AreEqual("NEW-CONTENT", fileSystem.ReadAllText(target), "目标文件必须是新内容");
        Assert.IsFalse(fileSystem.FileExists(temporary), "临时文件应已被原子改名消耗掉");
    }

    /// <summary>
    /// 失败路径（copy 已成功、move 失败）：刚建的备份必须被删掉，目标文件不受影响。
    /// 用"源文件不存在"制造 Move 失败 —— 这样 copy 一定成功，专测清理分支（不靠时序赌博）。
    /// </summary>
    [TestMethod]
    public void AC5_move_failure_removes_the_backup_it_just_made()
    {
        using var root = new ConfigTempRoot();
        var directory = root.Combine("fs");
        Directory.CreateDirectory(directory);

        var fileSystem = PhysicalConfigFileSystem.Instance;
        var target = Path.Combine(directory, "N1MM Logger.ini");
        var missingSource = Path.Combine(directory, "does-not-exist" + ConfigSynthesisService.TemporaryFileSuffix);
        var backup = target + ".bak-" + FixedStamp;

        fileSystem.WriteAllText(target, "OLD-CONTENT");

        Assert.ThrowsException<FileNotFoundException>(() => fileSystem.Replace(missingSource, target, backup));

        Assert.IsFalse(fileSystem.FileExists(backup), "替换失败后不该留下备份垃圾");
        Assert.AreEqual("OLD-CONTENT", fileSystem.ReadAllText(target), "替换失败后目标文件必须未被改动");
    }

    /// <summary>
    /// **复核缺陷 1**：备份路径**已存在**时必须响亮失败，且那个既有备份一个字节都不许动 ——
    /// 它是"合成前原文件"的唯一副本（AC3 的安全网）。
    ///
    /// <para>打在物理实现接缝上：服务层的 <c>NextBackupPath</c> 永远避开重名，
    /// 真实风险是**并发/其它调用方**已经写了一份，所以只有直接测
    /// <see cref="PhysicalConfigFileSystem.Replace"/> 才钉得住。</para>
    /// </summary>
    [TestMethod]
    public void AC5_preexisting_backup_is_never_deleted()
    {
        using var root = new ConfigTempRoot();
        var directory = root.Combine("fs");
        Directory.CreateDirectory(directory);

        var fileSystem = PhysicalConfigFileSystem.Instance;
        var target = Path.Combine(directory, "N1MM Logger.ini");
        var source = Path.Combine(directory, "new" + ConfigSynthesisService.TemporaryFileSuffix);
        var backup = target + ".bak-" + FixedStamp;

        fileSystem.WriteAllText(target, "OLD-CONTENT");
        fileSystem.WriteAllText(source, "NEW-CONTENT");
        fileSystem.WriteAllText(backup, "PRE-EXISTING-BACKUP");

        Assert.ThrowsException<IOException>(() => fileSystem.Replace(source, target, backup));

        Assert.AreEqual("PRE-EXISTING-BACKUP", fileSystem.ReadAllText(backup), "既有备份被覆盖或删除了");
        Assert.AreEqual("OLD-CONTENT", fileSystem.ReadAllText(target), "备份重名时目标文件必须未被改动");
        Assert.IsTrue(fileSystem.FileExists(source), "替换没发生，源（临时）文件应仍在");
    }

    /// <summary>
    /// **复核缺陷 2**：临时文件名每次唯一（并发下两个实例不会写同一个临时文件）。
    /// 顺序跑两次（同目录、同固定时钟），断言两次用的临时路径不同、都带 <c>.tmp</c>、跑完不留任何 <c>.tmp</c>。
    /// </summary>
    [TestMethod]
    public void AC5_temp_file_name_is_unique_per_run()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);
        var files = new TrackingConfigFileSystem();

        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, Synthesize(layout, files: files).Status);
        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, Synthesize(layout, files: files).Status);

        var tempWrites = files.Mutations
            .Where(mutation => mutation.StartsWith("write:", StringComparison.Ordinal))
            .Select(mutation => mutation["write:".Length..])
            .Where(path => path.EndsWith(ConfigSynthesisService.TemporaryFileSuffix, StringComparison.Ordinal))
            .ToList();

        Assert.AreEqual(2, tempWrites.Count, "每次合成应各写一个临时文件：" + string.Join(" | ", tempWrites));
        Assert.AreNotEqual(tempWrites[0], tempWrites[1], "两次合成都用了同一个临时文件名（并发会互相踩）");
        Assert.AreEqual(0, ConfigFileInspection.TempFiles(layout.UserDirectory).Length, "临时文件没被清理");
    }

    // ---------------------------------------------------------------- AC6

    [TestMethod]
    public void AC6_missing_userdir_registry_falls_back_with_hint()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);

        // 注入"注册表里没有 UserDir"（真注册表一律不读）
        var locator = new N1mmUserDirectoryLocator(
            readRegistryUserDir: () => null,
            fallbackDirectory: () => layout.UserDirectory);

        var outcome = Synthesize(layout, locator: locator);

        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);
        Assert.IsFalse(outcome.UserDirectoryFromRegistry, "应标记为回退目录");
        Assert.AreEqual(layout.UserDirectory, outcome.UserDirectory);
        StringAssert.Contains(outcome.Message, N1mmUserDirectoryLocator.RunOnceHint,
            "回退时必须提示 N1MM 需先运行一次");
    }

    [TestMethod]
    public void AC6_registry_userdir_is_used_when_present()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);

        var locator = new N1mmUserDirectoryLocator(readRegistryUserDir: () => layout.UserDirectory);

        var outcome = Synthesize(layout, locator: locator);

        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);
        Assert.IsTrue(outcome.UserDirectoryFromRegistry);
        Assert.AreEqual(layout.UserDirectory, outcome.UserDirectory);
    }

    [TestMethod]
    public void AC6_fallback_directory_shape_is_documents_n1mm_logger_plus()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Documents",
            "N1MM Logger+");

        Assert.AreEqual(expected, N1mmUserDirectoryLocator.DefaultFallbackDirectory(),
            "回退目录必须是 %USERPROFILE%\\Documents\\N1MM Logger+");
    }

    // --------------------------------------------------------------- Guard

    [TestMethod]
    public void Guard_whitelist_zero_matches_refuses_without_writing()
    {
        using var root = new ConfigTempRoot();

        // 本机 ini 只有非白名单键 → 白名单命中 0（版本漂移 / N1MM 尚未配置）
        var local = "[Configurer]\r\nContest Type=OnlyNonWhitelist\r\nContest NR=1\r\n";
        var layout = new ConfigLayout(root, localText: local);
        var files = new TrackingConfigFileSystem { RejectMutations = true };

        var outcome = Synthesize(layout, files: files);

        Assert.AreEqual(ConfigSynthesisStatus.Refused, outcome.Status, outcome.Message);
        Assert.AreEqual(ConfigSynthesisReason.WhitelistNotMatched, outcome.Reason);
        Assert.AreEqual(0, outcome.PersonalKeyMatches, "命中数要能从结果里读到");
        StringAssert.Contains(outcome.Message, "0", "Message 里必须写出命中数 0");
        Assert.AreEqual(0, files.Mutations.Count, "fail-closed 时一次文件变更都不许发生");
    }

    [TestMethod]
    public void Guard_matched_count_is_reported_in_outcome()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);

        var outcome = Synthesize(layout);

        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);
        Assert.AreEqual(10, outcome.PersonalKeyMatches,
            "本机 fixture 的白名单命中数应为 10（逐行计数，供版本漂移观测）");
    }

    [TestMethod]
    public void Guard_shared_password_never_reaches_result()
    {
        using var root = new ConfigTempRoot();

        // 本机没有凭据键，共享层有 → 结果里连键都不许出现（凭据纪律）
        var layout = new ConfigLayout(root, localText: ConfigIniText.LocalWithoutPassword());

        var outcome = Synthesize(layout);

        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);
        var text = File.ReadAllText(layout.LocalIniPath);

        Assert.IsFalse(text.Contains("Score Reporting Password", StringComparison.Ordinal),
            "共享层的凭据键被补进了结果：" + text);
        Assert.IsFalse(text.Contains(ConfigIniText.SharedPassword, StringComparison.Ordinal), "共享层凭据值泄漏");
        Assert.IsFalse(text.Contains(ConfigIniText.PersonalPassword, StringComparison.Ordinal), "本机凭据值不该出现（本机 fixture 本就没这行）");
    }

    [TestMethod]
    public void Guard_no_key_value_ever_enters_log_or_message()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);

        var logs = new List<string>();
        var outcome = Synthesize(layout, log: logs.Add);

        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);

        var texts = new List<string> { outcome.Message, outcome.Describe() };
        texts.AddRange(logs);

        string[] forbidden =
        [
            ConfigIniText.PersonalPassword,
            ConfigIniText.SharedPassword,
            ConfigIniText.PersonalOperator,
            ConfigIniText.SharedOperator,
            "CN-CLUB",
            "Kenwood TS-590",
        ];

        foreach (var text in texts)
        {
            foreach (var value in forbidden)
            {
                Assert.IsFalse(text.Contains(value, StringComparison.Ordinal),
                    $"日志/提示里出现了键值（{value}）：{text}");
            }
        }
    }

    [TestMethod]
    public void Guard_line_order_comments_and_blank_lines_are_preserved()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);

        var outcome = Synthesize(layout);

        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);
        var text = File.ReadAllText(layout.LocalIniPath);

        // 本机注释、段头、空行逐字节保留（开头这几行完全不该被动）
        StringAssert.StartsWith(text,
            "; T5 synthetic personal layer\r\n[EntryWindow]\r\nOperator=" + ConfigIniText.PersonalOperator + "\r\n\r\n[Configurer]\r\n",
            text);

        // 共享层的注释不搬
        Assert.IsFalse(text.Contains("shared layer comment", StringComparison.Ordinal),
            "共享层注释不该出现在结果里");

        // 段的相对顺序仍是本机顺序（新增段追加到末尾）
        string[] order =
        [
            "[EntryWindow]", "[Configurer]", "[Port1]", "[ApplicationColors]",
            "[Log]", "[Other]", "[Winkey]", "[Multi User]", "[RTC]",
        ];

        var last = -1;
        foreach (var marker in order)
        {
            var at = text.IndexOf(marker, StringComparison.Ordinal);
            Assert.IsTrue(at > last, $"段顺序被改动了：{marker}（{at} <= {last}）");
            last = at;
        }
    }

    [TestMethod]
    public void Guard_spaced_ini_wins_when_both_candidates_exist()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root); // 带空格那个（真机活文件）

        // 再放一个票面字面名的文件，值不同 —— 用来证明读到的是哪一个
        var unspaced = Path.Combine(layout.UserDirectory, ConfigSynthesisService.DefaultIniFileName);
        File.WriteAllText(unspaced, ConfigIniText.Local("UNSPACED-CALL"), new UTF8Encoding(false));

        var outcome = Synthesize(layout);

        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);
        Assert.AreEqual(layout.LocalIniPath, outcome.IniPath, "两个候选都在时必须选带空格的真机文件名");
        var text = File.ReadAllText(layout.LocalIniPath);
        StringAssert.Contains(text, "Operator=" + ConfigIniText.PersonalOperator, text);
        Assert.IsFalse(text.Contains("UNSPACED-CALL", StringComparison.Ordinal), "读错了文件：" + text);
    }

    [TestMethod]
    public void Guard_missing_local_ini_refuses_with_run_once_hint()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root, writeLocal: false);

        var outcome = Synthesize(layout);

        Assert.AreEqual(ConfigSynthesisStatus.Refused, outcome.Status, outcome.Message);
        Assert.AreEqual(ConfigSynthesisReason.LocalIniMissing, outcome.Reason);
        StringAssert.Contains(outcome.Message, N1mmUserDirectoryLocator.RunOnceHint, outcome.Message);
        Assert.AreEqual(0, ConfigFileInspection.BackupFiles(layout.UserDirectory).Length);
    }

    [TestMethod]
    public void Guard_non_utf8_local_ini_refuses_instead_of_writing_garbage()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root);

        // GBK 字节（0xB1 0xE0 是非法 UTF-8 起始/延续序列）：绝不能被当成 UTF-8 读进来再写回去
        byte[] garbage = [0xB1, 0xE0, 0x3D, 0x31, 0x0D, 0x0A];
        File.WriteAllBytes(layout.LocalIniPath, garbage);

        var outcome = Synthesize(layout);

        Assert.AreEqual(ConfigSynthesisStatus.Refused, outcome.Status, outcome.Message);
        Assert.AreEqual(ConfigSynthesisReason.LocalIniUnreadable, outcome.Reason);
        CollectionAssert.AreEqual(garbage, File.ReadAllBytes(layout.LocalIniPath), "非 UTF-8 文件被改动了");
        Assert.AreEqual(0, ConfigFileInspection.BackupFiles(layout.UserDirectory).Length);
    }

    // ------------------------------------------------------- C8/C9 audio/device
    // C8：音频/设备类键归个人层 —— 规则是**模式**（`*Audio*` 这类），不是键名清单。
    // C9：键名已实测可得（exe 内嵌配置目录），human 拍板 A「全部归个人」，补 4 条模式（`*Sound*` 等）。
    // 用例名沿用本文件"按 AC 找用例"的约定，统一前缀 `Audio`（票面要求）：
    //   `Audio_ACn_*`             = 正向判定 / 合成行为
    //   `AudioRulesDoNotSwallow_*` = 宽模式越界的专门哨兵（名字自己说明意图）
    // 证据：`.scratch/evidence/C9-catalog-audio-keys.txt`（55 个 (段,键)，清单驱动见 `Audio_AC7_*`），
    // 旧的方向性事实留档于 `.scratch/evidence/audio-config-inventory.md`（其「不可得」结论已被 C9 推翻）。

    [TestMethod]
    public void Audio_AC1_audio_switch_keys_are_personal_in_any_section()
    {
        (string Section, string Key)[] switchKeys =
        [
            ("Configurer", "Use LoggerPlus Audio"),
            ("Configurer", "IsMuteMic"),
            ("Configurer", "IsRadioCodec"),
            ("Configurer", "IsRadioCodec 1"),
            ("Configurer", "IsRadioCodec 2"),
            ("SomeFutureSection", "Use LoggerPlus Audio"), // 「任意段」，不是只认 [Configurer]
        ];

        foreach (var (section, key) in switchKeys)
        {
            Assert.IsTrue(N1mmIniWhitelist.IsPersonal(section, key),
                $"[{section}] {key} 应归个人层（音频开关类）");
        }
    }

    [TestMethod]
    public void Audio_AC2_device_keys_are_personal_case_insensitively()
    {
        (string Section, string Key)[] deviceKeys =
        [
            ("Radio1", "InputMixerDevice"),
            ("Radio2", "OutputMixerDevice"),
            ("Configurer", "WaveOutputDeviceNumber"),
            ("Configurer", "DVKSoundCard"),           // 拼写一
            ("Configurer", "DVKSoundcard"),           // 拼写二（小写 c）—— 两种都要命中
            ("Configurer", "SO2RSoundCard"),
            ("Configurer", "TXSoundCard"),
            ("Configurer", "QSORecordingSoundCard"),
            ("Configurer", "MessageRecordingSoundCard"),
            ("Radio1", "inputmixerdevice"),           // 全小写
            ("Configurer", "soundcard"),
            ("Configurer", "WAVEOUTPUTDEVICENUMBER"),
        ];

        foreach (var (section, key) in deviceKeys)
        {
            Assert.IsTrue(N1mmIniWhitelist.IsPersonal(section, key),
                $"[{section}] {key} 应归个人层（设备选择类，匹配忽略大小写）");
        }
    }

    [TestMethod]
    public void Audio_AC3_letters_file_path_is_personal()
    {
        Assert.IsTrue(N1mmIniWhitelist.IsPersonal("Configurer", "Letters File Path"),
            "[Configurer] Letters File Path（值形如 {WAVDIR}\\）是机器相关路径，必须归个人层");

        // 显式规则绑段：不要扩成「任意段」（[Log] 里同名键不属于本票范围）
        Assert.IsFalse(N1mmIniWhitelist.IsPersonal("Log", "Letters File Path"),
            "显式规则只应绑 [Configurer]，不得扩成任意段");
    }

    /// <summary>
    /// **C9（human 2026-11-04 拍板 A：音频/设备键全部归个人层）—— 清单驱动。**
    ///
    /// <para>这 55 个 (段,键) 不是手挑的，是 `dsh/tools/n1mm-catalog-dump.py` 从 exe 内嵌的
    /// `段,键, 默认值` 目录里抽出来的全部音频/设备项（去噪后），落盘在
    /// `.scratch/evidence/C9-catalog-audio-keys.txt`。断言方向是"**每一条都必须命中**"，
    /// 所以哪天有人把模式改窄，红的是这一条，而不是成员机器上被冲掉的声卡设置。</para>
    ///
    /// <para>C8 那 6 条模式漏掉的正是这里不带 `Audio` 字样的键：`TX Sound Card`（带空格）、
    /// `Sound Level`、`Volume Level`、`Recording Mic* Level`、`API String`、`SO2R Sound Control`。</para>
    /// </summary>
    [TestMethod]
    public void Audio_AC7_every_catalog_audio_key_is_personal()
    {
        (string Section, string Key)[] catalogAudioKeys =
        [
            // [Configurer] 音频开关
            ("Configurer", "Use LoggerPlus Audio"),
            ("Configurer", "IsMuteMic"),
            ("Configurer", "IsRadioCodec"),
            ("Configurer", "IsRadioCodec 1"),
            ("Configurer", "IsRadioCodec 2"),
            // [Port1..8] / [Lpt1..3] codec 抑制
            ("Port1", "IsRadioCodecDigiDisable1"),
            ("Port2", "IsRadioCodecDigiDisable2"),
            ("Port3", "IsRadioCodecDigiDisable3"),
            ("Port4", "IsRadioCodecDigiDisable4"),
            ("Port5", "IsRadioCodecDigiDisable5"),
            ("Port6", "IsRadioCodecDigiDisable6"),
            ("Port7", "IsRadioCodecDigiDisable7"),
            ("Port8", "IsRadioCodecDigiDisable8"),
            ("Lpt1", "IsRadioCodecDigiDisable9"),
            ("Lpt2", "IsRadioCodecDigiDisable10"),
            ("Lpt3", "IsRadioCodecDigiDisable11"),
            // [Other] 设备选择（带空格的 "Sound Card" 是 C8 漏掉的主因）
            ("Other", "TX Sound Card"),
            ("Other", "TX Sound Card 2"),
            ("Other", "TX Sound Card 1 String"),
            ("Other", "TX Sound Card 2 String"),
            ("Other", "Announcement Sound Card String"),
            ("Other", "Message Sound Card"),
            ("Other", "QSO Sound Card"),
            ("Other", "DVK Sound Card"),
            ("Other", "SoundCardNum"),
            ("Other", "Audio Type Option"),
            ("Other", "CW Sound Freq"),
            ("Other", "Sound Level"),
            ("Other", "Volume Level"),
            ("Other", "Left Output Volume"),
            ("Other", "Right Output Volume"),
            ("Other", "Recording Mic1 Level"),
            ("Other", "Recording Mic2 Level"),
            ("Other", "Message Recording1 String"),
            ("Other", "Message Recording2 String"),
            ("Other", "NumRecording Channels1"),
            ("Other", "NumRecording Channels2"),
            ("Other", "DVK RecordingBits"),
            ("Other", "API String"),
            ("Other", "API Recording String"),
            ("Other", "Radio1 MuteMic"),
            ("Other", "Radio2 MuteMic"),
            ("Other", "IsRadioCodecRadio1"),
            ("Other", "IsRadioCodecRadio2"),
            // [Other] 声音开关
            ("Other", "Play Dupe Sound"),
            ("Other", "Play QSOError Sound"),
            ("Other", "Play Mult Sound"),
            ("Other", "Play MultiMult Sound"),
            ("Other", "Play IsSplit Sound"),
            // [PSK] / [SO2R/V]
            ("PSK", "PSKSoundCardNum1"),
            ("PSK", "PSKSoundCardNum2"),
            ("PSK", "PSKwSoundCH1"),
            ("PSK", "PSKwSoundCH2"),
            ("SO2R/V", "SO2R Sound Card"),
            ("SO2R/V", "SO2R Sound Control"),
        ];

        Assert.AreEqual(55, catalogAudioKeys.Length, "清单条数与 C9 证据文件不一致（证据变了就同步这里）");

        foreach (var (section, key) in catalogAudioKeys)
        {
            Assert.IsTrue(N1mmIniWhitelist.IsPersonal(section, key),
                $"[{section}] {key} 应归个人层（C9 实测键名清单）");
        }
    }

    [TestMethod]
    public void Audio_AC8_catalog_keys_match_case_insensitively_and_keep_spelling()
    {
        // 匹配忽略大小写（Windows INI 语义），但合成输出保留原始拼写（白名单只做判定）
        Assert.IsTrue(N1mmIniWhitelist.IsPersonal("Other", "tx sound card"));
        Assert.IsTrue(N1mmIniWhitelist.IsPersonal("Other", "SOUND LEVEL"));
        Assert.IsTrue(N1mmIniWhitelist.IsPersonal("other", "Left Output Volume"));
        Assert.IsTrue(N1mmIniWhitelist.IsPersonal("SO2R/V", "so2r sound control"));
    }

    [TestMethod]
    public void Audio_AC4_non_audio_keys_stay_shared()
    {
        (string Section, string Key)[] sharedKeys =
        [
            ("Configurer", "Contest Type"),
            ("Configurer", "DXLog Name"),
            ("Multi User", "MultiOp Mode"),
            ("RTC", "RTCEnable"),
            ("Digital", "DigitalMode"),
            ("Digital", "Digiwindowfont"),
        ];

        foreach (var (section, key) in sharedKeys)
        {
            Assert.IsFalse(N1mmIniWhitelist.IsPersonal(section, key),
                $"[{section}] {key} 不是音频/设备类键，必须仍归共享层（音频规则不得越界）");
        }
    }

    /// <summary>
    /// **宽模式越界的专门哨兵**（AC4 之外另立一条）：这两个键在 <c>[Digital]</c> 段、名字里带
    /// <c>font</c>/<c>color</c>，看起来像"界面/音频的邻居"，但既不是音频、也不是本票范围。
    /// 它们必须仍归共享层 —— 一旦哪天有人把模式改宽（例如 <c>*Device*</c>、<c>*Font*</c>），
    /// 这条会先红，而不是等到共享层被吞掉才发现。
    /// </summary>
    [TestMethod]
    public void AudioRulesDoNotSwallow_digital_lookalike_keys_stay_shared()
    {
        Assert.IsFalse(N1mmIniWhitelist.IsPersonal("Digital", "Digiwindowfontsize"),
            "[Digital] Digiwindowfontsize 是界面字号，不是音频/设备键 → 必须仍归共享层");
        Assert.IsFalse(N1mmIniWhitelist.IsPersonal("Digital", "DigiRXBackcolor"),
            "[Digital] DigiRXBackcolor 是界面颜色，不是音频/设备键 → 必须仍归共享层");
    }

    [TestMethod]
    public void Audio_AC5_shared_audio_entries_never_override_local()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root, localText: AudioLocal(), sharedText: AudioShared());

        var outcome = Synthesize(layout);

        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);
        var text = File.ReadAllText(layout.LocalIniPath);

        // 本机值胜出（共享层给了不同的值，一行都不许覆盖）
        StringAssert.Contains(text, "Use LoggerPlus Audio=True", text);
        StringAssert.Contains(text, "IsMuteMic=False", text);
        StringAssert.Contains(text, "IsRadioCodec=True", text);
        StringAssert.Contains(text, "IsRadioCodec 1=False", text);
        StringAssert.Contains(text, @"Letters File Path=C:\MYWAVDIR\", text);
        StringAssert.Contains(text, "InputMixerDevice=Microphone (USB Audio)", text);
        StringAssert.Contains(text, "OutputMixerDevice=Speakers (USB Audio)", text);
        StringAssert.Contains(text, "WaveOutputDeviceNumber=5", text);

        // 输出保留原始拼写：两种拼写各自逐字保留，没有被归一化
        StringAssert.Contains(text, "DVKSoundCard=DVK Upper", text);
        StringAssert.Contains(text, "DVKSoundcard=DVK Lower", text);

        Assert.IsFalse(text.Contains("Use LoggerPlus Audio=False", StringComparison.Ordinal),
            "共享层的音频开关覆盖了本机值：" + text);
        Assert.IsFalse(text.Contains("IsMuteMic=True", StringComparison.Ordinal),
            "共享层的 IsMuteMic 覆盖了本机值：" + text);
        Assert.IsFalse(text.Contains("IsRadioCodec=False", StringComparison.Ordinal),
            "共享层的 IsRadioCodec 覆盖了本机值：" + text);
        Assert.IsFalse(text.Contains("IsRadioCodec 1=True", StringComparison.Ordinal),
            "共享层的 IsRadioCodec 1 覆盖了本机值：" + text);
        Assert.IsFalse(text.Contains("{WAVDIR}", StringComparison.Ordinal),
            "共享层的 Letters File Path 覆盖了本机 WAV 目录：" + text);
        Assert.IsFalse(text.Contains("SHARED-MIXER", StringComparison.Ordinal), "共享层设备覆盖了本机值：" + text);
        Assert.IsFalse(text.Contains("SHARED-OUT-MIXER", StringComparison.Ordinal), "共享层设备覆盖了本机值：" + text);
        Assert.IsFalse(text.Contains("WaveOutputDeviceNumber=99", StringComparison.Ordinal),
            "共享层设备编号覆盖了本机值：" + text);
        Assert.IsFalse(text.Contains("SHARED-DVK-UPPER", StringComparison.Ordinal), "共享层声卡覆盖了本机值：" + text);
        Assert.IsFalse(text.Contains("SHARED-DVK-LOWER", StringComparison.Ordinal), "共享层声卡覆盖了本机值：" + text);

        // C9：带空格的 "Sound Card" 与电平类键（C8 漏掉的那一片）同样取本机值
        StringAssert.Contains(text, "TX Sound Card=5", text);
        StringAssert.Contains(text, "TX Sound Card 1 String=TASCAM", text);
        StringAssert.Contains(text, "Sound Level=40000", text);
        StringAssert.Contains(text, "Left Output Volume=0.5", text);
        Assert.IsFalse(text.Contains("TX Sound Card=99", StringComparison.Ordinal), "共享层 TX Sound Card 覆盖了本机值：" + text);
        Assert.IsFalse(text.Contains("SHARED-DEVICE", StringComparison.Ordinal), "共享层设备名覆盖了本机值：" + text);
        Assert.IsFalse(text.Contains("Sound Level=99999", StringComparison.Ordinal), "共享层 Sound Level 覆盖了本机值：" + text);
        Assert.IsFalse(text.Contains("Left Output Volume=0.99", StringComparison.Ordinal), "共享层音量覆盖了本机值：" + text);
    }

    [TestMethod]
    public void Audio_AC5_non_audio_entries_still_take_shared_values()
    {
        using var root = new ConfigTempRoot();
        var layout = new ConfigLayout(root, localText: AudioLocal(), sharedText: AudioShared());

        var outcome = Synthesize(layout);

        Assert.AreEqual(ConfigSynthesisStatus.Succeeded, outcome.Status, outcome.Message);
        var text = File.ReadAllText(layout.LocalIniPath);

        // 同一个 fixture 再验一次 AC4（合成层面）：非音频键仍走共享层
        StringAssert.Contains(text, "Contest Type=CN-CLUB", text);
        StringAssert.Contains(text, "DXLog Name=CNCLUB", text);
        StringAssert.Contains(text, "MultiOp Mode=Single", text);
        Assert.IsFalse(text.Contains("Contest Type=DX-SHARED-BASELINE", StringComparison.Ordinal),
            "非音频键没有取共享层值（音频规则越界了？）：" + text);
    }

    [TestMethod]
    public void Audio_AC6_ini_with_only_non_audio_keys_still_refuses()
    {
        using var root = new ConfigTempRoot();

        // 本机 ini 里只有非白名单键（两个 [Digital] 键是 AC4 的反例，不是音频键）
        var local = string.Join("\r\n", new[]
        {
            "[Configurer]",
            "Contest Type=OnlyNonWhitelist",
            "[Digital]",
            "DigitalMode=5",
            "Digiwindowfont=MS Sans Serif",
        }) + "\r\n";

        var layout = new ConfigLayout(root, localText: local);
        var files = new TrackingConfigFileSystem { RejectMutations = true };

        var outcome = Synthesize(layout, files: files);

        Assert.AreEqual(ConfigSynthesisStatus.Refused, outcome.Status, outcome.Message);
        Assert.AreEqual(ConfigSynthesisReason.WhitelistNotMatched, outcome.Reason);
        Assert.AreEqual(0, outcome.PersonalKeyMatches, "音频规则不得把非音频键算成个人层命中（fail-closed 不许变松）");
        Assert.AreEqual(0, files.Mutations.Count, "fail-closed 时一次文件变更都不许发生");
    }

    /// <summary>
    /// C8 音频/设备类 fixture（本机侧）。**在测试里内联构造**：`ConfigIniTestKit.cs` 不在 C8 的触摸集，
    /// 而共用 fixture 又是既有 28 条断言的基准（改它会连坐）。值全是构造的假值。
    /// </summary>
    private static string AudioLocal() => string.Join("\r\n", new[]
    {
        "[EntryWindow]",
        "Operator=BH4GZK",
        "",
        "[Configurer]",
        "Contest Type=DX-SHARED-BASELINE",
        "Use LoggerPlus Audio=True",
        "IsMuteMic=False",
        "IsRadioCodec=True",
        "IsRadioCodec 1=False",
        @"Letters File Path=C:\MYWAVDIR\",
        "DVKSoundCard=DVK Upper",
        "DVKSoundcard=DVK Lower",
        "",
        "[Radio1]",
        "InputMixerDevice=Microphone (USB Audio)",
        "OutputMixerDevice=Speakers (USB Audio)",
        "WaveOutputDeviceNumber=5",
        "",
        // C9：C8 漏掉的"带空格 Sound Card"与电平类键（实测键名，见 C9 清单）
        "[Other]",
        "TX Sound Card=5",
        "TX Sound Card 1 String=TASCAM",
        "Sound Level=40000",
        "Left Output Volume=0.5",
    }) + "\r\n";

    /// <summary>C8 音频/设备类 fixture（共享侧）：同一批键给**不同值**，用来判定"取本机值"。</summary>
    private static string AudioShared() => string.Join("\r\n", new[]
    {
        "[Configurer]",
        "Contest Type=CN-CLUB",
        "Use LoggerPlus Audio=False",
        "IsMuteMic=True",
        "IsRadioCodec=False",
        "IsRadioCodec 1=True",
        @"Letters File Path={WAVDIR}\",
        "DXLog Name=CNCLUB",
        "DVKSoundCard=SHARED-DVK-UPPER",
        "DVKSoundcard=SHARED-DVK-LOWER",
        "",
        "[Radio1]",
        "InputMixerDevice=SHARED-MIXER",
        "OutputMixerDevice=SHARED-OUT-MIXER",
        "WaveOutputDeviceNumber=99",
        "",
        "[Other]",
        "TX Sound Card=99",
        "TX Sound Card 1 String=SHARED-DEVICE",
        "Sound Level=99999",
        "Left Output Volume=0.99",
        "",
        "[Multi User]",
        "MultiOp Mode=Single",
    }) + "\r\n";

    // --------------------------------------------------------------- helpers

    private static ConfigSynthesisOutcome Synthesize(
        ConfigLayout layout,
        FakeProcessChecker? checker = null,
        IConfigFileSystem? files = null,
        Action<string>? log = null,
        IN1mmUserDirectoryLocator? locator = null)
    {
        var service = new ConfigSynthesisService(
            checker ?? new FakeProcessChecker(),
            locator ?? ConfigLocators.For(layout.UserDirectory),
            files ?? PhysicalConfigFileSystem.Instance,
            () => FixedNow,
            log);

        return service.Synthesize(layout.SharedIniPath);
    }

    /// <summary>结果/共享层里的"非白名单、非凭据"键集合（段名+键名，忽略大小写）。</summary>
    private static HashSet<string> NonPersonalKeySet(string iniText)
    {
        var document = IniDocument.Parse(iniText);

        return document.Lines
            .Where(line => line.Kind == IniLineKind.KeyValue && line.Section is not null && line.Key is not null)
            .Where(line => !N1mmIniWhitelist.IsPersonal(line.Section, line.Key!))
            .Select(line => line.Section!.ToUpperInvariant() + "|" + line.Key!.ToUpperInvariant())
            .ToHashSet();
    }
}
