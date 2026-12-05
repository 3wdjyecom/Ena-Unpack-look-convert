using System;
using System.IO;
using System.Text.Json;

namespace Yoshino_USC
{
    internal sealed class ToolPathSettings
    {
        public string KrkrdumpDirectory { get; set; } = string.Empty;
        public string FfmpegPath { get; set; } = string.Empty;
        public string PsbDecompilePath { get; set; } = string.Empty;
        public bool ScrollWindowTitle { get; set; } = true;
    }

    /// <summary>
    /// User-configurable overrides for external tools. Empty values keep the
    /// existing automatic discovery (app folder, parent folders, current dir).
    /// </summary>
    internal static class ToolPaths
    {
        public static ToolPathSettings Current { get; private set; } = new();

        public static string SettingsPath =>
            Path.Combine(AppContext.BaseDirectory, "toolpaths.json");

        public static void Load()
        {
            try
            {
                if (!File.Exists(SettingsPath))
                {
                    Current = new ToolPathSettings();
                    return;
                }

                ToolPathSettings? settings = JsonSerializer.Deserialize<ToolPathSettings>(
                    File.ReadAllText(SettingsPath));
                Current = settings ?? new ToolPathSettings();
            }
            catch
            {
                Current = new ToolPathSettings();
            }
        }

        public static bool Save(ToolPathSettings settings, out string error)
        {
            try
            {
                var normalized = new ToolPathSettings
                {
                    KrkrdumpDirectory = NormalizeFolder(settings.KrkrdumpDirectory),
                    FfmpegPath = NormalizeFile(settings.FfmpegPath, "ffmpeg.exe"),
                    PsbDecompilePath = NormalizeFile(settings.PsbDecompilePath, "PsbDecompile.exe"),
                    ScrollWindowTitle = settings.ScrollWindowTitle
                };

                var options = new JsonSerializerOptions { WriteIndented = true };
                File.WriteAllText(SettingsPath, JsonSerializer.Serialize(normalized, options));
                Current = normalized;
                error = string.Empty;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static string? ResolveFfmpeg()
        {
            return ResolveFile(Current.FfmpegPath, "ffmpeg.exe");
        }

        public static string? ResolvePsbDecompile()
        {
            return ResolveFile(Current.PsbDecompilePath, "PsbDecompile.exe");
        }

        public static string? ResolveKrkrdumpDirectory()
        {
            string path = NormalizeFolder(Current.KrkrdumpDirectory);
            return string.IsNullOrWhiteSpace(path) ? null : path;
        }

        private static string NormalizeFolder(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            string path = Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));
            if (File.Exists(path))
                return Path.GetDirectoryName(Path.GetFullPath(path)) ?? string.Empty;
            return Path.GetFullPath(path);
        }

        private static string NormalizeFile(string? value, string defaultFileName)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            string path = Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));
            if (Directory.Exists(path))
                path = Path.Combine(path, defaultFileName);
            return Path.GetFullPath(path);
        }

        private static string? ResolveFile(string value, string defaultFileName)
        {
            string path = NormalizeFile(value, defaultFileName);
            return !string.IsNullOrWhiteSpace(path) && File.Exists(path) ? path : null;
        }
    }
}
