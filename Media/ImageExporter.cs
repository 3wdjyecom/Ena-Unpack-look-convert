using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Yoshino_USC
{
    internal static class ImageExporter
    {
        public static void Save(BitmapSource bitmap, string path, string format)
        {
            string fullPath = Path.GetFullPath(path);
            string tempPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                BitmapEncoder encoder = format.ToUpperInvariant() switch
                {
                    "JPG" or "JPEG" => new JpegBitmapEncoder { QualityLevel = 95 },
                    "BMP" => new BmpBitmapEncoder(),
                    _ => new PngBitmapEncoder()
                };

                BitmapSource source = format.Equals("JPG", StringComparison.OrdinalIgnoreCase) ||
                                      format.Equals("JPEG", StringComparison.OrdinalIgnoreCase)
                    ? FlattenOnWhite(bitmap)
                    : bitmap;

                encoder.Frames.Add(BitmapFrame.Create(source));
                using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    encoder.Save(stream);
                    stream.Flush(true);
                }
                File.Move(tempPath, fullPath, true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); }
                    catch { }
                }
            }
        }

        public static void SaveWebp(BitmapSource bitmap, string path, string ffmpegPath)
        {
            string pngPath = MediaTemp.CreatePath(".png");
            string webpPath = MediaTemp.CreatePath(".webp");
            try
            {
                Save(bitmap, pngPath, "PNG");
                string args = $"-hide_banner -loglevel error -y -i {FfmpegRunner.Quote(pngPath)} {FfmpegRunner.Quote(webpPath)}";
                if (!FfmpegRunner.Run(ffmpegPath, args, out string error))
                    throw new InvalidOperationException("WebP 转换失败：" + error);
                File.Copy(webpPath, path, true);
            }
            finally
            {
                MediaTemp.TryDelete(pngPath);
                MediaTemp.TryDelete(webpPath);
            }
        }

        private static BitmapSource FlattenOnWhite(BitmapSource source)
        {
            var visual = new DrawingVisual();
            using (DrawingContext context = visual.RenderOpen())
            {
                context.DrawRectangle(Brushes.White, null, new Rect(0, 0, source.PixelWidth, source.PixelHeight));
                context.DrawImage(source, new Rect(0, 0, source.PixelWidth, source.PixelHeight));
            }

            var result = new RenderTargetBitmap(
                source.PixelWidth, source.PixelHeight, source.DpiX, source.DpiY, PixelFormats.Pbgra32);
            result.Render(visual);
            result.Freeze();
            return result;
        }
    }
}
