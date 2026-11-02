namespace ClubN1MM.Server.Data;

/// <summary>
/// SQLite 访问的**实现无关**接口（CONTEXT.md D18：服务器系统未定，访问层必须可换）。
///
/// 上层仓储只依赖本接口，不知道底下是：
/// <list type="bullet">
///   <item>Windows 自带 <c>winsqlite3.dll</c> 的 P/Invoke（<see cref="ISqliteEngineFactory"/> 实现之一：<c>PInvokeSqliteEngineFactory</c>）；</item>
///   <item>托管实现 <c>Microsoft.Data.Sqlite</c>（另一个工厂实现 <c>ManagedSqliteEngineFactory</c>，反射探测，无编译期引用）。</item>
/// </list>
///
/// 方法集合是**按现有调用面**定的，不多一个：多语句无参执行（DDL 初始化需要）、
/// 参数化非查询、参数化查询、单行查询、事务、最后插入 id。并发取舍沿用 T2：
/// 一条连接 + 可重入锁（见 <c>SqliteEngine</c> 骨架）。
/// </summary>
public interface ISqliteEngine : IDisposable
{
    /// <summary>数据库文件路径（就是构造时传进来的那个）。</summary>
    string Path { get; }

    /// <summary>当前实现的名字，仅用于诊断与证据记录（AC4 的可观测点）。</summary>
    string EngineName { get; }

    /// <summary>
    /// 执行一条或多条**不带参数**的语句，返回受影响行数。
    /// 多语句是硬需求：<see cref="Schema.Apply"/> 的建表 DDL 就是一批语句。
    /// </summary>
    int ExecuteScript(string sql);

    /// <summary>执行一条带参数的语句，返回受影响行数。</summary>
    int Execute(string sql, params SqlParam[] parameters);

    /// <summary>执行一条带参数的查询，返回全部行。</summary>
    List<Row> Query(string sql, params SqlParam[] parameters);

    /// <summary>执行一条带参数的查询，返回第一行；无行则 <c>null</c>。</summary>
    Row? QuerySingle(string sql, params SqlParam[] parameters);

    /// <summary>本连接上最后一次 INSERT 生成的 rowid。</summary>
    long LastInsertRowId { get; }

    /// <summary>在写事务里执行；异常则回滚。</summary>
    void WithTransaction(Action body);
}

/// <summary>
/// 打开一个 <see cref="ISqliteEngine"/>。实现由运行时选择（T9 AC4），
/// 选择逻辑见 <c>SqliteEngineSelector</c>。
/// </summary>
public interface ISqliteEngineFactory
{
    /// <summary>实现名，仅用于诊断。</summary>
    string Name { get; }

    /// <summary>本机当前是否真的能用这个实现（探测，不抛异常）。</summary>
    bool IsAvailable { get; }

    /// <summary>用这个实现打开数据库；不可用时应抛 <see cref="SqliteException"/> 而不是原生 DLL 错误。</summary>
    ISqliteEngine Open(string path);
}
