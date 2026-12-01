using System.Text;
using System.Text.RegularExpressions;
using ClubN1MM.Client.Config;
using ClubN1MM.Client.Data;
using ClubN1MM.Client.Storage;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// C20 / D3 —— "备份 + 原子替换"与"备份命名"必须只有一处出处
/// （票：<c>tickets/C20-atomic-replace-and-cancellation.md</c>）。
///
/// <para>本文件判的是**抽取本身**：命名唯一、语义等价、策略显式、重复实现删净。
/// 策略在真实编排里的效果另有 C12 的 12 条数据落地用例与 T5 的全部配置用例守着 ——
/// 它们必须原地全绿（AC2 的"各自原有用例"）。</para>
/// </summary>
[TestClass]
public sealed class AtomicReplaceTests
{
    /// <summary>固定时钟：备份名与秒边界、时区无关（与 C12 / T5 用例同一口径）。</summary>
    private static readonly DateTime FixedNow = new(2026, 12, 1, 12, 0, 0);

    private const string FixedStamp = "20261201120000";

    /// <summary>本工程的读写口径：UTF-8 无 BOM（与 <see cref="PhysicalConfigFileSystem"/> 一致）。</summary>
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    // ---------------------------------------------------------------- AC1（唯一命名）

    [TestMethod]
    public void AC1_backup_name_is_the_single_definition_of_the_bak_format()
    {
        using var root = new ConfigTempRoot();
        var target = root.Combine("N1MM Logger.ini");

        // 真机文件名带空格（AGENTS.md 硬事实）：命名后缀不能把路径当模板玩花样
        Assert.AreEqual(target + ".bak-" + FixedStamp, AtomicReplace.BackupName(target, FixedNow),
            "备份名必须是 <实际命中的文件名>.bak-yyyyMMddHHmmss");

        // 数据侧那个 public const 必须**指回**这一处。注意：这条只比**值**（const 会在编译期折成字面量），
        // 所以"这里又写了一遍 ".bak-" 字面量"是抓不到的 —— 那由下面的源码守卫
        // `AC1_duplicate_implementations_are_gone_and_file_dot_replace_never_returns` 负责。
        Assert.AreEqual(AtomicReplace.BackupInfix, DataPackageApplyService.BackupInfix,
            "两处的值必须一致（是否仍是转发常量见源码守卫）");
    }

    // ---------------------------------------------------------------- AC1（备份 + 原子替换）

    [TestMethod]
    public void AC1_replace_with_backup_backs_up_then_atomically_replaces()
    {
        using var root = new ConfigTempRoot();
        var target = root.Combine("master.scp");
        var staging = root.Combine("master.scp.deadbeef.staged");
        var backup = AtomicReplace.BackupName(target, FixedNow);

        File.WriteAllText(target, "OLD-MASTER-SCP\r\n", Utf8);
        File.WriteAllText(staging, "NEW-MASTER-SCP\r\n", Utf8);

        AtomicReplace.ReplaceWithBackup(staging, target, backup);

        Assert.AreEqual("OLD-MASTER-SCP\r\n", File.ReadAllText(backup, Utf8), "备份必须是**替换前**的完整内容");
        Assert.AreEqual("NEW-MASTER-SCP\r\n", File.ReadAllText(target, Utf8), "目标必须是**替换后**的完整内容");
        Assert.IsFalse(File.Exists(staging), "替换用的是 Move —— 暂存位必须消失，不许留半份");
    }

    [TestMethod]
    public void AC1_replace_with_backup_without_backup_path_is_the_first_landing()
    {
        // D2 / C19：首次落地没有旧内容可备 → backupPath 为 null 时**只许移动**，
        // 绝不许凭空造出 *.bak-*（那会让"新机器首次落地"多出无意义的备份垃圾）。
        using var root = new ConfigTempRoot();
        var target = root.Combine("wl_cty.dat");
        var staging = root.Combine("wl_cty.dat.deadbeef.staged");
        File.WriteAllText(staging, "NEW-CTY\r\n", Utf8);

        AtomicReplace.ReplaceWithBackup(staging, target, backupPath: null);

        Assert.AreEqual("NEW-CTY\r\n", File.ReadAllText(target, Utf8));
        Assert.AreEqual(0, Directory.GetFiles(root.Root, "*.bak-*").Length, "没有 backupPath 就不得产生备份");
        Assert.IsFalse(File.Exists(staging));
    }

