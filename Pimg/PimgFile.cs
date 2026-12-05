using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Yoshino_USC
{
    public sealed class PimgTlgEntry
    {
        public int Index { get; init; }
        public int LayerId { get; init; }
        public string LayerName { get; init; } = string.Empty;
        public string ResourceKey { get; init; } = string.Empty;
        public int Width { get; init; }
        public int Height { get; init; }
        public int Left { get; init; }
        public int Top { get; init; }
        public int Opacity { get; init; }
        public bool Visible { get; init; }
        public byte[] Data { get; init; } = Array.Empty<byte>();

        public string DisplayName =>
            string.IsNullOrWhiteSpace(LayerName) || LayerName == LayerId.ToString()
                ? $"图层 {LayerId}"
                : LayerName;

        public string LayerLabel => $"图层 {LayerId}";

        public string Details
        {
            get
            {
                string size = $"{Width} × {Height}";
                string bytes = Data.Length >= 1024 * 1024
                    ? $"{Data.Length / 1024.0 / 1024.0:0.##} MB"
                    : $"{Math.Max(1, Data.Length / 1024)} KB";
                string suffix = Visible ? string.Empty : " · 不可见";
                if (Opacity < 255)
                    suffix += $" · {Opacity * 100 / 255}%";
                return $"{size}  ·  {bytes}{suffix}";
            }
        }

        public string SuggestedFileName(string pimgBaseName)
        {
            string name = string.IsNullOrWhiteSpace(LayerName) ? "layer" : LayerName;
            foreach (char c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return $"{pimgBaseName}_{LayerId}_{name}.tlg";
        }
    }

    public sealed class PimgFile
    {
        public int Width { get; private init; }
        public int Height { get; private init; }
        public IReadOnlyList<PimgTlgEntry> Entries { get; private init; } = Array.Empty<PimgTlgEntry>();

        public static PimgFile Load(string path)
        {
            return Parse(File.ReadAllBytes(path));
        }

        public static PimgFile Parse(byte[] data)
        {
            var psb = new PsbFile(data);
            PsbValue root = psb.ParseRoot();
            if (root.Kind != PsbKind.Objects || root.Items == null)
                throw new InvalidDataException("PIMG 中没有有效的根对象。");

            int width = (int)GetInteger(root, "width");
            int height = (int)GetInteger(root, "height");

            var layers = new List<PimgLayer>();
            if (root.TryGet("layers", out PsbValue layersValue) &&
                layersValue.Kind == PsbKind.Collection &&
                layersValue.Collection != null)
            {
                int index = 0;
                foreach (PsbValue layerValue in layersValue.Collection)
                {
                    if (layerValue.Kind == PsbKind.Objects)
                        layers.Add(ReadLayer(layerValue, index));
                    index++;
                }
            }

            var layerById = new Dictionary<int, PimgLayer>();
            foreach (PimgLayer layer in layers)
                layerById[layer.Id] = layer;

            var resources = new Dictionary<int, (string Key, int ChunkIndex)>();
            foreach (var item in root.Items)
            {
                if (!item.Key.EndsWith(".tlg", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (item.Value.Kind != PsbKind.Resource)
                    continue;

                int layerId = ParseLayerId(item.Key);
                if (layerId < 0 || resources.ContainsKey(layerId))
                    continue;
                resources[layerId] = (item.Key, (int)(item.Value.Value ?? -1));
            }

            var entries = new List<PimgTlgEntry>();
            var used = new HashSet<int>();
            foreach (PimgLayer layer in layers)
            {
                if (!resources.TryGetValue(layer.Id, out var resource))
                    continue;

                PimgTlgEntry? entry = CreateEntry(psb, resource.Key, resource.ChunkIndex, layer, entries.Count);
                if (entry != null)
                {
                    entries.Add(entry);
                    used.Add(layer.Id);
                }
            }

            foreach (var resource in resources.OrderBy(r => r.Key))
            {
                if (used.Contains(resource.Key))
                    continue;
                PimgTlgEntry? entry = CreateEntry(psb, resource.Value.Key, resource.Value.ChunkIndex,
                    layerById.GetValueOrDefault(resource.Key), entries.Count);
                if (entry != null)
                    entries.Add(entry);
            }

            if (entries.Count == 0)
                throw new InvalidDataException("这个 PIMG 中没有找到可转换的 TLG 图层。");

            // The base texture is usually the last layer in the PSB stack; list
            // by layer number so the full-canvas layer is shown first.
            entries.Sort((a, b) => a.LayerId.CompareTo(b.LayerId));

            if (width <= 0)
                width = entries.Max(e => e.Width);
            if (height <= 0)
                height = entries.Max(e => e.Height);

            return new PimgFile { Width = width, Height = height, Entries = entries };
        }

        private static PimgTlgEntry? CreateEntry(
            PsbFile psb, string key, int chunkIndex, PimgLayer? layer, int index)
        {
            if (chunkIndex < 0)
                return null;

            byte[] bytes;
            try
            {
                bytes = psb.GetResource(chunkIndex);
            }
            catch (InvalidDataException)
            {
                return null;
            }

            if (!TlgDecoder.TryGetInfo(bytes, out TlgInfo info))
                return null;

            int layerId = layer?.Id ?? ParseLayerId(key);
            return new PimgTlgEntry
            {
                Index = index,
                LayerId = layerId,
                LayerName = layer?.Name ?? string.Empty,
                ResourceKey = key,
                Width = info.Width,
                Height = info.Height,
                Left = layer?.Left ?? 0,
                Top = layer?.Top ?? 0,
                Opacity = layer?.Opacity ?? 255,
                Visible = layer?.Visible ?? true,
                Data = bytes
            };
        }

        private static PimgLayer ReadLayer(PsbValue value, int fallbackId)
        {
            return new PimgLayer
            {
                Id = (int)GetInteger(value, "layer_id", fallbackId),
                Name = GetString(value, "name"),
                Left = (int)GetInteger(value, "left"),
                Top = (int)GetInteger(value, "top"),
                Opacity = (int)GetInteger(value, "opacity", 255),
                Visible = GetInteger(value, "visible", 1) != 0
            };
        }

        private static int ParseLayerId(string key)
        {
            int dot = key.IndexOf('.');
            string prefix = dot >= 0 ? key[..dot] : key;
            return int.TryParse(prefix, out int id) ? id : -1;
        }

        private static long GetInteger(PsbValue obj, string key, long defaultValue = 0)
        {
            return obj.TryGet(key, out PsbValue value) ? value.AsInteger() : defaultValue;
        }

        private static string GetString(PsbValue obj, string key)
        {
            return obj.TryGet(key, out PsbValue value) ? value.AsString() : string.Empty;
        }

        private sealed class PimgLayer
        {
            public int Id { get; init; }
            public string Name { get; init; } = string.Empty;
            public int Left { get; init; }
            public int Top { get; init; }
            public int Opacity { get; init; } = 255;
            public bool Visible { get; init; } = true;
        }
    }
}
