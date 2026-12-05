using System;
using System.IO;
using System.Numerics;

namespace Yoshino_USC
{
    /// <summary>
    /// Decoder for the TLG6 flavour. The algorithm is a C# port of the original
    /// TVP TLG6 decoder by W.Dee (as also used by GARbro).
    /// </summary>
    internal static class Tlg6Decoder
    {
        private const int BlockWidth = 8;
        private const int BlockHeight = 8;
        private const int GolombNCount = 4;
        private const int LeadingZeroTableBits = 12;
        private const int LeadingZeroTableSize = 1 << LeadingZeroTableBits;

        private static readonly short[,] GolombCompressed = new short[GolombNCount, 9]
        {
            { 3, 7, 15, 27, 63, 108, 223, 448, 130 },
            { 3, 5, 13, 24, 51, 95, 192, 384, 257 },
            { 2, 5, 12, 21, 39, 86, 155, 320, 384 },
            { 2, 3, 9, 18, 33, 61, 129, 258, 511 }
        };
        private static readonly byte[] LeadingZeroTable = CreateLeadingZeroTable();
        private static readonly sbyte[,] GolombBitLengthTable = CreateGolombTable();

        public static TlgImage Decode(byte[] data, int baseOffset)
        {
            if (data.Length < baseOffset + 23)
                throw new InvalidDataException("TLG6 文件已被截断。");

            int colors = data[baseOffset + 11];
            int width = TlgDecoder.ReadInt32(data, baseOffset + 15);
            int height = TlgDecoder.ReadInt32(data, baseOffset + 19);
            TlgDecoder.ValidateDimensions(width, height, colors);

            int position = baseOffset + 23;
            int maxBitLength = TlgDecoder.ReadInt32(data, position);
            position += 4;
            if (maxBitLength < 0 || maxBitLength > (long)(data.Length - position) * 8 + 8)
                throw new InvalidDataException("TLG6 压缩数据长度无效。");

            int xBlockCount = (width + BlockWidth - 1) / BlockWidth;
            int yBlockCount = (height + BlockHeight - 1) / BlockHeight;
            int mainCount = width / BlockWidth;
            int fraction = width - mainCount * BlockWidth;

            uint[] imageBits = new uint[(long)width * height];
            uint[] pixelBuffer = new uint[(long)width * BlockHeight + 1];
            byte[] filterTypes = new byte[(long)xBlockCount * yBlockCount];
            uint[] previousLine = new uint[width];
            uint zeroColor = colors == 3 ? 0xFF000000u : 0x00000000u;
            for (int i = 0; i < previousLine.Length; i++)
                previousLine[i] = zeroColor;

            byte[] lzssText = CreateLzssText();

            int filterDataSize = TlgDecoder.ReadInt32(data, position);
            position += 4;
            if (filterDataSize < 0 || filterDataSize > data.Length - position)
                throw new InvalidDataException("TLG6 滤镜数据长度无效。");

            DecompressSlide(filterTypes, data, position, filterDataSize, lzssText);
            position += filterDataSize;

            int bitPoolSize = Math.Max(32, maxBitLength / 8 + 32);
            byte[] bitPool = new byte[bitPoolSize];

            int previousLineIndex = 0;

            for (int y = 0; y < height; y += BlockHeight)
            {
                int yLimit = Math.Min(y + BlockHeight, height);
                int pixelCount = (yLimit - y) * width;

                for (int c = 0; c < colors; c++)
                {
                    if (position + 4 > data.Length)
                        throw new InvalidDataException("TLG6 数据块已被截断。");

                    int bitLength = TlgDecoder.ReadInt32(data, position);
                    position += 4;

                    int method = (bitLength >> 30) & 3;
                    bitLength &= 0x3FFFFFFF;
                    if (bitLength < 0 || bitLength > maxBitLength)
                        throw new InvalidDataException("TLG6 位流长度无效。");

                    int byteLength = (bitLength + 7) / 8;
                    if (byteLength > data.Length - position)
                        throw new InvalidDataException("TLG6 数据块已被截断。");

                    if (method != 0)
                        throw new NotSupportedException("这个 TLG6 使用了暂不支持的压缩方式。");

                    Array.Clear(bitPool, 0, bitPool.Length);
                    Buffer.BlockCopy(data, position, bitPool, 0, byteLength);
                    position += byteLength;

                    if (c == 0 && colors != 1)
                        DecodeGolombValuesForFirst(pixelBuffer, pixelCount, bitPool);
                    else
                        DecodeGolombValues(pixelBuffer, c * 8, pixelCount, bitPool);
                }

                int filterIndex = (y / BlockHeight) * xBlockCount;
                int skipBlockBytes = (yLimit - y) * BlockWidth;

                for (int yy = y; yy < yLimit; yy++)
                {
                    int currentLine = yy * width;
                    int direction = (yy & 1) ^ 1;
                    int oddSkip = (yLimit - yy - 1) - (yy - y);

                    if (mainCount != 0)
                    {
                        int start = Math.Min(width, BlockWidth) * (yy - y);
                        DecodeLineGeneric(
                            previousLine, previousLineIndex,
                            imageBits, currentLine,
                            width, 0, mainCount,
                            filterTypes, filterIndex,
                            skipBlockBytes,
                            pixelBuffer, start,
                            zeroColor, oddSkip, direction);
                    }

                    if (mainCount != xBlockCount)
                    {
                        int ww = fraction;
                        if (ww > BlockWidth) ww = BlockWidth;
                        int start = ww * (yy - y);
                        DecodeLineGeneric(
                            previousLine, previousLineIndex,
                            imageBits, currentLine,
                            width, mainCount, xBlockCount,
                            filterTypes, filterIndex,
                            skipBlockBytes,
                            pixelBuffer, start,
                            zeroColor, oddSkip, direction);
                    }

                    previousLine = imageBits;
                    previousLineIndex = currentLine;
                }
            }

            byte[] bgra = new byte[(long)width * height * 4];
            for (int i = 0; i < imageBits.Length; i++)
            {
                uint pixel = imageBits[i];
                int p = i * 4;
                bgra[p] = (byte)pixel;
                bgra[p + 1] = (byte)(pixel >> 8);
                bgra[p + 2] = (byte)(pixel >> 16);
                bgra[p + 3] = (byte)(pixel >> 24);
            }

            return new TlgImage(width, height, colors, bgra);
        }

