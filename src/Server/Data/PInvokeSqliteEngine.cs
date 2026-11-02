using System.Runtime.InteropServices;

namespace ClubN1MM.Server.Data;

/// <summary>
/// 默认实现（Windows）：P/Invoke 到系统自带 <c>winsqlite3.dll</c>（Windows 10 1903+ 起随系统提供）。
///
/// **这是 <see cref="Sqlite3"/> 里那份 P/Invoke 声明的唯一引用点** —— 换成托管实现时，
/// 删掉本文件即可让声明一起变成死代码，仓储层一行都不用动。
/// 行为与 T2 的实现逐条相同（打开标志、busy_timeout、foreign_keys、绑定规则、错误文案）。
/// </summary>
internal sealed class PInvokeSqliteEngine : SqliteEngine
{
    private readonly IntPtr _db;

    private PInvokeSqliteEngine(IntPtr db, string path) : base(path) => _db = db;

    public override string EngineName => "winsqlite3.dll (P/Invoke)";

    public static PInvokeSqliteEngine Open(string path)
    {
        var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var handle = IntPtr.Zero;
        int rc;
        try
        {
            rc = Sqlite3.sqlite3_open_v2(
                Sqlite3.Utf8Z(path),
                out handle,
                Sqlite3.OpenReadWrite | Sqlite3.OpenCreate | Sqlite3.OpenFullMutex,
                IntPtr.Zero);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new SqliteException(
                $"加载 winsqlite3.dll 失败（该 DLL 只在 Windows 10 1903+ 及更高版本随系统提供）；" +
                $"非 Windows 部署请改用托管实现 Microsoft.Data.Sqlite。原始错误：{ex.Message}",
                ex);
        }

        if (rc != 0)
        {
            if (handle != IntPtr.Zero)
            {
                Sqlite3.sqlite3_close_v2(handle);
            }

            throw new SqliteException($"打开数据库失败（rc={rc}）：{path}");
        }

        var engine = new PInvokeSqliteEngine(handle, path);
        engine.ExecuteScript("PRAGMA busy_timeout = 5000;");
        engine.ExecuteScript("PRAGMA foreign_keys = ON;");
        return engine;
    }

    protected override int ExecuteScriptCore(string sql)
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

    protected override int ExecuteCore(string sql, SqlParam[] parameters)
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

    protected override List<Row> QueryCore(string sql, SqlParam[] parameters)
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

    protected override long LastInsertRowIdCore() => Sqlite3.sqlite3_last_insert_rowid(_db);

    protected override void DisposeCore() => Sqlite3.sqlite3_close_v2(_db);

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

            var rc = SqlValue.Normalize(parameter.Value) switch
            {
                null => Sqlite3.sqlite3_bind_null(stmt, index),
                string text => Sqlite3.sqlite3_bind_text(stmt, index, Sqlite3.Utf8Z(text), -1, Sqlite3.Transient),
                long number => Sqlite3.sqlite3_bind_int64(stmt, index, number),
                double number => Sqlite3.sqlite3_bind_double(stmt, index, number),
                var other => throw new SqliteException($"不支持的参数类型：{other.GetType()}"),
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
}

/// <summary>Windows 实现（<c>winsqlite3.dll</c>）的工厂。</summary>
internal sealed class PInvokeSqliteEngineFactory : ISqliteEngineFactory
{
    public string Name => "winsqlite3.dll (P/Invoke)";

    public bool IsAvailable => OperatingSystem.IsWindows();

    public ISqliteEngine Open(string path) => PInvokeSqliteEngine.Open(path);
}
