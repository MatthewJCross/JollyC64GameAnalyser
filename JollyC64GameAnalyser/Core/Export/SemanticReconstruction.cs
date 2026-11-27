using System.IO;
using System.Text;
using System.Text.Json;
using JollyC64GameAnalyser.Core.CPU;
using JollyC64GameAnalyser.Core.Tracing;

namespace JollyC64GameAnalyser.Core.Export;

public static class SemanticReconstruction
{
    public static void Write(string root, string name, RuntimeTrace trace)
    {
        var nodes = trace.ObservedInstructions.Where(x => !trace.AmbiguousInstructions.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value);
        var entries = nodes.Values.Where(b => b[0] == 0x20 && b.Length == 3).Select(b => (ushort)(b[1] | b[2] << 8)).Distinct().Where(nodes.ContainsKey).OrderBy(x => x).ToArray();
        var methods = new StringBuilder($"namespace {name};\n\npublic sealed partial class TranslatedCode\n{{\n");
        var graph = new StringBuilder("digraph Calls {\n");
        var routines = new List<object>();
        foreach (ushort entry in entries)
        {
            var visited = new HashSet<ushort>();
            var calls = new HashSet<ushort>();
            var pending = new Stack<ushort>();
            pending.Push(entry);
            while (pending.TryPop(out ushort pc))
            {
                if (!nodes.TryGetValue(pc, out var bytes) || !visited.Add(pc)) continue;
                var op = InstructionSet.Instructions[bytes[0]];
                ushort next = unchecked((ushort)(pc + op.Size));
                if (op.Mnemonic is "RTS" or "RTI" or "BRK" or "KIL") continue;
                if (op.Mnemonic == "JMP")
                {
                    if (op.Mode != AddressingMode.Indirect && bytes.Length == 3) pending.Push((ushort)(bytes[1] | bytes[2] << 8));
                    continue;
                }
                if (op.Mnemonic == "JSR" && bytes.Length == 3) calls.Add((ushort)(bytes[1] | bytes[2] << 8));
                if (op.Mode == AddressingMode.Relative && bytes.Length == 2) pending.Push(unchecked((ushort)(next + (sbyte)bytes[1])));
                pending.Push(next);
            }
            graph.AppendLine($"  Routine_{entry:X4};");
            foreach (ushort target in calls.OrderBy(x => x)) graph.AppendLine($"  Routine_{entry:X4} -> Routine_{target:X4};");
            // Dispatch one instruction only; preserve the original CPU stack and fallback semantics.
            methods.AppendLine($"    public bool Routine_{entry:X4}_Step()");
            methods.AppendLine("    {");
            methods.AppendLine("        switch (PC)");
            methods.AppendLine("        {");
            foreach (ushort pc in visited.OrderBy(x => x)) methods.AppendLine($"            case 0x{pc:X4}:");
            methods.AppendLine("                return Step();");
            methods.AppendLine("            default:");
            methods.AppendLine("                return false;");
            methods.AppendLine("        }");
            methods.AppendLine("    }");
            routines.Add(new { Entry = entry, Name = $"Routine_{entry:X4}", Instructions = visited.OrderBy(x => x), Calls = calls.OrderBy(x => x) });
        }
        methods.AppendLine("}");
        graph.AppendLine("}");
        string data = Path.Combine(root, "Assets", "Data");
        File.WriteAllText(Path.Combine(root, "Game", "ReconstructedRoutines.cs"), methods.ToString());
        File.WriteAllText(Path.Combine(data, "call-graph.dot"), graph.ToString());
        var symbols = new StringBuilder($"namespace {name};\n\npublic static class MemorySymbols\n{{\n");
        var candidates = trace.BankReferences.Where(x => x.Key.Bank == "RAM" && !trace.Code[x.Key.Address] && x.Key.Address >= 2 && (x.Key.Address < 0x100 || x.Key.Address >= 0x200)).GroupBy(x => x.Key.Address).OrderBy(g => g.Key).Select(g => new { Address = g.Key, Name = $"Ram_{g.Key:X4}", Reads = g.Where(x => x.Key.Kind == "Read").Sum(x => x.Value), Writes = g.Where(x => x.Key.Kind == "Write").Sum(x => x.Value) }).ToArray();
        foreach (var candidate in candidates) symbols.AppendLine($"    public const ushort {candidate.Name} = 0x{candidate.Address:X4};");
        symbols.AppendLine("}");
        File.WriteAllText(Path.Combine(root, "Game", "MemorySymbols.cs"), symbols.ToString());
        var indexed = nodes.Where(x => InstructionSet.Instructions[x.Value[0]].Mode is AddressingMode.AbsoluteX or AddressingMode.AbsoluteY or AddressingMode.ZeroPageX or AddressingMode.ZeroPageY or AddressingMode.IndexedIndirect or AddressingMode.IndirectIndexed).Select(x => new { Pc = x.Key, Operand = x.Value.Length == 3 ? x.Value[1] | x.Value[2] << 8 : x.Value[1], Mode = InstructionSet.Instructions[x.Value[0]].Mode.ToString() }).ToArray();
        var hardware = trace.BankReferences.Where(x => x.Key.Bank != "RAM" && x.Key.Address >= 0xD000 && x.Key.Address <= 0xDFFF).Select(x => new { x.Key.Pc, x.Key.Address, x.Key.Bank, x.Key.Kind, Count = x.Value }).ToArray();
        File.WriteAllText(Path.Combine(data, "semantic-analysis.json"), JsonSerializer.Serialize(new { Note = "Candidates only; indexed operands do not prove arrays or entity roles. Routine methods dispatch one instruction at a time.", Routines = routines, Variables = candidates, IndexedOperands = indexed, HardwareReferences = hardware }, ProjectExporter.JsonOptions));
    }
}
