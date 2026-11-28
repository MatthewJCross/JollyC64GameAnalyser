using System.Text.RegularExpressions;

namespace JollyC64GameAnalyser.Core.NativeConversion;

public static class NativeContracts
{
    private static readonly string[] Names = ["a", "x", "y", "carry", "zero", "negative", "overflow", "decimalMode"];
    private const int All = 255;
    private static int Bit(string name) => Array.IndexOf(Names, name) is int index && index >= 0 ? 1 << index : 0;
    private static int OperandRead(Operand? operand) => operand?.Kind is OperandKind.Local or OperandKind.IndexedMemory ? Bit(operand.Name) : 0;
    private static string Type(int index) => index < 3 ? "byte" : "bool";

    public static (int Inputs, int Outputs) Infer(IReadOnlyList<Instruction> instructions)
    {
        // Conservative leaf-only analysis. Calls retain the full contract.
        if (instructions.Count == 0 || instructions.Any(i => i.Condition == "IndirectJump" || i.Operation is Operation.Call or Operation.Unsupported or Operation.Shift or Operation.BitTest or Operation.Stack || i.Source?.Kind is OperandKind.ZeroPageIndexed or OperandKind.IndexedIndirect or OperandKind.IndirectIndexed || i.Destination?.Kind is OperandKind.ZeroPageIndexed or OperandKind.IndexedIndirect or OperandKind.IndirectIndexed)) return (All, All);
        var map = instructions.ToDictionary(i => i.Address);
        var incoming = new Dictionary<int, int> { [instructions[0].Address] = 0 };
        var queue = new Queue<int>();
        queue.Enqueue(instructions[0].Address);
        int inputs = 0, outputs = 0, definiteExit = All;
        bool hasExit = false;
        while (queue.TryDequeue(out int address))
        {
            if (!map.TryGetValue(address, out var i)) return (All, All);
            int defined = incoming[address];
            int read = OperandRead(i.Source);
            if (i.Operation != Operation.Assign || i.Destination?.Kind == OperandKind.IndexedMemory) read |= OperandRead(i.Destination);
            int write = i.Operation != Operation.Compare && i.Destination?.Kind == OperandKind.Local ? Bit(i.Destination.Name) : 0;
            var flags = FlagAnalysis.Effects(i);
            read |= (int)flags.Read << 3;
            write |= (int)flags.Write << 3;
            inputs |= read & ~defined;
            outputs |= write;
            defined |= write;
            if (i.Operation == Operation.Return)
            {
                hasExit = true;
                definiteExit &= defined;
                continue;
            }
            int next = i.Address + i.Size;
            int[] successors = i.Operation switch
            {
                Operation.Jump when i.Target.HasValue => [i.Target.Value],
                Operation.Branch when i.Target.HasValue => [next, i.Target.Value],
                Operation.Jump or Operation.Branch => [],
                _ => [next]
            };
            if (successors.Length == 0) return (All, All);
            foreach (int successor in successors)
            {
                int merged = incoming.TryGetValue(successor, out int previous) ? previous & defined : defined;
                if (!incoming.ContainsKey(successor) || previous != merged)
                {
                    incoming[successor] = merged;
                    queue.Enqueue(successor);
                }
            }
        }
        return hasExit ? (inputs | (outputs & ~definiteExit), outputs) : (All, All);
    }

    public static string Describe(int mask) => string.Join(", ", Names.Where((_, index) => (mask & (1 << index)) != 0));

    public static string Reduce(string method, int entry, (int Inputs, int Outputs) contract)
    {
        if (contract == (All, All)) return method;
        // Keep the public full-state ABI; expose a reduced core with ref outputs.
        string name = $"Routine_{entry:X4}";
        int brace = method.IndexOf('{');
        int end = method.LastIndexOf('}');
        if (brace < 0 || end <= brace) return method;
        string header = method[..brace];
        string body = method[(brace + 1)..end];
        const string fullReturn = "return (a, x, y, carry, zero, negative, overflow, decimalMode);";
        if (!body.Contains(fullReturn, StringComparison.Ordinal)) return method;
        var parameters = new List<string> { "byte[] ram" };
        var arguments = new List<string> { "ram" };
        var locals = new List<string>();
        for (int index = 0; index < Names.Length; index++)
        {
            int bit = 1 << index;
            string variable = Names[index];
            bool input = (contract.Inputs & bit) != 0, output = (contract.Outputs & bit) != 0;
            if (output)
            {
                parameters.Add($"{(input ? "ref" : "out")} {Type(index)} {variable}");
                arguments.Add($"{(input ? "ref" : "out")} {variable}");
                if (!input) locals.Add($"        {variable} = default;");
            }
            else if (input)
            {
                parameters.Add($"{Type(index)} {variable}");
                arguments.Add(variable);
            }
        }
        body = body.Replace(fullReturn, "return;", StringComparison.Ordinal);
        // Unused state is absent from the core; guard against emitter/analysis drift.
        for (int index = 0; index < Names.Length; index++)
            if (((contract.Inputs | contract.Outputs) & (1 << index)) == 0 && Regex.IsMatch(body, $@"\b{Names[index]}\b")) return method;
        return header + "{\n" + $"        {name}_Core({string.Join(", ", arguments)});\n        {fullReturn}\n    }}\n" +
            $"    private static void {name}_Core({string.Join(", ", parameters)})\n    {{\n" + string.Join("\n", locals) + "\n" + body + "    }\n";
    }
}
