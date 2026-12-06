using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;

namespace Yoshino_USC
{
    internal sealed class DumpFileItem : INotifyPropertyChanged
    {
        private bool _isChecked;

        public string Category { get; set; } = string.Empty;
        public string FullPath { get; init; } = string.Empty;
        public string RelativePath { get; init; } = string.Empty;
        public string FileName { get; init; } = string.Empty;
        public string Folder { get; init; } = string.Empty;
        public long Length { get; init; }
        public string SizeText { get; init; } = string.Empty;
        public string RealName { get; set; } = string.Empty;
        public string DisplayName => string.IsNullOrWhiteSpace(RealName)
            ? FileName
            : $"{RealName}  ·  {FileName}";

        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (_isChecked == value)
                    return;
                _isChecked = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    internal static class DumpFileScanner
    {
        /// <summary>文件分类。顺序与抓取页筛选框、一键归类生成的目录名一致。</summary>
        public static readonly string[] Categories =
        {
            "图片",
            "视频",
            "音乐",
            "语音（.opus）",
            "脚本",
            "TLG（立绘）",
            "PIMG（CG）",
            ".ks.scn（剧本）",
            ".mtn SD图",
            "其他"
        };

        private static readonly Dictionary<string, int> CategoryOrder = new(StringComparer.Ordinal)
        {
            ["图片"] = 0,
            ["视频"] = 1,
            ["音乐"] = 2,
            ["语音（.opus）"] = 3,
            ["脚本"] = 4,
            ["TLG（立绘）"] = 5,
            ["PIMG（CG）"] = 6,
            [".ks.scn（剧本）"] = 7,
            [".mtn SD图"] = 8,
            ["其他"] = 9
        };

        /// <summary>按路径判断分类。</summary>
        public static string CategoryFor(string path)
        {
            string fileName = Path.GetFileName(path);
            return CategoryFor(fileName, Path.GetExtension(fileName).ToLowerInvariant());
        }

        public static List<DumpFileItem> Scan(string root)
        {
            var results = new List<DumpFileItem>();
            if (!Directory.Exists(root))
                return results;

            var options = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = true,
                ReturnSpecialDirectories = false,
                AttributesToSkip = FileAttributes.ReparsePoint
            };

            try
            {
                foreach (string path in Directory.EnumerateFiles(root, "*", options))
                {
                    FileInfo info;
                    try
                    {
                        info = new FileInfo(path);
                        if (!info.Exists)
                            continue;
                    }
                    catch
                    {
                        continue;
                    }

                    string extension = info.Extension.ToLowerInvariant();
                    string relative = Path.GetRelativePath(root, path);
                    string folder = Path.GetDirectoryName(relative) ?? string.Empty;
                    results.Add(new DumpFileItem
                    {
                        Category = CategoryFor(info.Name, extension),
                        FullPath = path,
                        RelativePath = relative,
                        FileName = info.Name,
                        Folder = folder,
                        Length = info.Length,
                        SizeText = FormatSize(info.Length)
                    });
                }
            }
            catch
            {
                // Return what has been enumerated so far.
            }

            results.Sort((a, b) =>
            {
                int category = GetCategoryRank(a.Category).CompareTo(GetCategoryRank(b.Category));
                return category != 0
                    ? category
                    : string.Compare(a.RelativePath, b.RelativePath, StringComparison.OrdinalIgnoreCase);
            });
            return results;
        }

        private static int GetCategoryRank(string category)
        {
            return CategoryOrder.TryGetValue(category, out int order) ? order : 99;
        }

        private static string CategoryFor(string fileName, string extension)
        {
            // soundlist.csv 是音效/音乐清单，归到音乐而不是脚本
            if (fileName.Equals("soundlist.csv", StringComparison.OrdinalIgnoreCase))
                return "音乐";

            // ".ks.scn" is the complete suffix, not a ".ks" + ".scn" pair.
            if (fileName.EndsWith(".ks.scn", StringComparison.OrdinalIgnoreCase))
                return ".ks.scn（剧本）";

            switch (extension)
            {
                case ".pimg":
                    return "PIMG（CG）";
                case ".mtn":
                    return ".mtn SD图";
                case ".tlg":
                case ".tlg5":
                case ".tlg6":
                    return "TLG（立绘）";
                case ".png":
                case ".jpg":
                case ".jpeg":
                case ".bmp":
                case ".webp":
                case ".gif":
                    return "图片";
                case ".ogg":
                case ".wav":
                case ".mp3":
                case ".flac":
                case ".opus":
                case ".m4a":
                    return "音乐";
                case ".mp4":
                case ".wmv":
                case ".mkv":
                case ".avi":
                case ".webm":
                case ".amv":
                    return "视频";
                case ".ks":
                    return "脚本";
                case ".tjs":
                case ".csv":
                case ".txt":
                case ".ini":
                case ".json":
                case ".toml":
                case ".xml":
                case ".func":
                case ".sli":
                    return "脚本";
                default:
                    return "其他";
            }
        }

        private static string FormatSize(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024)
                return $"{bytes / 1024.0 / 1024.0 / 1024.0:0.##} GB";
            if (bytes >= 1024L * 1024)
                return $"{bytes / 1024.0 / 1024.0:0.##} MB";
            if (bytes >= 1024)
                return $"{bytes / 1024.0:0.#} KB";
            return $"{bytes} B";
        }
    }
}
