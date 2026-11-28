namespace JollyC64GameAnalyser.Core.NativeConversion;

internal static class StructuredLoop
{
    // Recognise a closed count-up loop over a single RAM table. No CPU state machine.
    public static string? TryGenerate(IReadOnlyList<Instruction> code)
    {
        if (code.Count != 7 || code.Zip(code.Skip(1)).Any(p => p.First.Address + p.First.Size != p.Second.Address)) return null;
        var init = code[0]; var load = code[1]; var store = code[2]; var inc = code[3]; var compare = code[4]; var branch = code[5]; var ret = code[6];
        if (init.Operation != Operation.Assign || init.Destination is not { Kind: OperandKind.Local, Name: "x" } || init.Source is not { Kind: OperandKind.Constant, Value: 0 }) return null;
        if (load.Operation != Operation.Assign || load.Destination is not { Kind: OperandKind.Local, Name: "a" } || load.Source is not { Kind: OperandKind.Constant } constant || constant.Value is < 0 or > 255) return null;
        if (store.Operation != Operation.Assign || store.Destination is not { Kind: OperandKind.IndexedMemory, Name: "x" } table || store.Source is not { Kind: OperandKind.Local, Name: "a" }) return null;
        if (inc.Operation != Operation.Add || inc.Destination != init.Destination || inc.Source is not { Kind: OperandKind.Constant, Value: 1 }) return null;
        if (compare.Operation != Operation.Compare || compare.Destination != init.Destination || compare.Source is not { Kind: OperandKind.Constant } count || count.Value is < 1 or > 255) return null;
        if (branch.Operation != Operation.Branch || branch.Condition != "BNE" || branch.Target != load.Address || ret.Operation != Operation.Return) return null;
        if (table.Value < 0x200 || table.Value + count.Value > 0xA000 || code.Any(i => i.Address < table.Value + count.Value && i.Address + i.Size > table.Value)) return null;
        return $$"""
            public static class NativeRoutines
            {
                // Table represents RAM at ${{table.Value:X4}}. Caller must validate mapping and dead flags.
                public static (byte a, byte x) Routine_{{init.Address:X4}}(byte[] table)
                {
                    if (table.Length < {{count.Value}}) throw new System.ArgumentException("Table too short.");
                    for (int i = 0; i < {{count.Value}}; i++)
                    {
                        table[i] = {{constant.Value}};
                    }
                    return ({{constant.Value}}, {{count.Value}});
                }
            }
            """;
    }
}
