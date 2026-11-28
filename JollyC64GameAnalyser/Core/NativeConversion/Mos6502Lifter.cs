namespace JollyC64GameAnalyser.Core.NativeConversion;

public static class Mos6502Lifter
{
    public static Instruction Lift(int address, int size, string mnemonic, string mode, int value, int? target, string assembly)
    {
        Operand Local(string name) => new(OperandKind.Local, Name: name);
        Operand? source = mode switch
        {
            "Accumulator" => Local("a"),
            
            "Immediate" => new(OperandKind.Constant, value),
            "Absolute" or "ZeroPage" => new(OperandKind.Memory, value),
            "AbsoluteX" or "AbsoluteY" => new(OperandKind.IndexedMemory, value, mode.EndsWith('X') ? "x" : "y"),
            "ZeroPageX" or "ZeroPageY" => new(OperandKind.ZeroPageIndexed, value, mode.EndsWith('X') ? "x" : "y"),
            "IndexedIndirect" => new(OperandKind.IndexedIndirect, value, "x"),
            "IndirectIndexed" => new(OperandKind.IndirectIndexed, value, "y"),
            _ => null
        };
        Instruction Make(Operation op, Operand? dest = null, Operand? src = null, string condition = "") => new(address, size, op, dest, src, assembly, target, condition);
        Instruction Unknown(string reason) => new(address, size, Operation.Unsupported, null, null, assembly, Diagnostic: reason);
        return mnemonic switch
        {
            "LDA" or "LDX" or "LDY" when source != null => Make(Operation.Assign, Local(mnemonic[2].ToString().ToLowerInvariant()), source),
            "STA" or "STX" or "STY" when source != null && source.Kind != OperandKind.Constant => Make(Operation.Assign, source, Local(mnemonic[2].ToString().ToLowerInvariant())),
            "TAX" => Make(Operation.Assign, Local("x"), Local("a")),
            "TAY" => Make(Operation.Assign, Local("y"), Local("a")),
            "TXA" => Make(Operation.Assign, Local("a"), Local("x")),
            "TYA" => Make(Operation.Assign, Local("a"), Local("y")),
            "INX" or "INY" or "DEX" or "DEY" => Make(mnemonic[0] == 'I' ? Operation.Add : Operation.Subtract, Local(mnemonic[2].ToString().ToLowerInvariant()), new(OperandKind.Constant, 1)),
            "INC" or "DEC" when source?.Kind is (OperandKind.Memory or OperandKind.IndexedMemory or OperandKind.ZeroPageIndexed) => Make(mnemonic == "INC" ? Operation.Add : Operation.Subtract, source, new(OperandKind.Constant, 1)),
            "AND" or "ORA" or "EOR" when source != null => Make(mnemonic == "AND" ? Operation.And : mnemonic == "ORA" ? Operation.Or : Operation.Xor, Local("a"), source),
            "ADC" or "SBC" when source != null => Make(mnemonic == "ADC" ? Operation.AddCarry : Operation.SubtractCarry, Local("a"), source),
            "ASL" or "LSR" or "ROL" or "ROR" when source != null => Make(Operation.Shift, source, condition: mnemonic),
            "BIT" when source != null => Make(Operation.BitTest, Local("a"), source),
            "CLC" or "SEC" or "CLD" or "SED" or "CLV" => Make(Operation.SetFlag, condition: mnemonic),
            "CMP" or "CPX" or "CPY" when source != null => Make(Operation.Compare, Local(mnemonic == "CMP" ? "a" : mnemonic[2].ToString().ToLowerInvariant()), source),
            "BEQ" or "BNE" or "BCC" or "BCS" or "BMI" or "BPL" or "BVC" or "BVS" => Make(Operation.Branch, condition: mnemonic),
            "JMP" when mode == "Absolute" => Make(Operation.Jump),
            "JMP" when mode == "Indirect" => Unknown("Indirect jump requires observed destination evidence.") with { Source = new(OperandKind.Memory, value), Condition = "IndirectJump" },
            "JSR" => Make(Operation.Call),
            "PHA" or "PLA" or "PHP" or "PLP" => Make(Operation.Stack, condition: mnemonic),
            "RTS" => Make(Operation.Return),
            "CLI" or "SEI" => Make(Operation.SetFlag, condition: mnemonic),
            "RTI" => Make(Operation.Return, condition: "RTI"),
            "BRK" => Unknown("Interrupt trap requires a native interrupt contract."),
            "TSX" or "TXS" => Make(Operation.Stack, condition: mnemonic),
            "NOP" when mode == "Implied" => Make(Operation.NoOperation),
            _ => Unknown($"Unresolved {mnemonic}/{mode}; no emulation fallback.")
        };
    }
}
