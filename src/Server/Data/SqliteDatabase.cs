using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace ClubN1MM.Server.Data;

/// <summary>
/// 唯一一处 SQLite 访问入口（深模块）：持有连接、按名字绑定参数、返回行集合。
/// 上层仓储只写 SQL，不碰 P/Invoke，也不管句柄生命周期。
///
/// 并发：一条连接 + 可重入锁。SQLite 连接非线程安全，而 ASP.NET Core 会并发调用处理器；
/// 用锁串行化是这里最简单且不会有正确性风险的取舍（D14：v1 规模 ≤10 台）。
/// </summary>
public sealed class SqliteDatabase : IDisposable
{
    private readonly IntPtr _db;
    private readonly object _gate = new();

    private SqliteDatabase(IntPtr db, string path)
    {
        _db = db;
        Path = path;
    }

    public string Path { get; }

    public static SqliteDatabase Open(string path)
    {
        var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var rc = Sqlite3.sqlite3_open_v2(
            Sqlite3.Utf8Z(path),
            out var handle,
            Sqlite3.OpenReadWrite | Sqlite3.OpenCreate | Sqlite3.OpenFullMutex,
            IntPtr.Zero);

        if (rc != 0)
        {
            if (handle != IntPtr.Zero)
            {
                Sqlite3.sqlite3_close_v2(handle);
            }

            throw new SqliteException($"打开数据库失败（rc={rc}）：{path}");
        }

        var database = new SqliteDatabase(handle, path);
        database.Execute("PRAGMA busy_timeout = 5000;");
        database.Execute("PRAGMA foreign_keys = ON;");
        return database;
    }

    /// <summary>执行一条或多条不带参数的语句，返回受影响行数。</summary>
    public int Execute(string sql)
    {
        lock (_gate)
        {
            ThrowIfFailed(Sqlite3.sqlite3_exec(_db, Sqlite3.Utf8Z(sql), IntPtr.Zero, IntPtr.Zero, out var error), "exec");
            if (error != IntPtr.Zero)
            {
                var message = Marshal.PtrToStringUTF8(error);
                Sqlite3.sqlite3_exec(_db, Sqlite3.Utf8Z(string.Empty), IntPtr.Zero, IntPtr.Zero, out _);
                throw new SqliteException($"SQL 执行失败：{message}；SQL：{sql}");
            }

            return Sqlite3.sqlite3_changes(_db);
        }
    }

    /// <summary>执行一条带参数的语句，返回受影响行数。</summary>
    public int Execute(string sql, params SqlParam[] parameters)
    {
        lock (_gate)
        {
            var stmt = Prepare(sql);
            try
            {
                Bind(stmt, parameters);
                Step(stmt, sql, expectRows: false);
                return Sqlite3.sqlite3_changes(_db);
            }
            finally
            {
                Sqlite3.sqlite3_finalize(stmt);
            }
        }
    }

    public List<Row> Query(string sql, params SqlParam[] parameters)
    {
        lock (_gate)
        {
            var stmt = Prepare(sql);
            try
            {
                Bind(stmt, parameters);
                var rows = new List<Row>();
                while (true)
                {
                    var rc = Sqlite3.sqlite3_step(stmt);
                    if (rc == Sqlite3.Row)
                    {
                        rows.Add(ReadRow(stmt));
                    }
                    else if (rc == Sqlite3.Done)
                    {
                        break;
                    }
                    else
                    {
                        throw Error(rc, sql);
                    }
                }

                return rows;
            }
            finally
            {
                Sqlite3.sqlite3_finalize(stmt);
            }
        }
    }

    public Row? QuerySingle(string sql, params SqlParam[] parameters)
    {
        var rows = Query(sql, parameters);
        return rows.Count == 0 ? null : rows[0];
    }

    public long LastInsertRowId
    {
        get
        {
            lock (_gate)
            {
                return Sqlite3.sqlite3_last_insert_rowid(_db);
            }
        }
    }

