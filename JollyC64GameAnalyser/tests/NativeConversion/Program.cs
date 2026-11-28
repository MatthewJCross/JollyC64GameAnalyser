using JollyC64GameAnalyser.Core.NativeConversion;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
var load = Mos6502Lifter.Lift(0x800, 2, "LDA", "Immediate", 42, null, "LDA #$2A");
var store = Mos6502Lifter.Lift(0x802, 3, "STA", "Absolute", 0x2000, null, "STA $2000");
var ret = Mos6502Lifter.Lift(0x805, 1, "RTS", "Implied", 0, null, "RTS");
var result = Reconstructor.Convert([load, store, ret]);
Check(result.Complete && result.CSharp.Contains("return 42;") && result.CSharp.Contains("value_2000 = 42;"), "Constant store reconstruction");
var adc = Mos6502Lifter.Lift(0x802, 2, "ADC", "Immediate", 1, null, "ADC #1");
Check(!Reconstructor.Convert([load, adc, ret]).Complete, "Missing fallthrough remains unresolved");
var branch = Mos6502Lifter.Lift(0x802, 2, "BNE", "Relative", 0, 0x800, "BNE $0800");
Check(Reconstructor.BuildGraph([load, branch, ret])[0].Successors.Contains(0x800), "Back edge");
Check(!Reconstructor.Convert([load, branch, ret]).Complete, "Unresolved branch");
Check(!Reconstructor.Convert([load]).Complete, "Missing return");
Console.WriteLine("Native reconstruction checks passed.");
var fill = new[] {
    Mos6502Lifter.Lift(0x900, 2, "LDX", "Immediate", 0, null, "LDX #0"),
    Mos6502Lifter.Lift(0x902, 2, "LDA", "Immediate", 42, null, "LDA #42"),
    Mos6502Lifter.Lift(0x904, 3, "STA", "AbsoluteX", 0x2000, null, "STA $2000,X"),
    Mos6502Lifter.Lift(0x907, 1, "INX", "Implied", 0, null, "INX"),
    Mos6502Lifter.Lift(0x908, 2, "CPX", "Immediate", 16, null, "CPX #16"),
    Mos6502Lifter.Lift(0x90A, 2, "BNE", "Relative", 0, 0x902, "BNE $0902"),
    Mos6502Lifter.Lift(0x90C, 1, "RTS", "Implied", 0, null, "RTS")
};
var reachable = Reachability.Discover(0x900, address => fill.SingleOrDefault(i => i.Address == address));
Check(reachable.Count == 7, "Reachable loop");
Check(Reconstructor.Convert(reachable).CSharp.Contains("for (int i = 0; i < 16; i++)"), "Structured fill");
fill[5] = fill[5] with { Condition = "BEQ" };
Check(Reconstructor.Convert(fill).CSharp.Contains("while (zero)"), "General loop supports BEQ");

var copy = fill.ToArray();
copy[1] = Mos6502Lifter.Lift(0x902, 3, "LDA", "AbsoluteX", 0x2000, null, "LDA $2000,X");
copy[2] = copy[2] with { Address = 0x905, Destination = new Operand(OperandKind.IndexedMemory, 0x2001, "x") };
for (int i = 3; i < copy.Length; i++) copy[i] = copy[i] with { Address = copy[i].Address + 1 };
copy[5] = copy[5] with { Condition = "BNE" };
Check(Reconstructor.Convert(copy).CSharp.Contains("ram[1 + i] = last;"), "Overlapping forward copy");
var flags = FlagAnalysis.LiveIn(Reconstructor.BuildGraph([branch]), ProcessorFlags.None);
Check(flags[branch.Address].HasFlag(ProcessorFlags.Zero), "Branch reads zero flag");

