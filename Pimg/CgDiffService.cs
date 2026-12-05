using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Yoshino_USC
{
    internal sealed class CgDiffVariant
    {
        public string Name { get; init; } = string.Empty;
        public string LayerName { get; init; } = string.Empty;
    }

    /// <summary>
    /// Composes CG differential variants from a PIMG. Each diff layer is drawn
    /// over the full-canvas base layer (usually BC), matching the game's CG
    /// gallery rather than displaying a single cropped layer.
    /// </summary>
    internal static class CgDiffService
    {
        private const int PreviewWidth = 960;
        private const int PreviewHeight = 540;

        public static IReadOnlyList<CgDiffVariant> GetVariants(
            PimgFile pimg, string pimgPath, string? dumpRoot)
        {
            string group = GetGroupName(pimgPath);
            string? csv = FindCgList(pimgPath, dumpRoot);
            var variants = new List<CgDiffVariant>();

            if (csv != null && !string.IsNullOrWhiteSpace(group))
            {
                try
                {
                    foreach (string rawLine in File.ReadLines(csv))
                    {
                        string line = rawLine.Trim();
                        if (!line.StartsWith("thum_", StringComparison.OrdinalIgnoreCase))
                            continue;

                        string[] cells = line.Split(',');
                        if (cells.Length < 2)
                            continue;
                        string thumb = cells[0].Trim();
                        if (!thumb.Equals("thum_" + group, StringComparison.OrdinalIgnoreCase))
                            continue;

                        for (int i = 1; i < cells.Length; i++)
                        {
                            string token = cells[i].Trim();
                            if (token.Length <= group.Length ||
                                !token.StartsWith(group, StringComparison.OrdinalIgnoreCase))
                                continue;

                            string suffix = token.Substring(group.Length);
                            PimgTlgEntry? entry = pimg.Entries.FirstOrDefault(item =>
                                string.Equals(item.LayerName, suffix, StringComparison.OrdinalIgnoreCase));
                            if (entry != null)
                            {
                                variants.Add(new CgDiffVariant
                                {
                                    Name = token,
                                    LayerName = entry.LayerName
                                });
                            }
                        }
                        break;
                    }
                }
                catch
                {
                    // Fall back to layer names.
                }
            }

            if (variants.Count == 0)
            {
                PimgTlgEntry? baseEntry = FindBase(pimg);
                foreach (PimgTlgEntry entry in pimg.Entries)
                {
                    if (entry == baseEntry)
                        continue;
                    if (string.IsNullOrWhiteSpace(entry.LayerName) || entry.LayerName.Length < 2)
                        continue;
                    variants.Add(new CgDiffVariant
                    {
                        Name = group + entry.LayerName,
                        LayerName = entry.LayerName
                    });
                }
            }

            return variants
                .GroupBy(item => item.LayerName, StringComparer.OrdinalIgnoreCase)
                .Select(grouping => grouping.First())
                .ToList();
        }

        public static IReadOnlyList<SequenceFrame> Compose(
            PimgFile pimg, IReadOnlyList<CgDiffVariant> variants)
        {
            PimgTlgEntry? baseEntry = FindBase(pimg);
            if (baseEntry == null)
                throw new InvalidDataException("PIMG 中没有找到完整画布底图。");

            var baseBitmap = TlgDecoder.Decode(baseEntry.Data).CreateBitmapSource();
            double scale = Math.Min(
                PreviewWidth / (double)Math.Max(1, pimg.Width),
                PreviewHeight / (double)Math.Max(1, pimg.Height));
            int width = Math.Max(1, (int)Math.Round(pimg.Width * scale));
            int height = Math.Max(1, (int)Math.Round(pimg.Height * scale));

            var frames = new List<SequenceFrame>(variants.Count);
            foreach (CgDiffVariant variant in variants)
            {
                PimgTlgEntry? overlay = pimg.Entries.FirstOrDefault(item =>
                    string.Equals(item.LayerName, variant.LayerName, StringComparison.OrdinalIgnoreCase));
                BitmapSource? overlayBitmap = null;
                if (overlay != null &&
                    !string.Equals(overlay.LayerName, baseEntry.LayerName, StringComparison.OrdinalIgnoreCase))
                    overlayBitmap = TlgDecoder.Decode(overlay.Data).CreateBitmapSource();

                var visual = new DrawingVisual();
                using (DrawingContext context = visual.RenderOpen())
                {
                    context.DrawImage(baseBitmap, new Rect(0, 0, width, height));
                    if (overlayBitmap != null)
                    {
                        context.PushOpacity(Math.Clamp(overlay!.Opacity / 255.0, 0, 1));
                        context.DrawImage(
                            overlayBitmap,
                            new Rect(
                                overlay.Left * scale,
                                overlay.Top * scale,
                                overlay.Width * scale,
                                overlay.Height * scale));
                        context.Pop();
                    }
                }

                var result = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                result.Render(visual);
                result.Freeze();
                frames.Add(new SequenceFrame { Label = variant.Name, Image = result });
            }

            return frames;
        }

        private static PimgTlgEntry? FindBase(PimgFile pimg)
        {
            return pimg.Entries
                .Where(entry => entry.Left <= 2 && entry.Top <= 2 &&
                                entry.Width >= pimg.Width * 0.9 &&
                                entry.Height >= pimg.Height * 0.9)
                .OrderByDescending(entry => (long)entry.Width * entry.Height)
                .FirstOrDefault()
                ?? pimg.Entries.OrderByDescending(entry => (long)entry.Width * entry.Height).FirstOrDefault();
        }

        private static string GetGroupName(string pimgPath)
        {
            string stem = Path.GetFileNameWithoutExtension(pimgPath);
            Match match = Regex.Match(stem, @"^[A-Za-z]+\d+", RegexOptions.IgnoreCase);
            return match.Success ? match.Value.ToUpperInvariant() : stem.ToUpperInvariant();
        }

        private static string? FindCgList(string pimgPath, string? dumpRoot)
        {
            var directories = new List<string>();
            string? pimgDirectory = Path.GetDirectoryName(pimgPath);
            if (!string.IsNullOrEmpty(pimgDirectory))
                directories.Add(pimgDirectory);
            if (!string.IsNullOrEmpty(dumpRoot))
                directories.Add(dumpRoot);

            string? current = AppContext.BaseDirectory;
            for (int i = 0; i < 5 && !string.IsNullOrEmpty(current); i++)
            {
                directories.Add(current);
                current = Path.GetDirectoryName(current);
            }

            foreach (string directory in directories.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string path = Path.Combine(directory, "cglist.csv");
                if (File.Exists(path))
                    return path;
            }
            return null;
        }
    }
}
