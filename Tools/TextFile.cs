using System;
using System.IO;
using System.Reflection;
using System.Text;

namespace Yoshino_USC
{
    /// <summary>
    /// 读文本文件，按 BOM → UTF-8 → 中文常见编码 的顺序猜编码。
    /// 字幕、soundlist 这类外部文件经常是 GBK / Big5，直接用 UTF-8 读会乱码。
    /// </summary>
    internal static class TextFile
    {
        private static bool _codePagesRegistered;

        public static string ReadAllText(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            return Decode(bytes);
        }

        public static string Decode(byte[] bytes)
        {
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch
            {
                // 不是合法 UTF-8，下面按中文常见编码再试
            }

            foreach (int codePage in new[] { 936, 54936, 950 })
            {
                try
                {
                    EnsureCodePages();
                    return Encoding.GetEncoding(codePage).GetString(bytes);
                }
                catch
                {
                    // 继续尝试下一种
                }
            }

            return Encoding.Latin1.GetString(bytes);
        }

        /// <summary>
        /// .NET Core 默认不带 GBK/GB18030 编码，用反射注册一下，
        /// 避免直接引用 System.Text.Encoding.CodePages 这个包。
        /// </summary>
        private static void EnsureCodePages()
        {
            if (_codePagesRegistered)
                return;

            _codePagesRegistered = true;
            try
            {
                Type? type = Type.GetType("System.Text.CodePagesEncodingProvider, System.Text.Encoding.CodePages");
                object? instance = type?
                    .GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?
                    .GetValue(null);
                if (instance is EncodingProvider provider)
                    Encoding.RegisterProvider(provider);
            }
            catch
            {
                // 拿不到就只用基础编码
            }
        }
    }
}
