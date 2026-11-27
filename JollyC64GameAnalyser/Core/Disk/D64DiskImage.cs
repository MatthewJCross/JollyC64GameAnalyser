using System.IO;
using JollyC64GameAnalyser.Models.Disk;

namespace JollyC64GameAnalyser.Core.Disk
{
    public sealed class D64DiskImage(byte[] bytes) : JollyC64GameAnalyser.Core.Media.IProgramContainer
    {
        int Tracks => bytes.Length switch { 174848 or 175531 => 35, 196608 or 197376 => 40, 205312 or 206114 => 42, _ => throw new InvalidDataException("Unsupported D64 size") };
        static int Sectors(int t) => t <= 17 ? 21 : t <= 24 ? 19 : t <= 30 ? 18 : 17;
        int Offset(int t, int s)
        {
            if (t < 1 || t > Tracks || s < 0 || s >= Sectors(t)) 
                throw new InvalidDataException("Invalid sector");

            return (Enumerable.Range(1, t - 1).Sum(Sectors) + s) * 256;
        }

        public List<DiskEntry> Directory()
        {
            var list = new List<DiskEntry>();
            var seen = new HashSet<int>();
            int t = 18, s = 1;
            while (t != 0)
            {
                int p = Offset(t, s);
                if (!seen.Add(p))
                    throw new InvalidDataException("Directory loop");

                for (int i = 0; i < 8; i++)
                {
                    int a = p + i * 32;
                    int type = bytes[a + 2] & 7;
                    if (type == 0) 
                        continue;

                    string name = new string(bytes.Skip(a + 5).Take(16).Select(b => b == 160 ? ' ' : (char)b).ToArray()).TrimEnd();
                    list.Add(new(name, bytes[a + 3], bytes[a + 4], bytes[a + 30] + 256 * bytes[a + 31], type));
                }
                t = bytes[p];
                s = bytes[p + 1];
            }

            return list;
        }

        public byte[] Extract(DiskEntry e)
        {
            if (e.Type != 2) throw new InvalidDataException("Select a PRG");
            var result = new List<byte>();
            var seen = new HashSet<int>();
            int t = e.Track, s = e.Sector;
            while (t != 0)
            {
                int p = Offset(t, s);
                if (!seen.Add(p)) 
                    throw new InvalidDataException("File chain loop");

                t = bytes[p];
                s = bytes[p + 1];
                int count = t == 0 ? s - 1 : 254;
                if (count < 0 || count > 254) 
                    throw new InvalidDataException("Invalid final sector");

                result.AddRange(bytes.AsSpan(p + 2, count).ToArray());
            }

            return result.ToArray();
        }
    }
}