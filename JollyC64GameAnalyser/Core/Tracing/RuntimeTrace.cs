using JollyC64GameAnalyser.Core.CPU;
namespace JollyC64GameAnalyser.Core.Tracing;
public sealed class RuntimeTrace
{
    public Dictionary<string, long> ExecutionBanks { get; } = new();
    public Dictionary<ushort, long> NativeRamExecutions { get; } = new();
    public Dictionary<ushort, byte[]> NativeRamInstructions { get; } = new();
    public HashSet<ushort> NativeVariableInstructions { get; } = new();
    public Dictionary<ushort, long> NativeRamCalls { get; } = new();
    public Dictionary<ushort, byte[]> ObservedInstructions { get; } = new();
    public HashSet<ushort> AmbiguousInstructions { get; } = new();
    public long[] Reads {get;} = new long[65536];
    public long[] Writes {get;} = new long[65536];
    public long[] Executions {get;} = new long[65536];
    public bool[] Code {get;} = new bool[65536];
    public bool[] ModifiedCode {get;} = new bool[65536];
    public byte[] Baseline {get;}
    public Dictionary<(ushort Pc, ushort Address, string Kind),long> References {get;} = new();
    public Queue<string> Recent {get;} = new();
    public long DroppedReferences {get;
        private set;}
    public Dictionary<(ushort Pc,string PcBank,ushort Address,string Bank,string Kind),long> BankReferences {get;}=new();
    public Dictionary<(ushort Pc, ushort Address), bool> NativeBankedReads { get; } = new();
    public Dictionary<(ushort Pc, ushort Target, string Bank), long> NativeIndirectJumps { get; } = new();
    public Dictionary<(string Kind, ushort From, ushort Target, string Bank), long> NativeInterrupts { get; } = new();
    public long Sequence { get; private set; }
    public long[] LastRamChange { get; } = new long[65536];
    public Dictionary<ushort, long> FirstRamInterrupt { get; } = new();
    public sealed record InterruptSample(string Kind, ushort From, ushort Target, int Cycle, byte A, byte X, byte Y, byte P, byte SP, int Raster, byte Port, byte Ddr);
    public sealed record Boundary(InterruptSample Entry, byte[] Ram, object Hardware);
    public sealed record InstructionTiming(ushort Address, int Cycles, byte Joystick1, byte Joystick2, ulong KeyboardMatrix);
    public sealed record InterruptRun(Boundary Before, Boundary After, IReadOnlyList<InstructionTiming> Timing);
    public sealed record FrameInterval(Boundary Before, Boundary After, IReadOnlyList<InstructionTiming> Timing, bool Truncated);
    public List<FrameInterval> NativeFrameIntervals { get; } = new();
    private Boundary? frameStart;
    private readonly List<InstructionTiming> frameTiming = new();
    private bool frameTruncated;
    private readonly List<InstructionTiming> interruptTiming = new();
    public void RecordInstructionTiming(ushort address, int cycles, JollyC64GameAnalyser.Core.Hardware.C64Hardware hardware)
    {
        if (frameStart != null)
        {
            if (frameTiming.Count < 65536) frameTiming.Add(new(address, cycles, hardware.Joystick1, hardware.Joystick2, hardware.KeyboardMatrix));
            else frameTruncated = true;
        }
        if (interruptStack.Count == 1 && interruptStack.Peek().Start != null && interruptTiming.Count < 65536)
            interruptTiming.Add(new(address, cycles, hardware.Joystick1, hardware.Joystick2, hardware.KeyboardMatrix));
    }
    public List<InterruptRun> NativeInterruptRuns { get; } = new();
    private readonly Stack<(ushort From, byte SP, Boundary? Start)> interruptStack = new();
    public void RecordInterruptReturn(Cpu6502 cpu, JollyC64GameAnalyser.Core.Hardware.C64Hardware hardware, byte[] memory)
    {
        if (!interruptStack.TryPop(out var pending)) return;
        if (pending.From != cpu.PC || unchecked((byte)(pending.SP + 3)) != cpu.SP) { interruptStack.Clear(); return; }
        if (pending.Start is not { } start) return;
        var sample = new InterruptSample(start.Entry.Kind, cpu.PC, start.Entry.Target, cpu.Cycles, cpu.A, cpu.X, cpu.Y, cpu.P, cpu.SP, hardware.Raster, hardware.Port, hardware.Ddr);
        if (NativeInterruptRuns.Count == 8) NativeInterruptRuns.RemoveAt(0);
        NativeInterruptRuns.Add(new(start, new(sample, (byte[])memory.Clone(), hardware.CaptureNativeState()), interruptTiming.ToArray()));
    }
    public List<Boundary> NativeBoundaries { get; } = new();
    public Dictionary<ushort, InterruptSample> NativeInterruptSamples { get; } = new();
    public void RecordInterrupt(string kind, ushort from, ushort target, string bank, Cpu6502? cpu = null, JollyC64GameAnalyser.Core.Hardware.C64Hardware? hardware = null, byte[]? memory = null)
    {
        var key = (kind, from, target, bank);
        NativeInterrupts[key] = NativeInterrupts.GetValueOrDefault(key) + 1;
        Boundary? start = null;
        if (bank == "RAM")
        {
            FirstRamInterrupt.TryAdd(target, Sequence);
            if (cpu != null && hardware != null)
                {
                var sample = new InterruptSample(kind, from, target, cpu.Cycles, cpu.A, cpu.X, cpu.Y, cpu.P, cpu.SP, hardware.Raster, hardware.Port, hardware.Ddr);
                NativeInterruptSamples[target] = sample;
                if (memory is { Length: 65536 })
                {
                    if (NativeBoundaries.Count == 8) NativeBoundaries.RemoveAt(0);
                    start = new(sample, (byte[])memory.Clone(), hardware.CaptureNativeState());
                    NativeBoundaries.Add(start);
                    if (interruptStack.Count == 0)
                    {
                        if (frameStart != null && frameStart.Entry.Target == target && frameStart.Entry.Kind == kind)
                        {
                            if (NativeFrameIntervals.Count == 500) NativeFrameIntervals.RemoveAt(0);
                            NativeFrameIntervals.Add(new(frameStart, start, frameTiming.ToArray(), frameTruncated));
                        }
                        frameStart = start;
                        frameTiming.Clear();
                        frameTruncated = false;
                    }
                }
            }
        }
        if (cpu != null) { if (interruptStack.Count == 0) interruptTiming.Clear(); if (interruptStack.Count >= 256) interruptStack.Clear(); interruptStack.Push((from, cpu.SP, start)); }
    }
    public sealed record CallSample(ushort Caller, ushort Target, int Cycle, byte A, byte X, byte Y, byte P, byte SP);
    public Dictionary<ushort, List<CallSample>> NativeCallSamples { get; } = new();
    public void RecordCallSample(ushort caller, Cpu6502 cpu)
    {
        if (!NativeCallSamples.TryGetValue(cpu.PC, out var samples))
        {
            if (NativeCallSamples.Count >= 512) return;
            NativeCallSamples[cpu.PC] = samples = new();
        }
        if (samples.Count == 128) samples.RemoveAt(0);
        samples.Add(new(caller, cpu.PC, cpu.Cycles, cpu.A, cpu.X, cpu.Y, cpu.P, cpu.SP));
    }
    private bool indirectJump;
    string pcBank="RAM";
    ushort pc;
     bool active;
    public RuntimeTrace(byte[] memory) => Baseline=(byte[])memory.Clone();
    public void Begin(ushort address, byte[] memory, Func<ushort,byte>? peek=null,string bank="RAM")
    {
        Sequence++;
        pc=address;
         pcBank=bank;
         active=true;
         Executions[pc]++;
        ExecutionBanks[bank] = ExecutionBanks.GetValueOrDefault(bank) + 1;
        byte opcode=peek?.Invoke(pc)??memory[pc];
        var op=InstructionSet.Instructions[opcode];
        indirectJump = bank == "RAM" && opcode == 0x6C;
        if (bank == "RAM")
        {
            NativeRamExecutions[pc] = NativeRamExecutions.GetValueOrDefault(pc) + 1;
            var bytes = new byte[op.Size];
            for (int i = 0; i < bytes.Length; i++)
            {
                ushort location = unchecked((ushort)(pc + i));
                bytes[i] = peek?.Invoke(location) ?? memory[location];
            }
            if (NativeRamInstructions.TryGetValue(pc, out var nativePrevious))
            {
                if (!nativePrevious.AsSpan().SequenceEqual(bytes)) NativeVariableInstructions.Add(pc);
            }
            else NativeRamInstructions.Add(pc, bytes);
            if (ObservedInstructions.TryGetValue(pc, out var previous))
            {
                if (!previous.AsSpan().SequenceEqual(bytes)) AmbiguousInstructions.Add(pc);
            }
            else ObservedInstructions.Add(pc, bytes);
        }
        else AmbiguousInstructions.Add(pc);
        for(int i=0;i<op.Size;i++) Code[unchecked((ushort)(pc+i))]=true;
        if(Recent.Count>=4096)Recent.Dequeue();
        Recent.Enqueue($"{pc:X4},{opcode:X2},{op.Mnemonic}");
    }
    public void End(ushort next, bool call, string nextBank = "RAM") { if(call) Add(next,"Call");
        if (call && pcBank == "RAM" && nextBank == "RAM")
            NativeRamCalls[next] = NativeRamCalls.GetValueOrDefault(next) + 1;
        if (indirectJump)
        {
            var key = (pc, next, nextBank);
            NativeIndirectJumps[key] = NativeIndirectJumps.GetValueOrDefault(key) + 1;
        }
         active=false; }
    public void Access(ushort address,bool write,bool changed=false,string bank="RAM", bool? ramChanged = null)
    {
        if(!active)return;
        if(write){Writes[address]++;
            if ((ramChanged ?? changed) && bank == "RAM") LastRamChange[address] = Sequence;
            if(changed&&Code[address])ModifiedCode[address]=true;}else Reads[address]++;
        if (!write && pcBank == "RAM" && (address is >= 0xA000 and < 0xC000 or >= 0xE000))
        {
            var readKey = (pc, address);
            NativeBankedReads[readKey] = bank == "RAM" && NativeBankedReads.GetValueOrDefault(readKey, true);
        }
        string kind=write?"Write":"Read";
         Add(address,kind);
        var key=(pc,pcBank,address,bank,kind);
        if(BankReferences.TryGetValue(key,out long count))BankReferences[key]=count+1;
        else if(BankReferences.Count<250000)BankReferences.Add(key,1);
    }
    void Add(ushort address,string kind)
    {
        var key=(pc,address,kind);
        if(References.TryGetValue(key,out long n))References[key]=n+1;
        else if(References.Count<250000)References.Add(key,1);
        else DroppedReferences++;
    }
}
