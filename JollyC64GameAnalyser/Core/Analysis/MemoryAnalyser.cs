using JollyC64GameAnalyser.Core.CPU;
using JollyC64GameAnalyser.Core.Disassembly;
using JollyC64GameAnalyser.Models.Analysis;

namespace JollyC64GameAnalyser.Core.Analysis
{
    public static class MemoryAnalyser
    {
        public static byte?[] Pattern(string query, string mode)
        {
            if (string.IsNullOrWhiteSpace(query))
                throw new FormatException("Enter a search pattern.");

            if (mode == "Hex")
                return query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(s => s is "?" or "??" ? (byte?)null : s.Length == 2 ? Convert.ToByte(s, 16) : throw new FormatException("Use two hex digits or ?? per byte.")).ToArray();

            return query.Select(c => { if (c < 32 || c > 126) throw new FormatException("Use printable ASCII characters."); return (byte?)(mode == "PETSCII uppercase" ? char.ToUpperInvariant(c) : c); }).ToArray();
        }

        public static IEnumerable<AnalysisHit> Search(byte[] ram, int start, int end, byte?[] pattern)
        {
            if (pattern.Length == 0)
                yield break;

            for (int i = start; i <= end - pattern.Length + 1; i++)
            {
                bool match = true;
                for (int j = 0; j < pattern.Length; j++)
                {
                    if (pattern[j] is byte b && ram[i + j] != b)
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                    yield return new(i, "Match", Convert.ToHexString(ram.AsSpan(i, pattern.Length)));
            }
        }

        public static IEnumerable<AnalysisHit> References(byte[] ram, int start, int end, ushort target, bool callers)
        {
            for (int i = start; i <= end;)
            {
                var op = InstructionSet.Instructions[ram[i]];
                int size = Math.Max(1, op.Size);
                if (i + size - 1 > end)
                    yield break;

                var line = Disassembler.Decode(ram, (ushort)i);
                int? operand = op.Mode switch { AddressingMode.Absolute or AddressingMode.AbsoluteX or AddressingMode.AbsoluteY or AddressingMode.Indirect => ram[i + 1] | ram[i + 2] << 8, AddressingMode.ZeroPage or AddressingMode.ZeroPageX or AddressingMode.ZeroPageY or AddressingMode.IndexedIndirect or AddressingMode.IndirectIndexed => ram[i + 1], AddressingMode.Relative => line.Target, _ => null };
                if (operand == target && (!callers || op.Mnemonic == "JSR"))
                    yield return new(i, op.Mnemonic, line.Assembly);

                i += size;
            }
        }

        public static IEnumerable<AnalysisHit> Pointers(byte[] ram, int start, int end, int low, int high, int minimum)
        {
            for (int alignment = 0; alignment < 2; alignment++)
                for (int i = start + alignment; i < end;)
                {
                    int first = i;
                    var values = new List<int>();
                    while (i < end)
                    {
                        int v = ram[i] | ram[i + 1] << 8;
                        if (v < low || v > high)
                            break;

                        values.Add(v);
                        i += 2;
                    }

                    if (values.Count >= minimum && values.Distinct().Count() > 1)
                        yield return new(first, "Pointer candidate", $"{values.Count} entries: " + string.Join(" ", values.Take(12).Select(v => $"${v:X4}")));

                    i += 2;
                }
        }

        public static IEnumerable<AnalysisHit> Regions(byte[] ram, int start, int end)
        {
            for (int i = start; i <= end; i += 256)
            {
                int n = Math.Min(256, end - i + 1);
                var counts = new int[256];
                for (int j = 0; j < n; j++)
                    counts[ram[i + j]]++;

                double entropy = 0;
                foreach (int c in counts)
                {
                    if (c > 0)
                    {
                        double p = (double)c / n;
                        entropy -= p * Math.Log2(p);
                    }
                }

                yield return new(i, "Region", $"${i + n - 1:X4}: {counts[0]}/{n} zero, entropy {entropy:F2} bits/byte, {counts.Count(c => c > 0)} distinct");
            }
        }
    }
}
