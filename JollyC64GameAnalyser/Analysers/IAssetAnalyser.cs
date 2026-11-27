namespace JollyC64GameAnalyser.Analysers
{
    public sealed record ExtractedAsset(string Name, string Kind, int Address, byte[] Data);
    public interface IAssetAnalyser
    {
        string Name { get; }
        bool Detect(ReadOnlyMemory<byte> memory);
        IReadOnlyList<ExtractedAsset> Extract(ReadOnlyMemory<byte> memory, int start, int end);
    }
}
