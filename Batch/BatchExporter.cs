using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media.Imaging;

namespace Yoshino_USC
{
    internal sealed class BatchExportResult
    {
        public int Exported { get; init; }
        public int Skipped { get; init; }
        public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
    }

    internal sealed class BatchFormatOptions
    {
        public string ImageFormat { get; init; } = "PNG";
        public string VideoFormat { get; init; } = "MP4";
        public string AudioFormat { get; init; } = "MP3";
        public string ScriptFormat { get; init; } = "TXT";

        public bool KeepImageOriginal =>
            ImageFormat.Equals("ORIGINAL", StringComparison.OrdinalIgnoreCase);
        public bool KeepVideoOriginal =>
            VideoFormat.Equals("ORIGINAL", StringComparison.OrdinalIgnoreCase);
        public bool KeepAudioOriginal =>
            AudioFormat.Equals("ORIGINAL", StringComparison.OrdinalIgnoreCase);
        public bool KeepScriptOriginal =>
            ScriptFormat.Equals("ORIGINAL", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Converts a checked set of dumped files. Image-like assets use the
    /// currently selected image format; video/audio use compatible formats,
    /// while scripts and MTN/PIMG always expand into their natural output.
    /// </summary>
    internal static class BatchExporter
    {
        private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".png", ".jpg", ".jpeg", ".bmp", ".webp"
        };

        private static readonly HashSet<string> ImageFormats = new(StringComparer.OrdinalIgnoreCase)
        {
            "PNG", "JPG", "BMP", "WEBP"
        };

        private static readonly HashSet<string> VideoFormats = new(StringComparer.OrdinalIgnoreCase)
        {
            "MP4", "MKV", "AVI", "GIF"
        };

        private static readonly HashSet<string> AudioFormats = new(StringComparer.OrdinalIgnoreCase)
        {
            "MP3", "WAV", "FLAC", "OGG"
        };

        private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".wmv", ".mp4", ".mkv", ".avi", ".webm", ".amv"
        };

        private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".ogg", ".opus", ".wav", ".mp3", ".flac", ".m4a"
        };

        public static bool IsVideoFile(string path)
        {
            return VideoExtensions.Contains(Path.GetExtension(path));
        }

        public static BatchExportResult Export(
            IReadOnlyList<DumpFileItem> files,
            string outputDirectory,
            BatchFormatOptions formats,
            IProgress<double>? progress = null,
            int scriptLanguageOrdinal = 0,
            IReadOnlyDictionary<string, string>? soundTitles = null,
            IProgress<double>? fileProgress = null)
        {
            Directory.CreateDirectory(outputDirectory);
            formats = Normalize(formats);

            int exported = 0;
            int skipped = 0;
            int completed = 0;
            var errors = new List<string>();

            foreach (DumpFileItem file in files)
            {
                try
                {
                    int count = ExportOne(
                        file.FullPath, outputDirectory, formats,
                        scriptLanguageOrdinal, soundTitles, fileProgress);
                    if (count == 0)
                        skipped++;
                    else
                        exported += count;
                }
                catch (Exception ex)
                {
                    errors.Add($"{file.FileName}: {ex.Message}");
                }
                finally
                {
                    completed++;
                    if (files.Count > 0)
                        progress?.Report(completed * 100.0 / files.Count);
                }
            }

            return new BatchExportResult
            {
                Exported = exported,
                Skipped = skipped,
                Errors = errors
            };
        }

        private static int ExportOne(
            string path,
            string outputDirectory,
            BatchFormatOptions formats,
            int scriptLanguageOrdinal,
            IReadOnlyDictionary<string, string>? soundTitles,
            IProgress<double>? fileProgress)
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            string stem = Path.GetFileNameWithoutExtension(path);

            if (extension == ".tlg")
            {
                if (formats.KeepImageOriginal)
                    return CopyOriginal(path, outputDirectory, stem);
                TlgImage image = TlgDecoder.Decode(path);
                SaveBitmap(image.CreateBitmapSource(), outputDirectory, stem, formats.ImageFormat);
                return 1;
            }

            if (ImageExtensions.Contains(extension))
            {
                if (formats.KeepImageOriginal)
                    return CopyOriginal(path, outputDirectory, stem);
                BitmapSource bitmap = LoadBitmap(path);
                SaveBitmap(bitmap, outputDirectory, stem, formats.ImageFormat);
                return 1;
            }

            if (extension == ".pimg")
            {
                if (formats.KeepImageOriginal)
                    return CopyOriginal(path, outputDirectory, stem);

                PimgFile pimg = PimgFile.Load(path);
                string directory = Path.Combine(outputDirectory, stem + "_pimg");
                Directory.CreateDirectory(directory);
                int count = 0;
                foreach (PimgTlgEntry entry in pimg.Entries)
                {
                    TlgImage image = TlgDecoder.Decode(entry.Data);
                    string layerName = Path.GetFileNameWithoutExtension(entry.SuggestedFileName(stem));
                    SaveBitmap(image.CreateBitmapSource(), directory, layerName, formats.ImageFormat);
                    count++;
                    fileProgress?.Report(count * 100.0 / Math.Max(1, pimg.Entries.Count));
                }
                return count;
            }

