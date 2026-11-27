using System.IO;
using JollyC64GameAnalyser.Core.Media;
using JollyC64GameAnalyser.Models.Disk;

namespace JollyC64GameAnalyser.Core.Disk
{
    public sealed class ExtendedDisk : IProgramContainer
    {
        private readonly byte[] bytes;
        private readonly bool d81;

        public ExtendedDisk(byte[] bytes, bool d81)
        {
            this.bytes = bytes;
            this.d81 = d81;
            if (d81 ? bytes.Length is not (819200 or 822400) : bytes.Length is not (349696 or 351062)) 
                throw new InvalidDataException("Invalid disk size.");
        }

        private int Sectors(int t)
        {
            if (d81) 
                return 40;

            t = (t - 1) % 35 + 1;
            return t <= 17 ? 21 : t <= 24 ? 19 : t <= 30 ? 18 : 17;
        }

        private int Offset(int t, int s)
        {
            if (t < 1 || t > (d81 ? 80 : 70) || s < 0 || s >= Sectors(t)) 
                throw new InvalidDataException("Invalid sector.");

            return (Enumerable.Range(1, t - 1).Sum(Sectors) + s) * 256;
        }

        public List<DiskEntry> Directory()
        {
            var result = new List<DiskEntry>();
            var seen = new HashSet<int>();
            int t = d81 ? 40 : 18, s = d81 ? 3 : 1;
            while (t != 0)
            {
                int p = Offset(t, s);
                if (!seen.Add(p))
                    throw new InvalidDataException("Directory loop.");

                for (int i = 0; i < 8; i++)
                {
                    int a = p + i * 32, type = bytes[a + 2] & 7;
                    if (type == 0) 
                        continue;

                    string name = new string(bytes.Skip(a + 5).Take(16).Select(v => v == 160 ? ' ' : (char)v).ToArray()).TrimEnd();
                    result.Add(new(name, bytes[a + 3], bytes[a + 4], bytes[a + 30] + 256 * bytes[a + 31], type));
                }

                t = bytes[p];
                s = bytes[p + 1];
            }

            return result;
        }

        public byte[] Extract(DiskEntry e)
        {
            if (e.Type != 2) throw new InvalidDataException("Select a PRG.");
            var result = new List<byte>();
            var seen = new HashSet<int>();
            int t = e.Track, s = e.Sector;
            while (t != 0)
            {
                int p = Offset(t, s);
                if (!seen.Add(p)) 
                    throw new InvalidDataException("File chain loop.");
                t = bytes[p];
                s = bytes[p + 1];
                int n = t == 0 ? s - 1 : 254;
                if (n < 0 || n > 254)
                    throw new InvalidDataException("Invalid final sector.");

                result.AddRange(bytes.AsSpan(p + 2, n).ToArray());
            }

            return result.ToArray();
        }
    }
}