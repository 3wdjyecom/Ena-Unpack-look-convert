using System;
using System.IO;

namespace Yoshino_USC
{
    internal static class MediaExporter
    {
        public static string Convert(
            string inputPath, string outputPath, string format, IProgress<double>? progress = null)
        {
            string? ffmpeg = FfmpegLocator.Find();
            if (ffmpeg == null)
                throw new FileNotFoundException("未找到 ffmpeg.exe，请将 FFmpeg 文件夹放在程序目录下。");

            string extension = format.ToUpperInvariant();
            string tempOutput = MediaTemp.CreatePath(Path.GetExtension(outputPath));
            try
            {
                string args = BuildArguments(inputPath, tempOutput, extension);
                double duration = progress != null
                    ? FfmpegRunner.GetDurationSeconds(ffmpeg, inputPath)
                    : 0;
                if (!FfmpegRunner.Run(ffmpeg, args, out string error, progress, duration))
                    throw new InvalidOperationException("ffmpeg 转换失败：\n" + error);

                if (!File.Exists(tempOutput))
                    throw new IOException("ffmpeg 没有生成输出文件。");

                File.Copy(tempOutput, outputPath, true);
                return outputPath;
            }
            finally
            {
                MediaTemp.TryDelete(tempOutput);
            }
        }

        public static string PrepareAudioPreview(string inputPath, out string temporaryPath)
        {
            // OGG/Opus playback is fully managed through Concentus; ffmpeg is
            // only used for explicit export/transcoding.
            return OpusPreviewDecoder.PrepareWav(inputPath, out temporaryPath);
        }

        private static string BuildArguments(string input, string output, string format)
        {
            string head = "-hide_banner -loglevel error -y -i " + FfmpegRunner.Quote(input);
            string tail = " " + FfmpegRunner.Quote(output);
            return format switch
            {
                "MP4" => head + " -c:v libx264 -preset medium -crf 20 -c:a aac -b:a 192k -movflags +faststart" + tail,
                "MKV" => head + " -c:v libx264 -preset medium -crf 20 -c:a aac -b:a 192k" + tail,
                "AVI" => head + " -c:v mpeg4 -q:v 4 -c:a libmp3lame -b:a 192k" + tail,
                "GIF" => head + " -vf \"fps=12,scale=iw:-1:flags=lanczos\" -loop 0 -an" + tail,
                "MP3" => head + " -vn -c:a libmp3lame -b:a 192k" + tail,
                "WAV" => head + " -vn -c:a pcm_s16le" + tail,
                "FLAC" => head + " -vn -c:a flac" + tail,
                "OGG" => head + " -vn -c:a libopus -b:a 160k" + tail,
                _ => throw new NotSupportedException("不支持的导出格式：" + format)
            };
        }
    }
}
