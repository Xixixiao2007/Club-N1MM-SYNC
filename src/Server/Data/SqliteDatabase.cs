namespace ClubN1MM.Server.Data;

/// <summary>
/// 打开数据库的**唯一公开入口**（组合根 <c>ServerApp</c> 只调它一次）。
///
/// 返回的是实现无关的 <see cref="ISqliteEngine"/>，具体走哪个实现由
/// <c>SqliteEngineSelector</c> 在运行时决定（CONTEXT.md D18 / T9 AC4）。
/// 名字保留 <c>SqliteDatabase</c>，是为了让组合根（不在本票触摸集内）一行都不用改。
/// </summary>
public static class SqliteDatabase
{
    /// <summary>按路径打开（目录不存在会自动建）。</summary>
    public static ISqliteEngine Open(string path) => SqliteEngineSelector.Open(path);
}
