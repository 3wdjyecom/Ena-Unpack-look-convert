using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Yoshino_USC
{
    /// <summary>
    /// 把 .amv 解码成缓存 MP4（供预览播放）。
    /// 解码使用 <see cref="AmvDecoder"/>（移植自 wamsoft/AlphaMovie 的忠实实现），
    /// 编码仍走外部 ffmpeg 管道。
    /// </summary>
    internal static class AmvConverter
    {
        // 解码器换代（忠实移植版）后必须换 key，避免命中旧的坏缓存
        private const string CacheVersion = "amv-csharp-v7";

        public static string ConvertToMp4(string amvPath, IProgress<double>? progress = null)
        {
            string? ffmpeg = FfmpegLocator.Find();
            if (ffmpeg == null)
                throw new FileNotFoundException("未找到 ffmpeg.exe，无法转换 AMV。");

            string cacheDirectory = Path.Combine(AppContext.BaseDirectory, ".amv_cache");
            try
            {
                Directory.CreateDirectory(cacheDirectory);
            }
            catch (Exception ex)
            {
                throw new InvalidDataException(
                    $"无法创建 AMV 缓存目录：{cacheDirectory}\n{ex.Message}", ex);
            }
            EnsureCacheWritable(cacheDirectory);

            var info = new FileInfo(amvPath);
            string keySource =
                $"{CacheVersion}|{amvPath}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(keySource)));
            string output = Path.Combine(cacheDirectory, key + ".mp4");
            if (File.Exists(output) && new FileInfo(output).Length > 0)
                return output;

            AmvFile amv = AmvDecoder.Open(amvPath);
            // 每次转换用唯一的临时文件：同一文件被连续打开两次时不会互删
            string temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp.mp4";

            var start = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments =
                    $"-y -loglevel error -f rawvideo -pixel_format bgra -video_size {amv.Width}x{amv.Height} " +
                    $"-framerate {amv.Fps.ToString("0.###", CultureInfo.InvariantCulture)} -i - -an " +
                    // yuv420p/libx264 要求宽高为偶数，这里对已经是偶数的尺寸是空操作
                    "-vf \"scale=trunc(iw/2)*2:trunc(ih/2)*2\" " +
                    $"-c:v libx264 -pix_fmt yuv420p -movflags +faststart \"{temporary}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(start)
                ?? throw new InvalidOperationException("无法启动 ffmpeg。");
            Task<string> errorTask = process.StandardError.ReadToEndAsync();
            byte[] canvas = AmvDecoder.CreateCanvas(amv);

            // ffmpeg 提前退出（目录不可写、磁盘满、参数不支持等）时写管道会抛
            // IOException「管道正在关闭」。这里先接住，等拿到它的 stderr 再报真正的原因。
            Exception? writeError = null;
            try
            {
                using Stream input = process.StandardInput.BaseStream;
                for (int i = 0; i < amv.FrameCount; i++)
                {
                    AmvDecoder.DecodeFrame(amv, i, canvas);
                    input.Write(canvas, 0, canvas.Length);
                    progress?.Report((i + 1) * 100.0 / Math.Max(1, amv.FrameCount));
                }
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
            {
                writeError = ex;
            }
            finally
            {
                try { process.StandardInput.Close(); } catch { }
            }

            process.WaitForExit();
            string error = errorTask.GetAwaiter().GetResult().Trim();

            if (process.ExitCode != 0)
            {
                TryDelete(temporary);
                throw new InvalidDataException(
                    "ffmpeg 转换 AMV 失败。\n" +
                    (error.Length > 0 ? error : "（ffmpeg 没有输出错误信息，退出码 " + process.ExitCode + "）"));
            }

            if (writeError != null)
            {
                TryDelete(temporary);
                throw new InvalidDataException(
                    "写入 ffmpeg 管道失败，转换中断：" + writeError.Message +
                    (error.Length > 0 ? "\n" + error : string.Empty), writeError);
            }

            if (!File.Exists(temporary) || new FileInfo(temporary).Length == 0)
            {
                TryDelete(temporary);
                throw new InvalidDataException("ffmpeg 没有生成视频文件。");
            }

            try
            {
                File.Move(temporary, output, true);
            }
            catch (Exception ex)
            {
                TryDelete(temporary);
                throw new InvalidDataException("无法写入 AMV 缓存文件：" + output + "\n" + ex.Message, ex);
            }
            return output;
        }

        /// <summary>确认缓存目录真的能写，避免 ffmpeg 起了才发现写不进去。</summary>
        private static void EnsureCacheWritable(string directory)
        {
            string probe = Path.Combine(directory, ".write_probe_" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
                {
                    stream.WriteByte(0);
                }
            }
            catch (Exception ex)
            {
                throw new InvalidDataException(
                    "AMV 缓存目录不可写：" + directory +
                    "\n请确认程序不在只读位置、磁盘没有写满。\n" + ex.Message, ex);
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
