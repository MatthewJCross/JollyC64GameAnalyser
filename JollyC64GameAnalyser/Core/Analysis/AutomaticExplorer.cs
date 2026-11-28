using JollyC64GameAnalyser.Core.Bus;
using JollyC64GameAnalyser.Core.CPU;
using JollyC64GameAnalyser.Core.Export;
using JollyC64GameAnalyser.Core.Tracing;

namespace JollyC64GameAnalyser.Core.Analysis
{
    public sealed record ExplorationResult(string Reason, AssetRange[] Sprites, int ChangedExecutedBytes, int Observations);

    public static class AutomaticExplorer
    {
        public static ExplorationResult Run(Cpu6502 cpu, AnalysisBus bus, byte[] memory, RuntimeTrace trace, int limit, bool explore, CancellationToken token, bool extendedNative = false)
        {
            var sprites = new Dictionary<(int Address, string Kind, int Colour, int Mc1, int Mc2, string Bytes), AssetRange>();
            var hardware = bus.Hardware;
            byte[] inputs = [0, 16, 0, 4, 8, 1, 2, 20, 24, 0];
            int observations = 0;
            int executed = 0;
            void Observe()
            {
                if (hardware is null)
                    return;
                observations++;
                int pins = hardware.Cia2.Read(0, true) | ~hardware.Cia2.Read(2, true);
                int bank = (~pins & 3) * 16384;
                int screen = bank + (hardware.Vic[24] >> 4) * 1024;
                for (int i = 0; i < 8; i++)
                {
                    if ((hardware.Vic[21] & (1 << i)) == 0)
                        continue;

                    int address = bank + memory[screen + 1016 + i] * 64;
                    if ((bank == 0 || bank == 32768) && address >= bank + 4096 && address < bank + 8192)
                        continue;

                    string kind = (hardware.Vic[28] & (1 << i)) != 0 ? "multisprite" : "sprite";
                    int colour = hardware.Vic[39 + i] & 15;
                    int mc1 = hardware.Vic[37] & 15;
                    int mc2 = hardware.Vic[38] & 15;
                    var snapshot = memory.AsSpan(address, 64).ToArray();
                    if (!snapshot.Take(63).Any(b => b != 0)) continue;
                    var key = (address, kind, colour, mc1, mc2, Convert.ToHexString(snapshot));
                    if (sprites.Count < 512 && !sprites.ContainsKey(key))
                        sprites.Add(key, new AssetRange($"{kind}_{address:X4}_{colour:X}_{mc1:X}_{mc2:X}_{sprites.Count}", kind, address, 1, colour, mc1, mc2, Snapshot: snapshot));
                }
            }

            try
            {
                for (; executed < limit && !cpu.IsHalted; executed++)
                {
                    token.ThrowIfCancellationRequested();
                    if (hardware is not null && explore && executed % 10000 == 0)
                    {
                        // Preserve compatibility exploration; native discovery gives the intro time to finish,
                        // then holds each input long enough for multiple game frames.
                        int phase = extendedNative ? (executed - 2_000_000) / 100_000 : executed / 10000;
                        byte input = extendedNative && executed < 2_000_000 ? (byte)0 : inputs[phase % inputs.Length];
                        // Explore each port independently as well as both together.
                        int port = extendedNative && phase >= 0 ? (phase / inputs.Length) % 3 : 2;
                        hardware.Joystick1 = port == 1 ? (byte)0 : input;
                        hardware.Joystick2 = port == 0 ? (byte)0 : input;
                    }

                    bus.Execute(cpu);
                    if (executed % 256 == 0)
                        Observe();
                }

                Observe();
            }
            finally
            {
                if (hardware is not null)
                {
                    hardware.Joystick1 = 0;
                    hardware.Joystick2 = 0;
                }
            }

            int changed = Enumerable.Range(0, 65536).Count(a => trace.Code[a] && memory[a] != trace.Baseline[a]);
            var ranges = sprites.Values.ToArray();
            return new($"{(cpu.IsHalted ? "CPU halted" : "Instruction limit reached")} after {executed:N0} instructions", ranges, changed, observations);
        }
    }
}