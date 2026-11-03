using System.Text;
using ClubN1MM.Client.Config;
using ClubN1MM.Client.Installer;

namespace ClubN1MM.Client.Tests;

/// <summary>
/// T5 共用测试件：临时目录、**合成**的 ini fixture、可注入的文件系统、定位器。
///
/// ⚠ 铁律（任务书）：这里的任何字符串都是**构造出来的假值**，
/// 绝不粘贴真实 `N1MM Logger.ini` 的内容、绝不用真密码、绝不由测试去读真注册表。
/// </summary>
internal sealed class ConfigTempRoot : IDisposable
{
    public ConfigTempRoot()
    {
        Root = Path.Combine(Path.GetTempPath(), "t5-" + Guid.NewGuid().ToString("N"));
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

/// <summary>
/// 两份**合成** ini：个人层（本机）与共享层。
/// 覆盖白名单的五类落点（操作员 / 串口电台 / 界面偏好 / 机器足迹 / 凭据）与
/// 非白名单的共享项（比赛设置 / 多机 / RTC），以及一个"本机独有的非白名单键"。
/// </summary>
internal static class ConfigIniText
{
    public const string PersonalOperator = "BH4GZK";
    public const string SharedOperator = "TESTCALL";
    public const string PersonalPassword = "SECRET-from-test";
    public const string SharedPassword = "SHARED-SECRET-must-not-leak";
    public const string PersonalRecentContest = @"C:\Users\someone\Documents\N1MM Logger+\a.s3db";

    /// <summary>本机（个人层）。结尾带换行（CRLF），与真机 ini 同型。</summary>
    public static string Local(string operatorValue = PersonalOperator) => string.Join("\r\n", new[]
    {
        "; T5 synthetic personal layer",
        "[EntryWindow]",
        "Operator=" + operatorValue,
        "",
        "[Configurer]",
        "Contest Type=DX-SHARED-BASELINE",
        "Contest NR=00",
        "RecentContest 1=" + PersonalRecentContest,
        "",
        "[Port1]",
        "ComPortNum1=3",
        "PortSpeed1=9600",
        "RadioName1=Kenwood TS-590",
        "",
        "[ApplicationColors]",
        "CQColor=111",
        "",
        "[Log]",
        "Left=10",
        "IsOpen=True",
        "",
        "[Other]",
        "LastVersionExecuted=1.0.11469.0",
        "Score Reporting Password=" + PersonalPassword,
        "LocalOnlyThing=should-be-dropped",
    }) + "\r\n";

    /// <summary>本机（个人层）——把凭据那行**去掉**，用来证明共享层凭据不会补进来。</summary>
    public static string LocalWithoutPassword() => Local().Replace("Score Reporting Password=" + PersonalPassword + "\r\n", "");

    /// <summary>共享层（服务器下发）。含私有密码，用来证明它永不进结果、永不进日志。</summary>
    public static string Shared() => string.Join("\r\n", new[]
    {
        "; shared layer comment (must not be copied)",
        "[EntryWindow]",
        "Operator=" + SharedOperator,
        "[Configurer]",
        "Contest Type=CN-CLUB",
        "Contest NR=42",
        "DXLog Name=CNCLUB",
        "CW Speed 1=28",
        "[Winkey]",
        "Winkey UsePot=1",
        "Winkey2RTTYPort=2",
        "[Other]",
        "Score Reporting Password=" + SharedPassword,
        "LastVersionExecuted=1.0.11031.0",
        "[Multi User]",
        "MultiOp Mode=Single",
        "[RTC]",
        "UTC Offset=8",
    }) + "\r\n";
}

/// <summary>一套临时"本机目录 + 共享层"布局（全部落在 <see cref="ConfigTempRoot"/> 下）。</summary>
internal sealed class ConfigLayout
{
    public ConfigLayout(
        ConfigTempRoot root,
        string localName = ConfigSynthesisService.SpacedIniFileName,
        string? localText = null,
        string? sharedText = null,
        bool writeLocal = true)
    {
        UserDirectory = root.Combine("userdir");
        Directory.CreateDirectory(UserDirectory);

        LocalIniPath = Path.Combine(UserDirectory, localName);
        LocalText = localText ?? ConfigIniText.Local();
        if (writeLocal)
        {
            File.WriteAllText(LocalIniPath, LocalText, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        SharedIniPath = root.Combine("shared.ini");
        File.WriteAllText(SharedIniPath, sharedText ?? ConfigIniText.Shared(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public string UserDirectory { get; }

    public string LocalIniPath { get; }

    public string LocalText { get; }

    public string SharedIniPath { get; }
}

/// <summary>
/// 包真文件系统的装饰器：可以**记录**每次变更、直接**拒绝**任何变更、或在指定步骤抛 <see cref="IOException"/>。
///
/// <para><see cref="RejectMutations"/> 抛 <see cref="InvalidOperationException"/>（不是 IO 异常）——
/// 服务层不吞它，于是"AC4 拒绝时偷偷写了文件"会**炸在测试里**，而不是被当成正常失败路径。</para>
/// </summary>
internal sealed class TrackingConfigFileSystem : IConfigFileSystem
{
    private readonly IConfigFileSystem _inner;

    public TrackingConfigFileSystem(IConfigFileSystem? inner = null)
        => _inner = inner ?? PhysicalConfigFileSystem.Instance;

    /// <summary>任何写/替换/删除都直接抛（用来证明"一次都没动磁盘"）。</summary>
    public bool RejectMutations { get; init; }

    /// <summary>写临时文件时抛 IO 异常（AC5 失败注入）。</summary>
    public bool FailOnWrite { get; init; }

    /// <summary>替换/备份时抛 IO 异常（AC5 失败注入）。</summary>
    public bool FailOnReplace { get; init; }

    /// <summary>所有"变更"调用的轨迹（读不记）。</summary>
    public List<string> Mutations { get; } = [];

    public bool FileExists(string path) => _inner.FileExists(path);

    public string ReadAllText(string path) => _inner.ReadAllText(path);

    public void WriteAllText(string path, string contents)
    {
        Mutations.Add("write:" + path);
        RejectIfRequested("write", path);
        if (FailOnWrite)
        {
            throw new IOException("模拟：写临时文件失败");
        }

        _inner.WriteAllText(path, contents);
    }

    public void Replace(string sourcePath, string destinationPath, string? backupPath)
    {
        Mutations.Add("replace:" + sourcePath + " -> " + destinationPath);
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

/// <summary>目录里"某一类文件"的观察（临时文件/备份文件是否残留）。</summary>
internal static class ConfigFileInspection
{
    public static string[] TempFiles(string directory)
        => Directory.GetFiles(directory, "*" + ConfigSynthesisService.TemporaryFileSuffix + "*");

    public static string[] BackupFiles(string directory)
        => Directory.GetFiles(directory, "*.bak-*");
}

/// <summary>永远指向给定目录的定位器（注册表侧返回同一个目录，绝不读真注册表）。</summary>
internal static class ConfigLocators
{
    public static IN1mmUserDirectoryLocator For(string directory)
        => new N1mmUserDirectoryLocator(readRegistryUserDir: () => directory, fallbackDirectory: () => directory);
}
