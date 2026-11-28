using System.IO;
using System.Text;
using System.Reflection;
using System.Text.Json;
using JollyC64GameAnalyser.Core.Hardware;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using JollyC64GameAnalyser.Core.Tracing;

namespace JollyC64GameAnalyser.Core.NativeConversion;

// Analysis-only preflight. Reference boundary changes are not native execution results.
internal static class NativeFrameValidation
{
    public static string Describe(string source, RuntimeTrace trace, IReadOnlyList<RoutineCandidate> candidates, ISet<int> linked, Action<RuntimeTrace.Boundary, int>? validated = null)
    {
        var report = new StringBuilder("Native execution validation preflight\n");
        var paths = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))?.Split(Path.PathSeparator) ?? [];
        var compilation = CSharpCompilation.Create("NativeFramePreflight_" + Guid.NewGuid().ToString("N"), [CSharpSyntaxTree.ParseText(source)], paths.Select(p => MetadataReference.CreateFromFile(p)), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        report.AppendLine(emit.Success ? "Generated routine compilation: passed." : "Generated routine compilation: failed.");
        foreach (var diagnostic in emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)) report.AppendLine(diagnostic.ToString());
        var byEntry = candidates.ToDictionary(c => c.Entry);
        foreach (var group in trace.NativeBoundaries.GroupBy(b => (b.Entry.Kind, b.Entry.Target)))
        {
            var pending = new Queue<int>();
            var visited = new HashSet<int>();
            pending.Enqueue(group.Key.Target);
            while (pending.TryDequeue(out int entry))
            {
                if (!visited.Add(entry) || !byEntry.TryGetValue(entry, out var candidate)) continue;
                foreach (var instruction in candidate.Instructions.Where(i => i.Operation == Operation.Call && i.Target.HasValue)) pending.Enqueue(instruction.Target!.Value);
            }
            report.AppendLine($"{group.Key.Kind} ${group.Key.Target:X4}: unresolved dependencies: {string.Join(", ", visited.Where(e => !linked.Contains(e)).OrderBy(e => e).Select(e => $"${e:X4}"))}.");
        }
        var boundaries = trace.NativeBoundaries;
        for (int i = 1; i < boundaries.Count; i++)
        {
            var before = boundaries[i - 1];
            var after = boundaries[i];
            if (before.Entry.Target != after.Entry.Target || before.Entry.Kind != after.Entry.Kind) continue;
            var changed = Enumerable.Range(0, 65536).Where(a => before.Ram[a] != after.Ram[a]).ToArray();
            report.AppendLine($"Reference interval {i}: {after.Entry.Cycle - before.Entry.Cycle} cycles; {changed.Length} changed RAM bytes (includes foreground and stack activity).");
            foreach (int address in changed.Take(16)) report.AppendLine($"  ${address:X4}: {before.Ram[address]:X2} -> {after.Ram[address]:X2}");
        }
        Assembly? native = emit.Success ? Assembly.Load(stream.ToArray()) : null;
        foreach (var run in trace.NativeInterruptRuns)
        {
            var before = run.Before; var after = run.After;
            var changed = Enumerable.Range(0, 65536).Where(a => before.Ram[a] != after.Ram[a]).ToArray();
            report.AppendLine($"Matched IRQ/RTI ${before.Entry.Target:X4}: {after.Entry.Cycle - before.Entry.Cycle} cycles; {changed.Length} changed bytes; returned PC ${after.Entry.From:X4}.");
            foreach (int address in changed.Take(16)) report.AppendLine($"  ${address:X4}: {before.Ram[address]:X2} -> {after.Ram[address]:X2}");
            if (native != null && linked.Contains(before.Entry.Target)) CompareInterrupt(native, run, report);
            else report.AppendLine("  Native interrupt execution blocked: handler not linked or compilation failed.");
        }
        report.AppendLine("Continuous reference interval coverage (not native frame validation):");
        var knownInstructions = candidates.Where(c => linked.Contains(c.Entry)).SelectMany(c => c.Instructions).Select(i => i.Address).ToHashSet();
        if (native?.GetType("NativeRoutines")?.GetMethod("CompiledAddresses")?.Invoke(null, null) is int[] compiledAddresses)
            knownInstructions = compiledAddresses.ToHashSet();
        foreach (var interval in trace.NativeFrameIntervals)
        {
            var unknown = interval.Timing.Where(t => !knownInstructions.Contains(t.Address)).GroupBy(t => t.Address).OrderByDescending(g => g.Count()).ToArray();
            long cycles = (long)interval.After.Entry.Cycle - interval.Before.Entry.Cycle;
            long instructionCycles = interval.Timing.Sum(t => (long)t.Cycles);
            report.AppendLine($"  ${interval.Before.Entry.Target:X4}: {cycles} interval cycles; {instructionCycles} instruction cycles; {cycles - instructionCycles} non-instruction cycles; {interval.Timing.Count} instructions; truncated={interval.Truncated}; {unknown.Sum(g => g.Count())} executions outside linked instruction addresses.");
            foreach (var group in unknown.Take(24)) report.AppendLine($"    Uncovered ${group.Key:X4}: {group.Count()} executions");
        }
        int passed = 0;
        if (native != null) passed = CompareContinuous(native, trace.NativeFrameIntervals, report);
        else report.AppendLine("Continuous validation blocked by compilation failure.");
        if (passed > 0 && passed == trace.NativeFrameIntervals.Count) validated?.Invoke(trace.NativeFrameIntervals[0].Before, passed);
        report.AppendLine($"Standalone activation remains blocked pending host validation; continuous checkpoints: 10={passed >= 10}, 100={passed >= 100}, 500={passed >= 500}.");
        return report.ToString();
    }
    private static int CompareContinuous(Assembly native, IReadOnlyList<RuntimeTrace.FrameInterval> intervals, StringBuilder report)
    {
        if (intervals.Count == 0) return 0;
        int passed = 0;
        try
        {
            var method = native.GetType("NativeRoutines")?.GetMethod("Resume") ?? throw new InvalidOperationException("Compiled continuation dispatcher missing.");
            var first = intervals[0].Before;
            var ram = (byte[])first.Ram.Clone();
            var hw = new C64Hardware(ram, new byte[8192], new byte[8192], new byte[4096]);
            hw.RestoreNativeState(JsonSerializer.SerializeToElement(first.Hardware));
            if (hw.Nmi) throw new NotSupportedException("Initial NMI edge history is ambiguous.");
            var args = new List<object> { (int)first.Entry.Target, ram };
            InterruptValidationProxy? context = null;
            foreach (var parameter in method.GetParameters().Skip(2).TakeWhile(p => p.ParameterType.IsInterface))
            {
                var proxy = DispatchProxy.Create(parameter.ParameterType, typeof(InterruptValidationProxy));
                var adapter = (InterruptValidationProxy)proxy;
                adapter.Hardware = hw; adapter.Ram = ram; adapter.SP = first.Entry.SP;
                adapter.Continuous = true;
                if (parameter.ParameterType.Name == "INativeTiming") context = adapter;
                args.Add(proxy);
            }
            var ctx = context ?? throw new InvalidOperationException("Timing continuation contract missing.");
            ctx.InterruptDisabled = (first.Entry.P & 4) != 0;
            byte p = first.Entry.P;
            var state = ((int)first.Entry.Target, first.Entry.A, first.Entry.X, first.Entry.Y, (p & 1) != 0, (p & 2) != 0, (p & 128) != 0, (p & 64) != 0, (p & 8) != 0);
            int registerOffset = args.Count;
            args.AddRange(new object[8]);
            bool previousNmi = false;
            int Enter(int pc, byte flags)
            {
                bool edge = hw.Nmi && !previousNmi;
                previousNmi = hw.Nmi;
                if (!edge && (!hw.Irq || ctx.InterruptDisabled)) return pc;
                int vector = edge ? 0xFFFA : 0xFFFE;
                if (hw.Bank((ushort)vector) != "RAM" || hw.Bank((ushort)(vector + 1)) != "RAM") throw new NotSupportedException("Interrupt vector mapped to ROM.");
                ctx.PushPhysical((byte)(pc >> 8)); ctx.PushPhysical((byte)pc);
                ctx.PushPhysical((byte)(flags | 0x20 | (ctx.InterruptDisabled ? 4 : 0)));
                ctx.InterruptDisabled = true;
                int target = hw.Read((ushort)vector) | (hw.Read((ushort)(vector + 1)) << 8);
                hw.Tick(7);
                return target;
            }
            byte Flags() => (byte)((state.Item5 ? 1 : 0) | (state.Item6 ? 2 : 0) | (state.Item7 ? 128 : 0) | (state.Item8 ? 64 : 0) | (state.Item9 ? 8 : 0));
            foreach (var interval in intervals)
            {
                if (interval.Truncated) throw new NotSupportedException("Truncated reference interval.");
                ctx.ResetReference(interval.Timing);
                long targetClock = JsonSerializer.SerializeToElement(interval.After.Hardware).GetProperty("TotalCycles").GetInt64();
                // The initial snapshot is already inside the interrupt. Subsequent boundaries are entered below.
                for (int i = 0; i < interval.Timing.Count; i++)
                {
                    if (i != 0) state.Item1 = Enter(state.Item1, Flags());
                    if (hw.Bank((ushort)state.Item1) != "RAM") throw new NotSupportedException("Continuation instruction mapped outside RAM.");
                    args[0] = state.Item1;
                    args[registerOffset] = state.Item2; args[registerOffset + 1] = state.Item3; args[registerOffset + 2] = state.Item4;
                    args[registerOffset + 3] = state.Item5; args[registerOffset + 4] = state.Item6; args[registerOffset + 5] = state.Item7; args[registerOffset + 6] = state.Item8; args[registerOffset + 7] = state.Item9;
                    state = ((int, byte, byte, byte, bool, bool, bool, bool, bool))method.Invoke(null, args.ToArray())!;
                }
                int interruptedPc = state.Item1;
                state.Item1 = Enter(state.Item1, Flags());
                var expected = interval.After.Entry;
                var actualHardware = JsonSerializer.SerializeToElement(hw.CaptureNativeState());
                var expectedHardware = JsonSerializer.SerializeToElement(interval.After.Hardware);
                var hardwareDiff = expectedHardware.EnumerateObject().Where(prop => !actualHardware.TryGetProperty(prop.Name, out var value) || value.GetRawText() != prop.Value.GetRawText()).Select(prop => prop.Name).ToArray();
                int ramDiff = Enumerable.Range(0, 65536).Count(a => ram[a] != interval.After.Ram[a]);
                bool cpuMatch = interruptedPc == expected.From && state.Item1 == expected.Target && state.Item2 == expected.A && state.Item3 == expected.X && state.Item4 == expected.Y && (Flags() | (ctx.InterruptDisabled ? 4 : 0)) == (expected.P & 0xCF) && ctx.SP == expected.SP;
                bool match = cpuMatch && ramDiff == 0 && hardwareDiff.Length == 0 && hw.TotalCycles == targetClock && ctx.FirstTimingDifference == null && ctx.TraceIndex == interval.Timing.Count;
                report.AppendLine($"  Continuous native interval {passed + 1}: {(match ? "PASS" : "FAIL")}; CPU={cpuMatch}; RAM differences={ramDiff}; hardware={string.Join(", ", hardwareDiff)}; clock={hw.TotalCycles}/{targetClock}; timing={ctx.FirstTimingDifference ?? "none"}.");
                if (!match) break;
                passed++;
            }
        }
        catch (Exception ex) { report.AppendLine("  Continuous native execution stopped: " + (ex.InnerException ?? ex).Message); }
        report.AppendLine($"Continuous native intervals passed: {passed}/{intervals.Count}; no state reset between intervals.");
        return passed;
    }
    private static void CompareInterrupt(Assembly native, RuntimeTrace.InterruptRun run, StringBuilder report)
    {
        var before = run.Before; var after = run.After;
        try
        {
            var method = native.GetType("NativeRoutines")?.GetMethod($"Routine_{before.Entry.Target:X4}") ?? throw new InvalidOperationException("Native handler missing.");
            var ram = (byte[])before.Ram.Clone();
            var hardware = new C64Hardware(ram, new byte[8192], new byte[8192], new byte[4096]);
            hardware.RestoreNativeState(JsonSerializer.SerializeToElement(before.Hardware));
            byte status = ram[0x100 | unchecked((byte)(before.Entry.SP + 1))];
            if ((status & 0xCF) != (after.Entry.P & 0xCF)) throw new NotSupportedException("Original interrupt changed its stacked status.");
            var args = new List<object> { ram };
            InterruptValidationProxy? context = null;
            foreach (var parameter in method.GetParameters().Skip(1).TakeWhile(p => p.ParameterType.IsInterface))
            {
                var proxy = DispatchProxy.Create(parameter.ParameterType, typeof(InterruptValidationProxy));
                var adapter = (InterruptValidationProxy)proxy;
                adapter.Status = status;
                adapter.Hardware = hardware;
                adapter.Ram = ram; adapter.SP = before.Entry.SP; adapter.Reference = run.Timing;
                if (parameter.ParameterType.Name == "INativeTiming") context = adapter;
                args.Add(proxy);
            }
            byte p = before.Entry.P;
            args.AddRange(new object[] { before.Entry.A, before.Entry.X, before.Entry.Y, (p & 1) != 0, (p & 2) != 0, (p & 128) != 0, (p & 64) != 0, (p & 8) != 0 });
            var result = ((byte, byte, byte, bool, bool, bool, bool, bool))method.Invoke(null, args.ToArray())!;
            if (context?.Returned != true) throw new InvalidOperationException("Handler did not return through RTI.");
            if (context!.TraceIndex != run.Timing.Count) throw new InvalidOperationException("Native handler returned before reference trace ended.");
            var expected = after.Entry;
            report.AppendLine($"  Instruction trace: {context!.TraceIndex}/{run.Timing.Count}; reference-core indexed penalties omitted: {context.OmittedPenalties}; first timing difference: {context.FirstTimingDifference ?? "none"}.");
            report.AppendLine($"  Stack: SP expected ${expected.SP:X2}, native ${context.SP:X2}; {Enumerable.Range(0x100, 256).Count(a => ram[a] != after.Ram[a])} differing bytes; return PC expected ${expected.From:X4}, native ${context.ReturnPC:X4}.");
            long expectedCycles = JsonSerializer.SerializeToElement(after.Hardware).GetProperty("TotalCycles").GetInt64() - JsonSerializer.SerializeToElement(before.Hardware).GetProperty("TotalCycles").GetInt64();
            long actualCycles = hardware.TotalCycles - JsonSerializer.SerializeToElement(before.Hardware).GetProperty("TotalCycles").GetInt64();
            var actualHardware = JsonSerializer.SerializeToElement(hardware.CaptureNativeState());
            var expectedHardware = JsonSerializer.SerializeToElement(after.Hardware);
            var hardwareDifferences = expectedHardware.EnumerateObject().Where(prop => !actualHardware.TryGetProperty(prop.Name, out var value) || value.GetRawText() != prop.Value.GetRawText()).Select(prop => prop.Name).ToArray();
            report.AppendLine($"  Cycle comparison: expected {expectedCycles}, native {actualCycles}; hardware differences: {string.Join(", ", hardwareDifferences)}.");
            bool registersMatch = result == (expected.A, expected.X, expected.Y, (expected.P & 1) != 0, (expected.P & 2) != 0, (expected.P & 128) != 0, (expected.P & 64) != 0, (expected.P & 8) != 0);
            var differences = Enumerable.Range(0, 65536).Where(a => (a < 0x100 || a >= 0x200) && ram[a] != after.Ram[a]).ToArray();
            report.AppendLine($"  Native isolated IRQ: registers/flags {(registersMatch ? "match" : "differ")}; {differences.Length} non-stack RAM differences. Physical stack comparison reported separately; nested delivery not validated; reference-core timing only.");
            foreach (int address in differences.Take(16)) report.AppendLine($"    ${address:X4}: expected {after.Ram[address]:X2}, native {ram[address]:X2}");
        }
        catch (Exception ex) { report.AppendLine("  Native interrupt comparison stopped: " + (ex.InnerException ?? ex).Message); }
    }
}

