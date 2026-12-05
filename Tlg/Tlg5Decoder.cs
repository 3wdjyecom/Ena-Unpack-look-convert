using System;
using System.IO;

namespace Yoshino_USC
{
    /// <summary>
    /// Decoder for the TLG5 flavour used by the KiriKiri engine.
    /// The lossless prediction / colour-composition steps follow the original
    /// TVP implementation by W.Dee.
    /// </summary>
    internal static class Tlg5Decoder
    {
        private const int HeaderSize = 24; // magic + colors + width + height + block height

        public static TlgImage Decode(byte[] data, int baseOffset)
        {
            int colors = data[baseOffset + 11];
            int width = TlgDecoder.ReadInt32(data, baseOffset + 12);
            int height = TlgDecoder.ReadInt32(data, baseOffset + 16);
            int blockHeight = TlgDecoder.ReadInt32(data, baseOffset + 20);

            TlgDecoder.ValidateDimensions(width, height, colors);
            if (blockHeight <= 0 || blockHeight > 32768)
                throw new InvalidDataException("TLG5 分块高度无效。");

            long blockPixelsLong = (long)blockHeight * width;
            if (blockPixelsLong + 16 > int.MaxValue)
                throw new InvalidDataException("TLG5 分块尺寸过大。");
            int blockPixels = (int)blockPixelsLong;

            int blockCount = (height - 1) / blockHeight + 1;
            long dataOffsetLong = (long)baseOffset + HeaderSize + (long)blockCount * 4;
            if (dataOffsetLong < 0 || dataOffsetLong > data.Length)
                throw new InvalidDataException("TLG5 文件已被截断。");
            int dataOffset = (int)dataOffsetLong;

            int stride = width * 4;
            byte[] bgra = new byte[(long)height * stride];

            byte[] text = new byte[4096];
            int textPosition = 0;
            int position = dataOffset;

            byte[][] channelBuffers = new byte[colors][];

            for (int y = 0; y < height; y += blockHeight)
            {
                int lines = Math.Min(blockHeight, height - y);

                for (int c = 0; c < colors; c++)
                {
                    if (position + 5 > data.Length)
                        throw new InvalidDataException("TLG5 数据块已被截断。");

                    byte mark = data[position++];
                    int size = TlgDecoder.ReadInt32(data, position);
                    position += 4;

                    if (size < 0 || position + size > data.Length)
                        throw new InvalidDataException("TLG5 数据块长度无效。");

                    if (mark == 0)
                    {
                        var output = new byte[blockPixels + 16];
                        textPosition = Decompress(output, data, position, size, text, textPosition, out int written);
                        if (written < lines * width)
                            throw new InvalidDataException("TLG5 压缩数据不足。");
                        channelBuffers[c] = output;
                    }
                    else
                    {
                        if (size < lines * width)
                            throw new InvalidDataException("TLG5 原始数据不足。");
                        var output = new byte[size];
                        Buffer.BlockCopy(data, position, output, 0, size);
                        channelBuffers[c] = output;
                    }

                    position += size;
                }

                int sourcePosition = 0;
                for (int line = 0; line < lines; line++)
                {
                    int current = (y + line) * stride;
                    if (y + line == 0)
                    {
                        ComposeFirstLine(bgra, current, channelBuffers, sourcePosition, width, colors, stride);
                    }
                    else
                    {
                        ComposeLine(bgra, current, current - stride, channelBuffers, sourcePosition, width, colors, stride);
                    }
                    sourcePosition += width;
                }
            }

            return new TlgImage(width, height, colors, bgra);
        }

        private static void ComposeFirstLine(
            byte[] output, int current, byte[][] channels, int source, int width, int colors, int stride)
        {
            int pb = 0, pg = 0, pr = 0, pa = 0;
            for (int x = 0; x < width; x++)
            {
                int blue = channels[0][source + x];
                int green = channels[1][source + x];
                int red = channels[2][source + x];

                int b = (blue + green) & 0xFF;
                int r = (red + green) & 0xFF;
                pb = (pb + b) & 0xFF;
                pg = (pg + green) & 0xFF;
                pr = (pr + r) & 0xFF;

                output[current] = (byte)pb;
                output[current + 1] = (byte)pg;
                output[current + 2] = (byte)pr;
                if (colors == 4)
                {
                    pa = (pa + channels[3][source + x]) & 0xFF;
                    output[current + 3] = (byte)pa;
                }
                else
                {
                    output[current + 3] = 0xFF;
                }
                current += 4;
            }
        }

        private static void ComposeLine(
            byte[] output, int current, int upper, byte[][] channels, int source, int width, int colors, int stride)
        {
            int pb = 0, pg = 0, pr = 0, pa = 0;
            for (int x = 0; x < width; x++)
            {
                int blue = channels[0][source + x];
                int green = channels[1][source + x];
                int red = channels[2][source + x];

                int b = (blue + green) & 0xFF;
                int r = (red + green) & 0xFF;
                pb = (pb + b) & 0xFF;
                pg = (pg + green) & 0xFF;
                pr = (pr + r) & 0xFF;

                output[current] = (byte)((pb + output[upper]) & 0xFF);
                output[current + 1] = (byte)((pg + output[upper + 1]) & 0xFF);
                output[current + 2] = (byte)((pr + output[upper + 2]) & 0xFF);
                if (colors == 4)
                {
                    pa = (pa + channels[3][source + x]) & 0xFF;
                    output[current + 3] = (byte)((pa + output[upper + 3]) & 0xFF);
                }
                else
                {
                    output[current + 3] = 0xFF;
                }

                current += 4;
                upper += 4;
            }
        }

        /// <summary>
        /// TLG5's LZSS variant with a 4096-byte sliding window. The window and
        /// write position are carried across blocks and colour channels, just
        /// like the reference implementation.
        /// </summary>
        private static int Decompress(
            byte[] output, byte[] input, int inputOffset, int inputSize,
            byte[] text, int initialTextPosition, out int written)
        {
            int outputPosition = 0;
            int textPosition = initialTextPosition;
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
                        throw new InvalidDataException("TLG5 LZSS 数据已被截断。");

                    int matchPosition = input[inputOffset + i] | ((input[inputOffset + i + 1] & 0x0F) << 8);
                    int matchLength = ((input[inputOffset + i + 1] & 0xF0) >> 4) + 3;
                    i += 2;

                    if (matchLength == 18)
                    {
                        if (i >= inputSize)
                            throw new InvalidDataException("TLG5 LZSS 数据已被截断。");
                        matchLength += input[inputOffset + i++];
                    }

                    while (matchLength-- > 0)
                    {
                        if (outputPosition >= output.Length)
                            throw new InvalidDataException("TLG5 解压数据超出预期尺寸。");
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
                        throw new InvalidDataException("TLG5 解压数据超出预期尺寸。");
                    byte value = input[inputOffset + i++];
                    output[outputPosition++] = value;
                    text[textPosition] = value;
                    textPosition = (textPosition + 1) & 0xFFF;
                }
            }

            written = outputPosition;
            return textPosition;
        }
    }
}
