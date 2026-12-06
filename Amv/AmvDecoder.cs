using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace Yoshino_USC
{
    internal readonly record struct AmvPacket(int Position, int Size);

    /// <summary>
    /// .amv (Alpha Movie) 容器与帧信息。
    /// 移植自 wamsoft/AlphaMovie (作者 T.Imoto) 的 AlphaMovie.cpp，
    /// 该实现本身是对闭源 AlphaMovie.dll 的反编译重写，许可证随吉里吉里本体。
    /// </summary>
    internal sealed class AmvFile
    {
        public string Path { get; init; } = string.Empty;
        public int Width { get; init; }
        public int Height { get; init; }
        public int FrameCount { get; init; }
        public uint DeclaredFrameCount { get; init; }
        public double Fps { get; init; }
        public bool IsZlibAlpha { get; init; }
        public int FpsScale { get; init; }
        public int FpsRate { get; init; }
        public byte[] Data { get; init; } = Array.Empty<byte>();
        public int HeaderSize { get; init; }
        public byte[] QuantLuma { get; init; } = Array.Empty<byte>();
        public byte[] QuantChroma { get; init; } = Array.Empty<byte>();
        public byte[] QuantAlpha { get; init; } = Array.Empty<byte>();
        public AmvPacket[] Packets { get; init; } = Array.Empty<AmvPacket>();
        public uint[] Numbers { get; init; } = Array.Empty<uint>();

        /// <summary>
        /// 解码用的可复用缓冲区。.amv 一帧动辄 8~12MB，如果每帧都新建
        /// 帧缓冲 / 平面 / 系数数组，就会把 LOH 撑爆、工作集迟迟不回落。
        /// </summary>
        internal AmvDecoder.AmvScratch Scratch { get; } = new AmvDecoder.AmvScratch();
    }

    /// <summary>
    /// AMV 解码器。
    ///
    /// 关键点（与原版 AlphaMovie.dll 对齐，标准 JPEG 解码器不能直接用）：
    ///  · DC 预测子按 Huffman 表分组共享：luma 预测子由 Y 与 A 共用，
    ///    chroma 预测子由 Cb 与 Cr 共用；每帧只有 2 个预测子、帧首复位。
    ///    libjpeg/turbojpeg 用逐分量独立预测子，直接喂这个 bitstream 会 DC 漂移。
    ///  · 熵编码按字节大端顺序读位，没有 0xFF00 的字节填充(byte stuffing)。
    ///  · 量化表在文件里是自然顺序，不是 zigzag 顺序。
    ///  · IDCT 用 libjpeg jpeg_idct_islow 的整数运算，色变换用其带舍入的式子。
    ///  · MCU 内所有块都没有 AC 时，走 (DC*q >> 3) + 128 的快速填充路径。
    ///  · 4:2:0 子采样，MCU = 16x16。
    /// </summary>
    internal static class AmvDecoder
    {
        private const uint AmvMagic = 0x4D504A41;   // 'AJPM'
        private const uint FramMagic = 0x4D415246;  // 'FRAM'

        private static readonly int[] ZigZag =
        {
             0, 1, 8,16, 9, 2, 3,10,
            17,24,32,25,18,11, 4, 5,
            12,19,26,33,40,48,41,34,
            27,20,13, 6, 7,14,21,28,
            35,42,49,56,57,50,43,36,
            29,22,15,23,30,37,44,51,
            58,59,52,45,38,31,39,46,
            53,60,61,54,47,55,62,63
        };

        // ---------------------------------------------------------------- 标准 Huffman 表
        private static readonly byte[] StdDcLumaBits = { 0,1,5,1,1,1,1,1,1,0,0,0,0,0,0,0 };
        private static readonly byte[] StdDcLumaVals = { 0,1,2,3,4,5,6,7,8,9,10,11 };

        private static readonly byte[] StdDcChromaBits = { 0,3,1,1,1,1,1,1,1,1,1,0,0,0,0,0 };
        private static readonly byte[] StdDcChromaVals = { 0,1,2,3,4,5,6,7,8,9,10,11 };

        private static readonly byte[] StdAcLumaBits = { 0,2,1,3,3,2,4,3,5,5,4,4,0,0,1,0x7d };
        private static readonly byte[] StdAcLumaVals =
        {
            0x01,0x02,0x03,0x00,0x04,0x11,0x05,0x12,0x21,0x31,0x41,0x06,0x13,0x51,0x61,0x07,
            0x22,0x71,0x14,0x32,0x81,0x91,0xa1,0x08,0x23,0x42,0xb1,0xc1,0x15,0x52,0xd1,0xf0,
            0x24,0x33,0x62,0x72,0x82,0x09,0x0a,0x16,0x17,0x18,0x19,0x1a,0x25,0x26,0x27,0x28,
            0x29,0x2a,0x34,0x35,0x36,0x37,0x38,0x39,0x3a,0x43,0x44,0x45,0x46,0x47,0x48,0x49,
            0x4a,0x53,0x54,0x55,0x56,0x57,0x58,0x59,0x5a,0x63,0x64,0x65,0x66,0x67,0x68,0x69,
            0x6a,0x73,0x74,0x75,0x76,0x77,0x78,0x79,0x7a,0x83,0x84,0x85,0x86,0x87,0x88,0x89,
            0x8a,0x92,0x93,0x94,0x95,0x96,0x97,0x98,0x99,0x9a,0xa2,0xa3,0xa4,0xa5,0xa6,0xa7,
            0xa8,0xa9,0xaa,0xb2,0xb3,0xb4,0xb5,0xb6,0xb7,0xb8,0xb9,0xba,0xc2,0xc3,0xc4,0xc5,
            0xc6,0xc7,0xc8,0xc9,0xca,0xd2,0xd3,0xd4,0xd5,0xd6,0xd7,0xd8,0xd9,0xda,0xe1,0xe2,
            0xe3,0xe4,0xe5,0xe6,0xe7,0xe8,0xe9,0xea,0xf1,0xf2,0xf3,0xf4,0xf5,0xf6,0xf7,0xf8,
            0xf9,0xfa
        };

        private static readonly byte[] StdAcChromaBits = { 0,2,1,2,4,4,3,4,7,5,4,4,0,1,2,0x77 };
        private static readonly byte[] StdAcChromaVals =
        {
            0x00,0x01,0x02,0x03,0x11,0x04,0x05,0x21,0x31,0x06,0x12,0x41,0x51,0x07,0x61,0x71,
            0x13,0x22,0x32,0x81,0x08,0x14,0x42,0x91,0xa1,0xb1,0xc1,0x09,0x23,0x33,0x52,0xf0,
            0x15,0x62,0x72,0xd1,0x0a,0x16,0x24,0x34,0xe1,0x25,0xf1,0x17,0x18,0x19,0x1a,0x26,
            0x27,0x28,0x29,0x2a,0x35,0x36,0x37,0x38,0x39,0x3a,0x43,0x44,0x45,0x46,0x47,0x48,
            0x49,0x4a,0x53,0x54,0x55,0x56,0x57,0x58,0x59,0x5a,0x63,0x64,0x65,0x66,0x67,0x68,
            0x69,0x6a,0x73,0x74,0x75,0x76,0x77,0x78,0x79,0x7a,0x82,0x83,0x84,0x85,0x86,0x87,
            0x88,0x89,0x8a,0x92,0x93,0x94,0x95,0x96,0x97,0x98,0x99,0x9a,0xa2,0xa3,0xa4,0xa5,
            0xa6,0xa7,0xa8,0xa9,0xaa,0xb2,0xb3,0xb4,0xb5,0xb6,0xb7,0xb8,0xb9,0xba,0xc2,0xc3,
            0xc4,0xc5,0xc6,0xc7,0xc8,0xc9,0xca,0xd2,0xd3,0xd4,0xd5,0xd6,0xd7,0xd8,0xd9,0xda,
            0xe2,0xe3,0xe4,0xe5,0xe6,0xe7,0xe8,0xe9,0xea,0xf2,0xf3,0xf4,0xf5,0xf6,0xf7,0xf8,
            0xf9,0xfa
        };

        private static readonly HuffTable HDcLuma = HuffTable.Build(StdDcLumaBits, StdDcLumaVals);
        private static readonly HuffTable HDcChroma = HuffTable.Build(StdDcChromaBits, StdDcChromaVals);
        private static readonly HuffTable HAcLuma = HuffTable.Build(StdAcLumaBits, StdAcLumaVals);
        private static readonly HuffTable HAcChroma = HuffTable.Build(StdAcChromaBits, StdAcChromaVals);

        // ================================================================ 打开 / 解析
        public static AmvFile Open(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            if (data.Length < 0x28)
                throw new InvalidDataException("不是 AJPM/AlphaMovie 文件（长度不足）。");
            if (U32(data, 0) != AmvMagic)
                throw new InvalidDataException("不是 AJPM/AlphaMovie 文件。");
            if (U32(data, 8) != 0)
                throw new InvalidDataException("AMV 版本号不受支持：" + U32(data, 8));

            uint headerSize = U32(data, 0x0c);
            if (headerSize < 0x28 || headerSize > (uint)data.Length)
                throw new InvalidDataException("AMV 头大小不正确。" + headerSize);
            int quantSize = (int)headerSize - 0x28;
            if (quantSize != 0x80 && quantSize != 0xc0)
                throw new InvalidDataException("AMV 量化表大小不正确。" + quantSize);

            uint numOfFrame = U32(data, 0x14);
            if (numOfFrame == 0)
                throw new InvalidDataException("AMV 中没有帧。");

            uint fpsScale = U32(data, 0x18);
            uint fpsRate = U32(data, 0x1c);
            if (fpsScale == 0 || fpsRate == 0)
                throw new InvalidDataException("AMV 帧率无效。");

            int width = U16(data, 0x20);
            int height = U16(data, 0x22);
            if (width == 0 || height == 0)
                throw new InvalidDataException("AMV 尺寸为 0。");

            uint flags = U32(data, 0x24);
            bool isZlibAlpha;
            if ((flags & 1) != 0) isZlibAlpha = false;        // alpha 走 JPEG（3 张量化表）
            else if ((flags & 2) != 0) isZlibAlpha = true;    // alpha 走 zlib（2 张量化表）
            else throw new InvalidDataException("AMV 属性位无效。");

            if ((isZlibAlpha && quantSize != 0x80) || (!isZlibAlpha && quantSize != 0xc0))
                throw new InvalidDataException("AMV 量化表大小与 alpha 方式不匹配。");

            var qLuma = new byte[64];
            var qChroma = new byte[64];
            var qAlpha = new byte[64];
            Buffer.BlockCopy(data, 0x28, qLuma, 0, 64);
            Buffer.BlockCopy(data, 0x28 + 64, qChroma, 0, 64);
            if (quantSize == 0xc0) Buffer.BlockCopy(data, 0x28 + 128, qAlpha, 0, 64);

            // 扫描帧表
            var packets = new List<AmvPacket>((int)numOfFrame);
            var numbers = new List<uint>((int)numOfFrame);
            long ofs = headerSize;
            for (uint i = 0; i < numOfFrame; i++)
            {
                if (ofs + 12 > data.Length) break;
                int pos = (int)ofs;
                if (U32(data, pos) != FramMagic) break;
                uint size = U32(data, pos + 4);
                if (pos + 8L + size > data.Length) break;
                packets.Add(new AmvPacket(pos, (int)size));
                numbers.Add(U32(data, pos + 8));
                ofs += (long)size + 8;
            }
            if (packets.Count == 0)
                throw new InvalidDataException("AMV 中没有可用的帧数据。");

            double fps = fpsScale > 0 ? (double)fpsRate / fpsScale : 30.0;
            if (fps < 1.0 && fps > 0) fps = 1.0 / fps;
            if (fps <= 0) fps = 30.0;

            return new AmvFile
            {
                Path = path,
                Width = width,
                Height = height,
                DeclaredFrameCount = numOfFrame,
                FrameCount = packets.Count,
                FpsScale = (int)fpsScale,
                FpsRate = (int)fpsRate,
                Fps = fps,
                IsZlibAlpha = isZlibAlpha,
                Data = data,
                HeaderSize = (int)headerSize,
                QuantLuma = qLuma,
                QuantChroma = qChroma,
                QuantAlpha = qAlpha,
                Packets = packets.ToArray(),
                Numbers = numbers.ToArray()
            };
        }

        public static byte[] CreateCanvas(AmvFile amv)
        {
            byte[] canvas = new byte[amv.Width * amv.Height * 4];
            for (int i = 3; i < canvas.Length; i += 4)
                canvas[i] = 255;
            return canvas;
        }

        /// <summary>
        /// 解码第 index 帧并叠加到 canvas（BGRA32）。只覆盖该帧自身的矩形，
        /// 与内核行为一致：矩形外保留上一帧内容；alpha 使用解码出的真实值。
        /// </summary>
        public static void DecodeFrame(AmvFile amv, int index, byte[] canvas)
        {
            if (index < 0 || index >= amv.FrameCount)
                throw new ArgumentOutOfRangeException(nameof(index));

            DecodeFrameRaw(amv, index, out byte[] bgra, out int left, out int top, out int fw, out int fh);
            if (fw <= 0 || fh <= 0)
                return;

            int sx0 = Math.Max(left, 0);
            int sy0 = Math.Max(top, 0);
            int sx1 = Math.Min(left + fw, amv.Width);
            int sy1 = Math.Min(top + fh, amv.Height);
            if (sx1 <= sx0 || sy1 <= sy0)
                return;

            for (int sy = sy0; sy < sy1; sy++)
            {
                int srcRow = (sy - top) * fw;
                int dstRow = sy * amv.Width;
                for (int sx = sx0; sx < sx1; sx++)
                {
                    int src = (srcRow + (sx - left)) * 4;
                    int dst = (dstRow + sx) * 4;
                    canvas[dst] = bgra[src];
                    canvas[dst + 1] = bgra[src + 1];
                    canvas[dst + 2] = bgra[src + 2];
                    canvas[dst + 3] = bgra[src + 3];
                }
            }
        }

        /// <summary>解码单帧，返回该帧自身的矩形与 BGRA 数据（不再叠加）。</summary>
        public static void DecodeFrameRaw(
            AmvFile amv, int index,
            out byte[] bgra, out int left, out int top, out int width, out int height)
        {
            if (index < 0 || index >= amv.FrameCount)
                throw new ArgumentOutOfRangeException(nameof(index));

            AmvPacket packet = amv.Packets[index];
            if (amv.IsZlibAlpha)
                DecodeZlibAlpha(amv, packet, out bgra, out left, out top, out width, out height);
            else
                DecodeJpegAlpha(amv, packet, out bgra, out left, out top, out width, out height);
        }

        // ================================================================ (A) JPEG-alpha
        // 4 分量（Cb, Cr, Y, A）交织在同一个扫描里，MCU 块序 Cb,Cr,Y0-3,A0-3（共 10 块）。
        private static void DecodeJpegAlpha(
            AmvFile amv, AmvPacket packet,
            out byte[] bgra, out int fleft, out int ftop, out int fw, out int fh)
        {
            byte[] data = amv.Data;
            int ofs = packet.Position;
            if (U32(data, ofs) != FramMagic)
                throw new InvalidDataException("AMV 帧格式错误。");

            uint size = U32(data, ofs + 4);
            fleft = S16(data, ofs + 12);
            ftop = S16(data, ofs + 14);
            fw = U16(data, ofs + 16);
            fh = U16(data, ofs + 18);
            if ((fw & 0x0f) != 0 || (fh & 0x0f) != 0)
                throw new InvalidDataException("AMV 帧尺寸不是 16 的倍数。");

            bgra = Array.Empty<byte>();
            if (fw == 0 || fh == 0)
                return;   // 空帧（常见于首帧），原版同样直接放过

            int payloadLen = (int)size - 12;
            if (payloadLen < 0 || ofs + 20 + payloadLen > data.Length)
                throw new InvalidDataException("AMV 帧数据越界。");

            AmvScratch scratch = amv.Scratch;
            Comp[] comps = scratch.JpegComps ??= new Comp[4]
            {
                new Comp(1, 1, amv.QuantChroma, HDcChroma, HAcChroma, 1), // Cb
                new Comp(1, 1, amv.QuantChroma, HDcChroma, HAcChroma, 1), // Cr
                new Comp(2, 2, amv.QuantLuma, HDcLuma, HAcLuma, 0),       // Y
                new Comp(2, 2, amv.QuantAlpha, HDcLuma, HAcLuma, 0)       // A
            };

            DecodeScan(data, ofs + 20, payloadLen, fw, fh, comps, scratch);

            Comp cb = comps[0], cr = comps[1], y = comps[2], a = comps[3];
            byte[] frame = scratch.EnsureFrame(fw * fh * 4);
            bgra = frame;
            for (int py = 0; py < fh; py++)
            {
                int dst = py * fw * 4;
                int yr = py * y.Pw;
                int ar = py * a.Pw;
                int cbr = (py / 2) * cb.Pw;
                int crr = (py / 2) * cr.Pw;
                for (int px = 0; px < fw; px++, dst += 4)
                {
                    int yy = y.Plane[yr + px];
                    int b = cb.Plane[cbr + px / 2];
                    int r = cr.Plane[crr + px / 2];
                    Ycc2Rgb(yy, b, r, out int rr, out int gg, out int bb);
                    frame[dst] = (byte)bb;
                    frame[dst + 1] = (byte)gg;
                    frame[dst + 2] = (byte)rr;
                    frame[dst + 3] = a.Plane[ar + px];
                }
            }
        }

        // ================================================================ (B) zlib-alpha
        // FRAM 24 字节头；数据顺序是【alpha(zlib) 在前 → color(JPEG) 在后】。
        private static void DecodeZlibAlpha(
            AmvFile amv, AmvPacket packet,
            out byte[] bgra, out int fleft, out int ftop, out int fw, out int fh)
        {
            byte[] data = amv.Data;
            int ofs = packet.Position;
            if (U32(data, ofs) != FramMagic)
                throw new InvalidDataException("AMV 帧格式错误。");

            uint size = U32(data, ofs + 4);
            fleft = S16(data, ofs + 12);
            ftop = S16(data, ofs + 14);
            fw = U16(data, ofs + 16);
            fh = U16(data, ofs + 18);
            uint alphaZlibLen = U32(data, ofs + 20);
            if ((fw & 0x0f) != 0 || (fh & 0x0f) != 0)
                throw new InvalidDataException("AMV 帧尺寸不是 16 的倍数。");

            bgra = Array.Empty<byte>();
            if (fw == 0 || fh == 0)
                return;

            long colorLen = (long)size - alphaZlibLen - 16;
            int colorSize = colorLen > 0 ? (int)colorLen : 0;
            if (ofs + 24L + alphaZlibLen + colorSize > data.Length)
                throw new InvalidDataException("AMV 帧数据越界。");

            // 色度（Cb,Cr,Y 三分量）
            AmvScratch scratch = amv.Scratch;
            Comp[] comps = scratch.ZlibComps ??= new Comp[3]
            {
                new Comp(1, 1, amv.QuantChroma, HDcChroma, HAcChroma, 1), // Cb
                new Comp(1, 1, amv.QuantChroma, HDcChroma, HAcChroma, 1), // Cr
                new Comp(2, 2, amv.QuantLuma, HDcLuma, HAcLuma, 0)        // Y
            };
            DecodeScan(data, ofs + 24 + (int)alphaZlibLen, colorSize, fw, fh, comps, scratch);

            // alpha（zlib）
            byte[] alpha = scratch.EnsureAlpha(fw * fh);
            bool ok = false;
            if (alphaZlibLen > 0)
            {
                try
                {
                    using var ms = new MemoryStream(data, ofs + 24, (int)alphaZlibLen, writable: false);
                    using var z = new ZLibStream(ms, CompressionMode.Decompress);
                    int read = 0;
                    while (read < alpha.Length)
                    {
                        int n = z.Read(alpha, read, alpha.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    ok = read == alpha.Length;
                }
                catch
                {
                    ok = false;
                }
            }
            if (!ok) Array.Fill(alpha, (byte)255);

            Comp cb = comps[0], cr = comps[1], y = comps[2];
            byte[] frame = scratch.EnsureFrame(fw * fh * 4);
            bgra = frame;
            for (int py = 0; py < fh; py++)
            {
                int dst = py * fw * 4;
                int yr = py * y.Pw;
                int cbr = (py / 2) * cb.Pw;
                int crr = (py / 2) * cr.Pw;
                int ar = py * fw;
                for (int px = 0; px < fw; px++, dst += 4)
                {
                    int yy = y.Plane[yr + px];
                    int b = cb.Plane[cbr + px / 2];
                    int r = cr.Plane[crr + px / 2];
                    Ycc2Rgb(yy, b, r, out int rr, out int gg, out int bb);
                    frame[dst] = (byte)bb;
                    frame[dst + 1] = (byte)gg;
                    frame[dst + 2] = (byte)rr;
                    frame[dst + 3] = alpha[ar + px];
                }
            }
        }

        // ================================================================ 扫描解码
        /// <summary>一帧解码过程中反复用到的工作区，跨帧复用，避免每帧重分配大数组。</summary>
        internal sealed class AmvScratch
        {
            public byte[] Frame = Array.Empty<byte>();
            public byte[] Alpha = Array.Empty<byte>();
            public int[] Coefs = Array.Empty<int>();
            public byte[] Block = new byte[64];
            public Comp[]? JpegComps;
            public Comp[]? ZlibComps;

            public byte[] EnsureFrame(int size)
            {
                if (Frame.Length != size)
                    Frame = new byte[size];
                return Frame;
            }

            public byte[] EnsureAlpha(int size)
            {
                if (Alpha.Length != size)
                    Alpha = new byte[size];
                return Alpha;
            }

            public int[] EnsureCoefs(int count)
            {
                if (Coefs.Length < count)
                    Coefs = new int[count];
                return Coefs;
            }
        }

        internal sealed class Comp
        {
            public readonly int H;
            public readonly int V;
            public readonly byte[] Quant;
            public readonly HuffTable Dc;
            public readonly HuffTable Ac;
            public readonly int PredIdx;
            public int Pw;
            public int Ph;
            public byte[] Plane = Array.Empty<byte>();

            public Comp(int h, int v, byte[] quant, HuffTable dc, HuffTable ac, int predIdx)
            {
                H = h; V = v; Quant = quant; Dc = dc; Ac = ac; PredIdx = predIdx;
            }

            /// <summary>按需扩容平面缓冲；内容每帧都会被整块重写，不必清零。</summary>
            public void EnsurePlane()
            {
                int size = Pw * Ph;
                if (Plane.Length < size)
                    Plane = new byte[size];
            }
        }

        private static void DecodeScan(byte[] data, int start, int length, int fw, int fh, Comp[] comps, AmvScratch scratch)
        {
            int hmax = 1, vmax = 1, nblocks = 0;
            foreach (Comp c in comps)
            {
                if (c.H > hmax) hmax = c.H;
                if (c.V > vmax) vmax = c.V;
                nblocks += c.H * c.V;
            }
            int mcuW = fw / (hmax * 8);
            int mcuH = fh / (vmax * 8);
            foreach (Comp c in comps)
            {
                c.Pw = mcuW * c.H * 8;
                c.Ph = mcuH * c.V * 8;
                c.EnsurePlane();
            }

            var br = new BitReader(data, start, length);
            var pred = new int[2];
            int[] coefs = scratch.EnsureCoefs(nblocks * 64);
            byte[] blk = scratch.Block;

            for (int my = 0; my < mcuH; my++)
            {
                for (int mx = 0; mx < mcuW; mx++)
                {
                    int bi = 0;
                    int ksum = 0;
                    foreach (Comp c in comps)
                    {
                        int count = c.H * c.V;
                        for (int b = 0; b < count; b++, bi++)
                            ksum += DecodeBlock(br, c, ref pred[c.PredIdx], coefs, bi * 64);
                    }

                    bool dcOnly = ksum == nblocks;
                    bi = 0;
                    foreach (Comp c in comps)
                    {
                        for (int by = 0; by < c.V; by++)
                        {
                            for (int bx = 0; bx < c.H; bx++, bi++)
                            {
                                if (dcOnly)
                                {
                                    byte v = Clip8(((coefs[bi * 64] * c.Quant[0]) >> 3) + 128);
                                    Array.Fill(blk, v);
                                }
                                else
                                {
                                    IdctIslow(coefs, bi * 64, c.Quant, blk);
                                }
                                int px = (mx * c.H + bx) * 8;
                                int py = (my * c.V + by) * 8;
                                for (int r = 0; r < 8; r++)
                                    Buffer.BlockCopy(blk, r * 8, c.Plane, (py + r) * c.Pw + px, 8);
                            }
                        }
                    }
                }
            }
        }

        /// <summary>解一个 8x8 块，返回最后处理到的系数位置 +1（纯 DC 时返回 1）。</summary>
        private static int DecodeBlock(BitReader br, Comp c, ref int pred, int[] coefs, int off)
        {
            Array.Clear(coefs, off, 64);
            int t = br.Decode(c.Dc);
            pred += ReceiveExtend(br, t);
            coefs[off] = pred;
            int k = 1;
            while (k < 64)
            {
                int rs = br.Decode(c.Ac);
                int r = rs >> 4;
                int s = rs & 15;
                if (s == 0)
                {
                    if (r == 15) { k += 16; continue; }   // ZRL
                    break;                                // EOB
                }
                k += r;
                if (k > 63) break;
                coefs[off + ZigZag[k]] = ReceiveExtend(br, s);
                k++;
            }
            return k;
        }

        /// <summary>libjpeg jpeg_idct_islow 的整数 IDCT（含逆量化与 +128 电平移位）。</summary>
        private static void IdctIslow(int[] coefs, int off, byte[] quant, byte[] output)
        {
            const int ConstBits = 13;
            const int Pass1Bits = 2;
            Span<int> ws = stackalloc int[64];

            // 列
            for (int c = 0; c < 8; c++)
            {
                int i1 = coefs[off + 8 + c], i2 = coefs[off + 16 + c], i3 = coefs[off + 24 + c];
                int i4 = coefs[off + 32 + c], i5 = coefs[off + 40 + c], i6 = coefs[off + 48 + c], i7 = coefs[off + 56 + c];
                if (i1 == 0 && i2 == 0 && i3 == 0 && i4 == 0 && i5 == 0 && i6 == 0 && i7 == 0)
                {
                    int dc = (coefs[off + c] * quant[c]) << Pass1Bits;
                    for (int r = 0; r < 8; r++) ws[r * 8 + c] = dc;
                    continue;
                }

                int x0 = coefs[off + c] * quant[c];
                int x1 = i1 * quant[8 + c];
                int x2 = i2 * quant[16 + c];
                int x3 = i3 * quant[24 + c];
                int x4 = i4 * quant[32 + c];
                int x5 = i5 * quant[40 + c];
                int x6 = i6 * quant[48 + c];
                int x7 = i7 * quant[56 + c];

                int z1 = (x2 + x6) * 4433;
                int tmp2 = z1 + x6 * -15137;
                int tmp3 = z1 + x2 * 6270;
                int tmp0 = (x0 + x4) << ConstBits;
                int tmp1 = (x0 - x4) << ConstBits;
                int t10 = tmp0 + tmp3, t13 = tmp0 - tmp3, t11 = tmp1 + tmp2, t12 = tmp1 - tmp2;

                int o0 = x7, o1 = x5, o2 = x3, o3 = x1;
                z1 = o0 + o3;
                int z2 = o1 + o2;
                int z3 = o0 + o2;
                int z4 = o1 + o3;
                int z5 = (z3 + z4) * 9633;
                o0 *= 2446; o1 *= 16819; o2 *= 25172; o3 *= 12299;
                z1 *= -7373; z2 *= -20995; z3 *= -16069; z4 *= -3196;
                z3 += z5; z4 += z5;
                o0 += z1 + z3; o1 += z2 + z4; o2 += z2 + z3; o3 += z1 + z4;

                const int R = 1 << (ConstBits - Pass1Bits - 1);
                const int S = ConstBits - Pass1Bits;
                ws[0 + c] = (t10 + o3 + R) >> S;
                ws[56 + c] = (t10 - o3 + R) >> S;
                ws[8 + c] = (t11 + o2 + R) >> S;
                ws[48 + c] = (t11 - o2 + R) >> S;
                ws[16 + c] = (t12 + o1 + R) >> S;
                ws[40 + c] = (t12 - o1 + R) >> S;
                ws[24 + c] = (t13 + o0 + R) >> S;
                ws[32 + c] = (t13 - o0 + R) >> S;
            }

            // 行
            for (int r = 0; r < 8; r++)
            {
                int b = r * 8;
                int w0 = ws[b], w1 = ws[b + 1], w2 = ws[b + 2], w3 = ws[b + 3];
                int w4 = ws[b + 4], w5 = ws[b + 5], w6 = ws[b + 6], w7 = ws[b + 7];
                int o = r * 8;
                if (w1 == 0 && w2 == 0 && w3 == 0 && w4 == 0 && w5 == 0 && w6 == 0 && w7 == 0)
                {
                    byte v = Clip8(((w0 + (1 << (Pass1Bits + 2))) >> (Pass1Bits + 3)) + 128);
                    for (int c = 0; c < 8; c++) output[o + c] = v;
                    continue;
                }

                int z1 = (w2 + w6) * 4433;
                int tmp2 = z1 + w6 * -15137;
                int tmp3 = z1 + w2 * 6270;
                int tmp0 = (w0 + w4) << ConstBits;
                int tmp1 = (w0 - w4) << ConstBits;
                int t10 = tmp0 + tmp3, t13 = tmp0 - tmp3, t11 = tmp1 + tmp2, t12 = tmp1 - tmp2;

                int o0 = w7, o1 = w5, o2 = w3, o3 = w1;
                z1 = o0 + o3;
                int z2 = o1 + o2;
                int z3 = o0 + o2;
                int z4 = o1 + o3;
                int z5 = (z3 + z4) * 9633;
                o0 *= 2446; o1 *= 16819; o2 *= 25172; o3 *= 12299;
                z1 *= -7373; z2 *= -20995; z3 *= -16069; z4 *= -3196;
                z3 += z5; z4 += z5;
                o0 += z1 + z3; o1 += z2 + z4; o2 += z2 + z3; o3 += z1 + z4;

                const int S = ConstBits + Pass1Bits + 3;
                const int R = 1 << (S - 1);
                output[o + 0] = Clip8(((t10 + o3 + R) >> S) + 128);
                output[o + 7] = Clip8(((t10 - o3 + R) >> S) + 128);
                output[o + 1] = Clip8(((t11 + o2 + R) >> S) + 128);
                output[o + 6] = Clip8(((t11 - o2 + R) >> S) + 128);
                output[o + 2] = Clip8(((t12 + o1 + R) >> S) + 128);
                output[o + 5] = Clip8(((t12 - o1 + R) >> S) + 128);
                output[o + 3] = Clip8(((t13 + o0 + R) >> S) + 128);
                output[o + 4] = Clip8(((t13 - o0 + R) >> S) + 128);
            }
        }

        // ================================================================ 位读取 / Huffman
        internal sealed class HuffTable
        {
            public int[] MinCode = new int[17];
            public int[] MaxCode = new int[18];
            public int[] ValPtr = new int[17];
            public byte[] HuffVal = new byte[256];

            public static HuffTable Build(byte[] bits16, byte[] vals)
            {
                var t = new HuffTable();
                var huffSize = new int[257];
                var huffCode = new int[257];

                int k = 0;
                for (int l = 1; l <= 16; l++)
                    for (int i = 0; i < bits16[l - 1]; i++)
                        huffSize[k++] = l;
                huffSize[k] = 0;
                int nsym = k;

                int code = 0;
                int si = nsym > 0 ? huffSize[0] : 0;
                k = 0;
                while (huffSize[k] != 0)
                {
                    while (huffSize[k] == si) { huffCode[k] = code; code++; k++; }
                    code <<= 1;
                    si++;
                }

                int p = 0;
                for (int l = 1; l <= 16; l++)
                {
                    if (bits16[l - 1] != 0)
                    {
                        t.ValPtr[l] = p;
                        t.MinCode[l] = huffCode[p];
                        p += bits16[l - 1];
                        t.MaxCode[l] = huffCode[p - 1];
                    }
                    else
                    {
                        t.MaxCode[l] = -1;
                    }
                }
                t.MaxCode[17] = int.MaxValue;
                for (int i = 0; i < nsym; i++) t.HuffVal[i] = vals[i];
                return t;
            }
        }

        private sealed class BitReader
        {
            private readonly byte[] _data;
            private readonly int _end;
            private int _pos;
            private int _acc;
            private int _cnt;

            public BitReader(byte[] data, int start, int length)
            {
                _data = data;
                _pos = start;
                _end = Math.Min(start + length, data.Length);
            }

            public int Bit()
            {
                if (_cnt == 0)
                {
                    if (_pos >= _end) return 0;
                    _acc = _data[_pos++];
                    _cnt = 8;
                }
                _cnt--;
                return (_acc >> _cnt) & 1;
            }

            public int Bits(int n)
            {
                int v = 0;
                while (n-- > 0) v = (v << 1) | Bit();
                return v;
            }

            public int Decode(HuffTable h)
            {
                int l = 1;
                int code = Bit();
                while (code > h.MaxCode[l])
                {
                    code = (code << 1) | Bit();
                    l++;
                    if (l > 16) return 0;
                }
                return h.HuffVal[h.ValPtr[l] + code - h.MinCode[l]];
            }
        }

        private static int ReceiveExtend(BitReader br, int s)
        {
            if (s == 0) return 0;
            int v = br.Bits(s);
            if (v < (1 << (s - 1))) v += (-1 << s) + 1;
            return v;
        }

        // ================================================================ 小工具
        private static void Ycc2Rgb(int y, int cb, int cr, out int r, out int g, out int b)
        {
            r = y + ((91881 * (cr - 128) + 32768) >> 16);
            g = y + ((-22554 * (cb - 128) - 46802 * (cr - 128) + 32768) >> 16);
            b = y + ((116130 * (cb - 128) + 32768) >> 16);
            r = Clamp(r); g = Clamp(g); b = Clamp(b);
        }

        private static int Clamp(int v) => v < 0 ? 0 : (v > 255 ? 255 : v);

        private static byte Clip8(int v) => (byte)Clamp(v);

        private static ushort U16(byte[] d, int o) => BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o, 2));

        private static short S16(byte[] d, int o) => BinaryPrimitives.ReadInt16LittleEndian(d.AsSpan(o, 2));

        private static uint U32(byte[] d, int o) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o, 4));
    }
}
