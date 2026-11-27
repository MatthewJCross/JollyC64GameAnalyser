using JollyC64GameAnalyser.Analysers.JetSetWilly;

namespace JollyC64GameAnalyser.Analysers
{
    public static class GameAnalyserRegistry
    {
        public static IGameAnalyser[] Create() => [new JetSetWillyAnalyser()];
    }
}
