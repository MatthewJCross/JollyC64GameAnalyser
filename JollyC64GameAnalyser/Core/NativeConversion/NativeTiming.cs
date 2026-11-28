namespace JollyC64GameAnalyser.Core.NativeConversion;

public static class NativeTiming
{
    public static string? Read(int address) => address switch
    {
        0xDC00 => "timing.ReadPort(0, 0)",
        0xDC01 => "timing.ReadPort(0, 1)",
        0xDD00 => "timing.ReadPort(1, 0)",
        0xDD01 => "timing.ReadPort(1, 1)",
        0xDC0D => "timing.ReadCiaInterrupt(0)",
        0xDD0D => "timing.ReadCiaInterrupt(1)",
        0xD01E => "timing.ReadVicCollision(30)",
        0xD01F => "timing.ReadVicCollision(31)",
        0xD019 => "timing.ReadVicInterrupt()",
        0xD011 => "timing.ReadRasterHigh(graphics.ReadDisplayControl())",
        0xD012 => "timing.ReadRasterLow()",
        _ => null
    };

    public static string? Write(int address, string value)
    {
        if (address == 0xD011) return $"timing.SetRasterCompareHigh({value});";
        if (address == 0xD012) return $"timing.SetRasterCompareLow({value});";
        if (address == 0xD019) return $"timing.AcknowledgeRasterInterrupt({value});";
        if (address == 0xD01A) return $"timing.SetVicInterruptMask({value});";
        int chip = address >= 0xDD00 ? 1 : 0;
        int register = address - (chip == 0 ? 0xDC00 : 0xDD00);
        return register switch
        {
            0 or 1 => $"timing.WritePort({chip}, {register}, {value});",
            2 or 3 => $"timing.SetPortDirection({chip}, {register - 2}, {value});",
            >= 4 and <= 7 => $"timing.SetTimerLatch({chip}, {(register - 4) / 2}, {(register - 4) % 2}, {value});",
            13 => $"timing.SetCiaInterruptMask({chip}, {value});",
            14 or 15 => $"timing.SetTimerControl({chip}, {register - 14}, {value});",
            _ => null
        };
    }

    public static bool UsesTiming(Instruction i) => i.Condition is "CLI" or "SEI" or "RTI" or "TXS" or "TSX" || i.Operation == Operation.Assign &&
        ((i.Source is { Kind: OperandKind.Memory } s && Read(s.Value) != null) ||
         (i.Destination is { Kind: OperandKind.Memory } d && Write(d.Value, "a") != null) ||
         (i.Destination is { Kind: OperandKind.IndexedMemory } indexed && indexed.Value >= 0xD000 && indexed.Value <= 0xD011 && indexed.Value + 255 >= 0xD011));

    public static string ContractSource() => """

public interface INativeTiming
{
    int ResolveRamAddress(int address, bool write) => throw new System.NotSupportedException($"Mapped RAM context not installed: ${address:X4}.");
    byte ReadStackPointer() => throw new System.NotSupportedException("Physical stack context not installed.");
    void SetStackPointer(byte value) => throw new System.NotSupportedException("Physical stack context not installed.");
    byte ReadVicCollision(int register) => throw new System.NotSupportedException("VIC collision context not installed.");
    byte ReadMapped(byte[] ram, int address) => ram[ResolveRamAddress(address, false)];
    void WriteMapped(byte[] ram, int address, byte value) => ram[ResolveRamAddress(address, true)] = value;
    void BeginInstruction(int address, int cycles) => throw new System.NotSupportedException("Native cycle context not installed.");
    int IndexedPenalty(int penalty) => penalty;
    void PushStack(byte value) => throw new System.NotSupportedException("Physical stack context not installed.");
    byte PopStack() => throw new System.NotSupportedException("Physical stack context not installed.");
    byte StackStatus(byte flags) => throw new System.NotSupportedException("Physical stack context not installed.");
    void EndInstruction() => throw new System.NotSupportedException("Native cycle context not installed.");
    void SetInterruptDisabled(bool disabled) => throw new System.NotSupportedException("Interrupt context not installed.");
    byte ReturnFromInterrupt() => throw new System.NotSupportedException("Interrupt context not installed.");
    byte ReadPort(int chip, int port);
    void WritePort(int chip, int port, byte value);
    void SetPortDirection(int chip, int port, byte value);
    void SetTimerLatch(int chip, int timer, int highByte, byte value);
    void SetTimerControl(int chip, int timer, byte value);
    void SetCiaInterruptMask(int chip, byte value);
    byte ReadCiaInterrupt(int chip);
    byte ReadVicInterrupt();
    byte ReadRasterLow();
    byte ReadRasterHigh(byte control);
    void SetRasterCompareHigh(byte value);
    void SetRasterCompareLow(byte value);
    void AcknowledgeRasterInterrupt(byte value);
    void SetVicInterruptMask(byte value);
}
""";
}