        private static void DecodeLineGeneric(
            uint[] previousLine, int previousIndex,
            uint[] currentLine, int currentIndex,
            int width, int startBlock, int blockLimit,
            byte[] filterTypes, int filterIndex,
            int skipBlockBytes,
            uint[] input, int inputIndex,
            uint initialPixel, int oddSkip, int direction)
        {
            uint pixel, upper;

            if (startBlock != 0)
            {
                previousIndex += startBlock * BlockWidth;
                currentIndex += startBlock * BlockWidth;
                pixel = currentLine[currentIndex - 1];
                upper = previousLine[previousIndex - 1];
            }
            else
            {
                pixel = upper = initialPixel;
            }

            inputIndex += skipBlockBytes * startBlock;
            int step = (direction & 1) != 0 ? 1 : -1;

            for (int i = startBlock; i < blockLimit; i++)
            {
                int w = width - i * BlockWidth;
                if (w > BlockWidth) w = BlockWidth;
                int wholeBlock = w;

                if (step == -1)
                    inputIndex += wholeBlock - 1;
                if ((i & 1) != 0)
                    inputIndex += oddSkip * wholeBlock;

                do
                {
                    uint above = previousLine[previousIndex];
                    pixel = DecodeFilter(filterTypes[filterIndex + i], pixel, above, upper, input[inputIndex]);
                    upper = above;
                    currentLine[currentIndex] = pixel;
                    currentIndex++;
                    previousIndex++;
                    inputIndex += step;
                } while (--w != 0);

                if (step == 1)
                    inputIndex += skipBlockBytes - wholeBlock;
                else
                    inputIndex += skipBlockBytes + 1;
                if ((i & 1) != 0)
                    inputIndex -= oddSkip * wholeBlock;
            }
        }

