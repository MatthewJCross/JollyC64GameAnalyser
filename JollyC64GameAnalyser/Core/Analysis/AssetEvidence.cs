using JollyC64GameAnalyser.Core.Hardware;
using JollyC64GameAnalyser.Core.Tracing;
using JollyC64GameAnalyser.Core.Export;

namespace JollyC64GameAnalyser.Core.Analysis
{
    public sealed record AssetEvidence(AssetCandidate Candidate, string Confidence, long Reads, long Writes, int CodeBytes, string References)
    {
        public string Location => Candidate.Location;
        public string Kind => Candidate.Kind;
        public string Detail => Candidate.Detail;
    }

    public static class AssetEvidenceScanner
    {
        public static List<AssetEvidence> Scan(byte[] memory, int start, int end, RuntimeTrace? trace, C64Hardware? hardware)
        {
            var candidates = AssetDiscovery.Scan(memory, start, end);
            if (hardware is not null)
            {
                int pins = hardware.Cia2.Read(0, true) | ~hardware.Cia2.Read(2, true);
                int bank = (~pins & 3) * 16384;
                int screen = bank + (hardware.Vic[24] >> 4) * 1024;
                int chars = bank + ((hardware.Vic[24] >> 1) & 7) * 2048;
                void Add(int address, int length, string kind, string detail)
                {
                    if (address >= start && address + length - 1 <= end)
                        candidates.Add(new(address, length, kind, detail));
                }

                bool bitmap = (hardware.Vic[17] & 32) != 0;
                Add(screen, 1000, "VIC screen", "Current VIC screen matrix; snapshot only");
                if (!bitmap && !((bank == 0 || bank == 32768) && chars == bank + 4096))
                {
                    if (!((bank == 0 || bank == 32768) && chars == bank + 6144))
                        Add(chars, 2048, "VIC character set", "Current VIC RAM character base");
                }

                for (int i = 0; i < 8; i++)
                {
                    if ((hardware.Vic[21] & (1 << i)) == 0)
                        continue;

                    int address = bank + memory[screen + 1016 + i] * 64;
                    if ((bank == 0 || bank == 32768) && address >= bank + 4096 && address < bank + 8192) 
                        continue;

                    Add(address, 64, "VIC sprite", $"Enabled sprite {i}; pointer ${screen + 1016 + i:X4}");
                }
            }

            var references = trace?.BankReferences.Where(p => p.Key.Bank == "RAM").GroupBy(p => (int)p.Key.Address).ToDictionary(g => g.Key, g => g.ToArray());
            var result = new List<AssetEvidence>();
            foreach (var candidate in candidates)
            {
                long reads = 0;
                long writes = 0;
                int code = 0;
                var pcs = new Dictionary<ushort, long>();
                for (int a = candidate.Address; a < candidate.Address + candidate.Length; a++)
                {
                    if (trace is null) 
                        break;

                    reads += trace.Reads[a];
                    writes += trace.Writes[a];
                    if (trace.Code[a]) 
                        code++;

                    if (references is null || !references.TryGetValue(a, out var refs)) 
                        continue;

                    foreach (var reference in refs)
                        pcs[reference.Key.Pc] = pcs.GetValueOrDefault(reference.Key.Pc) + reference.Value;
                }

                string confidence = candidate.Kind.StartsWith("VIC ") ? "VIC configured" : code > 0 ? "Possible code overlap" : pcs.Count > 0 ? "RAM referenced; heuristic" : "Heuristic";
                result.Add(new(candidate, confidence, reads, writes, code, string.Join(", ", pcs.OrderByDescending(p => p.Value).Take(8).Select(p => $"${p.Key:X4} ({p.Value})"))));
            }

            return result.OrderByDescending(r => r.Confidence == "VIC configured").ThenBy(r => r.Candidate.Address).ToList();
        }

        public static AssetRange ToRange(AssetCandidate candidate)
        {
            string kind = candidate.Kind switch { "Sprite candidate" or "VIC sprite" => "sprite", "Character set candidate" or "VIC character set" => "tile", _ => "binary" };
            int stride = kind == "sprite" ? 64 : kind == "tile" ? 8 : 1;
            return new($"{kind}_{candidate.Address:X4}", kind, candidate.Address, candidate.Length / stride);
        }
    }
}