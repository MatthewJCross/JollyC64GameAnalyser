using System.Text;

namespace JollyC64GameAnalyser.Core.NativeConversion;

public static class NativeProgram
{
    public static ConversionResult Convert(IReadOnlyList<RoutineCandidate> candidates, ISet<int>? resolvedEntries = null, ISet<(int Pc, int Address)>? bankedRam = null, ISet<int>? interruptEntries = null)
    {
        bool graphics = candidates.SelectMany(c => c.Instructions).Any(NativeVic.UsesGraphics);
        bool audio = candidates.SelectMany(c => c.Instructions).Any(NativeSid.UsesAudio);
        bool timing = candidates.SelectMany(c => c.Instructions).Any(NativeTiming.UsesTiming) || (interruptEntries?.Count ?? 0) > 0;
        var methods = new Dictionary<int, string>();
        var codeBytes = candidates.SelectMany(c => c.Instructions).SelectMany(i => Enumerable.Range(i.Address, i.Size)).ToHashSet();
        var diagnostics = new StringBuilder();
        var assembly = new StringBuilder();
        var intermediate = new StringBuilder();
        foreach (var candidate in candidates)
        {
            assembly.AppendLine($"Routine ${candidate.Entry:X4}");
            var fragment = Reconstructor.Convert(candidate.Instructions);
            assembly.AppendLine(fragment.Assembly);
            intermediate.AppendLine($"Routine ${candidate.Entry:X4}");
            intermediate.AppendLine(fragment.Intermediate);
            string? rejection = null;
            var code = StructuredArithmetic.TryGenerate(candidate.Instructions, linked: true, memory: true, graphics: graphics, audio: audio, timing: timing, protectedCode: codeBytes, sharedProtection: true, bankedRam: bankedRam, rejection: reason => rejection = reason, interrupt: interruptEntries?.Contains(candidate.Entry) == true);
            if (code != null && candidate.Entry >= 0 && !candidate.Instructions.Any(i => StructuredArithmetic.WritesCode(i, codeBytes, true)))
                {
                var contract = NativeContracts.Infer(candidate.Instructions);
                var method = code.Substring(code.IndexOf('{') + 1, code.LastIndexOf('}') - code.IndexOf('{') - 1);
                methods.Add(candidate.Entry, (graphics || audio || timing) ? method : NativeContracts.Reduce(method, candidate.Entry, contract));
                diagnostics.AppendLine($"${candidate.Entry:X4} inferred inputs: {NativeContracts.Describe(contract.Inputs)}; modified outputs: {NativeContracts.Describe(contract.Outputs)}.");
            }
            else
            {
                foreach (var i in candidate.Instructions.Where(i => i.Operation == Operation.Unsupported))
                    diagnostics.AppendLine($"${candidate.Entry:X4}: ${i.Address:X4} {i.Assembly}: {i.Diagnostic}");
                if (candidate.Instructions.Any(i => StructuredArithmetic.WritesCode(i, codeBytes, true)))
                    diagnostics.AppendLine($"${candidate.Entry:X4}: possible write to discovered code.");
                else if (code == null && candidate.Instructions.Count > 0 && !candidate.Instructions.Any(i => i.Operation == Operation.Unsupported))
                    diagnostics.AppendLine($"${candidate.Entry:X4}: structured emitter rejected operand, arithmetic contract or control flow. {rejection}");
            }
        }
        // Resolve callees before callers; recursion and unresolved targets remain excluded.
        var resolved = new HashSet<int>();
        bool changed;
        do
        {
            changed = false;
            foreach (var candidate in candidates)
                if (methods.ContainsKey(candidate.Entry) && !resolved.Contains(candidate.Entry) &&
                    candidate.Instructions.Where(i => i.Operation == Operation.Call).All(i => i.Target is int t && resolved.Contains(t) && interruptEntries?.Contains(t) != true))
                    changed |= resolved.Add(candidate.Entry);
        } while (changed);
        foreach (var candidate in candidates)
            diagnostics.AppendLine($"${candidate.Entry:X4}: {(resolved.Contains(candidate.Entry) ? "Resolved under register/flag contract" : "Unresolved: unsupported operations, unstructured flow or unresolved callee")} ({candidate.Instructions.Count} instructions). {candidate.Diagnostic}");
        diagnostics.AppendLine("Indirect jumps with a single observed RAM destination require a runtime pointer guard; alternative destinations and indirect back edges remain unresolved.");
        diagnostics.AppendLine($"Coverage: {resolved.Count}/{candidates.Count(c => c.Entry >= 0)} discovered routines. Not whole-program coverage.");
        diagnostics.AppendLine("Dynamic reads and indirect writes are guarded at runtime; writes to discovered code are rejected. CFG-balanced stack operations use physical stack hooks in timed batches and typed local saves otherwise. Requires shared ordinary RAM (addresses $0002-$00FF and $0200-$9FFF and $C000-$CFFF; banked RAM reads only with observed evidence; direct stores under BASIC/KERNAL ROM target RAM), no writes to code, ordinary subroutine calls, no physical stack inspection, interrupts, mapping changes or self-modifying code. Public register/flag ABI retained; leaf cores use inferred state dependencies.");
        diagnostics.AppendLine($"Banked RAM access evidence/hypothesis pairs: {bankedRam?.Count ?? 0}. Evidence is trace-specific; caller must preserve mapping. Indexed banked windows require observed RAM reads and fixed caller mapping; indirect banked accesses remain excluded.");
        if (graphics) diagnostics.AppendLine("VIC candidates require I/O visible at $D000, ordered direct and guarded indexed graphics writes and a host implementing INativeGraphics. Border reads and display control are supported; raster timing is approximate, other mapped registers and full display effects remain incomplete. Full ABI retained for graphics batches.");
        if (audio) diagnostics.AppendLine("SID candidates require I/O visible at $D400, ordered direct and guarded indexed audio writes and a host implementing INativeAudio. Timing, reads, mirrors and synthesis remain unsupported. Full ABI retained for audio batches.");
        if (timing) diagnostics.AppendLine("CIA/VIC timing candidates require visible I/O and INativeTiming host. Instruction-boundary cycle hooks available; nested delivery and bank-switch validation incomplete; full ABI retained.");
        if (resolvedEntries != null) foreach (int entry in resolved) resolvedEntries.Add(entry);
        bool complete = candidates.Count > 0 && candidates.All(c => resolved.Contains(c.Entry));
        var output = new StringBuilder("// Native register/flag routines; caller contract requires validation.\npublic static class NativeRoutines\n{\n");
        foreach (var entry in resolved.OrderBy(x => x)) output.Append(methods[entry]);
        if (timing)
        {
            var owners = new Dictionary<int, int>();
            foreach (var candidate in candidates.Where(c => resolved.Contains(c.Entry)))
            {
                var resume = StructuredArithmetic.TryGenerate(candidate.Instructions, linked: true, memory: true, graphics: graphics, audio: audio, timing: true, protectedCode: codeBytes, sharedProtection: true, bankedRam: bankedRam, interrupt: interruptEntries?.Contains(candidate.Entry) == true, resumable: true);
                if (resume == null) continue;
                output.Append(resume.Substring(resume.IndexOf('{') + 1, resume.LastIndexOf('}') - resume.IndexOf('{') - 1));
                foreach (var instruction in candidate.Instructions) owners.TryAdd(instruction.Address, candidate.Entry);
            }
            // Preserve whole-routine methods, but independently compile supported instructions
            // from unresolved candidates. Missing successors remain explicit runtime traps.
            int partialCount = 0;
            var unique = candidates.SelectMany(c => c.Instructions).GroupBy(i => i.Address)
                .Where(g => g.Distinct().Count() == 1).Select(g => g.First()).OrderBy(i => i.Address).ToArray();
            foreach (var instruction in unique)
            {
                if (owners.ContainsKey(instruction.Address) || instruction.Operation == Operation.Unsupported) continue;
                if (candidates.Any(c => c.Entry == instruction.Address && resolved.Contains(c.Entry))) continue;
                var resume = StructuredArithmetic.TryGenerate([instruction], linked: true, memory: true,
                    graphics: graphics, audio: audio, timing: true, protectedCode: codeBytes, sharedProtection: true, bankedRam: bankedRam,
                    interrupt: instruction.Condition == "RTI", resumable: true, partial: true);
                if (resume == null) continue;
                output.Append(resume.Substring(resume.IndexOf('{') + 1, resume.LastIndexOf('}') - resume.IndexOf('{') - 1));
                owners.Add(instruction.Address, instruction.Address);
                partialCount++;
            }
            diagnostics.AppendLine($"Independent continuation addresses added: {partialCount} (not whole-routine validation).");
            foreach (var instruction in unique.Where(i => owners.ContainsKey(i.Address)))
            {
                var successors = new HashSet<int>();
                if (instruction.Operation != Operation.Return && instruction.Operation != Operation.Jump)
                    successors.Add((instruction.Address + instruction.Size) & 65535);
                if (instruction.Operation is Operation.Call or Operation.Jump or Operation.Branch && instruction.Target is int target)
                    successors.Add(target);
                foreach (int targetAddress in successors.Where(a => !owners.ContainsKey(a)))
                    diagnostics.AppendLine($"Missing continuation edge: ${instruction.Address:X4} -> ${targetAddress:X4}.");
            }
            output.AppendLine("public static int[] CompiledAddresses() => new int[] { " + string.Join(", ", owners.Keys.OrderBy(a => a)) + " };");
            output.AppendLine(NativeContinuation.Emit(owners, graphics, audio));
            diagnostics.AppendLine($"Compiled continuation coverage: {owners.Count} distinct instruction addresses; continuous validation not yet performed.");
        }
        // One immutable-by-convention protection bitmap for the entire batch.
        var protection = new byte[8192];
        foreach (int address in codeBytes)
            if ((uint)address < 65536) protection[address >> 3] |= (byte)(1 << (address & 7));
        output.AppendLine("private static readonly byte[] ProtectedCode = System.Convert.FromBase64String(\"" + System.Convert.ToBase64String(protection) + "\");");
        output.AppendLine("private static void EnsureWritableCodeAddress(int address) { if ((uint)address < 65536 && (ProtectedCode[address >> 3] & (1 << (address & 7))) != 0) throw new System.NotSupportedException(\"Write to reconstructed code.\"); }");
        diagnostics.AppendLine($"Generated native source: {output.Length:N0} characters before contracts; shared code protection: {codeBytes.Count:N0} addresses.");
        output.AppendLine("}");
        if (graphics) output.AppendLine(NativeVic.ContractSource());
        if (audio) output.AppendLine(NativeSid.ContractSource());
        if (timing) output.AppendLine(NativeTiming.ContractSource());
        return new(assembly.ToString(), intermediate.ToString(), output.ToString(), diagnostics.ToString(), complete);
    }
}