var arithmetic = new[] {
    Mos6502Lifter.Lift(0x1000, 1, "CLD", "Implied", 0, null, "CLD"),
    Mos6502Lifter.Lift(0x1001, 1, "CLC", "Implied", 0, null, "CLC"),
    Mos6502Lifter.Lift(0x1002, 2, "ADC", "Immediate", 1, null, "ADC #1"),
    Mos6502Lifter.Lift(0x1004, 2, "BCS", "Relative", 0, 0x1007, "BCS $1007"),
    Mos6502Lifter.Lift(0x1006, 1, "RTS", "Implied", 0, null, "RTS"),
    Mos6502Lifter.Lift(0x1007, 1, "RTS", "Implied", 0, null, "RTS")
};
var arithmeticResult = Reconstructor.Convert(arithmetic);
Check(arithmeticResult.Complete && arithmeticResult.CSharp.Contains("if (carry)") && arithmeticResult.CSharp.Contains("result > 255"), "Binary ADC and structured branch");
Check(Reconstructor.Convert(arithmetic.Skip(1).ToArray()).Complete, "Runtime decimal mode supported");
var call = Mos6502Lifter.Lift(0x1100, 3, "JSR", "Absolute", 0x1200, 0x1200, "JSR $1200");
var candidates = SubroutineDiscovery.Discover(0x1100, address => address switch { 0x1100 => call, 0x1103 or 0x1200 => Mos6502Lifter.Lift(address, 1, "RTS", "Implied", 0, null, "RTS"), _ => null });
Check(candidates.Count == 2 && candidates[1].Entry == 0x1200, "Direct subroutine discovery");
var linked = NativeProgram.Convert(candidates);
Check(linked.Complete && linked.CSharp.Contains("= Routine_1200(ram, a, x, y,"), "Linked native calls");
Check(!NativeProgram.Convert(candidates.Take(1).ToArray()).Complete, "Missing callee rejected");
var recursive = new RoutineCandidate(0x1100, [call with { Target = 0x1100 }, candidates[0].Instructions.Last()], "Recursive");
Check(!NativeProgram.Convert([recursive]).Complete, "Recursive call rejected");
var memoryRoutine = new[] {
    Mos6502Lifter.Lift(0x3000, 3, "INC", "Absolute", 0x4000, null, "INC $4000"),
    Mos6502Lifter.Lift(0x3003, 1, "RTS", "Implied", 0, null, "RTS")
};
var batch = NativeBatch.Discover([0x3000, 0x3000], address => memoryRoutine.FirstOrDefault(i => i.Address == address));
var resolvedEntries = new HashSet<int>();
Check(NativeProgram.Convert(batch, resolvedEntries).Complete && resolvedEntries.Contains(0x3000), "Shared RAM arithmetic");
Check(NativeBatch.Browse(batch, resolvedEntries).Count == 1, "Deduplicated routine browser");
Check(!NativeProgram.Convert([new RoutineCandidate(0x3000, [memoryRoutine[0] with { Destination = new Operand(OperandKind.Memory, 0x3000) }, memoryRoutine[1]], "")]).Complete, "Reject code writes");

