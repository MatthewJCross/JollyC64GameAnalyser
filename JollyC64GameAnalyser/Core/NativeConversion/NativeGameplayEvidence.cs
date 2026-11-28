using JollyC64GameAnalyser.Core.Tracing;

namespace JollyC64GameAnalyser.Core.NativeConversion;

internal static class NativeGameplayEvidence
{
    public static string Describe(RuntimeTrace trace, IReadOnlyList<RoutineCandidate> candidates, ISet<int> resolved)
    {
        var lines = new List<string> { "Gameplay entry hypotheses (frequency is not frame-boundary proof):" };
        var irqRoots = trace.NativeInterruptSamples.Keys.Select(a => (int)a).ToHashSet();
        var byEntry = candidates.ToDictionary(c => c.Entry);
        var reachable = new HashSet<int>();
        var pending = new Queue<int>(irqRoots);
        while (pending.TryDequeue(out int entry))
        {
            if (!reachable.Add(entry) || !byEntry.TryGetValue(entry, out var routine)) continue;
            foreach (var call in routine.Instructions.Where(i => i.Operation == Operation.Call && i.Target.HasValue)) pending.Enqueue(call.Target!.Value);
            // Observed callers within the discovered handler's address envelope are hypotheses only.
            if (routine.Instructions.Count == 0) continue;
            int low = routine.Instructions.Min(i => i.Address), high = routine.Instructions.Max(i => i.Address + i.Size);
            foreach (var samples in trace.NativeCallSamples.Values)
                foreach (var sample in samples.Where(s => s.Caller >= low && s.Caller < high)) pending.Enqueue(sample.Target);
        }
        lines.Add($"IRQ dependency graph (including observed caller-range hypotheses): {reachable.Count} entries; {reachable.Count(resolved.Contains)} linked; unresolved: {string.Join(", ", reachable.Where(a => !resolved.Contains(a)).OrderBy(a => a).Select(a => $"${a:X4}"))}.");
        foreach (var candidate in candidates.Where(c => c.Entry >= 0).OrderByDescending(c => irqRoots.Contains(c.Entry)).ThenByDescending(c => reachable.Contains(c.Entry)).ThenByDescending(c => trace.NativeRamCalls.GetValueOrDefault((ushort)c.Entry)).Take(40))
        {
            long calls = trace.NativeRamCalls.GetValueOrDefault((ushort)candidate.Entry);
            bool loop = candidate.Instructions.Any(i => i.Target is int t && t <= i.Address && i.Operation is Operation.Branch or Operation.Jump);
            bool input = candidate.Instructions.Any(i => NativeTiming.UsesTiming(i));
            bool graphics = candidate.Instructions.Any(NativeVic.UsesGraphics);
            var samples = trace.NativeCallSamples.GetValueOrDefault((ushort)candidate.Entry);
            string cadence = "no sampled calls";
            if (samples is { Count: > 1 })
            {
                var intervals = samples.Zip(samples.Skip(1), (a, b) => (long)b.Cycle - a.Cycle).Where(n => n > 0).OrderBy(n => n).ToArray();
                if (intervals.Length > 0)
                {
                    var last = samples[^1];
                    cadence = $"median cycles={intervals[intervals.Length / 2]}; PAL-like intervals={intervals.Count(n => Math.Abs(n - 19656) <= 1000)}/{intervals.Length}; callers={samples.Select(s => s.Caller).Distinct().Count()}; last entry A={last.A:X2} X={last.X:X2} Y={last.Y:X2} P={last.P:X2} SP={last.SP:X2}";
                }
            }
            lines.Add($"${candidate.Entry:X4}: calls={calls}; linked={resolved.Contains(candidate.Entry)}; backward edge={loop}; timing/I/O={input}; VIC writes={graphics}; {cadence}");
        }
        lines.Add("Execution plan remains disabled: no validated frame boundary, entry state or interrupt schedule established.");
        return string.Join(Environment.NewLine, lines);
    }
}
