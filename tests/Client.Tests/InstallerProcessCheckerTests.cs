using System.Diagnostics;
using ClubN1MM.Client.Installer;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>装前"<c>N1MM*</c> 进程未运行"的判定（SPEC §5.5 第 4 步 / T1 实测要求）。</summary>
[TestClass]
public sealed class InstallerProcessCheckerTests
{
    [TestMethod]
    public void AC4_a_running_n1mm_process_is_detected_by_name()
    {
        var checker = new N1mmProcessChecker(
            () => [new ProcessEntry(100, "explorer"), new ProcessEntry(200, "N1MMLogger.net")]);

        Assert.AreEqual("N1MMLogger.net", checker.FindRunningN1mmProcess());
    }

    [TestMethod]
    public void AC4_name_matching_is_case_insensitive_and_prefix_based()
    {
        Assert.IsTrue(N1mmProcessChecker.IsN1mmProcessName("N1MMLogger.net"));
        Assert.IsTrue(N1mmProcessChecker.IsN1mmProcessName("n1mmlogger"));
        Assert.IsTrue(N1mmProcessChecker.IsN1mmProcessName("N1MM"));
        Assert.IsFalse(N1mmProcessChecker.IsN1mmProcessName("ClubN1MM.Client"), "本客户端不是 N1MM，不能被自己挡住");
        Assert.IsFalse(N1mmProcessChecker.IsN1mmProcessName("notN1MM"));
        Assert.IsFalse(N1mmProcessChecker.IsN1mmProcessName(""));
        Assert.IsFalse(N1mmProcessChecker.IsN1mmProcessName(null));
    }

    [TestMethod]
    public void AC4_nothing_running_returns_null_not_an_empty_string()
    {
        var checker = new N1mmProcessChecker(() => [new ProcessEntry(1, "explorer"), new ProcessEntry(2, "ClubN1MM.Client")]);

        Assert.IsNull(checker.FindRunningN1mmProcess());
    }

    [TestMethod]
    public void AC4_the_client_never_blocks_itself_even_if_it_were_named_n1mm_something()
    {
        // 自伤保护：万一进程名被改成 N1MM 开头，也把"自己"排掉
        var checker = new N1mmProcessChecker(
            () => [new ProcessEntry(4242, "N1MMUpdater")],
            selfProcessId: 4242);

        Assert.IsNull(checker.FindRunningN1mmProcess());
    }

    [TestMethod]
    public void AC4_real_enumerator_on_this_machine_is_consistent_with_the_process_table()
    {
        // 真枚举器只读进程表；本机没装/没跑 N1MM 时必须是 null，跑着就必须给出一个 N1MM 开头的名字。
        var checker = new N1mmProcessChecker();
        var found = checker.FindRunningN1mmProcess();

        var expected = Process.GetProcesses()
            .Where(p =>
            {
                using (p)
                {
                    try
                    {
                        return N1mmProcessChecker.IsN1mmProcessName(p.ProcessName) && p.Id != Environment.ProcessId;
                    }
                    catch
                    {
                        return false;
                    }
                }
            })
            .Any();

        Assert.AreEqual(expected, found is not null, $"真枚举与进程表不一致（found={found ?? "<null>"}）");
        if (found is not null)
        {
            Assert.IsTrue(N1mmProcessChecker.IsN1mmProcessName(found));
            Console.WriteLine($"        本机实测在跑的 N1MM 进程：{found}");
        }
        else
        {
            Console.WriteLine("        本机实现在跑的 N1MM 进程：无");
        }
    }
}