// Nested post-tested loops with indexed arithmetic.
Instruction L(int address, int size, string mnemonic, string mode = "Implied", int value = 0, int? target = null) => Mos6502Lifter.Lift(address, size, mnemonic, mode, value, target, mnemonic);
var nested = new[] {
    L(0x5000, 2, "LDY", "Immediate", 2),
    L(0x5002, 2, "LDX", "Immediate", 3),
    L(0x5004, 3, "INC", "AbsoluteX", 0x6000),
    L(0x5007, 1, "DEX"),
    L(0x5008, 2, "BNE", "Relative", target: 0x5004),
    L(0x500A, 1, "DEY"),
    L(0x500B, 2, "BNE", "Relative", target: 0x5002),
    L(0x500D, 1, "RTS")
};
var nestedResult = NativeProgram.Convert([new RoutineCandidate(0x5000, nested, "")]);
Check(nestedResult.Complete && nestedResult.CSharp.Split("while (!zero)").Length == 3 && nestedResult.CSharp.Contains("ram[0x6000 + x]"), "Nested indexed loops");
var pretest = new[] {
    L(0x5100, 2, "CPX", "Immediate", 0),
    L(0x5102, 2, "BEQ", "Relative", target: 0x5108),
    L(0x5104, 1, "DEX"),
    L(0x5105, 3, "JMP", "Absolute", target: 0x5100),
    L(0x5108, 1, "RTS")
};
var pretestResult = NativeProgram.Convert([new RoutineCandidate(0x5100, pretest, "")]);
Check(pretestResult.Complete && pretestResult.CSharp.Contains("while (true)") && pretestResult.CSharp.Contains("break;"), "Pretested loop");
var unsafeIndexed = nested.ToArray();
unsafeIndexed[2] = unsafeIndexed[2] with { Destination = new Operand(OperandKind.IndexedMemory, 0x4FFF, "x") };
Check(!NativeProgram.Convert([new RoutineCandidate(0x5000, unsafeIndexed, "")]).Complete, "Indexed code overlap rejected");
var mappedIndexed = nested.ToArray();
mappedIndexed[2] = mappedIndexed[2] with { Destination = new Operand(OperandKind.IndexedMemory, 0x9F01, "x") };
Check(!NativeProgram.Convert([new RoutineCandidate(0x5000, mappedIndexed, "")]).Complete, "Indexed mapped range rejected");
Console.WriteLine("Phase 58 structured loop checks passed.");
var symbols = NativeSymbols.Discover(batch);
Check(symbols.Count == 1 && symbols[0].Reads == 1 && symbols[0].Writes == 1, "Read-modify-write symbol");
var named = NativeSymbols.Apply(NativeProgram.Convert(batch).CSharp, [symbols[0] with { Name = "PlayerX" }]);
Check(named.Contains("ram[NativeAddress.@PlayerX]") && named.Contains("const int @PlayerX = 0x4000"), "Named shared address");
var indexedSymbols = NativeSymbols.Discover([new RoutineCandidate(0x5000, nested, "")]);
Check(indexedSymbols.Single().Length == 256 && NativeSymbols.Apply(nestedResult.CSharp, indexedSymbols).Contains("ram[NativeAddress.@Table_6000 + x]"), "Indexed window naming");
var contract = NativeContracts.Infer(memoryRoutine);
Check(contract.Inputs == 0 && contract.Outputs == 48, "Memory INC only modifies NZ");
var reduced = NativeProgram.Convert(batch).CSharp;
Check(reduced.Contains("Routine_3000_Core(byte[] ram, out bool zero, out bool negative)"), "Reduced leaf core");
var conditional = new[] { L(0x7000, 2, "BEQ", "Relative", target: 0x7004), L(0x7002, 2, "LDA", "Immediate", 7), L(0x7004, 1, "RTS") };
Check((NativeContracts.Infer(conditional).Inputs & 1) != 0, "Conditional write preserves incoming accumulator");
var vicRoutine = new[] { L(0x7200, 2, "LDA", "Immediate", 42), L(0x7202, 3, "STA", "Absolute", 0xD000), L(0x7205, 1, "RTS") };
var vicResult = NativeProgram.Convert([new RoutineCandidate(0x7200, vicRoutine, "")]);
Check(vicResult.Complete && vicResult.CSharp.Contains("graphics.SetSpriteXLow(0, a);") && vicResult.CSharp.Contains("interface INativeGraphics"), "VIC sprite write abstraction");
Check(NativeVic.Write(0xD018, "a") == "graphics.SetMemoryControl(a);", "VIC memory control");
Check(NativeVic.Write(0xD010, "a") == "graphics.SetSpriteXHighMask(a);", "Sprite high bits");
Check(NativeVic.Write(0xD012, "a") == null && NativeVic.Write(0xD019, "a") == null, "Raster and IRQ writes excluded");
var vicRead = new[] { L(0x7300, 3, "LDA", "Absolute", 0xD000), L(0x7303, 1, "RTS") };
Check(!NativeProgram.Convert([new RoutineCandidate(0x7300, vicRead, "")]).Complete, "VIC reads unresolved");
var sidRoutine = new[] { L(0x7400, 2, "LDA", "Immediate", 17), L(0x7402, 3, "STA", "Absolute", 0xD404), L(0x7405, 1, "RTS") };
var sidResult = NativeProgram.Convert([new RoutineCandidate(0x7400, sidRoutine, "")]);
Check(sidResult.Complete && sidResult.CSharp.Contains("audio.SetVoiceControl(0, a);") && sidResult.CSharp.Contains("interface INativeAudio"), "SID control abstraction");
Check(Enumerable.Range(0xD400, 25).All(a => NativeSid.Write(a, "a") != null), "All primary SID writable registers mapped");
Check(NativeSid.Write(0xD40F, "a") == "audio.SetFrequencyHigh(2, a);", "Voice three frequency");
Check(NativeSid.Write(0xD418, "a") == "audio.SetFilterModeVolume(a);", "Filter and volume");
Check(NativeSid.Write(0xD419, "a") == null && NativeSid.Write(0xD420, "a") == null, "SID reads and mirrors excluded");
var sidRead = new[] { L(0x7500, 3, "LDA", "Absolute", 0xD41B), L(0x7503, 1, "RTS") };
Check(!NativeProgram.Convert([new RoutineCandidate(0x7500, sidRead, "")]).Complete, "SID oscillator reads unresolved");
var combinedCaller = new[] { L(0x7600, 3, "JSR", "Absolute", 0x7400, 0x7400), L(0x7603, 3, "JSR", "Absolute", 0x7200, 0x7200), L(0x7606, 1, "RTS") };
var combined = NativeProgram.Convert([new RoutineCandidate(0x7600, combinedCaller, ""), new RoutineCandidate(0x7400, sidRoutine, ""), new RoutineCandidate(0x7200, vicRoutine, "")]);
Check(combined.Complete && combined.CSharp.Contains("Routine_7400(ram, graphics, audio, a,") && combined.CSharp.Contains("INativeGraphics graphics, INativeAudio audio"), "Combined graphics and audio linked ABI");
var inputRoutine = new[] { L(0x7700, 3, "LDA", "Absolute", 0xDC00), L(0x7703, 3, "STA", "Absolute", 0xDC04), L(0x7706, 1, "RTS") };
var inputResult = NativeProgram.Convert([new RoutineCandidate(0x7700, inputRoutine, "")]);
Check(inputResult.Complete && inputResult.CSharp.Contains("a = timing.ReadPort(0, 0);") && inputResult.CSharp.Contains("timing.SetTimerLatch(0, 0, 0, a);") && inputResult.CSharp.Contains("interface INativeTiming"), "CIA input and timer abstraction");
Check(NativeTiming.Write(0xDD0F, "a") == "timing.SetTimerControl(1, 1, a);", "CIA2 timer B");
Check(NativeTiming.Read(0xDC0D) != null && NativeTiming.Write(0xDC10, "a") == null, "CIA interrupt read supported; mirrors excluded");
Check(NativeTiming.Write(0xD019, "a") == "timing.AcknowledgeRasterInterrupt(a);", "VIC interrupt acknowledgement");
var zpIndexed = new[] { L(0x7800, 2, "LDA", "ZeroPageX", 0xFE), L(0x7802, 2, "STA", "ZeroPageX", 0x20), L(0x7804, 1, "RTS") };
var zpResult = NativeProgram.Convert([new RoutineCandidate(0x7800, zpIndexed, "")]);
Check(zpResult.Complete && zpResult.CSharp.Contains("CheckedRam((0xFE + x) & 255)"), "Zero page index wraps and guards CPU port");
var pointerReads = new[] { L(0x7900, 2, "LDA", "IndexedIndirect", 0x50), L(0x7902, 2, "LDA", "IndirectIndexed", 0x58), L(0x7904, 1, "RTS") };
var pointerResult = NativeProgram.Convert([new RoutineCandidate(0x7900, pointerReads, "")]);
Check(pointerResult.Complete && pointerResult.CSharp.Contains("ReadPointer((0x50 + x) & 255)") && pointerResult.CSharp.Contains("(ReadPointer(0x58) + y) & 65535"), "Indirect reads and address wrapping");
var pointerStore = new[] { L(0x7A00, 2, "STA", "IndirectIndexed", 0x39), L(0x7A02, 1, "RTS") };
Check(NativeProgram.Convert([new RoutineCandidate(0x7A00, pointerStore, "")]).CSharp.Contains("CheckedWrite"), "Indirect writes guarded");

