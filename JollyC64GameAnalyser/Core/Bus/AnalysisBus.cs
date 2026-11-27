using JollyC64GameAnalyser.Core.Hardware;

namespace JollyC64GameAnalyser.Core.Bus
{
    public sealed class AnalysisBus(byte[] memory) : IBus
    {
        public C64Hardware? Hardware { get; set; }
        public VirtualDisk? Disk { get; set; }
        bool nmi;
        public byte Peek(ushort a) => Hardware?.Read(a, true) ?? memory[a];
        public byte[] Visible() => Enumerable.Range(0, 65536).Select(a => Peek((ushort)a)).ToArray();
        public JollyC64GameAnalyser.Core.Tracing.RuntimeTrace? Runtime
        {
            get;
            set;
        }

        public void Execute(JollyC64GameAnalyser.Core.CPU.Cpu6502 cpu)
        {
            var trace = Runtime;
            var hw = Hardware;
            if (hw != null)
            {
                bool edge = hw.Nmi && !nmi;
                nmi = hw.Nmi;
                if (edge)
                {
                    hw.Tick(cpu.NonMaskableInterrupt());
                    return;
                }

                if (hw.Irq && (cpu.P & 4) == 0)
                {
                    hw.Tick(cpu.InterruptRequest());
                    return;
                }
            }

            if (hw is not null && Disk?.TryLoad(cpu, hw, memory) == true)
            {
                hw.Tick(6);
                return;
            }

            var call = Peek(cpu.PC) == 0x20;
            trace?.Begin(cpu.PC, memory, Peek, hw?.Bank(cpu.PC) ?? "RAM");
            int before = cpu.Cycles;
            try
            {
                int cycles = cpu.ExecuteInstruction();
                hw?.Tick(Math.Max(cycles, unchecked(cpu.Cycles - before)));
            }
            finally 
            { 
                trace?.End(cpu.PC, call); 
            }
        }

        public ushort? ReadWatch { get; set; }
        public ushort? WriteWatch { get; set; }
        public string? Hit { get; set; }

        public byte Read(ushort address)
        {
            Runtime?.Access(address, false, false, Hardware?.Bank(address) ?? "RAM");
            if (ReadWatch == address) 
                Hit ??= $"Read watchpoint ${address:X4}";

            return Hardware?.Read(address) ?? memory[address];
        }

        public void Write(ushort address, byte value)
        {
            Runtime?.Access(address, true, Peek(address) != value, Hardware?.Bank(address, true) ?? "RAM");
            if (Hardware != null) 
                Hardware.Write(address, value);
            else
                memory[address] = value;

            if (WriteWatch == address)
                Hit ??= $"Write watchpoint ${address:X4} = ${value:X2}";
        }
    }
}