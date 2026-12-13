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

        /// <summary>
        /// Full-canvas layer this variant is composited onto.  A PIMG can hold
        /// several alternative "base" pictures (Aa/Ba/Ca/Da ...), and a diff
        /// layer that belongs to one of them must not be pasted onto another.
        /// </summary>
        public string BaseLayerName { get; init; } = string.Empty;
    }

    /// <summary>
    /// Composes CG differential variants from a PIMG.
    ///
    /// A PIMG can contain more than one full-canvas picture (this game stores
    /// Aa/Ba/Ca/Da in one file, with expression patches Ab..Ag, Bb..Bg, ...).
    /// The old implementation always used the first full-canvas layer as the
    /// base and pasted every patch onto it, which moved faces and limbs of the
    /// other groups onto the wrong body.  Now each patch is paired with the
    /// base it visually belongs to, both from layer naming (Aa→A) and from a
    /// pixel comparison against every candidate base.
    /// </summary>
    internal static class CgDiffService
    {
        private const int PreviewWidth = 960;
        private const int PreviewHeight = 540;

        public static IReadOnlyList<CgDiffVariant> GetVariants(
            PimgFile pimg, string pimgPath, string? dumpRoot)
        {
            List<PimgTlgEntry> bases = FindBases(pimg);
            if (bases.Count == 0)
                return Array.Empty<CgDiffVariant>();

            var decoded = new Dictionary<string, TlgImage>(StringComparer.OrdinalIgnoreCase);
            var baseForLayer = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (PimgTlgEntry entry in pimg.Entries)
            {
                if (!entry.Visible)
                    continue;

                bool isBase = bases.Contains(entry);
                baseForLayer[entry.LayerName] = isBase
                    ? entry.LayerName
                    : ChooseBase(pimg, entry, bases, decoded).LayerName;
            }

            Dictionary<string, string> names = ReadCgListNames(pimgPath, dumpRoot, pimg);
            var variants = new List<CgDiffVariant>();

            // Layer ids grow from the bottom layer to the top layer, so walking
            // them in order lists every base followed by its own patches.
            foreach (PimgTlgEntry entry in pimg.Entries.OrderBy(item => item.LayerId))
            {
                if (!entry.Visible)
                    continue;

                string baseName = baseForLayer.TryGetValue(entry.LayerName, out string? b)
                    ? b
                    : bases[0].LayerName;
                bool isBase = string.Equals(baseName, entry.LayerName, StringComparison.OrdinalIgnoreCase);

                string label = names.TryGetValue(entry.LayerName, out string? token)
                    ? token
                    : isBase ? entry.LayerName : baseName + "+" + entry.LayerName;

                variants.Add(new CgDiffVariant
                {
                    Name = label,
                    LayerName = entry.LayerName,
                    BaseLayerName = baseName
                });
            }

            return variants
                .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .Select(grouping => grouping.First())
                .ToList();
        }

        /// <summary>cglist.csv 里 token（ev203ab 等）→ 图层名（Ab 等）。</summary>
        private static Dictionary<string, string> ReadCgListNames(
            string pimgPath, string? dumpRoot, PimgFile pimg)
        {
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string group = GetGroupName(pimgPath);
            string? csv = FindCgList(pimgPath, dumpRoot);
            if (csv == null || string.IsNullOrWhiteSpace(group))
                return names;

            foreach (string rawLine in SafeReadLines(csv))
            {
                string line = rawLine.Trim();
                if (!line.StartsWith("thum_", StringComparison.OrdinalIgnoreCase))
                    continue;

                string[] cells = line.Split(',');
                if (cells.Length < 2)
                    continue;
                if (!cells[0].Trim().Equals("thum_" + group, StringComparison.OrdinalIgnoreCase))
                    continue;

                for (int i = 1; i < cells.Length; i++)
                {
                    string token = cells[i].Trim();
                    if (token.Length <= group.Length ||
                        !token.StartsWith(group, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string suffix = token.Substring(group.Length);
                    PimgTlgEntry? entry = pimg.Entries.FirstOrDefault(item =>
                        item.Visible &&
                        string.Equals(item.LayerName, suffix, StringComparison.OrdinalIgnoreCase));
                    if (entry != null && !names.ContainsKey(entry.LayerName))
                        names[entry.LayerName] = token;
                }
                break;
            }

            return names;
        }

        public static IReadOnlyList<SequenceFrame> Compose(
            PimgFile pimg, IReadOnlyList<CgDiffVariant> variants)
        {
            double scale = Math.Min(
                PreviewWidth / (double)Math.Max(1, pimg.Width),
                PreviewHeight / (double)Math.Max(1, pimg.Height));
            int width = Math.Max(1, (int)Math.Round(pimg.Width * scale));
            int height = Math.Max(1, (int)Math.Round(pimg.Height * scale));

            var images = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);
            var frames = new List<SequenceFrame>(variants.Count);
            foreach (CgDiffVariant variant in variants)
            {
                BitmapSource result = RenderComposite(pimg, variant, scale, width, height, images);
                frames.Add(new SequenceFrame { Label = variant.Name, Image = result });
            }

            return frames;
        }

        /// <summary>
        /// 按原始分辨率合成单个差分（底图 + 该差分图层），用于导出。
        /// </summary>
        public static BitmapSource ComposeFull(PimgFile pimg, CgDiffVariant variant)
        {
            int width = Math.Max(1, pimg.Width);
            int height = Math.Max(1, pimg.Height);
            return RenderComposite(
                pimg, variant, 1.0, width, height,
                new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase));
        }

        private static BitmapSource RenderComposite(
            PimgFile pimg,
            CgDiffVariant variant,
            double scale,
            int width,
            int height,
            Dictionary<string, BitmapSource> cache)
        {
            PimgTlgEntry? baseEntry = FindLayer(pimg, variant.BaseLayerName) ?? FindBases(pimg).FirstOrDefault();
            if (baseEntry == null)
                throw new InvalidDataException("PIMG 中没有找到完整画布底图。");

            PimgTlgEntry? overlay = string.Equals(
                variant.LayerName, baseEntry.LayerName, StringComparison.OrdinalIgnoreCase)
                ? null
                : FindLayer(pimg, variant.LayerName);

            BitmapSource baseBitmap = GetBitmap(cache, baseEntry);
            BitmapSource? overlayBitmap = overlay == null ? null : GetBitmap(cache, overlay);

            var visual = new DrawingVisual();
            using (DrawingContext context = visual.RenderOpen())
            {
                context.DrawImage(
                    baseBitmap,
                    new Rect(
                        baseEntry.Left * scale,
                        baseEntry.Top * scale,
                        baseBitmap.PixelWidth * scale,
                        baseBitmap.PixelHeight * scale));

                if (overlayBitmap != null && overlay!.Visible)
                {
                    context.PushOpacity(Math.Clamp(overlay.Opacity / 255.0, 0, 1));
                    context.DrawImage(
                        overlayBitmap,
                        new Rect(
                            overlay.Left * scale,
                            overlay.Top * scale,
                            overlayBitmap.PixelWidth * scale,
                            overlayBitmap.PixelHeight * scale));
                    context.Pop();
                }
            }

            var result = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            result.Render(visual);
            result.Freeze();
            return result;
        }

        private static BitmapSource GetBitmap(
            Dictionary<string, BitmapSource> cache, PimgTlgEntry entry)
        {
            if (cache.TryGetValue(entry.LayerName, out BitmapSource? cached))
                return cached;

            BitmapSource bitmap = TlgDecoder.Decode(entry.Data).CreateBitmapSource();
            cache[entry.LayerName] = bitmap;
            return bitmap;
        }

        private static PimgTlgEntry? FindLayer(PimgFile pimg, string name)
        {
            return pimg.Entries.FirstOrDefault(entry =>
                string.Equals(entry.LayerName, name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// The full-canvas pictures of this PIMG (Aa/Ba/Ca ...).  A picture only
        /// counts as a base when it is stored at canvas size **and** almost all
        /// of its pixels are opaque: some games keep face patches in a
        /// canvas-sized texture with a small opaque area, and treating those as
        /// a base produced an almost empty composite.
        /// </summary>
        private static List<PimgTlgEntry> FindBases(PimgFile pimg)
        {
            var candidates = pimg.Entries
                .Where(entry => entry.Visible &&
                                entry.Left <= 2 && entry.Top <= 2 &&
                                entry.Width >= pimg.Width * 0.9 &&
                                entry.Height >= pimg.Height * 0.9)
                .OrderBy(entry => entry.LayerId)
                .ToList();

            var bases = new List<PimgTlgEntry>();
            var coverage = new Dictionary<PimgTlgEntry, double>();
            foreach (PimgTlgEntry entry in candidates)
            {
                if (Coverage(entry, coverage) >= 0.995)
                    bases.Add(entry);
            }

            if (bases.Count == 0)
            {
                // No obviously opaque picture: fall back to the most opaque
                // canvas-sized layer, then to the largest layer.
                PimgTlgEntry? best = candidates
                    .OrderByDescending(entry => Coverage(entry, coverage))
                    .FirstOrDefault();

                best ??= pimg.Entries
                    .Where(entry => entry.Visible)
                    .OrderByDescending(entry => (long)entry.Width * entry.Height)
                    .FirstOrDefault();

                if (best != null)
                    bases.Add(best);
            }

            return bases;
        }

        /// <summary>Fraction of sampled pixels that are fully opaque.</summary>
        private static double Coverage(
            PimgTlgEntry entry, Dictionary<PimgTlgEntry, double> cache)
        {
            if (cache.TryGetValue(entry, out double cached))
                return cached;

            TlgImage image;
            try
            {
                image = TlgDecoder.Decode(entry.Data);
            }
            catch
            {
                return 0;
            }

            int stepX = Math.Max(1, image.Width / 200);
            int stepY = Math.Max(1, image.Height / 200);
            long total = 0;
            long opaque = 0;
            byte[] pixels = image.BgraPixels;
            for (int y = 0; y < image.Height; y += stepY)
            {
                int row = y * image.Width * 4;
                for (int x = 0; x < image.Width; x += stepX)
                {
                    total++;
                    if (pixels[row + x * 4 + 3] >= 250)
                        opaque++;
                }
            }

            double coverage = total == 0 ? 0 : opaque / (double)total;
            cache[entry] = coverage;
            return coverage;
        }

        /// <summary>
        /// Picks the full-canvas picture a diff layer belongs to.  Name groups
        /// (Aa/Ab → A) are a strong hint, but the decision is confirmed by
        /// comparing the patch pixels with every base at the patch position:
        /// a layer stored for another picture's body would otherwise land on
        /// the wrong face.  Ties and ambiguous names keep the name hint.
        /// </summary>
        private static PimgTlgEntry ChooseBase(
            PimgFile pimg,
            PimgTlgEntry patch,
            IReadOnlyList<PimgTlgEntry> bases,
            Dictionary<string, TlgImage> decoded)
        {
            if (bases.Count == 1)
                return bases[0];

            // Layer naming is authoritative when the PSB groups pictures and
            // patches with a shared letter prefix (Aa/Ab.., Da/Db..).  The
            // pixel test below is only a fallback: some games reuse an
            // identical patch bitmap for several pictures, and pure pixel
            // similarity would then pull it onto the wrong body.
            PimgTlgEntry? hinted = bases.FirstOrDefault(baseEntry =>
                SameGroup(baseEntry.LayerName, patch.LayerName));
            if (hinted != null)
                return hinted;

            if (patch.Left < 0 || patch.Top < 0 ||
                patch.Left + patch.Width > pimg.Width + 4 ||
                patch.Top + patch.Height > pimg.Height + 4)
                return bases[0];

            TlgImage patchImage = GetDecoded(decoded, patch);
            PimgTlgEntry best = bases[0];
            double bestScore = double.MaxValue;

            foreach (PimgTlgEntry baseEntry in bases)
            {
                TlgImage baseImage = GetDecoded(decoded, baseEntry);
                double score = Difference(patchImage, patch.Left, patch.Top, baseImage, baseEntry);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = baseEntry;
                }
            }

            return best;
        }

        private static TlgImage GetDecoded(Dictionary<string, TlgImage> cache, PimgTlgEntry entry)
        {
            if (cache.TryGetValue(entry.LayerName, out TlgImage? cached))
                return cached;
            TlgImage image = TlgDecoder.Decode(entry.Data);
            cache[entry.LayerName] = image;
            return image;
        }

        /// <summary>
        /// Mean absolute RGB difference between the visible (opaque) pixels of a
        /// diff layer and a base picture, both in canvas space.
        /// </summary>
        private static double Difference(
            TlgImage patch, int patchLeft, int patchTop, TlgImage baseImage, PimgTlgEntry baseEntry)
        {
            int x0 = Math.Max(0, patchLeft);
            int y0 = Math.Max(0, patchTop);
            int x1 = Math.Min(baseEntry.Width, patchLeft + patch.Width);
            int y1 = Math.Min(baseEntry.Height, patchTop + patch.Height);
            if (x1 <= x0 || y1 <= y0)
                return double.MaxValue;

            long total = 0;
            long samples = 0;
            // Sparse sampling keeps this fast enough for 20+ patches.
            for (int y = y0; y < y1; y += 2)
            {
                int py = y - patchTop;
                int by = y - baseEntry.Top;
                if (py < 0 || py >= patch.Height || by < 0 || by >= baseImage.Height)
                    continue;

                int patchRow = (py * patch.Width) * 4;
                int baseRow = (by * baseImage.Width) * 4;
                for (int x = x0; x < x1; x += 2)
                {
                    int px = x - patchLeft;
                    int bx = x - baseEntry.Left;
                    if (px < 0 || px >= patch.Width || bx < 0 || bx >= baseImage.Width)
                        continue;

                    int pi = patchRow + px * 4;
                    if (patch.BgraPixels[pi + 3] < 200)
                        continue;

                    int bi = baseRow + bx * 4;
                    total += Math.Abs(patch.BgraPixels[pi] - baseImage.BgraPixels[bi]);
                    total += Math.Abs(patch.BgraPixels[pi + 1] - baseImage.BgraPixels[bi + 1]);
                    total += Math.Abs(patch.BgraPixels[pi + 2] - baseImage.BgraPixels[bi + 2]);
                    samples += 3;
                }
            }

            return samples == 0 ? double.MaxValue : total / (double)samples;
        }

        /// <summary>True when both layer names start with the same group letter ("Aa"/"Ab").</summary>
        private static bool SameGroup(string left, string right)
        {
            if (left.Length < 2 || right.Length < 2)
                return false;
            return char.ToUpperInvariant(left[0]) == char.ToUpperInvariant(right[0]) &&
                   char.IsLetter(left[0]) && char.IsLetter(right[0]);
        }

        private static IEnumerable<string> SafeReadLines(string path)
        {
            string[] lines;
            try
            {
                lines = File.ReadAllLines(path);
            }
            catch
            {
                return Array.Empty<string>();
            }
            return lines;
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