var saves = new[] { L(0x7B00, 1, "PHA"), L(0x7B01, 2, "LDA", "Immediate", 12), L(0x7B03, 1, "PLA"), L(0x7B04, 1, "RTS") };
Check(NativeProgram.Convert([new RoutineCandidate(0x7B00, saves, "")]).CSharp.Contains("a = saved[0]"), "Balanced accumulator save");
var unbalanced = new[] { L(0x7C00, 1, "PHA"), L(0x7C01, 1, "RTS") };
Check(!NativeProgram.Convert([new RoutineCandidate(0x7C00, unbalanced, "")]).Complete, "Unbalanced stack rejected");

var upperRam = new[] { L(0x7D00, 3, "LDA", "Absolute", 0xB123), L(0x7D03, 1, "RTS") };
var upperCandidate = new RoutineCandidate(0x7D00, upperRam, "");
Check(!NativeProgram.Convert([upperCandidate]).Complete, "Banked read without evidence rejected");
Check(NativeProgram.Convert([upperCandidate], bankedRam: new HashSet<(int, int)> { (0x7D00, 0xB123) }).Complete, "Observed banked RAM read accepted");
var commonRam = new[] { L(0x7E00, 3, "LDA", "Absolute", 0xC123), L(0x7E03, 1, "RTS") };
Check(NativeProgram.Convert([new RoutineCandidate(0x7E00, commonRam, "")]).Complete, "Unbanked upper RAM accepted");

