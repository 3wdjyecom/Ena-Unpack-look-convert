using System;
using System.Collections.Generic;
using System.IO;

namespace Yoshino_USC
{
    internal sealed class CacheCleanResult
    {
        public int FileCount { get; init; }
        public long Bytes { get; init; }
        public int FailedCount { get; init; }
    }

    /// <summary>
    /// 清理程序运行时产生的缓存目录（媒体预览、剧本解析、AMV 转码）。
    /// 只处理程序目录下的固定几个目录，不会碰抓取输出目录。
    /// </summary>
    internal static class CacheCleaner
    {
        private static readonly string[] DirectoryNames =
        {
            ".media_cache",
            ".scn_cache",
            ".amv_cache"
        };

        public static IReadOnlyList<string> Directories { get; } = BuildDirectories();

        private static IReadOnlyList<string> BuildDirectories()
        {
            var list = new List<string>(DirectoryNames.Length);
            foreach (string name in DirectoryNames)
                list.Add(Path.Combine(AppContext.BaseDirectory, name));
            return list;
        }

        public static long MeasureBytes()
        {
            long total = 0;
            foreach (string directory in Directories)
                total += DirectorySize(directory);
            return total;
        }

        /// <summary>删除所有缓存文件，返回删除数量与释放的字节数。</summary>
        public static CacheCleanResult Clear()
        {
            int files = 0;
            int failed = 0;
            long bytes = 0;

            foreach (string directory in Directories)
            {
                if (!Directory.Exists(directory))
                    continue;

                foreach (string file in EnumerateFiles(directory))
                {
                    long length;
                    try
                    {
                        length = new FileInfo(file).Length;
                    }
                    catch
                    {
                        length = 0;
                    }

                    try
                    {
                        File.Delete(file);
                        files++;
                        bytes += length;
                    }
                    catch
                    {
                        failed++;
                    }
                }

                // 目录本身删不掉（比如还有文件被占用）不算错误，下次再清
                try
                {
                    if (Directory.Exists(directory))
                        Directory.Delete(directory, true);
                }
                catch
                {
                    // ignore
                }
            }

            return new CacheCleanResult
            {
                FileCount = files,
                Bytes = bytes,
                FailedCount = failed
            };
        }

        public static string FormatSize(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024)
                return $"{bytes / 1024.0 / 1024.0 / 1024.0:0.##} GB";
            if (bytes >= 1024L * 1024)
                return $"{bytes / 1024.0 / 1024.0:0.##} MB";
            if (bytes >= 1024)
                return $"{bytes / 1024.0:0.#} KB";
            return $"{bytes} B";
        }

        private static IEnumerable<string> EnumerateFiles(string directory)
        {
            var options = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = true,
                ReturnSpecialDirectories = false,
                AttributesToSkip = FileAttributes.ReparsePoint
            };

            List<string> files = new List<string>();
            try
            {
                foreach (string path in Directory.EnumerateFiles(directory, "*", options))
                    files.Add(path);
            }
            catch
            {
                // 返回已经枚举到的部分
            }
            return files;
        }

        private static long DirectorySize(string directory)
        {
            if (!Directory.Exists(directory))
                return 0;

            long total = 0;
            foreach (string file in EnumerateFiles(directory))
            {
                try { total += new FileInfo(file).Length; }
                catch { }
            }
            return total;
        }
    }
}
