using System;
using System.Collections.Generic;
using System.IO;

namespace Yoshino_USC
{
    internal static class PimgExporter
    {
        public static string ExportOne(PimgTlgEntry entry, string path)
        {
            if (entry == null)
                throw new ArgumentNullException(nameof(entry));

            string fullPath = Path.GetFullPath(path);
            string? directory = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                throw new DirectoryNotFoundException("输出文件夹不存在。");

            File.WriteAllBytes(fullPath, entry.Data);
            return fullPath;
        }

        public static IReadOnlyList<string> ExportAll(PimgFile pimg, string pimgPath, string directory)
        {
            if (pimg == null)
                throw new ArgumentNullException(nameof(pimg));
            if (!Directory.Exists(directory))
                throw new DirectoryNotFoundException("输出文件夹不存在。");

            string baseName = Path.GetFileNameWithoutExtension(pimgPath);
            var written = new List<string>();

            foreach (PimgTlgEntry entry in pimg.Entries)
            {
                string suggested = entry.SuggestedFileName(baseName);
                string target = GetUniquePath(directory, suggested);
                File.WriteAllBytes(target, entry.Data);
                written.Add(target);
            }

            return written;
        }

        private static string GetUniquePath(string directory, string fileName)
        {
            string path = Path.Combine(directory, fileName);
            if (!File.Exists(path))
                return path;

            string stem = Path.GetFileNameWithoutExtension(fileName);
            string extension = Path.GetExtension(fileName);
            for (int i = 2; i < 10000; i++)
            {
                path = Path.Combine(directory, $"{stem}_{i}{extension}");
                if (!File.Exists(path))
                    return path;
            }

            throw new IOException("无法为导出的 TLG 生成唯一文件名。");
        }
    }
}