var indirectJump = L(0x8000, 3, "JMP", "Indirect", 0x30FF);
Check(indirectJump.Operation == Operation.Unsupported && indirectJump.Condition == "IndirectJump", "Unobserved indirect jump rejected");
var guardedJump = indirectJump with { Operation = Operation.Jump, Target = 0x8100 };
var jumpCandidate = new RoutineCandidate(0x8000, [guardedJump, L(0x8100, 1, "RTS")], "Observed");
var jumpResult = NativeProgram.Convert([jumpCandidate]);
Check(jumpResult.Complete && jumpResult.CSharp.Contains("ram[0x30FF] | (ram[0x3000] << 8)") && jumpResult.CSharp.Contains("Unobserved indirect jump destination"), "Indirect jump guard and NMOS page wrap");
var partialBranch = L(0x8200, 2, "BNE", "Relative", 0, 0x8300);
var partialCall = L(0x8202, 3, "JSR", "Absolute", 0x8400, 0x8400);
var partialCode = new[] { partialBranch, partialCall, L(0x8205, 1, "RTS"), L(0x8400, 1, "RTS") };
var partialCandidates = NativeBatch.Discover([0x8200], address => partialCode.SingleOrDefault(i => i.Address == address));
Check(partialCandidates.Any(c => c.Entry == 0x8400) && partialCandidates.First().Instructions.Any(i => i.Operation == Operation.Unsupported), "Missing branch retains discovered call dependency");
Check(!NativeProgram.Convert(partialCandidates).Complete, "Missing branch cannot be linked");

