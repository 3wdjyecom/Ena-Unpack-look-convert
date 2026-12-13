using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Yoshino_USC
{
    /// <summary>
    /// Minimal PSB reader for Yuzusoft-style PIMG files. PSB is the binary
    /// object container used by KiriKiri for PIMG/PSB assets.
    /// </summary>
    internal sealed class PsbFile
    {
        private const int HeaderSize = 40;

        private readonly byte[] _data;
        private readonly int[] _str1;
        private readonly int[] _str2;
        private readonly int[] _str3;
        private readonly int[] _strings;
        private readonly int[] _chunkOffsets;
        private readonly int[] _chunkLengths;
        private readonly int _stringsDataOffset;
        private readonly int _chunkDataOffset;
        private readonly int _entriesOffset;

        public PsbFile(byte[] data)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));
            if (data.Length < HeaderSize ||
                data[0] != (byte)'P' || data[1] != (byte)'S' || data[2] != (byte)'B' || data[3] != 0)
                throw new InvalidDataException("不是有效的 PSB/PIMG 文件。");

            ushort version = ReadUInt16(4);
            if (version < 2)
                throw new NotSupportedException(
                    $"当前只支持 PSB v2 及以上名称表格式；此文件是 PSB v{version}。PSB v1 使用不同的名称表与对象布局。");

            ushort encrypt = ReadUInt16(6);
            if (encrypt != 0)
                throw new NotSupportedException("这个 PIMG 使用了加密，当前版本暂不支持。");

            int namesOffset = ReadInt32(12);
            int stringsOffset = ReadInt32(16);
            _stringsDataOffset = ReadInt32(20);
            int chunkOffsetsOffset = ReadInt32(24);
            int chunkLengthsOffset = ReadInt32(28);
            _chunkDataOffset = ReadInt32(32);
            _entriesOffset = ReadInt32(36);

            _strings = ReadArray(stringsOffset);
            _chunkOffsets = ReadArray(chunkOffsetsOffset);
            _chunkLengths = ReadArray(chunkLengthsOffset);

            // The name table is three consecutive arrays.  Read them from the
            // same starting point so their positions do not depend on a helper.
            int p = namesOffset;
            _str1 = ReadArrayAt(p, out p);
            _str2 = ReadArrayAt(p, out p);
            _str3 = ReadArrayAt(p, out p);

            if (_chunkOffsets.Length != _chunkLengths.Length)
                throw new InvalidDataException("PIMG 资源表长度不一致。");
        }

        public PsbValue ParseRoot()
        {
            int position = _entriesOffset;
            return ReadValue(ref position, 0);
        }

        public byte[] GetResource(int index)
        {
            if (index < 0 || index >= _chunkOffsets.Length)
                throw new InvalidDataException("PIMG 资源索引超出范围。");

            long offset = (long)_chunkDataOffset + _chunkOffsets[index];
            int length = _chunkLengths[index];
            if (offset < 0 || length < 0 || offset + length > _data.Length)
                throw new InvalidDataException("PIMG 资源数据已被截断。");

            var result = new byte[length];
            Buffer.BlockCopy(_data, (int)offset, result, 0, length);
            return result;
        }

        private PsbValue ReadValue(ref int position, int depth)
        {
            if (depth > 64)
                throw new InvalidDataException("PIMG 对象嵌套过深。");
            if (position < 0 || position >= _data.Length)
                throw new InvalidDataException("PIMG 数据已被截断。");

            byte type = _data[position++];
            switch (type)
            {
                case 0x01:
                    return PsbValue.Null;
                case 0x02:
                    return PsbValue.FromBoolean(false);
                case 0x03:
                    return PsbValue.FromBoolean(true);

                case 0x04:
                case 0x05:
                case 0x06:
                case 0x07:
                case 0x08:
                case 0x09:
                case 0x0A:
                case 0x0B:
                case 0x0C:
                    return PsbValue.FromInteger(ReadNumber(type, ref position));

                case 0x0D:
                case 0x0E:
                case 0x0F:
                case 0x10:
                case 0x11:
                case 0x12:
                case 0x13:
                case 0x14:
                    position--;
                    return PsbValue.FromArray(ReadArrayAt(position, out position));

                case 0x15:
                case 0x16:
                case 0x17:
                case 0x18:
                    position--;
                    return PsbValue.FromString(ReadStringValue(ref position));

                case 0x19:
                case 0x1A:
                case 0x1B:
                case 0x1C:
                    return PsbValue.FromResource(ReadChunkIndex(type, ref position));

                case 0x1D:
                    return PsbValue.FromDouble(0.0);
                case 0x1E:
                    return PsbValue.FromDouble(ReadSingle(ref position));
                case 0x1F:
                    return PsbValue.FromDouble(ReadDouble(ref position));

                case 0x20:
                    return ReadCollection(ref position, depth);
                case 0x21:
                    return ReadObjects(ref position, depth);
                default:
                    throw new InvalidDataException($"PIMG 包含未知的数据类型 0x{type:X2}。");
            }
        }

        private PsbValue ReadCollection(ref int position, int depth)
        {
            int[] offsets = ReadArrayAt(position, out int basePosition);
            var items = new List<PsbValue>(offsets.Length);
            foreach (int offset in offsets)
            {
                int child = checked(basePosition + offset);
                items.Add(ReadValue(ref child, depth + 1));
            }
            return PsbValue.FromCollection(items);
        }

        private PsbValue ReadObjects(ref int position, int depth)
        {
            int[] names = ReadArrayAt(position, out int afterNames);
            int[] offsets = ReadArrayAt(afterNames, out int basePosition);
            var items = new Dictionary<string, PsbValue>(StringComparer.Ordinal);
            for (int i = 0; i < names.Length && i < offsets.Length; i++)
            {
                string name = GetName(names[i]);
                int child = checked(basePosition + offsets[i]);
                items[name] = ReadValue(ref child, depth + 1);
            }
            position = basePosition;
            return PsbValue.FromObjects(items);
        }

        private int[] ReadArray(int offset)
        {
            return ReadArrayAt(offset, out _);
        }

        private int[] ReadArrayAt(int offset, out int end)
        {
            if (offset < 0 || offset >= _data.Length)
                throw new InvalidDataException("PIMG 数组偏移无效。");

            byte type = _data[offset];
            int countBytes = type - 0x0C;
            if (countBytes < 1 || countBytes > 8)
                throw new InvalidDataException("PIMG 数组类型无效。");

            int position = offset + 1;
            long count = ReadUnsigned(position, countBytes);
            position += countBytes;
            if (count < 0 || count > 10_000_000)
                throw new InvalidDataException("PIMG 数组长度异常。");

            int entryLengthByte = _data[position++];
            int entryLength = entryLengthByte - 0x0C;
            if (entryLength < 1 || entryLength > 8)
                throw new InvalidDataException("PIMG 数组元素长度无效。");
            if (count > (_data.Length - position) / entryLength)
                throw new InvalidDataException("PIMG 数组数据已被截断。");

            var values = new int[(int)count];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = (int)ReadUnsigned(position, entryLength);
                position += entryLength;
            }
            end = position;
            return values;
        }

        private long ReadNumber(byte type, ref int position)
        {
            if (type < 0x04 || type > 0x0C)
                throw new InvalidDataException("PIMG 数值类型无效。");

            int length = type - 4;
            if (length == 0)
                return 0;

            long value = ReadUnsigned(position, length);
            position += length;
            if (length < 8 && (value & (1L << (length * 8 - 1))) != 0)
                value |= -1L << (length * 8);
            return value;
        }

        private string ReadStringValue(ref int position)
        {
            if (position < 0 || position >= _data.Length)
                throw new InvalidDataException("PIMG 字符串数据已被截断。");

            byte type = _data[position++];
            int indexBytes = type - 0x14;
            if (indexBytes < 1 || indexBytes > 4)
                throw new InvalidDataException("PIMG 字符串类型无效。");

            int index = (int)ReadUnsigned(position, indexBytes);
            position += indexBytes;
            if (index < 0 || index >= _strings.Length)
                throw new InvalidDataException("PIMG 字符串索引超出范围。");

            int absolute = _stringsDataOffset + _strings[index];
            if (absolute < 0 || absolute >= _data.Length)
                throw new InvalidDataException("PIMG 字符串偏移无效。");

            int end = Array.IndexOf(_data, (byte)0, absolute);
            if (end < 0)
                end = _data.Length;
            return Encoding.UTF8.GetString(_data, absolute, end - absolute);
        }

        private int ReadChunkIndex(byte type, ref int position)
        {
            int bytes = type - 0x18;
            if (bytes < 1 || bytes > 4)
                throw new InvalidDataException("PIMG 资源索引类型无效。");
            int index = (int)ReadUnsigned(position, bytes);
            position += bytes;
            return index;
        }

        private string GetName(int index)
        {
            if (index < 0 || index >= _str3.Length)
                throw new InvalidDataException("PIMG 名称索引超出范围。");

            // PSB's name tables encode UTF-8 bytes in a prefix/delta trie.
            // Walking from the leaf toward the root yields the encoded bytes
            // in reverse order; these are not Unicode code points.  Building a
            // StringBuilder by casting each byte to char makes Japanese names
            // mojibake (e.g. SD001 source keys), which then breaks MTN texture
            // lookups and any asset whose filenames use non-ASCII characters.
            var bytes = new List<byte>();
            int a = _str3[index];
            if (a < 0 || a >= _str2.Length)
                throw new InvalidDataException("PIMG 名称表损坏。");

            int b = _str2[a];
            int guard = 0;
            while (true)
            {
                if (++guard > 4096 || b < 0 || b >= _str2.Length)
                    throw new InvalidDataException("PIMG 名称表损坏。");

                int c = _str2[b];
                if (c < 0 || c >= _str1.Length)
                    throw new InvalidDataException("PIMG 名称表损坏。");

                int d = _str1[c];
                int value = b - d;
                if (value < 0 || value > byte.MaxValue)
                    throw new InvalidDataException("PIMG 名称字节值无效。");
                b = c;
                bytes.Add((byte)value);
                if (b == 0)
                    break;
            }

            bytes.Reverse();
            return Encoding.UTF8.GetString(bytes.ToArray());
        }

        private long ReadUnsigned(int offset, int count)
        {
            if (count < 0 || count > 8 || offset < 0 || offset + count > _data.Length)
                throw new InvalidDataException("PIMG 数据已被截断。");

            long value = 0;
            for (int i = 0; i < count; i++)
                value |= (long)_data[offset + i] << (i * 8);
            return value;
        }

        private float ReadSingle(ref int position)
        {
            if (position + 4 > _data.Length)
                throw new InvalidDataException("PIMG 浮点数据已被截断。");
            float value = BitConverter.ToSingle(_data, position);
            position += 4;
            return value;
        }

        private double ReadDouble(ref int position)
        {
            if (position + 8 > _data.Length)
                throw new InvalidDataException("PIMG 浮点数据已被截断。");
            double value = BitConverter.ToDouble(_data, position);
            position += 8;
            return value;
        }

        private ushort ReadUInt16(int offset)
        {
            if (offset < 0 || offset + 2 > _data.Length)
                throw new InvalidDataException("PIMG 文件头已被截断。");
            return (ushort)(_data[offset] | (_data[offset + 1] << 8));
        }

        private int ReadInt32(int offset)
        {
            if (offset < 0 || offset + 4 > _data.Length)
                throw new InvalidDataException("PIMG 文件头已被截断。");
            return _data[offset]
                 | (_data[offset + 1] << 8)
                 | (_data[offset + 2] << 16)
                 | (_data[offset + 3] << 24);
        }
    }

    internal enum PsbKind
    {
        Null,
        Boolean,
        Integer,
        Double,
        Array,
        String,
        Resource,
        Collection,
        Objects
    }

    internal sealed class PsbValue
    {
        public static readonly PsbValue Null = new PsbValue(PsbKind.Null, null);

        public PsbKind Kind { get; }
        public object? Value { get; }
        public IReadOnlyDictionary<string, PsbValue>? Items => Value as IReadOnlyDictionary<string, PsbValue>;
        public IReadOnlyList<PsbValue>? Collection => Value as IReadOnlyList<PsbValue>;

        private PsbValue(PsbKind kind, object? value)
        {
            Kind = kind;
            Value = value;
        }

        public static PsbValue FromBoolean(bool value) => new PsbValue(PsbKind.Boolean, value);
        public static PsbValue FromInteger(long value) => new PsbValue(PsbKind.Integer, value);
        public static PsbValue FromDouble(double value) => new PsbValue(PsbKind.Double, value);
        public static PsbValue FromArray(int[] value) => new PsbValue(PsbKind.Array, value);
        public static PsbValue FromString(string value) => new PsbValue(PsbKind.String, value);
        public static PsbValue FromResource(int index) => new PsbValue(PsbKind.Resource, index);
        public static PsbValue FromCollection(List<PsbValue> value) => new PsbValue(PsbKind.Collection, value);
        public static PsbValue FromObjects(Dictionary<string, PsbValue> value) => new PsbValue(PsbKind.Objects, value);

        public bool TryGet(string name, out PsbValue value)
        {
            if (Items != null && Items.TryGetValue(name, out PsbValue? found))
            {
                value = found;
                return true;
            }
            value = Null;
            return false;
        }

        public long AsInteger()
        {
            return Kind switch
            {
                PsbKind.Integer => (long)(Value ?? 0L),
                PsbKind.Double => (long)Math.Round((double)(Value ?? 0.0)),
                PsbKind.Boolean => (bool)(Value ?? false) ? 1 : 0,
                _ => 0
            };
        }

        public string AsString()
        {
            return Kind == PsbKind.String ? (string)(Value ?? string.Empty) : string.Empty;
        }
    }
}
