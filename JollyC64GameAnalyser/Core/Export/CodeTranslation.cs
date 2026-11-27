using System.IO;
using System.Text;
using System.Text.Json;
using JollyC64GameAnalyser.Core.CPU;
using JollyC64GameAnalyser.Core.Tracing;

namespace JollyC64GameAnalyser.Core.Export;

public static class CodeTranslation
{
    public static void Write(string root, string name, RuntimeTrace trace)
    {
        var source = new StringBuilder();
        source.AppendLine($"namespace {name};");
        source.AppendLine("public sealed partial class TranslatedCode");
        source.AppendLine("{");
        source.AppendLine("    public byte A, X, Y, P = 0x24, SP = 0xFD;");
        source.AppendLine("    public ushort PC;");
        source.AppendLine("    private readonly Func<ushort, byte> Read;");
        source.AppendLine("    private readonly Action<ushort, byte> Write;");
        source.AppendLine("    public TranslatedCode(Func<ushort, byte> read, Action<ushort, byte> write)");
        source.AppendLine("    {");
        source.AppendLine("        Read = read;");
        source.AppendLine("        Write = write;");
        source.AppendLine("    }");
        source.AppendLine("    private byte NZ(byte value)");
        source.AppendLine("    {");
        source.AppendLine("        P = (byte)((P & 0x7D) | (value == 0 ? 2 : 0) | (value & 128));");
        source.AppendLine("        return value;");
        source.AppendLine("    }");
        source.AppendLine("    private void Push(byte value)");
        source.AppendLine("    {");
        source.AppendLine("        Write((ushort)(0x100 | SP), value);");
        source.AppendLine("        SP = unchecked((byte)(SP - 1));");
        source.AppendLine("    }");
        source.AppendLine("    private byte Pop()");
        source.AppendLine("    {");
        source.AppendLine("        SP = unchecked((byte)(SP + 1));");
        source.AppendLine("        return Read((ushort)(0x100 | SP));");
        source.AppendLine("    }");
        source.AppendLine("    private ushort ZpWord(byte address)");
        source.AppendLine("    {");
        source.AppendLine("        return (ushort)(Read(address) | (Read(unchecked((byte)(address + 1))) << 8));");
        source.AppendLine("    }");
        source.AppendLine("    private void Flag(int mask, bool set)");
        source.AppendLine("    {");
        source.AppendLine("        P = (byte)(set ? P | mask : P & ~mask);");
        source.AppendLine("    }");
        source.AppendLine("    private void Compare(byte register, byte value)");
        source.AppendLine("    {");
        source.AppendLine("        Flag(1, register >= value);");
        source.AppendLine("        NZ(unchecked((byte)(register - value)));");
        source.AppendLine("    }");
        source.AppendLine("    private void Bit(byte value)");
        source.AppendLine("    {");
        source.AppendLine("        Flag(2, (A & value) == 0);");
        source.AppendLine("        P = (byte)((P & 0x3F) | (value & 0xC0));");
        source.AppendLine("    }");
        source.AppendLine("    private byte Shift(byte value, int kind)");
        source.AppendLine("    {");
        source.AppendLine("        int carry = P & 1;");
        source.AppendLine("        Flag(1, (value & (kind < 2 ? 128 : 1)) != 0);");
        source.AppendLine("        return NZ(unchecked((byte)(kind switch { 0 => value << 1, 1 => (value << 1) | carry, 2 => value >> 1, _ => (value >> 1) | (carry << 7) })));");
        source.AppendLine("    }");
        source.AppendLine("    private void Arithmetic(byte value, bool subtract)");
        source.AppendLine("    {");
        source.AppendLine("        (A, P) = NmosArithmetic.Execute(A, value, P, subtract);");
        source.AppendLine("    }");
        source.AppendLine("    public bool Interrupt(bool nmi)");
        source.AppendLine("    {");
        source.AppendLine("        if (!nmi && (P & 4) != 0) return false;");
        source.AppendLine("        Push((byte)(PC >> 8));");
        source.AppendLine("        Push(unchecked((byte)PC));");
        source.AppendLine("        Push((byte)((P & 0xEF) | 0x20));");
        source.AppendLine("        P = (byte)(P | 4);");
        source.AppendLine("        ushort vector = (ushort)(nmi ? 0xFFFA : 0xFFFE);");
        source.AppendLine("        PC = (ushort)(Read(vector) | (Read((ushort)(vector + 1)) << 8));");
        source.AppendLine("        return true;");
        source.AppendLine("    }");
        source.AppendLine("    public bool Step()");
        source.AppendLine("    {");
        source.AppendLine("        switch (PC >> 8)");
        source.AppendLine("        {");
        var report = new List<object>();
        var pages = new Dictionary<int, StringBuilder>();
        foreach (var pair in trace.ObservedInstructions.OrderBy(x => x.Key))
        {
            ushort pc = pair.Key;
            var bytes = pair.Value;
            var op = InstructionSet.Instructions[bytes[0]];
            string? body = trace.AmbiguousInstructions.Contains(pc) ? null : Translate(pc, bytes, op);
            report.Add(new { Address = pc, Bytes = Convert.ToHexString(bytes), op.Mnemonic, Mode = op.Mode.ToString(), Executions = trace.Executions[pc], Translated = body is not null, Reason = body is not null ? "Supported" : trace.AmbiguousInstructions.Contains(pc) ? "Multiple instruction versions or banks" : "Unsupported instruction or addressing mode" });
            if (body is null) continue;
            int page = pc >> 8;
            if (!pages.TryGetValue(page, out var code))
            {
                code = new StringBuilder();
                pages.Add(page, code);
            }
            code.AppendLine($"            case 0x{pc:X4}:");
            code.AppendLine("            {");
            string guard = string.Join(" || ", bytes.Select((b, i) => $"Read(0x{unchecked((ushort)(pc + i)):X4}) != 0x{b:X2}"));
            code.AppendLine($"                if ({guard}) return false;");
            foreach (string line in body.Split('\n')) code.AppendLine("                " + line);
            code.AppendLine("                return true;");
            code.AppendLine("            }");
        }
        foreach (int page in pages.Keys) source.AppendLine($"            case 0x{page:X2}: return Page_{page:X2}();");
        source.AppendLine("            default: return false;");
        source.AppendLine("        }");
        source.AppendLine("    }");
        foreach (var page in pages)
        {
            source.AppendLine($"    private bool Page_{page.Key:X2}()");
            source.AppendLine("    {");
            source.AppendLine("        switch (PC)");
            source.AppendLine("        {");
            source.Append(page.Value);
            source.AppendLine("            default: return false;");
            source.AppendLine("        }");
            source.AppendLine("    }");
        }
        source.AppendLine("}");
        File.WriteAllText(Path.Combine(root, "Game", "TranslatedCode.cs"), source.ToString());
        using var arithmetic = typeof(CodeTranslation).Assembly.GetManifestResourceStream("NmosArithmetic.cs") ?? throw new InvalidOperationException("Missing arithmetic template.");
        using var reader = new StreamReader(arithmetic);
        File.WriteAllText(Path.Combine(root, "Game", "NmosArithmetic.cs"), reader.ReadToEnd().Replace("namespace JollyC64GameAnalyser.Core.CPU", $"namespace {name}"));
        string data = Directory.CreateDirectory(Path.Combine(root, "Assets", "Data")).FullName;
        File.WriteAllText(Path.Combine(data, "translation.json"), JsonSerializer.Serialize(report, ProjectExporter.JsonOptions));
        ControlFlowReport.Write(data, trace);
        SemanticReconstruction.Write(root, name, trace);
        var candidates = trace.BankReferences.Where(x => x.Key.Bank == "RAM" && !trace.Code[x.Key.Address] && x.Key.Address >= 2 && (x.Key.Address < 0x100 || x.Key.Address >= 0x200))
            .GroupBy(x => x.Key.Address).Select(g => new { Address = g.Key, Reads = g.Where(x => x.Key.Kind == "Read").Sum(x => x.Value), Writes = g.Where(x => x.Key.Kind == "Write").Sum(x => x.Value), ReferencingInstructions = g.Select(x => x.Key.Pc).Distinct().Count() })
            .OrderByDescending(x => x.Writes).ThenByDescending(x => x.Reads).ToArray();
        File.WriteAllText(Path.Combine(data, "memory-candidates.json"), JsonSerializer.Serialize(candidates, ProjectExporter.JsonOptions));
    }

