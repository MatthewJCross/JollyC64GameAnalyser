namespace JollyC64GameAnalyser.Core.NativeConversion;

[Flags]
public enum ProcessorFlags { None = 0, Carry = 1, Zero = 2, Negative = 4, Overflow = 8, Decimal = 16, All = 31 }

public static class FlagAnalysis
{
    public static (ProcessorFlags Read, ProcessorFlags Write) Effects(Instruction i)
    {
        const ProcessorFlags nz = ProcessorFlags.Negative | ProcessorFlags.Zero;
        if (i.Operation == Operation.Branch)
            return (i.Condition switch { "BEQ" or "BNE" => ProcessorFlags.Zero, "BCC" or "BCS" => ProcessorFlags.Carry, "BMI" or "BPL" => ProcessorFlags.Negative, "BVC" or "BVS" => ProcessorFlags.Overflow, _ => ProcessorFlags.All }, ProcessorFlags.None);
        return i.Operation switch
        {
            Operation.Assign when i.Destination?.Kind == OperandKind.Local => (ProcessorFlags.None, nz),
            Operation.Add or Operation.Subtract or Operation.And or Operation.Or or Operation.Xor => (ProcessorFlags.None, nz),
            Operation.AddCarry or Operation.SubtractCarry => (ProcessorFlags.Carry | ProcessorFlags.Decimal, nz | ProcessorFlags.Carry | ProcessorFlags.Overflow),
            Operation.Shift => (i.Condition is "ROL" or "ROR" ? ProcessorFlags.Carry : ProcessorFlags.None, nz | ProcessorFlags.Carry),
            Operation.BitTest => (ProcessorFlags.None, nz | ProcessorFlags.Overflow),
            Operation.SetFlag => (ProcessorFlags.None, i.Condition is "CLC" or "SEC" ? ProcessorFlags.Carry : i.Condition == "CLV" ? ProcessorFlags.Overflow : ProcessorFlags.Decimal),
            Operation.Compare => (ProcessorFlags.None, nz | ProcessorFlags.Carry),
            Operation.Stack => (ProcessorFlags.All, ProcessorFlags.All),
            Operation.Call or Operation.Unsupported => (ProcessorFlags.All, ProcessorFlags.None),
            _ => (ProcessorFlags.None, ProcessorFlags.None)
        };
    }

    public static IReadOnlyDictionary<int, ProcessorFlags> LiveIn(IReadOnlyList<BasicBlock> blocks, ProcessorFlags exitFlags = ProcessorFlags.All)
    {
        var live = blocks.ToDictionary(b => b.Address, _ => ProcessorFlags.None);
        bool changed;
        do
        {
            changed = false;
            foreach (var block in blocks.Reverse())
            {
                var flags = block.Successors.Count == 0 ? exitFlags : ProcessorFlags.None;
                foreach (int successor in block.Successors) flags |= live.TryGetValue(successor, out var value) ? value : exitFlags;
                foreach (var instruction in block.Instructions.Reverse())
                {
                    var effect = Effects(instruction);
                    flags = (flags & ~effect.Write) | effect.Read;
                }
                if (live[block.Address] != flags) { live[block.Address] = flags; changed = true; }
            }
        } while (changed);
        return live;
    }
}
