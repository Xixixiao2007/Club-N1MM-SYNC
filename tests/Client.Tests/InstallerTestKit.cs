using System.Security.Cryptography;
using System.Text;
using ClubN1MM.Client.Installer;
using ClubN1MM.Client.Versioning;
using ClubN1MM.Shared;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// T4 共用测试件：临时目录、可控的版本/进程/字节来源，以及**假安装器**。
///
/// ⚠ 铁律：这里的任何东西都不许碰真 N1MM 安装包，也不许写 <c>Program Files (x86)</c>。
/// 真机那一次是人工跑票面给的命令，写在 .scratch/evidence/T4.md，不在测试里。
/// </summary>
internal sealed class TempRoot : IDisposable
{
    public TempRoot(string tag)
    {
        Root = Path.Combine(Path.GetTempPath(), $"ClubN1MM-T4-{tag}", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string Combine(string name) => Path.Combine(Root, name);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 清理失败不影响测试结论（临时目录本来就是一次性的）
        }
    }
}

/// <summary>构造包与 sha256（真算，不用假哈希 —— 校验逻辑要测的就是"算得对不对"）。</summary>
internal static class TestPackages
{
    public const string NewVersion = "1.0.11469";

    public const string OldVersion = "1.0.10715";

    /// <summary>可打印 ASCII 的假安装包字节（便于让回环服务器以文本形式原样吐回）。</summary>
    public static byte[] Bytes(int size = 4096, char fill = 'X')
        => Encoding.ASCII.GetBytes(new string(fill, size));

    public static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static PackageRef Package(byte[] bytes, string version = NewVersion, Guid? packageId = null, long? size = null)
        => new(packageId ?? Guid.NewGuid(), version, Sha256(bytes), size ?? bytes.Length);
}

/// <summary>可控版本来源：<c>null</c> 表示"未安装"。</summary>
internal sealed class DelegateVersionReader : IInstalledVersionReader
{
    private readonly Func<N1mmVersion?> _read;

    public DelegateVersionReader(Func<N1mmVersion?> read) => _read = read;

    public string SourceName => "测试版本源";

    public int Reads { get; private set; }

    public bool TryRead(out N1mmVersion version, out string diagnostic)
    {
        Reads++;
        if (_read() is { } value)
        {
            version = value;
            diagnostic = "ok";
            return true;
        }

        version = N1mmVersion.Zero;
        diagnostic = "测试：未安装";
        return false;
    }
}

/// <summary>可变版本来源（并发用例里在安装进行中改它，模拟"装完了版本变了"）。</summary>
internal sealed class MutableVersionReader : IInstalledVersionReader
{
    public MutableVersionReader(N1mmVersion? value) => Value = value;

    public N1mmVersion? Value { get; set; }

    public string SourceName => "测试可变版本源";

    public bool TryRead(out N1mmVersion version, out string diagnostic)
    {
        if (Value is { } value)
        {
            version = value;
            diagnostic = "ok";
            return true;
        }

        version = N1mmVersion.Zero;
        diagnostic = "测试：未安装";
        return false;
    }
}

internal static class TestProbes
{
    public static InstalledVersionProbe From(IInstalledVersionReader reader) => new(reader);
}

/// <summary>可控的字节来源（不下载就失败/给出错误字节）。</summary>
internal sealed class FakeByteSource : IPackageByteSource
{
    public FakeByteSource(byte[] bytes) => Bytes = bytes;

    public byte[] Bytes { get; set; }

    public Exception? Failure { get; set; }

    public int Calls { get; private set; }

    public async Task DownloadToAsync(PackageRef package, Stream destination, CancellationToken cancellationToken = default)
    {
        Calls++;
        if (Failure is not null)
        {
            throw Failure;
        }

        await destination.WriteAsync(Bytes, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>可控的 N1MM 进程检查。</summary>
internal sealed class FakeProcessChecker : IN1mmProcessChecker
{
    public string? Running { get; set; }

    public string? FindRunningN1mmProcess() => Running;
}

/// <summary>
/// **假安装器**（票面要求）：真的是一个 <c>.cmd</c> 进程 —— 写标记文件后按给定退出码退出。
///
/// 它自己**不**去碰被传进来的路径，只记录"编排层把哪个路径和参数交给了我"，
/// 然后由**真** <see cref="ProcessInstallerRunner"/>（elevate:false，绝不触发 UAC）启动自己。
/// 于是"退出码 1223 但安装成功"是**真进程真退出码**，不是 mock 出来的常量。
///
/// 现有用例只用 1223 / 0 两种退出码；标记文件是"安装器到底跑没跑"的唯一硬证据，
/// 也是幂等用例的判据（没跑 = 标记文件不存在）。
/// </summary>
internal sealed class CmdFakeInstaller : IInstallerProcessRunner
{
    private readonly ProcessInstallerRunner _runner =
        new(timeout: TimeSpan.FromSeconds(60), elevate: false);

    private readonly List<(string Path, string Arguments)> _calls = [];

    public CmdFakeInstaller(string root, int exitCode = 1223)
    {
        ScriptPath = Path.Combine(root, "fake-installer.cmd");
        MarkerPath = Path.Combine(root, "fake-installer-ran.txt");

        var script = new StringBuilder()
            .Append("@echo off\r\n")
            .Append($"echo ran > \"{MarkerPath}\"\r\n")
            .Append($"echo args=%* >> \"{MarkerPath}\"\r\n")
            .Append($"exit /b {exitCode}\r\n")
            .ToString();

        File.WriteAllText(ScriptPath, script, Encoding.ASCII);
    }

    public string ScriptPath { get; }

    public string MarkerPath { get; }

    /// <summary>编排层交给"安装器"的 (路径, 参数)；用于断言缓存路径与 <c>/S</c> 真的传下去了。</summary>
    public IReadOnlyList<(string Path, string Arguments)> Calls => _calls;

    public int CallCount => _calls.Count;

    /// <summary>假安装器是否真的被执行过。</summary>
    public bool Ran => File.Exists(MarkerPath);

    public Task<InstallerRunResult> RunAsync(
        string installerPath,
        string arguments,
        CancellationToken cancellationToken = default)
    {
        _calls.Add((installerPath, arguments));
        return _runner.RunAsync(ScriptPath, arguments, cancellationToken);
    }
}

/// <summary>连进程都起不来的安装器（模拟 UAC 被拒 / 文件损坏）。</summary>
internal sealed class NeverLaunchesInstaller : IInstallerProcessRunner
{
    public int CallCount { get; private set; }

    public Task<InstallerRunResult> RunAsync(
        string installerPath,
        string arguments,
        CancellationToken cancellationToken = default)
    {
        CallCount++;
        return Task.FromResult(InstallerRunResult.NotLaunched("模拟：安装器启动失败（Win32 1223）", TimeSpan.Zero));
    }
}

/// <summary>门控安装器：停在半路，用来证明并发触发拿到的是 <c>Busy</c> 而不是第二次安装。</summary>
internal sealed class GatedInstallerRunner : IInstallerProcessRunner
{
    private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Entered => _entered.Task;

    public int CallCount { get; private set; }

    public void Release() => _release.TrySetResult();

    public async Task<InstallerRunResult> RunAsync(
        string installerPath,
        string arguments,
        CancellationToken cancellationToken = default)
    {
        CallCount++;
        _entered.TrySetResult();
        await _release.Task.ConfigureAwait(false);
        return new InstallerRunResult(true, 1223, false, TimeSpan.Zero, "门控已放行（退出码仍只是诊断）");
    }
}
