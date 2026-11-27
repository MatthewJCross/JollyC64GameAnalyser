using JollyC64GameAnalyser.Core.Hardware;
var hardware = new C64Hardware(new byte[65536], new byte[8192], new byte[8192], new byte[4096]);
void Check(int address, int expected)
{
    int actual = hardware.Read((ushort)address);
    if (actual != expected)
        throw new Exception($"{address:X4}: expected {expected:X2}, got {actual:X2}");
}
foreach (byte mask in new byte[] { 0, 1, 2, 4, 8, 16, 20, 31 })
{
    hardware.Joystick2 = mask;
    Check(0xDC00, 255 & ~mask);
    Check(0xDC01, 255);
    hardware.Joystick2 = 0;
    hardware.Joystick1 = mask;
    Check(0xDC01, 255 & ~mask);
    hardware.Joystick1 = 0;
}
hardware.KeyboardMatrix = 1UL << 10;
hardware.Cia1.Write(2, 255);
hardware.Cia1.Write(0, 253);
Check(0xDC01, 251);
hardware.Cia1.Write(2, 0);
hardware.Cia1.Write(3, 255);
hardware.Cia1.Write(1, 251);
Check(0xDC00, 253);
Console.WriteLine("CIA input tests passed.");
