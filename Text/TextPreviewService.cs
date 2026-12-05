using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Yoshino_USC
{
    internal sealed class TextPreviewDocument
    {
        public string Title { get; init; } = string.Empty;
        public string Info { get; init; } = string.Empty;
        public string Text { get; init; } = string.Empty;
    }

    /// <summary>
    /// Read-only text/code preview for dumped script-side files such as
    /// .tjs, .sli and .csv. TJS files that are compiled bytecode are shown as
    /// a readable header plus strings and a bounded hex dump; plain TJS sources
    /// are shown directly.
    /// </summary>
    internal static class TextPreviewService
    {
        private const int MaxTextBytes = 16 * 1024 * 1024;
        private const int MaxHexBytes = 32 * 1024;

        public static TextPreviewDocument Load(string path)
        {
            return LoadBytes(Path.GetFileName(path), File.ReadAllBytes(path));
        }

        public static TextPreviewDocument LoadBytes(string fileName, byte[] data)
        {
            string extension = Path.GetExtension(fileName).ToLowerInvariant();
            string title = fileName;
            string info = $"{FormatSize(data.Length)} · {extension.TrimStart('.').ToUpperInvariant()}";

            if (extension == ".tjs" && IsCompiledTjs(data))
                return new TextPreviewDocument
                {
                    Title = title,
                    Info = info + " · 编译后的 TJS 字节码",
                    Text = BuildCompiledTjsPreview(data)
                };

            bool textEncoding = HasUnicodeBom(data) || LooksUtf16Le(data);
            bool binary = !textEncoding && LooksBinary(data);
            if (binary)
            {
                return new TextPreviewDocument
                {
                    Title = title,
                    Info = info + " · 二进制文件，显示十六进制预览",
                    Text = BuildHexPreview(data)
                };
            }

            int length = Math.Min(data.Length, MaxTextBytes);
            string text = DecodeText(data, length);
            if (data.Length > MaxTextBytes)
                text += $"\n\n… 文件较大，仅显示前 {FormatSize(MaxTextBytes)}。";

            return new TextPreviewDocument
            {
                Title = title,
                Info = info,
                Text = text
            };
        }

        public static bool IsTextPreviewFile(string path)
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            return extension is ".tjs" or ".sli" or ".csv" or ".txt" or ".ks" or ".ini" or ".json" or ".toml" or ".xml" or ".func";
        }

        public static bool IsCompiledTjs(byte[] data)
        {
            return data.Length >= 8 &&
                   data[0] == (byte)'T' && data[1] == (byte)'J' && data[2] == (byte)'S' &&
                   data[3] >= (byte)'0' && data[3] <= (byte)'9';
        }

        private static string BuildCompiledTjsPreview(byte[] data)
        {
            var builder = new StringBuilder();
            builder.AppendLine("; 编译后的 TJS 字节码");
            builder.AppendLine($"; 文件大小：{FormatSize(data.Length)}");
            builder.AppendLine("; 这不是可直接阅读的 TJS 源码，以下为可读字符串和十六进制预览。");
            builder.AppendLine();

            var strings = ExtractUtf16Strings(data);
            builder.AppendLine("; 可读字符串");
            if (strings.Count == 0)
            {
                builder.AppendLine("; （未发现可读字符串）");
            }
            else
            {
                foreach (string value in strings)
                    builder.AppendLine(value);
            }

            builder.AppendLine();
            builder.AppendLine("; 十六进制预览");
            builder.Append(BuildHexPreview(data, MaxHexBytes));
            return builder.ToString();
        }

        private static List<string> ExtractUtf16Strings(byte[] data)
        {
            var result = new List<string>();
            var current = new StringBuilder();
            for (int i = 0; i + 1 < data.Length; i += 2)
            {
                char ch = (char)(data[i] | (data[i + 1] << 8));
                if (ch == '\0' || char.IsControl(ch))
                {
                    AddCurrent();
                    continue;
                }

                if (ch < 0x20 && ch != '\r' && ch != '\n' && ch != '\t')
                {
                    AddCurrent();
                    continue;
                }

                current.Append(ch);
                if (current.Length > 512)
                    AddCurrent();
            }
            AddCurrent();
            return result;

            void AddCurrent()
            {
                if (current.Length >= 3)
                {
                    string value = current.ToString().Trim();
                    if (value.Length >= 3 && !result.Contains(value))
                        result.Add(value);
                }
                current.Clear();
            }
        }

        private static string BuildHexPreview(byte[] data, int maxBytes = MaxHexBytes)
        {
            int length = Math.Min(data.Length, maxBytes);
            var builder = new StringBuilder(length * 4);
            for (int offset = 0; offset < length; offset += 16)
            {
                builder.Append(offset.ToString("X8"));
                builder.Append("  ");
                int line = Math.Min(16, length - offset);
                for (int i = 0; i < line; i++)
                {
                    builder.Append(data[offset + i].ToString("X2"));
                    builder.Append(i == 7 ? "  " : " ");
                }
                builder.AppendLine();
            }
            if (data.Length > length)
                builder.AppendLine($"… 仅显示前 {length} 字节。");
            return builder.ToString();
        }

        private static bool HasUnicodeBom(byte[] data)
        {
            return data.Length >= 2 &&
                   ((data[0] == 0xFF && data[1] == 0xFE) ||
                    (data[0] == 0xFE && data[1] == 0xFF));
        }

        private static bool LooksUtf16Le(byte[] data)
        {
            int length = Math.Min(data.Length, 4096) & ~1;
            if (length < 4)
                return false;
            int zeroOdd = 0;
            int pairs = length / 2;
            for (int i = 1; i < length; i += 2)
            {
                if (data[i] == 0)
                    zeroOdd++;
            }
            return zeroOdd * 100 / pairs > 60;
        }

        private static bool LooksBinary(byte[] data)
        {
            int length = Math.Min(data.Length, 4096);
            int control = 0;
            for (int i = 0; i < length; i++)
            {
                byte value = data[i];
                if (value == 0)
                    return true;
                if (value < 0x09 || (value > 0x0D && value < 0x20))
                    control++;
            }
            return length > 0 && control * 100 / length > 10;
        }

        private static string DecodeText(byte[] data, int length)
        {
            if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
                return Encoding.UTF8.GetString(data, 3, Math.Max(0, length - 3));

            if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE)
                return Encoding.Unicode.GetString(data, 2, Math.Max(0, length - 2));

            if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(data, 2, Math.Max(0, length - 2));

            // Many KiriKiri CSVs are UTF-16LE without a BOM.
            if (length >= 4)
            {
                int zeroOdd = 0;
                int pairs = length / 2;
                for (int i = 1; i < length; i += 2)
                {
                    if (data[i] == 0)
                        zeroOdd++;
                }
                if (pairs > 0 && zeroOdd * 100 / pairs > 60)
                    return Encoding.Unicode.GetString(data, 0, length);
            }

            return Encoding.UTF8.GetString(data, 0, length);
        }

        private static string FormatSize(long bytes)
        {
            if (bytes >= 1024 * 1024)
                return $"{bytes / 1024.0 / 1024.0:0.##} MB";
            if (bytes >= 1024)
                return $"{bytes / 1024.0:0.#} KB";
            return $"{bytes} B";
        }
    }
}
