using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Yoshino_USC
{
    internal sealed class DumpOrganizeResult
    {
        public int FileCount { get; init; }
        public string OutputRoot { get; init; } = string.Empty;
        public IReadOnlyList<KeyValuePair<string, int>> Categories { get; init; } =
            Array.Empty<KeyValuePair<string, int>>();
    }

    /// <summary>
    /// 一键归类：把抓取输出目录里的文件按 <see cref="DumpFileScanner.Categories"/>
    /// 移动到同名子目录。分类规则与抓取页筛选框完全一致。
    /// </summary>
    internal static class DumpFileOrganizer
    {
        public const string TachieFolderName = "立绘整理";

        /// <summary>分类名 → 子目录名（去掉开头的小圆点等不适合做目录名的字符）。</summary>
        public static string FolderNameFor(string category)
        {
            string name = category.Trim().TrimStart('.');
            foreach (char invalid in Path.GetInvalidFileNameChars())
                name = name.Replace(invalid, '_');
            return string.IsNullOrWhiteSpace(name) ? "其他" : name;
        }

        /// <summary>归类时会被跳过的顶层目录名：各分类目录 + 立绘整理。</summary>
        public static HashSet<string> ReservedFolders()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { TachieFolderName };
            foreach (string category in DumpFileScanner.Categories)
                set.Add(FolderNameFor(category));
            return set;
        }

        /// <summary>统计会被归类的文件数量，用来确认对话框里展示。</summary>
        public static int CountMovable(string root)
        {
            if (!Directory.Exists(root))
                return 0;

            HashSet<string> reserved = ReservedFolders();
            int count = 0;
            foreach (string file in EnumerateFiles(root))
            {
                if (!IsMovable(root, file, reserved))
                    continue;
                count++;
            }
            return count;
        }

        public static DumpOrganizeResult Organize(string root)
        {
            if (!Directory.Exists(root))
                throw new DirectoryNotFoundException("抓取输出目录不存在。");

            HashSet<string> reserved = ReservedFolders();
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            int moved = 0;

            foreach (string file in EnumerateFiles(root).ToList())
            {
                if (!IsMovable(root, file, reserved))
                    continue;

                string category = DumpFileScanner.CategoryFor(file);
                string folder = Path.Combine(root, FolderNameFor(category));

                try
                {
                    Directory.CreateDirectory(folder);
                    string destination = GetUniquePath(folder, Path.GetFileName(file));
                    File.Move(file, destination);
                }
                catch (IOException)
                {
                    // 单个文件失败（被占用等）不影响其余文件
                    continue;
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }

                moved++;
                counts.TryGetValue(category, out int before);
                counts[category] = before + 1;
            }

            if (moved == 0)
                throw new InvalidDataException("没有需要归类的文件（可能已经归类过了）。");

            var ordered = counts
                .OrderBy(pair => Array.IndexOf(DumpFileScanner.Categories, pair.Key))
                .ThenBy(pair => pair.Key, StringComparer.Ordinal)
                .ToList();

            return new DumpOrganizeResult
            {
                FileCount = moved,
                OutputRoot = root,
                Categories = ordered
            };
        }

        private static bool IsMovable(string root, string file, HashSet<string> reserved)
        {
            string relative = Path.GetRelativePath(root, file);
            if (relative.StartsWith("..", StringComparison.Ordinal))
                return false;

            string? top = relative
                .Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                    StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault();
            if (top == null)
                return false;

            // 已经在分类目录 / 立绘整理里，不要再挪一次
            return !reserved.Contains(top);
        }

        private static IEnumerable<string> EnumerateFiles(string root)
        {
            var options = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = true,
                ReturnSpecialDirectories = false,
                AttributesToSkip = FileAttributes.ReparsePoint
            };

            var files = new List<string>();
            try
            {
                foreach (string path in Directory.EnumerateFiles(root, "*", options))
                    files.Add(path);
            }
            catch
            {
                // 返回已经枚举到的部分
            }
            return files;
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
    }
}
