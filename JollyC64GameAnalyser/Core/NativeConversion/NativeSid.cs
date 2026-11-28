namespace JollyC64GameAnalyser.Core.NativeConversion;

public static class NativeSid
{
    public static string? Write(int address, string value)
    {
        int r = address - 0xD400;
        if (r is >= 0 and < 21)
        {
            string method = (r % 7) switch
            {
                0 => "SetFrequencyLow",
                1 => "SetFrequencyHigh",
                2 => "SetPulseWidthLow",
                3 => "SetPulseWidthHigh",
                4 => "SetVoiceControl",
                5 => "SetAttackDecay",
                6 => "SetSustainRelease",
                _ => throw new System.InvalidOperationException()
            };
            return $"audio.{method}({r / 7}, {value});";
        }
        string? global = r switch
        {
            21 => "SetFilterCutoffLow",
            22 => "SetFilterCutoffHigh",
            23 => "SetFilterResonanceRouting",
            24 => "SetFilterModeVolume",
            _ => null
        };
        return global == null ? null : $"audio.{global}({value});";
    }

    public static bool UsesAudio(Instruction i) => i.Operation == Operation.Assign && i.Destination is { Kind: OperandKind.Memory or OperandKind.IndexedMemory } d && Write(d.Value, "a") != null;

    public static string ContractSource() => """

public interface INativeAudio
{
    void SetFrequencyLow(int voice, byte value);
    void SetFrequencyHigh(int voice, byte value);
    void SetPulseWidthLow(int voice, byte value);
    void SetPulseWidthHigh(int voice, byte value);
    void SetVoiceControl(int voice, byte value);
    void SetAttackDecay(int voice, byte value);
    void SetSustainRelease(int voice, byte value);
    void SetFilterCutoffLow(byte value);
    void SetFilterCutoffHigh(byte value);
    void SetFilterResonanceRouting(byte value);
    void SetFilterModeVolume(byte value);
}
""";
}