        private static uint DecodeFilter(int filter, uint a, uint b, uint c, uint v)
        {
            bool average = (filter & 1) != 0;
            uint transformed;
            switch (filter)
            {
                case 0:
                case 1:
                    transformed = v;
                    break;
                case 2:
                case 3:
                    transformed = (uint)(
                        (0xff0000 & ((((v >> 16) & 0xff) + ((v >> 8) & 0xff)) << 16)) +
                        (((v >> 8) & 0xff) << 8) +
                        (0xff & ((v & 0xff) + ((v >> 8) & 0xff))) +
                        (v & 0xff000000));
                    break;
                case 4:
                case 5:
                    transformed = (uint)(
                        (0xff0000 & ((((v >> 16) & 0xff) + (v & 0xff) + ((v >> 8) & 0xff)) << 16)) +
                        (0xff00 & ((((v >> 8) & 0xff) + (v & 0xff)) << 8)) +
                        (0xff & (v & 0xff)) +
                        (v & 0xff000000));
                    break;
                case 6:
                case 7:
                    transformed = (uint)(
                        (0xff0000 & (((v >> 16) & 0xff) << 16)) +
                        (0xff00 & ((((v >> 8) & 0xff) + ((v >> 16) & 0xff)) << 8)) +
                        (0xff & ((v & 0xff) + ((v >> 16) & 0xff) + ((v >> 8) & 0xff))) +
                        (v & 0xff000000));
                    break;
                case 8:
                case 9:
                    transformed = (uint)(
                        (0xff0000 & ((((v >> 16) & 0xff) + (v & 0xff) + ((v >> 16) & 0xff) + ((v >> 8) & 0xff)) << 16)) +
                        (0xff00 & ((((v >> 8) & 0xff) + (v & 0xff) + ((v >> 16) & 0xff)) << 8)) +
                        (0xff & ((v & 0xff) + ((v >> 16) & 0xff))) +
                        (v & 0xff000000));
                    break;
                case 10:
                case 11:
                    transformed = (uint)(
                        (0xff0000 & (((v >> 16) & 0xff) << 16)) +
                        (0xff00 & ((((v >> 8) & 0xff) + (v & 0xff) + ((v >> 16) & 0xff)) << 8)) +
                        (0xff & ((v & 0xff) + ((v >> 16) & 0xff))) +
                        (v & 0xff000000));
                    break;
                case 12:
                case 13:
                    transformed = (uint)(
                        (0xff0000 & (((v >> 16) & 0xff) << 16)) +
                        (0xff00 & (((v >> 8) & 0xff) << 8)) +
                        (0xff & ((v & 0xff) + ((v >> 8) & 0xff))) +
                        (v & 0xff000000));
                    break;
                case 14:
                case 15:
                    transformed = (uint)(
                        (0xff0000 & (((v >> 16) & 0xff) << 16)) +
                        (0xff00 & ((((v >> 8) & 0xff) + (v & 0xff)) << 8)) +
                        (0xff & (v & 0xff)) +
                        (v & 0xff000000));
                    break;
                case 16:
                case 17:
                    transformed = (uint)(
                        (0xff0000 & ((((v >> 16) & 0xff) + ((v >> 8) & 0xff)) << 16)) +
                        (0xff00 & (((v >> 8) & 0xff) << 8)) +
                        (0xff & (v & 0xff)) +
                        (v & 0xff000000));
                    break;
                case 18:
                case 19:
                    transformed = (uint)(
                        (0xff0000 & ((((v >> 16) & 0xff) + (v & 0xff)) << 16)) +
                        (0xff00 & ((((v >> 8) & 0xff) + ((v >> 16) & 0xff) + (v & 0xff)) << 8)) +
                        (0xff & ((v & 0xff) + ((v >> 8) & 0xff) + ((v >> 16) & 0xff) + (v & 0xff))) +
                        (v & 0xff000000));
                    break;
                case 20:
                case 21:
                    transformed = (uint)(
                        (0xff0000 & (((v >> 16) & 0xff) << 16)) +
                        (0xff00 & ((((v >> 8) & 0xff) + ((v >> 16) & 0xff)) << 8)) +
                        (0xff & ((v & 0xff) + ((v >> 16) & 0xff))) +
                        (v & 0xff000000));
                    break;
                case 22:
                case 23:
                    transformed = (uint)(
                        (0xff0000 & ((((v >> 16) & 0xff) + (v & 0xff)) << 16)) +
                        (0xff00 & ((((v >> 8) & 0xff) + (v & 0xff)) << 8)) +
                        (0xff & (v & 0xff)) +
                        (v & 0xff000000));
                    break;
                case 24:
                case 25:
                    transformed = (uint)(
                        (0xff0000 & ((((v >> 16) & 0xff) + (v & 0xff)) << 16)) +
                        (0xff00 & ((((v >> 8) & 0xff) + ((v >> 16) & 0xff) + (v & 0xff)) << 8)) +
                        (0xff & (v & 0xff)) +
                        (v & 0xff000000));
                    break;
                case 26:
                case 27:
                    transformed = (uint)(
                        (0xff0000 & ((((v >> 16) & 0xff) + (v & 0xff) + ((v >> 8) & 0xff)) << 16)) +
                        (0xff00 & ((((v >> 8) & 0xff) + ((v >> 16) & 0xff) + (v & 0xff) + ((v >> 8) & 0xff)) << 8)) +
                        (0xff & ((v & 0xff) + ((v >> 8) & 0xff))) +
                        (v & 0xff000000));
                    break;
                case 28:
                case 29:
                    transformed = (uint)(
                        (0xff0000 & ((((v >> 16) & 0xff) + (v & 0xff) + ((v >> 8) & 0xff) + ((v >> 16) & 0xff)) << 16)) +
                        (0xff00 & ((((v >> 8) & 0xff) + ((v >> 16) & 0xff)) << 8)) +
                        (0xff & ((v & 0xff) + ((v >> 8) & 0xff) + ((v >> 16) & 0xff))) +
                        (v & 0xff000000));
                    break;
                case 30:
                case 31:
                    transformed = (uint)(
                        (0xff0000 & ((((v >> 16) & 0xff) + ((v & 0xff) << 1)) << 16)) +
                        (0xff00 & ((((v >> 8) & 0xff) + ((v & 0xff) << 1)) << 8)) +
                        (0xff & (v & 0xff)) +
                        (v & 0xff000000));
                    break;
                default:
                    throw new InvalidDataException("TLG6 滤镜类型无效。");
            }

            return average
                ? Tvptlg6Average(a, b, c, transformed)
                : Tvptlg6Median(a, b, c, transformed);
        }

