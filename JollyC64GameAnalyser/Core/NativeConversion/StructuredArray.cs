namespace JollyC64GameAnalyser.Core.NativeConversion;

internal static class StructuredArray
{
    public static string? TryGenerate(IReadOnlyList<Instruction> code)
    {
        if (code.Count != 7 || code.Zip(code.Skip(1)).Any(p => p.First.Address + p.First.Size != p.Second.Address)) return null;
        var init = code[0]; var load = code[1]; var store = code[2]; var step = code[3]; var compare = code[4]; var branch = code[5]; var ret = code[6];
        if (init.Operation != Operation.Assign || init.Destination is not { Kind: OperandKind.Local, Name: "x" or "y" } index || init.Source is not { Kind: OperandKind.Constant, Value: 0 }) return null;
        if (load.Operation != Operation.Assign || load.Destination is not { Kind: OperandKind.Local, Name: "a" } || load.Source is not { Kind: OperandKind.IndexedMemory } source || source.Name != index.Name) return null;
        if (store.Operation != Operation.Assign || store.Source != load.Destination || store.Destination is not { Kind: OperandKind.IndexedMemory } destination || destination.Name != index.Name) return null;
        if (step.Operation != Operation.Add || step.Destination != index || step.Source is not { Kind: OperandKind.Constant, Value: 1 }) return null;
        if (compare.Operation != Operation.Compare || compare.Destination != index || compare.Source is not { Kind: OperandKind.Constant, Value: >= 1 and <= 255 } count) return null;
        if (branch.Operation != Operation.Branch || branch.Condition != "BNE" || branch.Target != load.Address || ret.Operation != Operation.Return) return null;
        bool Safe(int start) => start >= 0x200 && start + count.Value <= 0xA000 && !code.Any(i => i.Address < start + count.Value && i.Address + i.Size > start);
        if (!Safe(source.Value) || !Safe(destination.Value)) return null;
        // A single RAM span preserves overlap and forward-copy semantics.
        int start = Math.Min(source.Value, destination.Value);
        int length = Math.Max(source.Value, destination.Value) + count.Value - start;
        return $$"""
            public static class NativeRoutines
            {
                // RAM span starts at ${{start:X4}}; caller validates mapping and dead flags.
                public static (byte a, byte {{index.Name}}) Routine_{{init.Address:X4}}(System.Span<byte> ram)
                {
                    if (ram.Length < {{length}}) throw new System.ArgumentException("RAM span too short.");
                    byte last = 0;
                    for (int i = 0; i < {{count.Value}}; i++)
                    {
                        last = ram[{{source.Value - start}} + i];
                        ram[{{destination.Value - start}} + i] = last;
                    }
                    return (last, {{count.Value}});
                }
            }
            """;
    }
}
