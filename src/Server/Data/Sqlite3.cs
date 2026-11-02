using System.Runtime.InteropServices;

namespace ClubN1MM.Server.Data;

/// <summary>
/// 对 Windows 自带 SQLite（<c>winsqlite3.dll</c>）的 P/Invoke 声明。
///
/// 为什么不用 Microsoft.Data.Sqlite：本机 nuget.org 不可达、离线包源里没有该包
/// （见 .scratch/plans/T2.md §0）。技术栈仍是 SPEC §6 要求的 SQLite：
/// 数据文件就是标准 SQLite 数据库文件，任何 SQLite 工具可直接打开。
/// </summary>
internal static class Sqlite3
{
    private const string Library = "winsqlite3.dll";

    // sqlite3_open_v2 的标志位
    public const int OpenReadWrite = 0x0000_0002;
    public const int OpenCreate = 0x0000_0004;
    public const int OpenFullMutex = 0x0001_0000;

    // sqlite3_step 的返回码
    public const int Row = 100;
    public const int Done = 101;

    // sqlite3_column_type 的列类型
    public const int Integer = 1;
    public const int Float = 2;
    public const int Text = 3;
    public const int Blob = 4;
    public const int Null = 5;

    /// <summary>SQLITE_TRANSIENT：让 SQLite 自己复制一份绑定值。</summary>
    public static readonly IntPtr Transient = new(-1);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_open_v2(byte[] filenameUtf8Z, out IntPtr db, int flags, IntPtr vfs);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_close_v2(IntPtr db);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_exec(IntPtr db, byte[] sqlUtf8Z, IntPtr callback, IntPtr arg, out IntPtr errmsg);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_prepare_v2(IntPtr db, byte[] sqlUtf8Z, int numBytes, out IntPtr stmt, IntPtr tail);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_step(IntPtr stmt);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_finalize(IntPtr stmt);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_reset(IntPtr stmt);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_bind_parameter_index(IntPtr stmt, byte[] nameUtf8Z);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_bind_text(IntPtr stmt, int index, byte[] valueUtf8Z, int numBytes, IntPtr destructor);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_bind_int64(IntPtr stmt, int index, long value);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_bind_double(IntPtr stmt, int index, double value);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_bind_null(IntPtr stmt, int index);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_column_count(IntPtr stmt);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr sqlite3_column_name(IntPtr stmt, int index);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_column_type(IntPtr stmt, int index);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern long sqlite3_column_int64(IntPtr stmt, int index);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern double sqlite3_column_double(IntPtr stmt, int index);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr sqlite3_column_text(IntPtr stmt, int index);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr sqlite3_column_blob(IntPtr stmt, int index);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_column_bytes(IntPtr stmt, int index);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_errcode(IntPtr db);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr sqlite3_errmsg(IntPtr db);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern long sqlite3_last_insert_rowid(IntPtr db);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int sqlite3_changes(IntPtr db);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr sqlite3_libversion();

    public static string Version()
    {
        var ptr = sqlite3_libversion();
        return ptr == IntPtr.Zero ? "unknown" : Marshal.PtrToStringUTF8(ptr) ?? "unknown";
    }

    /// <summary>把 C# 字符串编码成 SQLite 需要的 NUL 结尾 UTF-8 字节串。</summary>
    public static byte[] Utf8Z(string value)
    {
        var length = System.Text.Encoding.UTF8.GetByteCount(value);
        var buffer = new byte[length + 1];
        System.Text.Encoding.UTF8.GetBytes(value, 0, value.Length, buffer, 0);
        buffer[length] = 0;
        return buffer;
    }
}
