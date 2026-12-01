using ClubN1MM.Client.Config;
using ClubN1MM.Client.Data;
using ClubN1MM.Client.Installer;
using ClubN1MM.Client.Security;
using ClubN1MM.Client.Storage;
using ClubN1MM.Client.Update;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// T15 AC3：`--check` 的结局落盘 —— 单行、UTC、有界、写失败不拖累退出码。
///
/// 这里测的是**日志本体**（真文件 I/O，临时目录）与**接线**（<see cref="UpdateCheckRunner.RunAsync"/>
/// 的末位可选参数）。时钟注入固定值，所以行内容可逐字符断言。
/// </summary>
[TestClass]
public sealed class UpdateCheckLogTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 11, 3, 9, 15, 42, TimeSpan.Zero);

    // ---------- 本地小工具（只在本文件用） ----------

    private static UpdateCheckLog NewLog(TempRoot temp)
        => new(temp.Combine(UpdateCheckLog.FileName), () => FixedNow);

    private static ProgramInstallOutcome Install(ProgramInstallStatus status, ProgramInstallReason reason, string message = "测试结局")
        => new(status, reason, message, null, null, null, null, null, null, TimeSpan.Zero);

    private static ClientSettingsStore StoreAt(TempRoot temp)
        => new(new DpapiTokenProtector(), Path.Combine(temp.Root, "ClubN1MM"));

    /// <summary>未注册周期：什么设置都没有 → 退出码 2（且绝不装配会话）。</summary>
    private static UpdateCycle NotEnrolledCycle(TempRoot temp)
        => new(StoreAt(temp), (_, _) => throw new InvalidOperationException("未注册不该装配会话"));

    /// <summary>已注册但无需动作（冻结）→ 退出码 0。</summary>
    private static UpdateCycle FrozenCycle(TempRoot temp)
    {
        var store = StoreAt(temp);
        store.Save(new ClientSettings { ServerUrl = "http://127.0.0.1:65535" }, "token-t15");
        return new UpdateCycle(
            store,
            (_, _) => new UpdateSession(_ => Task.FromResult(
                Install(ProgramInstallStatus.Skipped, ProgramInstallReason.Frozen, "服务器处于冻结窗口"))));
    }

    /// <summary>写日志就抛的假件：AC3 的"写日志失败不得影响退出码"必须在不信任实现的前提下成立。</summary>
    private sealed class ThrowingLog : IUpdateCheckLog
    {
        public bool TryAppend(UpdateCycleOutcome outcome, int exitCode)
            => throw new InvalidOperationException("模拟：日志写入故障");

        public bool TryAppend(ScheduledTaskResult registration)
            => throw new InvalidOperationException("模拟：日志写入故障");
    }

    private static string[] Lines(string text)
        => text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

    // ---------- 行格式 ----------

    [TestMethod]
    public void AC3_append_writes_one_utc_status_reason_exit_line()
    {
        using var temp = new TempRoot("t15-log-shape");
        var log = NewLog(temp);
        var outcome = new UpdateCycleOutcome(
            UpdateCycleStatus.Skipped,
            "已是最新",
            Install(ProgramInstallStatus.Skipped, ProgramInstallReason.Frozen));

        Assert.IsTrue(log.TryAppend(outcome, 0), "正常路径必须报告写入成功");

        var text = File.ReadAllText(log.FilePath);
        Assert.AreEqual(
            "2026-11-03T09:15:42Z status=Skipped reason=Frozen exit=0 config=- data=-",
            text.TrimEnd('\n', '\r'),
            "单行、UTC ISO-8601 时间 + 既有四项 + 同行追加的两步标识（T15 AC3；D24 改成五项）；"
            + "没装配两步时与 stdout 一样写占位符");
        Assert.AreEqual(1, Lines(text).Length, "一次 --check 只追加一行");
    }

    // ---------- C18：同一行记上配置/数据两步（D24） ----------

    [TestMethod]
    public void AC1_a_full_cycle_writes_exactly_one_line_with_five_fields()
    {
        using var temp = new TempRoot("c18-log-five-fields");
        var log = NewLog(temp);
        var outcome = new UpdateCycleOutcome(
            UpdateCycleStatus.Skipped,
            "已是最新",
            Install(ProgramInstallStatus.Skipped, ProgramInstallReason.Frozen),
            new ConfigStepOutcome(nameof(ConfigApplyStatus.Applied), "配置已生效", Apply: null),
            new DataStepOutcome(nameof(DataPackageApplyStatus.Applied), "数据已一致", Apply: null));

        Assert.IsTrue(log.TryAppend(outcome, 0), "正常路径必须报告写入成功");

        var text = File.ReadAllText(log.FilePath);
        Assert.AreEqual(
            "2026-11-03T09:15:42Z status=Skipped reason=Frozen exit=0 config=applied data=applied",
            text.TrimEnd('\n', '\r'),
            "一次周期仍然恰好一行：既有四项顺序不变 + 同行追加两步标识（AC1/AC4①）");
        Assert.AreEqual(1, Lines(text).Length, "一次 --check 只追加一行（D24：不另起一行）");
    }

    [TestMethod]
    public void AC2_the_step_names_are_one_closed_vocabulary_shared_by_both_steps()
    {
        // AC2 / D24：config= 与 data= 的值域是**同一个固定词表**，且只由 UpdateCheckLog.StepName 产出。
        // 这里把三个枚举的全部稳定名逐个钉住 —— 将来加结局时这条会红，逼着"词汇表变更一次一条、可回溯"。
        // 每行都带**所属枚举**：否则"只给某个枚举加了一个名字与另一个枚举相同的结局"会漏过绿灯。
        var expected = new (Type Step, string Status, string Token)[]
        {
            (typeof(ConfigApplyStatus), nameof(ConfigApplyStatus.Applied), "applied"),
            (typeof(ConfigApplyStatus), nameof(ConfigApplyStatus.RefusedNotInstalled), "refused-not-installed"),
            (typeof(ConfigApplyStatus), nameof(ConfigApplyStatus.RefusedN1mmRunning), "refused-n1mm-running"),
            (typeof(ConfigApplyStatus), nameof(ConfigApplyStatus.RefusedSynthesis), "refused-synthesis"),
            (typeof(ConfigApplyStatus), nameof(ConfigApplyStatus.FailedDownload), "failed-download"),
            (typeof(ConfigApplyStatus), nameof(ConfigApplyStatus.FailedChecksum), "failed-checksum"),
            (typeof(ConfigApplyStatus), nameof(ConfigApplyStatus.FailedSynthesis), "failed-synthesis"),
            (typeof(DataPackageApplyStatus), nameof(DataPackageApplyStatus.Applied), "applied"),
            (typeof(DataPackageApplyStatus), nameof(DataPackageApplyStatus.RefusedNotInstalled), "refused-not-installed"),
            (typeof(DataPackageApplyStatus), nameof(DataPackageApplyStatus.RefusedUnknownFile), "refused-unknown-file"),
            (typeof(DataPackageApplyStatus), nameof(DataPackageApplyStatus.RefusedEmptyPackage), "refused-empty-package"),
            (typeof(DataPackageApplyStatus), nameof(DataPackageApplyStatus.FailedDownload), "failed-download"),
            (typeof(DataPackageApplyStatus), nameof(DataPackageApplyStatus.FailedChecksum), "failed-checksum"),
            (typeof(DataPackageApplyStatus), nameof(DataPackageApplyStatus.FailedWrite), "failed-write"),
            (typeof(UpdateStepSkipReason), nameof(UpdateStepSkipReason.Skipped), "skipped"),
            (typeof(UpdateStepSkipReason), nameof(UpdateStepSkipReason.NotOffered), "not-offered"),
            (typeof(UpdateStepSkipReason), nameof(UpdateStepSkipReason.NotEnrolled), "not-enrolled"),
            (typeof(UpdateStepSkipReason), nameof(UpdateStepSkipReason.CheckFailed), "check-failed"),
            (typeof(UpdateStepSkipReason), nameof(UpdateStepSkipReason.NotWired), "not-wired"),
        };

        foreach (var (_, status, token) in expected)
        {
            Assert.AreEqual(token, UpdateCheckLog.StepName(status), $"步骤稳定名 {status} 的日志标识");
        }

        // 闭集的第一半：**每个枚举各自**的每个取值都在词表里有一条（少一条 → 这里红）。
        // 按枚举分组比对，而不是先按名字去重：后者对"两个枚举有同名结局"的重复是瞎的。
        foreach (var step in new[] { typeof(ConfigApplyStatus), typeof(DataPackageApplyStatus), typeof(UpdateStepSkipReason) })
        {
            CollectionAssert.AreEquivalent(
                Enum.GetNames(step),
                expected.Where(e => e.Step == step).Select(e => e.Status).ToArray(),
                $"{step.Name} 的每一个结局都必须在词表里恰好有一条（新增结局时这条会红）");
        }

        // 闭集的第二半：词表值的形状（AC2 的"固定、纯 ASCII、不含空格"是**值域本身**的要求，
        // 不是靠 Flatten 事后压平出来的观感）
        foreach (var (_, _, token) in expected)
        {
            Assert.IsTrue(
                token.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'),
                $"词表值 {token} 必须是纯 ASCII 小写 kebab");
        }

        // 与 C17 同源：C17 的稳定名本身就是 kebab，本变换必须幂等、且两条路径收敛到同一个字符串
        Assert.AreEqual(
            "refused-empty-package",
            UpdateCheckLog.StepName("refused-empty-package"),
            "C17 已有的稳定名必须原样通过（变换幂等）");
        Assert.AreEqual(
            UpdateCheckLog.StepName(nameof(DataPackageApplyStatus.RefusedEmptyPackage)),
            UpdateCheckLog.StepName("refused-empty-package"),
            "C17 的例外映射与本函数的机械变换必须收敛到同一个标识（AC2：不得两处各拼一份）");

        // 值域是闭集：非词表输入（自由文本 / 带空格 / 非 ASCII / 下划线）一律折叠成固定值，
        // **绝不**把原文写进日志 —— 否则"词表固定"就只是"看起来没空格"。
        foreach (var junk in new[] { "a b", "配置已生效", "Applied,", "not_wired", "refused empty package" })
        {
            Assert.AreEqual(
                "unknown",
                UpdateCheckLog.StepName(junk),
                $"非词表输入 \"{junk}\" 不得原样落盘（值域必须固定、可 grep）");
        }

        Assert.AreEqual(UpdateCheckLog.NotProvided, UpdateCheckLog.StepName(null), "没有该步结局 → 占位符");
        Assert.AreEqual(UpdateCheckLog.NotProvided, UpdateCheckLog.StepName("   "), "空白也算没有该步结局");
    }

    [TestMethod]
    public void AC4_an_abnormal_step_outcome_still_writes_one_line_with_the_right_name()
    {
        using var temp = new TempRoot("c18-log-abnormal-step");
        var log = NewLog(temp);

        // 配置步：N1MM 正在运行 → 拒绝（D7 硬约束）；数据步：零成员数据包 → C17 的 refused-empty-package。
        // 两个都是**异常结局**，但落盘仍然是一行，且标识必须正确。
        var outcome = new UpdateCycleOutcome(
            UpdateCycleStatus.Skipped,
            "已是最新",
            Install(ProgramInstallStatus.Skipped, ProgramInstallReason.Frozen),
            new ConfigStepOutcome(nameof(ConfigApplyStatus.RefusedN1mmRunning), "N1MM 正在运行，未改动任何文件", Apply: null),
            new DataStepOutcome("refused-empty-package", "零成员数据包，一个字节都没写", Apply: null));

        Assert.IsTrue(log.TryAppend(outcome, 0), "异常结局同样要落盘（日志是观测，不是功能）");

        var text = File.ReadAllText(log.FilePath);
        Assert.AreEqual(
            "2026-11-03T09:15:42Z status=Skipped reason=Frozen exit=0"
            + " config=refused-n1mm-running data=refused-empty-package",
            text.TrimEnd('\n', '\r'),
            "异常结局也只占一行，且两步标识正确（AC4②）");
        Assert.AreEqual(1, Lines(text).Length, "异常结局也不许拆成多行（D24）");
    }

    [TestMethod]
    public void AC3_reason_newlines_are_flattened_into_one_line()
    {
        using var temp = new TempRoot("t15-log-multiline");
        var log = NewLog(temp);

        // schtasks 的输出可能多行（还会带制表符）：落盘必须仍是单行（票尾第 5 条）
        var registration = new ScheduledTaskResult(
            ScheduledTaskOutcome.RegisterFailed,
            "line1\r\nline2\tline3");

        Assert.IsTrue(log.TryAppend(registration));

        var text = File.ReadAllText(log.FilePath);
        var lines = Lines(text);
        Assert.AreEqual(1, lines.Length, "换行必须被压成空格，不能把一条记录拆成多行");
        StringAssert.Contains(lines[0], "line1 line2 line3", "压平后信息不丢");
        Assert.IsFalse(text.Contains('\r'), "落盘不许留 CR");
    }

    // ---------- 有界 ----------

    [TestMethod]
    public void AC3_the_file_is_bounded_and_keeps_the_newest_lines()
    {
        using var temp = new TempRoot("t15-log-bounded");
        var log = new UpdateCheckLog(temp.Combine(UpdateCheckLog.FileName), () => FixedNow);

        // 每行 ~250 字节：800 行 ≈ 200 KB，远超 64 KB → 必然触发若干次截断
        for (var i = 0; i < 800; i++)
        {
            var line = new ScheduledTaskResult(
                ScheduledTaskOutcome.RegisterFailed,
                $"entry-{i:D4} " + new string('x', 180));
            Assert.IsTrue(log.TryAppend(line), $"第 {i} 行应写入成功");
        }

        var info = new FileInfo(log.FilePath);
        Assert.IsTrue(
            info.Length <= UpdateCheckLog.MaxBytes,
            $"单文件必须 ≤ {UpdateCheckLog.MaxBytes} 字节（AC3 有界），实际 {info.Length}");

        var text = File.ReadAllText(log.FilePath);
        var lines = Lines(text);
        StringAssert.Contains(lines[^1], "entry-0799", "最新一行必须保住");
        Assert.IsFalse(text.Contains("entry-0000", StringComparison.Ordinal), "最旧的行应被丢弃");
        Assert.IsTrue(
            lines[0].StartsWith("2026-11-03T", StringComparison.Ordinal),
            "截断必须按行对齐：保留段的首行必须从时间戳开始（不是从半行开始）");
    }

    // ---------- 写失败 ----------

    [TestMethod]
    public void AC3_a_write_failure_returns_false_instead_of_throwing()
    {
        using var temp = new TempRoot("t15-log-io-failure");
        var blocker = temp.Combine("blocker");
        File.WriteAllText(blocker, "this is a file, not a directory");

        // 父"目录"其实是个普通文件 → 内部必然 IOException
        var log = new UpdateCheckLog(Path.Combine(blocker, UpdateCheckLog.FileName), () => FixedNow);

        Assert.IsFalse(
            log.TryAppend(new ScheduledTaskResult(ScheduledTaskOutcome.Registered, "x")),
            "写失败只报告 false，绝不抛（AC3：日志是观测，不是功能）");
    }

    // ---------- 接线：Runner + 日志 ----------

    [TestMethod]
    public async Task AC3_cli_runner_appends_one_line_and_keeps_the_exit_code()
    {
        using var temp = new TempRoot("t15-log-cli");
        var log = NewLog(temp);
        var cycle = NotEnrolledCycle(temp);
        using var writer = new StringWriter();

        var exit = await UpdateCheckRunner.RunAsync(cycle, writer, log: log);

        Assert.AreEqual(2, exit, "退出码语义一字不变（未注册 = 2）");
        var lines = Lines(File.ReadAllText(log.FilePath));
        Assert.AreEqual(1, lines.Length, "每轮 --check 恰好一行");
        StringAssert.Contains(lines[0], "status=NotEnrolled");
        StringAssert.Contains(lines[0], "reason=-", "没有安装结局时与 stdout 一样写占位符");
        StringAssert.Contains(lines[0], "exit=2");
    }

    [TestMethod]
    public async Task AC3_a_throwing_log_never_changes_the_exit_code()
    {
        using var temp = new TempRoot("t15-log-throws");
        using var writer = new StringWriter();

        // 未注册 → 2；冻结 → 0。两种结局都不得因为日志抛异常而变。
        var notEnrolledExit = await UpdateCheckRunner.RunAsync(
            NotEnrolledCycle(temp), writer, log: new ThrowingLog());
        var frozenExit = await UpdateCheckRunner.RunAsync(
            FrozenCycle(temp), writer, log: new ThrowingLog());

        Assert.AreEqual(2, notEnrolledExit, "日志抛异常不得改退出码（AC3）");
        Assert.AreEqual(0, frozenExit, "同上，成功路径也不许被日志拖红");
    }

    [TestMethod]
    public async Task AC5_omitting_the_log_writes_nothing()
    {
        using var temp = new TempRoot("t15-log-absent");
        using var writer = new StringWriter();

        // 既有 3 处调用点就是这个形态：不传日志 → 一行日志都不许产生
        var exit = await UpdateCheckRunner.RunAsync(NotEnrolledCycle(temp), writer);

        Assert.AreEqual(2, exit);
        Assert.AreEqual(
            0,
            Directory.GetFiles(temp.Root, "*", SearchOption.AllDirectories).Length,
            "不传 log 就不该写任何文件（测试与既有调用点的默认行为不变）");
    }
}
