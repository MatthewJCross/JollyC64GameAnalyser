using JollyC64GameAnalyser.Core.Bus;

// Synthetic packed BASIC header; no copyrighted game payload required.
byte[] prg = new byte[0xA7D7];
byte[] header = [1, 8, 0x0B, 8, 0x90, 6, 0x9E, 50, 48, 52, 57, 0, 0xA0, 0];
header.CopyTo(prg, 0);
if (!C64Startup.TryGetSimpleSys(prg, out ushort entry) || entry != 0x0801)
    throw new Exception("Packed BASIC header trampoline not recognised.");
prg[4] = 0xB0;
if (C64Startup.TryGetSimpleSys(prg, out _))
    throw new Exception("Unsafe branch accepted.");
prg[4] = 0x90;
prg[5] = 5;
if (C64Startup.TryGetSimpleSys(prg, out _))
    throw new Exception("Incorrect branch destination accepted.");
Console.WriteLine("Startup recognition checks passed.");
