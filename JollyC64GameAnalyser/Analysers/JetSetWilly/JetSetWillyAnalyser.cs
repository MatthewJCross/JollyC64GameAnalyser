using System.Text;
using JollyC64GameAnalyser.Models.Games;

namespace JollyC64GameAnalyser.Analysers.JetSetWilly
{
    public sealed class JetSetWillyAnalyser : IGameAnalyser
    {
        public string Name => "Jet Set Willy (experimental C64 format)";

        public bool Detect(byte[] memory) => TryDecode(memory, 0x9807, memory.Length - 1, out var room, out _) && room!.Name == "THE BATHROOM";

        public IReadOnlyList<GameRoom> Extract(byte[] memory, int start, int end, out string report)
        {
            if (memory.Length != 65536 || start < 0 || end >= memory.Length || start > end)
                throw new ArgumentException("Invalid memory or scan range.");

            var rooms = new List<GameRoom>();
            int p = start;
            while (p <= end)
            {
                if (!TryDecode(memory, p, end, out var room, out var reason))
                {
                    report = $"{rooms.Count} candidate rooms; stopped at ${p:X4}: {reason}";
                    return rooms;
                }

                rooms.Add(room!);
                p = room!.NextAddress;
            }

            report = $"{rooms.Count} candidate rooms; range exhausted.";
            return rooms;
        }

        public static bool TryDecode(byte[] memory, int start, int end, out GameRoom? room, out string reason)
        {
            room = null;
            reason = "Truncated record";
            if (start < 0 || end >= memory.Length || start > end)
                return false;

            var raw = new byte[256];
            int p = start, n = 0;
            while (n < raw.Length)
            {
                if (p > end)
                    return false;

                byte value = memory[p++];
                int count = 1;
                if (value is 0xBF or 0xCF)
                {
                    bool repeated = value == 0xCF;
                    if (p > end)
                        return false;

                    count = memory[p++];
                    if (repeated && p > end)
                        return false;

                    value = repeated ? memory[p++] : (byte)0;
                    if (count == 0)
                    {
                        reason = "Zero run length (unverified encoding)";
                        return false;
                    }
                }

                if (count > raw.Length - n)
                {
                    reason = "Run exceeds 256-byte record";
                    return false;
                }

                Array.Fill(raw, value, n, count);
                n += count;
            }

            if (raw.Take(32).Any(b => b < 32 || b > 126))
            {
                reason = "Non-printable room name";
                return false;
            }

            string name = Encoding.ASCII.GetString(raw, 0, 32).Trim();
            if (!name.Any(char.IsLetter))
            {
                reason = "No room name";
                return false;
            }

            int[][] tiles = Enumerable.Range(0, 16).Select(y => Enumerable.Range(0, 32).Select(x => (raw[32 + y * 8 + x / 4] >> (6 - 2 * (x % 4))) & 3).ToArray()).ToArray();
            room = new(name, start, p, tiles, Convert.ToHexString(raw.AsSpan(160)), raw.Skip(220).Take(4).Select(b => (int)b).ToArray(), Convert.ToHexString(raw));
            reason = "";
            return true;
        }
    }
}
