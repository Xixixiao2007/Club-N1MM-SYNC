namespace ClubN1MM.Server.Data;

/// <summary>SQLite 报错（实现无关：P/Invoke 与托管实现都抛这个）。</summary>
public sealed class SqliteException : Exception
{
    public SqliteException(string message) : base(message)
    {
    }

    public SqliteException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
