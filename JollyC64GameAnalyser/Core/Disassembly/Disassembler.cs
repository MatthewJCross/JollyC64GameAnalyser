using JollyC64GameAnalyser.Core.CPU;
using JollyC64GameAnalyser.Models.Disassembly;

namespace JollyC64GameAnalyser.Core.Disassembly
{
    public static class Disassembler
    {
        public static DisassemblyLine Decode(byte[] memory, ushort address, ushort? pc = null)
        {
            if (memory.Length != 65536) 
                throw new ArgumentException("Expected 64 KB RAM.");

            return Decode(a => memory[a], address, pc);
        }

        public static DisassemblyLine Decode(Func<ushort, byte> peek, ushort address, ushort? pc = null)
        {
            byte Read(int offset) => peek(unchecked((ushort)(address + offset)));
            var op = InstructionSet.Instructions[Read(0)];
            byte b = Read(1);
            ushort w = (ushort)(b | (Read(2) << 8));
            ushort branch = unchecked((ushort)(address + 2 + (sbyte)b));
            string operand = op.Mode switch
            {
                AddressingMode.Accumulator => "A",
                AddressingMode.Immediate => $"#${b:X2}",
                AddressingMode.ZeroPage => $"${b:X2}",
                AddressingMode.ZeroPageX => $"${b:X2},X",
                AddressingMode.ZeroPageY => $"${b:X2},Y",
                AddressingMode.Relative => $"${branch:X4}",
                AddressingMode.Absolute => $"${w:X4}",
                AddressingMode.AbsoluteX => $"${w:X4},X",
                AddressingMode.AbsoluteY => $"${w:X4},Y",
                AddressingMode.Indirect => $"(${w:X4})",
                AddressingMode.IndexedIndirect => $"(${b:X2},X)",
                AddressingMode.IndirectIndexed => $"(${b:X2}),Y",
                _ => ""
            };

            ushort? target = op.Mode == AddressingMode.Relative ? branch : op.Mode == AddressingMode.Absolute && (op.Mnemonic is "JMP" or "JSR") ? w : null;
            if (op.Mnemonic == "JMP" && op.Mode == AddressingMode.Indirect) 
                target = (ushort)(peek(w) | peek((ushort)((w & 0xff00) | ((w + 1) & 255))) << 8);

            return new(address, string.Join(" ", Enumerable.Range(0, op.Size).Select(i => Read(i).ToString("X2"))), op.Mnemonic, operand, op.Cycles, target, address == pc);
        }

        public static IEnumerable<DisassemblyLine> DecodeRange(byte[] memory, ushort address, int count, ushort? pc = null)
        {
            for (int i = 0; i < count; i++)
            {
                var line = Decode(memory, address, pc);
                yield return line;
                address = unchecked((ushort)(address + InstructionSet.Instructions[memory[address]].Size));
            }
        }
    }
}