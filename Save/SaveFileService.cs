using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Yoshino_USC
{
    internal sealed class SavePoint
    {
        public int Key { get; init; }
        public string Group { get; init; } = string.Empty;
        public string SlotLabel { get; init; } = string.Empty;
        public string Chapter { get; init; } = string.Empty;
        public string Sentence { get; init; } = string.Empty;
        public string Date { get; init; } = string.Empty;
        public string ImagePath { get; init; } = string.Empty;
        public long StoreTime { get; init; }
    }

    internal sealed class SaveParseResult
    {
        public string Text { get; init; } = string.Empty;
        public string Format { get; init; } = string.Empty;
        public string EncodingName { get; init; } = string.Empty;
        public bool IsBinary { get; init; }
        public int RawLength { get; init; }
        public int DecodedByteLength { get; init; }
        public int LineCount { get; init; }
        public IReadOnlyList<SavePoint> SavePoints { get; init; } = Array.Empty<SavePoint>();
    }

    /// <summary>
    /// Reads Kirikiri save/script files.  The scrambled modes are a compatible
    /// C# port of the MIT-licensed KirikiriDescrambler by arcusmaximus:
    /// https://github.com/arcusmaximus/KirikiriTools
    /// Copyright (c) 2018 arcusmaximus.  See THIRD-PARTY-NOTICES.txt.
    /// </summary>
    internal static class SaveFileService
    {
        private static readonly byte[] ScrambleMagic = { 0xFE, 0xFE };

        public static SaveParseResult Parse(string path)
        {
            return Parse(File.ReadAllBytes(path), Path.GetDirectoryName(path));
        }

        public static SaveParseResult Parse(byte[] data, string? baseDirectory = null)
        {
            if (data.Length >= 5 &&
                data[0] == 0xFE && data[1] == 0xFE &&
                data[3] == 0xFF && data[4] == 0xFE)
            {
                return ParseScrambled(data, baseDirectory);
            }

            return ParsePlain(data, baseDirectory);
        }

        private static SaveParseResult ParseScrambled(byte[] data, string? baseDirectory)
        {
            byte mode = data[2];
            byte[] payload = data[5..];
            byte[] utf16;
            string format;

            switch (mode)
            {
                case 0:
                    utf16 = DescrambleMode0(payload);
                    format = "Kirikiri 模式 0（逐字节异或）";
                    break;
                case 1:
                    utf16 = DescrambleMode1(payload);
                    format = "Kirikiri 模式 1（位交换）";
                    break;
                case 2:
                    utf16 = DecompressMode2(payload);
                    format = "Kirikiri 模式 2（Deflate 压缩）";
                    break;
                default:
                    return ParsePlain(data, baseDirectory);
            }

            string text = Encoding.Unicode.GetString(utf16).TrimEnd('\0');
            return new SaveParseResult
            {
                Text = text,
                Format = format,
                EncodingName = "UTF-16 LE",
                RawLength = data.Length,
                DecodedByteLength = utf16.Length,
                LineCount = CountLines(text),
                IsBinary = false,
                SavePoints = ParseSavePoints(text, baseDirectory)
            };
        }

        private static byte[] DescrambleMode0(byte[] data)
        {
            var result = (byte[])data.Clone();
            for (int i = 0; i + 1 < result.Length; i += 2)
            {
                if (result[i + 1] == 0 && result[i] < 0x20)
                    continue;

                result[i + 1] ^= (byte)(result[i] & 0xFE);
                result[i] ^= 1;
            }
            return result;
        }

        private static byte[] DescrambleMode1(byte[] data)
        {
            var result = (byte[])data.Clone();
            for (int i = 0; i + 1 < result.Length; i += 2)
            {
                char c = (char)(result[i] | (result[i + 1] << 8));
                c = (char)(((c & 0xAAAA) >> 1) | ((c & 0x5555) << 1));
                result[i] = (byte)c;
                result[i + 1] = (byte)(c >> 8);
            }
            return result;
        }

        private static byte[] DecompressMode2(byte[] payload)
        {
            if (payload.Length < 18)
                throw new InvalidDataException("存档压缩数据不完整。");

            long compressedLength = BitConverter.ToInt64(payload, 0);
            long uncompressedLength = BitConverter.ToInt64(payload, 8);
            if (uncompressedLength < 0 || uncompressedLength > 256 * 1024 * 1024)
                throw new InvalidDataException("存档解压后大小异常。");

            // The original reader consumes the two-byte zlib header before
            // handing the remaining stream to DeflateStream.
            int dataOffset = 18;
            if (payload.Length < dataOffset)
                throw new InvalidDataException("存档压缩数据不完整。");

            var result = new byte[uncompressedLength];
            using var input = new MemoryStream(payload, dataOffset, payload.Length - dataOffset);
            using var deflate = new DeflateStream(input, CompressionMode.Decompress);
            int total = 0;
            while (total < result.Length)
            {
                int read = deflate.Read(result, total, result.Length - total);
                if (read <= 0)
                    break;
                total += read;
            }

            if (total < result.Length)
                Array.Resize(ref result, total);

            _ = compressedLength;
            return result;
        }

        private static SaveParseResult ParsePlain(byte[] data, string? baseDirectory)
        {
            if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE)
            {
                string text16 = Encoding.Unicode.GetString(data, 2, data.Length - 2).TrimEnd('\0');
                return CreateTextResult(text16, "UTF-16 LE 文本", "UTF-16 LE", data.Length, data.Length - 2, baseDirectory);
            }

            if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF)
            {
                string text16 = Encoding.BigEndianUnicode.GetString(data, 2, data.Length - 2).TrimEnd('\0');
                return CreateTextResult(text16, "UTF-16 BE 文本", "UTF-16 BE", data.Length, data.Length - 2, baseDirectory);
            }

            if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
            {
                string text8 = Encoding.UTF8.GetString(data, 3, data.Length - 3);
                return CreateTextResult(text8, "UTF-8 文本", "UTF-8", data.Length, data.Length - 3, baseDirectory);
            }

            if (LooksLikeUtf16(data))
            {
                string text16 = Encoding.Unicode.GetString(data).TrimEnd('\0');
                return CreateTextResult(text16, "UTF-16 LE 文本", "UTF-16 LE", data.Length, data.Length, baseDirectory);
            }

            try
            {
                string text8 = new UTF8Encoding(false, true).GetString(data);
                if (IsMostlyText(text8))
                    return CreateTextResult(text8, "UTF-8 文本", "UTF-8", data.Length, data.Length, baseDirectory);
            }
            catch
            {
                // Fall through to a binary preview.
            }

            string hex = BuildHexPreview(data);
            return new SaveParseResult
            {
                Text = hex,
                Format = "未识别的二进制数据",
                EncodingName = "二进制",
                IsBinary = true,
                RawLength = data.Length,
                DecodedByteLength = data.Length,
                LineCount = CountLines(hex)
            };
        }

        private static SaveParseResult CreateTextResult(
            string text, string format, string encoding, int rawLength, int decodedByteLength,
            string? baseDirectory)
        {
            return new SaveParseResult
            {
                Text = text,
                Format = format,
                EncodingName = encoding,
                IsBinary = false,
                RawLength = rawLength,
                DecodedByteLength = decodedByteLength,
                LineCount = CountLines(text),
                SavePoints = ParseSavePoints(text, baseDirectory)
            };
        }

        private static bool LooksLikeUtf16(byte[] data)
        {
            if (data.Length < 4)
                return false;
            int zeroes = 0;
            int samples = 0;
            for (int i = 0; i + 1 < data.Length && samples < 512; i += 2, samples++)
            {
                if (data[i + 1] == 0)
                    zeroes++;
            }
            return samples > 0 && zeroes > samples * 0.6;
        }

        private static bool IsMostlyText(string text)
        {
            if (text.Length == 0)
                return true;
            int bad = 0;
            foreach (char ch in text)
            {
                if (ch == '\uFFFD')
                    return false;
                if (ch < 0x09 || (ch > 0x0D && ch < 0x20))
                    bad++;
            }
            return bad < text.Length * 0.02;
        }

        private static string BuildHexPreview(byte[] data)
        {
            var builder = new StringBuilder();
            int rows = Math.Min((data.Length + 15) / 16, 2048);
            for (int row = 0; row < rows; row++)
            {
                int offset = row * 16;
                builder.Append(offset.ToString("X8")).Append("  ");
                var ascii = new StringBuilder();
                for (int i = 0; i < 16; i++)
                {
                    if (offset + i < data.Length)
                    {
                        byte value = data[offset + i];
                        builder.Append(value.ToString("X2")).Append(' ');
                        ascii.Append(value >= 0x20 && value <= 0x7E ? (char)value : '.');
                    }
                    else
                    {
                        builder.Append("   ");
                        ascii.Append(' ');
                    }
                }
                builder.Append(' ').Append(ascii).AppendLine();
            }
            if (data.Length > rows * 16)
                builder.AppendLine($"… 省略 {data.Length - rows * 16} 字节");
            return builder.ToString();
        }

        private static IReadOnlyList<SavePoint> ParseSavePoints(string text, string? baseDirectory)
        {
            if (string.IsNullOrEmpty(text) ||
                text.IndexOf("bookMarkIndex", StringComparison.Ordinal) < 0)
                return Array.Empty<SavePoint>();

            Match marker = Regex.Match(
                text,
                "\"bookMarkIndex\"\\s*=>\\s*\\(const\\)\\s*%\\[",
                RegexOptions.Singleline);
            if (!marker.Success)
                return Array.Empty<SavePoint>();

            int start = marker.Index + marker.Length;
            int end = FindBracketEnd(text, start);
            if (end <= start)
                return Array.Empty<SavePoint>();
            string block = text[start..end];

            MatchCollection keyMatches = Regex.Matches(
                block,
                "\"(\\d+)\"\\s*=>\\s*\\(const\\)\\s*%\\[",
                RegexOptions.Singleline);
            var points = new List<SavePoint>();
            for (int i = 0; i < keyMatches.Count; i++)
            {
                Match keyMatch = keyMatches[i];
                if (!int.TryParse(keyMatch.Groups[1].Value, out int key))
                    continue;

                int bodyStart = keyMatch.Index + keyMatch.Length;
                int bodyEnd = i + 1 < keyMatches.Count ? keyMatches[i + 1].Index : block.Length;
                if (bodyEnd <= bodyStart)
                    continue;
                string body = block[bodyStart..bodyEnd];

                string date = ReadTjsString(body, "Date");
                string sentence = ReadTjsString(body, "lastText");
                string chapter = ReadTjsName(body);
                long storeTime = ReadTjsLong(body, "StoreTime");

                if (string.IsNullOrWhiteSpace(date) && storeTime > 0)
                {
                    try
                    {
                        date = DateTimeOffset.FromUnixTimeMilliseconds(storeTime)
                            .ToLocalTime().ToString("yyyy/MM/dd HH:mm");
                    }
                    catch
                    {
                        // Keep Date empty.
                    }
                }

                string imagePath = FindSaveImage(baseDirectory, key);
                bool quick = key < 12;
                string slotLabel = quick
                    ? $"{key + 1:00}"
                    : $"{key - 11:00}";

                points.Add(new SavePoint
                {
                    Key = key,
                    Group = quick ? "快速存档" : "普通存档",
                    SlotLabel = slotLabel,
                    Chapter = chapter,
                    Sentence = sentence,
                    Date = date,
                    ImagePath = imagePath,
                    StoreTime = storeTime
                });
            }

            return points
                .OrderBy(point => point.Key)
                .ToList();
        }

        private static int FindBracketEnd(string text, int start)
        {
            int depth = 1;
            bool inString = false;
            for (int i = start; i < text.Length; i++)
            {
                char ch = text[i];
                if (inString)
                {
                    if (ch == '\\')
                        i++;
                    else if (ch == '"')
                        inString = false;
                    continue;
                }

                if (ch == '"')
                {
                    inString = true;
                }
                else if (ch == '%' && i + 1 < text.Length && text[i + 1] == '[')
                {
                    depth++;
                    i++;
                }
                else if (ch == '[')
                {
                    depth++;
                }
                else if (ch == ']')
                {
                    depth--;
                    if (depth == 0)
                        return i;
                }
            }
            return text.Length;
        }

        private static string ReadTjsString(string body, string key)
        {
            Match match = Regex.Match(
                body,
                "\"" + Regex.Escape(key) + "\"\\s*=>\\s*\"((?:\\\\.|[^\"])*)\"",
                RegexOptions.Singleline);
            return match.Success ? UnescapeTjs(match.Groups[1].Value) : string.Empty;
        }

        private static long ReadTjsLong(string body, string key)
        {
            Match match = Regex.Match(
                body,
                "\"" + Regex.Escape(key) + "\"\\s*=>\\s*(\\d+)",
                RegexOptions.Singleline);
            return match.Success && long.TryParse(match.Groups[1].Value, out long value)
                ? value
                : 0;
        }

        private static string ReadTjsName(string body)
        {
            Match array = Regex.Match(
                body,
                "\"Name\"\\s*=>\\s*\\(const\\)\\s*\\[(.*?)\\]",
                RegexOptions.Singleline);
            if (!array.Success)
                return string.Empty;

            MatchCollection values = Regex.Matches(
                array.Groups[1].Value,
                "\"((?:\\\\.|[^\"])*)\"",
                RegexOptions.Singleline);
            foreach (Match value in values)
            {
                string candidate = UnescapeTjs(value.Groups[1].Value).Trim();
                if (candidate.Length > 0)
                    return candidate;
            }
            return string.Empty;
        }

        private static string UnescapeTjs(string value)
        {
            return Regex.Replace(value, "\\\\(.)", match =>
            {
                return match.Groups[1].Value switch
                {
                    "n" => "\n",
                    "r" => "\r",
                    "t" => "\t",
                    "\"" => "\"",
                    "\\" => "\\",
                    _ => match.Groups[1].Value
                };
            });
        }

        private static string FindSaveImage(string? baseDirectory, int key)
        {
            if (string.IsNullOrWhiteSpace(baseDirectory))
                return string.Empty;

            string stem = key < 12
                ? $"data_quick_{key + 1:00}"
                : $"data_{key / 12:0000}_{key % 12 + 1:00}";
            foreach (string extension in new[] { ".jpg", ".jpeg", ".bmp", ".png", ".webp" })
            {
                string path = Path.Combine(baseDirectory, stem + extension);
                if (File.Exists(path))
                    return path;
            }
            return string.Empty;
        }

        private static int CountLines(string text)
        {
            if (string.IsNullOrEmpty(text))
                return 0;
            return text.Count(ch => ch == '\n') + 1;
        }
    }
}
