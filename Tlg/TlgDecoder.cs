using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Yoshino_USC
{
    /// <summary>
    /// A decoded TLG image. Pixels are stored as non-premultiplied BGRA, which is
    /// the natural pixel layout of both TLG5 and TLG6.
    /// </summary>
    public sealed class TlgImage
    {
        public int Width { get; }
        public int Height { get; }
        public int ColorChannels { get; }
        public byte[] BgraPixels { get; }

        public TlgImage(int width, int height, int colorChannels, byte[] bgraPixels)
        {
            Width = width;
            Height = height;
            ColorChannels = colorChannels;
            BgraPixels = bgraPixels;
        }

        /// <summary>Creates a frozen WPF bitmap that can be used from any thread.</summary>
        public BitmapSource CreateBitmapSource()
        {
            var bitmap = BitmapSource.Create(
                Width, Height, 96, 96,
                PixelFormats.Bgra32, null,
                BgraPixels, Width * 4);
            bitmap.Freeze();
            return bitmap;
        }
    }

    public readonly record struct TlgInfo(int Width, int Height, int Colors, int Version);

    public static class TlgDecoder
    {
        private static readonly byte[] Tlg5Magic = { (byte)'T', (byte)'L', (byte)'G', (byte)'5', (byte)'.', (byte)'0', 0, (byte)'r', (byte)'a', (byte)'w', 0x1A };
        private static readonly byte[] Tlg6Magic = { (byte)'T', (byte)'L', (byte)'G', (byte)'6', (byte)'.', (byte)'0', 0, (byte)'r', (byte)'a', (byte)'w', 0x1A };
        private static readonly byte[] Tlg0Magic = { (byte)'T', (byte)'L', (byte)'G', (byte)'0', (byte)'.', (byte)'0', 0, (byte)'s', (byte)'d', (byte)'s', 0x1A };

        public static bool TryGetInfo(byte[] data, out TlgInfo info)
        {
            info = default;
            if (data == null || data.Length < 24)
                return false;

            int offset = StartsWith(data, 0, Tlg0Magic) ? 15 : 0;
            if (StartsWith(data, offset, Tlg5Magic))
            {
                if (data.Length < offset + 24)
                    return false;
                int width = ReadInt32(data, offset + 12);
                int height = ReadInt32(data, offset + 16);
                if (width <= 0 || height <= 0)
                    return false;
                info = new TlgInfo(width, height, data[offset + 11], 5);
                return true;
            }

            if (StartsWith(data, offset, Tlg6Magic))
            {
                if (data.Length < offset + 23)
                    return false;
                int width = ReadInt32(data, offset + 15);
                int height = ReadInt32(data, offset + 19);
                if (width <= 0 || height <= 0)
                    return false;
                info = new TlgInfo(width, height, data[offset + 11], 6);
                return true;
            }

            return false;
        }

        public static TlgImage Decode(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new InvalidDataException("没有指定 TLG 文件。");
            return Decode(File.ReadAllBytes(path));
        }

        public static TlgImage Decode(byte[] data)
        {
            if (data == null || data.Length < 24)
                throw new InvalidDataException("文件太小，不是有效的 TLG 图片。");

            try
            {
                int offset = 0;
                if (StartsWith(data, 0, Tlg0Magic))
                    offset = 15;

                if (StartsWith(data, offset, Tlg5Magic))
                    return Tlg5Decoder.Decode(data, offset);

                if (StartsWith(data, offset, Tlg6Magic))
                    return Tlg6Decoder.Decode(data, offset);

                throw new InvalidDataException("无法识别的 TLG 文件（仅支持 TLG5 和 TLG6）。");
            }
            catch (InvalidDataException)
            {
                throw;
            }
            catch (NotSupportedException)
            {
                throw;
            }
            catch (Exception ex) when (ex is IndexOutOfRangeException or OverflowException or ArgumentException)
            {
                throw new InvalidDataException("TLG 文件数据损坏，无法解码。", ex);
            }
        }

        private static bool StartsWith(byte[] data, int offset, byte[] signature)
        {
            if (offset < 0 || offset + signature.Length > data.Length)
                return false;
            for (int i = 0; i < signature.Length; i++)
            {
                if (data[offset + i] != signature[i])
                    return false;
            }
            return true;
        }

        internal static int ReadInt32(byte[] data, int offset)
        {
            if (offset < 0 || offset + 4 > data.Length)
                throw new InvalidDataException("TLG 文件已被截断。");
            return data[offset]
                 | (data[offset + 1] << 8)
                 | (data[offset + 2] << 16)
                 | (data[offset + 3] << 24);
        }

        internal static void ValidateDimensions(int width, int height, int colors)
        {
            if (colors != 3 && colors != 4)
                throw new InvalidDataException("TLG 图片颜色通道数无效。");
            if (width <= 0 || height <= 0)
                throw new InvalidDataException("TLG 图片尺寸无效。");
            if (width > 32768 || height > 32768)
                throw new InvalidDataException("TLG 图片尺寸超出支持范围。");
            if ((long)width * height * 4 > int.MaxValue)
                throw new InvalidDataException("TLG 图片过大，无法载入内存。");
        }
    }
}
