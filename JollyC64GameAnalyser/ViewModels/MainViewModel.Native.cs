using System.IO;
using System.Windows.Input;
using JollyC64GameAnalyser.Core.CPU;
using JollyC64GameAnalyser.Core.Disassembly;
using JollyC64GameAnalyser.Services;
using JollyC64GameAnalyser.Core.NativeConversion;

namespace JollyC64GameAnalyser.ViewModels;

public sealed partial class MainViewModel
{
    private ConversionResult? nativeResult;
    public string NativeEntry { get; set; } = "0820";
    public string NativeAssembly => nativeResult?.Assembly ?? "";
    public string NativeIntermediate => nativeResult?.Intermediate ?? "";
    public string NativeCode => NativeSymbols.Apply(nativeResult?.CSharp ?? "", nativeSymbols);
    public string NativeDiagnostics => nativeResult?.Diagnostics ?? "";
    public ICommand NativeCommand => Guard(ReconstructNative);
    public ICommand NativeSaveCommand => Guard(() =>
    {
        if (nativeResult?.Complete != true) throw new InvalidOperationException("No resolved fragment to save.");
        if (new DialogService().Save("C# source|*.cs", "NativeRoutines.cs") is string path) File.WriteAllText(path, NativeCode);
    });

    private static Func<int, JollyC64GameAnalyser.Core.NativeConversion.Instruction?> NativeDecoder(byte[] snapshot)
    {
            JollyC64GameAnalyser.Core.NativeConversion.Instruction? Decode(int current)
            {
                if (current < 0 || current >= snapshot.Length) return null;
                var op = InstructionSet.Instructions[snapshot[current]];
                if (op.Size < 1 || current + op.Size > 65536) return null;
                var line = Disassembler.Decode(snapshot, (ushort)current);
                int value = op.Size > 1 ? snapshot[current + 1] : 0;
                if (op.Size > 2) value |= snapshot[current + 2] << 8;
                return Mos6502Lifter.Lift(current, op.Size, op.Mnemonic, op.Mode.ToString(), value, line.Target, line.Assembly);
            }
        return Decode;
    }

