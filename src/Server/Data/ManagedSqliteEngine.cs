using System.Data.Common;
using System.Globalization;
using System.Reflection;

namespace ClubN1MM.Server.Data;

/// <summary>
/// 托管实现：<c>Microsoft.Data.Sqlite</c>。**没有任何编译期引用**（csproj 不加 PackageReference，
/// 本机 NuGet 不可达也照样编译）：类型在运行时用反射找，句柄操作全部走
/// <see cref="DbConnection"/> / <see cref="DbCommand"/> / <see cref="DbParameter"/> / <see cref="DbDataReader"/>
/// 这些 BCL 抽象，所以只要包里那几个类型继承自 ADO.NET 基类就能用。
///
/// 值编码走 <see cref="SqlValue.Normalize"/>，与 P/Invoke 实现逐字节一致（bool→0/1、Guid→"D" 文本、
/// 时间戳→UTC 固定格式文本），换实现不需要迁移数据。
/// </summary>
internal sealed class ManagedSqliteEngine : SqliteEngine
{
    private readonly DbConnection _connection;
    private readonly Type _parameterType;

    private ManagedSqliteEngine(string path, DbConnection connection, Type parameterType) : base(path)
    {
        _connection = connection;
        _parameterType = parameterType;
    }

    public override string EngineName => "Microsoft.Data.Sqlite (managed)";

    internal static ManagedSqliteEngine Create(string path, DbConnection connection, Type parameterType)
    {
        var engine = new ManagedSqliteEngine(path, connection, parameterType);
        engine.ExecuteScript("PRAGMA busy_timeout = 5000;");
        engine.ExecuteScript("PRAGMA foreign_keys = ON;");
        return engine;
    }

    protected override int ExecuteScriptCore(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteNonQuery();
    }

    protected override int ExecuteCore(string sql, SqlParam[] parameters)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        AddParameters(command, parameters);
        return command.ExecuteNonQuery();
    }

    protected override List<Row> QueryCore(string sql, SqlParam[] parameters)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        AddParameters(command, parameters);

        using var reader = command.ExecuteReader();
        var rows = new List<Row>();
        while (reader.Read())
        {
            var values = new Dictionary<string, object?>(reader.FieldCount, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < reader.FieldCount; i++)
            {
                values[reader.GetName(i)] = ReadValue(reader, i);
            }

            rows.Add(new Row(values));
        }

        return rows;
    }

    protected override long LastInsertRowIdCore()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT last_insert_rowid();";
        var value = command.ExecuteScalar();
        return value is null or DBNull ? 0 : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    protected override void DisposeCore() => _connection.Dispose();

    private void AddParameters(DbCommand command, SqlParam[] parameters)
    {
        foreach (var parameter in parameters)
        {
            var dbParameter = (DbParameter)Activator.CreateInstance(_parameterType)!;
            dbParameter.ParameterName = parameter.Name;
            dbParameter.Value = SqlValue.Normalize(parameter.Value) ?? (object)DBNull.Value;
            command.Parameters.Add(dbParameter);
        }
    }

    /// <summary>
    /// 列值 → <see cref="Row"/> 认得的 CLR 类型（long / double / string / byte[] / null）。
    /// 与 P/Invoke 的 <c>sqlite3_column_type</c> 分支一一对应。
    /// </summary>
    private static object? ReadValue(DbDataReader reader, int index)
    {
        if (reader.IsDBNull(index))
        {
            return null;
        }

        var value = reader.GetValue(index);
        return value switch
        {
            long or int or short or sbyte or byte or ushort or uint => Convert.ToInt64(value, CultureInfo.InvariantCulture),
            bool flag => flag ? 1L : 0L,
            double or float or decimal => Convert.ToDouble(value, CultureInfo.InvariantCulture),
            string text => text,
            byte[] blob => blob,
            _ => Convert.ToString(value, CultureInfo.InvariantCulture),
        };
    }
}

