namespace JollyC64GameAnalyser.Core.NativeConversion;

public sealed record RoutineCandidate(int Entry, IReadOnlyList<Instruction> Instructions, string Diagnostic);

public static class SubroutineDiscovery
{
    public static IReadOnlyList<RoutineCandidate> Discover(int entry, Func<int, Instruction?> decode, int routineLimit = 64, int instructionLimit = 512)
    {
        var pending = new Queue<int>();
        var seen = new HashSet<int>();
        var results = new List<RoutineCandidate>();
        pending.Enqueue(entry);
        while (pending.Count > 0 && results.Count < routineLimit)
        {
            int address = pending.Dequeue();
            if (!seen.Add(address)) continue;
            try
            {
                var instructions = Reachability.Discover(address, decode, instructionLimit);
                results.Add(new(address, instructions, "Candidate only; calling convention not inferred."));
                foreach (var i in instructions)
                    if (i.Operation == Operation.Call && i.Target is int target) pending.Enqueue(target);
            }
            catch (InvalidOperationException ex) { results.Add(new(address, [], ex.Message)); }
        }
        if (pending.Count > 0) results.Add(new(-1, [], "Routine discovery limit reached; additional targets unresolved."));
        return results;
    }
}