    public IReadOnlyList<NativeRoutineRow> NativeRoutines { get; private set; } = [];
    private NativeRoutineRow? selectedNativeRoutine;
    public NativeRoutineRow? SelectedNativeRoutine
    {
        get => selectedNativeRoutine;
        set
        {
            selectedNativeRoutine = value;
            if (value != null) { nativeResult = value.Preview with { Diagnostics = value.Preview.Diagnostics + Environment.NewLine + value.Validation }; RefreshNative(); }
        }
    }
    private ConversionResult? nativeBatchResult;
    private byte[]? nativeValidationSnapshot;
    private NativeAssetSnapshot? nativeAssetSnapshot;
    private IReadOnlyList<RoutineCandidate> nativeValidationCandidates = [];
    public ICommand NativeValidateCommand => Guard(() =>
    {
        if (selectedNativeRoutine == null || nativeValidationSnapshot == null) throw new InvalidOperationException("Select a batch routine first.");
        int entry = Convert.ToUInt16(selectedNativeRoutine.Address.TrimStart('$'), 16);
        var candidate = nativeValidationCandidates.Single(c => c.Entry == entry);
        string report;
        if (candidate.Instructions.Count == 0 || candidate.Instructions.Any(i => (i.Operation is Operation.Call or Operation.Unsupported or Operation.Stack) || i.Target is int target && target <= i.Address && (i.Operation is Operation.Branch or Operation.Jump) || NativeVic.UsesGraphics(i) || NativeSid.UsesAudio(i) || NativeTiming.UsesTiming(i)))
            report = "Not tested: unresolved, non-leaf, physical-stack or hardware-dependent routine.";
        else
        {
            var generated = NativeProgram.Convert([candidate]);
            report = generated.Complete ? NativeValidation.Validate(generated.CSharp, nativeValidationSnapshot, entry, candidate.Instructions.Select(i => i.Address).ToHashSet()) : "Not tested: unresolved routine.";
        }
        var updated = selectedNativeRoutine with { Validation = report };
        NativeRoutines = NativeRoutines.Select(r => r.Address == updated.Address ? updated : r).ToArray();
        Notify(nameof(NativeRoutines));
        SelectedNativeRoutine = updated; Notify(nameof(SelectedNativeRoutine));
        nativeResult = updated.Preview with { Diagnostics = updated.Preview.Diagnostics + Environment.NewLine + report };
        Status = report; RefreshNative();
    });
    private IReadOnlyList<NativeSymbol> nativeSymbols = [];
    public IReadOnlyList<NativeSymbol> NativeDataSymbols => nativeSymbols;
    public string NativeSymbolAddress { get; set; } = "";
    public string NativeSymbolName { get; set; } = "";
    public ICommand NativeRenameSymbolCommand => Guard(() =>
    {
        int address = Convert.ToUInt16(NativeSymbolAddress.Trim().TrimStart('$'), 16);
        var matches = nativeSymbols.Where(s => s.Address == address).ToArray();
        if (matches.Length != 1) throw new InvalidOperationException("Select an address with exactly one symbol; overlapping scalar/indexed names are not renamed here.");
        var updated = nativeSymbols.Select(s => s == matches[0] ? s with { Name = NativeSymbolName.Trim() } : s).ToArray();
        NativeSymbols.Apply(nativeBatchResult?.CSharp ?? "", updated);
        nativeSymbols = updated;
        Notify(nameof(NativeDataSymbols)); RefreshNative();
    });
    public string NativeCoverage => nativeBatchResult?.Diagnostics ?? "No batch analysis yet.";
    public ICommand NativeAnalyseCommand => Guard(() => AnalyseNative());
    public ICommand NativeBatchSaveCommand => Guard(() =>
    {
        if (nativeBatchResult == null) throw new InvalidOperationException("Analyse first.");
        if (new DialogService().Save("C# source|*.cs", "NativeCandidates.cs") is string path)
        {
            File.WriteAllText(path, NativeSymbols.Apply(nativeBatchResult.CSharp, nativeSymbols));
            File.WriteAllText(path + ".report.txt", nativeBatchResult.Diagnostics);
        }
    });
    public ICommand NativeProjectSaveCommand => Guard(() =>
    {
        if (nativeBatchResult == null) throw new InvalidOperationException("Analyse first.");
        var unresolved = NativeRoutines.Count(r => r.Address.StartsWith('$') && r.Status != "Linked candidate");
        if (System.Windows.MessageBox.Show($"Native gameplay is not validated and execution is disabled. {unresolved} discovered routines are not linked. Export a static reconstruction workspace anyway?", "Incomplete native conversion", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning) != System.Windows.MessageBoxResult.Yes) return;
        string? projectName = NativeProjectNameDialog.Ask(NativeProjectName.Suggest(automaticName));
        if (projectName == null) return;
        var save = new Microsoft.Win32.SaveFileDialog { Filter = "Native project ZIP|*.zip", FileName = projectName + ".zip", InitialDirectory = nativeExportDirectory };
        if (save.ShowDialog() == true)
        {
            string path = save.FileName;
            nativeExportDirectory = Path.GetDirectoryName(path) ?? "";
            try
            {
                NativeProjectExport.Save(path, nativeBatchResult, nativeSymbols, NativeRoutines, nativeAssetSnapshot, projectName, nativeValidationSnapshot, nativeValidationCandidates, runtime);
            }
            catch (Exception ex)
            {
                nativeResult = nativeBatchResult with { Diagnostics = nativeBatchResult.Diagnostics + Environment.NewLine + "Project export failed:" + Environment.NewLine + ex };
                RefreshNative();
                throw;
            }
            Status = "Native workspace exported; review unresolved routines before execution.";
        }
    });
    private string nativeExportDirectory = "";
    private void ClearNativeAnalysis()
    {
        nativeAssetSnapshot = null; nativeValidationSnapshot = null; nativeValidationCandidates = [];
        nativeSymbols = []; Notify(nameof(NativeDataSymbols));
        nativeResult = null; nativeBatchResult = null; selectedNativeRoutine = null; NativeRoutines = [];
        Notify(nameof(NativeRoutines)); Notify(nameof(SelectedNativeRoutine)); Notify(nameof(NativeCoverage)); RefreshNative();
    }
    private void RefreshNative()
    {
        Notify(nameof(NativeAssembly)); Notify(nameof(NativeIntermediate)); Notify(nameof(NativeCode)); Notify(nameof(NativeDiagnostics));
    }
    private void AnalyseNative(bool observedOnly = false, string executionReport = "", int? executedEntry = null)
    {
        var snapshot = (byte[])Memory.Clone();
        nativeAssetSnapshot = null;
        if (bus?.Hardware is { } hardware && charRom is { Length: 4096 })
        {
            int bank = (~(hardware.Cia2.Read(0, true) | ~hardware.Cia2.Read(2, true)) & 3) * 16384;
            nativeAssetSnapshot = new NativeAssetSnapshot(snapshot, (byte[])hardware.Vic.Clone(), (byte[])hardware.Colour.Clone(), (byte[])charRom.Clone(), bank);
        }
        var rawDecode = NativeDecoder(snapshot);
        var evidence = observedOnly && runtime != null ? new NativeDiscoveryEvidence(runtime, snapshot) : null;
        JollyC64GameAnalyser.Core.NativeConversion.Instruction? DecodeEvidence(int address)
        {
            if (address < 0 || address >= 65536) return null;
            if (runtime != null && (observedOnly ? runtime.NativeVariableInstructions : runtime.AmbiguousInstructions).Contains((ushort)address))
            {
                if (evidence != null) evidence.Rejections[address] = "Variable observed instruction";
                return null;
            }
            var i = rawDecode(address);
            if (!observedOnly && i != null && runtime != null && Enumerable.Range(address, i.Size).Any(p => runtime.ModifiedCode[p])) return null;
            if (observedOnly && i == null && evidence != null) evidence.Rejections[address] = $"Decoder rejected opcode ${snapshot[address]:X2}";
            if (observedOnly && (i == null || evidence == null || !evidence.Accept(i))) return null;
            if (observedOnly && i is { Operation: Operation.Call, Target: int callTarget }) evidence?.RegisterCallTarget(callTarget);
            if (observedOnly && i?.Condition == "IndirectJump" && runtime != null)
            {
                var edges = runtime.NativeIndirectJumps.Keys.Where(k => k.Pc == address).ToArray();
                if (edges.Length == 1 && edges[0].Bank == "RAM" && !runtime.NativeVariableInstructions.Contains(edges[0].Target))
                    return i with { Operation = Operation.Jump, Target = edges[0].Target, Diagnostic = "Observed indirect destination; runtime pointer guard required." };
                return i with { Diagnostic = $"Indirect jump unresolved; observed destinations: {string.Join(", ", edges.Select(k => $"${k.Target:X4} ({k.Bank})"))}." };
            }
            return i;
        }
        var roots = new List<int>();
        if (observedOnly && runtime != null)
        {
            foreach (var pair in runtime.NativeRamCalls.OrderByDescending(p => p.Value))
                if (DecodeEvidence(pair.Key) != null) roots.Add(pair.Key);
        }
        else if (runtime != null)
        {
            foreach (var pair in runtime.References.Where(p => p.Key.Kind == "Call").OrderByDescending(p => p.Value))
            {
                ushort address = pair.Key.Address;
                if (runtime.ObservedInstructions.TryGetValue(address, out var bytes) && !runtime.AmbiguousInstructions.Contains(address) && address + bytes.Length <= snapshot.Length && snapshot.AsSpan(address, bytes.Length).SequenceEqual(bytes)) roots.Add(address);
            }
        }
        if (!observedOnly && automaticPrg is { Length: >= 3 } prg)
        {
            int load = prg[0] | prg[1] << 8;
            roots.Add(Core.Bus.C64Startup.TryGetSimpleSys(prg, out ushort entry) ? entry : Core.Unpacking.ExecutableUnpacker.DetectEntry(snapshot, load, prg.Length - 2));
        }
        if (!observedOnly && roots.Count == 0) roots.Add(Convert.ToUInt16(NativeEntry.Trim().TrimStart('$'), 16));
        if (observedOnly && executedEntry is int start && DecodeEvidence(start) != null) roots.Insert(0, start);
        if (observedOnly && runtime != null)
            executionReport += $"\nStable RAM call roots: {roots.Distinct().Count()}; variable RAM instruction addresses: {runtime.NativeVariableInstructions.Count}.";
        if (observedOnly && runtime != null)
            executionReport += "\nObserved indirect jumps: " + string.Join(", ", runtime.NativeIndirectJumps.OrderBy(k => k.Key.Pc).Select(k => $"${k.Key.Pc:X4}->${k.Key.Target:X4} ({k.Key.Bank}, {k.Value} hits)"));
        if (observedOnly && runtime != null)
        {
            var interrupts = runtime.NativeInterrupts.GroupBy(p => (p.Key.Kind, p.Key.Target, p.Key.Bank));
            executionReport += "\nObserved hardware interrupt entries (not scheduled natively): " + string.Join(", ", interrupts.Select(g => $"{g.Key.Kind} ${g.Key.Target:X4} ({g.Key.Bank}, {g.Sum(p => p.Value)} hits)"));
        }
        if (observedOnly && runtime != null)
            foreach (var target in runtime.NativeInterrupts.Keys.Where(k => k.Bank == "RAM").Select(k => k.Target).Distinct())
                if (DecodeEvidence(target) != null) roots.Insert(0, target);
        var candidates = NativeBatch.Discover(roots, DecodeEvidence);
        if (observedOnly && runtime != null)
        {
            // Observed foreground jump destinations need not be JSR or IRQ roots.
            var covered = candidates.SelectMany(c => c.Instructions).Where(i => i.Operation != Operation.Unsupported).Select(i => i.Address).ToHashSet();
            var extra = new List<RoutineCandidate>();
            foreach (var address in runtime.NativeRamExecutions.OrderByDescending(p => p.Value).Select(p => (int)p.Key))
            {
                if (covered.Contains(address) || DecodeEvidence(address) == null || extra.Count >= 128) continue;
                var discovered = NativeBatch.Discover([address], DecodeEvidence, Math.Min(32, 128 - extra.Count));
                foreach (var candidate in discovered.Where(c => c.Entry >= 0 && c.Instructions.Count > 0))
                {
                    if (candidates.Any(c => c.Entry == candidate.Entry) || extra.Any(c => c.Entry == candidate.Entry)) continue;
                    extra.Add(candidate);
                    foreach (var i in candidate.Instructions.Where(i => i.Operation != Operation.Unsupported)) covered.Add(i.Address);
                }
            }
            // Retry statically known destinations after discovery has accumulated page evidence.
            // Keep the existing decoder's byte ownership and stability checks intact.
            for (int pass = 0; pass < 4 && extra.Count < 256; pass++)
            {
                int before = extra.Count;
                var missing = candidates.Concat(extra).SelectMany(c => c.Instructions)
                    .Where(i => i.Operation != Operation.Unsupported)
                    .SelectMany(i => new[] { i.Operation is Operation.Call or Operation.Jump or Operation.Branch ? i.Target ?? -1 : -1,
                        i.Operation is Operation.Return or Operation.Jump ? -1 : (i.Address + i.Size) & 65535 })
                    .Where(a => a >= 0 && !covered.Contains(a)).Distinct().ToArray();
                foreach (int address in missing)
                {
                    if (extra.Count >= 256 || covered.Contains(address) || DecodeEvidence(address) == null) continue;
                    foreach (var candidate in NativeBatch.Discover([address], DecodeEvidence, Math.Min(32, 256 - extra.Count)))
                    {
                        if (candidate.Entry < 0 || candidate.Instructions.Count == 0 || candidates.Any(c => c.Entry == candidate.Entry) || extra.Any(c => c.Entry == candidate.Entry)) continue;
                        extra.Add(candidate);
                        foreach (var i in candidate.Instructions.Where(i => i.Operation != Operation.Unsupported)) covered.Add(i.Address);
                    }
                }
                if (extra.Count == before) break;
            }
            candidates = candidates.Concat(extra).ToArray();
            executionReport += $"\nAdditional observed foreground roots: {extra.Count}; observed starts outside discovered paths: {runtime.NativeRamInstructions.Keys.Count(a => !covered.Contains(a))}.";
        }
        if (evidence != null) executionReport += $"\nStatic extension (recurring RAM IRQ epoch {evidence.StableSince}): {evidence.StaticCount} distinct unobserved instruction starts accepted as hypotheses, not validated code.";
        if (evidence != null)
            foreach (var pair in evidence.Rejections.OrderBy(p => p.Key))
                executionReport += $"\nDiscovery rejection ${pair.Key:X4}: {pair.Value}";
        nativeValidationSnapshot = snapshot; nativeValidationCandidates = candidates;
        var resolved = new HashSet<int>();
        var bankedRam = new HashSet<(int Pc, int Address)>();
        if (observedOnly && runtime != null)
        {
            foreach (var pair in runtime.NativeBankedReads)
                if (pair.Value) bankedRam.Add((pair.Key.Pc, pair.Key.Address));
        }
        if (observedOnly && runtime != null && runtime.NativeBoundaries.Count > 0)
        {
            var pins = runtime.NativeBoundaries.Select(b => (b.Entry.Port & b.Entry.Ddr) | (~b.Entry.Ddr & 255)).ToArray();
            int inferred = 0;
            foreach (var instruction in candidates.SelectMany(c => c.Instructions).DistinctBy(i => i.Address))
            {
                if (instruction.Source is not { Kind: OperandKind.IndexedMemory } operand || operand.Value is not (>= 0xA000 and <= 0xBF00 or >= 0xE000 and <= 0xFF00)) continue;
                if (runtime.NativeBankedReads.Any(p => p.Key.Pc == instruction.Address)) continue;
                if (!pins.All(p => operand.Value < 0xC000 ? (p & 3) != 3 : (p & 2) == 0)) continue;
                // Hypothesis only: fixed caller mapping must be validated before activation.
                bankedRam.Add((instruction.Address, operand.Value));
                inferred++;
            }
            executionReport += $"\nUnobserved indexed banked read hypotheses from captured IRQ mapping: {inferred}.";
        }
        nativeBatchResult = NativeProgram.Convert(candidates, resolved, bankedRam, !observedOnly ? null : runtime?.NativeInterrupts.Keys.Where(k => k.Bank == "RAM").Select(k => (int)k.Target).ToHashSet());
        nativeSymbols = NativeSymbols.Discover(candidates);
        Notify(nameof(NativeDataSymbols));
        if (executionReport.Length > 0) nativeBatchResult = nativeBatchResult with { Diagnostics = executionReport + Environment.NewLine + nativeBatchResult.Diagnostics };
        NativeRoutines = NativeBatch.Browse(candidates, resolved, bankedRam);
        // Validate a bounded number of eligible linked leaves automatically.
        var validationReports = new Dictionary<string, string>();
        foreach (var candidate in candidates.Where(c => resolved.Contains(c.Entry) && c.Instructions.Count > 0 && !c.Instructions.Any(i => (i.Operation is Operation.Call or Operation.Unsupported or Operation.Stack) || i.Target is int target && target <= i.Address && (i.Operation is Operation.Branch or Operation.Jump) || NativeVic.UsesGraphics(i) || NativeSid.UsesAudio(i) || NativeTiming.UsesTiming(i))).Take(8))
        {
            var generated = NativeProgram.Convert([candidate]);
            if (generated.Complete)
                validationReports[$"${candidate.Entry:X4}"] = NativeValidation.Validate(generated.CSharp, snapshot, candidate.Entry, candidate.Instructions.Select(i => i.Address).ToHashSet());
        }
        NativeRoutines = NativeRoutines.Select(r => validationReports.TryGetValue(r.Address, out var validation) ? r with { Validation = validation } : r).ToArray();
        if (observedOnly && runtime != null)
        {
            var ranking = NativeGameplayEvidence.Describe(runtime, candidates, resolved);
            ranking += Environment.NewLine + NativeFrameValidation.Describe(nativeBatchResult.CSharp, runtime, candidates, resolved);
            nativeBatchResult = nativeBatchResult with { Diagnostics = nativeBatchResult.Diagnostics + Environment.NewLine + ranking };
        }
        nativeResult = nativeBatchResult;
        selectedNativeRoutine = null;
        Notify(nameof(NativeRoutines)); Notify(nameof(SelectedNativeRoutine)); Notify(nameof(NativeCoverage)); RefreshNative();
        Status = $"Native analysis: {NativeRoutines.Count} candidate rows. See coverage and caller contracts.";
    }

    private void ReconstructNative()
    {
        ClearNativeAnalysis();
        try
        {
            var address = (int)Convert.ToUInt16(NativeEntry.Trim().TrimStart('$'), 16);
            var snapshot = (byte[])Memory.Clone();
            var Decode = NativeDecoder(snapshot);
            var instructions = Reachability.Discover(address, Decode);
            nativeResult = Reconstructor.Convert(instructions);
            var candidates = SubroutineDiscovery.Discover(address, Decode);
            nativeSymbols = NativeSymbols.Discover(candidates);
            Notify(nameof(NativeDataSymbols));
            if (candidates.Count > 1 || instructions.Any(i => i.Operation == Operation.Call))
                nativeResult = NativeProgram.Convert(candidates);
            else
                nativeResult = nativeResult with { Diagnostics = nativeResult.Diagnostics + Environment.NewLine + "Single discovered routine; coverage is limited to this entry." };
            Status = nativeResult.Complete ? "Native fragment generated; validate caller contract." : "Native reconstruction unresolved; see diagnostics.";
        }
        finally
        {
            Notify(nameof(NativeAssembly));
            Notify(nameof(NativeIntermediate));
            Notify(nameof(NativeCode));
            Notify(nameof(NativeDiagnostics));
        }
    }
}