    [TestMethod]
    public void AC1_try_delete_file_is_idempotent_and_clears_readonly()
    {
        using var root = new ConfigTempRoot();
        var path = root.Combine("master.scp.bak-20261201120000");

        // 不存在也算成功（清理路径必须幂等，否则"清理失败"会盖住原始异常）
        AtomicReplace.TryDeleteFile(path);

        File.WriteAllText(path, "x", Utf8);
        // 备份会继承目标的只读属性（File.Copy 带属性）→ 不清掉就删不动
        File.SetAttributes(path, FileAttributes.ReadOnly);

        AtomicReplace.TryDeleteFile(path);

        Assert.IsFalse(File.Exists(path), "只读残留也必须删得掉（否则失败路径会留下删不掉的备份垃圾）");
    }

    // ---------------------------------------------------------------- AC2（策略显式）

    [TestMethod]
    public void AC2_data_policy_fail_refuses_a_taken_backup_name()
    {
        // 数据落地（C12 AC5）：同一秒已有备份占着名字 → 响亮失败，绝不覆盖、绝不顺延，
        // 更不许动那份既有的备份（它可能是并发落地或别的调用方建的）。
        using var root = new ConfigTempRoot();
        var target = root.Combine("master.scp");
        var occupied = AtomicReplace.BackupName(target, FixedNow);

        var ex = Assert.ThrowsException<IOException>(() => AtomicReplace.ResolveBackupPath(
            target, FixedNow, BackupCollision.Fail, p => string.Equals(p, occupied, StringComparison.Ordinal)));

        StringAssert.Contains(ex.Message, "备份", "消息里必须说清是备份重名（运维据此判断）：" + ex.Message);
        Assert.AreEqual(target + ".bak-" + FixedStamp, occupied);
    }

    [TestMethod]
    public void AC2_config_policy_suffix_walks_to_dash_2_and_dash_3()
    {
        // 配置合成（T5）：重名**顺延** -2 / -3…（这是故意的差异，不是本票要抹平的东西）
        using var root = new ConfigTempRoot();
        var target = root.Combine("N1MM Logger.ini");
        var baseBackup = AtomicReplace.BackupName(target, FixedNow);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { baseBackup };

        string Resolve() => AtomicReplace.ResolveBackupPath(
            target, FixedNow, BackupCollision.Suffix, p => taken.Contains(p));

        Assert.AreEqual(baseBackup + "-2", Resolve(), "第一个被占 → 顺延 -2");
        taken.Add(baseBackup + "-2");
        Assert.AreEqual(baseBackup + "-3", Resolve(), "前两个被占 → 顺延 -3");
    }

    [TestMethod]
    public void AC2_replace_with_backup_never_overwrites_an_existing_backup()
    {
        // 助手自身的安全网（与策略无关）：备份路径已存在时一律拒绝，并由调用方决定怎么表达。
        using var root = new ConfigTempRoot();
        var target = root.Combine("master.scp");
        var staging = root.Combine("master.scp.deadbeef.staged");
        var existingBackup = AtomicReplace.BackupName(target, FixedNow);
        const string ExistingBackupBytes = "EXISTING-BACKUP-MUST-SURVIVE\r\n";

        File.WriteAllText(target, "OLD\r\n", Utf8);
        File.WriteAllText(staging, "NEW\r\n", Utf8);
        File.WriteAllText(existingBackup, ExistingBackupBytes, Utf8);

        Assert.ThrowsException<IOException>(
            () => AtomicReplace.ReplaceWithBackup(staging, target, existingBackup));

        Assert.AreEqual(ExistingBackupBytes, File.ReadAllText(existingBackup, Utf8), "既有备份必须原样保留");
        Assert.AreEqual("OLD\r\n", File.ReadAllText(target, Utf8), "替换没发生 → 目标不得改动");
    }

