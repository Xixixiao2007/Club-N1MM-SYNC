using ClubN1MM.Client.Installer;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// 真进程路径：<c>installer.exe /S</c> 起得来、等得到、退出码拿得准（AC3 的机械部分）。
///
/// 用**真 .cmd 假安装器**（票面要求），且 runner 用 <c>elevate:false</c> ——
/// 自动化测试绝不触发 UAC（真机那一次走 <c>-Verb RunAs</c>，见 .scratch/evidence/T4.md）。
/// </summary>
[TestClass]
public sealed class InstallerProcessRunnerTests
{
    [TestMethod]
    public async Task AC3_real_process_is_started_with_the_silent_switch_and_its_exit_code_is_captured()
    {
        using var temp = new TempRoot("runner");
        var installer = new CmdFakeInstaller(temp.Root, exitCode: 1223);

        var result = await new ProcessInstallerRunner(elevate: false)
            .RunAsync(installer.ScriptPath, ProcessInstallerRunner.DefaultSilentArguments);

        Assert.IsTrue(result.Launched, result.Diagnostic);
        Assert.IsFalse(result.TimedOut);
        Assert.AreEqual(1223, result.ExitCode, "T1 实测的那个退出码必须能原样取到");
        Assert.IsTrue(installer.Ran, "安装器进程应真的跑过（标记文件是唯一硬证据）");
        StringAssert.Contains(File.ReadAllText(installer.MarkerPath), "args=/S", "静默参数要真的传给安装器");
        StringAssert.Contains(result.Describe(), "退出码 1223");
    }

    [TestMethod]
    public async Task AC3_a_zero_exit_code_is_also_just_a_number_not_a_verdict()
    {
        using var temp = new TempRoot("runner-zero");
        var installer = new CmdFakeInstaller(temp.Root, exitCode: 0);

        var result = await new ProcessInstallerRunner(elevate: false)
            .RunAsync(installer.ScriptPath, "/S");

        Assert.AreEqual(0, result.ExitCode);
        Assert.IsTrue(result.Launched);
        // runner 不提供任何"是否成功"的判断：结论由版本复查给出（见 ProgramInstallServiceTests）
        Assert.AreEqual(0, result.ExitCode);
    }

    [TestMethod]
    public async Task AC4_a_missing_installer_reports_not_launched_instead_of_throwing()
    {
        using var temp = new TempRoot("runner-missing");
        var missing = temp.Combine("does-not-exist.exe");

        var result = await new ProcessInstallerRunner(elevate: false).RunAsync(missing, "/S");

        Assert.IsFalse(result.Launched);
        Assert.IsNull(result.ExitCode, "没起来就没有退出码，不能编一个");
        StringAssert.Contains(result.Diagnostic, "不存在");
        StringAssert.Contains(result.Describe(), "未启动");
    }

    [TestMethod]
    public void AC3_production_default_is_elevated_and_silent()
    {
        // D9：默认路径走 UAC 提权；静默开关是 T1 实测生效的那一个
        Assert.AreEqual("/S", ProcessInstallerRunner.DefaultSilentArguments);
        Assert.IsTrue(new ProcessInstallerRunner().Elevates, "生产默认必须提权（安装写 Program Files）");
        Assert.IsFalse(new ProcessInstallerRunner(elevate: false).Elevates);
    }

    [TestMethod]
    public void AC3_installer_arguments_default_to_slash_S_on_the_service_too()
    {
        using var temp = new TempRoot("service-args");
        var service = new ProgramInstallService(
            TestProbes.From(new DelegateVersionReader(() => null)),
            new ProgramPackageCache(new InstallerCache(temp.Combine("cache")), new FakeByteSource([])),
            new FakeProcessChecker(),
            new CmdFakeInstaller(temp.Root));

        Assert.AreEqual("/S", service.InstallerArguments);
    }
}
