using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ClassIsland.QuotaPlugin.Services;

public static class DpapiProtector
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob { public int Length; public IntPtr Data; }
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref DataBlob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);
    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref DataBlob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);
    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    public static byte[] Protect(byte[] plain) => Transform(plain, true);
    public static byte[] Unprotect(byte[] cipher) => Transform(cipher, false);
    private static byte[] Transform(byte[] input, bool protect)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var inputBlob = new DataBlob { Length = input.Length, Data = Marshal.AllocHGlobal(Math.Max(input.Length, 1)) };
        var output = new DataBlob();
        try
        {
            Marshal.Copy(input, 0, inputBlob.Data, input.Length);
            var ok = protect ? CryptProtectData(ref inputBlob, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output)
                             : CryptUnprotectData(ref inputBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output);
            if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows 凭证保护操作失败");
            var result = new byte[output.Length];
            Marshal.Copy(output.Data, result, 0, result.Length);
            return result;
        }
        finally
        {
            if (inputBlob.Data != IntPtr.Zero)
            {
                var zeros = new byte[input.Length];
                Marshal.Copy(zeros, 0, inputBlob.Data, zeros.Length);
                Marshal.FreeHGlobal(inputBlob.Data);
                CryptographicOperations.ZeroMemory(zeros);
            }
            if (output.Data != IntPtr.Zero)
            {
                var zeros = new byte[output.Length];
                Marshal.Copy(zeros, 0, output.Data, zeros.Length);
                LocalFree(output.Data);
                CryptographicOperations.ZeroMemory(zeros);
            }
        }
    }
}
