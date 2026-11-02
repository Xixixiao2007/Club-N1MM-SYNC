namespace ClubN1MM.Server.Data;

/// <summary>
/// 运行时选择用哪个 <see cref="ISqliteEngine"/> 实现（T9 AC4）。
///
/// 规则：
/// <list type="bullet">
///   <item><b>Windows</b>：有托管实现（<c>Microsoft.Data.Sqlite</c>）就用它；没有就回退
///         <c>winsqlite3.dll</c> 的 P/Invoke。两条都能跑，T2 的行为不变。</item>
///   <item><b>非 Windows</b>：没有 P/Invoke 退路（<c>winsqlite3.dll</c> 只在 Windows），
///         必须用托管实现；找不到就给一条看得懂的错误，而不是让人对着
///         <c>DllNotFoundException: winsqlite3.dll</c> 猜。</item>
/// </list>
/// 探测本身不加载任何包：见 <see cref="ManagedSqliteEngineFactory"/>（纯反射，csproj 无引用）。
///
/// 诊断开关 <c>CLUBN1MM_SQLITE_ENGINE=managed|pinvoke</c> 可强制指定实现（仅用于现场确认走的是哪条路）。
/// </summary>
internal static class SqliteEngineSelector
{
    /// <summary>诊断用的强制选择开关名。</summary>
    public const string OverrideVariable = "CLUBN1MM_SQLITE_ENGINE";

    public static ISqliteEngine Open(string path)
    {
        var managed = new ManagedSqliteEngineFactory();
        var pinvoke = new PInvokeSqliteEngineFactory();

        var forced = (Environment.GetEnvironmentVariable(OverrideVariable) ?? string.Empty).Trim().ToLowerInvariant();
        if (forced.Length > 0)
        {
            return forced switch
            {
                "managed" or "microsoft.data.sqlite" => OpenManaged(managed, path),
                "pinvoke" or "winsqlite3" => OpenPInvoke(pinvoke, path),
                _ => throw new SqliteException(
                    $"{OverrideVariable} 只接受 managed 或 pinvoke，实际为「{forced}」"),
            };
        }

        if (OperatingSystem.IsWindows())
        {
            return managed.IsAvailable ? OpenManaged(managed, path) : OpenPInvoke(pinvoke, path);
        }

        if (managed.IsAvailable)
        {
            return OpenManaged(managed, path);
        }

        throw new SqliteException(
            "非 Windows 平台没有可用的 SQLite 实现：winsqlite3.dll 只在 Windows 提供，" +
            "而托管实现 Microsoft.Data.Sqlite 也没探测到。" +
            "部署时请把 Microsoft.Data.Sqlite（及其依赖的 SQLitePCLRaw 原生库）放到应用目录，或在有网机器上还原该包后重新发布。");
    }

    private static ISqliteEngine OpenManaged(ISqliteEngineFactory factory, string path)
    {
        if (!factory.IsAvailable)
        {
            throw new SqliteException($"指定的 SQLite 实现「{factory.Name}」在本机不可用（探测失败）。");
        }

        return factory.Open(path);
    }

    private static ISqliteEngine OpenPInvoke(ISqliteEngineFactory factory, string path)
    {
        if (!factory.IsAvailable)
        {
            throw new SqliteException(
                $"指定的 SQLite 实现「{factory.Name}」只在 Windows 可用，当前平台为 {Environment.OSVersion.Platform}。");
        }

        return factory.Open(path);
    }
}
