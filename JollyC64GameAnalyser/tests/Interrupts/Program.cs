using JollyC64GameAnalyser.Core.CPU;
using JollyC64GameAnalyser.Core.Bus;
var bus = new TestBus();
var cpu = new Cpu6502(bus);
void Check(bool ok) { if (!ok) throw new Exception("CPU regression failed"); }
bus.Data[0xFFFE] = 0x00;
bus.Data[0xFFFF] = 0x90;
bus.Data[0x9000] = 0x40;
foreach (byte sp in new byte[] { 0, 1, 0xFD, 0xFF })
{
    cpu.PC = 0x8000;
    cpu.SP = sp;
    cpu.P = 0x20;
    cpu.InterruptRequest();
    Check(cpu.PC == 0x9000 && bus.Data[0x100 | unchecked((byte)(sp - 2))] == 0x20);
    cpu.ExecuteInstruction();
    Check(cpu.PC == 0x8000 && cpu.SP == sp);
    bus.Data[0x8000] = 0;
    cpu.ExecuteInstruction();
    Check(bus.Data[0x100 | unchecked((byte)(sp - 2))] == 0x30);
    cpu.ExecuteInstruction();
    Check(cpu.PC == 0x8002 && cpu.SP == sp);
}
cpu.PC = 0x8000;
bus.Data[0x8000] = 0xEE;
bus.Data[0x8001] = 0x19;
bus.Data[0x8002] = 0xD0;
bus.Data[0xD019] = 0x81;
bus.Writes.Clear();
cpu.ExecuteInstruction();
Check(bus.Writes.SequenceEqual(new (ushort, byte)[] { (0xD019, 0x81), (0xD019, 0x82) }));
Console.WriteLine("IRQ/BRK/RTI stack and RMW tests passed");
sealed class TestBus : IBus
{
    public byte[] Data = new byte[65536];
    public List<(ushort, byte)> Writes = new();
    public byte Read(ushort address) => Data[address];
    public void Write(ushort address, byte value) { Data[address] = value; Writes.Add((address, value)); }
}