var statusSave = new[] { L(0x8500, 1, "PHP"), L(0x8501, 1, "SEC"), L(0x8502, 1, "PLP"), L(0x8503, 1, "RTS") };
Check(NativeProgram.Convert([new RoutineCandidate(0x8500, statusSave, "")]).CSharp.Contains("decimalMode = (saved[0] & 8) != 0;"), "Balanced status save");
Check(!NativeProgram.Convert([new RoutineCandidate(0x8500, [statusSave[0], L(0x8501, 1, "PLA"), L(0x8502, 1, "RTS")], "")]).Complete, "Mixed stack types rejected");
Check(L(0x8600, 1, "RTI").Operation == Operation.Return, "Interrupt return terminates discovery");
var irqLeaf = new RoutineCandidate(0x8600, [L(0x8600, 1, "SEI"), L(0x8601, 1, "RTI")], "");
Check(!NativeProgram.Convert([irqLeaf]).Complete, "RTI requires explicit interrupt entry evidence");
var irqNative = NativeProgram.Convert([irqLeaf], interruptEntries: new HashSet<int> { 0x8600 });
Check(irqNative.Complete && irqNative.CSharp.Contains("timing.ReturnFromInterrupt()") && irqNative.CSharp.Contains("timing.SetInterruptDisabled(true)"), "Explicit IRQ emits interrupt contract");

var indexedSid = new[] { Mos6502Lifter.Lift(0x9200, 3, "STA", "AbsoluteX", 0xD400, null, "STA $D400,X"), Mos6502Lifter.Lift(0x9203, 1, "RTS", "Implied", 0, null, "RTS") };
var indexedSidResult = NativeProgram.Convert([new RoutineCandidate(0x9200, indexedSid, "")]);
Check(indexedSidResult.Complete && indexedSidResult.CSharp.Contains("switch (0xD400 + x)") && indexedSidResult.CSharp.Contains("case 0xD418:"), "Guarded indexed SID writes");
var indexedBank = new[] { Mos6502Lifter.Lift(0x9300, 3, "LDA", "AbsoluteY", 0xB384, null, "LDA $B384,Y"), Mos6502Lifter.Lift(0x9303, 1, "RTS", "Implied", 0, null, "RTS") };
Check(!NativeProgram.Convert([new RoutineCandidate(0x9300, indexedBank, "")]).Complete, "Banked indexed read requires evidence");
Check(NativeProgram.Convert([new RoutineCandidate(0x9300, indexedBank, "")], bankedRam: new HashSet<(int,int)> { (0x9300, 0xB385) }).Complete, "Observed banked indexed read");

// Discovery must retain unsupported interrupt instructions without hiding their successors.
var irqDiscovery = new[] { L(0x9100, 1, "CLI"), L(0x9101, 3, "JSR", "Absolute", 0x9200) with { Target = 0x9200 }, L(0x9104, 1, "RTI"), L(0x9105, 1, "NOP") };
var irqPath = Reachability.Discover(0x9100, address => irqDiscovery.SingleOrDefault(i => i.Address == address));
Check(irqPath.Count == 3 && irqPath.Any(i => i.Operation == Operation.Call), "Discovery continues past CLI but stops at RTI");
Check(!NativeProgram.Convert([new RoutineCandidate(0x9100, irqPath, "")]).Complete, "Unsupported IRQ remains unlinked");

var branchSave = new[] { L(0x9300, 1, "PHA"), L(0x9301, 2, "BEQ", "Relative", target: 0x9304), L(0x9303, 1, "INX"), L(0x9304, 1, "PLA"), L(0x9305, 1, "RTS") };
Check(NativeProgram.Convert([new RoutineCandidate(0x9300, branchSave, "")]).Complete, "Balanced stack across branch join");
var badJoin = branchSave.ToArray(); badJoin[2] = L(0x9303, 1, "PHA");
Check(!NativeProgram.Convert([new RoutineCandidate(0x9300, badJoin, "")]).Complete, "Inconsistent stack shape rejected");

