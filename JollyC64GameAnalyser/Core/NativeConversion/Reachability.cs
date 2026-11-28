namespace JollyC64GameAnalyser.Core.NativeConversion
{
    public static class Reachability
    {
        public static IReadOnlyList<Instruction> Discover(int entry, Func<int, Instruction?> decode, int limit = 512)
        {
            var pending = new Queue<int>();
            var found = new Dictionary<int, Instruction>();
            var occupied = new Dictionary<int, int>();
            pending.Enqueue(entry);
            while (pending.Count > 0)
            {
                int address = pending.Dequeue();
                if (found.ContainsKey(address)) 
                    continue;

                if (found.Count >= limit || address < 0 || address > 65535 || occupied.ContainsKey(address))
                    throw new InvalidOperationException($"Unresolved control flow at ${address:X4}: limit, range or overlapping instruction.");

                var i = decode(address) ?? new Instruction(address, 1, Operation.Unsupported, null, null, $"${address:X4}", Diagnostic: "Missing instruction evidence; path unresolved.");
                if (i.Address != address || i.Size < 1 || address + i.Size > 65536) 
                    throw new InvalidOperationException("Invalid instruction extent.");

                for (int p = address; p < address + i.Size; p++)
                    if (!occupied.TryAdd(p, address)) 
                        throw new InvalidOperationException($"Overlapping code at ${p:X4}.");

                found.Add(address, i);
                if (i.Operation is Operation.Branch or Operation.Jump)

                    pending.Enqueue(i.Target ?? throw new InvalidOperationException("Missing direct target."));
                if (i.Operation is not (Operation.Return or Operation.Jump or Operation.Unsupported) || i.Condition == "DiscoveryFallthrough")
                    pending.Enqueue(address + i.Size);
            }

            return found.Values.OrderBy(i => i.Address == entry ? -1 : i.Address).ToArray();
        }
    }
}