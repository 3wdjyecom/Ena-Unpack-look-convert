using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Yoshino_USC
{
    internal static class FfmpegLocator
    {
        public static string? Find()
        {
            try
            {
                string? configured = ToolPaths.ResolveFfmpeg();
                if (configured != null)
                    return configured;

                foreach (string directory in CandidateDirectories())
                {
                    string path = Path.Combine(directory, "ffmpeg.exe");
                    if (File.Exists(path))
                        return path;
                }
            }
            catch
            {
                // Fall through to null.
            }

            return null;
        }

        private static IEnumerable<string> CandidateDirectories()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string baseDirectory = AppContext.BaseDirectory;

            for (int i = 0; i < 5; i++)
            {
                string root = i == 0
                    ? baseDirectory
                    : Path.GetFullPath(Path.Combine(baseDirectory, string.Join(Path.DirectorySeparatorChar, new string[i].Select(_ => ".."))));
                foreach (string name in new[] { "FFmpeg", "ffmpeg" })
                {
                    string path = Path.Combine(root, name);
                    if (seen.Add(path))
                        yield return path;
                }
            }

            foreach (string name in new[] { "FFmpeg", "ffmpeg" })
            {
                string path = Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, name));
                if (seen.Add(path))
                    yield return path;
            }
        }
    }
}
