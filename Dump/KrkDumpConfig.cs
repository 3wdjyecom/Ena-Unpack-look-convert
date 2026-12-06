using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Yoshino_USC
{
    internal sealed class KrkDumpConfig
    {
        public string DirectoryPath { get; init; } = string.Empty;
        public string LoaderPath { get; init; } = string.Empty;
        public string DllPath { get; init; } = string.Empty;
        public string ConfigPath { get; init; } = string.Empty;
        public string OutputDirectory { get; init; } = string.Empty;

        public static KrkDumpConfig? Find()
        {
            try
            {
                string? configured = ToolPaths.ResolveKrkrdumpDirectory();
                if (configured != null && TryLoadDirectory(configured, out KrkDumpConfig? configuredConfig))
                    return configuredConfig;

                foreach (string directory in CandidateDirectories())
                {
                    if (TryLoadDirectory(directory, out KrkDumpConfig? config))
                        return config;
                }
            }
            catch
            {
                // A missing or malformed folder should simply be reported as not found.
            }

            return null;
        }

        private static bool TryLoadDirectory(string directory, out KrkDumpConfig? config)
        {
            config = null;
            if (!Directory.Exists(directory))
                return false;

            string loader = Path.Combine(directory, "KrkrDumpLoader.exe");
            string dll = Path.Combine(directory, "KrkrDump.dll");
            if (!File.Exists(loader) || !File.Exists(dll))
                return false;

            string? json = FindJson(directory);
            // krkrdump 目录缺少配置时自动补一份，输出目录指向应用目录
            json ??= EnsureDefaultConfig(directory);
            if (json == null)
                return false;

            string outputDirectory = string.Empty;
            try
            {
                outputDirectory = ReadOutputDirectory(json, directory);
            }
            catch
            {
                // Keep the folder usable even when the JSON is malformed.
            }

            config = new KrkDumpConfig
            {
                DirectoryPath = directory,
                LoaderPath = loader,
                DllPath = dll,
                ConfigPath = json,
                OutputDirectory = outputDirectory
            };
            return true;
        }

        public static string ReadOutputDirectory(string jsonPath, string baseDirectory)
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(jsonPath));
            if (!document.RootElement.TryGetProperty("outputDirectory", out JsonElement value) ||
                value.ValueKind != JsonValueKind.String)
                return string.Empty;

            string? path = value.GetString();
            if (string.IsNullOrWhiteSpace(path))
                return string.Empty;

            path = Environment.ExpandEnvironmentVariables(path.Trim());
            if (!Path.IsPathRooted(path))
                path = Path.Combine(baseDirectory, path);
            return Path.GetFullPath(path);
        }

        private static string? FindJson(string directory)
        {
            string preferred = Path.Combine(directory, "KrkrDump.json");
            if (File.Exists(preferred))
                return preferred;

            preferred = Path.Combine(directory, "KrKrDump.json");
            if (File.Exists(preferred))
                return preferred;

            foreach (string file in Directory.EnumerateFiles(directory, "*.json"))
            {
                string name = Path.GetFileName(file);
                if (name.Contains("dump", StringComparison.OrdinalIgnoreCase))
                    return file;
            }

            return null;
        }

        /// <summary>
        /// 在 krkrdump 目录里生成一份默认的 KrkrDump.json。
        /// 输出目录默认是应用目录下的 dump 文件夹（会自动创建），之后可以在设置页改。
        /// </summary>
        private static string? EnsureDefaultConfig(string directory)
        {
            string path = Path.Combine(directory, "KrkrDump.json");
            try
            {
                Directory.CreateDirectory(directory);

                string outputDirectory = Path.Combine(AppContext.BaseDirectory, "dump");
                try
                {
                    Directory.CreateDirectory(outputDirectory);
                }
                catch
                {
                    // 目录建不出来也不影响写配置，用户后续可以在设置页改到别处
                }

                var root = new JsonObject
                {
                    ["loglevel"] = 1,
                    ["enableExtract"] = true,
                    ["outputDirectory"] = outputDirectory,
                    ["rules"] = new JsonArray(
                        "file://\\./.+?\\.xp3>(.+?\\..+$)",
                        "archive://./(.+)",
                        "arc://./(.+)",
                        "bres://./(.+)"),
                    ["includeExtensions"] = new JsonArray(),
                    ["excludeExtensions"] = new JsonArray(".ogg"),
                    ["decryptSimpleCrypt"] = true
                };

                var options = new JsonSerializerOptions { WriteIndented = true };
                File.WriteAllText(path, root.ToJsonString(options), new UTF8Encoding(false));
                return File.Exists(path) ? path : null;
            }
            catch
            {
                return null;
            }
        }

        private static IEnumerable<string> CandidateDirectories()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string baseDirectory = AppContext.BaseDirectory;
            for (int i = 0; i < 5; i++)
            {
                string path = Path.GetFullPath(Path.Combine(baseDirectory, MakeRelative(i), "krkrdump"));
                if (seen.Add(path))
                    yield return path;
            }

            string current = Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "krkrdump"));
            if (seen.Add(current))
                yield return current;
        }

        private static string MakeRelative(int levels)
        {
            if (levels == 0)
                return ".";
            return string.Join(Path.DirectorySeparatorChar, new string[levels].Select(_ => ".."));
        }
    }
}
