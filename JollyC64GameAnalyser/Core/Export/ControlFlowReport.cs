using System.IO;
using System.Text.Json;
using JollyC64GameAnalyser.Core.CPU;
using JollyC64GameAnalyser.Core.Tracing;

namespace JollyC64GameAnalyser.Core.Export;

public static class ControlFlowReport
{
    public sealed record Edge(ushort From, ushort To, string Kind, bool ObservedTarget);
    public static void Write(string data, RuntimeTrace trace)
    {
        var nodes = trace.ObservedInstructions.Where(x => !trace.AmbiguousInstructions.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value);
        var edges = new List<Edge>();
        var indirect = new List<ushort>();
        void Add(ushort from, ushort to, string kind) => edges.Add(new(from, to, kind, nodes.ContainsKey(to)));
        foreach (var (pc, bytes) in nodes)
        {
            var op = InstructionSet.Instructions[bytes[0]];
            ushort next = unchecked((ushort)(pc + op.Size));
            if (op.Mnemonic is "RTS" or "RTI" or "BRK" or "KIL") continue;
            if (op.Mnemonic == "JMP" && op.Mode == AddressingMode.Indirect)
            {
                indirect.Add(pc);
                continue;
            }
            if (op.Mnemonic is "JSR" or "JMP")
            {
                Add(pc, (ushort)(bytes[1] | bytes[2] << 8), op.Mnemonic == "JSR" ? "Call" : "Jump");
                if (op.Mnemonic == "JSR") Add(pc, next, "ReturnContinuation");
            }
            else if (op.Mode == AddressingMode.Relative)
            {
                Add(pc, unchecked((ushort)(next + (sbyte)bytes[1])), "BranchTaken");
                Add(pc, next, "BranchNotTaken");
            }
            else Add(pc, next, "Fallthrough");
        }
        var outgoing = edges.ToLookup(x => x.From);
        var entries = edges.Where(x => x.Kind == "Call").Select(x => x.To).Distinct().OrderBy(x => x).ToArray();
        var routines = new List<object>();
        foreach (ushort entry in entries)
        {
            var visited = new HashSet<ushort>();
            var pending = new Stack<ushort>();
            pending.Push(entry);
            while (pending.TryPop(out ushort pc))
            {
                if (!nodes.ContainsKey(pc) || !visited.Add(pc)) continue;
                foreach (var edge in outgoing[pc])
                    if (edge.Kind != "Call" && edge.ObservedTarget) pending.Push(edge.To);
            }
            routines.Add(new { Entry = entry, Instructions = visited.OrderBy(x => x).ToArray(), Returns = visited.Where(x => nodes[x][0] == 0x60).OrderBy(x => x).ToArray(), Calls = visited.SelectMany(x => outgoing[x]).Where(x => x.Kind == "Call").Select(x => x.To).Distinct().ToArray() });
        }
        File.WriteAllText(Path.Combine(data, "control-flow.json"), JsonSerializer.Serialize(new { Note = "Static successors of observed stable RAM instructions; edges and routine membership are candidates, not proven execution paths.", Edges = edges, Routines = routines, IndirectJumps = indirect, UnresolvedEdges = edges.Where(x => !x.ObservedTarget), BackwardBranches = edges.Where(x => x.Kind == "BranchTaken" && x.To <= x.From) }, ProjectExporter.JsonOptions));
    }
}
