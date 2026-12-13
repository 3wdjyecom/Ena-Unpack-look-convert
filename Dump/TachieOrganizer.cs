using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Yoshino_USC
{
    internal sealed class TachieOrganizeResult
    {
        public int CharacterCount { get; init; }
        public int FileCount { get; init; }
        public int SkippedCount { get; init; }
        public string OutputRoot { get; init; } = string.Empty;
        public IReadOnlyList<string> Characters { get; init; } = Array.Empty<string>();

        /// <summary>已经在目标目录里、不需要再移动的文件数。</summary>
        public bool AlreadyOrganized => FileCount == 0 && SkippedCount > 0;
    }

    /// <summary>
    /// 一键整理立绘。按 <c>.stand</c> 的人物名把 TLG / sinfo / psd / stand 收进
    /// <c>立绘整理\人物名\</c>。
    ///
    /// 文件可以散落在抓取目录的任意子目录里 —— 「一键归类」会把 stand 放进
    /// <c>其他\</c>、TLG 放进 <c>TLG（立绘）\</c>，所以这里递归扫描整棵目录树，
    /// 已经在 <c>立绘整理\人物名\</c> 里的文件原地跳过，重复执行是安全的。
    /// </summary>
    internal static class TachieOrganizer
    {
        private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".tlg", ".sinfo", ".psd", ".stand"
        };

        private const string TachieFolderName = "立绘整理";

        private static readonly EnumerationOptions ScanOptions = new()
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = true,
            ReturnSpecialDirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        /// <summary>
        /// 扫描整棵目录树，返回识别到的所有人物名（已做重名合并、已排序）。
        /// 供确认对话框和整理流程共用，避免两处规则不一致。
        /// </summary>
        public static IReadOnlyList<string> FindCharacters(string root)
        {
            if (!Directory.Exists(root))
                throw new DirectoryNotFoundException("抓取输出目录不存在。");

            List<string> stems = EnumerateFiles(root)
                .Where(path => Path.GetExtension(path).Equals(".stand", StringComparison.OrdinalIgnoreCase))
                .Select(path => Path.GetFileNameWithoutExtension(path))
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (stems.Count == 0)
                return Array.Empty<string>();

            // 反复抓取时同一个 .stand 可能已经变成「名字_2.stand」；只要基础名字也在，
            // 就当成同一个人物，不要为它单独建一个「名字_2」目录。
            var known = new HashSet<string>(stems, StringComparer.OrdinalIgnoreCase);
            var characters = new List<string>();
            foreach (string stem in stems)
            {
                string? baseName = StripDuplicateSuffix(stem, known);
                characters.Add(baseName ?? stem);
            }

            return characters
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static TachieOrganizeResult Organize(string root)
        {
            IReadOnlyList<string> characterNames = FindCharacters(root);
            if (characterNames.Count == 0)
                throw new InvalidDataException("没有找到 .stand 人物文件，无法识别立绘人物。");

            var files = EnumerateFiles(root)
                .Where(path => Extensions.Contains(Path.GetExtension(path)))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();

            string outputRoot = Path.Combine(root, TachieFolderName);
            var assignments = characterNames.ToDictionary(
                name => name,
                _ => new List<string>(),
                StringComparer.OrdinalIgnoreCase);

            foreach (string file in files)
            {
                string? owner = FindOwner(file, characterNames);
                if (owner == null)
                    continue;
                assignments[owner].Add(file);
            }

            int moved = 0;
            int skipped = 0;
            var organizedCharacters = new List<string>();

            foreach (string character in characterNames)
            {
                List<string> matches = assignments[character];
                if (matches.Count == 0)
                    continue;

                string characterDirectory = Path.Combine(outputRoot, Sanitize(character));
                Directory.CreateDirectory(characterDirectory);
                organizedCharacters.Add(character);

                foreach (string file in matches)
                {
                    // 已经在目标目录里：重复执行时不要给自己造出「_2」副本
                    string? currentDirectory = Path.GetDirectoryName(file);
                    if (currentDirectory != null &&
                        currentDirectory.TrimEnd(Path.DirectorySeparatorChar)
                            .Equals(characterDirectory.TrimEnd(Path.DirectorySeparatorChar),
                                StringComparison.OrdinalIgnoreCase))
                    {
                        skipped++;
                        continue;
                    }

                    string destination = GetUniquePath(characterDirectory, Path.GetFileName(file));
                    File.Move(file, destination);
                    moved++;
                }
            }

            if (moved == 0 && skipped == 0)
                throw new InvalidDataException("没有找到可以整理的立绘、sinfo、psd 或 stand 文件。");

            return new TachieOrganizeResult
            {
                CharacterCount = organizedCharacters.Count,
                FileCount = moved,
                SkippedCount = skipped,
                OutputRoot = outputRoot,
                Characters = organizedCharacters
            };
        }

        /// <summary>文件属于哪个人物：取最长匹配。</summary>
        private static string? FindOwner(string file, IReadOnlyList<string> characters)
        {
            string stem = Path.GetFileNameWithoutExtension(file);
            return characters
                .Where(character => BelongsToCharacter(stem, character) ||
                                    BelongsToCharacter(stem, TrimDuplicateSuffix(character)))
                .OrderByDescending(character => character.Length)
                .FirstOrDefault();
        }

        /// <summary>去掉「名字_2」尾部的重复编号；没有编号时原样返回。</summary>
        private static string TrimDuplicateSuffix(string name)
        {
            int underscore = name.LastIndexOf('_');
            if (underscore <= 0 || underscore == name.Length - 1)
                return name;

            string suffix = name[(underscore + 1)..];
            return suffix.All(char.IsDigit) ? name[..underscore] : name;
        }

        /// <summary>「名字_2」「名字_3」这种重复抓取产生的名称，归并到「名字」。</summary>
        private static string? StripDuplicateSuffix(string stem, HashSet<string> known)
        {
            string baseName = TrimDuplicateSuffix(stem);
            return baseName.Equals(stem, StringComparison.Ordinal) ? null
                : known.Contains(baseName) ? baseName : null;
        }

        private static bool BelongsToCharacter(string stem, string character)
        {
            if (stem.Equals(character, StringComparison.OrdinalIgnoreCase))
                return true;
            if (stem.Length <= character.Length ||
                !stem.StartsWith(character, StringComparison.OrdinalIgnoreCase))
                return false;

            char next = stem[character.Length];
            return (next >= 'a' && next <= 'z') ||
                   (next >= 'A' && next <= 'Z') ||
                   (next >= '0' && next <= '9') ||
                   next == '_';
        }

        private static IEnumerable<string> EnumerateFiles(string root)
        {
            try
            {
                return Directory.EnumerateFiles(root, "*", ScanOptions).ToList();
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        private static string GetUniquePath(string directory, string fileName)
        {
            string path = Path.Combine(directory, fileName);
            if (!File.Exists(path))
                return path;

            string stem = Path.GetFileNameWithoutExtension(fileName);
            string extension = Path.GetExtension(fileName);
            for (int i = 2; ; i++)
            {
                path = Path.Combine(directory, $"{stem}_{i}{extension}");
                if (!File.Exists(path))
                    return path;
            }
        }

        private static string Sanitize(string name)
        {
            string result = string.Join("_", name.Split(Path.GetInvalidFileNameChars()));
            return string.IsNullOrWhiteSpace(result) ? "未命名" : result.Trim();
        }
    }
}
