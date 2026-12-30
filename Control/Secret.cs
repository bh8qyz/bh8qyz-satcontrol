using System;
using System.Runtime.InteropServices;
using System.Text;

namespace SatControl
{
    /// <summary>
    /// peizhi.ini 里的口令字段加解密：走 Windows DPAPI（当前用户范围），
    /// 密文以 "enc:" + Base64 存盘；读到没有前缀的旧明文值按明文使用，向后兼容。
    /// 不引入任何第三方包——crypt32 走 P/Invoke。
    /// </summary>
    internal static class Secret
    {
        private const string Prefix = "enc:";

        [StructLayout(LayoutKind.Sequential)]
        private struct DATA_BLOB
        {
            public int cbData;
            public IntPtr pbData;
        }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref DATA_BLOB dataIn, string szDataDescr,
            ref DATA_BLOB optionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DATA_BLOB dataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(ref DATA_BLOB dataIn, IntPtr ppszDataDescr,
            ref DATA_BLOB optionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DATA_BLOB dataOut);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr hMem);

        /// <summary>加密为 "enc:Base64"；空串原样返回。</summary>
        public static string Encode(string plain)
        {
            plain = plain ?? "";
            if (plain.Length == 0) return "";
            try
            {
                var bytes = Encoding.UTF8.GetBytes(plain);
                var inBlob = new DATA_BLOB { cbData = bytes.Length, pbData = Marshal.AllocHGlobal(bytes.Length) };
                var empty = new DATA_BLOB();
                DATA_BLOB outBlob;
                try
                {
                    Marshal.Copy(bytes, 0, inBlob.pbData, bytes.Length);
                    // CRYPTPROTECT_UI_FORBIDDEN = 0x1
                    if (!CryptProtectData(ref inBlob, "SatControl", ref empty, IntPtr.Zero, IntPtr.Zero, 0x1, out outBlob))
                        return plain;
                }
                finally { Marshal.FreeHGlobal(inBlob.pbData); }

                try
                {
                    var buf = new byte[outBlob.cbData];
                    Marshal.Copy(outBlob.pbData, buf, 0, buf.Length);
                    return Prefix + Convert.ToBase64String(buf);
                }
                finally { LocalFree(outBlob.pbData); }
            }
            catch { return plain; }
        }

        /// <summary>解密 "enc:Base64"；非密文（旧明文）原样返回；解密失败返回空串并记日志。</summary>
        public static string Decode(string stored)
        {
            stored = (stored ?? "").Trim();
            if (stored.Length == 0) return "";
            if (!stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored;

            try
            {
                var cipher = Convert.FromBase64String(stored.Substring(Prefix.Length));
                var inBlob = new DATA_BLOB { cbData = cipher.Length, pbData = Marshal.AllocHGlobal(cipher.Length) };
                var empty = new DATA_BLOB();
                DATA_BLOB outBlob;
                try
                {
                    Marshal.Copy(cipher, 0, inBlob.pbData, cipher.Length);
                    if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, ref empty, IntPtr.Zero, IntPtr.Zero, 0x1, out outBlob))
                        return "";
                }
                finally { Marshal.FreeHGlobal(inBlob.pbData); }

                try
                {
                    var buf = new byte[outBlob.cbData];
                    Marshal.Copy(outBlob.pbData, buf, 0, buf.Length);
                    return Encoding.UTF8.GetString(buf);
                }
                finally { LocalFree(outBlob.pbData); }
            }
            catch (Exception ex)
            {
                try { SatControl.Log.Warn("[secret] 口令解密失败：" + ex.Message); } catch { }
                return "";
            }
        }
    }
}
