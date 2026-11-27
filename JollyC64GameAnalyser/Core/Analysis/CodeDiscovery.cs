using JollyC64GameAnalyser.Core.CPU;
using JollyC64GameAnalyser.Core.Disassembly;
using JollyC64GameAnalyser.Core.Tracing;

namespace JollyC64GameAnalyser.Core.Analysis
{
    public sealed record DiscoveryRow(ushort Address, int Length, string Kind, string Confidence, string Detail)
    {
        public string Location => $"${Address:X4}";
    }
    public static class CodeDiscovery
    {
        public static List<DiscoveryRow> Scan(byte[] memory, int start, int end, IEnumerable<ushort> entries, RuntimeTrace? trace, IEnumerable<ushort> data, IEnumerable<ushort> forcedCode)
        {
            if (memory.Length != 65536 || start < 0 || end >= 65536 || start > end)
                throw new ArgumentException("Invalid scan range.");

            var blocked = data.ToHashSet();
            var seeds = entries.Concat(forcedCode).ToHashSet();
            var pending = new Queue<ushort>();
            var visited = new HashSet<ushort>();
            var occupied = new bool[65536];
            var rows = new List<DiscoveryRow>();
            var labels = new HashSet<ushort>(seeds);
            bool Inside(int a) => a >= start && a <= end;
            if (trace != null)
                for (int a = start; a <= end; a++)
                    if (trace.Executions[a] > 0)
                        pending.Enqueue((ushort)a);

            foreach (var a in seeds)
                pending.Enqueue(a);

            while (pending.TryDequeue(out ushort a))
            {
                if (!Inside(a) || !visited.Add(a) || blocked.Contains(a))
                    continue;

                var op = InstructionSet.Instructions[memory[a]];
                if (op.Size < 1 || a + op.Size - 1 > end || Enumerable.Range(a, op.Size).Any(i => blocked.Contains((ushort)i)))
                    continue;

                var line = Disassembler.Decode(memory, a);
                bool observed = trace != null && trace.Executions[a] > 0;
                bool overlap = Enumerable.Range(a, op.Size).Any(i => occupied[i]);
                for (int i = a; i < a + op.Size; i++)
                    occupied[i] = true;

                rows.Add(new(a, op.Size, "Code", observed ? "Runtime attempt" : "Static reachability", line.Assembly + (overlap ? " [overlap]" : "") + (trace != null && Enumerable.Range(a, op.Size).Any(i => trace.ModifiedCode[i]) ? " [modified]" : "")));
                if (line.Target is ushort target)
                {
                    labels.Add(target);
                    pending.Enqueue(target);
                }

                if (op.Mnemonic is not ("JMP" or "RTS" or "RTI" or "BRK" or "KIL") && a + op.Size <= end)
                    pending.Enqueue((ushort)(a + op.Size));
            }

            for (int a = start; a <= end;)
            {
                if (occupied[a])
                {
                    a++;
                    continue;
                }

                int b = a;
                string Kind(int i) => blocked.Contains((ushort)i) ? "Manual data" : trace != null && trace.Code[i] ? "Historical code byte" : trace != null && (trace.Reads[i] > 0 || trace.Writes[i] > 0) ? "Accessed / unknown" : memory[i] == 0 ? "Zero / unknown" : "Unknown";
                string kind = Kind(a);
                while (b <= end && !occupied[b] && Kind(b) == kind)
                    b++;

                if (kind == "Unknown")
                {
                    int s = a;
                    while (s < b)
                    {
                        int e = s;
                        while (e < b && memory[e] >= 32 && memory[e] <= 126)
                            e++;

                        if (e - s >= 6)
                            rows.Add(new((ushort)s, e - s, "ASCII candidate", "Heuristic", System.Text.Encoding.ASCII.GetString(memory, s, e - s)));

                        s = Math.Max(s + 1, e);
                    }

                    int p = a;
                    while (p + 1 < b)
                    {
                        int q = p;
                        while (q + 1 < b && visited.Contains((ushort)(memory[q] | memory[q + 1] << 8)))
                            q += 2;

                        if (q - p >= 6)
                        {
                            rows.Add(new((ushort)p, q - p, "Pointer candidate", "Heuristic", "Little-endian pointers to discovered code"));
                            p = q;
                        }
                        else
                            p++;
                    }
                }

                rows.Add(new((ushort)a, b - a, kind, kind == "Manual data" ? "User override" : "Unclassified", "Not reached by current traversal"));
                a = b;
            }

            foreach (var a in labels.Where(visited.Contains))
                rows.Add(new(a, 0, "Label", "Generated", $"L_{a:X4}"));

            return rows.OrderBy(r => r.Address).ThenBy(r => r.Kind).ToList();
        }
    }
}
