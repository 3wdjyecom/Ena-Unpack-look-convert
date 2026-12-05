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
        public string OutputRoot { get; init; } = string.Empty;
        public IReadOnlyList<string> Characters { get; init; } = Array.Empty<string>();
    }

    internal static class TachieOrganizer
    {
        private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".tlg", ".sinfo", ".psd", ".stand"
        };

        public static TachieOrganizeResult Organize(string root)
        {
            if (!Directory.Exists(root))
                throw new DirectoryNotFoundException("抓取输出目录不存在。");

            string[] standFiles = Directory.EnumerateFiles(root, "*.stand", SearchOption.TopDirectoryOnly)
                .ToArray();
            var characterNames = standFiles
                .Select(path => Path.GetFileNameWithoutExtension(path))
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (characterNames.Count == 0)
                throw new InvalidDataException("没有找到 .stand 人物文件，无法识别立绘人物。");

            var files = Directory.EnumerateFiles(root, "*", SearchOption.TopDirectoryOnly)
                .Where(path => Extensions.Contains(Path.GetExtension(path)))
                .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                .ToList();

            string outputRoot = Path.Combine(root, "立绘整理");
            int moved = 0;
            var organizedCharacters = new List<string>();

            var assignments = new List<(string Character, List<string> Files)>();
            foreach (string character in characterNames)
                assignments.Add((character, new List<string>()));

            foreach (string file in files)
            {
                string stem = Path.GetFileNameWithoutExtension(file);
                string? owner = characterNames
                    .Where(character => BelongsToCharacter(stem, character))
                    .OrderByDescending(character => character.Length)
                    .FirstOrDefault();
                if (owner == null)
                    continue;

                assignments.First(item =>
                    item.Character.Equals(owner, StringComparison.OrdinalIgnoreCase)).Files.Add(file);
            }

            foreach ((string character, List<string> matches) in assignments)
            {
                if (matches.Count == 0)
                    continue;

                string characterDirectory = Path.Combine(outputRoot, Sanitize(character));
                Directory.CreateDirectory(characterDirectory);
                organizedCharacters.Add(character);

                foreach (string file in matches)
                {
                    string destination = GetUniquePath(characterDirectory, Path.GetFileName(file));
                    File.Move(file, destination);
                    moved++;
                }
            }

            if (moved == 0)
                throw new InvalidDataException("没有找到可以整理的立绘、sinfo、psd 或 stand 文件。");

            return new TachieOrganizeResult
            {
                CharacterCount = organizedCharacters.Count,
                FileCount = moved,
                OutputRoot = outputRoot,
                Characters = organizedCharacters
            };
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
