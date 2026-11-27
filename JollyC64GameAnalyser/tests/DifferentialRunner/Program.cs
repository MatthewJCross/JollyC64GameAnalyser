using JollyC64GameAnalyser.Core.CPU;
using JollyC64GameAnalyser.Core.Bus;
using DifferentialGenerated;

var random = new Random(6502);
int passed = 0, failed = 0, skipped = 0;
foreach (var op in InstructionSet.Instructions)
{
    for (int trial = 0; trial < 32; trial++)
    {
        var memory = new byte[65536];
        random.NextBytes(memory);
        ushort pc = (ushort)(0x4000 + op.Opcode * 4);
        memory[pc] = op.Opcode;
        memory[pc + 1] = 0xFF;
        memory[pc + 2] = 0x20;
        var left = new Ram((byte[])memory.Clone());
        var right = new Ram((byte[])memory.Clone());
        var cpu = new Cpu6502(left) { PC = pc, A = (byte)random.Next(256), X = (byte)random.Next(256), Y = (byte)random.Next(256), SP = (byte)random.Next(256), P = (byte)((random.Next(256) & 0xEF) | 0x20) };
        var translated = new TranslatedCode(right.Read, right.Write) { PC = pc, A = cpu.A, X = cpu.X, Y = cpu.Y, SP = cpu.SP, P = cpu.P };
        if (!translated.Step()) { skipped++; continue; }
        cpu.ExecuteInstruction();
        if (cpu.PC == translated.PC && cpu.A == translated.A && cpu.X == translated.X && cpu.Y == translated.Y && cpu.SP == translated.SP && cpu.P == translated.P && left.Bytes.AsSpan().SequenceEqual(right.Bytes)) passed++;
        else { failed++; Console.WriteLine($"Mismatch {op.Opcode:X2} {op.Mnemonic} trial {trial}: PC {cpu.PC:X4}/{translated.PC:X4}, P {cpu.P:X2}/{translated.P:X2}"); }
    }
}
Console.WriteLine($"Passed {passed}; failed {failed}; unsupported {skipped}");
return failed == 0 ? 0 : 1;
sealed class Ram(byte[] bytes) : IBus
{
    public byte[] Bytes { get; } = bytes;
    public byte Read(ushort address) => Bytes[address];
    public void Write(ushort address, byte value) => Bytes[address] = value;
}
