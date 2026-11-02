namespace ClubN1MM.Server.Data;

/// <summary>
/// 两个 <see cref="ISqliteEngine"/> 实现共用的骨架：一条连接 + 可重入锁 + 事务语义。
///
/// 并发：一条连接 + 可重入锁。SQLite 连接非线程安全，而 ASP.NET Core 会并发调用处理器；
/// 用锁串行化是这里最简单且不会有正确性风险的取舍（D14：v1 规模 ≤10 台）。
/// 锁可重入，所以 <see cref="WithTransaction"/> 里的调用方可以继续用同一个引擎。
/// </summary>
internal abstract class SqliteEngine : ISqliteEngine
{
    private readonly object _gate = new();

    protected SqliteEngine(string path) => Path = path;

    public string Path { get; }

    public abstract string EngineName { get; }

    public int ExecuteScript(string sql)
    {
        lock (_gate)
        {
            return ExecuteScriptCore(sql);
        }
    }

    public int Execute(string sql, params SqlParam[] parameters)
    {
        lock (_gate)
        {
            return ExecuteCore(sql, parameters);
        }
    }

    public List<Row> Query(string sql, params SqlParam[] parameters)
    {
        lock (_gate)
        {
            return QueryCore(sql, parameters);
        }
    }

    public Row? QuerySingle(string sql, params SqlParam[] parameters)
    {
        lock (_gate)
        {
            var rows = QueryCore(sql, parameters);
            return rows.Count == 0 ? null : rows[0];
        }
    }

    public long LastInsertRowId
    {
        get
        {
            lock (_gate)
            {
                return LastInsertRowIdCore();
            }
        }
    }

    /// <summary>在写事务里执行；异常则回滚。事务语句走原生 SQL，两个实现语义一致。</summary>
    public void WithTransaction(Action body)
    {
        lock (_gate)
        {
            ExecuteScriptCore("BEGIN IMMEDIATE;");
            try
            {
                body();
                ExecuteScriptCore("COMMIT;");
            }
            catch
            {
                try
                {
                    ExecuteScriptCore("ROLLBACK;");
                }
                catch
                {
                    // 回滚失败时保留原始异常
                }

                throw;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            DisposeCore();
        }
    }

    protected abstract int ExecuteScriptCore(string sql);

    protected abstract int ExecuteCore(string sql, SqlParam[] parameters);

    protected abstract List<Row> QueryCore(string sql, SqlParam[] parameters);

    protected abstract long LastInsertRowIdCore();

    protected abstract void DisposeCore();
}