/// <summary>
/// 托管实现的工厂：负责**反射探测** <c>Microsoft.Data.Sqlite</c> 是否存在，以及打开连接。
/// 探测顺序：① 已加载的程序集；② 按名字 <see cref="Assembly.Load(AssemblyName)"/>
/// （应用目录里放了包 DLL 但没有编译期引用的情况）。
/// </summary>
internal sealed class ManagedSqliteEngineFactory : ISqliteEngineFactory
{
    private static readonly object ProbeGate = new();
    private static bool _probed;
    private static Type? _connectionType;
    private static Type? _parameterType;

    public string Name => "Microsoft.Data.Sqlite (managed)";

    public bool IsAvailable => Probe() is not null;

    public ISqliteEngine Open(string path)
    {
        var probe = Probe()
                   ?? throw new SqliteException(
                       "托管实现 Microsoft.Data.Sqlite 不可用：没有探测到 Microsoft.Data.Sqlite.SqliteConnection。");

        var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        DbConnection connection;
        try
        {
            connection = (DbConnection)Activator.CreateInstance(probe.Connection, BuildConnectionString(path))!;
            connection.Open();
        }
        catch (Exception ex)
        {
            throw new SqliteException(
                $"托管实现 Microsoft.Data.Sqlite 打开数据库失败（{ex.GetType().Name}）：{ex.Message}", ex);
        }

        return ManagedSqliteEngine.Create(path, connection, probe.Parameter);
    }

    private static (Type Connection, Type Parameter)? Probe()
    {
        lock (ProbeGate)
        {
            if (_probed)
            {
                return _connectionType is null || _parameterType is null
                    ? null
                    : (_connectionType, _parameterType);
            }

            _probed = true;
            foreach (var pair in Candidates())
            {
                if (pair.Connection is null || pair.Parameter is null)
                {
                    continue;
                }

                // 只要它们真是 ADO.NET 的实现，就能用 BCL 抽象来操作
                if (typeof(DbConnection).IsAssignableFrom(pair.Connection)
                    && typeof(DbParameter).IsAssignableFrom(pair.Parameter))
                {
                    _connectionType = pair.Connection;
                    _parameterType = pair.Parameter;
                    return (_connectionType, _parameterType);
                }
            }

            return null;
        }
    }

    private static IEnumerable<(Type? Connection, Type? Parameter)> Candidates()
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var pair = Lookup(assembly);
            if (pair.Connection is not null)
            {
                yield return pair;
            }
        }

        foreach (var assemblyName in new[] { "Microsoft.Data.Sqlite", "Microsoft.Data.Sqlite.Core" })
        {
            Assembly? loaded = null;
            try
            {
                loaded = Assembly.Load(new AssemblyName(assemblyName));
            }
            catch
            {
                // 没装这个包：继续试下一个名字
            }

            if (loaded is null)
            {
                continue;
            }

            var pair = Lookup(loaded);
            if (pair.Connection is not null)
            {
                yield return pair;
            }
        }
    }

    private static (Type? Connection, Type? Parameter) Lookup(Assembly assembly)
    {
        try
        {
            return (assembly.GetType("Microsoft.Data.Sqlite.SqliteConnection", throwOnError: false),
                    assembly.GetType("Microsoft.Data.Sqlite.SqliteParameter", throwOnError: false));
        }
        catch
        {
            // 动态程序集等特殊情况：跳过
            return (null, null);
        }
    }

    /// <summary>构造连接串；路径里含 ADO.NET 分隔符时按 ADO.NET 规则加引号。</summary>
    private static string BuildConnectionString(string path)
    {
        var needsQuoting = path.IndexOfAny(new[] { ';', '\'', '"', '=' }) >= 0;
        var value = needsQuoting ? "\"" + path.Replace("\"", "\"\"") + "\"" : path;
        return "Data Source=" + value;
    }
}
