using JollyC64GameAnalyser.Core.Bus;
using JollyC64GameAnalyser.Core.CPU;
using JollyC64GameAnalyser.Core.Disassembly;

namespace JollyC64GameAnalyser.Core.Debugging
{
    public sealed class DebugSession(byte[] memory, Cpu6502 cpu, AnalysisBus bus)
    {
        public HashSet<ushort> Breakpoints { get; } = new();
        public Queue<string> Trace { get; } = new();
        public bool TraceEnabled
        {
            get;
            set;
        }

        public string Execute(int limit, CancellationToken token, ushort? target = null, bool single = false)
        {
            for (int i = 0; i < limit; i++)
            {
                if (token.IsCancellationRequested) 
                    return "Paused";

                if (cpu.IsHalted) 
                    return "CPU halted";

                if (i > 0 && target == cpu.PC) 
                    return "Step target reached";

                if (!single && Breakpoints.Contains(cpu.PC))
                    return $"Breakpoint ${cpu.PC:X4}";

                bus.Hit = null;
                if (TraceEnabled)
                {
                    Trace.Enqueue(Disassembler.Decode(bus.Peek, cpu.PC).Assembly);
                    if (Trace.Count > 2000) 
                        Trace.Dequeue();
                }

                bus.Execute(cpu);
                if (bus.Hit is string hit) 
                    return hit;
            }

            return single ? "Step complete" : "Instruction limit reached";
        }
    }
}