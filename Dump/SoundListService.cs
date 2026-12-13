using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Yoshino_USC
{
    /// <summary>
    /// Reads soundlist.csv (filename,title) and resolves internal BGM names such
    /// as bgm01.opus to their real titles.
    /// </summary>
    internal static class SoundListService
    {
        private static readonly Dictionary<string, string> Titles =
            new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> BaseTitles =
            new(StringComparer.OrdinalIgnoreCase);
        private static string? _loadedPath;
        private static DateTime _loadedWriteTime;
        private static string? _manualPath;

        public static string? ManualPath => _manualPath;
        public static bool HasEntries => Titles.Count > 0;

        public static int Mount(string path)
        {
            string fullPath = Path.GetFullPath(path);
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("找不到 soundlist 文件。", fullPath);

            Dictionary<string, string> titles = ReadTitles(fullPath);
            if (titles.Count == 0)
                throw new InvalidDataException("没有从 soundlist 中读到有效的曲名。");

            ReplaceTitles(titles);
            _manualPath = fullPath;
            _loadedPath = fullPath;
            _loadedWriteTime = File.GetLastWriteTimeUtc(fullPath);
            return titles.Count;
        }

        public static IReadOnlyDictionary<string, string> LoadForDirectory(
            string? dumpDirectory, string? extraDirectory = null)
        {
            // A manually mounted list takes precedence until the app is closed.
            if (_manualPath != null)
                return Titles;

            string? csv = FindCsv(dumpDirectory, extraDirectory);
            if (csv == null)
            {
                Titles.Clear();
                BaseTitles.Clear();
                _loadedPath = null;
                return Titles;
            }

            try
            {
                DateTime writeTime = File.GetLastWriteTimeUtc(csv);
                if (string.Equals(_loadedPath, csv, StringComparison.OrdinalIgnoreCase) &&
                    _loadedWriteTime == writeTime)
                    return Titles;

                Dictionary<string, string> titles = ReadTitles(csv);
                ReplaceTitles(titles);
                _loadedPath = csv;
                _loadedWriteTime = writeTime;
            }
            catch
            {
                // Keep the previous mapping if the list is malformed.
            }

            return Titles;
        }

        private static Dictionary<string, string> ReadTitles(string path)
        {
            var titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string text = TextFile.ReadAllText(path);

            foreach (string rawLine in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                string trimmed = rawLine.Trim();
                if (string.IsNullOrWhiteSpace(trimmed))
                    continue;

                if (trimmed.StartsWith("#+,", StringComparison.Ordinal))
                    trimmed = trimmed[3..];
                else if (trimmed.StartsWith("#", StringComparison.Ordinal))
                    continue;

                // 逗号分隔，格式是「ファイル名,タイトル,」：
                //   bgm01,Morning Coffee,        -> 第三列为空，标题只取第二列
                //   bgm01,"标题, 带逗号",        -> 引号内不切分
                List<string> fields = SplitCsvLine(trimmed);
                if (fields.Count < 2)
                    continue;

                string id = NormalizeId(fields[0]);
                string title = fields[1].Trim();
                if (fields.Count > 2 &&
                    fields.Skip(2).Any(value => !string.IsNullOrWhiteSpace(value)))
                {
                    // 只有当后面还有实际内容时，才用逗号把剩余列拼回标题
                    title = string.Join(",", fields.Skip(1)).Trim();
                }

                if (id.Length == 0 || title.Length == 0)
                    continue;
                titles[id] = title;
            }
            return titles;
        }

        /// <summary>按 CSV 规则切一行：支持双引号包裹、"" 转义。</summary>
        private static List<string> SplitCsvLine(string line)
        {
            var fields = new List<string>();
            var builder = new System.Text.StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            builder.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        builder.Append(c);
                    }
                }
                else if (c == '"')
                {
                    inQuotes = true;
                }
                else if (c == ',')
                {
                    fields.Add(builder.ToString());
                    builder.Clear();
                }
                else
                {
                    builder.Append(c);
                }
            }

            fields.Add(builder.ToString());
            return fields;
        }

        private static void ReplaceTitles(IReadOnlyDictionary<string, string> titles)
        {
            Titles.Clear();
            BaseTitles.Clear();
            foreach (KeyValuePair<string, string> pair in titles)
            {
                Titles[pair.Key] = pair.Value;
                string baseId = BaseId(pair.Key);
                if (!BaseTitles.ContainsKey(baseId))
                    BaseTitles[baseId] = pair.Value;
            }
        }

        public static string? ResolveTitle(
            string fileName, IReadOnlyDictionary<string, string>? titles = null)
        {
            if (titles == null || titles.Count == 0)
                titles = Titles;
            string id = NormalizeId(Path.GetFileNameWithoutExtension(fileName));
            if (titles.TryGetValue(id, out string? title))
                return title;

            // soundlist often stores a variant suffix (BGM51v) while the
            // extracted file is named bgm51; fall back to the stem.
            string baseId = BaseId(id);
            return BaseTitles.TryGetValue(baseId, out title) ? title : null;
        }

        private static string BaseId(string id)
        {
            Match match = Regex.Match(id, @"^[A-Za-z]+\d+", RegexOptions.IgnoreCase);
            return match.Success ? match.Value.ToUpperInvariant() : id.ToUpperInvariant();
        }

        public static string? FindCsv(string? dumpDirectory, string? extraDirectory = null)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var candidates = new List<string>();

            void AddDirectory(string? directory)
            {
                if (string.IsNullOrWhiteSpace(directory))
                    return;
                string full = Path.GetFullPath(directory);
                if (seen.Add(full))
                    candidates.Add(full);
            }

            AddDirectory(dumpDirectory);
            AddDirectory(extraDirectory);

            string? current = dumpDirectory;
            for (int i = 0; i < 4 && !string.IsNullOrEmpty(current); i++)
            {
                current = Path.GetDirectoryName(current);
                AddDirectory(current);
            }

            foreach (string candidate in candidates)
            {
                foreach (string fileName in CsvNames)
                {
                    string path = Path.Combine(candidate, fileName);
                    if (File.Exists(path))
                        return path;
                }
            }

            // 一键归类会把 soundlist.csv 一起移进「音乐」这类子目录，
            // 所以在抓取目录下面再找两层，避免曲名突然全部失效。
            foreach (string candidate in candidates)
            {
                string? found = FindInSubdirectories(candidate);
                if (found != null)
                    return found;
            }

            return null;
        }

        private static readonly string[] CsvNames =
        {
            "soundlist_cn.csv", "soundlist_tw.csv", "soundlist.csv"
        };

        private static string? FindInSubdirectories(string root)
        {
            if (!Directory.Exists(root))
                return null;

            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                MaxRecursionDepth = 2,
                IgnoreInaccessible = true,
                ReturnSpecialDirectories = false
            };

            foreach (string name in CsvNames)
            {
                try
                {
                    string? hit = Directory
                        .EnumerateFiles(root, name, options)
                        .OrderBy(path => path.Length)
                        .FirstOrDefault();
                    if (hit != null)
                        return hit;
                }
                catch
                {
                    // 忽略不可访问的目录
                }
            }

            return null;
        }

        private static string NormalizeId(string value)
        {
            string name = Path.GetFileNameWithoutExtension(value.Trim());
            return name.ToUpperInvariant();
        }
    }
}
