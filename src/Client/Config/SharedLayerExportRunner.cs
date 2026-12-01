namespace ClubN1MM.Client.Config;

/// <summary>
/// <c>ClubN1MM.Client.exe --export-shared &lt;out.ini&gt;</c> 的执行器（C13 AC7）。
///
/// <para>与 <see cref="Update.UpdateCheckRunner"/> 同构：把"判参数 → 定位本机 ini → 导出 →
/// 打状态 → 给退出码"放在<b>可测的普通类</b>里，<c>Program.Main</c> 只负责 <c>return</c>，
/// 且这一支排在 WinForms 初始化之前（管理员可以在没有界面的机器上批量导出）。</para>
///
/// <para>输出契约（票面 AC7 点名 <c>KEPT=n STRIPPED=m</c>，其余三行沿用仓库既有的定长键）：</para>
/// <code>
/// KEPT=10 STRIPPED=5
/// status: Exported | RefusedNotReadable | RefusedOutputExists | FailedWrite | ArgumentError
/// reason: Exported | SourceMissing | SourceUnreadable | OutputAlreadyExists | WriteFailed | MissingOutputPath
/// message: &lt;给人和脚本看的可读原因&gt;
/// </code>
/// 退出码：成功 0 / 拒绝或失败 1 / 参数错误 2。
/// </summary>
public static class SharedLayerExportRunner
{
    /// <summary>导出开关。精确匹配（不放宽前缀/大小写 —— 理由同 <c>--check</c>）。</summary>
    public const string Flag = "--export-shared";

    /// <summary>用法提示（参数错误时原样打给人和脚本）。</summary>
    public const string Usage = "--export-shared needs an output ini path (usage: --export-shared <out.ini>)";

    /// <summary>参数里是否有 <c>--export-shared</c>（<see cref="StringComparison.Ordinal"/> 精确匹配）。</summary>
    public static bool IsRequested(IReadOnlyList<string>? args)
        => args is not null && args.Any(arg => string.Equals(arg, Flag, StringComparison.Ordinal));

    /// <summary>
    /// 执行一次导出：把结局打到 <paramref name="output"/>，返回退出码。
    /// 不弹窗、不建窗体、不读真注册表以外的任何状态。
    /// </summary>
    /// <param name="args">完整命令行参数（含 <see cref="Flag"/> 与它后面那个路径）。</param>
    /// <param name="userDirectoryLocator">本机 N1MM 目录定位（测试注入，绝不读真注册表）。</param>
    /// <param name="fileSystem">文件读写边界。</param>
    /// <param name="output">stdout（生产是 <see cref="Console.Out"/>，测试是 <see cref="StringWriter"/>）。</param>
    public static int Run(
        IReadOnlyList<string> args,
        IN1mmUserDirectoryLocator userDirectoryLocator,
        IConfigFileSystem fileSystem,
        TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(userDirectoryLocator);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(output);

        var outputPath = ParseOutputPath(args);
        if (outputPath is null)
        {
            // 参数错误 = 2（不是"拒绝"，也不是崩溃）：调用方写错了，不该被当成导出失败重试
            Write(output, keptKeys: 0, strippedKeys: 0, "ArgumentError", "MissingOutputPath", Usage);
            return 2;
        }

        var directory = userDirectoryLocator.Resolve();
        var localIniPath = FindLocalIni(directory.DirectoryPath, fileSystem)
                           ?? Path.Combine(directory.DirectoryPath, ConfigSynthesisService.SpacedIniFileName);

        var result = new SharedLayerExporter(fileSystem).Export(localIniPath, outputPath);

        Write(
            output,
            result.KeptKeys,
            result.StrippedKeys,
            result.Status.ToString(),
            result.Reason.ToString(),
            result.Message);

        return result.IsExported ? 0 : 1;
    }

    /// <summary>
    /// 开关后面的那个路径。**没有**（参数到头，或紧跟的又是一条 <c>--xxx</c>）或全空白 → <c>null</c>。
    /// </summary>
    private static string? ParseOutputPath(IReadOnlyList<string> args)
    {
        for (var index = 0; index < args.Count; index++)
        {
            if (!string.Equals(args[index], Flag, StringComparison.Ordinal))
            {
                continue;
            }

            if (index + 1 >= args.Count)
            {
                return null;
            }

            var candidate = args[index + 1];
            if (string.IsNullOrWhiteSpace(candidate) || candidate.StartsWith("--", StringComparison.Ordinal))
            {
                return null;
            }

            return candidate;
        }

        return null;
    }

    /// <summary>
    /// 本机 ini 探测顺序：真机文件名（带空格）优先，票面字面名兜底 ——
    /// 与 <see cref="ConfigSynthesisService"/> 同一套常量、同一个顺序（不重复实现一套字符串）。
    /// </summary>
    private static string? FindLocalIni(string directoryPath, IConfigFileSystem fileSystem)
    {
        foreach (var fileName in new[] { ConfigSynthesisService.SpacedIniFileName, ConfigSynthesisService.DefaultIniFileName })
        {
            var candidate = Path.Combine(directoryPath, fileName);
            if (fileSystem.FileExists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>四行定长输出（脚本可 grep）。</summary>
    private static void Write(
        TextWriter output,
        int keptKeys,
        int strippedKeys,
        string status,
        string reason,
        string message)
    {
        output.WriteLine($"KEPT={keptKeys} STRIPPED={strippedKeys}");
        output.WriteLine($"status: {status}");
        output.WriteLine($"reason: {reason}");
        output.WriteLine($"message: {message}");
    }
}
