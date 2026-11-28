namespace JollyC64GameAnalyser.Core.NativeConversion;

public sealed record NativeRoutineRow(string Address, int Instructions, string Status, string Calls, ConversionResult Preview, string Validation = "Not tested");

public static class NativeBatch
{
    public static IReadOnlyList<RoutineCandidate> Discover(IEnumerable<int> roots, Func<int, Instruction?> decode, int limit = 256)
    {
        var found = new Dictionary<int, RoutineCandidate>();
        var pending = new Queue<int>(roots.Distinct());
        var queued = pending.ToHashSet();
        while (pending.Count > 0 && found.Count < limit)
        {
            int entry = pending.Dequeue();
            if (found.ContainsKey(entry)) continue;
            try
            {
                var code = Reachability.Discover(entry, decode, 1024);
                found.Add(entry, new(entry, code, code.Any(i => i.Operation == Operation.Unsupported) ? "Partial discovery; unresolved paths retained for dependency analysis." : "Static candidate; caller contract requires validation."));
                foreach (var i in code)
                    if (i.Operation == Operation.Call && i.Target is int target && queued.Add(target)) pending.Enqueue(target);
            }
            catch (InvalidOperationException ex) { found.Add(entry, new(entry, [], ex.Message)); }
        }
        if (pending.Any(x => !found.ContainsKey(x))) found.Add(-1, new(-1, [], "Discovery limit reached."));
        return found.Values.ToArray();
    }

    public static IReadOnlyList<NativeRoutineRow> Browse(IReadOnlyList<RoutineCandidate> candidates, ISet<int> resolved, ISet<(int Pc, int Address)>? bankedRam = null)
    {
        return candidates.Select(c =>
        {
            var preview = Reconstructor.Convert(c.Instructions);
            var method = StructuredArithmetic.TryGenerate(c.Instructions, linked: true, memory: true, bankedRam: bankedRam);
            bool linked = resolved.Contains(c.Entry);
            if (linked) preview = preview with { CSharp = method!, Complete = !c.Instructions.Any(i => i.Operation == Operation.Call), Diagnostics = "Linked method preview; use batch export for dependencies. Ordinary RAM and caller contract require validation." };
            return new NativeRoutineRow(c.Entry < 0 ? "Limit" : $"${c.Entry:X4}", c.Instructions.Count,
                linked ? "Linked candidate" : preview.Complete ? "Isolated fragment" : "Unresolved",
                string.Join(", ", c.Instructions.Where(i => i.Operation == Operation.Call).Select(i => $"${i.Target:X4}").Distinct()),
                preview with { Diagnostics = c.Diagnostic + Environment.NewLine + preview.Diagnostics });
        }).ToArray();
    }
}