    // ---------------------------------------------------------------- AC1 / AC2（两个真实实现共用一处）

    [TestMethod]
    public void AC2_both_physical_file_systems_back_up_and_replace_identically()
    {
        // 抽取的验收面：两个真实实现走**同一条**路径、产出**同一个**备份名。
        using var root = new ConfigTempRoot();

        var dataTarget = root.Combine("data-master.scp");
        var dataStaging = root.Combine("data-master.scp.staged");
        var configTarget = root.Combine("N1MM Logger.ini");
        var configStaging = root.Combine("N1MM Logger.ini.tmp");

        foreach (var (target, staging) in new[] { (dataTarget, dataStaging), (configTarget, configStaging) })
        {
            File.WriteAllText(target, "OLD\r\n", Utf8);
            File.WriteAllText(staging, "NEW\r\n", Utf8);
        }

        DataFiles.Replace(dataStaging, dataTarget, AtomicReplace.BackupName(dataTarget, FixedNow));
        ConfigFiles.Replace(configStaging, configTarget, AtomicReplace.BackupName(configTarget, FixedNow));

        foreach (var target in new[] { dataTarget, configTarget })
        {
            Assert.AreEqual("NEW\r\n", File.ReadAllText(target, Utf8), $"{Path.GetFileName(target)}: 替换后内容");
            Assert.AreEqual("OLD\r\n", File.ReadAllText(AtomicReplace.BackupName(target, FixedNow), Utf8),
                $"{Path.GetFileName(target)}: 备份内容");
        }

        // 触发碰撞：两边都必须**响亮失败**，而且失败必须来自共享的存在性预检
        // —— 上面的成功替换已经把两个暂存位用掉了，所以若预检消失，`File.Copy` 会以
        // ERROR_FILE_EXISTS 抛一个**同样是 IOException** 的错；只断言异常类型是分不出两者的。
        var dataCollision = Assert.ThrowsException<IOException>(() => DataFiles.Replace(
            root.Combine("scp-partial"), dataTarget, AtomicReplace.BackupName(dataTarget, FixedNow)));
        StringAssert.Contains(dataCollision.Message, "备份路径已存在",
            "数据侧必须由共享预检拒绝（不是 CopyFile 自己的报错）：" + dataCollision.Message);

        var configCollision = Assert.ThrowsException<IOException>(() => ConfigFiles.Replace(
            root.Combine("ini-partial"), configTarget, AtomicReplace.BackupName(configTarget, FixedNow)));
        StringAssert.Contains(configCollision.Message, "备份路径已存在",
            "配置侧必须由共享预检拒绝（不是 CopyFile 自己的报错）：" + configCollision.Message);
    }

    private static PhysicalDataFileSystem DataFiles => PhysicalDataFileSystem.Instance;

    private static PhysicalConfigFileSystem ConfigFiles => PhysicalConfigFileSystem.Instance;

    // ---------------------------------------------------------------- AC1（重复实现删净 · 机械守卫）