    /// <summary>在写事务里执行；异常则回滚。</summary>
    public void WithTransaction(Action body)
    {
        lock (_gate)
        {
            Execute("BEGIN IMMEDIATE;");
            try
            {
                body();
                Execute("COMMIT;");
            }
            catch
            {
                try
                {
                    Execute("ROLLBACK;");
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
            Sqlite3.sqlite3_close_v2(_db);
        }
    }

    private IntPtr Prepare(string sql)
    {
        var rc = Sqlite3.sqlite3_prepare_v2(_db, Sqlite3.Utf8Z(sql), -1, out var stmt, IntPtr.Zero);
        if (rc != 0 || stmt == IntPtr.Zero)
        {
            throw Error(rc, sql);
        }

        return stmt;
    }

    private void Bind(IntPtr stmt, SqlParam[] parameters)
    {
        if (parameters.Length == 0)
        {
            return;
        }

        foreach (var parameter in parameters)
        {
            var index = Sqlite3.sqlite3_bind_parameter_index(stmt, Sqlite3.Utf8Z("@" + parameter.Name));
            if (index <= 0)
            {
                throw new SqliteException($"SQL 里没有名为 @{parameter.Name} 的参数");
            }

            var rc = parameter.Value switch
            {
                null => Sqlite3.sqlite3_bind_null(stmt, index),
                string text => Sqlite3.sqlite3_bind_text(stmt, index, Sqlite3.Utf8Z(text), -1, Sqlite3.Transient),
                bool flag => Sqlite3.sqlite3_bind_int64(stmt, index, flag ? 1 : 0),
                int number => Sqlite3.sqlite3_bind_int64(stmt, index, number),
                long number => Sqlite3.sqlite3_bind_int64(stmt, index, number),
                double number => Sqlite3.sqlite3_bind_double(stmt, index, number),
                DateTimeOffset timestamp => Sqlite3.sqlite3_bind_text(
                    stmt, index, Sqlite3.Utf8Z(FormatTimestamp(timestamp)), -1, Sqlite3.Transient),
                Guid guid => Sqlite3.sqlite3_bind_text(stmt, index, Sqlite3.Utf8Z(guid.ToString("D")), -1, Sqlite3.Transient),
                _ => throw new SqliteException($"不支持的参数类型：{parameter.Value.GetType()}"),
            };

            if (rc != 0)
            {
                throw Error(rc, $"绑定 @{parameter.Name}");
            }
        }
    }

    private void Step(IntPtr stmt, string sql, bool expectRows)
    {
        var rc = Sqlite3.sqlite3_step(stmt);
        if (rc != Sqlite3.Done && !(expectRows && rc == Sqlite3.Row))
        {
            throw Error(rc, sql);
        }
    }

    private Row ReadRow(IntPtr stmt)
    {
        var count = Sqlite3.sqlite3_column_count(stmt);
        var values = new Dictionary<string, object?>(count, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < count; i++)
        {
            var name = Marshal.PtrToStringUTF8(Sqlite3.sqlite3_column_name(stmt, i)) ?? $"column{i}";
            values[name] = Sqlite3.sqlite3_column_type(stmt, i) switch
            {
                Sqlite3.Integer => Sqlite3.sqlite3_column_int64(stmt, i),
                Sqlite3.Float => Sqlite3.sqlite3_column_double(stmt, i),
                Sqlite3.Text => Marshal.PtrToStringUTF8(Sqlite3.sqlite3_column_text(stmt, i)),
                Sqlite3.Blob => ReadBlob(stmt, i),
                _ => null,
            };
        }

        return new Row(values);
    }

    private static byte[] ReadBlob(IntPtr stmt, int index)
    {
        var length = Sqlite3.sqlite3_column_bytes(stmt, index);
        if (length <= 0)
        {
            return Array.Empty<byte>();
        }

        var buffer = new byte[length];
        Marshal.Copy(Sqlite3.sqlite3_column_blob(stmt, index), buffer, 0, length);
        return buffer;
    }

    private SqliteException Error(int rc, string context)
    {
        var message = Marshal.PtrToStringUTF8(Sqlite3.sqlite3_errmsg(_db)) ?? "unknown";
        return new SqliteException($"SQLite 错误 rc={rc}：{message}；上下文：{context}");
    }

    private static void ThrowIfFailed(int rc, string context)
    {
        if (rc != 0)
        {
            throw new SqliteException($"SQLite 调用失败（{context}，rc={rc}）");
        }
    }

    internal static string FormatTimestamp(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);

    internal static DateTimeOffset ParseTimestamp(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}

/// <summary>一个绑定参数：<c>@Name</c> ↔ 值。</summary>
public readonly record struct SqlParam(string Name, object? Value)
{
    public static SqlParam Text(string name, string? value) => new(name, value);

    public static SqlParam Int(string name, long value) => new(name, value);

    public static SqlParam Bool(string name, bool value) => new(name, value);

    public static SqlParam Timestamp(string name, DateTimeOffset value) => new(name, value);

    public static SqlParam Guid(string name, Guid value) => new(name, value);
}

/// <summary>查询结果的一行；列名大小写不敏感。</summary>
public sealed class Row
{
    private readonly IReadOnlyDictionary<string, object?> _values;

    public Row(IReadOnlyDictionary<string, object?> values) => _values = values;

    public object? this[string column] => _values.TryGetValue(column, out var value) ? value : null;

    public string? GetString(string column) => this[column] as string;

    public long GetLong(string column) => this[column] switch
    {
        long value => value,
        int value => value,
        double value => (long)value,
        string value => long.Parse(value, CultureInfo.InvariantCulture),
        _ => 0,
    };

    public bool GetBool(string column) => GetLong(column) != 0;

    public DateTimeOffset GetTimestamp(string column) => this[column] switch
    {
        string text => SqliteDatabase.ParseTimestamp(text),
        long unix => DateTimeOffset.FromUnixTimeSeconds(unix),
        _ => DateTimeOffset.MinValue,
    };

    public DateTimeOffset? GetNullableTimestamp(string column) =>
        this[column] is null ? null : GetTimestamp(column);

    public Guid GetGuid(string column) =>
        this[column] is string text ? Guid.Parse(text) : Guid.Empty;
}

/// <summary>SQLite 报错。</summary>
public sealed class SqliteException : Exception
{
    public SqliteException(string message) : base(message)
    {
    }
}
