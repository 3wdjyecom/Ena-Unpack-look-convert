using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Yoshino_USC
{
    internal sealed class MtnMotionInfo
    {
        public string Name { get; init; } = string.Empty;
        public int LastTime { get; init; }
        public bool HasBackground { get; init; }
        public string DisplayName => $"{Name}  ({LastTime})";
    }

    internal static class MtnMotionService
    {
        public static string? GetCharacterName(string mtnPath)
        {
            try
            {
                var psb = new PsbFile(File.ReadAllBytes(mtnPath));
                PsbValue root = psb.ParseRoot();
                if (root.TryGet("object", out PsbValue objects) && objects.Items != null)
                    return objects.Items.Keys.FirstOrDefault();
            }
            catch
            {
                // Fall through.
            }
            return null;
        }

        public static IReadOnlyList<MtnMotionInfo> GetMotions(string mtnPath)
        {
            try
            {
                var psb = new PsbFile(File.ReadAllBytes(mtnPath));
                PsbValue root = psb.ParseRoot();
                if (!root.TryGet("object", out PsbValue objects) || objects.Items == null)
                    return Array.Empty<MtnMotionInfo>();

                PsbValue? character = objects.Items.Values.FirstOrDefault();
                if (character == null || character.Items == null ||
                    !character.TryGet("motion", out PsbValue motions) ||
                    motions.Items == null)
                    return Array.Empty<MtnMotionInfo>();

                var result = new List<MtnMotionInfo>();
                foreach (KeyValuePair<string, PsbValue> pair in motions.Items)
                {
                    if (pair.Value.Items == null)
                        continue;
                    int lastTime = pair.Value.TryGet("lastTime", out PsbValue time)
                        ? (int)time.AsInteger()
                        : 0;
                    result.Add(new MtnMotionInfo
                    {
                        Name = pair.Key,
                        LastTime = lastTime,
                        HasBackground = HasBackgroundLayer(pair.Value)
                    });
                }
                return result;
            }
            catch
            {
                return Array.Empty<MtnMotionInfo>();
            }
        }

        private static bool HasBackgroundLayer(PsbValue motion)
        {
            if (!motion.TryGet("layer", out PsbValue layers))
                return false;
            return HasBackground(layers);
        }

        private static bool HasBackground(PsbValue node)
        {
            if (node.Kind == PsbKind.Objects && node.Items != null)
            {
                if (node.TryGet("label", out PsbValue label))
                {
                    string name = label.AsString();
                    if (name.Equals("bg", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("背景", StringComparison.Ordinal) ||
                        name.Contains("background", StringComparison.OrdinalIgnoreCase))
                        return true;
                }

                foreach (PsbValue child in node.Items.Values)
                {
                    if (HasBackground(child))
                        return true;
                }
            }
            else if (node.Collection != null)
            {
                foreach (PsbValue child in node.Collection)
                {
                    if (HasBackground(child))
                        return true;
                }
            }
            return false;
        }

        public static string? FindRenderer()
        {
            try
            {
                string? psbDirectory = Path.GetDirectoryName(PsbScriptService.FindTool() ?? string.Empty);
                if (!string.IsNullOrEmpty(psbDirectory))
                {
                    string path = Path.Combine(psbDirectory, "MtnRender.exe");
                    if (File.Exists(path))
                        return path;
                }

                string baseDirectory = AppContext.BaseDirectory;
                for (int i = 0; i < 5; i++)
                {
                    string root = i == 0
                        ? baseDirectory
                        : Path.GetFullPath(Path.Combine(
                            baseDirectory,
                            string.Join(Path.DirectorySeparatorChar, new string[i].Select(_ => ".."))));
                    foreach (string name in new[] { "textout", "TextOut" })
                    {
                        string path = Path.Combine(root, name, "MtnRender.exe");
                        if (File.Exists(path))
                            return path;
                    }
                }

                foreach (string name in new[] { "textout", "TextOut" })
                {
                    string path = Path.Combine(Environment.CurrentDirectory, name, "MtnRender.exe");
                    if (File.Exists(path))
                        return path;
                }
            }
            catch
            {
                // Fall through.
            }

            return null;
        }

        public static IReadOnlyList<string> Render(
            string rendererPath,
            string mtnPath,
            string outputDirectory,
            string motion,
            int step,
            int frameCount)
        {
            Directory.CreateDirectory(outputDirectory);
            var startInfo = new ProcessStartInfo
            {
                FileName = rendererPath,
                Arguments = $"--render {Quote(mtnPath)} {Quote(outputDirectory)} {Quote(motion)} {step} {frameCount} 960 540",
                WorkingDirectory = Path.GetDirectoryName(rendererPath) ?? Environment.CurrentDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("无法启动 MtnRender.exe。");
            string output = process.StandardOutput.ReadToEnd();
            string error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0)
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(error) ? output : error);

            string[] frames = Directory.GetFiles(outputDirectory, "frame_*.png")
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (frames.Length == 0)
                throw new InvalidDataException("MTN 动画渲染没有生成帧。");
            return frames;
        }

        private static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }
    }
}