            if (VideoExtensions.Contains(extension))
            {
                if (formats.KeepVideoOriginal)
                    return CopyOriginal(path, outputDirectory, stem);

                if (extension == ".amv")
                {
                    string mp4 = AmvConverter.ConvertToMp4(path, fileProgress);
                    if (formats.VideoFormat == "MP4")
                    {
                        string direct = UniquePath(outputDirectory, stem + ".mp4");
                        File.Copy(mp4, direct, false);
                    }
                    else
                    {
                        string target = UniquePath(
                            outputDirectory, stem + "." + formats.VideoFormat.ToLowerInvariant());
                        MediaExporter.Convert(mp4, target, formats.VideoFormat);
                    }
                    return 1;
                }

                string normalTarget = UniquePath(
                    outputDirectory, stem + "." + formats.VideoFormat.ToLowerInvariant());
                MediaExporter.Convert(path, normalTarget, formats.VideoFormat);
                return 1;
            }

            if (AudioExtensions.Contains(extension))
            {
                string audioName = SoundListService.ResolveTitle(path, soundTitles) ?? stem;
                audioName = SafeFileName(audioName);
                if (formats.KeepAudioOriginal)
                {
                    string originalTarget = UniquePath(outputDirectory, audioName + extension);
                    File.Copy(path, originalTarget, false);
                    return 1;
                }

                string target = UniquePath(
                    outputDirectory, audioName + "." + formats.AudioFormat.ToLowerInvariant());
                MediaExporter.Convert(path, target, formats.AudioFormat);
                return 1;
            }

            if (path.EndsWith(".ks.scn", StringComparison.OrdinalIgnoreCase))
            {
                if (formats.KeepScriptOriginal)
                    return CopyOriginal(path, outputDirectory, stem);

                ScriptDocument script = PsbScriptService.Load(path);
                if (scriptLanguageOrdinal > 0)
                {
                    var languageOptions = script.Options
                        .Where(option => !option.IsAuto &&
                                         !option.Code.Equals("source", StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    if (scriptLanguageOrdinal <= languageOptions.Count)
                    {
                        ScriptLanguageOption selected = languageOptions[scriptLanguageOrdinal - 1];
                        for (int i = 0; i < script.Options.Count; i++)
                        {
                            if (ReferenceEquals(script.Options[i], selected))
                            {
                                script = script.WithLanguage(i);
                                break;
                            }
                        }
                    }
                }

                string target = UniquePath(outputDirectory, stem + ".txt");
                File.WriteAllText(target, script.PlainText, new UTF8Encoding(false));
                return 1;
            }

            if (TextPreviewService.IsTextPreviewFile(path))
            {
                // Companion script/config files (.tjs/.sli/.csv/...) are kept
                // byte-for-byte; the batch TXT option only rewrites .ks.scn.
                return CopyOriginal(path, outputDirectory, stem);
            }

            if (extension == ".mtn")
            {
                if (formats.KeepImageOriginal)
                    return CopyOriginal(path, outputDirectory, stem);
                IReadOnlyList<MtnImage> images = MtnDecoder.Decode(path);
                string directory = Path.Combine(outputDirectory, stem + "_sd");
                IReadOnlyList<string> written = MtnDecoder.ExportImages(images, directory);
                return written.Count;
            }

            return 0;
        }

        private static BatchFormatOptions Normalize(BatchFormatOptions formats)
        {
            string image = formats.ImageFormat.ToUpperInvariant();
            string video = formats.VideoFormat.ToUpperInvariant();
            string audio = formats.AudioFormat.ToUpperInvariant();
            string script = formats.ScriptFormat.ToUpperInvariant();

            return new BatchFormatOptions
            {
                ImageFormat = image == "ORIGINAL" || ImageFormats.Contains(image) ? image : "PNG",
                VideoFormat = video == "ORIGINAL" || VideoFormats.Contains(video) ? video : "MP4",
                AudioFormat = audio == "ORIGINAL" || AudioFormats.Contains(audio) ? audio : "MP3",
                ScriptFormat = script == "ORIGINAL" ? "ORIGINAL" : "TXT"
            };
        }

        private static int CopyOriginal(string path, string outputDirectory, string stem)
        {
            string extension = Path.GetExtension(path);
            string target = UniquePath(outputDirectory, stem + extension);
            File.Copy(path, target, false);
            return 1;
        }

        private static void SaveBitmap(
            BitmapSource bitmap, string directory, string stem, string format)
        {
            string extension = format.ToLowerInvariant();
            string target = UniquePath(directory, stem + "." + extension);
            if (format == "WEBP")
            {
                string? ffmpeg = FfmpegLocator.Find();
                if (ffmpeg == null)
                    throw new FileNotFoundException("未找到 ffmpeg.exe，无法导出 WebP。");
                ImageExporter.SaveWebp(bitmap, target, ffmpeg);
            }
            else
            {
                ImageExporter.Save(bitmap, target, format);
            }
        }

        private static BitmapSource LoadBitmap(string path)
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }

        private static string SafeFileName(string name)
        {
            foreach (char invalid in Path.GetInvalidFileNameChars())
                name = name.Replace(invalid, '_');
            name = name.Trim().TrimEnd('.');
            return string.IsNullOrWhiteSpace(name) ? "audio" : name;
        }

        private static string UniquePath(string directory, string fileName)
        {
            string path = Path.Combine(directory, fileName);
            if (!File.Exists(path))
                return path;

            string stem = Path.GetFileNameWithoutExtension(fileName);
            string extension = Path.GetExtension(fileName);
            for (int i = 2; i < 10000; i++)
            {
                path = Path.Combine(directory, $"{stem}_{i}{extension}");
                if (!File.Exists(path))
                    return path;
            }
            throw new IOException("无法生成唯一的输出文件名。");
        }
    }
}
