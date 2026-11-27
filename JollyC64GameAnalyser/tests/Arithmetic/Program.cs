using System;
using JollyC64GameAnalyser.Core.CPU;
for (int a = 0; a < 100; a++)
for (int b = 0; b < 100; b++)
for (int c = 0; c < 2; c++)
foreach (bool subtract in new[] { false, true })
{
    int expected = subtract ? a - b - (1 - c) : a + b + c;
    bool carry = subtract ? expected >= 0 : expected >= 100;
    int wrapped = (expected + 100) % 100;
    var actual = NmosArithmetic.Execute(Bcd(a), Bcd(b), (byte)(8 | c), subtract);
    if (actual.A != Bcd(wrapped) || ((actual.P & 1) != 0) != carry)
        throw new Exception($"BCD mismatch: {a}, {b}, {c}, {subtract}");
}
Console.WriteLine("40,000 valid BCD result/carry checks passed.");
static byte Bcd(int value) => (byte)((value / 10 << 4) | (value % 10));
