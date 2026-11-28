using System.Text;

namespace JollyC64GameAnalyser.Core.NativeConversion;

public static class Reconstructor
{
    public static IReadOnlyList<BasicBlock> BuildGraph(IReadOnlyList<Instruction> instructions)
    {
        if (instructions.Count == 0) return [];
        var map = instructions.ToDictionary(i => i.Address);
        var leaders = new HashSet<int> { instructions[0].Address };
        foreach (var i in instructions)
        {
            if (i.Target is int target && map.ContainsKey(target)) leaders.Add(target);
            if (i.Operation is Operation.Branch or Operation.Jump or Operation.Return or Operation.Call or Operation.Unsupported)
                leaders.Add(i.Address + i.Size);
        }
        var blocks = new List<BasicBlock>();
        var current = new List<Instruction>();
        void Flush()
        {
            if (current.Count == 0) return;
            var last = current[^1];
            var successors = new List<int>();
            if ((last.Operation is Operation.Branch or Operation.Jump or Operation.Call) && last.Target is int t) successors.Add(t);
            if (last.Operation is not (Operation.Jump or Operation.Return or Operation.Unsupported) || last.Condition == "DiscoveryFallthrough") successors.Add(last.Address + last.Size);
            blocks.Add(new(current[0].Address, current.ToArray(), successors.Distinct().ToArray()));
            current.Clear();
        }
        foreach (var i in instructions)
        {
            if (leaders.Contains(i.Address) || (current.Count > 0 && current[^1].Address + current[^1].Size != i.Address)) Flush();
            current.Add(i);
        }
        Flush();
        return blocks;
    }