    private static string? ShiftStatement(Instruction op, string? address)
    {
        int kind = op.Mnemonic switch { "ASL" => 0, "ROL" => 1, "LSR" => 2, _ => 3 };
        if (op.Mode == AddressingMode.Accumulator) return $"A = Shift(A, {kind});";
        return address is null ? null : $"ushort target = {address};\nWrite(target, Shift(Read(target), {kind}));";
    }

    private static string? Translate(ushort pc, byte[] bytes, Instruction op)
    {
        int b = bytes.Length > 1 ? bytes[1] : 0;
        int w = bytes.Length > 2 ? b | bytes[2] << 8 : b;
        string next = $"PC = 0x{unchecked((ushort)(pc + op.Size)):X4};";
        string? address = op.Mode switch
        {
            AddressingMode.ZeroPage or AddressingMode.Absolute => $"0x{w:X4}",
            AddressingMode.ZeroPageX => $"unchecked((byte)(0x{b:X2} + X))",
            AddressingMode.ZeroPageY => $"unchecked((byte)(0x{b:X2} + Y))",
            AddressingMode.AbsoluteX => $"unchecked((ushort)(0x{w:X4} + X))",
            AddressingMode.AbsoluteY => $"unchecked((ushort)(0x{w:X4} + Y))",
            AddressingMode.IndexedIndirect => $"ZpWord(unchecked((byte)(0x{b:X2} + X)))",
            AddressingMode.IndirectIndexed => $"unchecked((ushort)(ZpWord(0x{b:X2}) + Y))",
            _ => null
        };
        string? value = op.Mode == AddressingMode.Immediate ? $"0x{b:X2}" : address is null ? null : $"Read({address})";
        string? statement = op.Mnemonic switch
        {
            "LDA" or "LDX" or "LDY" when value is not null => $"{op.Mnemonic[2]} = NZ({value});",
            "STA" or "STX" or "STY" when address is not null => $"Write({address}, {op.Mnemonic[2]});",
            "AND" when value is not null => $"A = NZ((byte)(A & {value}));",
            "ORA" when value is not null => $"A = NZ((byte)(A | {value}));",
            "EOR" when value is not null => $"A = NZ((byte)(A ^ {value}));",
            "ADC" or "SBC" when value is not null => $"Arithmetic({value}, { (op.Mnemonic == "SBC" ? "true" : "false") });",
            "CMP" or "CPX" or "CPY" when value is not null => $"Compare({(op.Mnemonic == "CMP" ? 'A' : op.Mnemonic[2])}, {value});",
            "BIT" when value is not null => $"Bit({value});",
            "INC" or "DEC" when address is not null => $"ushort target = {address};\nWrite(target, NZ(unchecked((byte)(Read(target) {(op.Mnemonic == "INC" ? "+" : "-")} 1))));",
            "ASL" or "ROL" or "LSR" or "ROR" => ShiftStatement(op, address),
            "PHP" => "Push((byte)(P | 0x30));",
            "PLP" => "P = (byte)((Pop() & 0xEF) | 0x20);",
            "TAX" => "X = NZ(A);", "TAY" => "Y = NZ(A);", "TXA" => "A = NZ(X);", "TYA" => "A = NZ(Y);",
            "TSX" => "X = NZ(SP);", "TXS" => "SP = X;",
            "INX" => "X = NZ(unchecked((byte)(X + 1)));", "INY" => "Y = NZ(unchecked((byte)(Y + 1)));",
            "DEX" => "X = NZ(unchecked((byte)(X - 1)));", "DEY" => "Y = NZ(unchecked((byte)(Y - 1)));",
            "CLC" => "P = (byte)(P & 0xFE);", "SEC" => "P |= 1;", "CLI" => "P = (byte)(P & 0xFB);", "SEI" => "P |= 4;",
            "CLD" => "P = (byte)(P & 0xF7);", "SED" => "P |= 8;", "CLV" => "P = (byte)(P & 0xBF);",
            "PHA" => "Push(A);", "PLA" => "A = NZ(Pop());", "NOP" when bytes[0] == 0xEA => "",
            _ => null
        };
        if (statement is not null) return statement + "\n" + next;
        if (op.Mnemonic == "JMP" && op.Mode == AddressingMode.Absolute) return $"PC = 0x{w:X4};";
        if (op.Mnemonic == "JMP" && op.Mode == AddressingMode.Indirect) return $"PC = (ushort)(Read(0x{w:X4}) | (Read(0x{((w & 0xFF00) | ((w + 1) & 255)):X4}) << 8));";
        if (op.Mnemonic == "RTI") return "P = (byte)((Pop() & 0xEF) | 0x20);\nbyte low = Pop();\nPC = (ushort)(low | (Pop() << 8));";
        if (op.Mnemonic == "BRK")
        {
            ushort ret = unchecked((ushort)(pc + 2));
            return $"Push(0x{ret >> 8:X2});\nPush(0x{ret & 255:X2});\nPush((byte)(P | 0x30));\nP |= 4;\nPC = (ushort)(Read(0xFFFE) | (Read(0xFFFF) << 8));";
        }
        if (op.Mnemonic == "JSR")
        {
            ushort ret = unchecked((ushort)(pc + 2));
            return $"Push(0x{ret >> 8:X2});\nPush(0x{ret & 255:X2});\nPC = 0x{w:X4};";
        }
        if (op.Mnemonic == "RTS") return "byte low = Pop();\nPC = unchecked((ushort)((low | (Pop() << 8)) + 1));";
        string? condition = op.Mnemonic switch
        {
            "BCC" => "(P & 1) == 0", "BCS" => "(P & 1) != 0", "BEQ" => "(P & 2) != 0", "BNE" => "(P & 2) == 0",
            "BMI" => "(P & 128) != 0", "BPL" => "(P & 128) == 0", "BVC" => "(P & 64) == 0", "BVS" => "(P & 64) != 0", _ => null
        };
        if (condition is not null) return $"if ({condition}) PC = 0x{unchecked((ushort)(pc + 2 + (sbyte)b)):X4};\nelse {next}";
        return null;
    }
}