        private static uint MakeGreaterMask(uint a, uint b)
        {
            uint notB = ~b;
            uint tmp = ((a & notB) + (((a ^ notB) >> 1) & 0x7f7f7f7f)) & 0x80808080;
            tmp = ((tmp >> 7) + 0x7f7f7f7f) ^ 0x7f7f7f7f;
            return tmp;
        }

        private static uint PackedBytesAdd(uint a, uint b)
        {
            uint tmp = (uint)((((a & b) << 1) + ((a ^ b) & 0xfefefefe)) & 0x01010100);
            return a + b - tmp;
        }

        private static uint Median2(uint a, uint b, uint c)
        {
            uint greater = MakeGreaterMask(a, b);
            uint xorAndGreater = (a ^ b) & greater;
            uint aa = xorAndGreater ^ a;
            uint bb = xorAndGreater ^ b;
            uint n = MakeGreaterMask(c, bb);
            uint nn = MakeGreaterMask(aa, c);
            uint m = ~(n | nn);
            return (n & aa) | (nn & bb) | ((bb & m) - (c & m) + (aa & m));
        }

        private static uint Tvptlg6Median(uint a, uint b, uint c, uint v)
        {
            return PackedBytesAdd(Median2(a, b, c), v);
        }

        private static uint Tvptlg6Average(uint a, uint b, uint c, uint v)
        {
            return PackedBytesAdd(
                (((a & b) + (((a ^ b) & 0xfefefefe) >> 1)) + ((a ^ b) & 0x01010101)),
                v);
        }