var ordinaryCli = new[] { L(0x9400, 1, "CLI"), L(0x9401, 1, "SEI"), L(0x9402, 1, "RTS") };
var ordinaryCliResult = NativeProgram.Convert([new RoutineCandidate(0x9400, ordinaryCli, "")]);
Check(ordinaryCliResult.Complete && ordinaryCliResult.CSharp.Contains("timing.SetInterruptDisabled(false)"), "Ordinary subroutine interrupt flag contract");

var vectorStore = new[] { L(0x9500, 3, "STA", "Absolute", 0xFFFE), L(0x9503, 1, "RTS") };
Check(NativeProgram.Convert([new RoutineCandidate(0x9500, vectorStore, "")]).Complete, "Direct store beneath KERNAL ROM");
var vectorRead = new[] { L(0x9500, 3, "LDA", "Absolute", 0xFFFE), L(0x9503, 1, "RTS") };
Check(!NativeProgram.Convert([new RoutineCandidate(0x9500, vectorRead, "")]).Complete, "ROM-overlay read still requires evidence");

var timedIrq = new RoutineCandidate(0x9600, [L(0x9600, 1, "CLI") with { Assembly = "CLI ; 2 base cycles" }, L(0x9601, 2, "BNE", "Relative", target: 0x9605) with { Assembly = "BNE ; 2 base cycles" }, L(0x9603, 1, "RTI") with { Assembly = "RTI ; 6 base cycles" }, L(0x9605, 1, "RTI") with { Assembly = "RTI ; 6 base cycles" }], "");
var timedResult = NativeProgram.Convert([timedIrq], interruptEntries: new HashSet<int> { 0x9600 });
Check(timedResult.Complete && timedResult.CSharp.Contains("timing.BeginInstruction(0x9600, 2);") && timedResult.CSharp.Contains("timing.BeginInstruction(0x9601, 2 + (!zero ? 1 : 0));") && timedResult.CSharp.Contains("timing.EndInstruction();"), "Timed IRQ instruction boundaries and branch penalty");

var mappedIndirect = new RoutineCandidate(0x9700, [L(0x9700, 2, "LDA", "IndirectIndexed", 0x39) with { Assembly = "LDA ($39),Y ; 5 base cycles" }, L(0x9702, 1, "RTS") with { Assembly = "RTS ; 6 base cycles" }], "");
var mappedSource = StructuredArithmetic.TryGenerate(mappedIndirect.Instructions, linked: true, memory: true, timing: true);
Check(mappedSource != null && mappedSource.Contains("timing.ResolveRamAddress(address, false)") && mappedSource.Contains("ram[0x39] + y"), "Timed indirect reads resolve active RAM mapping and account for page crossing");

Check(timedResult.CSharp.Contains("byte ReturnFromInterrupt()") && timedResult.CSharp.Contains("void PushStack(byte value)"), "Timed stack contract");
Check(mappedSource != null && mappedSource.Contains("timing.IndexedPenalty("), "Reference timing policy separates indexed penalties");

var partialCaller = new RoutineCandidate(0x9800, [
    L(0x9800, 1, "TXS") with { Assembly = "TXS ; 2 base cycles" },
    L(0x9801, 3, "JSR", "Absolute", 0x9900) with { Target = 0x9900, Assembly = "JSR ; 6 base cycles" },
    L(0x9804, 3, "LDA", "Absolute", 0xD01F) with { Assembly = "LDA ; 4 base cycles" },
    L(0x9807, 1, "TSX") with { Assembly = "TSX ; 2 base cycles" },
    L(0x9808, 1, "RTS") with { Assembly = "RTS ; 6 base cycles" }], "");
var partialResult = NativeProgram.Convert([partialCaller]);
Check(!partialResult.Complete && partialResult.CSharp.Contains("Resume_9800") && partialResult.CSharp.Contains("timing.SetStackPointer(x)") && partialResult.CSharp.Contains("timing.ReadStackPointer()") && partialResult.CSharp.Contains("timing.ReadVicCollision(31)") && partialResult.Diagnostics.Contains("$9801 -> $9900"), "Independent continuations preserve unresolved call and report missing edge");
