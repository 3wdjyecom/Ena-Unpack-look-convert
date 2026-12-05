using System;
using System.IO;

namespace Yoshino_USC
{
    internal static class MediaTemp
    {
        public static string DirectoryPath
        {
            get
            {
                string path = Path.Combine(AppContext.BaseDirectory, ".media_cache");
                System.IO.Directory.CreateDirectory(path);
                return path;
            }
        }

        public static string CreatePath(string extension)
        {
            if (string.IsNullOrWhiteSpace(extension))
                extension = ".tmp";
            if (!extension.StartsWith(".", StringComparison.Ordinal))
                extension = "." + extension;
            return Path.Combine(DirectoryPath, Guid.NewGuid().ToString("N") + extension);
        }

        public static void TryDelete(string? path)
        {
            if (string.IsNullOrEmpty(path))
                return;
            try { File.Delete(path); } catch { }
        }
    }
}