        private static void DecodeGolombValuesForFirst(uint[] pixelBuffer, int pixelCount, byte[] bitPool)
        {
            int bitPoolIndex = 0;
            int n = GolombNCount - 1;
            int a = 0;
            int bitPos = 1;
            bool zero = (bitPool[0] & 1) == 0;

            for (int pixel = 0; pixel < pixelCount;)
            {
                int count;
                {
                    uint t = ReadUInt32(bitPool, bitPoolIndex) >> bitPos;
                    int b = LeadingZeroTable[t & (LeadingZeroTableSize - 1)];
                    int bitCount = b;
                    while (b == 0)
                    {
                        bitCount += LeadingZeroTableBits;
                        bitPos += LeadingZeroTableBits;
                        bitPoolIndex += bitPos >> 3;
                        bitPos &= 7;
                        t = ReadUInt32(bitPool, bitPoolIndex) >> bitPos;
                        b = LeadingZeroTable[t & (LeadingZeroTableSize - 1)];
                        bitCount += b;
                    }
                    bitPos += b;
                    bitPoolIndex += bitPos >> 3;
                    bitPos &= 7;

                    bitCount--;
                    count = 1 << bitCount;
                    count += (int)((ReadUInt32(bitPool, bitPoolIndex) >> bitPos) & (uint)(count - 1));

                    bitPos += bitCount;
                    bitPoolIndex += bitPos >> 3;
                    bitPos &= 7;
                }

                if (zero)
                {
                    do { pixelBuffer[pixel++] = 0; } while (--count != 0);
                    zero = !zero;
                }
                else
                {
                    do
                    {
                        int k = GolombBitLengthTable[a, n];
                        int v;
                        int sign;

                        uint t = ReadUInt32(bitPool, bitPoolIndex) >> bitPos;
                        int bitCount;
                        int b;
                        if (t != 0)
                        {
                            b = LeadingZeroTable[t & (LeadingZeroTableSize - 1)];
                            bitCount = b;
                            while (b == 0)
                            {
                                bitCount += LeadingZeroTableBits;
                                bitPos += LeadingZeroTableBits;
                                bitPoolIndex += bitPos >> 3;
                                bitPos &= 7;
                                t = ReadUInt32(bitPool, bitPoolIndex) >> bitPos;
                                b = LeadingZeroTable[t & (LeadingZeroTableSize - 1)];
                                bitCount += b;
                            }
                            bitCount--;
                        }
                        else
                        {
                            bitPoolIndex += 5;
                            bitCount = bitPool[bitPoolIndex - 1];
                            bitPos = 0;
                            t = ReadUInt32(bitPool, bitPoolIndex);
                            b = 0;
                        }

                        v = (bitCount << k) + (int)((t >> b) & ((1u << k) - 1));
                        sign = (v & 1) - 1;
                        v >>= 1;
                        a += v;
                        pixelBuffer[pixel++] = (byte)((v ^ sign) + sign + 1);

                        bitPos += b;
                        bitPos += k;
                        bitPoolIndex += bitPos >> 3;
                        bitPos &= 7;

                        if (--n < 0)
                        {
                            a >>= 1;
                            n = GolombNCount - 1;
                        }
                    } while (--count != 0);
                    zero = !zero;
                }
            }
        }

        private static void DecodeGolombValues(uint[] pixelBuffer, int offset, int pixelCount, byte[] bitPool)
        {
            uint mask = ~(0xffu << offset);
            int bitPoolIndex = 0;
            int n = GolombNCount - 1;
            int a = 0;
            int bitPos = 1;
            bool zero = (bitPool[0] & 1) == 0;

            for (int pixel = 0; pixel < pixelCount;)
            {
                int count;
                {
                    uint t = ReadUInt32(bitPool, bitPoolIndex) >> bitPos;
                    int b = LeadingZeroTable[t & (LeadingZeroTableSize - 1)];
                    int bitCount = b;
                    while (b == 0)
                    {
                        bitCount += LeadingZeroTableBits;
                        bitPos += LeadingZeroTableBits;
                        bitPoolIndex += bitPos >> 3;
                        bitPos &= 7;
                        t = ReadUInt32(bitPool, bitPoolIndex) >> bitPos;
                        b = LeadingZeroTable[t & (LeadingZeroTableSize - 1)];
                        bitCount += b;
                    }
                    bitPos += b;
                    bitPoolIndex += bitPos >> 3;
                    bitPos &= 7;

                    bitCount--;
                    count = 1 << bitCount;
                    count += (int)((ReadUInt32(bitPool, bitPoolIndex) >> bitPos) & (uint)(count - 1));

                    bitPos += bitCount;
                    bitPoolIndex += bitPos >> 3;
                    bitPos &= 7;
                }

                if (zero)
                {
                    do { pixelBuffer[pixel++] &= mask; } while (--count != 0);
                    zero = !zero;
                }
                else
                {
                    do
                    {
                        int k = GolombBitLengthTable[a, n];
                        int v;
                        int sign;

                        uint t = ReadUInt32(bitPool, bitPoolIndex) >> bitPos;
                        int bitCount;
                        int b;
                        if (t != 0)
                        {
                            b = LeadingZeroTable[t & (LeadingZeroTableSize - 1)];
                            bitCount = b;
                            while (b == 0)
                            {
                                bitCount += LeadingZeroTableBits;
                                bitPos += LeadingZeroTableBits;
                                bitPoolIndex += bitPos >> 3;
                                bitPos &= 7;
                                t = ReadUInt32(bitPool, bitPoolIndex) >> bitPos;
                                b = LeadingZeroTable[t & (LeadingZeroTableSize - 1)];
                                bitCount += b;
                            }
                            bitCount--;
                        }
                        else
                        {
                            bitPoolIndex += 5;
                            bitCount = bitPool[bitPoolIndex - 1];
                            bitPos = 0;
                            t = ReadUInt32(bitPool, bitPoolIndex);
                            b = 0;
                        }

                        v = (bitCount << k) + (int)((t >> b) & ((1u << k) - 1));
                        sign = (v & 1) - 1;
                        v >>= 1;
                        a += v;
                        uint value = (pixelBuffer[pixel] & mask) | (uint)((byte)((v ^ sign) + sign + 1) << offset);
                        pixelBuffer[pixel++] = value;

                        bitPos += b;
                        bitPos += k;
                        bitPoolIndex += bitPos >> 3;
                        bitPos &= 7;

                        if (--n < 0)
                        {
                            a >>= 1;
                            n = GolombNCount - 1;
                        }
                    } while (--count != 0);
                    zero = !zero;
                }
            }
        }

