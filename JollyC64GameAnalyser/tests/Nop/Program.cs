using JollyC64GameAnalyser.Core.CPU;
using JollyC64GameAnalyser.Core.Bus;

var bus = new TestBus();
var cpu = new Cpu6502(bus);
int count = 0;
foreach (var op in InstructionSet.Instructions.Where(op => op.Mnemonic == "NOP"))
{
    foreach (byte x in new byte[] { 0, 0xD2 })
    {
        cpu.PC = 0x3800;
        cpu.A = 0x37;
        cpu.X = x;
        cpu.Y = 1;
        cpu.P = 0x20;
        cpu.SP = 0xF3;
        bus.Data[0x3800] = op.Opcode;
        bus.Data[0x3801] = 0x8E;
        bus.Data[0x3802] = 0x44;
        bus.Data[0x3803] = 0xA2;
        bus.Data[0x3804] = 0x12;
        bus.Reads.Clear();
        int cycles = cpu.ExecuteInstruction();
        int expectedCycles = op.Cycles + (op.Mode == AddressingMode.AbsoluteX && x != 0 ? 1 : 0);
        if (cpu.PC != 0x3800 + op.Size || cycles != expectedCycles || cpu.A != 0x37 || cpu.X != x || cpu.Y != 1 || cpu.P != 0x20 || cpu.SP != 0xF3 || cpu.IsHalted)
        {
            throw new Exception($"NOP ${op.Opcode:X2} X={x:X2} failed");
        }
        ushort[] expectedReads = op.Mode switch
        {
            AddressingMode.Implied => new ushort[] { 0x3800, 0x3801 },
            AddressingMode.Immediate => new ushort[] { 0x3800, 0x3801 },
            AddressingMode.ZeroPage => new ushort[] { 0x3800, 0x3801, 0x008E },
            AddressingMode.ZeroPageX => new ushort[] { 0x3800, 0x3801, 0x008E, unchecked((byte)(0x8E + x)) },
            AddressingMode.Absolute => new ushort[] { 0x3800, 0x3801, 0x3802, 0x448E },
            AddressingMode.AbsoluteX when x == 0 => new ushort[] { 0x3800, 0x3801, 0x3802, 0x448E },
            AddressingMode.AbsoluteX => new ushort[] { 0x3800, 0x3801, 0x3802, 0x4460, 0x4560 },
            _ => throw new Exception("Unexpected NOP mode")
        };
        if (!bus.Reads.SequenceEqual(expectedReads))
        {
            throw new Exception($"NOP ${op.Opcode:X2} bus reads failed");
        }
        if (op.Opcode == 0x1C)
        {
            cpu.ExecuteInstruction();
            if (cpu.X != 0x12 || cpu.PC != 0x3805 || cpu.IsHalted)
            {
                throw new Exception("JSW2 halt reproduction failed");
            }
        }
        count++;
    }
}
Console.WriteLine($"{count} NOP regression cases passed");

sealed class TestBus : IBus
{
    public byte[] Data = new byte[65536];
    public List<ushort> Reads = new();
    public byte Read(ushort address)
    {
        Reads.Add(address);
        return Data[address];
    }
    public void Write(ushort address, byte value)
    {
        throw new Exception("Unexpected NOP write");
    }
}
