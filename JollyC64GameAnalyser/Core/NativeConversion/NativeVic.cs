
namespace JollyC64GameAnalyser.Core.NativeConversion;

public static class NativeVic
{
    // Only direct writes to display registers with explicit byte-level semantics.
    public static string? Write(int address, string value)
    {
        int r = address - 0xD000;
        if (r is >= 0 and <= 15) return $"graphics.SetSprite{(r % 2 == 0 ? "XLow" : "Y")}({r / 2}, {value});";
        if (r is >= 0x27 and <= 0x2E) return $"graphics.SetSpriteColour({r - 0x27}, {value});";
        if (r is >= 0x21 and <= 0x24) return $"graphics.SetBackgroundColour({r - 0x21}, {value});";
        string? method = r switch { 0x11 => "SetDisplayControl", 0x16 => "SetHorizontalControl", 0x18 => "SetMemoryControl", 0x10 => "SetSpriteXHighMask", 0x15 => "SetSpriteEnableMask", 0x17 => "SetSpriteExpandYMask", 0x1B => "SetSpritePriorityMask", 0x1C => "SetSpriteMulticolourMask", 0x1D => "SetSpriteExpandXMask", 0x20 => "SetBorderColour", 0x25 => "SetSpriteSharedColour0", 0x26 => "SetSpriteSharedColour1", _ => null };
        return method == null ? null : $"graphics.{method}({value});";
    }

    public static string? Read(int address) => address == 0xD020 ? "graphics.ReadBorderColour()" : null;

    public static bool UsesGraphics(Instruction i) => i.Operation == Operation.Assign &&
        ((i.Destination is { Kind: OperandKind.Memory or OperandKind.IndexedMemory } d && Write(d.Value, "a") != null) ||
         (i.Source is { Kind: OperandKind.Memory } source && (Read(source.Value) != null || source.Value == 0xD011)));

    public static string ContractSource() => """

public interface INativeGraphics
{
    void SetSpriteXLow(int sprite, byte value);
    void SetSpriteY(int sprite, byte value);
    void SetSpriteXHighMask(byte value);
    void SetSpriteEnableMask(byte value);
    void SetSpriteExpandYMask(byte value);
    void SetSpritePriorityMask(byte value);
    void SetSpriteMulticolourMask(byte value);
    void SetSpriteExpandXMask(byte value);
    void SetBorderColour(byte value);
    byte ReadBorderColour();
    byte ReadDisplayControl();
    void SetDisplayControl(byte value);
    void SetHorizontalControl(byte value);
    void SetMemoryControl(byte value);
    void SetBackgroundColour(int index, byte value);
    void SetSpriteSharedColour0(byte value);
    void SetSpriteSharedColour1(byte value);
    void SetSpriteColour(int sprite, byte value);
}
""";
}
