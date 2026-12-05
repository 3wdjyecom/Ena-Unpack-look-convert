using System;
using System.IO;
using System.Windows.Media.Imaging;

namespace Yoshino_USC
{
    internal static class PngWriter
    {
        public static void Save(BitmapSource bitmap, string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("没有指定输出文件。", nameof(path));

            string fullPath = Path.GetFullPath(path);
            string? directory = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                throw new DirectoryNotFoundException("输出文件夹不存在。");

            string temporaryPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));

                using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    encoder.Save(stream);
                    stream.Flush(true);
                }

                File.Move(temporaryPath, fullPath, true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    try { File.Delete(temporaryPath); }
                    catch { /* leave the temp file behind rather than masking the real error */ }
                }
            }
        }

        public static void Save(TlgImage image, string path)
        {
            Save(image.CreateBitmapSource(), path);
        }
    }
}
