using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;

namespace Yoshino_USC
{
    internal static class FfmpegRunner
    {
        public static bool Run(
            string ffmpegPath,
            string arguments,
            out string error,
            IProgress<double>? progress = null,
            double durationSeconds = 0)
        {
            try
            {
                bool reportProgress = progress != null;
                var startInfo = new ProcessStartInfo
                {
                    FileName = ffmpegPath,
                    Arguments = reportProgress
                        ? "-progress pipe:1 -nostats " + arguments
                        : arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = reportProgress
                };

                using Process process = Process.Start(startInfo)
                    ?? throw new InvalidOperationException("无法启动 ffmpeg。");

                if (reportProgress)
                {
                    double reportedPercent = 0;
                    void ReportPercent(double value)
                    {
                        if (value > reportedPercent)
                        {
                            reportedPercent = value;
                            progress!.Report(value);
                        }
                    }

                    progress!.Report(durationSeconds > 0 ? 0 : -1);
                    Task<string> stderrTask = process.StandardError.ReadToEndAsync();

                    string? line;
                    while ((line = process.StandardOutput.ReadLine()) != null)
                    {
                        if (line.StartsWith("out_time_us=", StringComparison.Ordinal) ||
                            line.StartsWith("out_time_ms=", StringComparison.Ordinal))
                        {
                            string value = line[(line.IndexOf('=') + 1)..];
                            if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long microseconds) &&
                                durationSeconds > 0)
                            {
                                double percent = microseconds / 1_000_000.0 / durationSeconds * 100.0;
                                ReportPercent(Math.Clamp(percent, 0, 100));
                            }
                        }
                        else if (line == "progress=end")
                        {
                            ReportPercent(100);
                        }
                    }

                    process.WaitForExit();
                    string stderr = stderrTask.GetAwaiter().GetResult();
                    if (process.ExitCode == 0)
                    {
                        error = string.Empty;
                        return true;
                    }

                    error = TrimError(stderr);
                    return false;
                }

                string standardError = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode == 0)
                {
                    error = string.Empty;
                    return true;
                }

                error = TrimError(standardError);
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static double GetDurationSeconds(string ffmpegPath, string inputPath)
        {
            try
            {
                string? directory = Path.GetDirectoryName(ffmpegPath);
                if (string.IsNullOrEmpty(directory))
                    return 0;

                string ffprobe = Path.Combine(directory, "ffprobe.exe");
                if (!File.Exists(ffprobe))
                    return 0;

                var startInfo = new ProcessStartInfo
                {
                    FileName = ffprobe,
                    Arguments = "-v error -show_entries format=duration -of default=noprint_wrappers=1:nokey=1 " +
                                Quote(inputPath),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using Process process = Process.Start(startInfo)
                    ?? throw new InvalidOperationException("无法启动 ffprobe。");
                string output = process.StandardOutput.ReadToEnd().Trim();
                process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0)
                    return 0;
                return double.TryParse(output, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
                    ? seconds
                    : 0;
            }
            catch
            {
                return 0;
            }
        }

        public static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private static string TrimError(string error)
        {
            if (string.IsNullOrWhiteSpace(error))
                return "ffmpeg 执行失败。";
            error = error.Trim();
            return error.Length > 800 ? error[^800..] : error;
        }
    }
}
