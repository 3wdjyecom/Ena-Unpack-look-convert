using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Yoshino_USC
{
    internal sealed class GalleryUnlockPlan
    {
        public string SavePath { get; init; } = string.Empty;
        public IReadOnlyList<string> CgKeys { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> BgmKeys { get; init; } = Array.Empty<string>();
        public IReadOnlyList<string> ProgressKeys { get; init; } = Array.Empty<string>();
        public string ReferencePath { get; init; } = string.Empty;
        public int ExistingCgCount { get; init; }
        public int ExistingBgmCount { get; init; }
    }

    internal sealed class GalleryUnlockResult
    {
        public int CgCount { get; init; }
        public int BgmCount { get; init; }
        public int ProgressCount { get; init; }
        public string BackupPath { get; init; } = string.Empty;
    }

    /// <summary>
    /// Adds/updates the cg_* and bgm_* flags in a Kirikiri datasu.ksd file.
    /// The file is rewritten in Kirikiri scramble mode 2 (Deflate).
    /// </summary>
    internal static class DatasuUnlockService
    {
        public static GalleryUnlockPlan CreatePlan(string savePath, string? searchDirectory)
        {
            SaveParseResult parsed = SaveFileService.Parse(savePath);
            if (parsed.IsBinary)
                throw new InvalidDataException("这不是可识别的 datasu 文本存档。");

            string text = parsed.Text;
            var cgKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var bgmKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var progressKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string? listDirectory = FindListDirectory(savePath, searchDirectory);
            if (listDirectory != null)
            {
                string? cgList = FindFile(listDirectory, "cglist.csv");
                if (cgList != null)
                {
                    foreach (string id in ReadCgIds(cgList))
                        cgKeys.Add("cg_" + id);
                }

                string? soundList = FindFile(
                    listDirectory, "soundlist_cn.csv", "soundlist_tw.csv", "soundlist.csv");
                if (soundList != null)
                {
                    foreach (string id in ReadSoundIds(soundList))
                    {
                        bgmKeys.Add("bgm_" + id);
                        Match stem = Regex.Match(id, @"^[A-Z]+\d+", RegexOptions.IgnoreCase);
                        if (stem.Success)
                            bgmKeys.Add("bgm_" + stem.Value.ToUpperInvariant());
                    }
                }
            }

            // Keep flags already present even when no external list is found.
            foreach (Match match in Regex.Matches(text, "\"((?:cg_|bgm_)[^\"]+)\"\\s*=>"))
            {
                string key = match.Groups[1].Value;
                if (key.StartsWith("cg_", StringComparison.OrdinalIgnoreCase))
                    cgKeys.Add(key);
                else
                    bgmKeys.Add(key);
            }

            // A completed datasu in a sibling savedata folder is a reliable
            // template for route/scenario progress keys.  We only copy the
            // progress flags, never user preferences.
            string? reference = FindReferenceSave(savePath);
            if (reference != null)
            {
                try
                {
                    SaveParseResult referenceSave = SaveFileService.Parse(reference);
                    var referenceCg = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var referenceBgm = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (Match match in Regex.Matches(
                                 referenceSave.Text, "\"([^\"]+)\"\\s*=>"))
                    {
                        string key = match.Groups[1].Value;
                        if (key.StartsWith("cg_", StringComparison.OrdinalIgnoreCase))
                            referenceCg.Add(key);
                        else if (key.StartsWith("bgm_", StringComparison.OrdinalIgnoreCase))
                            referenceBgm.Add(key);
                        if (IsProgressKey(key))
                            progressKeys.Add(key);
                    }

                    // A completed save is the authoritative set of flags the
                    // game itself recognizes.  Do not add hundreds of gallery
                    // entries that the game never registered.
                    if (referenceCg.Count > 0)
                    {
                        cgKeys.Clear();
                        cgKeys.UnionWith(referenceCg);
                    }
                    if (referenceBgm.Count > 0)
                    {
                        bgmKeys.Clear();
                        bgmKeys.UnionWith(referenceBgm);
                    }
                }
                catch
                {
                    reference = null;
                }
            }

            return new GalleryUnlockPlan
            {
                SavePath = savePath,
                CgKeys = cgKeys.OrderBy(key => key, StringComparer.OrdinalIgnoreCase).ToList(),
                BgmKeys = bgmKeys.OrderBy(key => key, StringComparer.OrdinalIgnoreCase).ToList(),
                ProgressKeys = progressKeys.OrderBy(key => key, StringComparer.OrdinalIgnoreCase).ToList(),
                ReferencePath = reference ?? string.Empty,
                ExistingCgCount = Regex.Matches(text, "\"cg_[^\"]+\"\\s*=>").Count,
                ExistingBgmCount = Regex.Matches(text, "\"bgm_[^\"]+\"\\s*=>").Count
            };
        }

        public static GalleryUnlockResult Apply(GalleryUnlockPlan plan)
        {
            SaveParseResult parsed = SaveFileService.Parse(plan.SavePath);
            string text = parsed.Text;
            var existing = new HashSet<string>(
                Regex.Matches(text, "\"((?:cg_|bgm_)[^\"]+)\"\\s*=>")
                    .Select(match => match.Groups[1].Value),
                StringComparer.OrdinalIgnoreCase);

            var allKeys = plan.CgKeys
                .Concat(plan.BgmKeys)
                .Concat(plan.ProgressKeys)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var missing = new List<string>();
            foreach (string key in allKeys)
            {
                if (!existing.Contains(key))
                {
                    missing.Add(key);
                    continue;
                }

                string pattern = "(\"" + Regex.Escape(key) + "\"\\s*=>\\s*)(?:\"(?:\\\\.|[^\"])*\"|[^,\\r\\n]+)";
                text = Regex.Replace(text, pattern, "${1}1", RegexOptions.Singleline);
            }

            if (missing.Count > 0)
                text = AppendFlags(text, missing);

            byte[] utf16 = Encoding.Unicode.GetBytes(text);
            byte[] compressed = Deflate(utf16);
            byte[] output = new byte[5 + 8 + 8 + 2 + compressed.Length];
            output[0] = 0xFE;
            output[1] = 0xFE;
            output[2] = 0x02;
            output[3] = 0xFF;
            output[4] = 0xFE;
            // Kirikiri's compressed-length field includes the two-byte zlib
            // header (78 9C), unlike the raw Deflate payload length.
            BitConverter.GetBytes((long)compressed.Length + 2).CopyTo(output, 5);
            BitConverter.GetBytes((long)utf16.Length).CopyTo(output, 13);
            output[21] = 0x78;
            output[22] = 0x9C;
            compressed.CopyTo(output, 23);

            string backupPath = plan.SavePath + ".bak." + DateTime.Now.ToString("yyyyMMdd_HHmmss");
            File.Copy(plan.SavePath, backupPath, false);
            string temporary = plan.SavePath + ".tmp";
            File.WriteAllBytes(temporary, output);
            try
            {
                SaveParseResult check = SaveFileService.Parse(temporary);
                if (check.IsBinary || string.IsNullOrEmpty(check.Text))
                    throw new InvalidDataException("写入后的存档校验失败。");
            }
            catch
            {
                File.Delete(temporary);
                throw;
            }
            File.Move(temporary, plan.SavePath, true);

            return new GalleryUnlockResult
            {
                CgCount = plan.CgKeys.Count,
                BgmCount = plan.BgmKeys.Count,
                ProgressCount = plan.ProgressKeys.Count,
                BackupPath = backupPath
            };
        }

        private static string AppendFlags(string text, IReadOnlyList<string> keys)
        {
            int close = text.LastIndexOf(']');
            if (close < 0)
                throw new InvalidDataException("datasu 内容不是有效的 TJS 表。");

            var builder = new StringBuilder(text[..close].TrimEnd());
            if (builder.Length > 0 && builder[^1] != ',')
                builder.Append(',');
            for (int i = 0; i < keys.Count; i++)
            {
                if (i > 0)
                    builder.Append(',');
                string quoted = keys[i].Replace("\\", "\\\\").Replace("\"", "\\\"");
                builder.Append("\r\n \"").Append(quoted).Append("\" => 1");
            }
            builder.Append("\r\n]");
            return builder.ToString();
        }

        private static byte[] Deflate(byte[] data)
        {
            using var output = new MemoryStream();
            using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, true))
                deflate.Write(data, 0, data.Length);
            return output.ToArray();
        }

        private static string? FindReferenceSave(string savePath)
        {
            string? directory = Path.GetDirectoryName(savePath);
            if (string.IsNullOrEmpty(directory))
                return null;

            try
            {
                return Directory.EnumerateDirectories(directory)
                    .Select(path => Path.Combine(path, "datasu.ksd"))
                    .Where(path => File.Exists(path) &&
                                   !string.Equals(path, savePath, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(path => new FileInfo(path).Length)
                    .FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }

        private static bool IsProgressKey(string key)
        {
            if (key.StartsWith("cg_", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("bgm_", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("clear", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("ac_", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("replay_", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("select_", StringComparison.OrdinalIgnoreCase))
                return true;
            return key.Contains('*');
        }

        private static string? FindListDirectory(string savePath, string? searchDirectory)
        {
            var candidates = new List<string>();
            string? saveDirectory = Path.GetDirectoryName(savePath);
            if (!string.IsNullOrEmpty(saveDirectory))
                candidates.Add(saveDirectory);
            if (!string.IsNullOrWhiteSpace(searchDirectory))
                candidates.Add(searchDirectory);

            foreach (string candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (FindFile(candidate, "cglist.csv") != null ||
                    FindFile(candidate, "soundlist_cn.csv", "soundlist.csv") != null)
                    return candidate;
            }
            return null;
        }

        private static string? FindFile(string directory, params string[] names)
        {
            foreach (string name in names)
            {
                string path = Path.Combine(directory, name);
                if (File.Exists(path))
                    return path;
            }
            return null;
        }

        private static IEnumerable<string> ReadCgIds(string path)
        {
            foreach (string line in ReadLines(path))
            {
                foreach (string cell in line.Split(','))
                {
                    string id = cell.Trim();
                    if (Regex.IsMatch(id, "^(EV|SD)[A-Za-z0-9]+$", RegexOptions.IgnoreCase))
                        yield return id.ToUpperInvariant();
                }
            }
        }

        private static IEnumerable<string> ReadSoundIds(string path)
        {
            foreach (string line in ReadLines(path))
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal))
                    continue;
                string id = trimmed.Split(',')[0].Trim();
                if (id.Length > 0)
                    yield return id.ToUpperInvariant();
            }
        }

        private static IEnumerable<string> ReadLines(string path)
        {
            using var reader = new StreamReader(path, Encoding.UTF8, true);
            string? line;
            while ((line = reader.ReadLine()) != null)
                yield return line;
        }
    }
}