    [TestMethod]
    public void AC1_duplicate_implementations_are_gone_and_file_dot_replace_never_returns()
    {
        // 这一条防的是本票最容易走的歪路：**新增一个助手、但两处旧实现原样留着**（或只换了一半）。
        // 光看"行为对"是抓不到的 —— 两份逐字同源的代码行为当然一样。
        var root = RepoRoot();

        foreach (var relative in new[] { "src/Client/Data/PhysicalDataFileSystem.cs", "src/Client/Config/PhysicalConfigFileSystem.cs" })
        {
            var code = CodeOnly(Path.Combine(root, relative));
            StringAssert.DoesNotMatch(code, new Regex(@"File\.(Copy|Move)\s*\("),
                $"{relative} 仍在自己调用原语（= 重复实现没删净，只抽了个没人用的助手）");
        }

        // 清理助手也只许有一处。`ApiClient` 自己那份是**更弱**的拷贝（不清只读属性），
        // 所以它虽然合法地还用 File.Move（`.part` → 落点改名，与备份无关），TryDeleteFile 必须转发。
        foreach (var relative in new[]
                 {
                     "src/Client/Data/PhysicalDataFileSystem.cs",
                     "src/Client/Config/PhysicalConfigFileSystem.cs",
                     "src/Client/Api/ApiClient.cs",
                 })
        {
            StringAssert.DoesNotMatch(CodeOnly(Path.Combine(root, relative)),
                new Regex(@"static\s+void\s+TryDeleteFile\s*\([^)]*\)\s*\{"),
                $"{relative} 仍带着自己的 TryDeleteFile 实现（清理助手必须只有一处）");
        }

        // File.Replace（Win32 ReplaceFile）在本机被拒（AGENTS.md 硬事实 6）。抽取时不许为"更原子"引回来。
        var helper = Path.Combine(root, "src", "Client", "Storage", "AtomicReplace.cs");
        Assert.IsTrue(File.Exists(helper), "助手必须落在 src/Client/Storage/AtomicReplace.cs：" + helper);
        StringAssert.DoesNotMatch(CodeOnly(helper), new Regex(@"File\.Replace\s*\("),
            "原子替换只许用 File.Move(overwrite:true) —— File.Replace 在本机被拒");

        foreach (var relative in new[] { "src/Client/Data/DataPackageApplyService.cs", "src/Client/Config/ConfigSynthesisService.cs" })
        {
            var code = CodeOnly(Path.Combine(root, relative));
            // 备份命名的字面量只许出现在助手里
            StringAssert.DoesNotMatch(code, new Regex(@"""\.bak-"""),
                $"{relative} 仍在自己写字面量 \".bak-\"（命名必须只有一处）");
            // 格式化时间戳的后缀也只许有一处
            StringAssert.DoesNotMatch(code, new Regex("yyyyMMddHHmmss"),
                $"{relative} 仍在自己格式化备份时间戳");
        }
    }

    /// <summary>
    /// 只留**代码行**：剥掉 <c>///</c>、<c>//</c>、<c>/* */</c> 这些注释行。
    ///
    /// <para>为什么必须剥：上面几条断言的关键词（<c>File.Move(overwrite: true)</c>、
    /// <c>yyyyMMddHHmmss</c>、<c>".bak-"</c>）在**注释里**本来就该出现 —— 抽取后的实现靠注释解释
    /// "为什么不是 File.Replace""命名格式是什么"。不剥注释的话，写得越清楚越会红。</para>
    /// </summary>
    private static string CodeOnly(string path)
    {
        var kept = File.ReadAllLines(path, Utf8)
            .Where(line =>
            {
                var trimmed = line.TrimStart();
                return !(trimmed.StartsWith("///", StringComparison.Ordinal)
                         || trimmed.StartsWith("//", StringComparison.Ordinal)
                         || trimmed.StartsWith("/*", StringComparison.Ordinal)
                         || trimmed.StartsWith("*", StringComparison.Ordinal)
                         || trimmed.StartsWith("*/", StringComparison.Ordinal));
            });

        return string.Join('\n', kept);
    }

    /// <summary>
    /// 仓库根：由编译期的本文件路径倒推（`&lt;repo&gt;/tests/Client.Tests/AtomicReplaceTests.cs`）。
    /// 用 <see cref="System.Runtime.CompilerServices.CallerFilePathAttribute"/> 而不是 `..\..\..\..` 相对 CWD 猜，
    /// 是因为测试由 <c>dotnet &lt;dll&gt;</c> 直接跑，CWD 不一定是仓库根。
    /// </summary>
    private static string RepoRoot(
        [System.Runtime.CompilerServices.CallerFilePath] string callerFilePath = "")
    {
        var testProjectDirectory = Path.GetDirectoryName(callerFilePath)!;      // tests\Client.Tests
        return Path.GetFullPath(Path.Combine(testProjectDirectory, "..", ".."));
    }
}
