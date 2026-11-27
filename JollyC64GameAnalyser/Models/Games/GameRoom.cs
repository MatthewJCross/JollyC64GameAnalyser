namespace JollyC64GameAnalyser.Models.Games;
public sealed record GameRoom(string Name, int Address, int NextAddress, int[][] Tiles, string MetadataHex, int[] CandidateExitBytes, string RawHex)
{
    public string AddressHex => $"${Address:X4}";
    public int CompressedSize => NextAddress - Address;
    public string ExitHex => string.Join(" ", CandidateExitBytes.Select(v => v.ToString("X2")));
}
