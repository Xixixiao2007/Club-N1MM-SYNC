using System.Reflection;
using ClubN1MM.Client.Versioning;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// AC2（注册表 DisplayVersion → 回退 exe FileVersion）与 AC3（两处都取不到 = 未安装，不猜）。
///
/// 两个方向都测：
/// ① 组合逻辑用可控 reader 注入，逐一钉死"优先顺序 / 回退 / 全失败"；
/// ② 两个**真 reader** 各自打真实数据源 —— 注册表读本机**真实存在**的键（本机 N1MM 的卸载键、
///    Windows 版本信息键），exe 读本测试程序集自己的真 Win32 版本资源。
///
/// ⚠ 为什么不在测试里自造注册表键：DSH 沙箱把进程降到受限完整性，
/// <c>HKEY_CURRENT_USER\Software\...</c> 的 **CreateSubKey 一律 UnauthorizedAccessException**
/// （本票实测，见 .scratch/evidence/T3.md「环境坑」）。生产代码只**读** HKLM，不需要写权限；
/// 用真实只读键反而比伪造键更接近生产路径。
/// </summary>
[TestClass]
public sealed class InstalledVersionProbeTests
{
    /// <summary>Windows 版本信息键：一定存在，且含 ProductName、不含 DisplayVersion。</summary>
    private const string WindowsVersionKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    /// <summary>可控版本来源：能决定"读得到/读不到"，并记录被调用次数以证明回退是"没问"而不是"问错了"。</summary>
    private sealed class FakeReader : IInstalledVersionReader
    {
        private readonly N1mmVersion? _value;

        public FakeReader(string name, N1mmVersion? value, string diagnostic = "fake")
        {
            SourceName = name;
            _value = value;
            FailureDiagnostic = diagnostic;
        }

        public string SourceName { get; }

        public string FailureDiagnostic { get; }

        public int ReadCount { get; private set; }

        public bool TryRead(out N1mmVersion version, out string diagnostic)
        {
            ReadCount++;
            if (_value is null)
            {
                version = default;
                diagnostic = FailureDiagnostic;
                return false;
            }

            version = _value.Value;
            diagnostic = "ok";
            return true;
        }
    }

