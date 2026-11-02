using System.Diagnostics;

namespace ClubN1MM.Client.Installer;

/// <summary>一个正在运行的进程（只取判定需要的两项）。</summary>
public readonly record struct ProcessEntry(int Id, string Name);

/// <summary>
/// 安装前置检查：<c>N1MM*</c> 进程是否在跑（SPEC §5.5 第 4 步 / T1 实测「安装前必须确保 N1MM 未运行」）。
///
/// 做成接口是为了让编排层不必去碰真实进程表；默认实现只**读**进程列表，不终止任何进程
/// （T1 的教训：安装器自己会检测并等待，客户端不该强杀队友的日志窗口）。
/// </summary>
public interface IN1mmProcessChecker
{
    /// <summary>有 <c>N1MM*</c> 进程在跑 → 返回它的进程名；没有 → null。</summary>
    string? FindRunningN1mmProcess();
}

/// <summary>默认实现：枚举本机进程名，按 <c>N1MM</c> 前缀判定。</summary>
public sealed class N1mmProcessChecker : IN1mmProcessChecker
{
    /// <summary>票面/实测的进程名前缀。真人现场见到的是 <c>N1MMLogger.net</c>。</summary>
    public const string ProcessNamePrefix = "N1MM";

    private readonly Func<IReadOnlyList<ProcessEntry>> _enumerate;
    private readonly int _selfProcessId;

    public N1mmProcessChecker()
        : this(EnumerateRunningProcesses, Environment.ProcessId)
    {
    }

    /// <summary>注入枚举器（测试用）。</summary>
    public N1mmProcessChecker(Func<IReadOnlyList<ProcessEntry>> enumerate, int selfProcessId = 0)
    {
        _enumerate = enumerate ?? throw new ArgumentNullException(nameof(enumerate));
        _selfProcessId = selfProcessId;
    }

    public string? FindRunningN1mmProcess()
    {
        foreach (var process in _enumerate())
        {
            // 永不把自己算成"N1MM 在运行"（本客户端叫 ClubN1MM.Client，不以 N1MM 开头，
            // 但进程名被改名/包装时仍要挡住这个自伤分支）
            if (_selfProcessId > 0 && process.Id == _selfProcessId)
            {
                continue;
            }

            if (IsN1mmProcessName(process.Name))
            {
                return process.Name;
            }
        }

        return null;
    }

    /// <summary>按前缀判定（忽略大小写）。空名字不算命中。</summary>
    public static bool IsN1mmProcessName(string? processName)
        => !string.IsNullOrWhiteSpace(processName)
           && processName.StartsWith(ProcessNamePrefix, StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<ProcessEntry> EnumerateRunningProcesses()
    {
        var entries = new List<ProcessEntry>();

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    entries.Add(new ProcessEntry(process.Id, process.ProcessName));
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                    // 受保护/已退出的进程读不到名字。**跳过不等于"确认未运行"**：
                    // 这里不记录、也不影响其他进程的判定；最坏情况是漏判一个受保护进程。
                }
            }
        }

        return entries;
    }
}
