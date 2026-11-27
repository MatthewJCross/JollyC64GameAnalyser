namespace JollyC64GameAnalyser.Core.Analysis
{
    public sealed record AssetCandidate(int Address, int Length, string Kind, string Detail) { public string Location => $"${Address:X4}"; }
    public static class AssetDiscovery
    {
        public static List<AssetCandidate> Scan(byte[] memory, int start, int end)
        {
            if (start < 0 || end >= memory.Length || start > end)
                throw new ArgumentException("Invalid range.");

            var result = new List<AssetCandidate>();
            for (int a = (start + 63) & ~63; a + 63 <= end; a += 64)
            {
                var data = memory.AsSpan(a, 63);
                int nonzero = 0, transitions = 0;
                for (int i = 0; i < 63; i++)
                {
                    if (data[i] != 0)
                        nonzero++;

                    if (i >= 3 && data[i] != data[i - 3])
                        transitions++;
                }

                if (nonzero >= 8 && nonzero <= 60 && transitions >= 5 && memory[a + 63] == 0)
                    result.Add(new(a, 64, "Sprite candidate", "Aligned 63-byte pattern with zero padding; heuristic"));
            }

            for (int a = (start + 2047) & ~2047; a + 2047 <= end; a += 2048)
            {
                int varied = 0;
                for (int i = 0; i < 256; i++)
                {
                    var glyph = memory.AsSpan(a + i * 8, 8);
                    bool different = false;
                    for (int j = 1; j < 8; j++)
                        different |= glyph[j] != glyph[0];

                    if (different)
                        varied++;
                }

                if (varied >= 32)
                    result.Add(new(a, 2048, "Character set candidate", $"{varied} nonuniform glyphs; heuristic"));
            }

            for (int a = start; a <= end;)
            {
                int b = a + 1;
                while (b <= end && memory[b] == memory[a])
                    b++;

                if (b - a >= 8)
                    result.Add(new(a, b - a, "Repeated bytes", $"${memory[a]:X2} repeated; possible padding or run"));

                a = b;
            }

            for (int a = start; a + 255 <= end; a += 256)
            {
                var counts = new int[256];
                for (int i = 0; i < 256; i++)
                    counts[memory[a + i]]++;

                double entropy = counts.Where(n => n > 0).Sum(n => -n / 256.0 * Math.Log2(n / 256.0));
                if (entropy >= 7.1)
                    result.Add(new(a, 256, "High entropy candidate", $"{entropy:F2} bits/byte; possibly compressed or dense data"));
            }

            return result.OrderBy(x => x.Address).ToList();
        }

        public static int[][] Tiles(byte[] memory, int start, int width, int height, int stride, int bits, bool lowFirst)
        {
            if (width < 1 || height < 1 || width > 256 || height > 256 || bits is not (1 or 2 or 4 or 8))
                throw new ArgumentException("Invalid tile dimensions or bit depth.");

            int rowBytes = (width * bits + 7) / 8;
            if (stride < rowBytes || start < 0 || start + (long)(height - 1) * stride + rowBytes > memory.Length)
                throw new ArgumentException("Tile map exceeds memory or stride too small.");

            return Enumerable.Range(0, height).Select(y => Enumerable.Range(0, width).Select(x => { int shift = lowFirst ? (x * bits) % 8 : 8 - bits - (x * bits) % 8; return (memory[start + y * stride + x * bits / 8] >> shift) & ((1 << bits) - 1); }).ToArray()).ToArray();
        }

        public static byte[] DecodeRuns(byte[] memory, int start, int length, byte marker, int limit)
        {
            if (start < 0 || length < 0 || start + (long)length > memory.Length || limit < 1 || limit > 1048576)
                throw new ArgumentException("Invalid RLE range or limit.");

            var output = new List<byte>();
            int end = start + length;
            for (int i = start; i < end;)
            {
                byte b = memory[i++];
                int n = 1;
                if (b == marker)
                {
                    if (i + 1 >= end)
                        throw new ArgumentException("Truncated RLE run.");

                    n = memory[i++];
                    b = memory[i++];
                    if (n == 0)
                        throw new ArgumentException("Zero run count.");
                }

                if (output.Count + n > limit)
                    throw new ArgumentException("Output limit exceeded.");

                for (int j = 0; j < n; j++)
                    output.Add(b);
            }

            return output.ToArray();
        }
    }
}