// Snapshot-backed instruction-level timing; nested delivery deliberately stops at the first pending interrupt.
public class InterruptValidationProxy : DispatchProxy
{
    public byte Status { get; set; }
    public C64Hardware? Hardware { get; set; }
    public bool Returned { get; private set; }
    public byte[] Ram { get; set; } = [];
    public byte SP { get; set; }
    public int ReturnPC { get; private set; }
    public IReadOnlyList<RuntimeTrace.InstructionTiming> Reference { get; set; } = [];
    public int TraceIndex { get; private set; }
    public int OmittedPenalties { get; private set; }
    public string? FirstTimingDifference { get; private set; }
    private void Push(byte value) { Ram[0x100 | SP] = value; SP = unchecked((byte)(SP - 1)); }
    private byte Pop() { SP = unchecked((byte)(SP + 1)); return Ram[0x100 | SP]; }
    private bool disabled = true;
    public bool Continuous { get; set; }
    public bool InterruptDisabled { get => disabled; set => disabled = value; }
    public void PushPhysical(byte value) => Push(value);
    public void ResetReference(IReadOnlyList<RuntimeTrace.InstructionTiming> reference)
    {
        Reference = reference; TraceIndex = 0; FirstTimingDifference = null; OmittedPenalties = 0;
    }
    private int pendingCycles;
    private int instructionAddress;
    private bool? previousNmi;
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var hw = Hardware ?? throw new InvalidOperationException("Missing hardware snapshot.");
        int Arg(int i) => Convert.ToInt32(args![i]);
        byte Read(int address) { if (hw.Bank((ushort)address) is not ("VIC" or "CIA1" or "CIA2")) throw new NotSupportedException("I/O mapping differs."); return hw.Read((ushort)address); }
        void Write(int address, int value) { if (hw.Bank((ushort)address, true) is not ("VIC" or "SID" or "CIA1" or "CIA2")) throw new NotSupportedException("I/O mapping differs."); hw.Write((ushort)address, (byte)value); }
        int Cia(int chip) => chip == 0 ? 0xDC00 : 0xDD00;
        switch (targetMethod?.Name)
        {
            case "ReadMapped":
            case "WriteMapped":
                int mapped = Arg(1);
                bool storing = targetMethod.Name == "WriteMapped";
                if (mapped < 2 || mapped > 65535 || mapped is >= 0x100 and < 0x200 || hw.Bank((ushort)mapped, storing) is not ("RAM" or "COLOUR"))
                    throw new NotSupportedException($"Unsupported mapped access at ${instructionAddress:X4}: ${mapped:X4}.");
                if (storing) { hw.Write((ushort)mapped, (byte)Arg(2)); return null; }
                return hw.Read((ushort)mapped);
            case "ResolveRamAddress":
                int effective = Arg(0);
                bool write = (bool)args![1]!;
                if (effective < 0 || effective > 65535) throw new NotSupportedException($"Invalid effective address {effective} at ${instructionAddress:X4}.");
                string bank = hw.Bank((ushort)effective, write);
                if (bank != "RAM" || effective < 2 || effective is >= 0x100 and < 0x200)
                    throw new NotSupportedException($"Dynamic {(write ? "write" : "read")} at ${instructionAddress:X4}: effective ${effective:X4}, bank {bank}, port ${hw.Port:X2}, DDR ${hw.Ddr:X2}.");
                return effective;
            case "IndexedPenalty":
                // The analysis CPU FetchAddress does not charge indexed read penalties.
                OmittedPenalties += Arg(0); return 0;
            case "ReadStackPointer": return SP;
            case "SetStackPointer": SP = (byte)Arg(0); return null;
            case "ReadVicCollision": return Read(0xD000 + Arg(0));
            case "PushStack": Push((byte)Arg(0)); return null;
            case "PopStack": return Pop();
            case "StackStatus": return (byte)(Arg(0) | 0x30 | (disabled ? 4 : 0));
            case "BeginInstruction":
                instructionAddress = Arg(0);
                if (pendingCycles != 0) throw new InvalidOperationException("Previous native instruction not completed.");
                bool nmiEdge = hw.Nmi && previousNmi == false;
                previousNmi = hw.Nmi;
                if (!Continuous && (nmiEdge || (!disabled && hw.Irq)))
                {
                    int vector = nmiEdge ? 0xFFFA : 0xFFFE;
                    string destination = hw.Bank((ushort)vector) == "RAM" ? $"${hw.Read((ushort)vector) | (hw.Read((ushort)(vector + 1)) << 8):X4}" : "ROM vector";
                    throw new NotSupportedException($"Pending nested {(nmiEdge ? "NMI" : "IRQ")} before ${Arg(0):X4}, target {destination}; native nested delivery not implemented.");
                }
                pendingCycles = Arg(1);
                if (TraceIndex < Reference.Count)
                {
                    var reference = Reference[TraceIndex];
                    if (reference.Address != instructionAddress) throw new NotSupportedException($"Instruction path divergence at index {TraceIndex}: expected ${reference.Address:X4}, native ${instructionAddress:X4}.");
                    hw.Joystick1 = reference.Joystick1; hw.Joystick2 = reference.Joystick2; hw.KeyboardMatrix = reference.KeyboardMatrix;
                    if (reference.Cycles != pendingCycles) FirstTimingDifference ??= $"${instructionAddress:X4}: expected {reference.Cycles}, native {pendingCycles}";
                }
                else throw new NotSupportedException("Reference instruction trace exhausted.");
                TraceIndex++;
                if (pendingCycles <= 0) throw new NotSupportedException($"Missing cycle metadata at ${Arg(0):X4}.");
                return null;
            case "EndInstruction":
                if (pendingCycles <= 0) throw new InvalidOperationException("No pending native instruction.");
                hw.Tick(pendingCycles); pendingCycles = 0; return null;
            case "SetInterruptDisabled":
                disabled = (bool)args![0]!;
                return null;
            case "ReturnFromInterrupt":
                if (Returned) throw new InvalidOperationException("Repeated RTI.");
                Returned = true; byte restored = Pop(); ReturnPC = Pop() | (Pop() << 8); disabled = (restored & 4) != 0; return restored;
            case "ReadPort": return Read(Cia(Arg(0)) + Arg(1));
            case "WritePort": Write(Cia(Arg(0)) + Arg(1), Arg(2)); return null;
            case "SetPortDirection": Write(Cia(Arg(0)) + 2 + Arg(1), Arg(2)); return null;
            case "SetTimerLatch": Write(Cia(Arg(0)) + 4 + 2 * Arg(1) + Arg(2), Arg(3)); return null;
            case "SetTimerControl": Write(Cia(Arg(0)) + 14 + Arg(1), Arg(2)); return null;
            case "SetCiaInterruptMask": Write(Cia(Arg(0)) + 13, Arg(1)); return null;
            case "ReadCiaInterrupt": return Read(Cia(Arg(0)) + 13);
            case "ReadVicInterrupt": return Read(0xD019);
            case "ReadRasterLow": return Read(0xD012);
            case "ReadRasterHigh": return Read(0xD011);
            case "ReadDisplayControl": return hw.Vic[17];
            case "ReadBorderColour": return Read(0xD020);
            case "SetRasterCompareHigh": case "SetDisplayControl": Write(0xD011, Arg(0)); return null;
            case "SetRasterCompareLow": Write(0xD012, Arg(0)); return null;
            case "AcknowledgeRasterInterrupt": Write(0xD019, Arg(0)); return null;
            case "SetVicInterruptMask": Write(0xD01A, Arg(0)); return null;
            default:
                // Reverse the same register mapping used by the emitter, avoiding divergent tables.
                for (int address = 0xD000; address <= 0xD418; address++)
                {
                    string? command = address < 0xD040 ? NativeVic.Write(address, "VALUE") : address >= 0xD400 ? NativeSid.Write(address, "VALUE") : null;
                    if (command == null) continue;
                    int start = command.IndexOf('.') + 1, end = command.IndexOf('(');
                    if (command[start..end] != targetMethod?.Name) continue;
                    string parameters = command[(end + 1)..command.IndexOf(')')];
                    if (parameters == "VALUE") { Write(address, Arg(0)); return null; }
                    if (int.TryParse(parameters.Split(',')[0], out int index) && index == Arg(0)) { Write(address, Arg(1)); return null; }
                }
                throw new NotSupportedException("Snapshot-backed hardware operation required: " + targetMethod?.Name);
        }
    }
}
