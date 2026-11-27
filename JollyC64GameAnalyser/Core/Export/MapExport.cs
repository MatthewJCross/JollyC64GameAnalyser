namespace JollyC64GameAnalyser.Core.Export;

public sealed record ScreenMap(int Address, int Columns, int Rows, int CharacterAddress, int[] Characters, int[] Colours);

public static class MapExport
{
    public static ScreenMap Extract(byte[] memory, int address, int columns, int rows, int characterAddress, byte[]? colours)
    {
        long size = (long)columns * rows;
        if (columns <= 0 || rows <= 0 || size > 1024 || address < 0 || address + size > memory.Length || characterAddress < 0 || characterAddress + 2048L > memory.Length)
            throw new ArgumentException("Invalid screen map range.");
        int count = (int)size;
        return new(address, columns, rows, characterAddress, memory.AsSpan(address, count).ToArray().Select(b => (int)b).ToArray(), colours is null ? new int[count] : colours.AsSpan(0, count).ToArray().Select(b => (int)b).ToArray());
    }
}