    private static bool RealKeyExists(string keyPath)
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(keyPath, writable: false);
        return key is not null;
    }

    // ---------- ① 组合逻辑：优先顺序 / 回退 / 全失败 ----------

    [TestMethod]
    public void AC2_registry_source_wins_and_exe_is_not_even_queried()
    {
        var registry = new FakeReader("注册表 DisplayVersion", N1mmVersion.Parse("1.0.11469"));
        var exe = new FakeReader("exe FileVersion", N1mmVersion.Parse("1.0.10715"));

        var result = new InstalledVersionProbe(registry, exe).Probe();

        Assert.IsTrue(result.IsInstalled);
        Assert.AreEqual(N1mmVersion.Parse("1.0.11469"), result.Version);
        Assert.AreEqual("注册表 DisplayVersion", result.SourceName);
        Assert.AreEqual(0, exe.ReadCount, "注册表读到就不该再去读 exe");
    }

    [TestMethod]
    public void AC2_falls_back_to_exe_file_version_when_registry_missing()
    {
        var registry = new FakeReader("注册表 DisplayVersion", null, "键不存在");
        var exe = new FakeReader("exe FileVersion", N1mmVersion.Parse("1.0.10715"));

        var result = new InstalledVersionProbe(registry, exe).Probe();

        Assert.IsTrue(result.IsInstalled);
        Assert.AreEqual(N1mmVersion.Parse("1.0.10715"), result.Version);
        Assert.AreEqual("exe FileVersion", result.SourceName);
        Assert.AreEqual(1, registry.ReadCount);
        Assert.AreEqual(1, exe.ReadCount);
    }

    [TestMethod]
    public void AC3_both_sources_missing_reports_not_installed_and_keeps_evidence()
    {
        var registry = new FakeReader("注册表 DisplayVersion", null, "键 HKLM\\...\\N1MM Logger+ 不存在");
        var exe = new FakeReader("exe FileVersion", null, "文件不存在：C:\\x\\N1MMLogger.net.exe");

        var result = new InstalledVersionProbe(registry, exe).Probe();

        Assert.IsFalse(result.IsInstalled, "两处都取不到时必须判「未安装」");
        Assert.IsNull(result.Version, "未安装时不得猜测任何版本号");
        Assert.IsNull(result.SourceName);

        Assert.AreEqual(2, result.Attempts.Count);
        Assert.AreEqual("注册表 DisplayVersion", result.Attempts[0].SourceName);
        Assert.AreEqual("exe FileVersion", result.Attempts[1].SourceName);
        StringAssert.Contains(result.Attempts[1].Diagnostic, "N1MMLogger.net.exe");

        var description = result.Describe();
        StringAssert.Contains(description, "未安装");
        StringAssert.Contains(description, "注册表 DisplayVersion");
        StringAssert.Contains(description, "exe FileVersion");
    }

    [TestMethod]
    public void AC3_probe_with_no_sources_is_not_installed()
    {
        var result = new InstalledVersionProbe().ProbeOrNull();
        Assert.IsNull(result, "没有可用来源时不应返回任何版本");
    }

    [TestMethod]
    public void Probe_isolates_a_throwing_reader_and_still_falls_back()
    {
        var result = new InstalledVersionProbe(
            new ThrowingReader("注册表 DisplayVersion"),
            new FakeReader("exe FileVersion", N1mmVersion.Parse("1.0.10715"))).Probe();

        Assert.IsTrue(result.IsInstalled, "前一个来源抛异常不应拖垮整体探测");
        Assert.AreEqual(N1mmVersion.Parse("1.0.10715"), result.Version);
    }

    private sealed class ThrowingReader : IInstalledVersionReader
    {
        public ThrowingReader(string name) => SourceName = name;

        public string SourceName { get; }

        public bool TryRead(out N1mmVersion version, out string diagnostic)
            => throw new InvalidOperationException("模拟权限异常");
    }

    // ---------- ② 真注册表 reader（读本机真实键，不写注册表）----------

    [TestMethod]
    public void AC2_real_registry_reader_reads_the_actual_n1mm_display_version_on_this_machine()
    {
        // 生产默认路径：HKLM\SOFTWARE\WOW6432Node\...\Uninstall\N1MM Logger+ 的 DisplayVersion
        var keyExists = RealKeyExists(RegistryDisplayVersionReader.DefaultKeyPath);
        var reader = new RegistryDisplayVersionReader();

        var read = reader.TryRead(out var version, out var diagnostic);

        if (keyExists)
        {
            // 本机装了 N1MM（CONTEXT.md 环境事实）→ 必须真读到四段版本号
            Assert.IsTrue(read, diagnostic);
            Assert.IsTrue(version.Major >= 1, $"实得 {version}");
            Assert.IsTrue(version.Build >= 10000, $"实得 {version}（N1MM 的内部版本号至少五位数）");
            Console.WriteLine($"        本机注册表实测：{version}");
        }
        else
        {
            // 没装就必须说"不存在"，不得编造
            Assert.IsFalse(read, "键不存在时不应读到版本");
            Assert.AreEqual(N1mmVersion.Zero, version);
            StringAssert.Contains(diagnostic, "不存在");
        }
    }

    [TestMethod]
    public void AC2_real_registry_reader_reports_missing_key()
    {
        var reader = new RegistryDisplayVersionReader(
            @"SOFTWARE\ClubN1MM.Tests\DefinitelyNotThere",
            hive: RegistryHive.LocalMachine,
            view: RegistryView.Registry64);

        Assert.IsFalse(reader.TryRead(out _, out var diagnostic));
        StringAssert.Contains(diagnostic, "不存在");
    }

    [TestMethod]
    public void AC2_real_registry_reader_reports_missing_value_on_a_real_key_without_inventing_a_version()
    {
        // 真键存在（Windows 版本信息键），但没有这个值 → 必须报"没有该值"，不猜
        var reader = new RegistryDisplayVersionReader(
            WindowsVersionKey,
            valueName: "DisplayVersionNotPresent",
            hive: RegistryHive.LocalMachine,
            view: RegistryView.Registry64);

        Assert.IsFalse(reader.TryRead(out var version, out var diagnostic));
        Assert.AreEqual(N1mmVersion.Zero, version);
        StringAssert.Contains(diagnostic, "DisplayVersionNotPresent");
    }

    [TestMethod]
    public void AC2_real_registry_reader_rejects_a_real_non_version_value_and_says_why()
    {
        // 真键真值（ProductName = 形如 "Windows 10 Pro"）→ 不是版本号，必须拒绝并把原文带进诊断
        var reader = new RegistryDisplayVersionReader(
            WindowsVersionKey,
            valueName: "ProductName",
            hive: RegistryHive.LocalMachine,
            view: RegistryView.Registry64);

        Assert.IsFalse(reader.TryRead(out _, out var diagnostic));
        StringAssert.Contains(diagnostic, "ProductName", "诊断要指明是哪个值出了问题");
    }

    [TestMethod]
    public void AC2_registry_reader_default_path_is_the_wow6432node_uninstall_key()
    {
        // 票面钉死的路径，防止以后被手滑改掉
        Assert.AreEqual(
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\N1MM Logger+",
            RegistryDisplayVersionReader.DefaultKeyPath);
        Assert.AreEqual("DisplayVersion", RegistryDisplayVersionReader.DefaultValueName);
    }

    // ---------- ② 真 exe reader（本测试程序集自己的 PE 版本资源） ----------

    [TestMethod]
    public void AC2_real_exe_reader_reads_file_version_from_a_real_pe_resource()
    {
        // 本程序集 csproj 里 <Version>1.0.10715</Version> → FileVersion = 1.0.10715.0
        var assemblyPath = Assembly.GetExecutingAssembly().Location;
        Assert.IsTrue(File.Exists(assemblyPath), $"测试程序集应存在：{assemblyPath}");

        var reader = new ExeFileVersionReader(assemblyPath);

        Assert.IsTrue(reader.TryRead(out var version, out var diagnostic), diagnostic);
        Assert.AreEqual(new N1mmVersion(1, 0, 10715, 0), version);
    }

    [TestMethod]
    public void AC2_real_exe_reader_reports_missing_file()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"nope-{Guid.NewGuid():N}.exe");
        var reader = new ExeFileVersionReader(missing);

        Assert.IsFalse(reader.TryRead(out _, out var diagnostic));
        StringAssert.Contains(diagnostic, "不存在");
        StringAssert.Contains(diagnostic, Path.GetFileName(missing));
    }

    [TestMethod]
    public void AC2_exe_reader_default_path_points_at_n1mm_main_program()
    {
        Assert.AreEqual(
            @"C:\Program Files (x86)\N1MM Logger+\N1MMLogger.net.exe",
            ExeFileVersionReader.DefaultExePath);
    }

    // ---------- ③ 本机两条真实路径合起来的确定性断言 ----------

    [TestMethod]
    public void AC2_default_probe_on_this_machine_is_deterministic_about_installed_state()
    {
        var result = InstalledVersionProbe.CreateDefault().Probe();

        if (File.Exists(ExeFileVersionReader.DefaultExePath))
        {
            // 本机装了 N1MM（见 CONTEXT.md 环境事实）→ 应读到版本，且是四段数字
            Assert.IsTrue(result.IsInstalled, result.Describe());
            Assert.IsTrue(result.Version!.Value.Major >= 1);
            Assert.IsTrue(result.Version!.Value.Build >= 10000, $"实得 {result.Version}");
            Console.WriteLine($"        本机实测版本：{result.Version}（来源：{result.SourceName}）");
        }
        else
        {
            // 没装就必须老实说未安装，不得猜
            Assert.IsFalse(result.IsInstalled, "exe 不存在时应判未安装");
            Assert.IsNull(result.Version);
        }
    }
}
