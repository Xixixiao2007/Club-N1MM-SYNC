using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ClubN1MM.Client.Security;

/// <summary>
/// 用 **DPAPI（CurrentUser 范围）** 加密设备令牌，直接 P/Invoke <c>crypt32.dll</c>。
///
/// 为什么不引 <c>System.Security.Cryptography.ProtectedData</c> 包：本机 nuget.org 不可达，
/// 离线源里也没有它（见 .scratch/plans/T3.md §1）。<c>CryptProtectData</c> 是同一个 DPAPI 实现，
/// 少一层包依赖反而少一个断点。
///
/// 作用域刻意钉死 CurrentUser：
/// - 传 <c>CRYPTPROTECT_UI_FORBIDDEN</c>：UI 线程/服务里都不会弹窗卡死；
/// - **不**传 <c>CRYPTPROTECT_LOCAL_MACHINE</c>：那会把可解密范围放大到本机所有用户，
///   与 D11「令牌绑定一台机器的**当前用户**」不符。
/// </summary>
public sealed class DpapiTokenProtector : ITokenProtector
{
    private const int CryptProtectUiForbidden = 0x1;

    public byte[] Protect(byte[] plaintext) => Transform(plaintext, protect: true);

    public byte[] Unprotect(byte[] protectedBlob) => Transform(protectedBlob, protect: false);

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    private static byte[] Transform(byte[] input, bool protect)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Length == 0)
        {
            throw new ArgumentException("输入不能为空", nameof(input));
        }

        var inputHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
        var inputBlob = new DataBlob { Size = input.Length, Data = inputHandle.AddrOfPinnedObject() };
        DataBlob outputBlob;

        try
        {
            var ok = protect
                ? CryptProtectData(
                    ref inputBlob,
                    description: null,
                    optionalEntropy: IntPtr.Zero,
                    reserved: IntPtr.Zero,
                    promptStruct: IntPtr.Zero,
                    flags: CryptProtectUiForbidden,
                    out outputBlob)
                : CryptUnprotectData(
                    ref inputBlob,
                    description: IntPtr.Zero,
                    optionalEntropy: IntPtr.Zero,
                    reserved: IntPtr.Zero,
                    promptStruct: IntPtr.Zero,
                    flags: CryptProtectUiForbidden,
                    out outputBlob);

            if (!ok)
            {
                var error = Marshal.GetLastWin32Error();
                throw new Win32Exception(
                    error,
                    $"DPAPI {(protect ? "CryptProtectData" : "CryptUnprotectData")} 失败（错误码 {error}）");
            }

            try
            {
                if (outputBlob.Size <= 0 || outputBlob.Data == IntPtr.Zero)
                {
                    throw new Win32Exception("DPAPI 返回了空结果");
                }

                var result = new byte[outputBlob.Size];
                Marshal.Copy(outputBlob.Data, result, 0, outputBlob.Size);
                return result;
            }
            finally
            {
                if (outputBlob.Data != IntPtr.Zero)
                {
                    _ = LocalFree(outputBlob.Data);
                }
            }
        }
        finally
        {
            inputHandle.Free();
        }
    }

    // CryptProtectData(pDataIn, szDataDescr, pOptionalEntropy, pvReserved, pPromptStruct, dwFlags, pDataOut)
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn,
        string? description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr promptStruct,
        int flags,
        out DataBlob dataOut);

    // CryptUnprotectData(pDataIn, ppszDataDescr, pOptionalEntropy, pvReserved, pPromptStruct, dwFlags, pDataOut)
    // 第二个参数是 LPWSTR*；传 IntPtr.Zero = 不需要描述串（由 DPAPI 侧负责，不由我们释放）。
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn,
        IntPtr description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr promptStruct,
        int flags,
        out DataBlob dataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr handle);
}
