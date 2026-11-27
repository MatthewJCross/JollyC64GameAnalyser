using JollyC64GameAnalyser.Models.Games;

namespace JollyC64GameAnalyser.Analysers
{
    public interface IGameAnalyser
    {
        string Name { get; }
        bool Detect(byte[] memory);
        IReadOnlyList<GameRoom> Extract(byte[] memory, int start, int end, out string report);
    }
}
