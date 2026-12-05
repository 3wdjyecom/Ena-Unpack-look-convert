using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Yoshino_USC
{
    internal sealed class AmvFile
    {
        public string Path { get; init; } = string.Empty;
        public int Width { get; init; }
        public int Height { get; init; }
        public int FrameCount { get; init; }
        public double Fps { get; init; }
        public bool HasAlphaDct { get; init; }
        public byte[] Data { get; init; } = Array.Empty<byte>();
        public int HeaderSize { get; init; }
        public byte[] QLuma { get; init; } = Array.Empty<byte>();
        public byte[] QChroma { get; init; } = Array.Empty<byte>();
        public byte[] QAlpha { get; init; } = Array.Empty<byte>();
        public IReadOnlyList<AmvPacket> Packets { get; init; } = Array.Empty<AmvPacket>();
    }

    internal readonly record struct AmvPacket(int Position, int Size);

    internal static class AmvDecoder
    {
        private static readonly int[] DcLumaBits = { 0, 1, 5, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0 };
        private static readonly int[] AcLumaBits = { 0, 2, 1, 3, 3, 2, 4, 3, 5, 5, 4, 4, 0, 0, 1, 0x7D };
        private static readonly int[] AcLumaVals =
        {
            0x01,0x02,0x03,0x00,0x04,0x11,0x05,0x12,0x21,0x31,0x41,0x06,0x13,0x51,0x61,0x07,
            0x22,0x71,0x14,0x32,0x81,0x91,0xA1,0x08,0x23,0x42,0xB1,0xC1,0x15,0x52,0xD1,0xF0,
            0x24,0x33,0x62,0x72,0x82,0x09,0x0A,0x16,0x17,0x18,0x19,0x1A,0x25,0x26,0x27,0x28,
            0x29,0x2A,0x34,0x35,0x36,0x37,0x38,0x39,0x3A,0x43,0x44,0x45,0x46,0x47,0x48,0x49,
            0x4A,0x53,0x54,0x55,0x56,0x57,0x58,0x59,0x5A,0x63,0x64,0x65,0x66,0x67,0x68,0x69,
            0x6A,0x73,0x74,0x75,0x76,0x77,0x78,0x79,0x7A,0x83,0x84,0x85,0x86,0x87,0x88,0x89,
            0x8A,0x92,0x93,0x94,0x95,0x96,0x97,0x98,0x99,0x9A,0xA2,0xA3,0xA4,0xA5,0xA6,0xA7,
            0xA8,0xA9,0xAA,0xB2,0xB3,0xB4,0xB5,0xB6,0xB7,0xB8,0xB9,0xBA,0xC2,0xC3,0xC4,0xC5,
            0xC6,0xC7,0xC8,0xC9,0xCA,0xD2,0xD3,0xD4,0xD5,0xD6,0xD7,0xD8,0xD9,0xDA,0xE1,0xE2,
            0xE3,0xE4,0xE5,0xE6,0xE7,0xE8,0xE9,0xEA,0xF1,0xF2,0xF3,0xF4,0xF5,0xF6,0xF7,0xF8,
            0xF9,0xFA
        };
        private static readonly int[] DcChromaBits = { 0, 3, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0 };
        private static readonly int[] AcChromaBits = { 0, 2, 1, 2, 4, 4, 3, 4, 7, 5, 4, 4, 0, 1, 2, 0x77 };
        private static readonly int[] AcChromaVals =
        {
            0x00,0x01,0x02,0x03,0x11,0x04,0x05,0x21,0x31,0x06,0x12,0x41,0x51,0x07,0x61,0x71,
            0x13,0x22,0x32,0x81,0x08,0x14,0x42,0x91,0xA1,0xB1,0xC1,0x09,0x23,0x33,0x52,0xF0,
            0x15,0x62,0x72,0xD1,0x0A,0x16,0x24,0x34,0xE1,0x25,0xF1,0x17,0x18,0x19,0x1A,0x26,
            0x27,0x28,0x29,0x2A,0x35,0x36,0x37,0x38,0x39,0x3A,0x43,0x44,0x45,0x46,0x47,0x48,
            0x49,0x4A,0x53,0x54,0x55,0x56,0x57,0x58,0x59,0x5A,0x63,0x64,0x65,0x66,0x67,0x68,
            0x69,0x6A,0x73,0x74,0x75,0x76,0x77,0x78,0x79,0x7A,0x82,0x83,0x84,0x85,0x86,0x87,
            0x88,0x89,0x8A,0x92,0x93,0x94,0x95,0x96,0x97,0x98,0x99,0x9A,0xA2,0xA3,0xA4,0xA5,
            0xA6,0xA7,0xA8,0xA9,0xAA,0xB2,0xB3,0xB4,0xB5,0xB6,0xB7,0xB8,0xB9,0xBA,0xC2,0xC3,
            0xC4,0xC5,0xC6,0xC7,0xC8,0xC9,0xCA,0xD2,0xD3,0xD4,0xD5,0xD6,0xD7,0xD8,0xD9,0xDA,
            0xE2,0xE3,0xE4,0xE5,0xE6,0xE7,0xE8,0xE9,0xEA,0xF2,0xF3,0xF4,0xF5,0xF6,0xF7,0xF8,
            0xF9,0xFA
        };
        private static readonly int[] ZigZag =
        {
            0,1,8,16,9,2,3,10,17,24,32,25,18,11,4,5,
            12,19,26,33,40,48,41,34,27,20,13,6,7,14,21,28,
            35,42,49,56,57,50,43,36,29,22,15,23,30,37,44,51,
            58,59,52,45,38,31,39,46,53,60,61,54,47,55,62,63
        };

        private static readonly int[] DcLuma = BuildHuffman(DcLumaBits, Enumerable.Range(0, 12).ToArray());
        private static readonly int[] AcLuma = BuildHuffman(AcLumaBits, AcLumaVals);
        private static readonly int[] DcChroma = BuildHuffman(DcChromaBits, Enumerable.Range(0, 12).ToArray());
        private static readonly int[] AcChroma = BuildHuffman(AcChromaBits, AcChromaVals);
        private static readonly double[,] Idct = BuildIdct();

        public static AmvFile Open(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            if (data.Length < 40 || Encoding.ASCII.GetString(data, 0, 4) != "AJPM")
                throw new InvalidDataException("不是 AJPM/AlphaMovie 文件。");

            uint headerSize = BitConverter.ToUInt32(data, 12);
            uint frameCount = BitConverter.ToUInt32(data, 20);
            uint fpsNum = BitConverter.ToUInt32(data, 24);
            uint fpsDen = BitConverter.ToUInt32(data, 28);
            ushort width = BitConverter.ToUInt16(data, 32);
            ushort height = BitConverter.ToUInt16(data, 34);
            byte attr = data[36];
            bool alphaDct = (attr & 1) != 0;

            if (headerSize != 168 && headerSize != 232)
                throw new InvalidDataException("未知的 AMV 头大小。" + headerSize);
            if (width == 0 || height == 0)
                throw new InvalidDataException("AMV 尺寸不受支持。");

            int qsize = (int)headerSize - 40;
            byte[] qLuma = data[40..104];
            byte[] qChroma = data[104..168];
            byte[] qAlpha = alphaDct ? data[168..232] : Array.Empty<byte>();
            if ((!alphaDct && qsize != 128) || (alphaDct && qsize != 192))
                throw new InvalidDataException("AMV 量化表大小不正确。");

            var packets = new List<AmvPacket>();
            int pos = (int)headerSize;
            while (pos + 8 <= data.Length)
            {
                if (Encoding.ASCII.GetString(data, pos, 4) != "FRAM")
                    break;
                int size = BitConverter.ToInt32(data, pos + 4);
                if (size < 12 || pos + 8 + size > data.Length)
                    break;
                packets.Add(new AmvPacket(pos, size));
                pos += 8 + size;
            }

            double fps = fpsNum > 0 && fpsDen > 0
                ? (double)fpsNum / fpsDen
                : 30.0;
            if (fps < 1.0)
                fps = 1.0 / fps;

            return new AmvFile
            {
                Path = path,
                Width = width,
                Height = height,
                FrameCount = Math.Min((int)frameCount, packets.Count),
                Fps = fps,
                HasAlphaDct = alphaDct,
                Data = data,
                HeaderSize = (int)headerSize,
                QLuma = qLuma,
                QChroma = qChroma,
                QAlpha = qAlpha,
                Packets = packets
            };
        }

        public static byte[] CreateCanvas(AmvFile amv)
        {
            byte[] canvas = new byte[amv.Width * amv.Height * 4];
            for (int i = 3; i < canvas.Length; i += 4)
                canvas[i] = 255;
            return canvas;
        }

        public static void DecodeFrame(AmvFile amv, int index, byte[] canvas)
        {
            if (index < 0 || index >= amv.FrameCount)
                throw new ArgumentOutOfRangeException(nameof(index));

            AmvPacket packet = amv.Packets[index];
            byte[] data = amv.Data;
            int x, y, w, h;
            byte[] seg0 = Array.Empty<byte>();
            byte[] seg1;

            if (!amv.HasAlphaDct)
            {
                x = BitConverter.ToInt16(data, packet.Position + 12);
                y = BitConverter.ToInt16(data, packet.Position + 14);
                w = BitConverter.ToUInt16(data, packet.Position + 16);
                h = BitConverter.ToUInt16(data, packet.Position + 18);
                int seg0Len = (int)BitConverter.ToUInt32(data, packet.Position + 20);
                int seg0Start = packet.Position + 24;
                seg0 = data[seg0Start..(seg0Start + seg0Len)];
                seg1 = data[(seg0Start + seg0Len)..(packet.Position + 8 + packet.Size)];
            }
            else
            {
                x = BitConverter.ToInt16(data, packet.Position + 12);
                y = BitConverter.ToInt16(data, packet.Position + 14);
                w = BitConverter.ToUInt16(data, packet.Position + 16);
                h = BitConverter.ToUInt16(data, packet.Position + 18);
                seg1 = data[(packet.Position + 20)..(packet.Position + 8 + packet.Size)];
            }

            DecodeRect(amv, seg1, w, h, amv.HasAlphaDct, out byte[] rgb, out byte[]? dctAlpha);
            byte[]? alpha = dctAlpha;
            if (!amv.HasAlphaDct && seg0.Length > 0)
            {
                try
                {
                    byte[] plane = ZlibDecompress(seg0);
                    if (plane.Length == w * h)
                        alpha = plane;
                }
                catch
                {
                    // Keep opaque alpha if the optional plane is malformed.
                }
            }
            alpha ??= Enumerable.Repeat((byte)255, w * h).ToArray();

            int sx0 = Math.Max(x, 0);
            int sy0 = Math.Max(y, 0);
            int sx1 = Math.Min(x + w, amv.Width);
            int sy1 = Math.Min(y + h, amv.Height);
            if (sx1 <= sx0 || sy1 <= sy0)
                return;

            for (int sy = sy0; sy < sy1; sy++)
            {
                int srcRow = (sy - y) * w;
                int dstRow = sy * amv.Width;
                for (int sx = sx0; sx < sx1; sx++)
                {
                    int src = srcRow + (sx - x);
                    int dst = (dstRow + sx) * 4;
                    // AlphaMovie's mode-A alpha plane also carries additive
                    // white/glow.  Normal alpha compositing would erase that
                    // white layer.  For MP4 preview keep the decoded RGB as-is
                    // over black and make the output opaque.
                    canvas[dst] = rgb[src * 3 + 2];     // B
                    canvas[dst + 1] = rgb[src * 3 + 1]; // G
                    canvas[dst + 2] = rgb[src * 3];     // R
                    canvas[dst + 3] = 255;
                }
            }
        }

        private static void DecodeRect(
            AmvFile amv, byte[] seg1, int rw, int rh, bool alphaDct,
            out byte[] rgb, out byte[]? alpha)
        {
            int mbW = rw / 16;
            int mbH = rh / 16;
            int per = alphaDct ? 10 : 6;
            int blockCount = mbW * mbH * per;
            int[] coeffs = new int[blockCount * 64];
            bool[] empty = new bool[blockCount];
            var reader = new BitReader(seg1);
            int predC = 0;
            int predL = 0;

            for (int m = 0; m < mbW * mbH; m++)
            {
                int baseIndex = m * per;
                for (int b = 0; b < per; b++)
                {
                    if (b < 2)
                        DecodeBlock(reader, DcChroma, AcChroma, ref predC, amv.QChroma,
                            coeffs, (baseIndex + b) * 64, out empty[baseIndex + b]);
                    else if (b < 6)
                        DecodeBlock(reader, DcLuma, AcLuma, ref predL, amv.QLuma,
                            coeffs, (baseIndex + b) * 64, out empty[baseIndex + b]);
                    else
                        DecodeBlock(reader, DcLuma, AcLuma, ref predL, amv.QAlpha,
                            coeffs, (baseIndex + b) * 64, out empty[baseIndex + b]);
                }
            }

            byte[] pixels = new byte[blockCount * 64];
            for (int b = 0; b < blockCount; b++)
            {
                int offset = b * 64;
                if (empty[b])
                {
                    byte value = ClampByte(Math.Round(coeffs[offset] / 8.0) + 128);
                    for (int i = 0; i < 64; i++)
                        pixels[offset + i] = value;
                }
                else
                {
                    IdctBlock(coeffs, offset, pixels, offset);
                }
            }

            byte[] yPlane = new byte[mbH * 16 * mbW * 16];
            for (int i = 0; i < 4; i++)
                PutPlane(yPlane, pixels, mbH, mbW, per, 2 + i, (i / 2) * 8, (i % 2) * 8, mbW * 16);

            byte[] cb = new byte[mbH * 8 * mbW * 8];
            byte[] cr = new byte[mbH * 8 * mbW * 8];
            PutPlane(cb, pixels, mbH, mbW, per, 0, 0, 0, mbW * 8);
            PutPlane(cr, pixels, mbH, mbW, per, 1, 0, 0, mbW * 8);

            rgb = new byte[rw * rh * 3];
            for (int py = 0; py < rh; py++)
            {
                int cy = (py / 2) * mbW * 8;
                for (int px = 0; px < rw; px++)
                {
                    int y = yPlane[py * mbW * 16 + px];
                    int cbi = cb[cy + px / 2] - 128;
                    int cri = cr[cy + px / 2] - 128;
                    int r = y + (int)(1.402 * cri);
                    int g = y - (int)(0.344136 * cbi + 0.714136 * cri);
                    int b = y + (int)(1.772 * cbi);
                    int p = (py * rw + px) * 3;
                    rgb[p] = ClampByte(r);
                    rgb[p + 1] = ClampByte(g);
                    rgb[p + 2] = ClampByte(b);
                }
            }

            alpha = null;
            if (alphaDct)
            {
                byte[] aPlane = new byte[mbH * 16 * mbW * 16];
                for (int i = 0; i < 4; i++)
                    PutPlane(aPlane, pixels, mbH, mbW, per, 6 + i, (i / 2) * 8, (i % 2) * 8, mbW * 16);
                alpha = new byte[rw * rh];
                for (int py = 0; py < rh; py++)
                {
                    for (int px = 0; px < rw; px++)
                        alpha[py * rw + px] = aPlane[py * mbW * 16 + px];
                }
            }
        }

        private static void DecodeBlock(
            BitReader reader, int[] dcTable, int[] acTable, ref int pred, byte[] q,
            int[] coeffs, int offset, out bool empty)
        {
            int s = HuffDecode(reader, dcTable);
            pred += reader.Signed(s);
            coeffs[offset] = pred * q[0] * 4;
            empty = true;
            int k = 1;
            while (k < 64)
            {
                int sym = HuffDecode(reader, acTable);
                if (sym == 0)
                    break;
                if (sym == 0xF0)
                {
                    k += 16;
                    continue;
                }
                int run = sym >> 4;
                int size = sym & 0x0F;
                k += run;
                if (k >= 64)
                    break;
                coeffs[offset + ZigZag[k]] = reader.Signed(size) * q[ZigZag[k]] * 4;
                empty = false;
                k++;
            }
        }

        private static void IdctBlock(int[] coeffs, int offset, byte[] pixels, int pixelOffset)
        {
            for (int py = 0; py < 8; py++)
            {
                for (int px = 0; px < 8; px++)
                {
                    double sum = 0;
                    for (int v = 0; v < 8; v++)
                    {
                        for (int u = 0; u < 8; u++)
                            sum += Idct[u, px] * coeffs[offset + v * 8 + u] * Idct[v, py];
                    }
                    pixels[pixelOffset + py * 8 + px] = ClampByte(Math.Round(sum) + 128);
                }
            }
        }

        private static void PutPlane(
            byte[] plane, byte[] pixels, int mbH, int mbW, int per, int which,
            int dy, int dx, int planeStride)
        {
            int block = which;
            for (int my = 0; my < mbH; my++)
            {
                for (int mx = 0; mx < mbW; mx++)
                {
                    int src = block * 64;
                    int dst = (my * 8 + dy) * planeStride + (mx * 8 + dx);
                    for (int py = 0; py < 8; py++)
                    {
                        for (int px = 0; px < 8; px++)
                            plane[dst + py * planeStride + px] = pixels[src + py * 8 + px];
                    }
                    block += per;
                }
            }
        }

        private static int HuffDecode(BitReader reader, int[] table)
        {
            int value = table[reader.Peek16()];
            if (value == 0)
                throw new InvalidDataException("AMV Huffman 数据无效。");
            reader.Skip(value & 31);
            return value >> 5;
        }

        private static int[] BuildHuffman(int[] bits, int[] values)
        {
            var lut = new int[65536];
            int code = 0;
            int k = 0;
            for (int length = 1; length <= 16; length++)
            {
                for (int j = 0; j < bits[length - 1]; j++)
                {
                    int sym = values[k++];
                    int shift = 16 - length;
                    int start = code << shift;
                    int end = start + (1 << shift);
                    int entry = (sym << 5) | length;
                    for (int i = start; i < end; i++)
                        lut[i] = entry;
                    code++;
                }
                code <<= 1;
            }
            return lut;
        }

        private static double[,] BuildIdct()
        {
            var d = new double[8, 8];
            for (int u = 0; u < 8; u++)
            {
                double cu = u == 0 ? 1.0 / Math.Sqrt(2.0) : 1.0;
                for (int x = 0; x < 8; x++)
                    d[u, x] = cu * Math.Cos((2 * x + 1) * u * Math.PI / 16.0) / 2.0;
            }
            return d;
        }

        private static byte[] ZlibDecompress(byte[] input)
        {
            using var source = new MemoryStream(input);
            using var zlib = new ZLibStream(source, CompressionMode.Decompress);
            using var output = new MemoryStream();
            zlib.CopyTo(output);
            return output.ToArray();
        }

        private static byte ClampByte(double value)
        {
            return (byte)Math.Clamp((int)Math.Round(value), 0, 255);
        }

        private sealed class BitReader
        {
            private readonly byte[] _data;
            private int _pos;
            private int _bit;
            private int _total;

            public BitReader(byte[] data)
            {
                _data = data;
                _total = data.Length * 8;
            }

            public int Peek16()
            {
                int value = 0;
                int p = _pos;
                int b = _bit;
                for (int i = 0; i < 16; i++)
                {
                    value <<= 1;
                    if (p < _data.Length)
                        value |= (_data[p] >> (7 - b)) & 1;
                    b++;
                    if (b == 8)
                    {
                        b = 0;
                        p++;
                    }
                }
                return value;
            }

            public void Skip(int count)
            {
                _bit += count;
                while (_bit >= 8)
                {
                    _bit -= 8;
                    _pos++;
                }
            }

            public int Signed(int n)
            {
                if (n == 0)
                    return 0;
                int value = 0;
                for (int i = 0; i < n; i++)
                {
                    value <<= 1;
                    if (_pos < _data.Length)
                        value |= (_data[_pos] >> (7 - _bit)) & 1;
                    _bit++;
                    if (_bit == 8)
                    {
                        _bit = 0;
                        _pos++;
                    }
                }
                if (value < (1 << (n - 1)))
                    value -= (1 << n) - 1;
                return value;
            }
        }
    }

    internal static class AmvConverter
    {
        private const string CacheVersion = "amv-csharp-v5";

        public static string ConvertToMp4(string amvPath, IProgress<double>? progress = null)
        {
            string? ffmpeg = FfmpegLocator.Find();
            if (ffmpeg == null)
                throw new FileNotFoundException("未找到 ffmpeg.exe，无法转换 AMV。");

            string cacheDirectory = System.IO.Path.Combine(
                AppContext.BaseDirectory, ".amv_cache");
            Directory.CreateDirectory(cacheDirectory);
            var info = new FileInfo(amvPath);
            string keySource = $"{CacheVersion}|{amvPath}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(keySource)));
            string output = System.IO.Path.Combine(cacheDirectory, key + ".mp4");
            if (File.Exists(output) && new FileInfo(output).Length > 0)
                return output;

            AmvFile amv = AmvDecoder.Open(amvPath);
            string temporary = output + ".tmp.mp4";
            if (File.Exists(temporary))
                File.Delete(temporary);

            var start = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments =
                    $"-y -loglevel error -f rawvideo -pixel_format bgra -video_size {amv.Width}x{amv.Height} " +
                    $"-framerate {amv.Fps.ToString("0.###", CultureInfo.InvariantCulture)} -i - -an " +
                    $"-c:v libx264 -pix_fmt yuv420p -movflags +faststart \"{temporary}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(start)
                ?? throw new InvalidOperationException("无法启动 ffmpeg。");
            Task<string> errorTask = process.StandardError.ReadToEndAsync();
            byte[] canvas = AmvDecoder.CreateCanvas(amv);
            try
            {
                using Stream input = process.StandardInput.BaseStream;
                for (int i = 0; i < amv.FrameCount; i++)
                {
                    AmvDecoder.DecodeFrame(amv, i, canvas);
                    input.Write(canvas, 0, canvas.Length);
                    progress?.Report((i + 1) * 100.0 / Math.Max(1, amv.FrameCount));
                }
            }
            finally
            {
                try { process.StandardInput.Close(); } catch { }
            }

            process.WaitForExit();
            string error = errorTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
            {
                try { File.Delete(temporary); } catch { }
                throw new InvalidDataException("ffmpeg 转换 AMV 失败：" + error.Trim());
            }

            if (!File.Exists(temporary) || new FileInfo(temporary).Length == 0)
                throw new InvalidDataException("ffmpeg 没有生成视频文件。");
            File.Move(temporary, output, true);
            return output;
        }
    }
}
