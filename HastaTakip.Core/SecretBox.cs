using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace HastaTakip.Core;

/// <summary>
/// Mail şifresini Windows'un veri korumasıyla (DPAPI) saklar: yalnız aynı Windows kullanıcısı aynı bilgisayarda açabilir. Yedek dosyası
/// başka yere gitse de şifre okunamaz.
/// </summary>
internal static partial class SecretBox
{
    private const int UiForbidden = 0x1;

    public static string Protect(string text) => Convert.ToBase64String(Run(Encoding.UTF8.GetBytes(text), protect: true));

    /// <summary>Başka bilgisayardan gelen yedekte şifre açılamaz: yeniden yazılması istenir.</summary>
    public static string Unprotect(string stored)
    {
        try { return Encoding.UTF8.GetString(Run(Convert.FromBase64String(stored), protect: false)); }
        catch (Win32Exception) { throw new UserException("Mail şifresi bu bilgisayarda açılamadı. Ayarlar'dan yeniden yazın."); }
    }

    private static byte[] Run(byte[] input, bool protect)
    {
        var handle = GCHandle.Alloc(input, GCHandleType.Pinned);
        try
        {
            var source = new Blob { Length = input.Length, Data = handle.AddrOfPinnedObject() };
            var ok = protect
                ? CryptProtectData(ref source, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out var result)
                : CryptUnprotectData(ref source, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out result);
            if (!ok) throw new Win32Exception();
            try
            {
                var output = new byte[result.Length];
                Marshal.Copy(result.Data, output, 0, result.Length);
                return output;
            }
            finally { LocalFree(result.Data); }
        }
        finally { handle.Free(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public int Length;
        public IntPtr Data;
    }

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr LocalFree(IntPtr memory);
}
