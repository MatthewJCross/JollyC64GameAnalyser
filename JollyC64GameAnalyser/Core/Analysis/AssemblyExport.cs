using System.Text;
using JollyC64GameAnalyser.Core.CPU;
using JollyC64GameAnalyser.Core.Disassembly;

namespace JollyC64GameAnalyser.Core.Analysis
{
    public static class AssemblyExport
    {
        public static string Build(byte[] memory, int start, int end, IEnumerable<DiscoveryRow> rows, bool kick, bool symbolic = false, IEnumerable<JollyC64GameAnalyser.Models.Analysis.Annotation>? annotations = null)
        {
            if (start < 0 || end >= memory.Length || start > end)
                throw new ArgumentException("Invalid export range.");

            var code = rows.Where(r => r.Kind == "Code").GroupBy(r => r.Address).ToDictionary(g => (int)g.Key, g => g.First());
            var labels = rows.Where(r => r.Kind == "Label" && r.Address >= start && r.Address <= end).Select(r => (int)r.Address).ToHashSet();
            var notes = (annotations ?? Array.Empty<JollyC64GameAnalyser.Models.Analysis.Annotation>()).GroupBy(x => x.Address).ToDictionary(g => (int)g.Key, g => g.First());
            var names = new Dictionary<int, string>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (int a in labels.Concat(notes.Keys.Where(a => a >= start && a <= end)).Distinct().OrderBy(a => a))
            {
                string name = notes.TryGetValue(a, out var note) ? note.Label : "";
                if (string.IsNullOrWhiteSpace(name) || !System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_]*$"))
                    name = $"L_{a:X4}";

                name = $"sym_{name}";
                if (!used.Add(name))
                {
                    name = $"sym_addr_{a:X4}";
                    while (!used.Add(name))
                        name += "_";
                }

                names[a] = name;
                labels.Add(a);
            }

            var b = new StringBuilder();
            string comment = kick ? "//" : ";";
            string directive = kick ? ".byte" : "!byte";
            b.AppendLine($"{comment} RAM snapshot reconstruction; raw bytes preserve opcode encoding.");
            b.AppendLine($"* = ${start:X4}");
            for (int a = start; a <= end;)
            {
                if (names.TryGetValue(a, out var label))
                    b.AppendLine($"{label}:");

                if (notes.TryGetValue(a, out var annotation))
                    b.AppendLine($"{comment} {annotation.Note.Replace("\r", " ").Replace("\n", " ")}");

                int n = 1;
                string detail = "";
                string? instruction = null;
                if (code.TryGetValue(a, out var r))
                {
                    var op = InstructionSet.Instructions[memory[a]];
                    if (op.Size == r.Length && a + op.Size - 1 <= end && !Enumerable.Range(a + 1, op.Size - 1).Any(x => labels.Contains(x) || code.ContainsKey(x)))
                    {
                        n = op.Size;
                        var line = Disassembler.Decode(memory, (ushort)a);
                        detail = $" {comment} {line.Mnemonic} {line.Operand}";
                        var official = "00 01 05 06 08 09 0A 0D 0E 10 11 15 16 18 19 1D 1E 20 21 24 25 26 28 29 2A 2C 2D 2E 30 31 35 36 38 39 3D 3E 40 41 45 46 48 49 4A 4C 4D 4E 50 51 55 56 58 59 5D 5E 60 61 65 66 68 69 6A 6C 6D 6E 70 71 75 76 78 79 7D 7E 81 84 85 86 88 8A 8C 8D 8E 90 91 94 95 96 98 99 9A 9D A0 A1 A2 A4 A5 A6 A8 A9 AA AC AD AE B0 B1 B4 B5 B6 B8 B9 BA BC BD BE C0 C1 C4 C5 C6 C8 C9 CA CC CD CE D0 D1 D5 D6 D8 D9 DD DE E0 E1 E4 E5 E6 E8 E9 EA EC ED EE F0 F1 F5 F6 F8 F9 FD FE".Split(' ');
                        bool ambiguous = (op.Mode is AddressingMode.Absolute or AddressingMode.AbsoluteX or AddressingMode.AbsoluteY) && memory[a + 2] == 0 && op.Mnemonic is not ("JMP" or "JSR");
                        if (symbolic && official.Contains(memory[a].ToString("X2")) && !ambiguous && op.Mode != AddressingMode.Accumulator)
                        {
                            string operand = line.Operand;
                            if ((op.Mode is AddressingMode.Relative or AddressingMode.Absolute) && line.Target is ushort target && names.TryGetValue(target, out var targetName))
                                operand = targetName;

                            instruction = $"{line.Mnemonic} {operand}".TrimEnd();
                        }
                    }
                }
                else
                    while (n < 16 && a + n <= end && !labels.Contains(a + n) && !code.ContainsKey(a + n))
                        n++;
                if (instruction != null)
                    b.AppendLine($"    {instruction}");
                else
                    b.AppendLine($"    {directive} {string.Join(", ", memory.AsSpan(a, n).ToArray().Select(x => $"${x:X2}"))}{detail}");

                a += n;
            }

            return b.ToString();
        }
    }
}