        private static void DecompressSlide(byte[] output, byte[] input, int inputOffset, int inputSize, byte[] text)
        {
            int outputPosition = 0;
            int textPosition = 0;
            uint flags = 0;
            int i = 0;

            while (i < inputSize)
            {
                flags >>= 1;
                if ((flags & 0x100) == 0)
                {
                    if (i >= inputSize)
                        break;
                    flags = (uint)(input[inputOffset + i] | 0xFF00);
                    i++;
                }

                if ((flags & 1) != 0)
                {
                    if (i + 1 >= inputSize)
                        throw new InvalidDataException("TLG6 LZSS 数据已被截断。");

                    int matchPosition = input[inputOffset + i] | ((input[inputOffset + i + 1] & 0x0F) << 8);
                    int matchLength = ((input[inputOffset + i + 1] & 0xF0) >> 4) + 3;
                    i += 2;

                    if (matchLength == 18)
                    {
                        if (i >= inputSize)
                            throw new InvalidDataException("TLG6 LZSS 数据已被截断。");
                        matchLength += input[inputOffset + i++];
                    }

                    while (matchLength-- > 0)
                    {
                        if (outputPosition >= output.Length)
                            throw new InvalidDataException("TLG6 解压数据超出预期尺寸。");
                        byte value = text[matchPosition];
                        output[outputPosition++] = value;
                        text[textPosition] = value;
                        matchPosition = (matchPosition + 1) & 0xFFF;
                        textPosition = (textPosition + 1) & 0xFFF;
                    }
                }
                else
                {
                    if (i >= inputSize)
                        break;
                    if (outputPosition >= output.Length)
                        throw new InvalidDataException("TLG6 解压数据超出预期尺寸。");
                    byte value = input[inputOffset + i++];
                    output[outputPosition++] = value;
                    text[textPosition] = value;
                    textPosition = (textPosition + 1) & 0xFFF;
                }
            }
        }

        private static uint ReadUInt32(byte[] data, int index)
        {
            return (uint)(data[index]
                | (data[index + 1] << 8)
                | (data[index + 2] << 16)
                | (data[index + 3] << 24));
        }

        private static byte[] CreateLzssText()
        {
            var text = new byte[4096];
            int p = 0;
            for (int i = 0; i < 32; i++)
            {
                for (int j = 0; j < 16; j++)
                {
                    text[p++] = (byte)i;
                    text[p++] = (byte)i;
                    text[p++] = (byte)i;
                    text[p++] = (byte)i;
                    text[p++] = (byte)j;
                    text[p++] = (byte)j;
                    text[p++] = (byte)j;
                    text[p++] = (byte)j;
                }
            }
            return text;
        }

        private static byte[] CreateLeadingZeroTable()
        {
            var table = new byte[LeadingZeroTableSize];
            for (int i = 1; i < table.Length; i++)
                table[i] = (byte)(BitOperations.TrailingZeroCount((uint)i) + 1);
            return table;
        }

        private static sbyte[,] CreateGolombTable()
        {
            var table = new sbyte[GolombNCount * 2 * 128, GolombNCount];
            for (int n = 0; n < GolombNCount; n++)
            {
                int a = 0;
                for (int i = 0; i < 9; i++)
                {
                    for (int j = 0; j < GolombCompressed[n, i]; j++)
                        table[a++, n] = (sbyte)i;
                }
                if (a != GolombNCount * 2 * 128)
                    throw new InvalidOperationException("TLG6 Golomb 表初始化失败。");
            }
            return table;
        }
    }
}
