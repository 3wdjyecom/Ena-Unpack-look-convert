using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Yoshino_USC
{
    internal sealed class MtnImage
    {
        public string Name { get; init; } = string.Empty;
        public string RelativePath { get; init; } = string.Empty;
        public int Width { get; init; }
        public int Height { get; init; }
        public string DisplayName => RelativePath;
        public string Details => $"{Width}×{Height}";
        public BitmapSource Image { get; init; } = null!;
    }

    /// <summary>
    /// Decodes the source textures stored in KiriKiri/Emote .mtn (Motion PSB) files.
    /// MTN textures are usually 8-bit palette index data compressed with FreeMote RL.
    /// </summary>
    internal static class MtnDecoder
    {
        public static IReadOnlyList<MtnImage> Decode(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            var psb = new PsbFile(bytes);
            PsbValue root = psb.ParseRoot();
            if (!root.TryGet("source", out PsbValue source) || source.Items == null)
                throw new InvalidDataException("MTN 中没有找到 source 图片资源。");

            var images = new List<MtnImage>();
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            WalkSource(psb, source, string.Empty, images, usedNames);

            if (images.Count == 0)
                throw new InvalidDataException("MTN 中没有找到可解码的 SD 图片。");

            return images;
        }

        public static IReadOnlyList<string> Extract(string inputPath, string outputDirectory)
        {
            return ExportImages(Decode(inputPath), outputDirectory);
        }

        public static IReadOnlyList<string> ExportImages(
            IReadOnlyList<MtnImage> images, string outputDirectory)
        {
            Directory.CreateDirectory(outputDirectory);
            var written = new List<string>(images.Count);

            foreach (MtnImage image in images)
            {
                string relative = image.RelativePath.Replace('/', Path.DirectorySeparatorChar);
                string outputPath = Path.Combine(outputDirectory, relative + ".png");
                string? directory = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                using FileStream stream = File.Create(outputPath);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image.Image));
                encoder.Save(stream);
                written.Add(outputPath);
            }

            return written;
        }

        public static string GetDefaultOutputDirectory(string inputPath)
        {
            string directory = Path.GetDirectoryName(inputPath) ?? Environment.CurrentDirectory;
            string name = Path.GetFileNameWithoutExtension(inputPath);
            if (string.IsNullOrWhiteSpace(name))
                name = "mtn";
            return Path.Combine(directory, name + "_sd");
        }

        private static void WalkSource(
            PsbFile psb,
            PsbValue node,
            string path,
            List<MtnImage> images,
            HashSet<string> usedNames)
        {
            if (node.Items == null)
                return;

            if (node.TryGet("pixel", out PsbValue pixel) &&
                node.TryGet("width", out PsbValue widthValue) &&
                node.TryGet("height", out PsbValue heightValue))
            {
                MtnImage? image = DecodeDescriptor(psb, node, pixel, widthValue, heightValue, path, usedNames);
                if (image != null)
                    images.Add(image);
                return;
            }

            foreach (KeyValuePair<string, PsbValue> child in node.Items)
            {
                string childPath = string.IsNullOrEmpty(path) ? child.Key : path + "/" + child.Key;
                WalkSource(psb, child.Value, childPath, images, usedNames);
            }
        }

        private static MtnImage? DecodeDescriptor(
            PsbFile psb,
            PsbValue descriptor,
            PsbValue pixel,
            PsbValue widthValue,
            PsbValue heightValue,
            string path,
            HashSet<string> usedNames)
        {
            if (pixel.Kind != PsbKind.Resource || pixel.Value is not int pixelIndex)
                return null;

            int width = (int)widthValue.AsInteger();
            int height = (int)heightValue.AsInteger();
            if (width <= 0 || height <= 0 || width > 16384 || height > 16384)
                return null;

            byte[] raw = psb.GetResource(pixelIndex);
            bool compressed = descriptor.TryGet("compress", out PsbValue compressValue) &&
                              string.Equals(compressValue.AsString(), "RL", StringComparison.OrdinalIgnoreCase);

            int paletteIndex = -1;
            if (descriptor.TryGet("pal", out PsbValue palValue) && palValue.Kind == PsbKind.Resource &&
                palValue.Value is int p)
                paletteIndex = p;

            byte[]? palette = paletteIndex >= 0 ? psb.GetResource(paletteIndex) : null;
            int align = palette != null ? 1 : 4;
            int expected = width * height * align;
            if (compressed)
                raw = DecompressRle(raw, align, expected);
            if (raw.Length < expected)
                return null;

            byte[] bgra = palette != null
                ? BuildPaletteImage(raw, palette, width * height)
                : BuildBgraImage(raw, width * height);

            BitmapSource bitmap = BitmapSource.Create(
                width, height, 96, 96, PixelFormats.Bgra32, null, bgra, width * 4);
            bitmap.Freeze();

            string relative = SanitizePath(path);
            if (string.IsNullOrEmpty(relative))
                relative = "image";
            string unique = relative;
            int suffix = 2;
            while (!usedNames.Add(unique))
                unique = relative + "_" + suffix++;

            return new MtnImage
            {
                Name = Path.GetFileName(unique),
                RelativePath = unique,
                Width = width,
                Height = height,
                Image = bitmap
            };
        }

        private static byte[] DecompressRle(byte[] data, int align, int expected)
        {
            using var output = new MemoryStream(expected);
            int position = 0;
            while (position < data.Length && output.Length < expected)
            {
                int command = data[position++];
                if ((command & 0x80) != 0)
                {
                    int count = (command & 0x7F) + 3;
                    if (position + align > data.Length)
                        break;
                    for (int i = 0; i < count && output.Length < expected; i++)
                        output.Write(data, position, align);
                    position += align;
                }
                else
                {
                    int count = command + 1;
                    int length = count * align;
                    if (position + length > data.Length)
                        length = data.Length - position;
                    output.Write(data, position, length);
                    position += length;
                }
            }

            return output.ToArray();
        }

        private static byte[] BuildPaletteImage(byte[] indices, byte[] palette, int pixelCount)
        {
            var bgra = new byte[pixelCount * 4];
            int paletteEntries = Math.Max(1, palette.Length / 4);
            for (int i = 0; i < pixelCount; i++)
            {
                int index = indices[i];
                int source = Math.Min(index, paletteEntries - 1) * 4;
                int target = i * 4;
                bgra[target] = palette[source + 2];     // B
                bgra[target + 1] = palette[source + 1]; // G
                bgra[target + 2] = palette[source];     // R
                bgra[target + 3] = palette[source + 3]; // A
            }
            return bgra;
        }

        private static byte[] BuildBgraImage(byte[] source, int pixelCount)
        {
            // SD603-style MTN files store uncompressed 32-bit pixels directly
            // as BGRA, which is already the WPF Bgra32 layout.
            int length = Math.Min(source.Length, pixelCount * 4);
            var bgra = new byte[pixelCount * 4];
            Buffer.BlockCopy(source, 0, bgra, 0, length);
            return bgra;
        }

        private static string SanitizePath(string path)
        {
            string[] parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var clean = new List<string>(parts.Length);
            foreach (string part in parts)
            {
                string repaired = RepairName(part);
                string name = string.Join("_", repaired.Split(Path.GetInvalidFileNameChars()));
                if (!string.IsNullOrWhiteSpace(name))
                    clean.Add(name.Trim());
            }
            return string.Join("/", clean);
        }

        private static string RepairName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.All(c => c < 0x80 || c > 0xFF))
                return name;

            byte[] bytes = name.Select(c => (byte)c).ToArray();
            string repaired = Encoding.UTF8.GetString(bytes);
            return repaired.Contains('\uFFFD') ? name : repaired;
        }
    }
}
