using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Yoshino_USC
{
    /// <summary>字幕入场动画预设。</summary>
    internal enum SubtitleAnimation
    {
        /// <summary>正常出现（淡入）。</summary>
        Fade = 0,

        /// <summary>从两边滑出（左右两半分别从两侧汇入）。</summary>
        SlideFromSides = 1
    }

    internal sealed class SubtitleCue
    {
        public TimeSpan Start { get; init; }
        public TimeSpan End { get; init; }
        public string Text { get; init; } = string.Empty;
    }

    /// <summary>
    /// 字幕轨道。支持 LRC、SRT、VTT、ASS/SSA，统一转成「起止时间 + 文本」的 cue 列表。
    /// </summary>
    internal sealed class SubtitleTrack
    {
        private static readonly string[] SupportedExtensions =
        {
            ".lrc", ".srt", ".vtt", ".ass", ".ssa", ".txt"
        };

        private readonly List<SubtitleCue> _cues;

        private SubtitleTrack(string path, List<SubtitleCue> cues)
        {
            Path = path;
            Name = System.IO.Path.GetFileName(path);
            _cues = cues;
        }

        public string Path { get; }
        public string Name { get; }
        public int Count => _cues.Count;

        public static bool IsSupported(string path)
        {
            string extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
            return SupportedExtensions.Contains(extension);
        }

        public static SubtitleTrack Load(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("字幕文件不存在。", path);

            string text = ReadText(path);
            string extension = System.IO.Path.GetExtension(path).ToLowerInvariant();

            List<SubtitleCue> cues = extension switch
            {
                ".lrc" => ParseLrc(text),
                ".srt" => ParseSrt(text, allowCueIds: true),
                ".vtt" => ParseSrt(text, allowCueIds: false),
                ".ass" or ".ssa" => ParseAss(text),
                _ => ParseSrt(text, allowCueIds: true)
            };

            if (cues.Count == 0)
                throw new InvalidDataException("字幕文件里没有解析到任何台词。");

            // 没写结束时间的（LRC 常见）用下一条的开始时间，最后一条兜底 4 秒
            for (int i = 0; i < cues.Count; i++)
            {
                if (cues[i].End > cues[i].Start)
                    continue;
                TimeSpan end = i + 1 < cues.Count
                    ? cues[i + 1].Start
                    : cues[i].Start + TimeSpan.FromSeconds(4);
                cues[i] = new SubtitleCue { Start = cues[i].Start, End = end, Text = cues[i].Text };
            }

            cues = cues.OrderBy(cue => cue.Start).ToList();
            return new SubtitleTrack(path, cues);
        }

        /// <summary>返回该时间点应显示的字幕；没有则返回 null。</summary>
        public string? TextAt(TimeSpan position)
        {
            if (_cues.Count == 0)
                return null;

            // cue 已按开始时间排序，二分找到最后一条 start <= position
            int low = 0;
            int high = _cues.Count - 1;
            int found = -1;
            while (low <= high)
            {
                int mid = (low + high) / 2;
                if (_cues[mid].Start <= position)
                {
                    found = mid;
                    low = mid + 1;
                }
                else
                {
                    high = mid - 1;
                }
            }

            if (found < 0)
                return null;

            SubtitleCue cue = _cues[found];
            if (position <= cue.End && !string.IsNullOrWhiteSpace(cue.Text))
                return cue.Text;
            return null;
        }

        // ---------------------------------------------------------------- LRC
        private static readonly Regex LrcTimeTag = new(
            @"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);

        private static List<SubtitleCue> ParseLrc(string text)
        {
            var cues = new List<SubtitleCue>();
            double offsetMs = 0;

            foreach (string rawLine in text.Split('\n'))
            {
                string line = rawLine.Trim('\r', ' ', '\t');
                if (line.Length == 0)
                    continue;

                int offsetIndex = line.IndexOf("[offset:", StringComparison.OrdinalIgnoreCase);
                if (offsetIndex >= 0)
                {
                    int close = line.IndexOf(']', offsetIndex);
                    if (close > offsetIndex)
                    {
                        string value = line.Substring(offsetIndex + 8, close - offsetIndex - 8);
                        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
                            offsetMs = parsed;
                    }
                }

                MatchCollection matches = LrcTimeTag.Matches(line);
                if (matches.Count == 0)
                    continue;

                string content = LrcTimeTag.Replace(line, string.Empty).Trim();
                if (content.Length == 0)
                    continue;

                foreach (Match match in matches)
                {
                    int minutes = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                    int seconds = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                    int fraction = 0;
                    if (match.Groups[3].Success)
                    {
                        string frac = match.Groups[3].Value;
                        fraction = int.Parse(frac, CultureInfo.InvariantCulture);
                        fraction *= frac.Length switch
                        {
                            1 => 100,
                            2 => 10,
                            _ => 1
                        };
                    }

                    double totalMs = ((minutes * 60) + seconds) * 1000.0 + fraction + offsetMs;
                    if (totalMs < 0) totalMs = 0;

                    cues.Add(new SubtitleCue
                    {
                        Start = TimeSpan.FromMilliseconds(totalMs),
                        End = TimeSpan.Zero, // 稍后用下一条的开始时间补
                        Text = content
                    });
                }
            }

            return cues;
        }

        // ---------------------------------------------------------------- SRT / VTT
        private static readonly Regex TimeLinePattern = new(
            @"(\d{1,2}):(\d{2}):(\d{2})[,.](\d{1,3})\s*-->\s*(\d{1,2}):(\d{2}):(\d{2})[,.](\d{1,3})",
            RegexOptions.Compiled);

        private static List<SubtitleCue> ParseSrt(string text, bool allowCueIds)
        {
            var cues = new List<SubtitleCue>();
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

            int index = 0;
            while (index < lines.Length)
            {
                string line = lines[index].Trim();
                if (line.Length == 0 || line.Equals("WEBVTT", StringComparison.OrdinalIgnoreCase))
                {
                    index++;
                    continue;
                }

                if (allowCueIds && int.TryParse(line, out _) && index + 1 < lines.Length &&
                    TimeLinePattern.IsMatch(lines[index + 1]))
                {
                    index++;
                    line = lines[index].Trim();
                }

                Match match = TimeLinePattern.Match(line);
                if (!match.Success)
                {
                    index++;
                    continue;
                }

                TimeSpan start = ParseTimeParts(match, 1);
                TimeSpan end = ParseTimeParts(match, 5);
                index++;

                var builder = new StringBuilder();
                while (index < lines.Length && lines[index].Trim().Length > 0)
                {
                    if (builder.Length > 0) builder.Append('\n');
                    builder.Append(lines[index].Trim());
                    index++;
                }

                string content = builder.ToString().Trim();
                if (content.Length > 0 && end > start)
                {
                    cues.Add(new SubtitleCue { Start = start, End = end, Text = content });
                }
            }

            return cues;
        }

        private static TimeSpan ParseTimeParts(Match match, int group)
        {
            int hours = int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
            int minutes = int.Parse(match.Groups[group + 1].Value, CultureInfo.InvariantCulture);
            int seconds = int.Parse(match.Groups[group + 2].Value, CultureInfo.InvariantCulture);
            string fraction = match.Groups[group + 3].Value;
            int ms = int.Parse(fraction, CultureInfo.InvariantCulture);
            ms *= fraction.Length switch
            {
                1 => 100,
                2 => 10,
                _ => 1
            };
            return new TimeSpan(0, hours, minutes, seconds, ms);
        }

        // ---------------------------------------------------------------- ASS / SSA
        private static readonly Regex AssTagPattern = new(@"\{[^}]*\}", RegexOptions.Compiled);

        private static List<SubtitleCue> ParseAss(string text)
        {
            var cues = new List<SubtitleCue>();
            bool inEvents = false;
            int startIndex = 1, endIndex = 2, textIndex = 9;

            foreach (string rawLine in text.Split('\n'))
            {
                string line = rawLine.Trim();
                if (line.Length == 0)
                    continue;

                if (line.StartsWith("[", StringComparison.Ordinal))
                {
                    inEvents = line.StartsWith("[Events]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                if (!inEvents)
                    continue;

                if (line.StartsWith("Format:", StringComparison.OrdinalIgnoreCase))
                {
                    string[] names = line.Substring(7).Split(',').Select(part => part.Trim()).ToArray();
                    for (int i = 0; i < names.Length; i++)
                    {
                        if (names[i].Equals("Start", StringComparison.OrdinalIgnoreCase)) startIndex = i;
                        else if (names[i].Equals("End", StringComparison.OrdinalIgnoreCase)) endIndex = i;
                        else if (names[i].Equals("Text", StringComparison.OrdinalIgnoreCase)) textIndex = i;
                    }
                    continue;
                }

                if (!line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase))
                    continue;

                string body = line.Substring(9);
                string[] cells = body.Split(',', Math.Max(startIndex, Math.Max(endIndex, textIndex)) + 1);
                if (cells.Length <= Math.Max(startIndex, Math.Max(endIndex, textIndex)))
                    continue;

                if (!TryParseAssTime(cells[startIndex].Trim(), out TimeSpan start) ||
                    !TryParseAssTime(cells[endIndex].Trim(), out TimeSpan end))
                    continue;

                string content = cells[textIndex];
                content = AssTagPattern.Replace(content, string.Empty);
                content = content.Replace("\\N", "\n").Replace("\\n", "\n").Trim();
                if (content.Length == 0 || end <= start)
                    continue;

                cues.Add(new SubtitleCue { Start = start, End = end, Text = content });
            }

            return cues;
        }

        private static bool TryParseAssTime(string value, out TimeSpan time)
        {
            time = TimeSpan.Zero;
            string[] parts = value.Split(':');
            if (parts.Length < 3)
                return false;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int hours))
                return false;
            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes))
                return false;
            if (!double.TryParse(parts[2].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds))
                return false;

            time = TimeSpan.FromMilliseconds(((hours * 60 + minutes) * 60 + seconds) * 1000.0);
            return true;
        }

        // ---------------------------------------------------------------- 编码
        private static bool _codePagesRegistered;

        private static string ReadText(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);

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
