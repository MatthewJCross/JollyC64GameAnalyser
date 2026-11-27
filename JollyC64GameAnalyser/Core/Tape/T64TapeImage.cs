using System.IO;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using JollyC64GameAnalyser.Core.Media;
using JollyC64GameAnalyser.Models.Disk;

namespace JollyC64GameAnalyser.Core.Tape
{
    public sealed class T64TapeImage : IProgramContainer
    {
        private readonly byte[] _bytes;
        private readonly int _slots;

        public T64TapeImage(byte[] bytes)
        {
            _bytes = bytes;
            if (bytes.Length < 64 || !Encoding.ASCII.GetString(bytes, 0, 32).StartsWith("C64", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid T64 header.");

            _slots = Word(34);
            if (_slots > (bytes.Length - 64) / 32 || Word(36) > _slots)
                throw new InvalidDataException("Invalid T64 directory size.");
        }

        private int Word(int p) => BinaryPrimitives.ReadUInt16LittleEndian(_bytes.AsSpan(p, 2));

        private uint Offset(int p) => BinaryPrimitives.ReadUInt32LittleEndian(_bytes.AsSpan(p + 8, 4));

        private int PayloadLength(int p)
        {
            int start = Word(p + 2);
            int end = Word(p + 4);
            if (end == 0)
                end = 65536;

            int declared = end - start;
            uint offset = Offset(p);
            if (declared <= 0 || offset < 64 + _slots * 32 || offset >= _bytes.Length)
                throw new InvalidDataException("Invalid T64 payload range.");

            long boundary = _bytes.Length;
            for (int i = 0; i < _slots; i++)
            {
                int q = 64 + i * 32;
                if (q == p || _bytes[q] == 0)
                    continue;

                uint next = Offset(q);
                if (next == offset)
                    throw new InvalidDataException("Duplicate T64 payload offsets.");
                if (next > offset && next < boundary)
                    boundary = next;
            }

            int length = (int)Math.Min(declared, boundary - offset);
            if (length <= 0)
                throw new InvalidDataException("Empty T64 payload.");
            return length;
        }

        public List<DiskEntry> Directory()
        {
            var entries = new List<DiskEntry>();
            for (int i = 0; i < _slots; i++)
            {
                int p = 64 + i * 32;
                if (_bytes[p] == 0)
                    continue;

                string name = Encoding.ASCII.GetString(_bytes, p + 16, 16).TrimEnd(' ', '\0', '?');
                int size = Word(p + 4) - Word(p + 2);
                if (_bytes[p] == 1)
                {
                    try
                    {
                        size = PayloadLength(p);
                    }
                    catch (InvalidDataException)
                    {
                        // Keep invalid entries visible; extraction reports the error.
                    }
                }
                entries.Add(new(name, i, 0, Math.Max(0, (size + 253) / 254), _bytes[p] == 1 ? 2 : 0));
            }
            return entries;
        }

        public byte[] Extract(DiskEntry entry)
        {
            if (entry.Track < 0 || entry.Track >= _slots)
                throw new InvalidDataException("Invalid tape entry.");

            int p = 64 + entry.Track * 32;
            if (_bytes[p] != 1)
                throw new InvalidDataException("Unsupported T64 entry type.");

            int start = Word(p + 2);
            int end = Word(p + 4);
            int declared = (end == 0 ? 65536 : end) - start;
            int length = PayloadLength(p);
            if (length != declared)
                Trace.TraceWarning($"T64 entry '{entry.Name}': declared {declared} bytes, recovered {length} bytes. Data may be incomplete.");

            var result = new byte[length + 2];
            BinaryPrimitives.WriteUInt16LittleEndian(result, (ushort)start);
            Array.Copy(_bytes, (int)Offset(p), result, 2, length);
            return result;
        }
    }
}
