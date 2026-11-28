using System.Text;

namespace JollyC64GameAnalyser.Core.NativeConversion;

// Address dispatch selects statically compiled C# continuations, never opcodes.
internal static class NativeContinuation
{
    internal static string Emit(Dictionary<int, int> owners, bool graphics, bool audio)
    {
        var extra = (graphics ? "INativeGraphics graphics, " : "") + (audio ? "INativeAudio audio, " : "");
        var args = (graphics ? "graphics, " : "") + (audio ? "audio, " : "");
        var code = new StringBuilder();
        string signature = $"(int pc, byte a, byte x, byte y, bool carry, bool zero, bool negative, bool overflow, bool decimalMode)";
        string parameters = $"int pc, byte[] ram, {extra}INativeTiming timing, byte a, byte x, byte y, bool carry, bool zero, bool negative, bool overflow, bool decimalMode";
        string arguments = $"pc, ram, {args}timing, a, x, y, carry, zero, negative, overflow, decimalMode";
        var pages = owners.OrderBy(p => p.Key).GroupBy(p => p.Key >> 8).ToArray();
        code.AppendLine($"public static {signature} Resume({parameters}) => (pc >> 8) switch {{");
        foreach (var page in pages)
            code.AppendLine($"0x{page.Key:X2} => ResumePage_{page.Key:X2}({arguments}),");
        code.AppendLine("_ => throw new System.NotSupportedException($\"Unlinked continuation ${pc:X4}.\") }; ");
        foreach (var page in pages)
        {
            code.AppendLine($"private static {signature} ResumePage_{page.Key:X2}({parameters}) => pc switch {{");
            foreach (var group in page.GroupBy(p => p.Value))
                code.AppendLine($"{string.Join(" or ", group.Select(p => $"0x{p.Key:X4}"))} => Resume_{group.Key:X4}({arguments}),");
            code.AppendLine("_ => throw new System.NotSupportedException($\"Unlinked continuation ${pc:X4}.\") }; ");
        }
        code.AppendLine($$"""
public static (int pc, byte a, byte x, byte y, bool carry, bool zero, bool negative, bool overflow, bool decimalMode) RunContinuous(
    (int pc, byte a, byte x, byte y, bool carry, bool zero, bool negative, bool overflow, bool decimalMode) state,
    byte[] ram, {{extra}}INativeTiming timing, System.Func<long> clock, long untilCycle,
    System.Func<int, byte, int?> enterPendingInterrupt, int instructionBudget = 1000000, System.Action<(int pc, byte a, byte x, byte y, bool carry, bool zero, bool negative, bool overflow, bool decimalMode)>? beforeResume = null)
{
    while (clock() < untilCycle)
    {
        if (--instructionBudget < 0) throw new System.InvalidOperationException("Continuous execution budget exceeded.");
        long before = clock();
        byte flags = (byte)((state.carry ? 1 : 0) | (state.zero ? 2 : 0) | (state.decimalMode ? 8 : 0) | (state.overflow ? 64 : 0) | (state.negative ? 128 : 0));
        // Host checks IRQ mask/NMI edge, pushes interrupt frame and advances entry timing.
        int? vector = enterPendingInterrupt(state.pc, flags);
        if (vector.HasValue) state.pc = vector.Value;
        beforeResume?.Invoke(state);
        state = Resume(state.pc, ram, {{args}}timing, state.a, state.x, state.y, state.carry, state.zero, state.negative, state.overflow, state.decimalMode);
        if (clock() <= before) throw new System.InvalidOperationException("Continuous execution clock did not advance.");
    }
    return state;
}
""");
        return code.ToString();
    }
}