    // Deliberately conservative: only closed, straight-line routines with explicit
    // inputs and outputs. Flags are not part of this native routine contract.
    public static ConversionResult Convert(IReadOnlyList<Instruction> instructions)
    {
        var assembly = string.Join(Environment.NewLine, instructions.Select(i => i.Assembly));
        var ir = new StringBuilder();
        var diagnostics = new List<string>();
        var graph = BuildGraph(instructions);
        var liveFlags = FlagAnalysis.LiveIn(graph);
        foreach (var block in graph)
        {
            ir.AppendLine($"Block {block.Address:X4} [flags live-in: {liveFlags[block.Address]}] -> {string.Join(", ", block.Successors.Select(a => a.ToString("X4")))}");
            foreach (var i in block.Instructions) ir.AppendLine($"  {i.Address:X4}: {i.Operation} {i.Destination} {i.Source} {i.Condition}");
        }
        var structured = StructuredArithmetic.TryGenerate(instructions);
        if (structured != null)
            return new(assembly, ir.ToString(), structured, "Native arithmetic/conditional fragment. Explicit register and flag contract; caller must validate decimal mode, mapping and asynchronous effects.", true);
        var copy = StructuredArray.TryGenerate(instructions);
        if (copy != null)
            return new(assembly, ir.ToString(), copy, "Recognised forward array copy; overlapping RAM preserved. Caller must validate mapping, dead flags and asynchronous changes.", true);
        var loop = StructuredLoop.TryGenerate(instructions);
        if (loop != null)
            return new(assembly, ir.ToString(), loop, "Recognised count-up table fill. BNE consumes Z from CPX; no intervening flag writes. Caller must validate dead flags, RAM mapping and absence of asynchronous changes.", true);
        if (!instructions.Any(i => i.Operation == Operation.Call))
        {
            var general = StructuredArithmetic.TryGenerate(instructions, linked: true, memory: true);
            if (general != null && instructions.Any(i => i.Target is int t && t <= i.Address && (i.Operation is Operation.Branch or Operation.Jump)))
                return new(assembly, ir.ToString(), general, "Structured loop with explicit RAM/register/flag contract; caller must validate mapping and asynchronous effects.", true);
        }
        if (instructions.Count > 0 && instructions.Zip(instructions.Skip(1)).Any(p => p.First.Address + p.First.Size != p.Second.Address)) diagnostics.Add("Non-contiguous routine.");
        if (instructions.Count == 0 || instructions[^1].Operation != Operation.Return) diagnostics.Add("No closed routine ending in RTS.");
        if (instructions.Take(Math.Max(0, instructions.Count - 1)).Any(i => i.Operation == Operation.Return)) diagnostics.Add("Multiple or early returns require structured control flow.");
        var values = new Dictionary<string, string>();
        var inputs = new SortedSet<string>();
        var outputs = new SortedSet<string>();
        var statements = new List<string>();
        string Read(Operand o)
        {
            if (o.Kind == OperandKind.Constant) return o.Value.ToString();
            if (o.Kind == OperandKind.Local)
            {
                if (!values.TryGetValue(o.Name, out var v)) { inputs.Add(o.Name); values[o.Name] = v = o.Name; }
                return v;
            }
            if (o.Kind == OperandKind.Memory && o.Value < 0xA000 && o.Value >= 0x0200)
            {
                var name = $"value_{o.Value:X4}";
                inputs.Add(name);
                return name;
            }
            throw new InvalidOperationException("Indexed, mapped or special memory requires alias and hardware analysis.");
        }
        foreach (var i in instructions)
        {
            if (i.Operation == Operation.Return) break;
            if (i.Operation == Operation.NoOperation) continue;
            if (i.Operation is not (Operation.Assign or Operation.Add or Operation.Subtract or Operation.And or Operation.Or or Operation.Xor) || i.Destination == null || i.Source == null)
            {
                diagnostics.Add($"${i.Address:X4}: {i.Diagnostic} {i.Operation} requires further reconstruction.");
                continue;
            }
            try
            {
                var d = i.Destination;
                var rhs = Read(i.Source);
                if (i.Operation != Operation.Assign)
                {
                    var op = i.Operation switch { Operation.Add => "+", Operation.Subtract => "-", Operation.And => "&", Operation.Or => "|", _ => "^" };
                    rhs = $"unchecked((byte)({Read(d)} {op} {rhs}))";
                }
                if (d.Kind == OperandKind.Local)
                {
                    if (i.Source.Kind == OperandKind.Constant && i.Operation == Operation.Assign)
                        values[d.Name] = rhs;
                    else
                    {
                        var temp = $"local_{i.Address:X4}";
                        statements.Add($"byte {temp} = {rhs};");
                        values[d.Name] = temp;
                    }
                    outputs.Add(d.Name);
                }
                else
                {
                    var name = Read(d);
                    statements.Add($"{name} = {rhs};");
                }
            }
            catch (InvalidOperationException ex) { diagnostics.Add($"${i.Address:X4}: {ex.Message}"); }
        }
        // Reject writes into the routine itself (self-modifying code).
        foreach (var i in instructions.Where(i => i.Operation != Operation.Compare && i.Destination?.Kind == OperandKind.Memory))
            if (instructions.Any(j => i.Destination!.Value >= j.Address && i.Destination.Value < j.Address + j.Size)) diagnostics.Add("Self-modifying code detected.");
        var complete = diagnostics.Count == 0;
        var code = new StringBuilder();
        if (complete)
        {
            var parameters = inputs.Select(n => n.StartsWith("value_") ? $"ref byte {n}" : $"byte {n}");
            var returnType = outputs.Count switch { 0 => "void", 1 => "byte", _ => "(" + string.Join(", ", outputs.Select(n => $"byte {n}")) + ")" };
            code.AppendLine("// Native fragment: flags, timing, interrupts and caller contract are not reconstructed.");
            code.AppendLine("public static class NativeRoutines\n{");
            code.AppendLine($"    public static {returnType} Routine_{instructions[0].Address:X4}({string.Join(", ", parameters)})\n    {{");
            foreach (var s in statements) code.AppendLine("        " + s);
            if (outputs.Count > 0) code.AppendLine("        return " + (outputs.Count == 1 ? values[outputs.First()] : "(" + string.Join(", ", outputs.Select(n => values[n])) + ")") + ";");
            code.AppendLine("    }\n}");
        }
        else code.AppendLine("// Unresolved routine. No executable native output emitted.");
        diagnostics.Add("Fragment contract: distinct RAM variables, no asynchronous changes, no live flags or hardware side effects; caller must validate.");
        return new(assembly, ir.ToString(), code.ToString(), string.Join(Environment.NewLine, diagnostics), complete);
    }
}
