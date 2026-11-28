using JollyC64GameAnalyser.Core.Tracing;

namespace JollyC64GameAnalyser.Core.NativeConversion;

internal sealed class NativeDiscoveryEvidence
{
    private readonly RuntimeTrace _trace;
    private readonly byte[] _snapshot;
    private readonly HashSet<int> _observedBytes = [];
    private readonly HashSet<int> _staticStarts = [];
    private readonly HashSet<int> _pages = [];
    private readonly HashSet<int> _callPages = [];
    private readonly Dictionary<int, int> _staticOwners = [];
    private readonly long _stableSince;
    public long StableSince => _stableSince;
    public int StaticCount => _staticStarts.Count;
    public Dictionary<int, string> Rejections { get; } = [];
    private bool Reject(int address, string reason) { Rejections[address] = reason; return false; }

    public NativeDiscoveryEvidence(RuntimeTrace trace, byte[] snapshot)
    {
        _trace = trace;
        _snapshot = snapshot;
        // A recurring RAM interrupt is evidence of a post-startup epoch, not proof of stability.
        _stableSince = trace.NativeInterrupts.Where(p => p.Key.Bank == "RAM")
            .GroupBy(p => p.Key.Target).Where(g => g.Sum(p => p.Value) >= 2)
            .Select(g => trace.FirstRamInterrupt.GetValueOrDefault(g.Key)).DefaultIfEmpty(0).Max();
        foreach (var pair in trace.NativeRamInstructions)
        {
            for (int i = 0; i < pair.Value.Length; i++) _observedBytes.Add((pair.Key + i) & 65535);
            if (!trace.NativeVariableInstructions.Contains(pair.Key) && pair.Key + pair.Value.Length <= snapshot.Length && snapshot.AsSpan(pair.Key, pair.Value.Length).SequenceEqual(pair.Value))
                _pages.Add(pair.Key >> 8);
        }
    }

    private bool HasNearbyEvidence(int page) => _pages.Contains(page) ||
        (_stableSince > 0 && page >= 2 && page < 0xD0 && _pages.Contains(page - 1) && _pages.Contains(page + 1));

    public void RegisterCallTarget(int target)
    {
        if (_stableSince > 0 && target >= 0x0200 && target < 0xD000) _callPages.Add(target >> 8);
    }

    public bool Accept(Instruction instruction)
    {
        int address = instruction.Address;
        if (_trace.NativeRamInstructions.TryGetValue((ushort)address, out var bytes))
            return (!_trace.NativeVariableInstructions.Contains((ushort)address) && bytes.Length == instruction.Size && address + instruction.Size <= _snapshot.Length && _snapshot.AsSpan(address, instruction.Size).SequenceEqual(bytes)) || Reject(address, "Observed bytes changed or instruction size differs");
        // Only extend control flow into ordinary RAM pages with stable execution evidence.
        // Never reinterpret an observed instruction's operand, ROM execution or modified bytes.
        if (address < 0x0200 || address + instruction.Size > 0x10000 || (address >= 0xD000 && address < 0xE000) || (instruction.Operation == Operation.Unsupported && instruction.Condition != "DiscoveryFallthrough")) return Reject(address, $"Unsupported or out-of-range instruction: {instruction.Assembly}");
        for (int p = address; p < address + instruction.Size; p++)
        {
            string? reason = p is >= 0xD000 and < 0xE000 ? "I/O window" : !HasNearbyEvidence(p >> 8) && !_callPages.Contains(p >> 8) ? "No nearby executable page" : (_staticOwners.TryGetValue(p, out int owner) && owner != address) ? "Overlaps inferred instruction" : _observedBytes.Contains(p) ? "Overlaps observed RAM instruction" : _trace.Code[p] ? "Previously executed byte (possibly another bank)" : (_trace.Writes[p] != 0 && (_stableSince == 0 || _trace.LastRamChange[p] >= _stableSince)) ? $"RAM changed at cycle {_trace.LastRamChange[p]}" : _trace.AmbiguousInstructions.Contains((ushort)p) ? "Ambiguous instruction" : null;
            if (reason != null) return Reject(address, $"{reason} at ${p:X4}; {instruction.Assembly}");
        }
        _staticStarts.Add(address);
        for (int p = address; p < address + instruction.Size; p++) _staticOwners[p] = address;
        Rejections.Remove(address);
        return true;
    }
}
